using Microsoft.Extensions.Options;

namespace TaskTracker.Infrastructure.Email;

/// <summary>Section "App": settings about the client application.</summary>
public class AppOptions
{
    public const string SectionName = "App";

    /// <summary>Absolute http(s) base address of the web app; every link in an email starts with it.</summary>
    public string FrontendBaseUrl { get; set; } = default!;

    /// <summary><see cref="FrontendBaseUrl"/> without a trailing slash.</summary>
    public string BaseUrl => FrontendBaseUrl.TrimEnd('/');
}

/// <summary>How enabled emails leave the API.</summary>
public enum EmailDelivery
{
    /// <summary>Send to the SMTP server in Host/Port (Mailpit, or a real provider).</summary>
    Smtp,

    /// <summary>Write each email as an .eml file into <see cref="EmailOptions.PickupDirectory"/>. Development only: needs no mail server.</summary>
    PickupDirectory,
}

/// <summary>Section "Email": delivery settings.</summary>
public class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>False → emails are only logged (kind + recipient id), never sent.</summary>
    public bool Enabled { get; set; }

    public EmailDelivery Delivery { get; set; } = EmailDelivery.Smtp;

    /// <summary>Folder for <see cref="EmailDelivery.PickupDirectory"/>; relative paths are resolved against the API's content root.</summary>
    public string PickupDirectory { get; set; } = "App_Data/emails";

    public string? Host { get; set; }
    public int Port { get; set; } = 25;
    public bool UseStartTls { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "TaskTracker";

    /// <summary>Total send attempts per message.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Delay after the first failure; later delays are 5× the previous one, capped at 30 s.</summary>
    public int RetryBaseDelayMs { get; set; } = 2000;
}

public class AppOptionsValidator : IValidateOptions<AppOptions>
{
    public ValidateOptionsResult Validate(string? name, AppOptions o) =>
        Uri.TryCreate(o.FrontendBaseUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("App:FrontendBaseUrl must be an absolute http(s) URL.");
}

public class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions o)
    {
        var errors = new List<string>();
        if (o.MaxAttempts < 1) errors.Add("Email:MaxAttempts must be at least 1.");
        if (o.RetryBaseDelayMs < 0) errors.Add("Email:RetryBaseDelayMs cannot be negative.");
        if (o.Enabled)
        {
            if (string.IsNullOrWhiteSpace(o.FromAddress)) errors.Add("Email:FromAddress is required when Email:Enabled is true.");
            if (o.Delivery == EmailDelivery.Smtp)
            {
                if (string.IsNullOrWhiteSpace(o.Host)) errors.Add("Email:Host is required for SMTP delivery.");
                if (o.Port is < 1 or > 65535) errors.Add("Email:Port must be between 1 and 65535.");
            }
            else if (string.IsNullOrWhiteSpace(o.PickupDirectory))
            {
                errors.Add("Email:PickupDirectory is required for PickupDirectory delivery.");
            }
        }
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
