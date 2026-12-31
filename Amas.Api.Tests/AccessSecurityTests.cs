using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Amas.Api.Tests;

public sealed class AccessSecurityTests
{
    // Test-only transport adapter: a request header simulates the socket peer supplied by Kestrel.
    private sealed class TestPeerFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                if (IPAddress.TryParse(context.Request.Headers["X-Test-Peer"].FirstOrDefault(), out var peer))
                    context.Connection.RemoteIpAddress = peer;
                await following();
            });
            next(app);
        };
    }

    private static AmasApiFactory Factory() => new();
    private static readonly object InvalidCredentials = new { email = "unknown@example.invalid", password = "invalid" };

    private static async Task<HttpStatusCode> Login(HttpClient client, string peer, string forwarded)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
        request.Headers.Add("X-Test-Peer", peer);
        request.Headers.Add("X-Forwarded-For", forwarded);
        request.Content = JsonContent.Create(InvalidCredentials);
        return (await client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task UntrustedPeer_CannotChangeRateLimitPartitionBySpoofingForwardedHeader()
    {
        await using var factory = Factory();
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddTransient<IStartupFilter, TestPeerFilter>()));
        using var client = app.CreateClient();
        for (var i = 1; i <= 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, await Login(client, "198.51.100.10", $"192.0.2.{i}"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Login(client, "198.51.100.10", "192.0.2.6"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Login(client, "198.51.100.11", "192.0.2.6"));
    }

    [Fact]
    public async Task TrustedProxy_SeparatesClientsAndStopsAfterOneForwardedHop()
    {
        await using var factory = Factory();
        await using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["ForwardedHeaders:TrustedProxies:0"] = "192.0.2.10" }));
            builder.ConfigureServices(s => s.AddTransient<IStartupFilter, TestPeerFilter>());
        });
        using var client = app.CreateClient();
        for (var i = 1; i <= 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, await Login(client, "192.0.2.10", $"198.51.100.{i}, 203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Login(client, "192.0.2.10", "198.51.100.6, 203.0.113.1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Login(client, "192.0.2.10", "203.0.113.2"));
    }

    [Fact]
    public async Task ConfiguredProxy_DoesNotTrustForwardedHeadersFromOtherPeers()
    {
        await using var factory = Factory();
        await using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["ForwardedHeaders:TrustedNetworks:0"] = "192.0.2.0/24" }));
            builder.ConfigureServices(s => s.AddTransient<IStartupFilter, TestPeerFilter>());
        });
        using var client = app.CreateClient();
        for (var i = 1; i <= 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, await Login(client, "198.51.100.10", $"203.0.113.{i}"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Login(client, "198.51.100.10", "203.0.113.6"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Login(client, "192.0.2.10", "203.0.113.6"));
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task ConfiguredAdmin_RequiresExplicitOptIn(bool enabled, HttpStatusCode expected)
    {
        await using var factory = Factory();
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        { ["Auth:EnableConfiguredAdmin"] = enabled.ToString(), ["Auth:AdminEmail"] = "fallback@example.invalid", ["Auth:AdminPassword"] = "test-password-only" })));
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "fallback@example.invalid", password = "test-password-only" });
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cors_AllowsOnlyConfiguredOrigins(bool configured)
    {
        await using var factory = Factory();
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        { ["Cors:AllowedOrigins:0"] = configured ? "https://allowed.example.invalid" : null })));
        using var client = app.CreateClient();
        async Task<HttpResponseMessage> Get(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/products");
            request.Headers.Add("Origin", origin);
            return await client.SendAsync(request);
        }
        using var allowed = await Get("https://allowed.example.invalid");
        Assert.Equal(configured, allowed.Headers.Contains("Access-Control-Allow-Origin"));
        using var rejected = await Get("https://other.example.invalid");
        Assert.False(rejected.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("https://amaslohaceposible.com", true)]
    [InlineData("https://www.amaslohaceposible.com", true)]
    [InlineData("https://untrusted.example.invalid", false)]
    public async Task Cors_ProductionOrigins_AreRestrictedToConfiguredSites(string origin, bool allowed)
    {
        await using var factory = Factory();
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "https://amaslohaceposible.com",
                ["Cors:AllowedOrigins:1"] = "https://www.amaslohaceposible.com"
            })));
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/products");
        request.Headers.Add("Origin", origin);
        using var response = await client.SendAsync(request);
        Assert.Equal(allowed, response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values));
        if (allowed) Assert.Equal(origin, Assert.Single(values!));
    }
}
