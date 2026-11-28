using KOpt.Api.Models;

namespace KOpt.Api.Services;

public sealed record GameSessionMonitorOptions(
    TimeSpan ActivePollInterval,
    TimeSpan IdlePollInterval,
    TimeSpan ConsumerInactivityTimeout)
{
    public static GameSessionMonitorOptions Default { get; } =
        new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5));
}

public interface IGameSessionMonitor
{
    GameSessionResponse GetState();
    GameSessionResponse GetStateSnapshot();
    GameSessionResponse StartSession(StartGameSessionRequest request);
    GameSessionResponse EndSession();
    void RecordConsumerActivity();
}

public sealed class GameSessionMonitor : IGameSessionMonitor, IHostedService, IDisposable
{
    private readonly ILogger<GameSessionMonitor> _logger;
    private readonly IProcessSnapshotProvider _processProvider;
    private readonly IPreferencesService _preferencesService;
    private readonly IProcessActionManager _actionManager;
    private readonly GameSessionMonitorOptions _options;
    private readonly SemaphoreSlim _wakeupSignal = new(0, 1);
    private readonly object _stateLock = new();

    private CancellationTokenSource? _cts;
    private Task? _backgroundTask;
    private DateTimeOffset _lastConsumerActivity = DateTimeOffset.MinValue;
    private DateTimeOffset _observedAt = DateTimeOffset.UtcNow;

    private GameProcessInfo? _session;
    private DateTimeOffset? _sessionStartTimeUtc;
    private bool _sessionHadVisibilityLoss;
    private GameSessionSummary? _lastSession;
    private IReadOnlyList<string> _additionalMatches = Array.Empty<string>();
    private IReadOnlyList<ProcessActionDetail> _detailedActions = Array.Empty<ProcessActionDetail>();
    private GameSessionError? _lastError;
    private string _status = GameSessionStatuses.Idle;
    private double? _lastReadDurationMs;
    private int _skippedProcessCount;
    private bool _monitoringEnabled;
    private bool _processStateKnown = true;
    private bool _completedFirstCycle;
    private bool _disposed;

    public GameSessionMonitor(
        ILogger<GameSessionMonitor> logger,
        IProcessSnapshotProvider processProvider,
        IPreferencesService preferencesService,
        IProcessActionManager actionManager,
        GameSessionMonitorOptions options)
    {
        _logger = logger;
        _processProvider = processProvider;
        _preferencesService = preferencesService;
        _actionManager = actionManager;
        _options = options;
    }

    public GameSessionResponse GetState()
    {
        lock (_stateLock)
        {
            RecordConsumerActivityLocked();
            return BuildResponseLocked();
        }
    }

    public GameSessionResponse GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return BuildResponseLocked();
        }
    }

    public GameSessionResponse StartSession(StartGameSessionRequest request)
    {
        lock (_stateLock)
        {
            RecordConsumerActivityLocked();

            if (_session is not null)
            {
                throw ApiException.AlreadyExists(
                    "Já existe uma sessão de jogo ativa.",
                    new { field = "gameSession", pid = _session.Pid, executable = _session.Executable });
            }

            var observedAt = DateTimeOffset.UtcNow;
            var preferences = _preferencesService.GetPreferences();

            if (!preferences.MonitorEnabled)
            {
                throw ApiException.Validation(
                    "Não é possível iniciar uma sessão com o monitoramento desativado.",
                    new { field = "monitorEnabled", isEnabled = false });
            }

            var gameToStart = string.IsNullOrWhiteSpace(request.Executable)
                ? preferences.Games.FirstOrDefault()
                : NormalizeExeName(request.Executable);

            if (string.IsNullOrWhiteSpace(gameToStart) || !preferences.Games.Contains(gameToStart, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.Validation(
                    $"O executável '{request.Executable}' não está cadastrado na lista de jogos.",
                    new { field = "executable", value = request.Executable });
            }

            var snapshot = _processProvider.Read();
            if (snapshot.Status != ProcessSnapshotStatuses.Available)
            {
                throw ApiException.StorageUnavailable("Não foi possível ler os processos para iniciar a sessão.");
            }

            var matchingProcess = snapshot.Processes
                .Where(p => string.Equals(NormalizeExeName(p.Name), gameToStart, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Pid)
                .FirstOrDefault();

            if (matchingProcess == null)
            {
                throw ApiException.NotFound(
                    $"O jogo '{gameToStart}' não está em execução no sistema.",
                    new { executable = gameToStart });
            }

            var affinity = request.AffinityProfile ?? preferences.AffinityProfile;
            var priority = request.GamePriority ?? preferences.GamePriority;
            affinity = PreferencesValidator.NormalizeChoice(
                affinity, PreferencesValidator.AllowedAffinityProfiles, "affinityProfile");
            priority = PreferencesValidator.NormalizeChoice(
                priority, PreferencesValidator.AllowedGamePriorities, "gamePriority");

            StartSessionInternalLocked(
                matchingProcess.Pid,
                gameToStart,
                affinity,
                priority,
                snapshot,
                new HashSet<string>(preferences.Games, StringComparer.OrdinalIgnoreCase),
                observedAt,
                isManual: true);

            return BuildResponseLocked();
        }
    }

    public GameSessionResponse EndSession()
    {
        lock (_stateLock)
        {
            RecordConsumerActivityLocked();
            var observedAt = DateTimeOffset.UtcNow;

            if (_session == null)
            {
                throw ApiException.NotFound("Nenhuma sessão de jogo está ativa para ser encerrada.");
            }

            EndSessionLocked(GameSessionEndReasons.ManualEnd, observedAt);
            return BuildResponseLocked();
        }
    }

    public void RecordConsumerActivity()
    {
        lock (_stateLock)
        {
            RecordConsumerActivityLocked();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting GameSessionMonitor background detection loop...");
        _cts = new CancellationTokenSource();
        _backgroundTask = DetectionLoopAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping GameSessionMonitor background detection loop...");
        CancellationTokenSource? cts;
        Task? backgroundTask;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            cts = _cts;
            backgroundTask = _backgroundTask;
        }

        if (cts is null)
        {
            return;
        }

        cts.Cancel();
        if (backgroundTask is not null)
        {
            await Task.WhenAny(backgroundTask, Task.Delay(-1, cancellationToken));
        }

        lock (_stateLock)
        {
            EndSessionLocked(GameSessionEndReasons.MonitorStopped, DateTimeOffset.UtcNow);
        }
    }

    internal void PollOnce()
    {
        var observedAt = DateTimeOffset.UtcNow;

        bool monitoringEnabled;
        IReadOnlyList<string> games;

        try
        {
            var preferences = _preferencesService.GetPreferences();
            monitoringEnabled = preferences.MonitorEnabled;
            games = preferences.Games;
        }
        catch (ApiException ex)
        {
            lock (_stateLock)
            {
                _lastReadDurationMs = null;
                _skippedProcessCount = 0;
                RecordFailureLocked(observedAt, "preferences_unavailable", ex.Message);
            }

            return;
        }

        var registeredGames = new HashSet<string>(games, StringComparer.OrdinalIgnoreCase);
        lock (_stateLock)
        {
            _monitoringEnabled = monitoringEnabled;

            if (!monitoringEnabled)
            {
                EndSessionLocked(GameSessionEndReasons.MonitoringDisabled, observedAt);
                _status = GameSessionStatuses.Idle;
                _processStateKnown = true;
                _additionalMatches = Array.Empty<string>();
                _lastReadDurationMs = null;
                _skippedProcessCount = 0;
                _observedAt = observedAt;
                return;
            }

            if (games.Count == 0)
            {
                EndSessionLocked(GameSessionEndReasons.GameUnregistered, observedAt);
                _status = GameSessionStatuses.Idle;
                _processStateKnown = true;
                _additionalMatches = Array.Empty<string>();
                _lastReadDurationMs = null;
                _skippedProcessCount = 0;
                _observedAt = observedAt;
                return;
            }

            var snapshot = _processProvider.Read();
            _lastReadDurationMs = Math.Round(snapshot.DurationMs, 2);
            _skippedProcessCount = snapshot.SkippedCount;

            if (snapshot.Status != ProcessSnapshotStatuses.Available)
            {
                RecordFailureLocked(
                    observedAt,
                    snapshot.FailureReason ?? "process_read_failed",
                    "Não foi possível ler a lista de processos do sistema.");
                return;
            }

            _lastError = null;
            _processStateKnown = true;
            _observedAt = observedAt;

            if (_session is not null)
            {
                ApplySessionContinuationLocked(snapshot, registeredGames, observedAt);
            }
            else
            {
                _status = GameSessionStatuses.Idle;
                _additionalMatches = Array.Empty<string>();
                _detailedActions = Array.Empty<ProcessActionDetail>();
            }

            _completedFirstCycle = true;
        }
    }

    private void StartSessionInternalLocked(
        int pid,
        string executable,
        string affinityProfile,
        string gamePriority,
        ProcessSnapshot snapshot,
        HashSet<string> registeredGames,
        DateTimeOffset observedAt,
        bool isManual)
    {
        _session = new GameProcessInfo(
            Executable: executable,
            Pid: pid,
            FirstObservedAt: observedAt,
            LastSeenAt: observedAt,
            StartTimeReliable: !isManual && _completedFirstCycle);
        _sessionStartTimeUtc = snapshot.Processes
            .Where(process => process.Pid == pid)
            .Select(process => process.StartTimeUtc)
            .FirstOrDefault();

        _sessionHadVisibilityLoss = false;

        _additionalMatches = snapshot.Processes
            .Where(p => p.Pid != pid && IsRegisteredGame(p.Name, registeredGames))
            .OrderBy(p => p.Pid)
            .Select(p => RegisteredGameName(p.Name, registeredGames))
            .ToArray();

        _detailedActions = _actionManager.ApplyGameSessionActions(
            pid,
            executable,
            affinityProfile,
            gamePriority);
        _status = GameSessionStatuses.Active;

        _logger.LogInformation(
            "Game session started: {Executable} (pid {Pid}); actions applied: {ActionCount}.",
            executable,
            pid,
            _detailedActions.Count);
    }

    private void ApplySessionContinuationLocked(ProcessSnapshot snapshot, HashSet<string> games, DateTimeOffset observedAt)
    {
        var session = _session!;
        var matchingProcess = snapshot.Processes.FirstOrDefault(process =>
            process.Pid == session.Pid &&
            string.Equals(NormalizeExeName(process.Name), session.Executable, StringComparison.OrdinalIgnoreCase));
        if (matchingProcess is null)
        {
            EndSessionLocked(GameSessionEndReasons.ProcessExited, observedAt);
            return;
        }

        if (_sessionStartTimeUtc.HasValue &&
            matchingProcess.StartTimeUtc.HasValue &&
            matchingProcess.StartTimeUtc != _sessionStartTimeUtc)
        {
            EndSessionLocked(GameSessionEndReasons.ProcessExited, observedAt);
            return;
        }

        if (_sessionStartTimeUtc.HasValue && !matchingProcess.StartTimeUtc.HasValue)
        {
            RecordFailureLocked(
                observedAt,
                "process_identity_unavailable",
                "Não foi possível confirmar a identidade do processo do jogo nesta amostra.");
            return;
        }

        if (!_sessionStartTimeUtc.HasValue && matchingProcess.StartTimeUtc.HasValue)
        {
            _sessionStartTimeUtc = matchingProcess.StartTimeUtc;
        }

        if (!games.Contains(session.Executable, StringComparer.OrdinalIgnoreCase))
        {
            EndSessionLocked(GameSessionEndReasons.GameUnregistered, observedAt);
            return;
        }

        _session = session with { LastSeenAt = observedAt };
        _additionalMatches = snapshot.Processes
            .Where(process => process.Pid != session.Pid && IsRegisteredGame(process.Name, games))
            .OrderBy(process => process.Pid)
            .Select(process => RegisteredGameName(process.Name, games))
            .ToArray();
        _status = GameSessionStatuses.Active;
    }

    private void RecordFailureLocked(DateTimeOffset observedAt, string reason, string message)
    {
        _lastError = new GameSessionError(reason, message, observedAt);
        _processStateKnown = false;
        _observedAt = observedAt;

        if (_session is null)
        {
            _status = GameSessionStatuses.Unavailable;
            return;
        }

        _sessionHadVisibilityLoss = true;
        _status = GameSessionStatuses.Active;
    }

    private void EndSessionLocked(string endReason, DateTimeOffset observedAt)
    {
        if (_session is null)
        {
            return;
        }

        var session = _session;
        double? durationSeconds = session.StartTimeReliable && !_sessionHadVisibilityLoss
            ? Math.Round(Math.Max(0, (observedAt - session.FirstObservedAt).TotalSeconds), 1)
            : null;

        var restorations = _actionManager.RestoreOriginalStates().ToList();

        _lastSession = new GameSessionSummary(
            Executable: session.Executable,
            Pid: session.Pid,
            EndedAt: observedAt,
            DurationSeconds: durationSeconds,
            EndReason: endReason,
            VisibilityLossDuringSession: _sessionHadVisibilityLoss,
            Restorations: restorations);

        _logger.LogInformation(
            "Game session ended: {Executable} (pid {Pid}), reason {Reason}, restorations confirmed: {RestoredCount}/{TotalCount}.",
            session.Executable,
            session.Pid,
            endReason,
            restorations.Count(r => r.Confirmed),
            restorations.Count);

        _session = null;
        _sessionStartTimeUtc = null;
        _sessionHadVisibilityLoss = false;
        _additionalMatches = Array.Empty<string>();
        _detailedActions = Array.Empty<ProcessActionDetail>();
        _status = GameSessionStatuses.Idle;
    }

    private void RecordConsumerActivityLocked()
    {
        var now = DateTimeOffset.UtcNow;
        var wasIdle = !IsConsumerActiveLocked(now);
        _lastConsumerActivity = now;

        if (!wasIdle || _disposed || _wakeupSignal.CurrentCount > 0)
        {
            return;
        }

        _wakeupSignal.Release();
    }

    private bool IsConsumerActiveLocked(DateTimeOffset now) =>
        now - _lastConsumerActivity <= _options.ConsumerInactivityTimeout;

    private GameSessionResponse BuildResponseLocked()
    {
        var now = DateTimeOffset.UtcNow;
        var interval = IsConsumerActiveLocked(now) ? _options.ActivePollInterval : _options.IdlePollInterval;
        var actionsSummary = _actionManager.GetCurrentActionSummary();

        return new GameSessionResponse(
            Status: _status,
            MonitoringEnabled: _monitoringEnabled,
            ProcessStateKnown: _processStateKnown,
            PollIntervalMs: (int)interval.TotalMilliseconds,
            ProcessReadDurationMs: _lastReadDurationMs,
            SkippedProcessCount: _skippedProcessCount,
            Game: _session,
            LastSession: _lastSession,
            AdditionalMatches: _additionalMatches,
            ProcessActionsApplied: actionsSummary,
            DetailedActions: _detailedActions,
            LastError: _lastError,
            ObservedAt: _observedAt);
    }

    private static bool IsRegisteredGame(string processName, HashSet<string> games)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var candidate = ToExecutableName(processName);
        return games.Contains(candidate);
    }

    private static string RegisteredGameName(string processName, HashSet<string> games)
    {
        var candidate = ToExecutableName(processName);
        return games.TryGetValue(candidate, out var registered)
            ? registered
            : candidate.ToLowerInvariant();
    }

    private static string NormalizeExeName(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : $"{name}.exe";

    private static string ToExecutableName(string processName) =>
        processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName
            : $"{processName}.exe";

    private async Task DetectionLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TimeSpan delay;

            try
            {
                PollOnce();
                delay = GetNextPollDelay();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error occurred during game session detection cycle.");
                delay = _options.ActivePollInterval;
                lock (_stateLock)
                {
                    RecordFailureLocked(DateTimeOffset.UtcNow, "unhandled_error", ex.Message);
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await _wakeupSignal.WaitAsync(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private TimeSpan GetNextPollDelay()
    {
        lock (_stateLock)
        {
            return IsConsumerActiveLocked(DateTimeOffset.UtcNow) && _monitoringEnabled
                ? _options.ActivePollInterval
                : _options.IdlePollInterval;
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            EndSessionLocked(GameSessionEndReasons.MonitorStopped, DateTimeOffset.UtcNow);
            _cts?.Cancel();
        }
    }
}
