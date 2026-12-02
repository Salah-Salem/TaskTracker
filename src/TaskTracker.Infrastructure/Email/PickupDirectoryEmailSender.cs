using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>
/// Development delivery without a mail server: each email becomes an .eml file (open it in Outlook or Windows Mail,
/// or any text editor). The files hold live reset links, so the folder is git-ignored and must never be used in production.
/// </summary>
public class PickupDirectoryEmailSender(IOptions<EmailOptions> options, IHostEnvironment env) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var dir = Path.GetFullPath(Path.Combine(env.ContentRootPath, o.PickupDirectory));
        Directory.CreateDirectory(dir);

        var file = Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{message.Kind}-{Guid.NewGuid():N}.eml");
        await MimeMessages.Build(message, o).WriteToAsync(file, ct);
    }
}
