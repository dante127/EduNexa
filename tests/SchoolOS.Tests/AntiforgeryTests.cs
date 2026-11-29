using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// The only cookie-authenticated endpoints (refresh, logout) require an antiforgery token
/// (docs/security-plan.md §2). A cross-site caller cannot read the token, so replaying a
/// stolen refresh cookie without it fails.
/// </summary>
public sealed class AntiforgeryTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string RefreshCookieName = "schoolos_rt";
    private const string CsrfCookieName = "schoolos_csrf";

    [Fact]
    public async Task CsrfEndpoint_IssuesTokenAndCookie()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var response = await client.GetAsync("/api/auth/csrf");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(GetCookie(response, CsrfCookieName));

        var payload = await response.Content.ReadFromJsonAsync<CsrfPayload>();
        Assert.NotNull(payload);
        Assert.False(string.IsNullOrWhiteSpace(payload!.Token));
    }

    [Fact]
    public async Task Refresh_WithoutAntiforgeryToken_IsRejected()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        // A valid session cookie on its own is not enough: this is exactly the cross-site
        // request an attacker could trigger.
        var response = await client.SendAsync(WithCookies(
            HttpMethod.Post,
            "/api/auth/refresh",
            $"{RefreshCookieName}=some-refresh-token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ProblemPayload>();
        Assert.Equal("invalid_antiforgery_token", payload!.Code);
    }

    [Fact]
    public async Task Logout_WithoutAntiforgeryToken_IsRejected()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var response = await client.SendAsync(WithCookies(
            HttpMethod.Post,
            "/api/auth/logout",
            $"{RefreshCookieName}=some-refresh-token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static HttpRequestMessage WithCookies(HttpMethod method, string url, string cookies)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Cookie", cookies);
        return request;
    }

    private static string? GetCookie(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }

        foreach (var value in values)
        {
            if (value.StartsWith(name + "=", StringComparison.Ordinal))
            {
                var end = value.IndexOf(';');
                return end < 0 ? value : value[..end];
            }
        }

        return null;
    }

    private sealed record CsrfPayload(string Token);

    private sealed record ProblemPayload(string Code);
}
