using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class GameSessionEndpointTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly HttpClient _client;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public GameSessionEndpointTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetGameSession_WithDefaults_ReportsIdleAndNoProcessActions()
    {
        var response = await _client.GetAsync("/api/v1/game-mode/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = await response.Content.ReadFromJsonAsync<GameSessionResponse>(_jsonOptions);

        Assert.NotNull(session);
        Assert.Equal(GameSessionStatuses.Idle, session.Status);
        Assert.False(session.MonitoringEnabled);
        Assert.Empty(session.ProcessActionsApplied);
        Assert.Null(session.Game);
        Assert.True(session.PollIntervalMs > 0);
        Assert.True(session.ObservedAt <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task PostGameSession_WhenMonitorDisabled_ReturnsValidationError()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/game-mode/session", new StartGameSessionRequest("valorant.exe", "physical", "high"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Code);
    }

    [Fact]
    public async Task PostGameSessionEnd_WhenNoActiveSession_ReturnsNotFound()
    {
        var response = await _client.PostAsync("/api/v1/game-mode/session/end", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("NOT_FOUND", error.Code);
    }

    [Fact]
    public async Task GetGameSession_WhenMonitorReportsUnavailable_ReturnsUnavailablePayload()
    {
        using var factory = new StubMonitorApiFactory(new StubMonitor(new GameSessionResponse(
            Status: GameSessionStatuses.Unavailable,
            MonitoringEnabled: true,
            ProcessStateKnown: false,
            PollIntervalMs: 2000,
            ProcessReadDurationMs: 3.2,
            SkippedProcessCount: 4,
            Game: null,
            LastSession: null,
            AdditionalMatches: Array.Empty<string>(),
            ProcessActionsApplied: Array.Empty<string>(),
            DetailedActions: Array.Empty<ProcessActionDetail>(),
            LastError: new GameSessionError(
                "Win32Exception",
                "Não foi possível ler a lista de processos do sistema.",
                DateTimeOffset.UtcNow),
            ObservedAt: DateTimeOffset.UtcNow)));
        using var client = factory.CreateClient();

        var session = await client.GetFromJsonAsync<GameSessionResponse>("/api/v1/game-mode/session", _jsonOptions);

        Assert.NotNull(session);
        Assert.Equal(GameSessionStatuses.Unavailable, session.Status);
        Assert.False(session.ProcessStateKnown);
        Assert.Equal("Win32Exception", session.LastError!.Reason);
        Assert.Equal(3.2, session.ProcessReadDurationMs);
        Assert.Equal(4, session.SkippedProcessCount);
    }

    private sealed class StubMonitorApiFactory : TestApiFactory
    {
        private readonly IGameSessionMonitor _monitor;

        public StubMonitorApiFactory(IGameSessionMonitor monitor)
        {
            _monitor = monitor;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IGameSessionMonitor>();
                services.AddSingleton(_monitor);
            });
        }
    }

    private sealed class StubMonitor : IGameSessionMonitor
    {
        private readonly GameSessionResponse _state;

        public StubMonitor(GameSessionResponse state)
        {
            _state = state;
        }

        public GameSessionResponse GetState() => _state;
        public GameSessionResponse GetStateSnapshot() => _state;
        public GameSessionResponse StartSession(StartGameSessionRequest request) => _state;
        public GameSessionResponse EndSession() => _state;

        public void RecordConsumerActivity()
        {
        }
    }
}
