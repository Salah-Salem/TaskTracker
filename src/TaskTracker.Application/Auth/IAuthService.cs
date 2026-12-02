using TaskTracker.Application.Common;

namespace TaskTracker.Application.Auth;

public interface IAuthService
{
    Task<ServiceResult<UserDto>> RegisterAsync(RegisterRequest request);
    Task<ServiceResult<AuthResponse>> LoginAsync(LoginRequest request);

    /// <summary>Exchanges a refresh token for a new pair. The presented token is revoked (rotation).</summary>
    Task<ServiceResult<AuthResponse>> RefreshAsync(RefreshRequest request);

    /// <summary>Rotates the security stamp and revokes every refresh token: all sessions end.</summary>
    Task LogoutAsync(Guid userId);

    Task<UserDto?> GetUserAsync(Guid userId);

    /// <summary>
    /// Emails a reset link when the address belongs to an active account (within the per-account limit).
    /// Always succeeds with the same generic message so callers cannot tell whether an account exists.
    /// </summary>
    Task<ServiceResult<ForgotPasswordResponse>> ForgotPasswordAsync(ForgotPasswordRequest request);

    /// <summary>Sets a new password from a valid reset code, then ends every session and clears any lockout.</summary>
    Task<ServiceResult<bool>> ResetPasswordAsync(ResetPasswordRequest request);

    /// <summary>Per-request check behind every JWT: the user exists, is active, and the token's stamp is current.</summary>
    Task<bool> IsSessionValidAsync(Guid userId, string securityStampClaim);
}
