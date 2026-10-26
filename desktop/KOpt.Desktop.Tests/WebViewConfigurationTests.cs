using System.Text.Json;
using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class WebViewConfigurationTests
{
    [Fact]
    public void CreateWebViewConfigurationJson_PreservesThePublicApiConfiguration()
    {
        using var config = JsonDocument.Parse(
            MainWindow.CreateWebViewConfigurationJson("http://127.0.0.1:1234/api/v1"));

        Assert.Equal(
            "http://127.0.0.1:1234/api/v1",
            config.RootElement.GetProperty("apiBaseUrl").GetString());
        Assert.True(config.RootElement.GetProperty("apiEnabled").GetBoolean());
        Assert.Equal(5000, config.RootElement.GetProperty("requestTimeoutMs").GetInt32());
    }
}
