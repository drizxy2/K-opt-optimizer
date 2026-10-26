using System.Net;
using Xunit;

namespace KOpt.Api.Tests;

public class HostShutdownEndpointTests
{
    [Fact]
    public async Task Shutdown_WithoutHostCapability_IsNotExposed()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/v1/host/shutdown", content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Shutdown_WithHostCapability_StopsBackend()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-KOpt-Host-Token", TestApiFactory.TestHostShutdownToken);

        var response = await client.PostAsync("/api/v1/host/shutdown", content: null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }
}
