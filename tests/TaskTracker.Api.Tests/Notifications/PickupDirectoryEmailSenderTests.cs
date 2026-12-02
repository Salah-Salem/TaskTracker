using FluentAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TaskTracker.Application.Email;
using TaskTracker.Infrastructure.Email;

namespace TaskTracker.Api.Tests.Notifications;

/// <summary>Development delivery without a mail server: emails land as .eml files.</summary>
public class PickupDirectoryEmailSenderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tt-pickup-{Guid.NewGuid():N}");

    [Fact]
    public async Task Writes_One_Eml_File_Per_Email_Under_The_Content_Root()
    {
        var options = Options.Create(new EmailOptions
        {
            Enabled = true,
            Delivery = EmailDelivery.PickupDirectory,
            PickupDirectory = "App_Data/emails",
            FromAddress = "no-reply@tasktracker.local",
        });
        var sender = new PickupDirectoryEmailSender(options, new FakeEnv(_root));
        var message = new EmailMessage(EmailKind.PasswordReset, Guid.NewGuid(), "bob@example.com", "Bob",
            "Reset your TaskTracker password", "Open http://localhost:3000/auth/reset-password?token=abc", "<p>html</p>");

        await sender.SendAsync(message, CancellationToken.None);

        var files = Directory.GetFiles(Path.Combine(_root, "App_Data", "emails"), "*.eml");
        files.Should().ContainSingle().Which.Should().Contain("PasswordReset");
        var content = await File.ReadAllTextAsync(files[0]);
        content.Should().Contain("Subject: Reset your TaskTracker password")
            .And.Contain("To: Bob <bob@example.com>")
            .And.Contain("/auth/reset-password?token=abc");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeEnv(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "TaskTracker.Api";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
