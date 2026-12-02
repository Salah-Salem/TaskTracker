using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TaskTracker.Api.Tests.Infrastructure;
using TaskTracker.Application.Email;
using TaskTracker.Application.Tasks;
using TaskTracker.Domain.Entities;
using F = TaskTracker.Api.Tests.Infrastructure.TaskTrackerWebAppFactory;

namespace TaskTracker.Api.Tests.Notifications;

/// <summary>
/// Spec 002, User Story 2 (assigned email) and User Story 3 scenarios 1–3 (removed email).
/// Each test uses its own project; emails are matched by task id so tests never see each other's mail.
/// </summary>
public class TaskAssignmentEmailTests(F factory) : IClassFixture<F>
{
    // ---------- User Story 2: assigned ----------

    [Fact]
    public async Task Creating_A_Task_Assigned_To_Bob_Emails_Bob_Once_With_The_Details()
    {
        var p = await factory.CreateProjectWithCastAsync("Website Relaunch");

        var task = await p.CreateTaskAsync(p.Alice, new { title = "Write release notes", priority = "High", assigneeId = p.BobId, dueDate = "2030-01-15" });

        var mails = await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 1);
        var mail = mails.Should().ContainSingle().Subject;
        mail.Kind.Should().Be(EmailKind.TaskAssigned);
        mail.RecipientUserId.Should().Be(p.BobId);
        mail.ToAddress.Should().Be(F.BobEmail);
        mail.Subject.Should().Be("You were assigned: Write release notes");
        mail.TextBody.Should().Contain("Write release notes")
            .And.Contain("Website Relaunch")
            .And.Contain("Alice")
            .And.Contain("High")
            .And.Contain("2030-01-15")
            .And.Contain($"{F.FrontendBaseUrl}/admin/projects/{p.ProjectId}?task={task.Id}");
    }

    [Fact]
    public async Task Assigning_An_Unassigned_Task_Emails_The_New_Assignee()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Unassigned at first" });

        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = p.BobId })).EnsureSuccessStatusCode();

        var mail = (await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 1)).Should().ContainSingle().Subject;
        mail.Kind.Should().Be(EmailKind.TaskAssigned);
        mail.RecipientUserId.Should().Be(p.BobId);
        mail.TextBody.Should().Contain("No due date");
    }

    [Fact]
    public async Task Edits_That_Do_Not_Change_The_Assignee_Send_Nothing()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Stable", assigneeId = p.BobId });
        await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 1);

        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { title = "Stable (renamed)" })).EnsureSuccessStatusCode();
        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = p.BobId })).EnsureSuccessStatusCode(); // same value

        (await factory.Emails.SentAfterSettleAsync(m => IsFor(m, task.Id))).Should().ContainSingle(); // only the original
    }

    [Fact]
    public async Task Assigning_Yourself_Sends_No_Email()
    {
        var p = await factory.CreateProjectWithCastAsync();

        var created = await p.CreateTaskAsync(p.Alice, new { title = "Mine", assigneeId = p.AliceId });
        var patched = await p.CreateTaskAsync(p.Bob, new { title = "Also mine" });
        (await p.Bob.PatchAsJsonAsync(TaskUrl(p, patched), new { assigneeId = p.BobId })).EnsureSuccessStatusCode();

        (await factory.Emails.SentAfterSettleAsync(m => IsFor(m, created.Id) || IsFor(m, patched.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task Rejected_Assignments_Send_No_Email()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Guarded" });

        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = p.CarolId })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = p.DaveId })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await p.Alice.PostAsJsonAsync(p.Tasks, new { title = "Rejected", assigneeId = p.DaveId })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await factory.Emails.SentAfterSettleAsync(m => m.RecipientUserId == p.CarolId || m.RecipientUserId == p.DaveId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Deactivated_Assignee_Gets_No_Email()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var (memberId, _) = await AddFreshMemberAsync(p);
        await SetActiveAsync(memberId, false);

        var task = await p.CreateTaskAsync(p.Alice, new { title = "For an inactive member", assigneeId = memberId });

        (await factory.Emails.SentAfterSettleAsync(m => IsFor(m, task.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task User_Supplied_Text_Is_Html_Encoded()
    {
        var p = await factory.CreateProjectWithCastAsync();

        var task = await p.CreateTaskAsync(p.Alice, new { title = "<script>alert(1)</script>", assigneeId = p.BobId });

        var mail = await factory.Emails.WaitForAsync(m => IsFor(m, task.Id));
        mail.HtmlBody.Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }

    // ---------- User Story 3 (scenarios 1–3): removed ----------

    [Fact]
    public async Task Clearing_The_Assignee_Emails_The_Previous_Assignee()
    {
        var p = await factory.CreateProjectWithCastAsync("Billing");
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Invoice export", assigneeId = p.BobId });

        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = (Guid?)null })).EnsureSuccessStatusCode();

        var removed = await factory.Emails.WaitForAsync(m => IsFor(m, task.Id) && m.Kind == EmailKind.TaskUnassigned);
        removed.RecipientUserId.Should().Be(p.BobId);
        removed.Subject.Should().Be("You were removed from: Invoice export");
        removed.TextBody.Should().Contain("Invoice export").And.Contain("Billing").And.Contain("Alice")
            .And.Contain($"{F.FrontendBaseUrl}/admin/projects/{p.ProjectId}?task={task.Id}") // still a member → link
            .And.NotContain("because");
    }

    [Fact]
    public async Task Reassigning_Emails_The_Old_And_The_New_Assignee()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var (otherId, _) = await AddFreshMemberAsync(p);
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Hand over", assigneeId = p.BobId });

        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = otherId })).EnsureSuccessStatusCode();

        var mails = await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 3);
        mails.Select(m => (m.Kind, m.RecipientUserId)).Should().BeEquivalentTo(new[]
        {
            (EmailKind.TaskAssigned, p.BobId),   // on create
            (EmailKind.TaskUnassigned, p.BobId), // reassigned away
            (EmailKind.TaskAssigned, otherId),
        });
    }

    [Fact]
    public async Task Reassigning_To_Yourself_Emails_Only_The_Previous_Assignee()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Taking it back", assigneeId = p.BobId });

        (await p.Alice.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = p.AliceId })).EnsureSuccessStatusCode();

        var mails = await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 2);
        mails.Should().NotContain(m => m.RecipientUserId == p.AliceId);
        mails.Should().ContainSingle(m => m.Kind == EmailKind.TaskUnassigned && m.RecipientUserId == p.BobId);
    }

    [Fact]
    public async Task Removing_Yourself_Sends_No_Email()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Dropping this", assigneeId = p.BobId });
        await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 1);

        (await p.Bob.PatchAsJsonAsync(TaskUrl(p, task), new { assigneeId = (Guid?)null })).EnsureSuccessStatusCode();

        (await factory.Emails.SentAfterSettleAsync(m => IsFor(m, task.Id) && m.Kind == EmailKind.TaskUnassigned)).Should().BeEmpty();
    }

    [Fact]
    public async Task Deleting_A_Task_Sends_No_Email()
    {
        var p = await factory.CreateProjectWithCastAsync();
        var task = await p.CreateTaskAsync(p.Alice, new { title = "Doomed", assigneeId = p.BobId });
        await factory.Emails.WaitForCountAsync(m => IsFor(m, task.Id), 1);

        (await p.Alice.DeleteAsync(TaskUrl(p, task))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await factory.Emails.SentAfterSettleAsync(m => IsFor(m, task.Id))).Should().ContainSingle(); // only the assignment
    }

    // ---------- helpers ----------

    private static string TaskUrl(ProjectFixture p, TaskDto task) => $"{p.Tasks}/{task.Id}";

    internal static bool IsFor(EmailMessage m, Guid taskId) => m.RelatedTaskId == taskId;

    /// <summary>Registers a new user and adds them to the project as a Member.</summary>
    private async Task<(Guid Id, string Email)> AddFreshMemberAsync(ProjectFixture p)
    {
        var client = factory.CreateClient();
        var (email, auth) = await client.RegisterAndLoginAsync();
        (await p.Alice.PostAsJsonAsync($"{p.Url}/members", new { email, role = "Member" })).EnsureSuccessStatusCode();
        return (auth.User.Id, email);
    }

    private async Task SetActiveAsync(Guid userId, bool active)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByIdAsync(userId.ToString()))!;
        user.IsActive = active;
        await users.UpdateAsync(user);
    }
}
