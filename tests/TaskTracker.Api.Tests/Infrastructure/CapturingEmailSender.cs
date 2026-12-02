using System.Collections.Concurrent;
using TaskTracker.Application.Email;
using TaskTracker.Infrastructure.Email;

namespace TaskTracker.Api.Tests.Infrastructure;

/// <summary>
/// Test double for SMTP: records every message the dispatcher delivers.
/// Sending is asynchronous (background dispatcher), so tests wait with <see cref="WaitForAsync"/>.
/// </summary>
public class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();
    private int _attempts;

    /// <summary>When true every send throws, simulating an SMTP outage.</summary>
    public volatile bool ThrowOnSend;

    public IReadOnlyList<EmailMessage> Sent => _sent.ToArray();

    /// <summary>Send attempts, including failed ones.</summary>
    public int Attempts => Volatile.Read(ref _attempts);

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        Interlocked.Increment(ref _attempts);
        if (ThrowOnSend) throw new InvalidOperationException("Simulated SMTP failure");
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public void Clear()
    {
        _sent.Clear();
        Interlocked.Exchange(ref _attempts, 0);
    }

    /// <summary>Waits until a matching message has been sent and returns it.</summary>
    public async Task<EmailMessage> WaitForAsync(Func<EmailMessage, bool> match, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (true)
        {
            var found = _sent.FirstOrDefault(match);
            if (found is not null) return found;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No matching email was sent. Sent so far: {string.Join(", ", Sent)}");
            await Task.Delay(20);
        }
    }

    /// <summary>Waits until exactly <paramref name="count"/> matching messages have been sent, then makes sure no more follow.</summary>
    public async Task<IReadOnlyList<EmailMessage>> WaitForCountAsync(Func<EmailMessage, bool> match, int count, TimeSpan? settle = null)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (_sent.Count(match) < count && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        await Task.Delay(settle ?? TimeSpan.FromMilliseconds(300));
        return _sent.Where(match).ToList();
    }

    /// <summary>Gives the dispatcher time to run, then returns whatever matched (expected to be empty).</summary>
    public async Task<IReadOnlyList<EmailMessage>> SentAfterSettleAsync(Func<EmailMessage, bool> match, TimeSpan? wait = null)
    {
        await Task.Delay(wait ?? TimeSpan.FromMilliseconds(500));
        return _sent.Where(match).ToList();
    }
}
