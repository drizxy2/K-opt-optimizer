using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class TimerResolutionEndpointTests
{
    [Fact]
    public async Task TimerResolutionCanBeEnabledAndDisabledIndependentlyOfGameSession()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        var enabled = await client.PutAsJsonAsync("/api/v1/system/timer-resolution", new { enabled = true });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        var enabledState = await enabled.Content.ReadFromJsonAsync<TimerResponse>();
        Assert.Equal(new TimerResponse(true, true, null), enabledState);

        var disabled = await client.PutAsJsonAsync("/api/v1/system/timer-resolution", new { enabled = false });
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        var disabledState = await disabled.Content.ReadFromJsonAsync<TimerResponse>();
        Assert.Equal(new TimerResponse(false, false, null), disabledState);
    }

    [Fact]
    public async Task TimerResolutionReportsMissingServiceInsteadOfReturningSuccess()
    {
        using var factory = new TestApiFactory();
        factory.Services.GetRequiredService<TestApiFactory.TestGlobalTimerResolutionService>().Unavailable = true;
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/system/timer-resolution");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("TIMER_SERVICE_UNAVAILABLE", error?.Code);
    }

    [Fact]
    public void TimerResolutionPreferenceUpdatePreservesOtherPreferences()
    {
        using var factory = new TestApiFactory();
        var preferences = factory.Services.GetRequiredService<IPreferencesService>();
        var before = preferences.GetPreferences();

        var after = preferences.SetTweakPreference("system-timer-resolution", true);

        Assert.True(after.Tweaks["system-timer-resolution"]);
        Assert.Equal(before.Games, after.Games);
        Assert.Equal(before.Whitelist, after.Whitelist);
        Assert.Equal(before.MonitorEnabled, after.MonitorEnabled);
        Assert.Equal(before.Tweaks["windows-game-mode"], after.Tweaks["windows-game-mode"]);
    }

    private sealed record TimerResponse(bool Enabled, bool Applied, string? Error);
    private sealed record ApiErrorResponse(string Code, string Message);
}
