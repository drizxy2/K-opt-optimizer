using KOpt.Api.Models;
using KOpt.Api.Services;
using System.Security.Cryptography;
using System.Text;

namespace KOpt.Api.Endpoints;

public static class ContractEndpoints
{
    public static void MapContractEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/host/shutdown", (
            HttpContext context,
            IConfiguration configuration,
            IHostApplicationLifetime lifetime) =>
        {
            var expectedToken = configuration["KOpt:HostShutdownToken"];
            var suppliedToken = context.Request.Headers["X-KOpt-Host-Token"].ToString();
            if (string.IsNullOrWhiteSpace(expectedToken) ||
                !TokensMatch(expectedToken, suppliedToken))
            {
                return Results.NotFound();
            }

            context.Response.OnCompleted(() =>
            {
                lifetime.StopApplication();
                return Task.CompletedTask;
            });
            return Results.Accepted();
        })
        .WithName("ShutdownDesktopBackend")
        .WithTags("Host")
        .ExcludeFromDescription();

        var publicApi = app.MapGroup("/api/v1");

        // Health
        publicApi.MapGet("/health", () =>
            Results.Ok(new { status = "ok", version = "v1" }))
            .WithName("HealthCheck")
            .WithTags("Health");

        var legal = app.MapGroup("/api/v1/legal");
        legal.MapGet("/consent", (IEulaConsentStore consentStore) =>
            Results.Ok(consentStore.GetStatus()))
            .WithName("GetEulaConsent")
            .WithTags("Legal");

        legal.MapPost("/consent", (AcceptEulaConsentRequest request, IEulaConsentStore consentStore) =>
            Results.Ok(consentStore.Accept(request.Version)))
            .WithName("AcceptEulaConsent")
            .WithTags("Legal");

        var api = app.MapGroup("/api/v1").AddEndpointFilter(async (context, next) =>
        {
            var consentStore = context.HttpContext.RequestServices.GetRequiredService<IEulaConsentStore>();
            if (!consentStore.GetStatus().Accepted)
            {
                return Results.Json(
                    new ErrorResponse(
                        "EULA_CONSENT_REQUIRED",
                        "É necessário aceitar a versão atual do termo antes de usar os recursos do K-OPT."),
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await next(context);
        });

        // Hardware
        api.MapGet("/system/hardware", (IHardwareReader reader, bool? simulateUnavailable) =>
        {
            if (simulateUnavailable == true)
            {
                return Results.Json(
                    new ErrorResponse("HARDWARE_UNAVAILABLE", "Não foi possível ler as informações de hardware.", new { reason = "AccessDenied" }),
                    statusCode: 503
                );
            }

            var response = reader.ReadHardwareInfo();
            return Results.Ok(response);
        })
        .WithName("GetHardware")
        .WithTags("System");

        // Telemetry
        api.MapGet("/system/telemetry", (ITelemetryService telemetryService, bool? simulateUnavailable) =>
        {
            if (simulateUnavailable == true)
            {
                return Results.Json(
                    new ErrorResponse("TELEMETRY_UNAVAILABLE", "Coleta de telemetria indisponível no momento."),
                    statusCode: 503
                );
            }

            var response = telemetryService.GetLatestTelemetry();
            return Results.Ok(response);
        })
        .WithName("GetTelemetry")
        .WithTags("System");

        api.MapGet("/system/timer-resolution", async (
            IGlobalTimerResolutionService timerResolution,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var response = await timerResolution.GetStatusAsync(cancellationToken);
                return response.Error is null
                    ? Results.Ok(response)
                    : Results.Json(
                        new ErrorResponse("TIMER_RESOLUTION_UNAVAILABLE", response.Error),
                        statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (TimerResolutionServiceUnavailableException ex)
            {
                return Results.Json(
                    new ErrorResponse("TIMER_SERVICE_UNAVAILABLE", ex.Message),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        })
        .WithName("GetTimerResolution")
        .WithTags("System");

        api.MapPut("/system/timer-resolution", async (
            SetTimerResolutionRequest request,
            IGlobalTimerResolutionService timerResolution,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var response = await timerResolution.SetEnabledAsync(request.Enabled, cancellationToken);
                return response.Error is null && response.Enabled == request.Enabled &&
                       response.Applied == request.Enabled
                    ? Results.Ok(response)
                    : Results.Json(
                        new ErrorResponse(
                            "TIMER_RESOLUTION_UNAVAILABLE",
                            response.Error ?? "O serviço não confirmou o estado solicitado."),
                        statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (TimerResolutionServiceUnavailableException ex)
            {
                return Results.Json(
                    new ErrorResponse("TIMER_SERVICE_UNAVAILABLE", ex.Message),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        })
        .WithName("SetTimerResolution")
        .WithTags("System");

        api.MapGet("/diagnostics/upgrades", (
            IHardwareReader hardwareReader,
            ITelemetryService telemetryService,
            IGameSessionMonitor gameSessionMonitor,
            UpgradeAssessmentService assessmentService) =>
        {
            var assessment = assessmentService.Evaluate(
                hardwareReader.ReadHardwareInfo(),
                telemetryService.GetLatestTelemetry(),
                gameSessionMonitor.GetStateSnapshot());
            return Results.Ok(assessment);
        })
        .WithName("GetUpgradeAssessment")
        .WithTags("Diagnostics");

        // Processes
        api.MapGet("/system/processes", (IProcessSnapshotProvider processSnapshotProvider, bool? simulateUnavailable) =>
        {
            if (simulateUnavailable == true)
            {
                return Results.Json(
                    new ErrorResponse("PROCESSES_UNAVAILABLE", "Falha ao listar processos do sistema."),
                    statusCode: 503
                );
            }

            var snapshot = processSnapshotProvider.Read();
            if (snapshot.Status != ProcessSnapshotStatuses.Available)
            {
                return Results.Json(
                    new ErrorResponse(
                        "PROCESSES_UNAVAILABLE",
                        "Não foi possível ler a lista de processos deste computador.",
                        new { reason = snapshot.FailureReason, status = snapshot.Status }),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var response = new ProcessResponse(
                Processes: snapshot.Processes
                    .Select(process => new ProcessItem(
                        process.Pid,
                        process.Name,
                        process.CpuUsagePercent,
                        process.WorkingSetBytes,
                        process.PriorityClass))
                    .OrderBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(process => process.Pid)
                    .ToArray(),
                CapturedAt: DateTimeOffset.UtcNow,
                DataSource: "windows_process_snapshot",
                SkippedProcessCount: snapshot.SkippedCount);

            return Results.Ok(response);
        })
        .WithName("GetProcesses")
        .WithTags("System");

        // Preferences: persistidas em disco; erros padronizados (400/404/409/500/503)
        api.MapGet("/preferences", (IPreferencesService preferences) =>
            Results.Ok(preferences.GetPreferences()))
            .WithName("GetPreferences")
            .WithTags("Preferences");

        api.MapPut("/preferences", (UpdatePreferencesRequest request, IPreferencesService preferences) =>
            Results.Ok(preferences.UpdatePreferences(request)))
            .WithName("UpdatePreferences")
            .WithTags("Preferences");

        // Games: visão da lista de jogos do mesmo documento de preferências.
        api.MapGet("/games", (IPreferencesService preferences) =>
            Results.Ok(preferences.GetGames()))
            .WithName("GetGames")
            .WithTags("Preferences");

        api.MapPost("/games", (ExecutableRequest request, IPreferencesService preferences) =>
            Results.Created("/api/v1/games", preferences.AddGame(request)))
            .WithName("AddGame")
            .WithTags("Preferences");

        api.MapDelete("/games/{executable}", (string executable, IPreferencesService preferences) =>
            Results.Ok(preferences.RemoveGame(executable)))
            .WithName("RemoveGame")
            .WithTags("Preferences");

        api.MapPut("/games/{executable}/path", (
            string executable,
            ExecutablePathRequest request,
            IPreferencesService preferences) =>
                Results.Ok(preferences.SetGameExecutablePath(executable, request)))
            .WithName("SetGameExecutablePath")
            .WithTags("Preferences");

        api.MapGet("/games/{executable}/tweaks", (
            string executable,
            IPreferencesService preferences,
            IWindowsTweakManager tweakManager) =>
        {
            var settings = preferences.GetPreferences().GameExecutablePaths ?? new Dictionary<string, string>();
            var path = settings.FirstOrDefault(pair =>
                pair.Key.Equals(executable, StringComparison.OrdinalIgnoreCase)).Value;
            return Results.Ok(tweakManager.GetGameExecutableStatus(executable, path));
        })
        .WithName("GetGameExecutableTweaks")
        .WithTags("Tweaks");

        api.MapPost("/games/{executable}/tweaks/{id}", (
            string executable,
            string id,
            ApplyWindowsTweakRequest request,
            IPreferencesService preferences,
            IWindowsTweakManager tweakManager) =>
        {
            var settings = preferences.GetPreferences().GameExecutablePaths ?? new Dictionary<string, string>();
            var path = settings.FirstOrDefault(pair =>
                pair.Key.Equals(executable, StringComparison.OrdinalIgnoreCase)).Value;
            var response = tweakManager.ApplyToGameExecutable(executable, path, id, request);
            return response.Success
                ? Results.Ok(response)
                : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
        })
        .WithName("ApplyGameExecutableTweak")
        .WithTags("Tweaks");

        // Whitelist: mesma regra, sobre a lista de processos protegidos.
        api.MapGet("/whitelist", (IPreferencesService preferences) =>
            Results.Ok(preferences.GetWhitelist()))
            .WithName("GetWhitelist")
            .WithTags("Preferences");

        api.MapPost("/whitelist", (ExecutableRequest request, IPreferencesService preferences) =>
            Results.Created("/api/v1/whitelist", preferences.AddWhitelistEntry(request)))
            .WithName("AddWhitelistEntry")
            .WithTags("Preferences");

        api.MapDelete("/whitelist/{executable}", (string executable, IPreferencesService preferences) =>
            Results.Ok(preferences.RemoveWhitelistEntry(executable)))
            .WithName("RemoveWhitelistEntry")
            .WithTags("Preferences");

        // Modo Jogo (etapa 8): detecção, aplicação de ações e restauração confirmada.
        api.MapGet("/game-mode/session", (IGameSessionMonitor monitor) =>
            Results.Ok(monitor.GetState()))
            .WithName("GetGameSession")
            .WithTags("GameMode");

        api.MapPost("/game-mode/session", (StartGameSessionRequest request, IGameSessionMonitor monitor) =>
            Results.Ok(monitor.StartSession(request)))
            .WithName("StartGameSession")
            .WithTags("GameMode");

        api.MapPost("/game-mode/session/end", (IGameSessionMonitor monitor) =>
            Results.Ok(monitor.EndSession()))
            .WithName("EndGameSession")
            .WithTags("GameMode");

        api.MapGet("/tweaks", (IWindowsTweakManager tweakManager) =>
        {
            tweakManager.InitializeOriginalSnapshots();
            return Results.Ok(tweakManager.GetStatus());
        })
            .WithName("GetTweaks")
            .WithTags("Tweaks");

        api.MapPost("/tweaks/apply", () =>
            Results.Json(
                new ErrorResponse(
                    "ENDPOINT_RETIRED",
                    "Use POST /api/v1/tweaks/{id}; alterações passam pelo diário de backup e restauração."),
                statusCode: StatusCodes.Status410Gone))
            .WithName("ApplyTweaks")
            .WithTags("Tweaks");

        api.MapPost("/tweaks/{id}", (string id, ApplyWindowsTweakRequest request, IWindowsTweakManager tweakManager) =>
        {
            var response = tweakManager.Apply(id, request);
            return response.Success
                ? Results.Ok(response)
                : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
        })
        .WithName("ApplySingleTweak")
        .WithTags("Tweaks");
    }

    private static bool TokensMatch(string expected, string supplied)
    {
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        return CryptographicOperations.FixedTimeEquals(expectedHash, suppliedHash);
    }
}
