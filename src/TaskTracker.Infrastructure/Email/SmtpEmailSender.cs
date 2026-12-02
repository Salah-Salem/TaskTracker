using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>Sends over SMTP with MailKit (System.Net.Mail.SmtpClient is not recommended for new code).</summary>
public class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var mime = MimeMessages.Build(message, o);

        using var client = new SmtpClient();
        await client.ConnectAsync(o.Host!, o.Port, o.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
        if (!string.IsNullOrEmpty(o.Username))
            await client.AuthenticateAsync(o.Username, o.Password ?? string.Empty, ct);
        await client.SendAsync(new SendRequest(mime), ct);
        await client.DisconnectAsync(quit: true, ct);
    }
}

internal static class MimeMessages
{
    public static MimeMessage Build(EmailMessage message, EmailOptions o)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(o.FromName, o.FromAddress!));
        mime.To.Add(new MailboxAddress(message.ToName, message.ToAddress));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();
        return mime;
    }
}
