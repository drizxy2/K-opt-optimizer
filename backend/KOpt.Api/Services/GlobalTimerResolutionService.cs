using System.IO.Pipes;
using System.Text.Json;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IGlobalTimerResolutionService
{
    Task<TimerResolutionResponse> GetStatusAsync(CancellationToken cancellationToken);
    Task<TimerResolutionResponse> SetEnabledAsync(bool enabled, CancellationToken cancellationToken);
}

public sealed class GlobalTimerResolutionService(
    IPreferencesService preferencesService,
    ILogger<GlobalTimerResolutionService> logger) : IGlobalTimerResolutionService
{
    private const string PipeName = "KOpt.TimerResolution.v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<TimerResolutionResponse> GetStatusAsync(CancellationToken cancellationToken) =>
        SendCommandAsync("status", cancellationToken);

    public async Task<TimerResolutionResponse> SetEnabledAsync(bool enabled, CancellationToken cancellationToken)
    {
        var previous = await SendCommandAsync("status", cancellationToken);
        var response = await SendCommandAsync(enabled ? "enable" : "disable", cancellationToken);
        if (response.Error is not null || response.Enabled != enabled || response.Applied != enabled)
            return response;

        try
        {
            preferencesService.SetTweakPreference("system-timer-resolution", enabled);
            return response;
        }
        catch (ApiException ex)
        {
            logger.LogError(ex, "Could not persist the timer-resolution preference after the service confirmed it.");
            try
            {
                var rollback = await SendCommandAsync(
                    previous.Enabled ? "enable" : "disable",
                    CancellationToken.None);
                if (rollback.Error is not null ||
                    rollback.Enabled != previous.Enabled ||
                    rollback.Applied != previous.Applied)
                {
                    throw ApiException.PersistenceFailure(
                        "A preferência do temporizador não foi salva e a reversão no serviço não foi confirmada.",
                        new { rollbackConfirmed = false, rollback.Error });
                }
            }
            catch (TimerResolutionServiceUnavailableException rollbackException)
            {
                logger.LogError(rollbackException, "Timer-resolution rollback could not be confirmed.");
                throw ApiException.PersistenceFailure(
                    "A preferência do temporizador não foi salva e não foi possível confirmar a reversão no serviço.",
                    new { rollbackConfirmed = false });
            }

            throw;
        }
    }

    private async Task<TimerResolutionResponse> SendCommandAsync(
        string command,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(
                ".",
                PipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);
            await pipe.ConnectAsync(1500, cancellationToken);
            using var reader = new StreamReader(pipe, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(command.AsMemory(), cancellationToken);
            var responseLine = await reader.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(responseLine))
                throw new InvalidDataException("O serviço do temporizador retornou uma resposta vazia.");

            var response = JsonSerializer.Deserialize<TimerResolutionResponse>(responseLine, JsonOptions);
            return response ?? throw new InvalidDataException("O serviço do temporizador retornou uma resposta inválida.");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or
                                   JsonException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Could not communicate with the K-OPT timer-resolution service.");
            throw new TimerResolutionServiceUnavailableException(
                "O serviço do temporizador do K-OPT não está instalado ou não está disponível.",
                ex);
        }
    }
}

public sealed class TimerResolutionServiceUnavailableException(string message, Exception innerException)
    : Exception(message, innerException);
