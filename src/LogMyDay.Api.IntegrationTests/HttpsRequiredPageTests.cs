using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LogMyDay.Api.IntegrationTests;

/// <summary>
/// Pages need HTTPS. Over plain HTTP the sign-in page used to answer a bare 500; now it says why.
/// Behind a reverse proxy that terminates TLS, the page works once the app trusts the proxy's
/// X-Forwarded-Proto (ASPNETCORE_FORWARDEDHEADERS_ENABLED, set by docker-compose.yml).
/// </summary>
public class HttpsRequiredPageTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public HttpsRequiredPageTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task APageOverPlainHttp_SaysThatHttpsIsNeeded()
    {
        var response = await Client(_factory, "http://localhost").GetAsync("/login");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("LogMyDay needs HTTPS", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task APageOverHttps_IsServed()
    {
        var response = await Client(_factory, "https://localhost").GetAsync("/login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task TheHealthCheckOverPlainHttp_StillAnswers()
    {
        // The container's health check calls http://localhost:9099/health.
        var response = await Client(_factory, "http://localhost").GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task TheApiOverPlainHttp_IsLeftAsItWas()
    {
        var response = await Client(_factory, "http://localhost").GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AForwardedProto_IsIgnored_UntilTheAppTrustsForwardedHeaders()
    {
        var response = await Client(_factory, "http://localhost").SendAsync(ProxiedRequest("/login"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BehindAProxyThatReportsHttps_ThePageIsServed()
    {
        using var trusting = _factory.WithWebHostBuilder(builder => builder.UseSetting("ForwardedHeaders_Enabled", "true"));

        var response = await Client(trusting, "http://localhost").SendAsync(ProxiedRequest("/login"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>What a proxy that terminates TLS sends to the app over plain HTTP.</summary>
    private static HttpRequestMessage ProxiedRequest(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");

        return request;
    }

    /// <summary>A client that doesn't follow redirects.</summary>
    private static HttpClient Client(WebApplicationFactory<Program> factory, string baseAddress)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseAddress),
            AllowAutoRedirect = false,
        });
    }
}
