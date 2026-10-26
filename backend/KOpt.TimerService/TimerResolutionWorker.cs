using System.ComponentModel;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace KOpt.TimerService;

internal sealed record TimerResolutionResponse(bool Enabled, bool Applied, string? Error);
internal sealed record TimerResolutionPreference(bool Enabled);

internal sealed class TimerResolutionWorker(
    ILogger<TimerResolutionWorker> logger,
    IHostEnvironment environment) : BackgroundService
{
    private const string PipeName = "KOpt.TimerResolution.v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _statePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "KOpt",
        "TimerService",
        "timer-resolution.json");
    private IDisposable? _lease;
    private bool _enabled;
    private string? _error;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await LoadStateAsync(stoppingToken);
        logger.LogInformation(
            "Timer service started in {Environment}; persisted request enabled: {Enabled}.",
            environment.EnvironmentName,
            _enabled);

        var releaseRetryTask = RetryFailedReleaseAsync(stoppingToken);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await using var pipe = CreatePipe();
                try
                {
                    await pipe.WaitForConnectionAsync(stoppingToken);
                    using var reader = new StreamReader(pipe, leaveOpen: true);
                    await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                    using var commandTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    commandTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                    var command = await ReadCommandAsync(reader, commandTimeout.Token);
                    var response = await HandleCommandAsync(command, stoppingToken);
                    await writer.WriteLineAsync(JsonSerializer.Serialize(response, JsonOptions).AsMemory(), stoppingToken);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("A timer-service pipe request exceeded its read timeout.");
                }
                catch (IOException ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "A local timer-service pipe connection ended unexpectedly.");
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _enabled = false;
                ReleaseLeaseLocked();
            }
        }
        await releaseRetryTask;
    }

    private async Task<TimerResolutionResponse> HandleCommandAsync(
        string? command,
        CancellationToken cancellationToken)
    {
        if (command == "status")
        {
            lock (_gate)
                return CreateResponseLocked();
        }

        if (command is not ("enable" or "disable"))
        {
            lock (_gate)
                return new TimerResolutionResponse(_enabled, _lease is not null, "Comando de temporizador inválido.");
        }

        return await SetEnabledAsync(command == "enable", cancellationToken);
    }

    private static async Task<string?> ReadCommandAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var buffer = new char[16];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(length, 1), cancellationToken);
            if (read == 0)
                return length == 0 ? null : new string(buffer, 0, length);
            if (buffer[length] == '\n')
                return new string(buffer, 0, length).TrimEnd('\r');
            length++;
        }

        throw new InvalidDataException("O comando excedeu o tamanho máximo permitido.");
    }

    private async Task<TimerResolutionResponse> SetEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (enabled && _lease is null && !TryAcquireLeaseLocked())
                return CreateResponseLocked();
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            var temporaryPath = $"{_statePath}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(
                temporaryPath,
                JsonSerializer.Serialize(new TimerResolutionPreference(enabled), JsonOptions),
                cancellationToken);
            File.Move(temporaryPath, _statePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate)
            {
                _error = "Não foi possível salvar o estado do temporizador: " + ex.Message;
                logger.LogError(ex, "Could not persist the timer-resolution service state.");
                if (enabled && !_enabled)
                    ReleaseLeaseLocked();
                return CreateResponseLocked();
            }
        }

        lock (_gate)
        {
            _enabled = enabled;
            _error = null;
            if (!enabled)
                ReleaseLeaseLocked();
            return CreateResponseLocked();
        }
    }

    private async Task LoadStateAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_statePath))
            return;

        var contents = await File.ReadAllTextAsync(_statePath, cancellationToken);
        var state = JsonSerializer.Deserialize<TimerResolutionPreference>(contents, JsonOptions)
            ?? throw new InvalidDataException("O arquivo de estado do temporizador está vazio ou inválido.");
        if (!state.Enabled)
            return;

        lock (_gate)
        {
            _enabled = true;
            TryAcquireLeaseLocked();
        }
    }

    private async Task RetryFailedReleaseAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                lock (_gate)
                {
                    if (!_enabled && _lease is not null)
                        ReleaseLeaseLocked();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private bool TryAcquireLeaseLocked()
    {
        if (_lease is not null)
            return true;

        try
        {
            _lease = TimerResolutionLease.RequestOneMillisecond();
            _error = null;
            return true;
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or Win32Exception or
                                   InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            _error = ex.Message;
            logger.LogError(ex, "Could not request a 1 ms Windows timer resolution.");
            return false;
        }
    }

    private void ReleaseLeaseLocked()
    {
        if (_lease is null)
        {
            _error = null;
            return;
        }

        try
        {
            _lease.Dispose();
            _lease = null;
            _error = null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or DllNotFoundException)
        {
            _error = ex.Message;
            logger.LogWarning(ex, "Could not release the 1 ms Windows timer resolution; release will be retried.");
        }
    }

    private TimerResolutionResponse CreateResponseLocked() =>
        new(_enabled, _lease is not null, _error);

    private static NamedPipeServerStream CreatePipe()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            security);
    }

    private sealed class TimerResolutionLease : IDisposable
    {
        private int _released;

        public static TimerResolutionLease RequestOneMillisecond()
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("A resolução do temporizador requer Windows.");

            var result = timeBeginPeriod(1);
            if (result != 0)
                throw new Win32Exception((int)result, "O Windows recusou a solicitação de resolução de temporizador de 1 ms.");

            return new TimerResolutionLease();
        }

        public void Dispose()
        {
            if (Volatile.Read(ref _released) != 0)
                return;

            var result = timeEndPeriod(1);
            if (result != 0)
                throw new Win32Exception((int)result, "O Windows não confirmou a liberação da resolução de temporizador de 1 ms.");

            Interlocked.Exchange(ref _released, 1);
        }

        [DllImport("winmm.dll", ExactSpelling = true)]
        private static extern uint timeBeginPeriod(uint period);

        [DllImport("winmm.dll", ExactSpelling = true)]
        private static extern uint timeEndPeriod(uint period);
    }
}
