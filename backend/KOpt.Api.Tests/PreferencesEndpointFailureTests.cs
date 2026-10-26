using System.Net;
using System.Net.Http.Json;
using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace KOpt.Api.Tests;

/// <summary>
/// Falhas reais do armazenamento devem chegar à interface como erro padronizado,
/// e não como sucesso com dados fictícios.
/// </summary>
public sealed class PreferencesEndpointFailureTests
{
    [Fact]
    public async Task GetPreferences_WhenStorageCannotBeRead_ReturnsServiceUnavailable()
    {
        using var factory = new StubStoreApiFactory(new ThrowingPreferencesStore(failOnRead: true));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/preferences");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.PreferencesUnavailable, error.Code);
    }

    [Fact]
    public async Task PutPreferences_WhenWriteFails_ReturnsPersistenceError()
    {
        using var factory = new StubStoreApiFactory(new ThrowingPreferencesStore(failOnRead: false));
        using var client = factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/v1/preferences", new { monitorEnabled = true });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.PreferencesWriteFailed, error.Code);
    }

    private sealed class StubStoreApiFactory : TestApiFactory
    {
        private readonly IPreferencesStore _store;

        public StubStoreApiFactory(IPreferencesStore store)
        {
            _store = store;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPreferencesStore>();
                services.AddSingleton(_store);
            });
        }
    }

    private sealed class ThrowingPreferencesStore : IPreferencesStore
    {
        private readonly bool _failOnRead;

        public ThrowingPreferencesStore(bool failOnRead)
        {
            _failOnRead = failOnRead;
        }

        public PreferencesSnapshot Read() => _failOnRead
            ? throw ApiException.StorageUnavailable("Não foi possível ler o arquivo de preferências.")
            : new PreferencesSnapshot(PreferencesDefaults.Create(), PreferencesDefaults.StorageStatusOk);

        public PreferencesSnapshot Mutate(Func<PreferencesDocument, PreferencesDocument> mutate) =>
            throw ApiException.PersistenceFailure("Não foi possível salvar as preferências em disco.");
    }
}
