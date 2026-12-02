using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskTracker.Api.Tests.Infrastructure;
using TaskTracker.Application.Auth;
using TaskTracker.Application.Email;
using TaskTracker.Domain.Entities;
using TaskTracker.Infrastructure.Persistence;

namespace TaskTracker.Api.Tests.Auth;

/// <summary>Spec 002, User Story 1: reset a forgotten password by email.</summary>
public class PasswordResetTests(TaskTrackerWebAppFactory factory) : IClassFixture<TaskTrackerWebAppFactory>
{
    private const string GenericMessage = "If an account exists for that email, a reset link has been sent.";
    private const string InvalidLink = "Invalid or expired reset link";
    private const string NewPassword = "N3wPassw0rd!";

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Request_For_Active_Account_Returns_202_And_Emails_A_Reset_Link()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();

        var res = await ForgotAsync(email.ToUpperInvariant()); // matched case-insensitively

        res.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await res.ReadEnvelopeAsync<ForgotPasswordResponse>()).Data!.Message.Should().Be(GenericMessage);

        var mail = await WaitForResetEmailAsync(auth.User.Id);
        mail.ToAddress.Should().Be(email);
        mail.Subject.Should().Be("Reset your TaskTracker password");
        mail.TextBody.Should().Contain($"{TaskTrackerWebAppFactory.FrontendBaseUrl}/auth/reset-password?token=")
            .And.Contain("60 minutes");
        ExtractToken(mail).Should().HaveLength(43);
    }

    [Fact]
    public async Task Unknown_And_Deactivated_Emails_Get_The_Identical_Response_And_No_Email()
    {
        var (activeEmail, _) = await _client.RegisterAndLoginAsync();
        var (inactiveEmail, inactive) = await _client.RegisterAndLoginAsync();
        await WithUserAsync(inactiveEmail, u => u.IsActive = false);

        var active = await ForgotAsync(activeEmail);
        var unknown = await ForgotAsync(AuthApi.NewEmail());
        var disabled = await ForgotAsync(inactiveEmail);

        var expected = await active.Content.ReadAsStringAsync();
        foreach (var res in new[] { unknown, disabled })
        {
            res.StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await res.Content.ReadAsStringAsync()).Should().Be(expected);
        }
        (await factory.Emails.SentAfterSettleAsync(m => m.RecipientUserId == inactive.User.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task Valid_Reset_Changes_Password_And_Ends_Every_Session()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();
        await ForgotAsync(email);
        var token = ExtractToken(await WaitForResetEmailAsync(auth.User.Id));

        var res = await ResetAsync(token, NewPassword);

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.CreateClient().WithBearer(auth.AccessToken).GetAsync("/api/auth/me"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = auth.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.LoginAsync(email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_Link_Works_Only_Once()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();
        await ForgotAsync(email);
        var token = ExtractToken(await WaitForResetEmailAsync(auth.User.Id));

        (await ResetAsync(token, NewPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var again = await ResetAsync(token, "An0therPassw0rd!");

        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await again.ReadEnvelopeAsync<object>()).Errors.Should().Equal(InvalidLink);
        (await _client.LoginAsync(email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_Newer_Request_Supersedes_The_Earlier_Link()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();
        await ForgotAsync(email);
        var first = ExtractToken(await WaitForResetEmailAsync(auth.User.Id));
        await ForgotAsync(email);
        var mails = await factory.Emails.WaitForCountAsync(m => IsResetFor(m, auth.User.Id), 2);
        var second = ExtractToken(mails[1]);

        var old = await ResetAsync(first, NewPassword);
        old.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await old.ReadEnvelopeAsync<object>()).Errors.Should().Equal(InvalidLink);

        (await ResetAsync(second, NewPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Too_Short_Password_Is_Rejected_And_Leaves_The_Link_Usable()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();
        await ForgotAsync(email);
        var token = ExtractToken(await WaitForResetEmailAsync(auth.User.Id));

        var shortPw = await ResetAsync(token, "short");

        shortPw.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await shortPw.ReadEnvelopeAsync<object>()).Errors.Should().NotContain(InvalidLink);
        (await ResetAsync(token, NewPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Expired_Link_Is_Rejected()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();
        await ForgotAsync(email);
        var token = ExtractToken(await WaitForResetEmailAsync(auth.User.Id));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.PasswordResetTokens.Where(t => t.UserId == auth.User.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        }

        var res = await ResetAsync(token, NewPassword);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReadEnvelopeAsync<object>()).Errors.Should().Equal(InvalidLink);
    }

    [Fact]
    public async Task Unknown_Token_Is_Rejected()
    {
        var res = await ResetAsync("not-a-real-token", NewPassword);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReadEnvelopeAsync<object>()).Errors.Should().Equal(InvalidLink);
    }

    [Fact]
    public async Task Reset_Clears_A_Sign_In_Lockout()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();
        for (var i = 0; i < 5; i++)
            await _client.LoginAsync(email, "wrong-password");
        (await _client.LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized); // locked

        await ForgotAsync(email);
        var token = ExtractToken(await WaitForResetEmailAsync(auth.User.Id));
        (await ResetAsync(token, NewPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _client.LoginAsync(email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task At_Most_Three_Emails_Per_Account_In_Fifteen_Minutes()
    {
        var (email, auth) = await _client.RegisterAndLoginAsync();

        for (var i = 0; i < 4; i++)
            (await ForgotAsync(email)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var mails = await factory.Emails.WaitForCountAsync(m => IsResetFor(m, auth.User.Id), 3, settle: TimeSpan.FromMilliseconds(500));
        mails.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task Missing_Or_Malformed_Email_Is_400(string email)
    {
        var res = await ForgotAsync(email);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReadEnvelopeAsync<object>()).Success.Should().BeFalse();
    }

    [Fact]
    public async Task Missing_Token_Is_400()
    {
        var res = await ResetAsync("", NewPassword);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- helpers ----

    private Task<HttpResponseMessage> ForgotAsync(string email) =>
        _client.PostAsJsonAsync("/api/auth/forgot-password", new { email });

    private Task<HttpResponseMessage> ResetAsync(string token, string newPassword) =>
        _client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword });

    private static bool IsResetFor(EmailMessage m, Guid userId) =>
        m.Kind == EmailKind.PasswordReset && m.RecipientUserId == userId;

    private Task<EmailMessage> WaitForResetEmailAsync(Guid userId) =>
        factory.Emails.WaitForAsync(m => IsResetFor(m, userId));

    internal static string ExtractToken(EmailMessage mail)
    {
        const string marker = "/auth/reset-password?token=";
        var start = mail.TextBody.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = start;
        while (end < mail.TextBody.Length && !char.IsWhiteSpace(mail.TextBody[end])) end++;
        return Uri.UnescapeDataString(mail.TextBody[start..end]);
    }

    private async Task WithUserAsync(string email, Action<ApplicationUser> change)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(email))!;
        change(user);
        await users.UpdateAsync(user);
    }
}
