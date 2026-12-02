using Microsoft.Extensions.Logging;
using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>Used when Email:Enabled is false. Records that an email would have been sent — never its address or body.</summary>
public class LoggingEmailSender(ILogger<LoggingEmailSender> log) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        log.LogInformation("Email sending disabled; skipped {Kind} email to user {RecipientUserId}",
            message.Kind, message.RecipientUserId);
        return Task.CompletedTask;
    }
}
