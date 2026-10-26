using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KOpt.Api.Models;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class WindowsTweakEndpointTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly HttpClient _client;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public WindowsTweakEndpointTests() => _client = _factory.CreateClient();
    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ApplyTweak_RequiresBothExplicitAcknowledgements()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/tweaks/windows-game-mode",
            new ApplyWindowsTweakRequest(true, false, true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetTweaks_ReportsObservedWindowsStateSeparatelyFromManagedBackup()
    {
        var status = await _client.GetFromJsonAsync<WindowsTweaksResponse>("/api/v1/tweaks", _jsonOptions);

        Assert.NotNull(status);
        var gameMode = status.Tweaks.Single(item => item.Id == "windows-game-mode");
        Assert.True(gameMode.Enabled);
        Assert.Equal("enabled", gameMode.ObservedState);
        Assert.True(gameMode.OriginalSnapshotAvailable);
    }

    [Theory]
    [InlineData("windows-game-mode")]
    [InlineData("high-performance-power-plan")]
    public async Task ApplyTweak_UsesInjectedAdapterAndReportsPersistedState(string tweakId)
    {
        var applied = await _client.PostAsJsonAsync(
            $"/api/v1/tweaks/{tweakId}",
            new ApplyWindowsTweakRequest(true, true, true));
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);

        var status = await _client.GetFromJsonAsync<WindowsTweaksResponse>("/api/v1/tweaks", _jsonOptions);
        Assert.NotNull(status);
        Assert.True(status.Tweaks.Single(item => item.Id == tweakId).Enabled);
    }

    [Fact]
    public async Task DiagTrackCanBePausedAndRestoredThroughTheInjectedAdapter()
    {
        var paused = await _client.PostAsJsonAsync(
            "/api/v1/tweaks/telemetry-service-pause",
            new ApplyWindowsTweakRequest(true, true, true));
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);

        var activeStatus = await _client.GetFromJsonAsync<WindowsTweaksResponse>("/api/v1/tweaks", _jsonOptions);
        Assert.NotNull(activeStatus);
        var active = activeStatus.Tweaks.Single(item => item.Id == "telemetry-service-pause");
        Assert.True(active.Enabled);
        Assert.Equal("enabled", active.ObservedState);
        Assert.True(active.RollbackBackupAvailable);

        var restored = await _client.PostAsJsonAsync(
            "/api/v1/tweaks/telemetry-service-pause",
            new ApplyWindowsTweakRequest(false, true, true));
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        var restoredStatus = await _client.GetFromJsonAsync<WindowsTweaksResponse>("/api/v1/tweaks", _jsonOptions);
        Assert.NotNull(restoredStatus);
        var inactive = restoredStatus.Tweaks.Single(item => item.Id == "telemetry-service-pause");
        Assert.False(inactive.Enabled);
        Assert.Equal("disabled", inactive.ObservedState);
        Assert.False(inactive.RollbackBackupAvailable);
    }

    [Fact]
    public async Task ApplyTweak_ReturnsUnavailableForAdministrativeOperationWithoutHelper()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/tweaks/hags",
            new ApplyWindowsTweakRequest(true, true, true));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("helper unavailable", json.RootElement.GetProperty("message").GetString());
    }
}
