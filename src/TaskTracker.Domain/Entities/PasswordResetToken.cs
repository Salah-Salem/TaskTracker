namespace TaskTracker.Domain.Entities;

/// <summary>
/// A single-use, expiring password-reset code issued to one user.
/// Only the SHA-256 of the code is stored; the raw code exists only in the email link.
/// </summary>
public class PasswordResetToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;

    /// <summary>SHA-256 of the raw code, base64 (TokenHasher, same as refresh tokens); column max 64.</summary>
    public string TokenHash { get; set; } = default!;

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    /// <summary>Set when a reset completed with this code.</summary>
    public DateTime? UsedAt { get; set; }

    /// <summary>Set when a newer code was issued for the same user (superseded).</summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>Not used, not superseded, not expired. The service separately checks that the user is active.</summary>
    public bool IsUsable(DateTime utcNow) => UsedAt is null && RevokedAt is null && ExpiresAt > utcNow;
}
