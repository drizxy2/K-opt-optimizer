namespace KOpt.Api.Models;

/// <summary>
/// Vocabulário dos estados e encerramentos de sessão do Modo Jogo.
/// </summary>
public static class GameSessionStatuses
{
    public const string Idle = "idle";
    public const string Active = "active";
    public const string Unavailable = "unavailable";
}

public static class GameSessionEndReasons
{
    /// <summary>O processo monitorado desapareceu da lista enquanto havia visibilidade.</summary>
    public const string ProcessExited = "process_exited";

    /// <summary>O jogo deixou de constar na lista de jogos cadastrados.</summary>
    public const string GameUnregistered = "game_unregistered";

    /// <summary>O usuário desativou o monitoramento durante a sessão.</summary>
    public const string MonitoringDisabled = "monitoring_disabled";

    /// <summary>O monitor (backend) foi encerrado com uma sessão aberta.</summary>
    public const string MonitorStopped = "monitor_stopped";

    /// <summary>A sessão foi encerrada manualmente e os estados originais foram restaurados.</summary>
    public const string ManualEnd = "manual_end";
}

public static class ProcessSnapshotStatuses
{
    public const string Available = "available";
    public const string Unavailable = "unavailable";
    public const string Unsupported = "unsupported";
}
