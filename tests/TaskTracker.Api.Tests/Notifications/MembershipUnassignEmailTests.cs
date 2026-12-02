using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TaskTracker.Api.Tests.Infrastructure;
using TaskTracker.Application.Email;
using F = TaskTracker.Api.Tests.Infrastructure.TaskTrackerWebAppFactory;

namespace TaskTracker.Api.Tests.Notifications;

/// <summary>
/// Spec 002, User Story 3 scenario 4: losing assignments because of a membership change
/// sends one removal email per affected task.
/// </summary>
public class MembershipUnassignEmailTests(F factory) : IClassFixture<F>
{
    [Fact]
    public async Task Demoting_To_Viewer_Sends_One_Removal_Email_Per_Task_With_The_Role_Reason()
    {
        var p = await factory.CreateProjectWithCastAsync("Mobile App");
        var t1 = await p.CreateTaskAsync(p.Alice, new { title = "Splash screen", assigneeId = p.BobId });
        var t2 = await p.CreateTaskAsync(p.Alice, new { title = "Push notifications", assigneeId = p.BobId });
        var ids = new[] { t1.Id, t2.Id };

        (await p.Alice.PatchAsJsonAsync($"{p.Url}/members/{p.BobId}", new { role = "Viewer" })).EnsureSuccessStatusCode();

        var removed = await factory.Emails.WaitForCountAsync(m => IsRemovalFor(m, ids), 2);
        removed.Should().HaveCount(2);
        removed.Should().OnlyContain(m => m.RecipientUserId == p.BobId);
        removed.Select(m => m.RelatedTaskId).Should().BeEquivalentTo(ids.Cast<Guid?>());
        removed.Should().OnlyContain(m => m.TextBody.Contains("because your role in Mobile App changed"));
        removed.Should().OnlyContain(m => !m.TextBody.Contains("?task=")); // a Viewer can't act on the task → no link
    }

    [Fact]
    public async Task Removing_From_The_Project_Sends_One_Removal_Email_Per_Task_Without_A_Link()
    {
        var p = await factory.CreateProjectWithCastAsync("Data Platform");
        var t1 = await p.CreateTaskAsync(p.Alice, new { title = "Schema review", assigneeId = p.BobId });
        var t2 = await p.CreateTaskAsync(p.Alice, new { title = "Backfill job", assigneeId = p.BobId });
        var ids = new[] { t1.Id, t2.Id };

        (await p.Alice.DeleteAsync($"{p.Url}/members/{p.BobId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var removed = await factory.Emails.WaitForCountAsync(m => IsRemovalFor(m, ids), 2);
        removed.Should().HaveCount(2);
        removed.Should().OnlyContain(m => m.RecipientUserId == p.BobId);
        removed.Should().OnlyContain(m => m.TextBody.Contains("because you were removed from Data Platform"));
        removed.Should().OnlyContain(m => !m.TextBody.Contains("?task="));
        removed.Should().OnlyContain(m => m.TextBody.Contains("Alice"));
    }

    [Fact]
    public async Task Removing_A_Member_Without_Assignments_Sends_Nothing()
    {
        var p = await factory.CreateProjectWithCastAsync("Quiet Project"); // name unique within this class
        var unrelated = await p.CreateTaskAsync(p.Alice, new { title = "Owner's own task", assigneeId = p.AliceId });

        (await p.Alice.DeleteAsync($"{p.Url}/members/{p.BobId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await factory.Emails.SentAfterSettleAsync(m => m.RecipientUserId == p.BobId && m.TextBody.Contains("Quiet Project")))
            .Should().BeEmpty();
        (await factory.Emails.SentAfterSettleAsync(m => m.RelatedTaskId == unrelated.Id)).Should().BeEmpty();
    }

    private static bool IsRemovalFor(EmailMessage m, Guid[] taskIds) =>
        m.Kind == EmailKind.TaskUnassigned && m.RelatedTaskId is { } id && taskIds.Contains(id);
}
