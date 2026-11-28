using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public class GameSessionMonitorTests
{
    private static readonly GameSessionMonitorOptions FastOptions = new(
        ActivePollInterval: TimeSpan.FromMilliseconds(20),
        IdlePollInterval: TimeSpan.FromMilliseconds(50),
        ConsumerInactivityTimeout: TimeSpan.FromMilliseconds(200));

    [Fact]
    public void StateSnapshot_DoesNotWakeTheMonitor()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: false);
        var provider = new FakeProcessSnapshotProvider();
        using var monitor = CreateMonitor(provider, store);

        var snapshot = monitor.GetStateSnapshot();
        var activeRead = monitor.GetState();

        Assert.Equal((int)FastOptions.IdlePollInterval.TotalMilliseconds, snapshot.PollIntervalMs);
        Assert.Equal((int)FastOptions.ActivePollInterval.TotalMilliseconds, activeRead.PollIntervalMs);
    }

    [Fact]
    public void AlreadyRunningGame_IsNotStartedUntilUserRequestsSession()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.PollOnce();
        var state = monitor.GetState();

        Assert.Equal(GameSessionStatuses.Idle, state.Status);
        Assert.True(state.MonitoringEnabled);
        Assert.True(state.ProcessStateKnown);
        Assert.Null(state.Game);
        Assert.True(state.DetailedActions is null or { Count: 0 });
        Assert.Null(state.LastSession);
        Assert.Null(state.LastError);
    }

    [Fact]
    public void GameAppearingAfterFirstCycle_DoesNotCreateAutomaticSession()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue();
        provider.Enqueue(Entry(100, "valorant"));
        provider.Enqueue();
        using var monitor = CreateMonitor(provider, store);

        monitor.PollOnce();
        Assert.Equal(GameSessionStatuses.Idle, monitor.GetState().Status);

        monitor.PollOnce();
        var observed = monitor.GetState();
        Assert.Equal(GameSessionStatuses.Idle, observed.Status);
        Assert.Null(observed.Game);
        Assert.True(observed.DetailedActions is null or { Count: 0 });

        monitor.PollOnce();
        var ended = monitor.GetState();
        Assert.Equal(GameSessionStatuses.Idle, ended.Status);
        Assert.Null(ended.Game);
        Assert.Null(ended.LastSession);
    }

    [Fact]
    public void ManualSessionStart_DoesNotClaimReliableProcessStartTime()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        var state = monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));

        Assert.True(state.Game is not null);
        Assert.False(state.Game!.StartTimeReliable);
        monitor.EndSession();
    }

    [Fact]
    public void TimerResolutionIsIndependentOfGameSession()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        var started = monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        var ended = monitor.EndSession();

        Assert.DoesNotContain(started.DetailedActions!, action =>
            action.ActionType == "system_timer_resolution");
        Assert.DoesNotContain(ended.LastSession!.Restorations!, restoration =>
            restoration.RestoredValue == "1 ms requested");
    }

    [Fact]
    public void VisibilityLossDuringManualSession_DoesNotReportExactDuration()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        provider.EnqueueFailure("Win32Exception");
        provider.Enqueue(Entry(100, "valorant"));
        provider.Enqueue();
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        monitor.PollOnce();
        Assert.False(monitor.GetState().ProcessStateKnown);
        monitor.PollOnce();
        monitor.PollOnce();

        var ended = monitor.GetState().LastSession!;
        Assert.True(ended.VisibilityLossDuringSession);
        Assert.Null(ended.DurationSeconds);
    }

    [Fact]
    public void UnregisteredProcess_DoesNotStartSession()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(10, "chrome"), Entry(11, "discord"));
        using var monitor = CreateMonitor(provider, store);

        monitor.PollOnce();
        var state = monitor.GetState();

        Assert.Equal(GameSessionStatuses.Idle, state.Status);
        Assert.Null(state.Game);
    }

    [Fact]
    public void MonitoringDisabled_DoesNotReadProcesses()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: false);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.PollOnce();
        var state = monitor.GetState();

        Assert.Equal(GameSessionStatuses.Idle, state.Status);
        Assert.False(state.MonitoringEnabled);
        Assert.Equal(0, provider.ReadCount);
        Assert.Null(state.ProcessReadDurationMs);
    }

    [Fact]
    public void DisablingMonitoringDuringSession_EndsSessionWithMonitoringDisabled()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        Assert.Equal(GameSessionStatuses.Active, monitor.GetState().Status);

        store.SetMonitorEnabled(false);
        monitor.PollOnce();
        var state = monitor.GetState();

        Assert.Equal(GameSessionStatuses.Idle, state.Status);
        Assert.Equal(GameSessionEndReasons.MonitoringDisabled, state.LastSession!.EndReason);
    }

    [Fact]
    public void PidReuseWithDifferentStartTimeEndsTheOriginalSession()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        var originalStart = new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);
        var reusedStart = originalStart.AddMinutes(30);
        provider.Enqueue(Entry(100, "valorant", originalStart));
        provider.Enqueue(Entry(100, "valorant", reusedStart));
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        monitor.PollOnce();

        Assert.Equal(GameSessionStatuses.Idle, monitor.GetState().Status);
        Assert.Equal(GameSessionEndReasons.ProcessExited, monitor.GetState().LastSession!.EndReason);
    }

    [Fact]
    public void MissingIdentityStartTimeMarksVisibilityLossWithoutEndingSession()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        var originalStart = new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);
        provider.Enqueue(Entry(100, "valorant", originalStart));
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        monitor.PollOnce();

        var state = monitor.GetState();
        Assert.Equal(GameSessionStatuses.Active, state.Status);
        Assert.False(state.ProcessStateKnown);
        Assert.Equal("process_identity_unavailable", state.LastError!.Reason);
        Assert.Null(state.LastSession);
    }

    [Fact]
    public void RemovingGameFromListDuringSession_EndsSessionAsUnregistered()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        store.SetGames("cs2.exe");
        monitor.PollOnce();

        var lastSession = monitor.GetState().LastSession;
        Assert.NotNull(lastSession);
        Assert.Equal(GameSessionEndReasons.GameUnregistered, lastSession.EndReason);
    }

    [Fact]
    public void RemovingGameFromListWhenIdentityIsUnavailable_EndsSessionAsUnregistered()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        var startTime = new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);
        provider.Enqueue(Entry(100, "valorant", startTime));
        provider.Enqueue(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        store.SetGames("cs2.exe");
        monitor.PollOnce();

        var lastSession = monitor.GetState().LastSession;
        Assert.NotNull(lastSession);
        Assert.Equal(GameSessionEndReasons.GameUnregistered, lastSession.EndReason);
    }

    [Fact]
    public void ReadFailure_IsReportedWithoutInventingSessionOrDuration()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"));
        provider.EnqueueFailure("Win32Exception");
        provider.Enqueue();
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        Assert.Equal(GameSessionStatuses.Active, monitor.GetState().Status);

        monitor.PollOnce();
        var degraded = monitor.GetState();
        Assert.Equal(GameSessionStatuses.Active, degraded.Status);
        Assert.False(degraded.ProcessStateKnown);
        Assert.NotNull(degraded.Game);
        Assert.Equal("Win32Exception", degraded.LastError!.Reason);

        monitor.PollOnce();
        var ended = monitor.GetState();
        Assert.True(ended.ProcessStateKnown);
        Assert.Equal(GameSessionEndReasons.ProcessExited, ended.LastSession!.EndReason);
        Assert.True(ended.LastSession.VisibilityLossDuringSession);
        Assert.Null(ended.LastSession.DurationSeconds);
    }

    [Fact]
    public void ManualStart_UsesSelectedGameAndReportsOtherRegisteredMatches()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        store.SetGames("valorant.exe", "cs2.exe");
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(200, "cs2"), Entry(150, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        var state = monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));

        Assert.Equal(GameSessionStatuses.Active, state.Status);
        Assert.Equal("valorant.exe", state.Game!.Executable);
        Assert.Equal(150, state.Game.Pid);
        Assert.Equal(new[] { "cs2.exe" }, state.AdditionalMatches);
    }

    [Fact]
    public void ReadCostAndSkippedProcesses_AreReported()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.EnqueueSnapshot(new ProcessSnapshot(
            new[] { Entry(100, "valorant") },
            SkippedCount: 3,
            Status: ProcessSnapshotStatuses.Available,
            FailureReason: null,
            DurationMs: 1.25));
        using var monitor = CreateMonitor(provider, store);

        monitor.PollOnce();
        var state = monitor.GetState();

        Assert.Equal(1.25, state.ProcessReadDurationMs);
        Assert.Equal(3, state.SkippedProcessCount);
    }

    [Fact]
    public void UnavailablePreferences_AreReportedAsUnavailable()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true) { FailOnRead = true };
        var provider = new FakeProcessSnapshotProvider();
        using var monitor = CreateMonitor(provider, store);

        monitor.PollOnce();
        var state = monitor.GetState();

        Assert.Equal(GameSessionStatuses.Unavailable, state.Status);
        Assert.Equal("preferences_unavailable", state.LastError!.Reason);
        Assert.Equal(0, provider.ReadCount);
        Assert.Null(state.Game);
    }

    [Fact]
    public async Task DetectionLoop_DoesNotStartGameWithoutExplicitUserAction()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.AlwaysReturn(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        await monitor.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (provider.ReadCount > 0)
                {
                    break;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(20));
            }

            Assert.True(provider.ReadCount > 0, "O loop de monitoramento não leu o snapshot.");
            Assert.Equal(GameSessionStatuses.Idle, monitor.GetState().Status);
            Assert.Null(monitor.GetState().Game);
            Assert.True(monitor.GetState().DetailedActions is null or { Count: 0 });
        }
        finally
        {
            await monitor.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StopAsync_EndsAnOpenSessionAsMonitorStopped()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var provider = new FakeProcessSnapshotProvider();
        provider.AlwaysReturn(Entry(100, "valorant"));
        using var monitor = CreateMonitor(provider, store);

        monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));
        await monitor.StartAsync(CancellationToken.None);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && !monitor.GetState().ProcessStateKnown)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }

        Assert.Equal(GameSessionStatuses.Active, monitor.GetState().Status);

        await monitor.StopAsync(CancellationToken.None);

        Assert.Equal(GameSessionEndReasons.MonitorStopped, monitor.GetState().LastSession!.EndReason);
    }

    [Fact]
    public async Task StopAsync_AfterDisposeIsSafe()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        var monitor = CreateMonitor(new FakeProcessSnapshotProvider(), store);

        await monitor.StartAsync(CancellationToken.None);
        await monitor.StopAsync(CancellationToken.None);
        monitor.Dispose();

        await monitor.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void ProcessActions_AreLimitedToTheGameAndRestoredOnSessionEnd()
    {
        var store = new InMemoryPreferencesStore(games: "valorant.exe", monitorEnabled: true);
        store.SetWhitelist("discord.exe");
        var provider = new FakeProcessSnapshotProvider();
        provider.Enqueue(Entry(100, "valorant"), Entry(200, "discord"), Entry(300, "spotify"));
        provider.Enqueue();

        using var monitor = CreateMonitor(provider, store);

        var active = monitor.StartSession(new StartGameSessionRequest("valorant.exe", "all", "normal"));

        Assert.Equal(GameSessionStatuses.Active, active.Status);
        Assert.NotNull(active.DetailedActions);

        Assert.Contains(active.DetailedActions, a => a.ActionType == "game_priority" && a.Pid == 100);
        Assert.Contains(active.DetailedActions, a => a.ActionType == "game_affinity" && a.Pid == 100);
        Assert.All(active.DetailedActions, action => Assert.Equal(100, action.Pid));

        // End session
        monitor.PollOnce();
        var ended = monitor.GetState();

        Assert.Equal(GameSessionStatuses.Idle, ended.Status);
        Assert.NotNull(ended.LastSession);
        Assert.NotNull(ended.LastSession.Restorations);
    }

    private static GameSessionMonitor CreateMonitor(
        IProcessSnapshotProvider provider,
        IPreferencesStore store) =>
        new(NullLogger<GameSessionMonitor>.Instance, provider, new PreferencesService(store), new StubProcessActionManager(), FastOptions);

    private static ProcessSnapshotEntry Entry(
        int pid,
        string name,
        DateTimeOffset? startTimeUtc = null) =>
        new(
            pid,
            name,
            WorkingSetBytes: 4096,
            PriorityClass: "Normal",
            StartTimeUtc: startTimeUtc);

    private sealed class InMemoryPreferencesStore : IPreferencesStore
    {
        private PreferencesDocument _document;

        public InMemoryPreferencesStore(string games, bool monitorEnabled)
            : this(new[] { games }, monitorEnabled)
        {
        }

        public InMemoryPreferencesStore(string[] games, bool monitorEnabled)
        {
            _document = PreferencesDefaults.Create() with
            {
                Games = games,
                MonitorEnabled = monitorEnabled
            };
        }

        public bool FailOnRead { get; init; }

        public PreferencesSnapshot Read()
        {
            if (FailOnRead)
            {
                throw ApiException.StorageUnavailable("Preferências indisponíveis para teste.");
            }

            return new PreferencesSnapshot(_document, PreferencesDefaults.StorageStatusOk);
        }

        public PreferencesSnapshot Mutate(Func<PreferencesDocument, PreferencesDocument> mutate)
        {
            _document = mutate(_document) with { UpdatedAt = DateTimeOffset.UtcNow };
            return new PreferencesSnapshot(_document, PreferencesDefaults.StorageStatusOk);
        }

        public void SetGames(params string[] games) => _document = _document with { Games = games };

        public void SetWhitelist(params string[] whitelist) => _document = _document with { Whitelist = whitelist };

        public void SetMonitorEnabled(bool enabled) => _document = _document with { MonitorEnabled = enabled };

    }

    private sealed class FakeProcessSnapshotProvider : IProcessSnapshotProvider
    {
        private readonly Queue<ProcessSnapshot> _snapshots = new();
        private ProcessSnapshot? _permanent;

        public int ReadCount { get; private set; }

        public void Enqueue(params ProcessSnapshotEntry[] entries) =>
            EnqueueSnapshot(new ProcessSnapshot(
                entries,
                SkippedCount: 0,
                Status: ProcessSnapshotStatuses.Available,
                FailureReason: null,
                DurationMs: 0.5));

        public void EnqueueFailure(string reason) =>
            EnqueueSnapshot(new ProcessSnapshot(
                Array.Empty<ProcessSnapshotEntry>(),
                SkippedCount: 1,
                Status: ProcessSnapshotStatuses.Unavailable,
                FailureReason: reason,
                DurationMs: 2.5));

        public void EnqueueSnapshot(ProcessSnapshot snapshot) => _snapshots.Enqueue(snapshot);

        public void AlwaysReturn(params ProcessSnapshotEntry[] entries) =>
            _permanent = new ProcessSnapshot(
                entries,
                SkippedCount: 0,
                Status: ProcessSnapshotStatuses.Available,
                FailureReason: null,
                DurationMs: 0.5);

        public ProcessSnapshot Read()
        {
            ReadCount++;

            if (_snapshots.Count > 0)
            {
                return _snapshots.Dequeue();
            }

            return _permanent ?? new ProcessSnapshot(
                Array.Empty<ProcessSnapshotEntry>(),
                SkippedCount: 0,
                Status: ProcessSnapshotStatuses.Available,
                FailureReason: null,
                DurationMs: 0.4);
        }

    }

    private sealed class StubProcessActionManager : IProcessActionManager
    {
        private IReadOnlyList<ProcessActionDetail> _actions = Array.Empty<ProcessActionDetail>();

        public IReadOnlyList<ProcessActionDetail> ApplyGameSessionActions(
            int gamePid,
            string gameExecutable,
            string affinityProfile,
            string gamePriority)
        {
            _actions = new[]
            {
                new ProcessActionDetail("game_priority", gameExecutable, gamePid, true, "Normal", "High", null),
                new ProcessActionDetail("game_affinity", gameExecutable, gamePid, true, "0xF", "0x5", null)
            };
            return _actions;
        }

        public IReadOnlyList<ProcessRestorationDetail> RestoreOriginalStates() =>
            new[] { new ProcessRestorationDetail("valorant.exe", 100, true, "original", "original", null) };

        public IReadOnlyList<ProcessActionDetail> GetCurrentActions() => _actions;
        public IReadOnlyList<string> GetCurrentActionSummary() =>
            _actions.Where(action => action.Success)
                .Select(action => $"{action.ActionType}:{action.TargetProcess}:{action.AppliedValue}")
                .ToArray();
    }
}
