using KOpt.Api.Models;

namespace KOpt.Api.Services;

public class UpgradeAssessmentService
{
    private static readonly TimeSpan MaximumTelemetryAge = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaximumSessionObservationAge = TimeSpan.FromSeconds(10);

    public UpgradeAssessmentResponse Evaluate(
        HardwareResponse hardware,
        TelemetryResponse telemetry,
        GameSessionResponse gameSession)
    {
        var evidence = new List<string>();
        var missingEvidence = new List<string>();
        var now = DateTimeOffset.UtcNow;
        var telemetryIsFresh = IsRecent(telemetry.CapturedAt, now, MaximumTelemetryAge);

        if (!string.IsNullOrWhiteSpace(hardware.Cpu.Model) &&
            !string.Equals(hardware.Cpu.Model, "Unknown CPU", StringComparison.OrdinalIgnoreCase))
        {
            evidence.Add($"Processador identificado: {hardware.Cpu.Model}.");
        }
        else
        {
            missingEvidence.Add("Identificação confiável do modelo do processador.");
        }

        if (hardware.Memory.TotalBytesStatus == "available" && hardware.Memory.TotalBytes is > 0)
        {
            evidence.Add($"Memória instalada identificada: {hardware.Memory.TotalBytes.Value} bytes.");
        }
        else
        {
            missingEvidence.Add("Capacidade de memória instalada.");
        }

        IReadOnlyList<GpuHardwareInfo> gpus = hardware.Gpus is { Count: > 0 } availableGpus
            ? availableGpus
            : hardware.Gpu is { } legacyGpu
                ? new[] { legacyGpu }
                : Array.Empty<GpuHardwareInfo>();
        if (hardware.GpuStatus == "available" && gpus.Count > 0)
        {
            foreach (var gpu in gpus)
            {
                evidence.Add($"Adaptador gráfico identificado: {gpu.Model}.");
                if (gpu.VramStatus == "available" && gpu.VramTotalBytes is > 0)
                {
                    evidence.Add($"VRAM informada para {gpu.Model}: {gpu.VramTotalBytes.Value} bytes.");
                }
            }
        }
        else
        {
            missingEvidence.Add("Identificação confiável dos adaptadores gráficos.");
        }

        if (gpus.Count == 0 || gpus.Any(gpu => gpu.VramStatus != "available" || gpu.VramTotalBytes is not > 0))
        {
            missingEvidence.Add("Capacidade de VRAM de cada adaptador gráfico.");
        }

        if (telemetryIsFresh &&
            telemetry.Cpu.UsageStatus == "available" &&
            telemetry.Cpu.UsagePercent is >= 0 and <= 100)
        {
            evidence.Add($"Uso global da CPU medido: {telemetry.Cpu.UsagePercent.Value:F1}%.");
        }
        else if (!telemetryIsFresh)
        {
            missingEvidence.Add("Amostra recente de telemetria, coletada nos últimos cinco segundos.");
        }
        else
        {
            missingEvidence.Add("Amostra válida de uso da CPU durante a carga analisada.");
        }

        var activeGame = gameSession.Status == "active" &&
            gameSession.Game is not null &&
            IsRecent(gameSession.Game.LastSeenAt, now, MaximumSessionObservationAge)
                ? gameSession.Game.Executable
                : null;
        if (activeGame is not null)
        {
            evidence.Add($"Processo de jogo detectado: {activeGame}; isso não mede o desempenho do jogo.");
        }
        else if (gameSession.Status == "active")
        {
            missingEvidence.Add("Confirmação recente de que a sessão de jogo continua ativa.");
        }
        else
        {
            missingEvidence.Add("Uma sessão de jogo identificada durante a coleta.");
        }

        if (telemetryIsFresh &&
            telemetry.Gpu.UsageStatus == "available" &&
            telemetry.Gpu.UsagePercent is >= 0 and <= 100 &&
            telemetry.Gpu.VramStatus == "available" &&
            telemetry.Gpu.VramUsedBytes is >= 0)
        {
            evidence.Add("Uso da GPU e da VRAM disponíveis na amostra.");
        }
        else
        {
            missingEvidence.Add("Uso real da GPU e da VRAM medidos na mesma sessão de jogo.");
        }
        missingEvidence.Add("Identificação de qual adaptador gráfico está sendo usado pelo jogo.");

        if (telemetryIsFresh &&
            telemetry.Frametime is
            {
                Available: true,
                Status: "available",
                AverageMs: > 0,
                P95Ms: > 0,
                SamplesMs.Count: > 0
            })
        {
            evidence.Add("Amostras reais de frametime médio e P95 disponíveis.");
        }
        else
        {
            missingEvidence.Add("Amostras reais de frametime médio e P95 durante o jogo.");
        }

        var workloadMeasurementsAvailable =
            !string.IsNullOrWhiteSpace(hardware.Cpu.Model) &&
            !string.Equals(hardware.Cpu.Model, "Unknown CPU", StringComparison.OrdinalIgnoreCase) &&
            hardware.Memory.TotalBytesStatus == "available" &&
            hardware.Memory.TotalBytes is > 0 &&
            hardware.GpuStatus == "available" &&
            gpus.Count > 0 &&
            gpus.All(gpu => gpu is { VramStatus: "available", VramTotalBytes: > 0 }) &&
            activeGame is not null &&
            telemetryIsFresh &&
            telemetry.Cpu.UsageStatus == "available" &&
            telemetry.Cpu.UsagePercent is >= 0 and <= 100 &&
            telemetry.Gpu.UsageStatus == "available" &&
            telemetry.Gpu.UsagePercent is >= 0 and <= 100 &&
            telemetry.Gpu.VramStatus == "available" &&
            telemetry.Gpu.VramUsedBytes is >= 0 &&
            telemetry.Frametime is
            {
                Available: true,
                Status: "available",
                AverageMs: > 0,
                P95Ms: > 0,
                SamplesMs.Count: > 0
            };

        missingEvidence.Add("Uso por núcleo ou pelo processo do jogo para diferenciar limite de CPU de carga global.");
        missingEvidence.Add("Capturas repetidas e comparáveis para confirmar que a limitação é consistente.");
        missingEvidence.Add("Placa-mãe/BIOS, fonte, configuração de memória, orçamento e mercado antes de indicar modelos específicos.");

        var status = workloadMeasurementsAvailable ? "rules_not_validated" : "insufficient_evidence";
        var summary = workloadMeasurementsAvailable
            ? "Nenhum upgrade recomendado: as regras para relacionar medições a componentes e confirmar compatibilidade ainda não foram validadas."
            : "Nenhum upgrade recomendado: os dados atuais não demonstram uma limitação consistente nem confirmam compatibilidade.";

        return new UpgradeAssessmentResponse(
            Status: status,
            Summary: summary,
            Hardware: hardware,
            Telemetry: telemetry,
            ActiveGame: activeGame,
            Evidence: evidence,
            MissingEvidence: missingEvidence,
            Recommendations: Array.Empty<UpgradeRecommendation>(),
            EvaluatedAt: DateTimeOffset.UtcNow
        );
    }

    private static bool IsRecent(DateTimeOffset timestamp, DateTimeOffset now, TimeSpan maximumAge)
    {
        var age = now - timestamp;
        return age >= TimeSpan.Zero && age <= maximumAge;
    }
}
