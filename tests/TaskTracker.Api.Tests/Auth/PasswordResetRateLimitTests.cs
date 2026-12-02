using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TaskTracker.Api.Tests.Infrastructure;

namespace TaskTracker.Api.Tests.Auth;

/// <summary>Own fixture with a permit limit of 2 per minute, so the per-IP limiter can be observed.</summary>
public class LowRateLimitFactory : TaskTrackerWebAppFactory
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraSettings =>
        [new("RateLimiting:PasswordResetPermitPerMinute", "2")];
}

public class PasswordResetRateLimitTests(LowRateLimitFactory factory) : IClassFixture<LowRateLimitFactory>
{
    [Fact]
    public async Task Third_Request_In_A_Minute_From_One_Client_Is_429_In_The_Standard_Envelope()
    {
        var client = factory.CreateClient();
        var body = new { email = AuthApi.NewEmail() };

        (await client.PostAsJsonAsync("/api/auth/forgot-password", body)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await client.PostAsJsonAsync("/api/auth/forgot-password", body)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var third = await client.PostAsJsonAsync("/api/auth/forgot-password", body);

        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        var envelope = await third.ReadEnvelopeAsync<object>();
        envelope.Success.Should().BeFalse();
        envelope.Errors.Should().Equal("Too many requests. Try again later.");
    }

    [Fact]
    public async Task Other_Auth_Endpoints_Are_Not_Throttled()
    {
        var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
            (await client.LoginAsync(AuthApi.NewEmail())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
