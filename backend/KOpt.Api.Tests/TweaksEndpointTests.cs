using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KOpt.Api.Models;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class TweaksEndpointTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly HttpClient _client;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public TweaksEndpointTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetTweaks_ReturnsJournalStatusAndFieldsUsedByTheInterface()
    {
        var response = await _client.GetAsync("/api/v1/tweaks");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(content);
        var windowsGameModeJson = json.RootElement.GetProperty("tweaks")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "windows-game-mode");
        Assert.True(windowsGameModeJson.TryGetProperty("enabled", out _));
        Assert.True(windowsGameModeJson.TryGetProperty("available", out _));
        Assert.True(windowsGameModeJson.TryGetProperty("requiresAdministrator", out _));
        Assert.True(windowsGameModeJson.TryGetProperty("rebootRequired", out _));
        Assert.True(windowsGameModeJson.TryGetProperty("limitation", out _));
        var hagsJson = json.RootElement.GetProperty("tweaks")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "hags");
        Assert.Equal("enabled", hagsJson.GetProperty("observedState").GetString());
        Assert.True(hagsJson.GetProperty("enabled").GetBoolean());
        Assert.False(hagsJson.GetProperty("rollbackBackupAvailable").GetBoolean());

        var data = JsonSerializer.Deserialize<WindowsTweaksResponse>(content, _jsonOptions);

        Assert.NotNull(data);
        var statuses = data.Tweaks.ToDictionary(item => item.Id);
        Assert.Equal(TweakCatalog.KnownIds.Count, statuses.Count);

        var activeTweak = statuses["windows-game-mode"];
        Assert.True(activeTweak.Enabled);
        Assert.True(activeTweak.Available);
        Assert.False(activeTweak.RequiresAdministrator);
        Assert.False(activeTweak.RebootRequired);
        Assert.Null(activeTweak.Limitation);

        var diagTrack = statuses["telemetry-service-pause"];
        Assert.True(diagTrack.Available);
        Assert.True(diagTrack.RequiresAdministrator);
        Assert.Equal("disabled", diagTrack.ObservedState);

        var unavailableTweak = statuses["hags"];
        Assert.True(unavailableTweak.Enabled);
        Assert.False(unavailableTweak.Available);
        Assert.True(unavailableTweak.RequiresAdministrator);
        Assert.True(unavailableTweak.RebootRequired);
        Assert.False(string.IsNullOrWhiteSpace(unavailableTweak.Limitation));
        Assert.Equal("enabled", unavailableTweak.ObservedState);
        Assert.False(unavailableTweak.RollbackBackupAvailable);
    }

    [Fact]
    public async Task LegacyApplyRoute_ReturnsGoneWithoutChangingJournalBackedState()
    {
        var request = new { tweaks = new[] { new { id = "windows-game-mode", enabled = true } } };

        var response = await _client.PostAsJsonAsync("/api/v1/tweaks/apply", request);

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
        Assert.NotNull(error);
        Assert.Equal("ENDPOINT_RETIRED", error.Code);

        var status = await _client.GetFromJsonAsync<WindowsTweaksResponse>("/api/v1/tweaks", _jsonOptions);
        Assert.NotNull(status);
        Assert.True(status.Tweaks.Single(item => item.Id == "windows-game-mode").Enabled);
    }
}