using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// Smoke tests: the API host starts in-memory and its operational endpoints respond.
/// These tests must pass without a database (no DB access on these paths; dev seeding disabled).
/// </summary>
public sealed class ApiSmokeTests
{
    private static readonly WebApplicationFactory<Program> Factory =
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Seed:DevAdmin:Enabled"] = "false",
                        ["Jwt:SigningKey"] = "smoke-test-signing-key-0123456789abcdefgh"
                    }));
            });

    [Fact]
    public async Task HealthLive_ReturnsOk()
    {
        using var client = Factory.CreateClient();
        using var response = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task OpenApiDocument_ReturnsOk()
    {
        using var client = Factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task EndpointWithoutExplicitPolicy_IsDeniedByFallbackPolicy()
    {
        using var client = Factory.CreateClient();

        // /health/ready is anonymous by design; any protected API route without a token
        // must be rejected by the fallback policy even though no [Authorize] is declared
        // on the endpoint itself (defense in depth, docs/security-plan.md §3).
        using var response = await client.GetAsync("/api/students");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SecurityHeaders_ArePresentOnResponses()
    {
        using var client = Factory.CreateClient();
        using var response = await client.GetAsync("/health/live");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }
}
