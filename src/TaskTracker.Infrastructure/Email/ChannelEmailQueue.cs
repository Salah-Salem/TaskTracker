using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>
/// Bounded in-memory queue between request handlers and <see cref="EmailDispatcher"/>.
/// Messages still queued when the process stops are lost (accepted POC trade-off, research.md R3).
/// </summary>
public class ChannelEmailQueue(ILogger<ChannelEmailQueue> log) : IEmailQueue
{
    public const int Capacity = 1000;

    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // with TryWrite this means "reject when full" (we log + drop)
            SingleReader = true,
        });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public bool TryEnqueue(EmailMessage message)
    {
        if (_channel.Writer.TryWrite(message)) return true;

        log.LogWarning("Email queue full; dropped {Kind} email to user {RecipientUserId}", message.Kind, message.RecipientUserId);
        return false;
    }
}
