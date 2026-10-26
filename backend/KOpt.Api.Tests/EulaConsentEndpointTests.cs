using System.Net;
using System.Net.Http.Json;
using KOpt.Api.Models;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public class EulaConsentEndpointTests
{
    [Fact]
    public async Task Resources_AreBlockedUntilCurrentTermIsAccepted()
    {
        using var factory = new TestApiFactory(eulaConsentAccepted: false);
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<EulaConsentStatus>("/api/v1/legal/consent");
        var protectedResponse = await client.GetAsync("/api/v1/preferences");
        var tweakResponse = await client.PostAsJsonAsync(
            "/api/v1/tweaks/windows-game-mode",
            new ApplyWindowsTweakRequest(true, true, true));

        Assert.NotNull(status);
        Assert.False(status.Accepted);
        Assert.Equal(JsonFileEulaConsentStore.CurrentVersion, status.CurrentVersion);
        Assert.Equal(HttpStatusCode.Forbidden, protectedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tweakResponse.StatusCode);
        var error = await protectedResponse.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.Equal("EULA_CONSENT_REQUIRED", error!.Code);
    }

    [Fact]
    public async Task AcceptingCurrentTerm_PersistsConsentAndUnlocksResources()
    {
        using var factory = new TestApiFactory(eulaConsentAccepted: false);
        using var client = factory.CreateClient();

        var accepted = await client.PostAsJsonAsync(
            "/api/v1/legal/consent",
            new AcceptEulaConsentRequest(JsonFileEulaConsentStore.CurrentVersion));
        var preferences = await client.GetAsync("/api/v1/preferences");

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var status = await accepted.Content.ReadFromJsonAsync<EulaConsentStatus>();
        Assert.NotNull(status);
        Assert.True(status.Accepted);
        Assert.Equal(JsonFileEulaConsentStore.CurrentVersion, status.AcceptedVersion);
        Assert.NotNull(status.AcceptedAt);
        Assert.Equal(HttpStatusCode.OK, preferences.StatusCode);
    }

    [Fact]
    public async Task AcceptingDifferentTermVersion_IsRejected()
    {
        using var factory = new TestApiFactory(eulaConsentAccepted: false);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/legal/consent",
            new AcceptEulaConsentRequest("0.9"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
