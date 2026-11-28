namespace KOpt.Api.Services;

public interface IExperimentalTweakRunStateStore
{
    bool WasPreviousRunInterrupted();
    void MarkRunning();
    void MarkCleanlyStopped();
}

public sealed class JsonFileExperimentalTweakRunStateStore(string? path = null) : IExperimentalTweakRunStateStore
{
    private sealed record RunState(bool CleanShutdown);

    private readonly string _path = path ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KOpt",
        "experimental-run-state.json");
    private readonly object _gate = new();

    public bool WasPreviousRunInterrupted()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
                return false;

            try
            {
                var state = System.Text.Json.JsonSerializer.Deserialize<RunState>(File.ReadAllText(_path))
                    ?? throw new InvalidDataException("O estado de execução dos ajustes experimentais está vazio ou inválido.");
                return !state.CleanShutdown;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
            {
                TryQuarantineCorruptState();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return true;
            }
        }
    }

    private void TryQuarantineCorruptState()
    {
        try
        {
            if (!File.Exists(_path))
                return;

            var directory = Path.GetDirectoryName(_path) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(_path);
            var extension = Path.GetExtension(_path);
            var timestamp = DateTimeOffset.UtcNow.ToString(
                "yyyyMMdd-HHmmss-fff",
                System.Globalization.CultureInfo.InvariantCulture);
            var quarantinePath = Path.Combine(directory, $"{name}.corrupt-{timestamp}{extension}");
            File.Move(_path, quarantinePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   NotSupportedException or ArgumentException)
        {
        }
    }

    public void MarkRunning() => Write(new RunState(CleanShutdown: false));

    public void MarkCleanlyStopped() => Write(new RunState(CleanShutdown: true));

    private void Write(RunState state)
    {
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_path)
                ?? throw new InvalidOperationException("O caminho do estado de execução não tem diretório.");
            Directory.CreateDirectory(directory);
            var temporaryPath = $"{_path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporaryPath, System.Text.Json.JsonSerializer.Serialize(state));
                if (File.Exists(_path))
                    File.Replace(temporaryPath, _path, null);
                else
                    File.Move(temporaryPath, _path);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
    }
}

public sealed class ExperimentalTweakRecoveryService(
    IWindowsTweakManager tweakManager,
    IExperimentalTweakRunStateStore runStateStore,
    ILogger<ExperimentalTweakRecoveryService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (runStateStore.WasPreviousRunInterrupted())
        {
            tweakManager.RestoreExperimentalTweaks();
            logger.LogInformation("Experimental tweaks from an interrupted run were restored before the backend accepted requests.");
        }

        runStateStore.MarkRunning();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            runStateStore.MarkCleanlyStopped();
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "The K-OPT shutdown could not be recorded; experimental recovery will be retried on next startup.");
        }

        return Task.CompletedTask;
    }
}
