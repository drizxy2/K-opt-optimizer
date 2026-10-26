using System.Runtime.Versioning;
using System.Diagnostics;
using System.Text.Json;
using System.ComponentModel;
using System.Management;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

internal sealed class HagsHelperBlockedException(string message, Exception innerException)
    : Exception(message, innerException) { }

internal sealed class WindowsPolicyBlockedException(string message, Exception innerException)
    : Exception(message, innerException) { }

public interface IWindowsTweakAdapter
{
    bool IsAvailable(string id, out string? limitation);
    bool IsGameExecutableTweakAvailable(string id, string executablePath, out string? limitation) =>
        IsAvailable(id, out limitation);
    string GetObservedState(string id) => "unknown";
    long? GetObservedValue(string id) => null;
    string GetObservedGameExecutableTweakState(string id, string executablePath) => "unknown";
    string CaptureOriginalState(string id);
    string CaptureGameExecutableTweakState(string id, string executablePath) =>
        throw new NotSupportedException("O ajuste por executável não está disponível.");
    bool IsOriginalState(string id, string snapshotJson) => false;
    bool IsOriginalGameExecutableTweakState(string id, string snapshotJson) => false;
    bool IsDesiredEnabledState(string id) => false;
    bool IsDesiredDisabledState(string id) => false;
    bool IsSnapshotDesiredState(string id, string snapshotJson, bool enabled) => false;
    void EnableWithSnapshot(string id, string snapshotJson) => Enable(id);
    bool IsGameExecutableSnapshotDesiredState(string id, string snapshotJson, bool enabled) => false;
    void SetGameExecutableTweakEnabled(string id, string executablePath, bool enabled) =>
        throw new NotSupportedException("O ajuste por executável não está disponível.");
    void RestoreGameExecutableTweakState(string id, string snapshotJson) =>
        throw new NotSupportedException("O ajuste por executável não está disponível.");
    bool IsHagsSnapshotDisabled(string snapshotJson) => false;
    void SetRegistryValue(string id, long value) =>
        throw new NotSupportedException("Este ajuste de Registro não está disponível.");
    void Enable(string id);
    void Disable(string id) => throw new NotSupportedException("A desativação não está disponível para este ajuste.");
    void Restore(string id, string snapshotJson);
}

public interface IWindowsTweakManager
{
    WindowsTweaksResponse GetStatus();
    GameExecutableTweaksResponse GetGameExecutableStatus(string executable, string? executablePath);
    void InitializeOriginalSnapshots();
    WindowsTweakOperationResponse Apply(string id, ApplyWindowsTweakRequest? request);
    WindowsTweakOperationResponse ApplyToGameExecutable(
        string executable,
        string? executablePath,
        string id,
        ApplyWindowsTweakRequest? request);
    void RestoreExperimentalTweaks();
}

public sealed class WindowsTweakManager : IWindowsTweakManager
{
    private readonly IWindowsTweakAdapter adapter;
    private readonly IWindowsTweakJournal journal;
    private readonly IOriginalTweakSnapshotStore originalSnapshots;
    private readonly object _gate = new();
    private static readonly string[] ExperimentalRegistryTweakIds =
    [
        "game-bar-dvr-disable",
        "disable-background-apps-hkcu",
        "visual-effects-performance",
        "win32-priority-separation",
        .. RegistryTweakDefinitions.MachineDwordTweaks.Select(item => item.Id)
    ];
    private static readonly string[] SnapshotManagedTweakIds =
    [
        "windows-game-mode",
        "high-performance-power-plan",
        "hags",
        "telemetry-service-pause",
        "win32-priority-separation",
        "game-bar-dvr-disable",
        "disable-background-apps-hkcu",
        "visual-effects-performance",
        .. RegistryTweakDefinitions.MachineDwordTweaks.Select(item => item.Id)
    ];
    private const string PerGameJournalPrefix = "per-game|";

    private static readonly string[] PerGameTweakIds =
    [
        "high-performance-gpu",
        "disable-fullscreen-optimizations"
    ];

    public WindowsTweakManager(
        IWindowsTweakAdapter adapter,
        IWindowsTweakJournal journal,
        IOriginalTweakSnapshotStore originalSnapshots)
    {
        this.adapter = adapter;
        this.journal = journal;
        this.originalSnapshots = originalSnapshots;
    }

    public WindowsTweakManager(IWindowsTweakAdapter adapter, IWindowsTweakJournal journal)
        : this(adapter, journal, new InMemoryOriginalTweakSnapshotStore())
    {
    }

    public WindowsTweaksResponse GetStatus()
    {
        lock (_gate)
        {
            ReconcileOriginalStates();
            var active = journal.Read();
            var statuses = TweakCatalog.KnownIds.Select(id =>
            {
                var available = adapter.IsAvailable(id, out var limitation);
                var observedState = adapter.GetObservedState(id);
                var hasObservedState =
                    id is "hags" or "windows-game-mode" or "telemetry-service-pause" or
                        "win32-priority-separation" or "game-bar-dvr-disable" or
                        "disable-background-apps-hkcu" or "visual-effects-performance" ||
                    RegistryTweakDefinitions.TryGet(id, out _);
                var requiresAdministrator = id is "hags" or "telemetry-service-pause" or "win32-priority-separation";
                var rebootRequired = id is "hags" or "win32-priority-separation";
                if (RegistryTweakDefinitions.TryGet(id, out var definition))
                {
                    requiresAdministrator = definition.RequiresAdministrator;
                    rebootRequired = definition.RebootRequired;
                }
                return new WindowsTweakStatus(
                    id,
                    hasObservedState ? observedState == "enabled" : active.ContainsKey(id),
                    available,
                    requiresAdministrator,
                    rebootRequired,
                    limitation,
                    observedState,
                    active.ContainsKey(id),
                    id == "win32-priority-separation" || RegistryTweakDefinitions.TryGet(id, out _)
                        ? adapter.GetObservedValue(id)
                        : null,
                    originalSnapshots.Read().ContainsKey(id));
            }).ToArray();
            return new WindowsTweaksResponse(statuses);
        }
    }

    public void InitializeOriginalSnapshots()
    {
        lock (_gate)
        {
            foreach (var state in journal.Read().Values)
                PersistOriginalSnapshot(state);

            foreach (var id in SnapshotManagedTweakIds)
            {
                if (originalSnapshots.Read().ContainsKey(id) ||
                    !adapter.IsAvailable(id, out _))
                    continue;

                var state = new WindowsTweakOriginalState(
                    id,
                    adapter.CaptureOriginalState(id),
                    DateTimeOffset.UtcNow);
                PersistOriginalSnapshot(state);
            }
        }
    }

    public GameExecutableTweaksResponse GetGameExecutableStatus(string executable, string? executablePath)
    {
        var normalizedExecutable = PreferencesValidator.RequireExecutableName(executable, "games");
        var pathConfigured = !string.IsNullOrWhiteSpace(executablePath);
        lock (_gate)
        {
            ReconcileOriginalStates();
            var path = string.Empty;
            var hasPath = pathConfigured &&
                PreferencesValidator.TryNormalizeExecutablePath(executablePath, normalizedExecutable, out path);
            var fileExists = hasPath && File.Exists(path);
            if (fileExists)
            {
                foreach (var id in PerGameTweakIds)
                {
                    if (adapter.IsGameExecutableTweakAvailable(id, path, out _))
                        EnsureGameExecutableOriginalSnapshot(id, path);
                }
            }
            var statuses = PerGameTweakIds.Select(id =>
            {
                string? limitation = null;
                var available = hasPath && adapter.IsGameExecutableTweakAvailable(id, path, out limitation);
                var observedState = fileExists
                    ? adapter.GetObservedGameExecutableTweakState(id, path)
                    : "unavailable";
                var key = hasPath ? GetPerGameJournalKey(id, path) : string.Empty;
                var backupAvailable = false;
                if (hasPath && journal.Read().TryGetValue(key, out var saved))
                {
                    if (adapter.IsOriginalGameExecutableTweakState(id, saved.SnapshotJson))
                        journal.Remove(key);
                    else
                        backupAvailable = true;
                }
                var effectiveLimitation = !pathConfigured
                    ? "Associe o caminho completo do executável cadastrado antes de configurar este ajuste."
                    : !fileExists
                        ? "O caminho associado não aponta para um executável válido disponível neste computador."
                        : limitation;

                return new WindowsTweakStatus(
                    id,
                    observedState == "enabled",
                    available && fileExists,
                    RequiresAdministrator: false,
                    RebootRequired: false,
                    Limitation: effectiveLimitation,
                    ObservedState: observedState,
                    RollbackBackupAvailable: backupAvailable,
                    OriginalSnapshotAvailable: hasPath &&
                        originalSnapshots.Read().ContainsKey(GetPerGameJournalKey(id, path)));
            }).ToArray();

            return new GameExecutableTweaksResponse(normalizedExecutable, pathConfigured, fileExists, statuses);
        }
    }

    public WindowsTweakOperationResponse ApplyToGameExecutable(
        string executable,
        string? executablePath,
        string id,
        ApplyWindowsTweakRequest? request)
    {
        var normalizedExecutable = PreferencesValidator.RequireExecutableName(executable, "games");
        if (!PerGameTweakIds.Contains(id, StringComparer.Ordinal))
            throw ApiException.NotFound("O ajuste por executável solicitado não existe.", new { id });
        if (request is null)
            throw ApiException.Validation("O corpo da requisição não pode ser nulo.", new { field = "request" });
        if (!request.InformedConfirmation || !request.RollbackBackupAcknowledged)
            throw ApiException.Validation(
                "Confirme os riscos e a existência do backup de reversão antes de alterar a preferência do aplicativo.",
                new { reason = "confirmation_required", informedConfirmationRequired = true, rollbackBackupRequired = true });
        if (!PreferencesValidator.TryNormalizeExecutablePath(executablePath, normalizedExecutable, out var path))
            return new WindowsTweakOperationResponse(
                id, false, false, false,
                "Associe um caminho absoluto válido para este executável antes de aplicar o ajuste.");

        lock (_gate)
        {
            ReconcileOriginalStates();
            if (!adapter.IsGameExecutableTweakAvailable(id, path, out var limitation))
                return new WindowsTweakOperationResponse(
                    id, false, false, false, limitation ?? "O ajuste por executável não está disponível.");
            if (!File.Exists(path))
                return new WindowsTweakOperationResponse(
                    id, false, false, false,
                    "O arquivo associado não existe mais neste computador; atualize o caminho antes de continuar.");

            EnsureGameExecutableOriginalSnapshot(id, path);
            if (!request.Enabled)
                return RestoreOriginalGameExecutableTweak(id, path);

            return ApplyGameExecutableTweakLocked(id, path, request);
        }
    }

    public WindowsTweakOperationResponse Apply(string id, ApplyWindowsTweakRequest? request)
    {
        if (!TweakCatalog.IsKnown(id))
            throw ApiException.NotFound("O ajuste solicitado não existe.", new { id });
        if (request is null)
            throw ApiException.Validation("O corpo da requisição não pode ser nulo.", new { field = "request" });
        if (!request.InformedConfirmation || !request.RollbackBackupAcknowledged)
            throw ApiException.Validation(
                "Confirme os riscos e a existência do backup de reversão antes de alterar o Windows.",
                new { reason = "confirmation_required", informedConfirmationRequired = true, rollbackBackupRequired = true });

        lock (_gate)
        {
            ReconcileOriginalStates();
            if (!adapter.IsAvailable(id, out var limitation))
                return new WindowsTweakOperationResponse(
                    id, journal.Read().ContainsKey(id), false, id == "hags",
                    limitation ?? "A operação não está disponível neste sistema.");

            EnsureOriginalSnapshot(id);
            if (!request.Enabled && SnapshotManagedTweakIds.Contains(id, StringComparer.Ordinal))
                return RestoreOriginalTweak(id);

            if (id == "hags")
                return ApplyHags(request);
            if (id == "windows-game-mode")
                return ApplyGameMode(request);
            if (id == "telemetry-service-pause")
                return ApplyDiagTrack(request);
            if (id == "win32-priority-separation")
                return ApplyWin32PrioritySeparation(request);
            if (RegistryTweakDefinitions.TryGet(id, out var registryDefinition))
                return ApplyMachineRegistryTweak(registryDefinition, request);
            if (id is "game-bar-dvr-disable" or "disable-background-apps-hkcu" or "visual-effects-performance")
                return ApplyObservedRegistryTweak(id, request);

            var active = journal.Read();
            if (active.TryGetValue(id, out var existingSnapshot))
                PersistOriginalSnapshot(existingSnapshot);
            if (request.Enabled)
            {
                if (active.ContainsKey(id))
                    return new WindowsTweakOperationResponse(id, true, true, false, "O ajuste já está ativo.");
                if (adapter.IsDesiredEnabledState(id))
                {
                    return new WindowsTweakOperationResponse(
                        id, false, true, false,
                        "A configuração já está ativa no Windows; nenhuma alteração foi aplicada nem registrada pelo K-OPT.");
                }

                var original = new WindowsTweakOriginalState(
                    id, adapter.CaptureOriginalState(id), DateTimeOffset.UtcNow);
                journal.Save(original);
                if (!journal.Read().TryGetValue(id, out var verified) || verified != original)
                    throw new IOException("O backup de reversão não pôde ser verificado; nenhuma alteração foi aplicada.");
                PersistOriginalSnapshot(original);

                try
                {
                    adapter.Enable(id);
                }
                catch (Exception applyError)
                {
                    if (applyError is OperationCanceledException)
                    {
                        journal.Remove(id);
                        return new WindowsTweakOperationResponse(
                            id, false, false, false,
                            "A solicitação de elevação foi cancelada; nenhuma alteração foi aplicada.");
                    }

                    try
                    {
                        adapter.Restore(id, original.SnapshotJson);
                        journal.Remove(id);
                    }
                    catch (Exception rollbackError)
                    {
                        throw CreateOperationFailure(
                            id,
                            $"Não foi possível aplicar o ajuste: {applyError.Message} A restauração do estado original não pôde ser confirmada; o backup permanece salvo.",
                            applyError,
                            rollbackError,
                            rollbackCompleted: false);
                    }

                    throw CreateOperationFailure(
                        id,
                        $"Não foi possível aplicar o ajuste: {applyError.Message} O estado original foi restaurado.",
                        applyError,
                        rollbackError: null,
                        rollbackCompleted: true);
                }

                return new WindowsTweakOperationResponse(id, true, true, false, "Ajuste aplicado; o backup original está persistido.");
            }

            if (!active.TryGetValue(id, out var saved))
            {
                if (adapter.IsDesiredEnabledState(id))
                {
                    return new WindowsTweakOperationResponse(
                        id, false, false, false,
                        "A configuração já estava ativa no Windows, mas não há backup do K-OPT para restaurá-la; nenhuma alteração foi aplicada.");
                }

                return new WindowsTweakOperationResponse(id, false, true, false, "O ajuste já está desativado.");
            }

            try
            {
                adapter.Restore(id, saved.SnapshotJson);
            }
            catch (OperationCanceledException)
            {
                return new WindowsTweakOperationResponse(
                    id, true, false, false,
                    "A elevação foi cancelada; o ajuste permanece como está e o backup original foi mantido.");
            }
            journal.Remove(id);
            return new WindowsTweakOperationResponse(id, false, true, false, "A configuração original foi restaurada.");
        }
    }

    private WindowsTweakOperationResponse ApplyWin32PrioritySeparation(ApplyWindowsTweakRequest request)
    {
        const string id = "win32-priority-separation";
        var active = journal.Read();
        active.TryGetValue(id, out var saved);
        if (saved is not null)
            PersistOriginalSnapshot(saved);

        if (request.Enabled)
        {
            if (request.Value is not (0x26 or 0x2A))
                throw ApiException.Validation(
                    "Escolha um dos valores permitidos para Win32PrioritySeparation: 0x26 ou 0x2A.",
                    new { field = "value", allowedValues = new[] { 0x26, 0x2A } });

            if (adapter.GetObservedValue(id) == request.Value)
            {
                if (saved is not null && adapter.IsOriginalState(id, saved.SnapshotJson))
                    journal.Remove(id);
                return new WindowsTweakOperationResponse(
                    id, true, true, true,
                    $"Win32PrioritySeparation já está em 0x{request.Value:X2}; nenhuma alteração foi aplicada.");
            }

            var createdBackup = false;
            if (saved is null)
            {
                saved = new WindowsTweakOriginalState(
                    id, adapter.CaptureOriginalState(id), DateTimeOffset.UtcNow);
                journal.Save(saved);
                if (!journal.Read().TryGetValue(id, out var verified) || verified != saved)
                    throw new IOException("O backup de reversão de Win32PrioritySeparation não pôde ser verificado; nenhuma alteração foi aplicada.");
                createdBackup = true;
            }
            PersistOriginalSnapshot(saved);

            try
            {
                adapter.SetRegistryValue(id, request.Value.Value);
                if (adapter.GetObservedValue(id) != request.Value.Value)
                    throw new IOException("O Windows não confirmou o valor solicitado de Win32PrioritySeparation.");
            }
            catch (OperationCanceledException)
            {
                if (createdBackup)
                    journal.Remove(id);
                return new WindowsTweakOperationResponse(
                    id, adapter.GetObservedState(id) == "enabled", false, true,
                    "A solicitação de elevação foi cancelada; nenhuma alteração foi confirmada.");
            }
            catch (Exception applyError)
            {
                try
                {
                    adapter.Restore(id, saved.SnapshotJson);
                    if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                        throw new IOException("A configuração original não foi confirmada.");
                    journal.Remove(id);
                }
                catch (Exception rollbackError)
                {
                    throw CreateOperationFailure(
                        id,
                        $"Não foi possível definir Win32PrioritySeparation: {applyError.Message} A restauração não foi confirmada; o backup permanece salvo.",
                        applyError,
                        rollbackError,
                        rollbackCompleted: false);
                }

                throw CreateOperationFailure(
                    id,
                    $"Não foi possível definir Win32PrioritySeparation: {applyError.Message} O estado original foi restaurado.",
                    applyError,
                    rollbackError: null,
                    rollbackCompleted: true);
            }

            return new WindowsTweakOperationResponse(
                id, true, true, true,
                $"Win32PrioritySeparation foi definido como 0x{request.Value:X2}. Reinicie o Windows para que a configuração seja relida.");
        }

        if (saved is null)
        {
            if (adapter.GetObservedState(id) == "enabled")
                return new WindowsTweakOperationResponse(
                    id, true, false, true,
                    "O valor está configurado no Windows, mas não existe backup original do K-OPT para restaurá-lo; nenhuma alteração foi aplicada.");

            return new WindowsTweakOperationResponse(
                id, false, true, true, "Nenhum valor gerenciado pelo K-OPT precisa ser restaurado.");
        }

        try
        {
            adapter.Restore(id, saved.SnapshotJson);
            if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                throw new IOException("O Windows não confirmou a restauração de Win32PrioritySeparation.");
            journal.Remove(id);
            return new WindowsTweakOperationResponse(
                id, false, true, true,
                "O valor original de Win32PrioritySeparation foi restaurado. Reinicie o Windows para aplicar a restauração.");
        }
        catch (OperationCanceledException)
        {
            return new WindowsTweakOperationResponse(
                id, true, false, true,
                "A solicitação de elevação foi cancelada; o ajuste permanece como está e o backup foi mantido.");
        }
        catch (Exception restoreError)
        {
            throw CreateOperationFailure(
                id,
                $"Não foi possível restaurar Win32PrioritySeparation: {restoreError.Message} O backup permanece salvo.",
                restoreError,
                rollbackError: null,
                rollbackCompleted: false);
        }
    }

    private WindowsTweakOperationResponse ApplyMachineRegistryTweak(
        RegistryTweakDefinition definition,
        ApplyWindowsTweakRequest request)
    {
        var id = definition.Id;
        var active = journal.Read();
        active.TryGetValue(id, out var saved);
        if (saved is not null)
            PersistOriginalSnapshot(saved);

        if (request.Enabled)
        {
            var requestedValue = request.Value ?? definition.DefaultValue;
            if (!definition.Allows(requestedValue))
                throw ApiException.Validation(
                    $"O valor escolhido para {id} não está na lista permitida.",
                    new { field = "value", allowedValues = definition.AllowedValues });

            if (adapter.GetObservedValue(id) == requestedValue)
            {
                if (saved is not null && adapter.IsOriginalState(id, saved.SnapshotJson))
                    journal.Remove(id);
                return new WindowsTweakOperationResponse(
                    id,
                    true,
                    true,
                    definition.RebootRequired,
                    $"A configuração de {id} já está no valor solicitado; nenhuma alteração foi aplicada.");
            }

            if (saved is null)
            {
                saved = new WindowsTweakOriginalState(
                    id, adapter.CaptureOriginalState(id), DateTimeOffset.UtcNow);
                journal.Save(saved);
                if (!journal.Read().TryGetValue(id, out var verified) || verified != saved)
                    throw new IOException($"O backup de {id} não pôde ser verificado; nenhuma alteração foi aplicada.");
            }
            PersistOriginalSnapshot(saved);

            try
            {
                adapter.SetRegistryValue(id, requestedValue);
                if (adapter.GetObservedValue(id) != requestedValue)
                    throw new IOException($"O Windows não confirmou o valor solicitado de {id}.");
            }
            catch (OperationCanceledException)
            {
                if (!active.ContainsKey(id))
                    journal.Remove(id);
                return new WindowsTweakOperationResponse(
                    id,
                    adapter.GetObservedState(id) == "enabled",
                    false,
                    definition.RebootRequired,
                    "A solicitação de elevação foi cancelada; nenhuma alteração foi confirmada.");
            }
            catch (Exception applyError)
            {
                try
                {
                    adapter.Restore(id, saved.SnapshotJson);
                    if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                        throw new IOException("O estado original não foi confirmado.");
                    journal.Remove(id);
                }
                catch (Exception rollbackError)
                {
                    throw CreateOperationFailure(
                        id,
                        $"Não foi possível aplicar {id}: {applyError.Message} A restauração não foi confirmada; o backup permanece salvo.",
                        applyError,
                        rollbackError,
                        rollbackCompleted: false);
                }

                throw CreateOperationFailure(
                    id,
                    $"Não foi possível aplicar {id}: {applyError.Message} O estado original foi restaurado.",
                    applyError,
                    rollbackError: null,
                    rollbackCompleted: true);
            }

            return new WindowsTweakOperationResponse(
                id,
                true,
                true,
                definition.RebootRequired,
                definition.RebootRequired
                    ? $"O valor de {id} foi aplicado; reinicie o Windows para que a configuração seja relida."
                    : $"O valor de {id} foi aplicado e confirmado.");
        }

        if (saved is null)
        {
            if (adapter.GetObservedState(id) == "enabled")
                return new WindowsTweakOperationResponse(
                    id,
                    true,
                    false,
                    definition.RebootRequired,
                    $"O valor está configurado no Windows, mas o K-OPT não tem um backup original para restaurar; nenhuma alteração foi aplicada.");
            return new WindowsTweakOperationResponse(
                id,
                false,
                true,
                definition.RebootRequired,
                "Não há alteração gerenciada pelo K-OPT para restaurar.");
        }

        try
        {
            PersistOriginalSnapshot(saved);
            adapter.Restore(id, saved.SnapshotJson);
            if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                throw new IOException($"O Windows não confirmou a restauração de {id}.");
            journal.Remove(id);
            return new WindowsTweakOperationResponse(
                id,
                false,
                true,
                definition.RebootRequired,
                definition.RebootRequired
                    ? $"O valor original de {id} foi restaurado; reinicie o Windows para aplicar a restauração."
                    : $"O valor original de {id} foi restaurado e confirmado.");
        }
        catch (OperationCanceledException)
        {
            return new WindowsTweakOperationResponse(
                id, true, false, definition.RebootRequired,
                "A solicitação de elevação foi cancelada; a configuração não foi restaurada e o backup foi mantido.");
        }
        catch (Exception restoreError)
        {
            throw CreateOperationFailure(
                id,
                $"Não foi possível restaurar {id}: {restoreError.Message} O backup permanece salvo.",
                restoreError,
                rollbackError: null,
                rollbackCompleted: false);
        }
    }

    public void RestoreExperimentalTweaks()
    {
        lock (_gate)
        {
            var failures = new List<Exception>();
            foreach (var id in ExperimentalRegistryTweakIds)
            {
                var active = journal.Read();
                if (!active.TryGetValue(id, out var saved))
                    continue;

                try
                {
                    PersistOriginalSnapshot(saved);
                    if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                        adapter.Restore(id, saved.SnapshotJson);
                    if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                        throw new IOException($"O Windows não confirmou a restauração de {id}.");
                    journal.Remove(id);
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException or InvalidOperationException or
                    System.Security.SecurityException or System.ComponentModel.Win32Exception or
                    OperationCanceledException)
                {
                    failures.Add(new IOException(
                        $"A recuperação experimental de {id} falhou; o backup foi mantido.",
                        ex));
                }
            }

            foreach (var (journalId, saved) in journal.Read()
                         .Where(pair => pair.Key.StartsWith(PerGameJournalPrefix, StringComparison.Ordinal)))
            {
                var parts = journalId.Split('|', 3);
                if (parts.Length != 3 || !PerGameTweakIds.Contains(parts[1], StringComparer.Ordinal))
                {
                    failures.Add(new InvalidDataException(
                        "O diário contém um identificador de ajuste por executável inválido; o backup foi mantido."));
                    continue;
                }

                try
                {
                    PersistOriginalSnapshot(saved);
                    if (!adapter.IsOriginalGameExecutableTweakState(parts[1], saved.SnapshotJson))
                        adapter.RestoreGameExecutableTweakState(parts[1], saved.SnapshotJson);
                    if (!adapter.IsOriginalGameExecutableTweakState(parts[1], saved.SnapshotJson))
                        throw new IOException($"O Windows não confirmou a restauração de {parts[1]}.");
                    journal.Remove(journalId);
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException or InvalidOperationException or
                    System.Security.SecurityException or System.ComponentModel.Win32Exception or
                    NotSupportedException)
                {
                    failures.Add(new IOException(
                        $"A recuperação de {parts[1]} por executável falhou; o backup foi mantido.",
                        ex));
                }
            }

            if (failures.Count > 0)
                throw new InvalidOperationException(
                    "A recuperação de ajustes experimentais não foi confirmada; o backend deve permanecer bloqueado.",
                    new AggregateException(failures));
        }
    }

    private WindowsTweakOperationResponse ApplyGameExecutableTweakLocked(
        string id,
        string executablePath,
        ApplyWindowsTweakRequest request)
    {
        var key = GetPerGameJournalKey(id, executablePath);
        var observedState = adapter.GetObservedGameExecutableTweakState(id, executablePath);
        if (observedState is not ("enabled" or "disabled" or "system_default"))
        {
            return new WindowsTweakOperationResponse(
                id, observedState == "enabled", false, false,
                $"O estado de {id} para o executável não pôde ser identificado.");
        }

        var active = journal.Read();
        active.TryGetValue(key, out var saved);
        if (saved is not null)
            PersistOriginalSnapshot(saved);
        if (saved is not null && adapter.IsOriginalGameExecutableTweakState(id, saved.SnapshotJson))
        {
            journal.Remove(key);
            saved = null;
        }

        var alreadyRequested = request.Enabled
            ? observedState == "enabled"
            : observedState is "disabled" or "system_default";
        if (alreadyRequested)
            return new WindowsTweakOperationResponse(id, request.Enabled, true, false, "O ajuste já está no estado solicitado.");

        if (saved is null)
        {
            saved = new WindowsTweakOriginalState(
                key, adapter.CaptureGameExecutableTweakState(id, executablePath), DateTimeOffset.UtcNow);
            journal.Save(saved);
            if (!journal.Read().TryGetValue(key, out var verified) || verified != saved)
                throw new IOException($"O backup de reversão de {id} não pôde ser verificado; nenhuma alteração foi aplicada.");
        }
        PersistOriginalSnapshot(saved);

        try
        {
            if (adapter.IsGameExecutableSnapshotDesiredState(id, saved.SnapshotJson, request.Enabled))
                adapter.RestoreGameExecutableTweakState(id, saved.SnapshotJson);
            else
                adapter.SetGameExecutableTweakEnabled(id, executablePath, request.Enabled);

            var finalState = adapter.GetObservedGameExecutableTweakState(id, executablePath);
            var confirmed = request.Enabled
                ? finalState == "enabled"
                : finalState is "disabled" or "system_default";
            if (!confirmed)
                throw new IOException($"O Windows não confirmou o estado solicitado para {id}.");

            if (adapter.IsOriginalGameExecutableTweakState(id, saved.SnapshotJson))
                journal.Remove(key);

            return new WindowsTweakOperationResponse(
                id, request.Enabled, true, false, $"O ajuste {id} para o executável foi alterado e verificado.");
        }
        catch (Exception applyError)
        {
            try
            {
                adapter.RestoreGameExecutableTweakState(id, saved.SnapshotJson);
                if (!adapter.IsOriginalGameExecutableTweakState(id, saved.SnapshotJson))
                    throw new IOException("A configuração original do aplicativo não foi confirmada.");
                journal.Remove(key);
            }
            catch (Exception rollbackError)
            {
                throw CreateOperationFailure(
                    id,
                    $"Não foi possível alterar {id} para o executável: {applyError.Message} A restauração não foi confirmada; o backup permanece salvo.",
                    applyError,
                    rollbackError,
                    rollbackCompleted: false);
            }

            throw CreateOperationFailure(
                id,
                $"Não foi possível alterar {id} para o executável: {applyError.Message} O estado original foi restaurado.",
                applyError,
                rollbackError: null,
                rollbackCompleted: true);
        }
    }

    private static string GetPerGameJournalKey(string id, string executablePath)
    {
        var normalizedPath = Path.GetFullPath(executablePath).ToUpperInvariant();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(normalizedPath)));
        return $"{PerGameJournalPrefix}{id}|{hash}";
    }

    private WindowsTweakOperationResponse ApplyGameMode(ApplyWindowsTweakRequest request)
    {
        var observedState = adapter.GetObservedState("windows-game-mode");
        if (observedState is not ("enabled" or "disabled" or "system_default"))
        {
            return new WindowsTweakOperationResponse(
                "windows-game-mode", observedState == "enabled", false, false,
                "O estado do Modo de Jogo não pôde ser identificado; nenhuma alteração foi aplicada.");
        }

        var active = journal.Read();
        active.TryGetValue("windows-game-mode", out var saved);
        if (saved is not null)
            PersistOriginalSnapshot(saved);
        if (saved is not null && adapter.IsOriginalState("windows-game-mode", saved.SnapshotJson))
        {
            journal.Remove("windows-game-mode");
            saved = null;
        }

        var alreadyRequested = request.Enabled
            ? observedState == "enabled"
            : observedState is "disabled" or "system_default";
        if (alreadyRequested)
        {
            return new WindowsTweakOperationResponse(
                "windows-game-mode", request.Enabled, true, false,
                "O Modo de Jogo já está no estado solicitado; nenhuma alteração foi aplicada.");
        }

        var createdBackup = saved is null;
        if (createdBackup)
        {
            saved = new WindowsTweakOriginalState(
                "windows-game-mode",
                adapter.CaptureOriginalState("windows-game-mode"),
                DateTimeOffset.UtcNow);
            journal.Save(saved);
            if (!journal.Read().TryGetValue("windows-game-mode", out var verified) || verified != saved)
                throw new IOException("O backup do Modo de Jogo não pôde ser verificado; nenhuma alteração foi aplicada.");
        }
        PersistOriginalSnapshot(saved!);

        try
        {
            if (adapter.IsSnapshotDesiredState("windows-game-mode", saved!.SnapshotJson, request.Enabled))
                adapter.Restore("windows-game-mode", saved.SnapshotJson);
            else if (request.Enabled)
                adapter.Enable("windows-game-mode");
            else
                adapter.Disable("windows-game-mode");

            var requestedStateConfirmed = request.Enabled
                ? adapter.GetObservedState("windows-game-mode") == "enabled"
                : adapter.GetObservedState("windows-game-mode") is "disabled" or "system_default";
            if (!requestedStateConfirmed)
                throw new IOException("O Windows não confirmou o estado solicitado do Modo de Jogo.");

            if (adapter.IsOriginalState("windows-game-mode", saved!.SnapshotJson))
                journal.Remove("windows-game-mode");

            return new WindowsTweakOperationResponse(
                "windows-game-mode",
                request.Enabled,
                true,
                false,
                request.Enabled
                    ? "A ativação automática do Modo de Jogo foi confirmada."
                    : "A ativação automática do Modo de Jogo foi desativada e verificada.");
        }
        catch (Exception applyError)
        {
            try
            {
                adapter.Restore("windows-game-mode", saved!.SnapshotJson);
                journal.Remove("windows-game-mode");
            }
            catch (Exception rollbackError)
            {
                throw CreateOperationFailure(
                    "windows-game-mode",
                    $"Não foi possível alterar o Modo de Jogo: {applyError.Message} A restauração não foi confirmada; o backup permanece salvo.",
                    applyError,
                    rollbackError,
                    rollbackCompleted: false);
            }

            throw CreateOperationFailure(
                "windows-game-mode",
                $"Não foi possível alterar o Modo de Jogo: {applyError.Message} O estado original foi restaurado.",
                applyError,
                rollbackError: null,
                rollbackCompleted: true);
        }
    }

    private WindowsTweakOperationResponse ApplyDiagTrack(ApplyWindowsTweakRequest request)
    {
        var observedState = adapter.GetObservedState("telemetry-service-pause");
        if (observedState is not ("enabled" or "disabled"))
        {
            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", false, false, false,
                "O estado do serviço DiagTrack não pôde ser consultado; nenhuma alteração foi aplicada.");
        }

        var active = journal.Read();
        active.TryGetValue("telemetry-service-pause", out var saved);
        if (saved is not null)
            PersistOriginalSnapshot(saved);
        if (saved is not null && adapter.IsOriginalState("telemetry-service-pause", saved.SnapshotJson))
        {
            journal.Remove("telemetry-service-pause");
            saved = null;
        }

        if (request.Enabled && observedState == "enabled")
        {
            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", true, true, false,
                saved is null
                    ? "O DiagTrack já está pausado no Windows; nenhuma alteração foi aplicada pelo K-OPT."
                    : "O DiagTrack já está pausado.");
        }

        if (!request.Enabled && saved is null && observedState == "enabled")
        {
            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", true, false, false,
                "O DiagTrack já estava pausado fora do K-OPT e não há backup do estado anterior. Nenhuma configuração de inicialização foi inventada ou alterada.");
        }

        if (!request.Enabled && saved is null)
        {
            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", false, true, false,
                "O DiagTrack não está pausado pelo K-OPT; nenhuma alteração foi aplicada.");
        }

        var createdBackup = saved is null;
        if (saved is null)
        {
            saved = new WindowsTweakOriginalState(
                "telemetry-service-pause",
                adapter.CaptureOriginalState("telemetry-service-pause"),
                DateTimeOffset.UtcNow);
            journal.Save(saved);
            if (!journal.Read().TryGetValue("telemetry-service-pause", out var verified) || verified != saved)
                throw new IOException("O backup do DiagTrack não pôde ser verificado; nenhuma alteração foi aplicada.");
        }
        PersistOriginalSnapshot(saved);

        if (!request.Enabled &&
            adapter.IsSnapshotDesiredState("telemetry-service-pause", saved.SnapshotJson, enabled: false))
        {
            try
            {
                adapter.Restore("telemetry-service-pause", saved.SnapshotJson);
                journal.Remove("telemetry-service-pause");
                return new WindowsTweakOperationResponse(
                    "telemetry-service-pause", false, true, false,
                    "A configuração e o estado de execução originais do DiagTrack foram restaurados.");
            }
            catch (OperationCanceledException)
            {
                return new WindowsTweakOperationResponse(
                    "telemetry-service-pause", true, false, false,
                    "A solicitação de elevação foi cancelada; o backup original foi mantido.");
            }
            catch (WindowsPolicyBlockedException ex)
            {
                return new WindowsTweakOperationResponse(
                    "telemetry-service-pause", true, false, false, ex.Message);
            }
            catch (Exception restoreError)
            {
                throw CreateOperationFailure(
                    "telemetry-service-pause",
                    $"Não foi possível restaurar o DiagTrack: {restoreError.Message} O backup permanece salvo.",
                    restoreError,
                    rollbackError: null,
                    rollbackCompleted: false);
            }
        }

        try
        {
            adapter.EnableWithSnapshot("telemetry-service-pause", saved.SnapshotJson);
            if (adapter.GetObservedState("telemetry-service-pause") != "enabled")
                throw new IOException("O Windows não confirmou a pausa do DiagTrack.");

            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", true, true, false,
                "O DiagTrack foi parado, configurado para não iniciar automaticamente e verificado. O K-OPT mantém o backup para restauração.");
        }
        catch (OperationCanceledException)
        {
            if (createdBackup)
                journal.Remove("telemetry-service-pause");
            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", false, false, false,
                "A solicitação de elevação foi cancelada; nenhuma alteração foi confirmada.");
        }
        catch (WindowsPolicyBlockedException ex)
        {
            if (createdBackup)
                journal.Remove("telemetry-service-pause");
            return new WindowsTweakOperationResponse(
                "telemetry-service-pause", false, false, false, ex.Message);
        }
        catch (Exception applyError)
        {
            try
            {
                adapter.Restore("telemetry-service-pause", saved.SnapshotJson);
                journal.Remove("telemetry-service-pause");
            }
            catch (Exception rollbackError)
            {
                throw CreateOperationFailure(
                    "telemetry-service-pause",
                    $"Não foi possível pausar o DiagTrack: {applyError.Message} A restauração não foi confirmada; o backup permanece salvo.",
                    applyError,
                    rollbackError,
                    rollbackCompleted: false);
            }

            throw CreateOperationFailure(
                "telemetry-service-pause",
                $"Não foi possível pausar o DiagTrack: {applyError.Message} O estado original foi restaurado.",
                applyError,
                rollbackError: null,
                rollbackCompleted: true);
        }
    }

    private WindowsTweakOperationResponse ApplyObservedRegistryTweak(
        string id,
        ApplyWindowsTweakRequest request)
    {
        var observedState = adapter.GetObservedState(id);
        if (observedState is not ("enabled" or "disabled" or "system_default"))
        {
            return new WindowsTweakOperationResponse(
                id, observedState == "enabled", false, false,
                $"O estado do ajuste {id} não pôde ser identificado; nenhuma alteração foi aplicada.");
        }

        var active = journal.Read();
        active.TryGetValue(id, out var saved);
        if (saved is not null)
            PersistOriginalSnapshot(saved);
        if (saved is not null && adapter.IsOriginalState(id, saved.SnapshotJson))
        {
            journal.Remove(id);
            saved = null;
        }

        var alreadyRequested = request.Enabled
            ? observedState == "enabled"
            : observedState is "disabled" or "system_default";
        if (alreadyRequested)
        {
            return new WindowsTweakOperationResponse(
                id, request.Enabled, true, false,
                $"O ajuste {id} já está no estado solicitado; nenhuma alteração foi aplicada.");
        }

        if (saved is null)
        {
            saved = new WindowsTweakOriginalState(
                id, adapter.CaptureOriginalState(id), DateTimeOffset.UtcNow);
            journal.Save(saved);
            if (!journal.Read().TryGetValue(id, out var verified) || verified != saved)
                throw new IOException($"O backup de reversão de {id} não pôde ser verificado; nenhuma alteração foi aplicada.");
        }
        PersistOriginalSnapshot(saved);

        try
        {
            if (adapter.IsSnapshotDesiredState(id, saved.SnapshotJson, request.Enabled))
                adapter.Restore(id, saved.SnapshotJson);
            else if (request.Enabled)
                adapter.Enable(id);
            else
                adapter.Disable(id);

            var finalState = adapter.GetObservedState(id);
            var confirmed = request.Enabled
                ? finalState == "enabled"
                : finalState is "disabled" or "system_default";
            if (!confirmed)
                throw new IOException($"O Windows não confirmou o estado solicitado para {id}.");

            if (adapter.IsOriginalState(id, saved.SnapshotJson))
                journal.Remove(id);

            return new WindowsTweakOperationResponse(
                id, request.Enabled, true, false,
                $"O ajuste {id} foi alterado e seu estado foi verificado.");
        }
        catch (Exception applyError)
        {
            try
            {
                adapter.Restore(id, saved.SnapshotJson);
                if (!adapter.IsOriginalState(id, saved.SnapshotJson))
                    throw new IOException("A configuração original não foi confirmada.");
                journal.Remove(id);
            }
            catch (Exception rollbackError)
            {
                throw CreateOperationFailure(
                    id,
                    $"Não foi possível alterar {id}: {applyError.Message} A restauração não foi confirmada; o backup permanece salvo.",
                    applyError,
                    rollbackError,
                    rollbackCompleted: false);
            }

            throw CreateOperationFailure(
                id,
                $"Não foi possível alterar {id}: {applyError.Message} O estado original foi restaurado.",
                applyError,
                rollbackError: null,
                rollbackCompleted: true);
        }
    }

    private WindowsTweakOperationResponse ApplyHags(ApplyWindowsTweakRequest request)
    {
        var active = journal.Read();
        if (active.TryGetValue("hags", out var existingSnapshot))
            PersistOriginalSnapshot(existingSnapshot);
        var observedState = adapter.GetObservedState("hags");
        var currentMatchesRequest = request.Enabled
            ? observedState == "enabled"
            : adapter.IsDesiredDisabledState("hags");
        if (currentMatchesRequest)
        {
            return new WindowsTweakOperationResponse(
                "hags", request.Enabled, true, true,
                "O HAGS já está configurado no estado solicitado; nenhuma alteração foi aplicada.");
        }

        if (observedState is not ("enabled" or "disabled" or "inferred_disabled"))
        {
            return new WindowsTweakOperationResponse(
                "hags", false, false, true,
                "O estado do HAGS não pôde ser identificado com segurança; nenhuma alteração foi aplicada.");
        }

        var createdBackup = !active.TryGetValue("hags", out var saved);
        if (createdBackup)
        {
            saved = new WindowsTweakOriginalState(
                "hags", adapter.CaptureOriginalState("hags"), DateTimeOffset.UtcNow);
            journal.Save(saved);
            if (!journal.Read().TryGetValue("hags", out var verified) || verified != saved)
                throw new IOException("O backup de reversão do HAGS não pôde ser verificado; nenhuma alteração foi aplicada.");
        }
        PersistOriginalSnapshot(saved!);

        try
        {
            if (request.Enabled)
                adapter.Enable("hags");
            else if (adapter.IsHagsSnapshotDisabled(saved!.SnapshotJson))
                adapter.Restore("hags", saved.SnapshotJson);
            else
                adapter.Disable("hags");

            var requestedStateConfirmed = request.Enabled
                ? adapter.GetObservedState("hags") == "enabled"
                : adapter.IsDesiredDisabledState("hags");
            if (!requestedStateConfirmed)
                throw new IOException("O Windows não confirmou a configuração solicitada para o HAGS.");

            if (adapter.IsOriginalState("hags", saved!.SnapshotJson))
                journal.Remove("hags");

            return new WindowsTweakOperationResponse(
                "hags",
                request.Enabled,
                true,
                true,
                request.Enabled
                    ? "HAGS configurado como ativado; reinicie o Windows para que o driver possa aplicar a alteração."
                    : "HAGS configurado como desativado; reinicie o Windows para que o driver possa aplicar a alteração.");
        }
        catch (OperationCanceledException)
        {
            if (createdBackup)
                journal.Remove("hags");
            return new WindowsTweakOperationResponse(
                "hags", adapter.GetObservedState("hags") == "enabled", false, true,
                "A solicitação de elevação foi cancelada; nenhuma alteração foi aplicada.");
        }
        catch (HagsHelperBlockedException ex)
        {
            if (createdBackup)
                journal.Remove("hags");
            return new WindowsTweakOperationResponse(
                "hags", adapter.GetObservedState("hags") == "enabled", false, true, ex.Message);
        }
        catch (Exception applyError)
        {
            try
            {
                adapter.Restore("hags", saved!.SnapshotJson);
                journal.Remove("hags");
            }
            catch (Exception rollbackError)
            {
                throw CreateOperationFailure(
                    "hags",
                    $"Não foi possível aplicar a alteração do HAGS: {applyError.Message} A restauração do estado original não pôde ser confirmada; o backup permanece salvo.",
                    applyError,
                    rollbackError,
                    rollbackCompleted: false);
            }

            throw CreateOperationFailure(
                "hags",
                $"Não foi possível aplicar a alteração do HAGS: {applyError.Message} O estado original foi restaurado.",
                applyError,
                rollbackError: null,
                rollbackCompleted: true);
        }
    }

    private void ReconcileOriginalStates()
    {
        foreach (var (id, saved) in journal.Read())
        {
            if (adapter.IsOriginalState(id, saved.SnapshotJson))
            {
                PersistOriginalSnapshot(saved);
                journal.Remove(id);
            }
        }
    }

    private void EnsureOriginalSnapshot(string id)
    {
        if (originalSnapshots.Read().ContainsKey(id))
            return;

        if (journal.Read().TryGetValue(id, out var journalState))
        {
            PersistOriginalSnapshot(journalState);
            return;
        }

        PersistOriginalSnapshot(new WindowsTweakOriginalState(
            id,
            adapter.CaptureOriginalState(id),
            DateTimeOffset.UtcNow));
    }

    private void EnsureGameExecutableOriginalSnapshot(string id, string executablePath)
    {
        var key = GetPerGameJournalKey(id, executablePath);
        if (originalSnapshots.Read().ContainsKey(key))
            return;

        if (journal.Read().TryGetValue(key, out var journalState))
        {
            PersistOriginalSnapshot(journalState);
            return;
        }

        PersistOriginalSnapshot(new WindowsTweakOriginalState(
            key,
            adapter.CaptureGameExecutableTweakState(id, executablePath),
            DateTimeOffset.UtcNow));
    }

    private WindowsTweakOperationResponse RestoreOriginalTweak(string id)
    {
        if (!originalSnapshots.Read().TryGetValue(id, out var original))
            throw new IOException($"O snapshot original de {id} não está disponível; nenhuma alteração foi aplicada.");

        var rebootRequired = id is "hags" or "win32-priority-separation" ||
            RegistryTweakDefinitions.TryGet(id, out var definition) && definition.RebootRequired;
        if (adapter.IsOriginalState(id, original.SnapshotJson))
        {
            journal.Remove(id);
            return new WindowsTweakOperationResponse(
                id,
                adapter.GetObservedState(id) == "enabled",
                true,
                rebootRequired,
                "A configuração original já está presente no Windows.");
        }

        try
        {
            journal.Save(original);
            if (!journal.Read().TryGetValue(id, out var journalSnapshot) || journalSnapshot != original)
                throw new IOException($"O diário de recuperação de {id} não pôde ser verificado; nenhuma alteração foi aplicada.");

            adapter.Restore(id, original.SnapshotJson);
            if (!adapter.IsOriginalState(id, original.SnapshotJson))
                throw new IOException($"O Windows não confirmou a restauração da configuração original de {id}.");
            journal.Remove(id);
            return new WindowsTweakOperationResponse(
                id,
                adapter.GetObservedState(id) == "enabled",
                true,
                rebootRequired,
                rebootRequired
                    ? $"A configuração original de {id} foi restaurada; reinicie o Windows para aplicar a alteração."
                    : $"A configuração original de {id} foi restaurada e verificada.");
        }
        catch (OperationCanceledException)
        {
            return new WindowsTweakOperationResponse(
                id,
                adapter.GetObservedState(id) == "enabled",
                false,
                rebootRequired,
                "A solicitação de elevação foi cancelada; a configuração não foi restaurada e o backup foi mantido.");
        }
        catch (Exception restoreError)
        {
            throw CreateOperationFailure(
                id,
                $"Não foi possível restaurar a configuração original de {id}: {restoreError.Message} O backup permanece salvo.",
                restoreError,
                rollbackError: null,
                rollbackCompleted: false);
        }
    }

    private WindowsTweakOperationResponse RestoreOriginalGameExecutableTweak(
        string id,
        string executablePath)
    {
        var key = GetPerGameJournalKey(id, executablePath);
        if (!originalSnapshots.Read().TryGetValue(key, out var original))
            throw new IOException($"O snapshot original de {id} para este executável não está disponível.");

        if (adapter.IsOriginalGameExecutableTweakState(id, original.SnapshotJson))
        {
            journal.Remove(key);
            return new WindowsTweakOperationResponse(
                id,
                adapter.GetObservedGameExecutableTweakState(id, executablePath) == "enabled",
                true,
                false,
                "A configuração original deste executável já está presente.");
        }

        try
        {
            journal.Save(original);
            if (!journal.Read().TryGetValue(key, out var journalSnapshot) || journalSnapshot != original)
                throw new IOException($"O diário de recuperação de {id} para este executável não pôde ser verificado; nenhuma alteração foi aplicada.");

            adapter.RestoreGameExecutableTweakState(id, original.SnapshotJson);
            if (!adapter.IsOriginalGameExecutableTweakState(id, original.SnapshotJson))
                throw new IOException($"O Windows não confirmou a restauração original de {id} para este executável.");
            journal.Remove(key);
            return new WindowsTweakOperationResponse(
                id,
                adapter.GetObservedGameExecutableTweakState(id, executablePath) == "enabled",
                true,
                false,
                "A configuração original deste executável foi restaurada e verificada.");
        }
        catch (Exception restoreError)
        {
            throw CreateOperationFailure(
                id,
                $"Não foi possível restaurar a configuração original de {id} para este executável: {restoreError.Message} O backup permanece salvo.",
                restoreError,
                rollbackError: null,
                rollbackCompleted: false);
        }
    }

    private void PersistOriginalSnapshot(WindowsTweakOriginalState state)
    {
        var persisted = originalSnapshots.SaveIfAbsent(state);
        if (persisted.Id != state.Id ||
            !originalSnapshots.Read().TryGetValue(state.Id, out var verified) ||
            verified != persisted)
            throw new IOException($"A configuração original permanente de {state.Id} não pôde ser verificada; nenhuma alteração foi aplicada.");
    }

    private static ApiException CreateOperationFailure(
        string id,
        string message,
        Exception applyError,
        Exception? rollbackError,
        bool rollbackCompleted) =>
        new(
            System.Net.HttpStatusCode.ServiceUnavailable,
            "TWEAK_OPERATION_FAILED",
            message,
            new
            {
                id,
                rollbackCompleted,
                operationError = applyError.GetType().Name,
                rollbackError = rollbackError?.GetType().Name
            },
            applyError);
}

/// <summary>
/// Supports fixed allowlisted Windows operations. HAGS mutation is delegated
/// to the separately deployed authenticated elevation helper.
/// </summary>
public sealed class WindowsTweakAdapter : IWindowsTweakAdapter
{
    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private const string GameConfigStoreKey = @"System\GameConfigStore";
    private const string GameDvrKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string BackgroundAccessApplicationsKey = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";
    private const string VisualEffectsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
    private const string UserGpuPreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string AppCompatLayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string PriorityControlKey = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
    private const string PowerSchemeHighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const int DWordRegistryKind = 4;
    private static readonly string[] PerGameTweakIds =
    [
        "high-performance-gpu",
        "disable-fullscreen-optimizations"
    ];
    private static readonly IReadOnlyDictionary<string, string> BlockedAdvancedRegistryTweaks =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tcp-ack-frequency"] =
                "Bloqueado: exigiria escolher e alterar uma interface de rede, afetando todo o tráfego TCP nela; as chaves não garantem menor latência em jogos.",
            ["tcp-nodelay"] =
                "Bloqueado: exigiria escolher e alterar uma interface de rede, afetando todo o tráfego TCP nela; a espera do algoritmo Nagle não é fixa em 200 ms nem garante menor latência em jogos.",
            ["shutdown-wait-to-kill-service-timeout"] =
                "Bloqueado: reduzir o prazo global de encerramento pode interromper serviços antes que gravem dados; não otimiza uma sessão de jogo.",
            ["shutdown-wait-to-kill-app-timeout"] =
                "Bloqueado: reduzir o prazo de encerramento pode interromper aplicativos antes que salvem dados; não otimiza uma sessão de jogo.",
            ["shutdown-hung-app-timeout"] =
                "Bloqueado: reduzir o prazo de espera pode encerrar aplicativos e causar perda de trabalho não salvo; não otimiza uma sessão de jogo.",
            ["shutdown-auto-end-tasks"] =
                "Bloqueado: encerrar aplicativos automaticamente pode causar perda de trabalho não salvo; não otimiza uma sessão de jogo.",
            ["game-dvr-fse-behavior-mode"] =
                "Bloqueado: esta configuração global pode alterar a apresentação de todos os jogos; o ajuste disponível por executável limita melhor o escopo.",
            ["game-dvr-dxgi-honor-fullscreen-compatible"] =
                "Bloqueado: esta configuração global pode alterar a apresentação de todos os jogos; o ajuste disponível por executável limita melhor o escopo.",
            ["mouse-acceleration"] =
                "Bloqueado: altera a preferência de movimento do ponteiro para todo o perfil do usuário e pode contrariar a preferência pessoal; jogos que usam Raw Input podem ignorá-la."
        };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ILogger<WindowsTweakAdapter>? _logger;

    public WindowsTweakAdapter(ILogger<WindowsTweakAdapter>? logger = null) =>
        _logger = logger;

    public bool IsAvailable(string id, out string? limitation)
    {
        if (BlockedAdvancedRegistryTweaks.TryGetValue(id, out limitation))
            return false;
        if (!OperatingSystem.IsWindows())
        {
            limitation = "Este ajuste requer Windows.";
            return false;
        }
        if (RegistryTweakDefinitions.TryGet(id, out _))
        {
            if (!File.Exists(GetElevationHelperPath()))
            {
                limitation = "O helper do host desktop necessário para aplicar esta configuração com elevação não foi encontrado.";
                return false;
            }
            limitation = null;
            return true;
        }
        if (id == "telemetry-service-pause")
        {
            var helperPath = GetElevationHelperPath();
            if (!File.Exists(helperPath))
            {
                limitation = "O helper do host desktop necessário para solicitar elevação não foi encontrado.";
                return false;
            }

            limitation = null;
            return true;
        }
        if (id == "hags")
        {
            var helperPath = GetElevationHelperPath();
            if (!File.Exists(helperPath))
            {
                limitation = "O helper elevado do K-OPT não foi encontrado ao lado do aplicativo.";
                return false;
            }

            limitation = null;
            return true;
        }
        if (id == "win32-priority-separation")
        {
            if (!File.Exists(GetElevationHelperPath()))
            {
                limitation = "O helper do host desktop necessário para aplicar esta configuração com elevação não foi encontrado.";
                return false;
            }

            limitation = null;
            return true;
        }
        if (id is "game-bar-dvr-disable" or "disable-background-apps-hkcu" or "visual-effects-performance")
        {
            limitation = null;
            return true;
        }
        if (id == "advanced-registry-tuning")
        {
            limitation = "O catálogo de alterações foi recebido e aguarda revisão individual de segurança, compatibilidade e restauração; nenhuma alteração é aplicada automaticamente.";
            return false;
        }
        limitation = id switch
        {
            "system-timer-resolution" =>
                "Solicitação mantida pelo serviço Windows do K-OPT; use /system/timer-resolution. O efeito em outros processos não é garantido pelo Windows.",
            "high-performance-gpu" =>
                "Indisponível: não há associação verificada por caminho de executável e backup da preferência por aplicativo.",
            "disable-fullscreen-optimizations" =>
                "Indisponível: não há associação verificada por executável nem restauração validada das camadas de compatibilidade.",
            "visual-effects-performance" =>
                "Indisponível: a configuração de desempenho visual do perfil do usuário não pôde ser verificada.",
            "process-priority-high" or "cpu-affinity-pcores" =>
                "Use os controles de prioridade e afinidade da sessão do Modo Jogo; não existe uma operação experimental paralela.",
            "working-set-trim-background" =>
                "Indisponível: remover páginas do conjunto de trabalho não permite restaurar exatamente a residência anterior na memória.",
            "disable-memory-compression" =>
                "Indisponível: não há operação por usuário com estado e restauração verificados para a compressão de memória.",
            "network-throttling-disable" or "system-responsiveness-gaming" or "tcp-nodelay" =>
                "Indisponível: a alteração tem escopo amplo e não possui mecanismo e restauração específicos verificados.",
            "mmcss-priority-boost" =>
                "Indisponível: alterar prioridades/regras do MMCSS pode afetar outros aplicativos e não há ajuste por jogo com restauração verificada.",
            "directstorage-bypass-io" =>
                "Indisponível: o Windows não oferece uma chave genérica suportada para ignorar o fluxo DirectStorage de um jogo.",
            "hibernate-file-disable" =>
                "Indisponível: desativar a hibernação altera uma configuração global de energia e não há fluxo de reversão validado neste ajuste.",
            "paged-pool-quota-boost" =>
                "Indisponível: limites de pool paginado são gerenciados pelo Windows; não há ajuste genérico suportado e reversível para jogos.",
            "background-process-suspend" =>
                "Indisponível: não há seleção explícita de alvos com proteção verificada de processos críticos e whitelist.",
            _ => "Ajuste não permitido."
        };
        if (id is not ("windows-game-mode" or "high-performance-power-plan"))
        {
            return false;
        }

        limitation = null;
        return true;
    }

    public bool IsGameExecutableTweakAvailable(string id, string executablePath, out string? limitation)
    {
        if (!OperatingSystem.IsWindows())
        {
            limitation = "Este ajuste requer Windows.";
            return false;
        }

        if (!PerGameTweakIds.Contains(id, StringComparer.Ordinal))
        {
            limitation = "O ajuste não está permitido para execução por aplicativo.";
            return false;
        }

        if (!PreferencesValidator.TryNormalizeExecutablePath(executablePath, Path.GetFileName(executablePath), out _))
        {
            limitation = "O caminho do executável não é absoluto ou não tem extensão .exe.";
            return false;
        }

        limitation = null;
        return true;
    }

    public string GetObservedGameExecutableTweakState(string id, string executablePath)
    {
        if (!OperatingSystem.IsWindows())
            return "unsupported";
        try
        {
            var snapshot = CaptureGameExecutableRegistrySnapshot(id, executablePath);
            return MapGameExecutableTweakState(id, snapshot);
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException or InvalidDataException)
        {
            LogObservedStateReadFailure(id, ex);
            return ex is NotSupportedException ? "unknown" : "unavailable";
        }
    }

    public string CaptureGameExecutableTweakState(string id, string executablePath)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes por aplicativo requerem Windows.");
        var path = Path.GetFullPath(executablePath);
        return JsonSerializer.Serialize(
            new GameExecutableTweakSnapshot(path, CaptureGameExecutableRegistrySnapshot(id, path)),
            JsonOptions);
    }

    public bool IsOriginalGameExecutableTweakState(string id, string snapshotJson)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        var snapshot = DeserializeGameExecutableSnapshot(snapshotJson);
        return CaptureGameExecutableRegistrySnapshot(id, snapshot.ExecutablePath) == snapshot.OriginalValue;
    }

    public bool IsGameExecutableSnapshotDesiredState(string id, string snapshotJson, bool enabled)
    {
        var snapshot = DeserializeGameExecutableSnapshot(snapshotJson);
        return (MapGameExecutableTweakState(id, snapshot.OriginalValue) == "enabled") == enabled;
    }

    public void SetGameExecutableTweakEnabled(string id, string executablePath, bool enabled)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes por aplicativo requerem Windows.");
        var path = Path.GetFullPath(executablePath);
        var (registryPath, current) = id switch
        {
            "high-performance-gpu" => (UserGpuPreferencesKey, CaptureRegistryValue(UserGpuPreferencesKey, path)),
            "disable-fullscreen-optimizations" => (AppCompatLayersKey, CaptureRegistryValue(AppCompatLayersKey, path)),
            _ => throw new InvalidOperationException("O ajuste por aplicativo não está na allowlist.")
        };
        var currentValue = current.Exists && current.Kind is 1 or 2 ? current.StringValue ?? string.Empty : string.Empty;
        var updatedValue = UpdateGameExecutablePreference(id, currentValue, enabled);
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(registryPath, writable: true)
            ?? Microsoft.Win32.Registry.CurrentUser.CreateSubKey(registryPath, writable: true)
            ?? throw new IOException("Não foi possível abrir a chave de preferências do aplicativo.");
        if (string.IsNullOrEmpty(updatedValue))
            key.DeleteValue(path, throwOnMissingValue: false);
        else
            key.SetValue(path, updatedValue, Microsoft.Win32.RegistryValueKind.String);

        if (GetObservedGameExecutableTweakState(id, path) != (enabled ? "enabled" : "disabled"))
            throw new IOException($"O Windows não confirmou a preferência {id} para o aplicativo.");
    }

    public void RestoreGameExecutableTweakState(string id, string snapshotJson)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes por aplicativo requerem Windows.");
        var snapshot = DeserializeGameExecutableSnapshot(snapshotJson);
        var registryPath = id switch
        {
            "high-performance-gpu" => UserGpuPreferencesKey,
            "disable-fullscreen-optimizations" => AppCompatLayersKey,
            _ => throw new InvalidOperationException("O ajuste por aplicativo não está na allowlist.")
        };
        RestoreRegistryValue(registryPath, snapshot.ExecutablePath, snapshot.OriginalValue);
    }

    public string GetObservedState(string id)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "unsupported";
        }

        return id switch
        {
            "windows-game-mode" => GetObservedGameModeState(),
            "high-performance-power-plan" => GetObservedPowerPlanState(),
            "hags" => GetObservedHagsState(),
            "telemetry-service-pause" => GetObservedDiagTrackState(),
            "game-bar-dvr-disable" => GetObservedGameDvrState(),
            "disable-background-apps-hkcu" => GetObservedBackgroundAppsState(),
            "visual-effects-performance" => GetObservedVisualEffectsState(),
            "win32-priority-separation" => GetObservedWin32PrioritySeparationState(),
            _ when RegistryTweakDefinitions.TryGet(id, out _) => GetObservedMachineRegistryTweakState(id),
            "advanced-registry-tuning" => MapUnavailableTweakState(id),
            _ when BlockedAdvancedRegistryTweaks.ContainsKey(id) => MapUnavailableTweakState(id),
            _ => "unknown"
        };
    }

    public long? GetObservedValue(string id)
    {
        if (!OperatingSystem.IsWindows() ||
            id != "win32-priority-separation" && !RegistryTweakDefinitions.TryGet(id, out _))
            return null;
        try
        {
            var snapshot = id == "win32-priority-separation"
                ? CaptureWin32PrioritySeparation()
                : CaptureMachineRegistryValue(id);
            if (!snapshot.Exists || snapshot.Kind != DWordRegistryKind || snapshot.NumericValue is not { } value)
                return null;
            return value < 0 ? unchecked((uint)value) : value;
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException)
        {
            LogObservedStateReadFailure(id, ex);
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedHagsState()
    {
        try
        {
            using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
                Microsoft.Win32.RegistryHive.LocalMachine,
                Microsoft.Win32.RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(GraphicsDriversKey, writable: false);
            var value = key?.GetValue(
                "HwSchMode",
                null,
                Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
            return MapHagsRegistryValue(value);
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex))
        {
            LogObservedStateReadFailure("hags", ex);
            return "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedGameModeState()
    {
        try
        {
            var snapshot = CaptureRegistryValue(GameBarKey, "AllowAutoGameMode");
            return MapGameModeRegistryValue(snapshot.Exists, snapshot.Kind, snapshot.NumericValue);
        }
        catch (NotSupportedException ex)
        {
            LogObservedStateReadFailure("windows-game-mode", ex);
            return "unknown";
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex))
        {
            LogObservedStateReadFailure("windows-game-mode", ex);
            return "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedPowerPlanState()
    {
        try
        {
            return MapPowerPlanState(GetActivePowerScheme());
        }
        catch (Exception ex) when (
            IsWindowsReadFailure(ex) ||
            ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            LogObservedStateReadFailure("high-performance-power-plan", ex);
            return "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedDiagTrackState()
    {
        try
        {
            var snapshot = CaptureDiagTrackService();
            return MapDiagTrackServiceState(snapshot.StartType, snapshot.WasRunning);
        }
        catch (Exception ex) when (
            IsWindowsReadFailure(ex) ||
            ex is ManagementException or InvalidDataException)
        {
            LogObservedStateReadFailure("telemetry-service-pause", ex);
            return "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedGameDvrState()
    {
        try
        {
            return MapGameDvrState(CaptureGameDvrSettings());
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException)
        {
            LogObservedStateReadFailure("game-bar-dvr-disable", ex);
            return ex is NotSupportedException ? "unknown" : "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedBackgroundAppsState()
    {
        try
        {
            var snapshot = CaptureRegistryValue(BackgroundAccessApplicationsKey, "GlobalUserDisabled");
            if (!snapshot.Exists)
                return "disabled";
            if (snapshot.Kind != DWordRegistryKind || snapshot.NumericValue is not (0 or 1))
                return "unknown";
            return snapshot.NumericValue == 1 ? "enabled" : "disabled";
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException)
        {
            LogObservedStateReadFailure("disable-background-apps-hkcu", ex);
            return ex is NotSupportedException ? "unknown" : "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedVisualEffectsState()
    {
        try
        {
            var snapshot = CaptureRegistryValue(VisualEffectsKey, "VisualFXSetting");
            return MapVisualEffectsState(snapshot.Exists, snapshot.Kind, snapshot.NumericValue);
        }

        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException)
        {
            LogObservedStateReadFailure("visual-effects-performance", ex);
            return ex is NotSupportedException ? "unknown" : "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedWin32PrioritySeparationState()
    {
        try
        {
            var snapshot = CaptureWin32PrioritySeparation();
            if (!snapshot.Exists)
                return "system_default";
            if (snapshot.Kind != DWordRegistryKind || snapshot.NumericValue is null)
                return "unknown";
            return snapshot.NumericValue is 0x26 or 0x2A ? "enabled" : "disabled";
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException)
        {
            LogObservedStateReadFailure("win32-priority-separation", ex);
            return "unavailable";
        }
    }

    [SupportedOSPlatform("windows")]
    private string GetObservedMachineRegistryTweakState(string id)
    {
        try
        {
            var snapshot = CaptureMachineRegistryValue(id);
            if (!snapshot.Exists)
                return "system_default";
            if (snapshot.Kind != DWordRegistryKind || snapshot.NumericValue is not { } value)
                return "unknown";
            var normalizedValue = value < 0 ? unchecked((uint)value) : value;
            return RegistryTweakDefinitions.TryGet(id, out var definition) &&
                definition.Allows(normalizedValue)
                ? "enabled"
                : "disabled";
        }
        catch (Exception ex) when (IsWindowsReadFailure(ex) || ex is NotSupportedException)
        {
            LogObservedStateReadFailure(id, ex);
            return ex is NotSupportedException ? "unknown" : "unavailable";
        }
    }

    private static bool IsWindowsReadFailure(Exception exception) =>
        exception is UnauthorizedAccessException or
            IOException or
            ArgumentException or
            System.ComponentModel.Win32Exception or
            System.Security.SecurityException or
            ManagementException;

    private void LogObservedStateReadFailure(string id, Exception exception) =>
        _logger?.LogWarning(
            "Could not read observed Windows state for tweak {TweakId}: {ExceptionType} (HRESULT 0x{HResult:X8}).",
            id,
            exception.GetType().Name,
            exception.HResult);

    internal static string MapGameModeRegistryValue(bool exists, int kind, long? value)
    {
        if (!exists)
        {
            return "system_default";
        }

        if (kind != DWordRegistryKind)
        {
            return "unknown";
        }

        return value switch
        {
            0 => "disabled",
            1 => "enabled",
            _ => "unknown"
        };
    }

    internal static string MapVisualEffectsState(bool exists, int kind, long? value)
    {
        if (!exists)
            return "system_default";
        if (kind != DWordRegistryKind)
            return "unknown";
        return value switch
        {
            2 => "enabled",
            0 or 1 or 3 => "disabled",
            _ => "unknown"
        };
    }

    internal static bool IsHighPerformancePowerPlan(Guid activeScheme) =>
        activeScheme == Guid.Parse(PowerSchemeHighPerformance);

    internal static string MapPowerPlanState(Guid? activeScheme) =>
        activeScheme is null
            ? "unavailable"
            : IsHighPerformancePowerPlan(activeScheme.Value) ? "enabled" : "disabled";

    internal static string MapUnavailableTweakState(string id) =>
        id switch
        {
            "advanced-registry-tuning" => "pending_validation",
            "tcp-ack-frequency" or
            "tcp-nodelay" or
            "shutdown-wait-to-kill-service-timeout" or
            "shutdown-wait-to-kill-app-timeout" or
            "shutdown-hung-app-timeout" or
            "shutdown-auto-end-tasks" or
            "game-dvr-fse-behavior-mode" or
            "game-dvr-dxgi-honor-fullscreen-compatible" or
            "mouse-acceleration" => "unavailable",
            _ => "unknown"
        };

    internal static string MapDiagTrackServiceState(int startType, bool wasRunning) =>
        startType == 4 && !wasRunning ? "enabled" : "disabled";

    internal static string MapGameDvrState(GameDvrSnapshot snapshot)
    {
        var values = new[] { snapshot.GameDvrEnabled, snapshot.AppCaptureEnabled };
        if (values.Any(value => !value.Exists))
            return "system_default";
        if (values.Any(value => value.Kind != DWordRegistryKind || value.NumericValue is not (0 or 1)))
            return "unknown";
        return values.All(value => value.NumericValue == 0) ? "enabled" :
            values.All(value => value.NumericValue == 1) ? "disabled" : "unknown";
    }

    internal static int MapDiagTrackStartType(string? startMode) =>
        startMode switch
        {
            "Boot" => 0,
            "System" => 1,
            "Auto" => 2,
            "Manual" => 3,
            "Disabled" => 4,
            _ => throw new InvalidDataException("O Windows retornou um modo de inicialização de serviço não reconhecido.")
        };

    private static bool IsDiagTrackSnapshotPaused(DiagTrackServiceSnapshot snapshot)
    {
        if (snapshot.StartType is < 2 or > 4)
            throw new InvalidDataException("O backup do DiagTrack contém um modo de inicialização inválido.");
        return snapshot.StartType == 4 && !snapshot.WasRunning;
    }

    private static bool IsGameModeSnapshotDesired(RegistryValueSnapshot snapshot, bool enabled) =>
        enabled
            ? snapshot.Exists &&
                snapshot.Kind == DWordRegistryKind &&
                snapshot.NumericValue == 1
            : !snapshot.Exists ||
                snapshot.Kind == DWordRegistryKind &&
                snapshot.NumericValue == 0;

    private static bool IsGameDvrSnapshotDesired(GameDvrSnapshot snapshot, bool enabled)
    {
        var state = MapGameDvrState(snapshot);
        return enabled
            ? state == "enabled"
            : state is "disabled" or "system_default";
    }

    private static bool IsBackgroundAppsSnapshotDesired(string snapshotJson, bool enabled)
    {
        var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
            ?? throw new InvalidDataException("Backup da execução em segundo plano inválido.");
        if (!snapshot.Exists)
            return !enabled;
        if (snapshot.Kind != DWordRegistryKind || snapshot.NumericValue is not (0 or 1))
            return false;
        return (snapshot.NumericValue == 1) == enabled;
    }

    private static bool IsVisualEffectsSnapshotDesired(string snapshotJson, bool enabled)
    {
        var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
            ?? throw new InvalidDataException("Backup das opções de desempenho visual inválido.");
        var state = MapVisualEffectsState(snapshot.Exists, snapshot.Kind, snapshot.NumericValue);
        return enabled
            ? state == "enabled"
            : state is "disabled" or "system_default";
    }

    [SupportedOSPlatform("windows")]
    private static RegistryValueSnapshot CaptureGameExecutableRegistrySnapshot(string id, string executablePath)
    {
        var key = id switch
        {
            "high-performance-gpu" => UserGpuPreferencesKey,
            "disable-fullscreen-optimizations" => AppCompatLayersKey,
            _ => throw new InvalidOperationException("O ajuste por aplicativo não está na allowlist.")
        };
        return CaptureRegistryValue(key, executablePath);
    }

    private static GameExecutableTweakSnapshot DeserializeGameExecutableSnapshot(string snapshotJson) =>
        JsonSerializer.Deserialize<GameExecutableTweakSnapshot>(snapshotJson, JsonOptions)
        ?? throw new InvalidDataException("Backup da preferência por aplicativo inválido.");

    internal static string MapGameExecutableTweakState(string id, RegistryValueSnapshot snapshot)
    {
        if (!snapshot.Exists)
            return "disabled";
        if (snapshot.Kind is not (1 or 2) || snapshot.StringValue is null)
            return "unknown";

        if (id == "high-performance-gpu")
        {
            return GetGpuPreference(snapshot.StringValue) switch
            {
                null or "0" or "1" => "disabled",
                "2" => "enabled",
                _ => "unknown"
            };
        }
        return id == "disable-fullscreen-optimizations"
            ? HasFullscreenOptimizationDisabled(snapshot.StringValue) ? "enabled" : "disabled"
            : "unknown";
    }

    private static string? GetGpuPreference(string value) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(parts => parts.Length == 2 && parts[0].Equals("GpuPreference", StringComparison.OrdinalIgnoreCase))
            .Select(parts => parts[1])
            .LastOrDefault();

    private static bool HasFullscreenOptimizationDisabled(string value) =>
        value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(token => token.Equals("DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase));

    internal static string UpdateGameExecutablePreference(string id, string current, bool enabled)
    {
        if (id == "high-performance-gpu")
        {
            var entries = current.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(entry => !entry.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (enabled)
                entries.Add("GpuPreference=2");
            return entries.Count == 0 ? string.Empty : string.Join(';', entries) + ';';
        }

        if (id == "disable-fullscreen-optimizations")
        {
            var tokens = current.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Where(token =>
                    !token.Equals("DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase) &&
                    !token.Equals("~", StringComparison.Ordinal))
                .ToList();
            if (enabled)
            {
                tokens.Insert(0, "~");
                tokens.Add("DISABLEDXMAXIMIZEDWINDOWEDMODE");
            }
            else if (tokens.Count > 0)
            {
                tokens.Insert(0, "~");
            }
            return string.Join(' ', tokens);
        }

        throw new InvalidOperationException("O ajuste por aplicativo não está na allowlist.");
    }

    [SupportedOSPlatform("windows")]
    private static DiagTrackServiceSnapshot CaptureDiagTrackService()
    {
        using var searcher = new ManagementObjectSearcher(
            "SELECT State, StartMode FROM Win32_Service WHERE Name='DiagTrack'");
        using var services = searcher.Get();
        var service = services.Cast<ManagementObject>().SingleOrDefault()
            ?? throw new IOException("O serviço DiagTrack não foi encontrado neste Windows.");
        using (service)
        {
            var wasRunning = (string?)service["State"] switch
            {
                "Running" => true,
                "Stopped" => false,
                _ => throw new InvalidDataException("O estado atual do serviço DiagTrack não pode ser salvo com segurança.")
            };
            var startType = MapDiagTrackStartType((string?)service["StartMode"]);
            if (startType is < 2 or > 4)
                throw new InvalidDataException("O modo de inicialização atual do DiagTrack não é compatível com uma restauração segura.");
            return new DiagTrackServiceSnapshot(startType, wasRunning);
        }
    }

    internal static string MapHagsRegistryValue(object? value)
    {
        if (value is null)
        {
            return "inferred_disabled";
        }

        return value switch
        {
            1 => "disabled",
            2 => "enabled",
            _ => "unknown"
        };
    }

    public string CaptureOriginalState(string id)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes requerem Windows.");
        return id switch
        {
            "windows-game-mode" => JsonSerializer.Serialize(CaptureRegistryValue(GameBarKey, "AllowAutoGameMode"), JsonOptions),
            "high-performance-power-plan" => JsonSerializer.Serialize(GetActivePowerScheme().ToString("D"), JsonOptions),
            "hags" => JsonSerializer.Serialize(CaptureHagsRegistryValue(), JsonOptions),
            "telemetry-service-pause" => JsonSerializer.Serialize(CaptureDiagTrackService(), JsonOptions),
            "game-bar-dvr-disable" => JsonSerializer.Serialize(CaptureGameDvrSettings(), JsonOptions),
            "disable-background-apps-hkcu" => JsonSerializer.Serialize(
                CaptureRegistryValue(BackgroundAccessApplicationsKey, "GlobalUserDisabled"),
                JsonOptions),
            "visual-effects-performance" => JsonSerializer.Serialize(
                CaptureRegistryValue(VisualEffectsKey, "VisualFXSetting"),
                JsonOptions),
            "win32-priority-separation" => JsonSerializer.Serialize(CaptureWin32PrioritySeparation(), JsonOptions),
            _ when RegistryTweakDefinitions.TryGet(id, out _) =>
                JsonSerializer.Serialize(CaptureMachineRegistryValue(id), JsonOptions),
            _ => throw new InvalidOperationException("A operação não está na allowlist.")
        };
    }

    public bool IsOriginalState(string id, string snapshotJson)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return id switch
        {
            "windows-game-mode" =>
                JsonSerializer.Serialize(CaptureRegistryValue(GameBarKey, "AllowAutoGameMode"), JsonOptions) == snapshotJson,
            "high-performance-power-plan" =>
                JsonSerializer.Deserialize<string>(snapshotJson, JsonOptions) is { } originalScheme &&
                GetActivePowerScheme() == Guid.Parse(originalScheme),
            "hags" =>
                JsonSerializer.Serialize(CaptureHagsRegistryValue(), JsonOptions) == snapshotJson,
            "telemetry-service-pause" =>
                JsonSerializer.Serialize(CaptureDiagTrackService(), JsonOptions) == snapshotJson,
            "game-bar-dvr-disable" =>
                JsonSerializer.Serialize(CaptureGameDvrSettings(), JsonOptions) == snapshotJson,
            "disable-background-apps-hkcu" =>
                JsonSerializer.Serialize(CaptureRegistryValue(BackgroundAccessApplicationsKey, "GlobalUserDisabled"), JsonOptions) == snapshotJson,
            "visual-effects-performance" =>
                JsonSerializer.Serialize(CaptureRegistryValue(VisualEffectsKey, "VisualFXSetting"), JsonOptions) == snapshotJson,
            "win32-priority-separation" =>
                JsonSerializer.Serialize(CaptureWin32PrioritySeparation(), JsonOptions) == snapshotJson,
            _ when RegistryTweakDefinitions.TryGet(id, out _) =>
                JsonSerializer.Serialize(CaptureMachineRegistryValue(id), JsonOptions) == snapshotJson,
            _ => false
        };
    }

    public bool IsDesiredEnabledState(string id)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return id switch
        {
            "hags" => GetObservedState(id) == "enabled",
            "windows-game-mode" =>
                CaptureRegistryValue(GameBarKey, "AllowAutoGameMode") is
                {
                    Exists: true,
                    Kind: (int)Microsoft.Win32.RegistryValueKind.DWord,
                    NumericValue: 1
                },
            "telemetry-service-pause" => GetObservedState(id) == "enabled",
            "game-bar-dvr-disable" or "disable-background-apps-hkcu" => GetObservedState(id) == "enabled",
            "visual-effects-performance" => GetObservedState(id) == "enabled",
            "win32-priority-separation" => GetObservedState(id) == "enabled",
            _ when RegistryTweakDefinitions.TryGet(id, out _) => GetObservedState(id) == "enabled",
            "high-performance-power-plan" =>
                IsHighPerformancePowerPlan(GetActivePowerScheme()),
            _ => false
        };
    }

    public bool IsDesiredDisabledState(string id) =>
        id switch
        {
            "hags" => GetObservedState(id) is ("disabled" or "inferred_disabled"),
            "windows-game-mode" => GetObservedState(id) is ("disabled" or "system_default"),
            "telemetry-service-pause" => GetObservedState(id) == "disabled",
            "game-bar-dvr-disable" or "disable-background-apps-hkcu" => GetObservedState(id) is ("disabled" or "system_default"),
            "visual-effects-performance" => GetObservedState(id) is ("disabled" or "system_default"),
            _ => false
        };

    public bool IsSnapshotDesiredState(string id, string snapshotJson, bool enabled)
    {
        return id switch
        {
            "windows-game-mode" => IsGameModeSnapshotDesired(
                JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup do Modo de Jogo inválido."),
                enabled),
            "telemetry-service-pause" => IsDiagTrackSnapshotPaused(
                JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup do DiagTrack inválido.")) == enabled,
            "game-bar-dvr-disable" => IsGameDvrSnapshotDesired(
                JsonSerializer.Deserialize<GameDvrSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup do Game DVR inválido."),
                enabled),
            "disable-background-apps-hkcu" => IsBackgroundAppsSnapshotDesired(snapshotJson, enabled),
            "visual-effects-performance" => IsVisualEffectsSnapshotDesired(snapshotJson, enabled),
            _ => false
        };
    }

    public bool IsHagsSnapshotDisabled(string snapshotJson)
    {
        var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
            ?? throw new InvalidDataException("Backup do HAGS inválido.");
        return !snapshot.Exists ||
            snapshot.Kind == DWordRegistryKind && snapshot.NumericValue == 1;
    }

    public void Enable(string id)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes requerem Windows.");
        switch (id)
        {
            case "hags":
                RunElevatedHagsHelper("enable", string.Empty);
                if (GetObservedState(id) != "enabled")
                    throw new IOException("O Windows não confirmou HAGS como habilitado; a alteração requer reinicialização para surtir efeito.");
                break;
            case "windows-game-mode":
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(GameBarKey, writable: true)
                    ?? throw new IOException("Não foi possível abrir a configuração GameBar."))
                    key.SetValue("AllowAutoGameMode", 1, Microsoft.Win32.RegistryValueKind.DWord);
                var enabledValue = CaptureRegistryValue(GameBarKey, "AllowAutoGameMode");
                if (!enabledValue.Exists ||
                    enabledValue.Kind != (int)Microsoft.Win32.RegistryValueKind.DWord ||
                    enabledValue.NumericValue != 1)
                    throw new IOException("A ativação do Modo de Jogo não pôde ser verificada.");
                break;
            case "game-bar-dvr-disable":
                SetGameDvrSettings(disabled: true);
                if (GetObservedState(id) != "enabled")
                    throw new IOException("As opções de Game DVR não puderam ser verificadas como desativadas.");
                break;
            case "disable-background-apps-hkcu":
                SetUserDword(BackgroundAccessApplicationsKey, "GlobalUserDisabled", 1);
                if (GetObservedState(id) != "enabled")
                    throw new IOException("A execução em segundo plano dos apps não pôde ser desativada/verificada.");
                break;
            case "visual-effects-performance":
                SetUserDword(VisualEffectsKey, "VisualFXSetting", 2);
                if (GetObservedState(id) != "enabled")
                    throw new IOException("O perfil de desempenho visual não pôde ser verificado no Windows.");
                break;
            case "high-performance-power-plan":
                var highPerformanceGuid = Guid.Parse(PowerSchemeHighPerformance);
                SetActivePowerScheme(highPerformanceGuid);
                if (GetActivePowerScheme() != highPerformanceGuid)
                    throw new IOException("O plano de energia ativo não pôde ser verificado.");
                break;
            default:
                throw new InvalidOperationException("A operação não está na allowlist.");
        }
    }

    public void SetRegistryValue(string id, long value)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes de Registro requerem Windows.");
        if (id == "win32-priority-separation")
        {
            if (value is not (0x26 or 0x2A))
                throw new InvalidOperationException("O valor não está na allowlist.");
            RunElevatedRegistryTweakHelper(id, "set", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (RegistryTweakDefinitions.TryGet(id, out var definition) && definition.Allows(value))
        {
            RunElevatedRegistryTweakHelper(id, "set", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            throw new InvalidOperationException("O ID ou valor do ajuste não está na allowlist.");
        }
        if (GetObservedValue(id) != value)
            throw new IOException($"O Windows não confirmou o valor de {id}.");
    }

    public void Disable(string id)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes requerem Windows.");
        if (id == "windows-game-mode")
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(GameBarKey, writable: true)
                ?? throw new IOException("Não foi possível abrir a configuração GameBar."))
                key.SetValue("AllowAutoGameMode", 0, Microsoft.Win32.RegistryValueKind.DWord);
            if (GetObservedState(id) != "disabled")
                throw new IOException("A desativação da ativação automática do Modo de Jogo não pôde ser verificada.");
            return;
        }

        if (id == "game-bar-dvr-disable")
        {
            SetGameDvrSettings(disabled: false);
            if (GetObservedState(id) != "disabled")
                throw new IOException("As opções de Game DVR não puderam ser reativadas/verificadas.");
            return;
        }
        if (id == "disable-background-apps-hkcu")
        {
            SetUserDword(BackgroundAccessApplicationsKey, "GlobalUserDisabled", 0);
            if (GetObservedState(id) != "disabled")
                throw new IOException("A execução em segundo plano dos apps não pôde ser reativada/verificada.");
            return;
        }
        if (id == "visual-effects-performance")
        {
            SetUserDword(VisualEffectsKey, "VisualFXSetting", 0);
            if (GetObservedState(id) != "disabled")
                throw new IOException("A restauração do perfil de desempenho visual não pôde ser verificada.");
            return;
        }
        if (id != "hags")
            throw new InvalidOperationException("A operação não está na allowlist.");

        RunElevatedHagsHelper("disable", string.Empty);
        if (GetObservedState(id) != "disabled")
            throw new IOException("O Windows não confirmou HAGS como desativado.");
    }

    public void EnableWithSnapshot(string id, string snapshotJson)
    {
        if (id != "telemetry-service-pause")
        {
            Enable(id);
            return;
        }

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes requerem Windows.");
        RunElevatedDiagTrackHelper("pause", snapshotJson);
        if (GetObservedState(id) != "enabled")
            throw new IOException("O Windows não confirmou a pausa do serviço DiagTrack.");
    }

    public void Restore(string id, string snapshotJson)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Os ajustes requerem Windows.");
        if (id == "win32-priority-separation")
        {
            RunElevatedRegistryTweakHelper(id, "restore", snapshotJson);
            if (!IsOriginalState(id, snapshotJson))
                throw new IOException("O estado original de Win32PrioritySeparation não foi restaurado exatamente.");
            return;
        }
        if (RegistryTweakDefinitions.TryGet(id, out _))
        {
            RunElevatedRegistryTweakHelper(id, "restore", snapshotJson);
            if (!IsOriginalState(id, snapshotJson))
                throw new IOException($"O estado original de {id} não foi restaurado exatamente.");
            return;
        }
        switch (id)
        {
            case "hags":
                RunElevatedHagsHelper("restore", snapshotJson);
                if (IsOriginalState(id, snapshotJson) is false)
                    throw new IOException("O estado original do HAGS não pôde ser confirmado após a restauração.");
                break;
            case "windows-game-mode":
                var value = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup de registro inválido.");
                RestoreRegistryValue(GameBarKey, "AllowAutoGameMode", value);
                var restoredValue = CaptureRegistryValue(GameBarKey, "AllowAutoGameMode");
                if (JsonSerializer.Serialize(restoredValue, JsonOptions) != JsonSerializer.Serialize(value, JsonOptions))
                    throw new IOException("A restauração original de GameBar não pôde ser verificada.");
                break;
            case "game-bar-dvr-disable":
                var gameDvrSnapshot = JsonSerializer.Deserialize<GameDvrSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup de Game DVR inválido.");
                RestoreRegistryValue(GameConfigStoreKey, "GameDVR_Enabled", gameDvrSnapshot.GameDvrEnabled);
                RestoreRegistryValue(GameDvrKey, "AppCaptureEnabled", gameDvrSnapshot.AppCaptureEnabled);
                if (JsonSerializer.Serialize(CaptureGameDvrSettings(), JsonOptions) != JsonSerializer.Serialize(gameDvrSnapshot, JsonOptions))
                    throw new IOException("A restauração original do Game DVR não pôde ser verificada.");
                break;
            case "disable-background-apps-hkcu":
                var backgroundAppsSnapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup da execução em segundo plano inválido.");
                RestoreRegistryValue(BackgroundAccessApplicationsKey, "GlobalUserDisabled", backgroundAppsSnapshot);
                if (JsonSerializer.Serialize(CaptureRegistryValue(BackgroundAccessApplicationsKey, "GlobalUserDisabled"), JsonOptions)
                    != JsonSerializer.Serialize(backgroundAppsSnapshot, JsonOptions))
                    throw new IOException("A restauração original das opções de apps em segundo plano não pôde ser verificada.");
                break;
            case "visual-effects-performance":
                var visualEffectsSnapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup das opções de desempenho visual inválido.");
                RestoreRegistryValue(VisualEffectsKey, "VisualFXSetting", visualEffectsSnapshot);
                if (JsonSerializer.Serialize(CaptureRegistryValue(VisualEffectsKey, "VisualFXSetting"), JsonOptions)
                    != JsonSerializer.Serialize(visualEffectsSnapshot, JsonOptions))
                    throw new IOException("A restauração original das opções de desempenho visual não pôde ser verificada.");
                break;
            case "telemetry-service-pause":
                RunElevatedDiagTrackHelper("restore", snapshotJson);
                if (!IsOriginalState(id, snapshotJson))
                    throw new IOException("A configuração e o estado de execução originais do DiagTrack não foram confirmados.");
                break;
            case "high-performance-power-plan":
                var originalGuidValue = JsonSerializer.Deserialize<string>(snapshotJson, JsonOptions)
                    ?? throw new InvalidDataException("Backup do plano de energia inválido.");
                var originalGuid = Guid.Parse(originalGuidValue);
                SetActivePowerScheme(originalGuid);
                if (GetActivePowerScheme() != originalGuid)
                    throw new IOException("A restauração do plano de energia original não pôde ser verificada.");
                break;
            default:
                throw new InvalidOperationException("A operação não está na allowlist.");
        }
    }

    private static GameDvrSnapshot CaptureGameDvrSettings() =>
        new(
            CaptureRegistryValue(GameConfigStoreKey, "GameDVR_Enabled"),
            CaptureRegistryValue(GameDvrKey, "AppCaptureEnabled"));

    private static void SetGameDvrSettings(bool disabled)
    {
        var value = disabled ? 0 : 1;
        SetUserDword(GameConfigStoreKey, "GameDVR_Enabled", value);
        SetUserDword(GameDvrKey, "AppCaptureEnabled", value);
    }

    private static void SetUserDword(string path, string name, int value)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("O Registro requer Windows.");
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path, writable: true)
            ?? throw new IOException("Não foi possível abrir a configuração do usuário atual.");
        key.SetValue(name, value, Microsoft.Win32.RegistryValueKind.DWord);
    }

    private static RegistryValueSnapshot CaptureRegistryValue(string path, string name)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("O Registro requer Windows.");
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, writable: false);
        if (key?.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) != true)
            return new RegistryValueSnapshot(false, 0);

        var kind = key.GetValueKind(name);
        var raw = key.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
        return kind switch
        {
            Microsoft.Win32.RegistryValueKind.DWord or Microsoft.Win32.RegistryValueKind.QWord =>
                new RegistryValueSnapshot(true, (int)kind, NumericValue: Convert.ToInt64(raw)),
            Microsoft.Win32.RegistryValueKind.String or Microsoft.Win32.RegistryValueKind.ExpandString =>
                new RegistryValueSnapshot(true, (int)kind, StringValue: (string?)raw),
            Microsoft.Win32.RegistryValueKind.MultiString =>
                new RegistryValueSnapshot(true, (int)kind, MultiStringValue: (string[]?)raw),
            Microsoft.Win32.RegistryValueKind.Binary =>
                new RegistryValueSnapshot(true, (int)kind, BinaryBase64: Convert.ToBase64String((byte[])raw!)),
            _ => throw new NotSupportedException($"Tipo de registro não restaurável: {kind}.")
        };
    }

    [SupportedOSPlatform("windows")]
    private static RegistryValueSnapshot CaptureHagsRegistryValue()
    {
        using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(GraphicsDriversKey, writable: false);
        if (key?.GetValueNames().Contains("HwSchMode", StringComparer.OrdinalIgnoreCase) != true)
            return new RegistryValueSnapshot(false, 0);

        var kind = key.GetValueKind("HwSchMode");
        var raw = key.GetValue(
            "HwSchMode",
            null,
            Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
        return kind switch
        {
            Microsoft.Win32.RegistryValueKind.DWord or Microsoft.Win32.RegistryValueKind.QWord =>
                new RegistryValueSnapshot(true, (int)kind, NumericValue: Convert.ToInt64(raw)),
            Microsoft.Win32.RegistryValueKind.String or Microsoft.Win32.RegistryValueKind.ExpandString =>
                new RegistryValueSnapshot(true, (int)kind, StringValue: (string?)raw),
            Microsoft.Win32.RegistryValueKind.MultiString =>
                new RegistryValueSnapshot(true, (int)kind, MultiStringValue: (string[]?)raw),
            Microsoft.Win32.RegistryValueKind.Binary =>
                new RegistryValueSnapshot(true, (int)kind, BinaryBase64: Convert.ToBase64String((byte[])raw!)),
            _ => throw new NotSupportedException($"Tipo de registro não restaurável: {kind}.")
        };
    }

    private static string GetElevationHelperPath() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "KOpt.Desktop.exe"));

    private static void RunElevatedHagsHelper(string operation, string snapshotJson) =>
        RunElevatedHelper("--kopt-hags-helper", operation, snapshotJson, "HAGS");

    private static void RunElevatedDiagTrackHelper(string operation, string snapshotJson) =>
        RunElevatedHelper("--kopt-diagtrack-helper", operation, snapshotJson, "DiagTrack");

    private static void RunElevatedRegistryTweakHelper(
        string id,
        string operation,
        string valueOrSnapshot)
    {
        var helperPath = GetElevationHelperPath();
        if (!File.Exists(helperPath))
            throw new FileNotFoundException("O helper elevado do K-OPT não foi encontrado.", helperPath);
        var data = operation == "restore"
            ? Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(valueOrSnapshot))
            : valueOrSnapshot;
        var startInfo = new ProcessStartInfo
        {
            FileName = helperPath,
            WorkingDirectory = Path.GetDirectoryName(helperPath)!,
            UseShellExecute = true,
            Verb = "runas"
        };
        startInfo.ArgumentList.Add("--kopt-registry-tweak-helper");
        startInfo.ArgumentList.Add(operation);
        startInfo.ArgumentList.Add(id);
        startInfo.ArgumentList.Add(data);

        Process helper;
        try
        {
            helper = Process.Start(startInfo)
                ?? throw new InvalidOperationException("O helper elevado não pôde ser iniciado.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("A solicitação de elevação do Windows foi cancelada pelo usuário.", ex);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1260)
        {
            throw new WindowsPolicyBlockedException(
                "O Windows bloqueou a inicialização do helper de Registro (código 1260). Nenhuma rota alternativa será tentada.",
                ex);
        }

        using (helper)
        {
            helper.WaitForExit();
            if (helper.ExitCode == 0)
                return;
            if (helper.ExitCode == 5)
                throw new UnauthorizedAccessException($"O Windows negou acesso durante a operação de {id}.");
            throw new Win32Exception(helper.ExitCode, $"O helper elevado não confirmou a operação de {id}.");
        }
    }

    [SupportedOSPlatform("windows")]
    private static RegistryValueSnapshot CaptureMachineRegistryValue(string id)
    {
        if (!RegistryTweakDefinitions.TryGet(id, out var definition))
            throw new InvalidOperationException("O ajuste não está na lista permitida.");
        using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(definition.KeyPath, writable: false);
        if (key?.GetValueNames().Contains(definition.ValueName, StringComparer.OrdinalIgnoreCase) != true)
            return new RegistryValueSnapshot(false, 0);
        if (key.GetValueKind(definition.ValueName) != Microsoft.Win32.RegistryValueKind.DWord)
            throw new NotSupportedException($"{definition.ValueName} não é REG_DWORD; a mutação foi bloqueada para preservar a restauração exata.");
        return new RegistryValueSnapshot(
            true,
            DWordRegistryKind,
            NumericValue: Convert.ToInt64(key.GetValue(definition.ValueName)));
    }

    [SupportedOSPlatform("windows")]
    private static RegistryValueSnapshot CaptureWin32PrioritySeparation()
    {
        using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(PriorityControlKey, writable: false);
        if (key?.GetValueNames().Contains("Win32PrioritySeparation", StringComparer.OrdinalIgnoreCase) != true)
            return new RegistryValueSnapshot(false, 0);

        var kind = key.GetValueKind("Win32PrioritySeparation");
        if (kind != Microsoft.Win32.RegistryValueKind.DWord)
            throw new NotSupportedException("Win32PrioritySeparation não é REG_DWORD; a operação foi bloqueada para preservar a restauração exata.");

        return new RegistryValueSnapshot(
            true,
            (int)kind,
            NumericValue: Convert.ToInt64(key.GetValue("Win32PrioritySeparation")));
    }

    private static void RunElevatedHelper(
        string invocation,
        string operation,
        string snapshotJson,
        string operationName,
        bool encodeSnapshot = true)
    {
        var helperPath = GetElevationHelperPath();
        if (!File.Exists(helperPath))
            throw new FileNotFoundException("O helper elevado do K-OPT não foi encontrado.", helperPath);
        var encodedSnapshot = encodeSnapshot
            ? Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(snapshotJson))
            : snapshotJson;
        var startInfo = new ProcessStartInfo
        {
            FileName = helperPath,
            WorkingDirectory = Path.GetDirectoryName(helperPath)!,
            UseShellExecute = true,
            Verb = "runas"
        };
        startInfo.ArgumentList.Add(invocation);
        startInfo.ArgumentList.Add(operation);
        startInfo.ArgumentList.Add(encodedSnapshot);

        Process helper;
        try
        {
            helper = Process.Start(startInfo)
                ?? throw new InvalidOperationException("O helper elevado não pôde ser iniciado.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("A solicitação de elevação do Windows foi cancelada pelo usuário.", ex);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1260)
        {
            var message = $"O Windows bloqueou a inicialização do helper de {operationName} (código 1260). Nenhuma rota alternativa será tentada.";
            if (invocation == "--kopt-hags-helper")
                throw new HagsHelperBlockedException(message, ex);
            throw new WindowsPolicyBlockedException(message, ex);
        }

        using (helper)
        {
            helper.WaitForExit();
            if (helper.ExitCode == 0)
                return;
            if (helper.ExitCode == 5)
                throw new UnauthorizedAccessException($"O Windows negou acesso durante a operação de {operationName} (código 5). Isso não identifica, por si só, uma Política de Grupo.");
            throw new Win32Exception(
                helper.ExitCode,
                $"O helper elevado não confirmou a operação de {operationName}.");
        }
    }

    private static void RestoreRegistryValue(string path, string name, RegistryValueSnapshot snapshot)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("O Registro requer Windows.");
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, writable: true)
            ?? (snapshot.Exists ? Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path, writable: true) : null);
        if (!snapshot.Exists)
        {
            key?.DeleteValue(name, throwOnMissingValue: false);
            return;
        }
        if (key is null)
            throw new IOException("Não foi possível reabrir a chave GameBar para restaurar o backup.");

        var kind = (Microsoft.Win32.RegistryValueKind)snapshot.Kind;
        object data = kind switch
        {
            Microsoft.Win32.RegistryValueKind.DWord => checked((int)snapshot.NumericValue!.Value),
            Microsoft.Win32.RegistryValueKind.QWord => snapshot.NumericValue!.Value,
            Microsoft.Win32.RegistryValueKind.String or Microsoft.Win32.RegistryValueKind.ExpandString => snapshot.StringValue ?? string.Empty,
            Microsoft.Win32.RegistryValueKind.MultiString => snapshot.MultiStringValue ?? Array.Empty<string>(),
            Microsoft.Win32.RegistryValueKind.Binary => Convert.FromBase64String(snapshot.BinaryBase64 ?? string.Empty),
            _ => throw new InvalidDataException("Tipo de registro não restaurável.")
        };
        key.SetValue(name, data, kind);
    }

    [SupportedOSPlatform("windows")]
    private static Guid GetActivePowerScheme()
    {
        var result = PowerGetActiveScheme(IntPtr.Zero, out var pointer);
        if (result != 0)
            throw new InvalidOperationException($"PowerGetActiveScheme falhou ({result}).");
        try { return System.Runtime.InteropServices.Marshal.PtrToStructure<Guid>(pointer); }
        finally { _ = LocalFree(pointer); }
    }

    [SupportedOSPlatform("windows")]
    private static void SetActivePowerScheme(Guid scheme)
    {
        if (GetActivePowerScheme() == scheme)
        {
            return;
        }

        var result = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
        if (result != 0)
        {
            var reason = result switch
            {
                50 => "O Windows não oferece suporte à ativação desse plano de energia neste dispositivo.",
                5 => "O Windows negou permissão para ativar o plano de energia.",
                _ => $"O Windows falhou ao ativar o plano de energia (código {result})."
            };
            throw new InvalidOperationException(reason);
        }
    }

    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
