using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>Delivers one message. Called only by <see cref="EmailDispatcher"/>; may throw on failure.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}
