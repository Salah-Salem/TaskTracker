namespace TaskTracker.Application.Auth;

// Request records override ToString(): ASP.NET Core logs action arguments at Trace level using it,
// and these carry passwords, tokens and email addresses that must never reach a log.

public record RegisterRequest(string Email, string Password, string DisplayName)
{
    public override string ToString() => $"RegisterRequest {{ DisplayName = {DisplayName} }}";
}

public record LoginRequest(string Email, string Password)
{
    public override string ToString() => "LoginRequest { *** }";
}

public record RefreshRequest(string RefreshToken)
{
    public override string ToString() => "RefreshRequest { *** }";
}

public record ForgotPasswordRequest(string Email)
{
    public override string ToString() => "ForgotPasswordRequest { *** }";
}

/// <summary>Always the same generic message, whether or not the email has an account.</summary>
public record ForgotPasswordResponse(string Message);

/// <param name="Token">The code from the reset link (<c>/auth/reset-password?token=…</c>).</param>
public record ResetPasswordRequest(string Token, string NewPassword)
{
    public override string ToString() => "ResetPasswordRequest { *** }";
}

/// <param name="AccessToken">JWT, 15 min.</param>
/// <param name="RefreshToken">Opaque, single-use, 7 days. Exchange at POST /api/auth/refresh.</param>
public record AuthResponse(
    string AccessToken, DateTime ExpiresAtUtc,
    string RefreshToken, DateTime RefreshTokenExpiresAtUtc,
    UserDto User)
{
    public override string ToString() => $"AuthResponse {{ User = {User.Id} }}";
}

public record UserDto(Guid Id, string Email, string DisplayName, string[] Roles, bool IsActive);
