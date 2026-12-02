using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskTracker.Application.Email;
using TaskTracker.Domain.Enums;
using TaskTracker.Infrastructure.Persistence;

namespace TaskTracker.Infrastructure.Email;

/// <summary>
/// Turns task assignee changes into emails (research.md R8). Holds the skip rules in one place:
/// no email to the person who made the change, and none to deactivated accounts.
/// Call only after the change is saved. Never throws: a notification problem must not fail the caller (FR-018).
/// </summary>
public interface ITaskAssignmentNotifier
{
    Task NotifyAssignedAsync(Guid taskId, Guid recipientUserId, Guid actorUserId);

    Task NotifyUnassignedAsync(Guid taskId, Guid recipientUserId, Guid actorUserId, UnassignReason reason);
}

public class TaskAssignmentNotifier(
    AppDbContext db,
    IEmailQueue queue,
    IOptions<AppOptions> app,
    ILogger<TaskAssignmentNotifier> log) : ITaskAssignmentNotifier
{
    public Task NotifyAssignedAsync(Guid taskId, Guid recipientUserId, Guid actorUserId) =>
        NotifyAsync(EmailKind.TaskAssigned, taskId, recipientUserId, actorUserId,
            (task, ctx) => EmailTemplates.TaskAssigned(ctx, task.Priority.ToString(), task.DueDate));

    public Task NotifyUnassignedAsync(Guid taskId, Guid recipientUserId, Guid actorUserId, UnassignReason reason) =>
        NotifyAsync(EmailKind.TaskUnassigned, taskId, recipientUserId, actorUserId,
            // Link only while the recipient can still work on the task (Owner/Member).
            (task, ctx) => EmailTemplates.TaskUnassigned(ctx, reason, includeLink: task.RecipientRole is ProjectRole.Owner or ProjectRole.Member));

    private async Task NotifyAsync(
        EmailKind kind, Guid taskId, Guid recipientUserId, Guid actorUserId,
        Func<TaskRow, TaskEmailContext, EmailMessage> build)
    {
        if (recipientUserId == actorUserId) return; // never email someone about their own change
        try
        {
            // Query filters hide deleted tasks/projects, so nothing is sent about them.
            var task = await db.Tasks.AsNoTracking()
                .Where(t => t.Id == taskId)
                .Select(t => new TaskRow(
                    t.Title, t.Priority, t.DueDate, t.ProjectId, t.Project.Name,
                    t.Project.Members.Where(m => m.UserId == recipientUserId).Select(m => (ProjectRole?)m.Role).FirstOrDefault()))
                .SingleOrDefaultAsync();
            if (task is null) return;

            var people = await db.Users.AsNoTracking()
                .Where(u => u.Id == recipientUserId || u.Id == actorUserId)
                .Select(u => new { u.Id, u.Email, u.DisplayName, u.IsActive })
                .ToListAsync();
            var recipient = people.SingleOrDefault(u => u.Id == recipientUserId);
            if (recipient is not { IsActive: true } || string.IsNullOrEmpty(recipient.Email)) return;
            var actorName = people.SingleOrDefault(u => u.Id == actorUserId)?.DisplayName ?? "Someone";

            var context = new TaskEmailContext(taskId, task.Title, task.ProjectId, task.ProjectName,
                recipient.Id, recipient.Email, recipient.DisplayName, actorName, app.Value.BaseUrl);
            queue.TryEnqueue(build(task, context));
        }
        catch (Exception ex)
        {
            log.LogError("Could not queue {Kind} email for task {TaskId} to user {RecipientUserId} ({Error})",
                kind, taskId, recipientUserId, ex.GetType().Name);
        }
    }

    private sealed record TaskRow(
        string Title, TaskPriority Priority, DateOnly? DueDate, Guid ProjectId, string ProjectName, ProjectRole? RecipientRole);
}
