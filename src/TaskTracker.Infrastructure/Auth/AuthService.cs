using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TaskTracker.Application.Auth;
using TaskTracker.Application.Common;
using TaskTracker.Application.Email;
using TaskTracker.Infrastructure.Email;
using TaskTracker.Domain;
using TaskTracker.Domain.Entities;
using TaskTracker.Infrastructure.Persistence;

namespace TaskTracker.Infrastructure.Auth;

public class AuthService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    JwtTokenService tokens,
    TimeProvider clock,
    IEmailQueue emails,
    IOptions<PasswordResetOptions> resetOptions,
    IOptions<AppOptions> appOptions,
    ILogger<AuthService> log) : IAuthService
{
    public const string EmailTaken = "Email already registered";
    public const string InvalidCredentials = "Invalid email or password";
    public const string AccountDisabled = "Account disabled";
    public const string AccountLocked = "Account temporarily locked. Try again later.";
    public const string InvalidRefreshToken = "Invalid or expired refresh token";
    public const string ResetRequestedMessage = "If an account exists for that email, a reset link has been sent.";
    public const string InvalidResetLink = "Invalid or expired reset link";

    public async Task<ServiceResult<UserDto>> RegisterAsync(RegisterRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await users.FindByEmailAsync(email) is not null)
            return ServiceResult<UserDto>.BadRequest(EmailTaken);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = req.DisplayName.Trim(),
        };

        var created = await users.CreateAsync(user, req.Password); // Identity hashes (PBKDF2)
        if (!created.Succeeded)
        {
            // Race on the unique index still surfaces as a clean 400, never a 500.
            if (created.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
                return ServiceResult<UserDto>.BadRequest(EmailTaken);
            return ServiceResult<UserDto>.BadRequest(created.Errors.Select(e => e.Description).ToArray());
        }

        await users.AddToRoleAsync(user, Roles.User);
        log.LogInformation("Audit: user {UserId} registered with role {Role}", user.Id, Roles.User);

        return ServiceResult<UserDto>.Ok(ToDto(user, [Roles.User]));
    }

    public async Task<ServiceResult<AuthResponse>> LoginAsync(LoginRequest req)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim());
        if (user is null)
            return ServiceResult<AuthResponse>.Unauthorized(InvalidCredentials);

        // lockoutOnFailure: 5 consecutive failures -> 15 min lockout (US-A2).
        var check = await signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            log.LogWarning("Login blocked: user {UserId} is locked out", user.Id);
            return ServiceResult<AuthResponse>.Unauthorized(AccountLocked);
        }
        if (!check.Succeeded)
        {
            log.LogInformation("Login failed for user {UserId}", user.Id);
            return ServiceResult<AuthResponse>.Unauthorized(InvalidCredentials);
        }
        // Checked only after the password, so "disabled" is not revealed to someone guessing.
        if (!user.IsActive)
            return ServiceResult<AuthResponse>.Unauthorized(AccountDisabled);

        log.LogInformation("User {UserId} logged in", user.Id);
        return ServiceResult<AuthResponse>.Ok(await IssueTokensAsync(user, replacing: null));
    }

    public async Task<ServiceResult<AuthResponse>> RefreshAsync(RefreshRequest req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = TokenHasher.Hash(req.RefreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash);

        if (stored is null)
            return ServiceResult<AuthResponse>.Unauthorized(InvalidRefreshToken);

        if (stored.RevokedAt is not null)
        {
            // A rotated-out token was presented again: assume it was stolen and end every session.
            await RevokeAllRefreshTokensAsync(db, stored.UserId, now);
            log.LogWarning("Refresh token reuse detected for user {UserId}; all refresh tokens revoked", stored.UserId);
            return ServiceResult<AuthResponse>.Unauthorized(InvalidRefreshToken);
        }

        if (stored.ExpiresAt <= now)
            return ServiceResult<AuthResponse>.Unauthorized(InvalidRefreshToken);

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null)
            return ServiceResult<AuthResponse>.Unauthorized(InvalidRefreshToken);
        if (!user.IsActive)
            return ServiceResult<AuthResponse>.Unauthorized(AccountDisabled);

        // New access token carries the user's *current* roles and stamp (so a role change is picked up here).
        return ServiceResult<AuthResponse>.Ok(await IssueTokensAsync(user, replacing: stored));
    }

    public async Task LogoutAsync(Guid userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return;
        await users.UpdateSecurityStampAsync(user);                                  // kills access tokens
        await RevokeAllRefreshTokensAsync(db, user.Id, clock.GetUtcNow().UtcDateTime); // kills refresh tokens
        log.LogInformation("User {UserId} logged out (security stamp rotated, refresh tokens revoked)", user.Id);
    }

    public async Task<UserDto?> GetUserAsync(Guid userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? null : ToDto(user, (await users.GetRolesAsync(user)).ToArray());
    }

    public async Task<ServiceResult<ForgotPasswordResponse>> ForgotPasswordAsync(ForgotPasswordRequest req)
    {
        // Every path below returns this same response: nothing reveals whether the account exists (FR-002).
        var generic = ServiceResult<ForgotPasswordResponse>.Ok(new ForgotPasswordResponse(ResetRequestedMessage));

        var user = await users.FindByEmailAsync(req.Email.Trim());
        if (user is not { IsActive: true })
            return generic;

        var opt = resetOptions.Value;
        var now = clock.GetUtcNow().UtcDateTime;

        // Per-account limit (FR-010). Used and superseded codes still count.
        var windowStart = now.AddMinutes(-opt.WindowMinutes);
        var recent = await db.PasswordResetTokens.CountAsync(t => t.UserId == user.Id && t.CreatedAt > windowStart);
        if (recent >= opt.MaxRequestsPerWindow)
        {
            log.LogInformation("Password reset for user {UserId} skipped: per-account limit reached", user.Id);
            return generic;
        }

        // A new code supersedes every earlier unused one (FR-006).
        await db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));

        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32)); // 43 chars, never stored or logged
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = TokenHasher.Hash(code),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(opt.TokenLifetimeMinutes),
        });
        await db.SaveChangesAsync();

        emails.TryEnqueue(EmailTemplates.PasswordReset(
            user.Id, user.Email!, user.DisplayName, appOptions.Value.BaseUrl, code, opt.TokenLifetimeMinutes));
        log.LogInformation("Audit: password reset requested for user {UserId}", user.Id);

        return generic;
    }

    public async Task<ServiceResult<bool>> ResetPasswordAsync(ResetPasswordRequest req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = TokenHasher.Hash(req.Token);
        var stored = await db.PasswordResetTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash);
        if (stored is null || !stored.IsUsable(now))
            return ServiceResult<bool>.BadRequest(InvalidResetLink);

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is not { IsActive: true })
            return ServiceResult<bool>.BadRequest(InvalidResetLink);

        await using var tx = await db.Database.BeginTransactionAsync();

        // Claim the code atomically so two concurrent submissions cannot both succeed.
        var claimed = await db.PasswordResetTokens
            .Where(t => t.Id == stored.Id && t.UsedAt == null && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now));
        if (claimed == 0)
            return ServiceResult<bool>.BadRequest(InvalidResetLink);

        // Identity runs the password validators and rotates the security stamp (kills access tokens).
        var identityToken = await users.GeneratePasswordResetTokenAsync(user);
        var reset = await users.ResetPasswordAsync(user, identityToken, req.NewPassword);
        if (!reset.Succeeded)
            return ServiceResult<bool>.BadRequest(reset.Errors.Select(e => e.Description).ToArray()); // rollback: code stays usable

        await RevokeAllRefreshTokensAsync(db, user.Id, now);
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await tx.CommitAsync();

        log.LogInformation("Audit: password reset completed for user {UserId}", user.Id);
        return ServiceResult<bool>.Ok(true);
    }

    public async Task<bool> IsSessionValidAsync(Guid userId, string securityStampClaim)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is { IsActive: true }
               && TokenHasher.Hash(user.SecurityStamp) == securityStampClaim;
    }

    internal static Task<int> RevokeAllRefreshTokensAsync(AppDbContext db, Guid userId, DateTime now) =>
        db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));

    private async Task<AuthResponse> IssueTokensAsync(ApplicationUser user, RefreshToken? replacing)
    {
        var roles = (await users.GetRolesAsync(user)).ToArray();
        var (access, accessExpires) = tokens.CreateAccessToken(user, roles);
        var (refresh, entity) = tokens.CreateRefreshToken(user.Id);

        db.RefreshTokens.Add(entity);
        if (replacing is not null)
        {
            replacing.RevokedAt = entity.CreatedAt;
            replacing.ReplacedByTokenId = entity.Id;
        }
        await db.SaveChangesAsync();

        return new AuthResponse(access, accessExpires, refresh, entity.ExpiresAt, ToDto(user, roles));
    }

    private static UserDto ToDto(ApplicationUser u, string[] roles) =>
        new(u.Id, u.Email!, u.DisplayName, roles, u.IsActive);
}
