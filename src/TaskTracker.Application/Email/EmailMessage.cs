namespace TaskTracker.Application.Email;

public enum EmailKind { PasswordReset, TaskAssigned, TaskUnassigned }

/// <summary>
/// One outgoing email. Lives only in the in-process queue (never persisted).
/// The address and bodies may hold secrets (reset links), so they are never logged —
/// <see cref="ToString"/> deliberately leaves them out.
/// </summary>
public sealed record EmailMessage(
    EmailKind Kind,
    Guid RecipientUserId,
    string ToAddress,
    string ToName,
    string Subject,
    string TextBody,
    string HtmlBody,
    Guid? RelatedTaskId = null)
{
    public override string ToString() =>
        $"EmailMessage {{ Kind = {Kind}, RecipientUserId = {RecipientUserId}, RelatedTaskId = {RelatedTaskId} }}";
}
