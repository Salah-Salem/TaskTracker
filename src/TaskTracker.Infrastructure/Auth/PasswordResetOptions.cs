using Microsoft.Extensions.Options;

namespace TaskTracker.Infrastructure.Auth;

/// <summary>Section "PasswordReset".</summary>
public class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    public int TokenLifetimeMinutes { get; set; } = 60;

    /// <summary>Reset emails allowed per account within <see cref="WindowMinutes"/>; extra requests are silently ignored.</summary>
    public int MaxRequestsPerWindow { get; set; } = 3;

    public int WindowMinutes { get; set; } = 15;
}

public class PasswordResetOptionsValidator : IValidateOptions<PasswordResetOptions>
{
    public ValidateOptionsResult Validate(string? name, PasswordResetOptions o) =>
        o is { TokenLifetimeMinutes: > 0, MaxRequestsPerWindow: > 0, WindowMinutes: > 0 }
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("PasswordReset settings must all be greater than zero.");
}
