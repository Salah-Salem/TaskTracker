using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskTracker.Application.Email;

namespace TaskTracker.Infrastructure.Email;

/// <summary>
/// Drains <see cref="ChannelEmailQueue"/> and delivers each message with retries.
/// Logs carry only the kind and recipient user id — never the address or body (they may contain a reset link).
/// </summary>
public class EmailDispatcher(
    ChannelEmailQueue queue,
    IServiceScopeFactory scopes,
    IOptions<EmailOptions> options,
    ILogger<EmailDispatcher> log) : BackgroundService
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await WarnIfSmtpUnreachableAsync(stoppingToken);
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
                await DeliverAsync(message, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }

    /// <summary>
    /// Requests never surface email failures (they are asynchronous, and forgot-password always answers 202),
    /// so say loudly at startup when the configured SMTP server cannot even be reached.
    /// </summary>
    private async Task WarnIfSmtpUnreachableAsync(CancellationToken ct)
    {
        var o = options.Value;
        if (o is not { Enabled: true, Delivery: EmailDelivery.Smtp } || string.IsNullOrWhiteSpace(o.Host)) return;
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await tcp.ConnectAsync(o.Host, o.Port, timeout.Token);
            log.LogInformation("Email: SMTP server {Host}:{Port} is reachable", o.Host, o.Port);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(
                "Email: SMTP server {Host}:{Port} is NOT reachable. Emails (password reset, task assignment) will fail until it is " +
                "started. For local development run Mailpit, or set Email:Delivery to PickupDirectory to write .eml files instead.",
                o.Host, o.Port);
        }
    }

    private async Task DeliverAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var delay = TimeSpan.FromMilliseconds(o.RetryBaseDelayMs);

        for (var attempt = 1; attempt <= o.MaxAttempts; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message, ct);
                log.LogInformation("Email {Kind} to user {RecipientUserId} sent", message.Kind, message.RecipientUserId);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < o.MaxAttempts)
            {
                log.LogWarning("Email {Kind} to user {RecipientUserId} failed on attempt {Attempt} ({Error}); retrying",
                    message.Kind, message.RecipientUserId, attempt, ex.GetType().Name);
                if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 5, MaxDelay.Ticks));
            }
            catch (Exception ex)
            {
                // Exception type only: messages from SMTP libraries can echo addresses.
                log.LogError("Email {Kind} to user {RecipientUserId} failed after {Attempts} attempts ({Error})",
                    message.Kind, message.RecipientUserId, attempt, ex.GetType().Name);
            }
        }
    }
}
