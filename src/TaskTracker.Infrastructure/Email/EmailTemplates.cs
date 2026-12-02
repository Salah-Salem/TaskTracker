using System.Text.Encodings.Web;
using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>Why someone lost a task assignment; drives the reason line in the removal email.</summary>
public enum UnassignReason
{
    /// <summary>A contributor cleared or replaced the assignee.</summary>
    Manual,
    /// <summary>Automatic: the assignee was demoted to Viewer.</summary>
    RoleChanged,
    /// <summary>Automatic: the assignee was removed from the project.</summary>
    RemovedFromProject,
}

/// <summary>Everything a task email needs to know about the task, its project and the people involved.</summary>
public sealed record TaskEmailContext(
    Guid TaskId, string TaskTitle, Guid ProjectId, string ProjectName,
    Guid RecipientId, string RecipientEmail, string RecipientName,
    string ActorName, string FrontendBaseUrl);

/// <summary>
/// Builds the outgoing emails (contracts/emails.md). Every user-supplied value is HTML-encoded in the
/// HTML part, and subjects are stripped of line breaks.
/// </summary>
public static class EmailTemplates
{
    private static readonly HtmlEncoder Html = HtmlEncoder.Default;

    public static EmailMessage PasswordReset(
        Guid userId, string toAddress, string displayName, string frontendBaseUrl, string code, int lifetimeMinutes)
    {
        var link = $"{frontendBaseUrl}/auth/reset-password?token={Uri.EscapeDataString(code)}";
        var expiry = $"This link expires in {lifetimeMinutes} minutes and can be used once.";
        const string ignore = "If you didn't request this, you can ignore this email.";

        var text = $"""
            Hi {displayName},

            We received a request to reset your TaskTracker password. Open this link to choose a new one:

            {link}

            {expiry}
            {ignore}
            """;

        var html = $"""
            <p>Hi {Html.Encode(displayName)},</p>
            <p>We received a request to reset your TaskTracker password.</p>
            <p><a href="{Html.Encode(link)}">Choose a new password</a></p>
            <p>{expiry}<br>{ignore}</p>
            """;

        return new EmailMessage(EmailKind.PasswordReset, userId, toAddress, displayName,
            Subject("Reset your TaskTracker password"), text, html);
    }

    public static EmailMessage TaskAssigned(TaskEmailContext c, string priority, DateOnly? dueDate)
    {
        var link = TaskLink(c);
        var due = dueDate?.ToString("yyyy-MM-dd") ?? "No due date";

        var text = $"""
            Hi {c.RecipientName},

            {c.ActorName} assigned you a task in {c.ProjectName}.

            Task:     {c.TaskTitle}
            Priority: {priority}
            Due date: {due}

            Open the task: {link}
            """;

        var html = $"""
            <p>Hi {Html.Encode(c.RecipientName)},</p>
            <p>{Html.Encode(c.ActorName)} assigned you a task in <strong>{Html.Encode(c.ProjectName)}</strong>.</p>
            <table>
              <tr><td>Task</td><td><strong>{Html.Encode(c.TaskTitle)}</strong></td></tr>
              <tr><td>Priority</td><td>{Html.Encode(priority)}</td></tr>
              <tr><td>Due date</td><td>{Html.Encode(due)}</td></tr>
            </table>
            <p><a href="{Html.Encode(link)}">Open the task</a></p>
            """;

        return new EmailMessage(EmailKind.TaskAssigned, c.RecipientId, c.RecipientEmail, c.RecipientName,
            Subject($"You were assigned: {Shorten(c.TaskTitle)}"), text, html, c.TaskId);
    }

    /// <param name="includeLink">False when the recipient can no longer act on the task (removed, or now a Viewer).</param>
    public static EmailMessage TaskUnassigned(TaskEmailContext c, UnassignReason reason, bool includeLink)
    {
        var why = reason switch
        {
            UnassignReason.RoleChanged => $" because your role in {c.ProjectName} changed",
            UnassignReason.RemovedFromProject => $" because you were removed from {c.ProjectName}",
            _ => string.Empty,
        };
        var link = TaskLink(c);

        var text = $"""
            Hi {c.RecipientName},

            {c.ActorName} removed you from a task in {c.ProjectName}{why}.

            Task: {c.TaskTitle}
            """ + (includeLink ? $"\n\nOpen the task: {link}" : string.Empty) + "\n";

        var html = $"""
            <p>Hi {Html.Encode(c.RecipientName)},</p>
            <p>{Html.Encode(c.ActorName)} removed you from a task in <strong>{Html.Encode(c.ProjectName)}</strong>{Html.Encode(why)}.</p>
            <p>Task: <strong>{Html.Encode(c.TaskTitle)}</strong></p>
            """ + (includeLink ? $"\n<p><a href=\"{Html.Encode(link)}\">Open the task</a></p>" : string.Empty);

        return new EmailMessage(EmailKind.TaskUnassigned, c.RecipientId, c.RecipientEmail, c.RecipientName,
            Subject($"You were removed from: {Shorten(c.TaskTitle)}"), text, html, c.TaskId);
    }

    /// <summary>The Next.js project page opens the task detail view from the <c>task</c> query parameter.</summary>
    private static string TaskLink(TaskEmailContext c) => $"{c.FrontendBaseUrl}/admin/projects/{c.ProjectId}?task={c.TaskId}";

    /// <summary>No CR/LF in subjects (header injection) and a sane length.</summary>
    internal static string Subject(string value) =>
        value.Replace("\r", " ").Replace("\n", " ").Trim();

    /// <summary>Truncates a title for a subject line.</summary>
    internal static string Shorten(string value, int max = 100) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";
}
