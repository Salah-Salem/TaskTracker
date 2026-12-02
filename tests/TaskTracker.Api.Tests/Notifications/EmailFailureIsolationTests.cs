using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;
using TaskTracker.Api.Tests.Auth;
using TaskTracker.Api.Tests.Infrastructure;
using TaskTracker.Application.Email;

namespace TaskTracker.Api.Tests.Notifications;

/// <summary>Records every log event at every level, rendered message plus property values.</summary>
public class CapturingLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyList<string> Lines => _lines.ToArray();

    public void Emit(LogEvent e)
    {
        _lines.Enqueue(e.RenderMessage());
        foreach (var p in e.Properties) _lines.Enqueue($"{p.Key}={p.Value}");
        if (e.Exception is not null) _lines.Enqueue(e.Exception.ToString());
    }
}

/// <summary>Full-verbosity logging into <see cref="CapturingLogSink"/>.</summary>
public class LogCapturingFactory : TaskTrackerWebAppFactory
{
    public CapturingLogSink Logs { get; } = new();

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraSettings =>
    [
        new("Serilog:MinimumLevel:Default", "Verbose"),
        new("Serilog:MinimumLevel:Override:Microsoft.AspNetCore", "Verbose"),
        new("Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore", "Verbose"),
    ];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s => s.AddSingleton<ILogEventSink>(Logs));
    }
}

/// <summary>
/// Serilog routes application ILogger&lt;T&gt; calls through the static Log.Logger, which each test host replaces
/// when it starts. Running this class alone guarantees the static logger is this fixture's, so the sink sees everything.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class LogCaptureCollection
{
    public const string Name = "Log capture (not parallel)";
}

/// <summary>Spec 002 SC-007 (mail outage never fails an action) and SC-008 (no secrets in logs).</summary>
[Collection(LogCaptureCollection.Name)]
public class EmailFailureIsolationTests(LogCapturingFactory factory) : IClassFixture<LogCapturingFactory>
{
    [Fact]
    public async Task Actions_Succeed_And_Secrets_Stay_Out_Of_Logs_When_Every_Send_Fails()
    {
        factory.Emails.ThrowOnSend = true;
        try
        {
            var p = await factory.CreateProjectWithCastAsync();

            var create = await p.Alice.PostAsJsonAsync(p.Tasks, new { title = "Sent into the void", assigneeId = p.BobId });
            create.StatusCode.Should().Be(HttpStatusCode.Created);
            var task = await create.DataAsync<TaskTracker.Application.Tasks.TaskDto>();

            (await p.Alice.PatchAsJsonAsync($"{p.Tasks}/{task.Id}", new { assigneeId = p.AliceId }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            var client = factory.CreateClient();
            var (email, _) = await client.RegisterAndLoginAsync();
            (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email }))
                .StatusCode.Should().Be(HttpStatusCode.Accepted);

            // Each message is attempted MaxAttempts (3) times and then given up — never retried forever.
            await WaitUntilAsync(() => factory.Emails.Attempts >= 3 * 3);
            factory.Logs.Lines.Should().Contain(l => l.Contains("failed after 3 attempts"));
            factory.Emails.Sent.Should().BeEmpty();
        }
        finally
        {
            factory.Emails.ThrowOnSend = false;
        }
    }

    [Fact]
    public async Task A_Full_Reset_Flow_Never_Logs_The_Code_The_Password_Or_The_Address()
    {
        const string newPassword = "Sup3rSecretNewPw!";
        var client = factory.CreateClient();
        var (email, auth) = await client.RegisterAndLoginAsync();

        (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email })).EnsureSuccessStatusCode();
        var mail = await factory.Emails.WaitForAsync(m => m.Kind == EmailKind.PasswordReset && m.RecipientUserId == auth.User.Id);
        var token = PasswordResetTests.ExtractToken(mail);
        (await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.LoginAsync(email, newPassword)).EnsureSuccessStatusCode();
        await Task.Delay(200); // let the dispatcher log the delivery

        var logs = factory.Logs.Lines;
        logs.Should().Contain(l => l.Contains("password reset completed")); // the sink really captured this flow
        logs.Should().NotContain(l => l.Contains(token), "the reset code must never be logged");
        logs.Should().NotContain(l => l.Contains(newPassword), "passwords must never be logged");
        logs.Should().NotContain(l => l.Contains(email, StringComparison.OrdinalIgnoreCase), "recipient addresses must never be logged");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        condition().Should().BeTrue("the dispatcher should have finished its attempts");
    }
}
