namespace TaskTracker.Application.Email;

/// <summary>
/// Hands an email to the background dispatcher. Never blocks and never throws:
/// sending happens off the request path, so a mail outage cannot fail the caller's action.
/// Call it only after the triggering change has been saved.
/// </summary>
public interface IEmailQueue
{
    /// <returns>False when the queue is full and the message was dropped (already logged).</returns>
    bool TryEnqueue(EmailMessage message);
}
