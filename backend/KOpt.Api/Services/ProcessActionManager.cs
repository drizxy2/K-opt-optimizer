using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IProcessActionManager
{
    IReadOnlyList<ProcessActionDetail> ApplyGameSessionActions(
        int gamePid,
        string gameExecutable,
        string affinityProfile,
        string gamePriority);

    IReadOnlyList<ProcessRestorationDetail> RestoreOriginalStates();
    IReadOnlyList<ProcessActionDetail> GetCurrentActions();
    IReadOnlyList<string> GetCurrentActionSummary();
}

public sealed class ProcessActionManager : IProcessActionManager, IDisposable
{
    private readonly ILogger<ProcessActionManager> _logger;
    private readonly IProcessStateJournal _journal;
    private readonly object _lock = new();
    private readonly List<OriginalProcessState> _savedStates = new();
    private readonly List<ProcessActionDetail> _currentActions = new();
    private bool _journalHealthy = true;

    public ProcessActionManager(ILogger<ProcessActionManager> logger, IProcessStateJournal journal)
    {
        _logger = logger;
        _journal = journal;

        try
        {
            _savedStates.AddRange(journal.Load().Select(OriginalProcessState.FromJournal));
            if (_savedStates.Count > 0)
            {
                var results = RestoreOriginalStatesLocked();
                if (results.Any(result => !result.Confirmed))
                {
                    _logger.LogWarning(
                        "Startup recovery could not confirm restoration for {Count} process state(s).",
                        results.Count(result => !result.Confirmed));
                }
            }
        }
        catch (Exception ex) when (IsJournalException(ex))
        {
            _journalHealthy = false;
            _logger.LogError(ex, "Process action journal could not be read; process changes are disabled.");
        }
    }

    public IReadOnlyList<ProcessActionDetail> ApplyGameSessionActions(
        int gamePid,
        string gameExecutable,
        string affinityProfile,
        string gamePriority)
    {
        lock (_lock)
        {
            _currentActions.Clear();

            if (!_journalHealthy)
            {
                AddFailure("process_state_journal", gameExecutable, gamePid,
                    "O diário de restauração não está disponível; nenhuma alteração foi aplicada.");
                return _currentActions.ToArray();
            }

            var pendingRestorations = RestoreOriginalStatesLocked();
            if (pendingRestorations.Any(result => !result.Confirmed))
            {
                AddFailure("previous_state_restore", gameExecutable, gamePid,
                    "A sessão anterior ainda possui estado sem restauração confirmada; nenhuma alteração nova foi aplicada.");
                return _currentActions.ToArray();
            }

            if (!_journalHealthy)
            {
                AddFailure("process_state_journal", gameExecutable, gamePid,
                    "O diário de restauração não está disponível; nenhuma alteração foi aplicada.");
                return _currentActions.ToArray();
            }

            if (!OperatingSystem.IsWindows())
            {
                AddFailure("process_actions", gameExecutable, gamePid,
                    "Afinidade e prioridade de processos são suportadas apenas no Windows.");
                return _currentActions.ToArray();
            }

            using var process = TryGetProcessById(gamePid);
            if (process is null)
            {
                AddFailure("game_process_access", gameExecutable, gamePid,
                    "O processo do jogo não pôde ser aberto.");
                return _currentActions.ToArray();
            }

            OriginalProcessState state;
            try
            {
                var actualExecutable = NormalizeExeName(process.ProcessName);
                if (!actualExecutable.Equals(gameExecutable, StringComparison.OrdinalIgnoreCase))
                {
                    AddFailure("game_process_identity", gameExecutable, gamePid,
                        "O PID não corresponde ao executável esperado; nenhuma alteração foi aplicada.");
                    return _currentActions.ToArray();
                }

                state = new OriginalProcessState(
                    Pid: gamePid,
                    Executable: actualExecutable,
                    StartTimeUtc: new DateTimeOffset(process.StartTime.ToUniversalTime()),
                    OriginalPriority: process.PriorityClass.ToString(),
                    OriginalAffinity: ReadProcessorAffinity(process),
                    RestorePriority: false,
                    RestoreAffinity: false);
            }
            catch (Exception ex) when (IsProcessException(ex))
            {
                AddFailure("game_process_state", gameExecutable, gamePid,
                    $"O estado original do processo não pôde ser lido: {ex.Message}");
                return _currentActions.ToArray();
            }

            _savedStates.Add(state);
            if (!PersistJournalLocked())
            {
                _savedStates.Remove(state);
                AddFailure("process_state_journal", gameExecutable, gamePid,
                    "O estado original não pôde ser salvo com segurança; nenhuma alteração foi aplicada.");
                return _currentActions.ToArray();
            }

            ApplyPriorityLocked(process, state, gamePriority);
            ApplyAffinityLocked(process, state, affinityProfile);

            if (!state.RestorePriority && !state.RestoreAffinity)
            {
                _savedStates.Remove(state);
                PersistJournalLocked();
            }

            return _currentActions.ToArray();
        }
    }

    public IReadOnlyList<ProcessRestorationDetail> RestoreOriginalStates()
    {
        lock (_lock)
        {
            return RestoreOriginalStatesLocked();
        }
    }

    public IReadOnlyList<ProcessActionDetail> GetCurrentActions()
    {
        lock (_lock)
        {
            return _currentActions.ToArray();
        }
    }

    public IReadOnlyList<string> GetCurrentActionSummary()
    {
        lock (_lock)
        {
            return _currentActions
                .Where(action => action.Success)
                .Select(action => $"{action.ActionType}:{action.TargetProcess}:{action.AppliedValue}")
                .ToArray();
        }
    }

    private void ApplyPriorityLocked(Process process, OriginalProcessState state, string priority)
    {
        if (!Enum.TryParse<ProcessPriorityClass>(priority switch
            {
                "normal" => "Normal",
                "above" => "AboveNormal",
                "high" => "High",
                _ => string.Empty
            }, out var target))
        {
            AddFailure("game_priority", state.Executable, state.Pid, $"Prioridade não suportada: '{priority}'.");
            return;
        }

        if (Enum.TryParse<ProcessPriorityClass>(state.OriginalPriority, out var originalPriority) &&
            originalPriority == target)
        {
            AddSuccess("game_priority", state, state.OriginalPriority.ToString(), target.ToString());
            return;
        }

        state.RestorePriority = true;
        if (!PersistJournalLocked())
        {
            state.RestorePriority = false;
            AddFailure("game_priority", state.Executable, state.Pid,
                "Não foi possível persistir o estado original; a prioridade não foi alterada.");
            return;
        }

        try
        {
            process.PriorityClass = target;
            var actual = process.PriorityClass;
            if (actual != target)
            {
                throw new InvalidOperationException("A prioridade observada não corresponde à solicitada.");
            }

            AddSuccess("game_priority", state, state.OriginalPriority.ToString(), actual.ToString());
        }
        catch (Exception ex) when (IsProcessException(ex))
        {
            AddFailure("game_priority", state.Executable, state.Pid,
                $"Falha ao alterar prioridade: {ex.Message}");
            _logger.LogWarning(ex, "Failed to set priority for {Executable} (PID {Pid}).", state.Executable, state.Pid);
        }
    }

    private void ApplyAffinityLocked(Process process, OriginalProcessState state, string profile)
    {
        if (!OperatingSystem.IsWindows())
        {
            AddFailure("game_affinity", state.Executable, state.Pid,
                "Afinidade de processos é suportada apenas no Windows.");
            return;
        }

        ulong originalMask = unchecked((ulong)state.OriginalAffinity);
        ulong? targetMask;
        try
        {
            targetMask = GetAffinityMask(process, profile, originalMask);
        }
        catch (Exception ex) when (IsProcessException(ex) || ex is InvalidOperationException)
        {
            AddFailure("game_affinity", state.Executable, state.Pid,
                $"Afinidade não alterada: {ex.Message}");
            return;
        }

        if (!targetMask.HasValue)
        {
            AddFailure("game_affinity", state.Executable, state.Pid,
                $"Perfil de afinidade não suportado: '{profile}'.");
            return;
        }

        if (targetMask.Value == originalMask)
        {
            AddSuccess("game_affinity", state, FormatMask(originalMask), FormatMask(targetMask.Value));
            return;
        }

        state.RestoreAffinity = true;
        if (!PersistJournalLocked())
        {
            state.RestoreAffinity = false;
            AddFailure("game_affinity", state.Executable, state.Pid,
                "Não foi possível persistir o estado original; a afinidade não foi alterada.");
            return;
        }

        try
        {
            SetProcessorAffinity(process, unchecked((long)targetMask.Value));
            var actual = unchecked((ulong)ReadProcessorAffinity(process));
            if (actual != targetMask.Value)
            {
                throw new InvalidOperationException("A afinidade observada não corresponde à solicitada.");
            }

            AddSuccess("game_affinity", state, FormatMask(originalMask), FormatMask(actual));
        }
        catch (Exception ex) when (IsProcessException(ex))
        {
            AddFailure("game_affinity", state.Executable, state.Pid,
                $"Falha ao alterar afinidade: {ex.Message}");
            _logger.LogWarning(ex, "Failed to set affinity for {Executable} (PID {Pid}).", state.Executable, state.Pid);
        }
    }

    private IReadOnlyList<ProcessRestorationDetail> RestoreOriginalStatesLocked()
    {
        var results = new List<ProcessRestorationDetail>();
        var remaining = new List<OriginalProcessState>();

        foreach (var state in _savedStates)
        {
            Process process;
            try
            {
                process = Process.GetProcessById(state.Pid);
            }
            catch (ArgumentException)
            {
                results.Add(RestorationFailure(state, "O processo encerrou antes da restauração."));
                continue;
            }
            catch (Exception ex) when (IsProcessException(ex))
            {
                remaining.Add(state);
                results.Add(RestorationFailure(state,
                    $"O processo existe ou não pôde ser consultado; o estado permanece pendente: {ex.Message}"));
                continue;
            }

            using (process)
            {
                try
                {
                    var sameProcess =
                        NormalizeExeName(process.ProcessName).Equals(state.Executable, StringComparison.OrdinalIgnoreCase) &&
                        new DateTimeOffset(process.StartTime.ToUniversalTime()) == state.StartTimeUtc;
                    if (!sameProcess)
                    {
                        results.Add(RestorationFailure(state,
                            "O PID foi reutilizado ou não corresponde mais ao processo original; ele não foi alterado."));
                        continue;
                    }

                    var errors = new List<string>();
                    if (state.RestoreAffinity)
                    {
                        try
                        {
                            if (OperatingSystem.IsWindows())
                            {
                                RestoreAffinity(process, state.OriginalAffinity);
                            }
                            else
                            {
                                throw new PlatformNotSupportedException("A restauração de afinidade só é suportada no Windows.");
                            }
                        }
                        catch (Exception ex) when (IsProcessException(ex))
                        {
                            errors.Add($"Afinidade: {ex.Message}");
                        }
                    }

                    if (state.RestorePriority)
                    {
                        try
                        {
                            if (!Enum.TryParse<ProcessPriorityClass>(state.OriginalPriority, out var originalPriority))
                            {
                                throw new InvalidDataException("A prioridade original registrada é inválida.");
                            }

                            process.PriorityClass = originalPriority;
                            if (process.PriorityClass != originalPriority)
                            {
                                throw new InvalidOperationException("A prioridade original não foi confirmada.");
                            }
                        }
                        catch (Exception ex) when (IsProcessException(ex) || ex is InvalidDataException)
                        {
                            errors.Add($"Prioridade: {ex.Message}");
                        }
                    }

                    if (errors.Count == 0)
                    {
                        results.Add(new ProcessRestorationDetail(
                            state.Executable, state.Pid, true,
                            FormatOriginalState(state), FormatOriginalState(state), null));
                    }
                    else
                    {
                        remaining.Add(state);
                        results.Add(RestorationFailure(state, string.Join("; ", errors)));
                    }
                }
                catch (Exception ex) when (IsProcessException(ex))
                {
                    remaining.Add(state);
                    results.Add(RestorationFailure(state, $"Não foi possível validar a identidade do processo: {ex.Message}"));
                }
            }
        }

        _savedStates.Clear();
        _savedStates.AddRange(remaining);
        if (!PersistJournalLocked())
        {
            for (var index = 0; index < results.Count; index++)
            {
                if (results[index].Confirmed)
                {
                    results[index] = results[index] with
                    {
                        ErrorMessage = "Estado restaurado e confirmado, mas a atualização do diário persistente falhou."
                    };
                }
            }
        }

        _currentActions.Clear();
        return results;
    }

    private bool PersistJournalLocked()
    {
        try
        {
            _journal.Save(_savedStates.Select(state => state.ToJournal()).ToArray());
            return true;
        }
        catch (Exception ex) when (IsJournalException(ex))
        {
            _journalHealthy = false;
            _logger.LogError(ex, "Failed to persist the process restoration journal.");
            return false;
        }
    }

    private static ulong? GetAffinityMask(Process process, string profile, ulong originalMask)
    {
        if (profile == "all")
        {
            return originalMask;
        }

        var groupCount = (ushort)64;
        var groups = new ushort[groupCount];
        if (!GetProcessGroupAffinity(process.Handle, ref groupCount, groups))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Não foi possível consultar o grupo de processadores do jogo.");
        }
        if (groupCount != 1)
        {
            throw new InvalidOperationException("O processo usa múltiplos grupos de processadores, cenário não suportado com segurança.");
        }

        var groupMask = ReadCoreMasksForGroup(groups[0], originalMask);
        if (profile == "physical")
        {
            return groupMask.PhysicalMask == 0 ? null : groupMask.PhysicalMask;
        }
        if (profile == "smt")
        {
            return groupMask.SmtMask == 0 ? null : groupMask.SmtMask;
        }
        return null;
    }

    private static (ulong PhysicalMask, ulong SmtMask) ReadCoreMasksForGroup(ushort targetGroup, ulong allowedMask)
    {
        uint bufferSize = 0;
        _ = GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref bufferSize);
        var error = Marshal.GetLastWin32Error();
        if (bufferSize == 0 || error != 122)
        {
            throw new Win32Exception(error, "Não foi possível consultar a topologia de processadores.");
        }

        var buffer = Marshal.AllocHGlobal(checked((int)bufferSize));
        try
        {
            if (!GetLogicalProcessorInformationEx(0, buffer, ref bufferSize))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "A leitura da topologia de processadores falhou.");
            }

            ulong physicalMask = 0;
            ulong smtMask = 0;
            var offset = 0;
            var length = checked((int)bufferSize);
            while (offset + 8 <= length)
            {
                var relationship = Marshal.ReadInt32(buffer, offset);
                var recordSize = Marshal.ReadInt32(buffer, offset + 4);
                if (recordSize < 8 || offset + recordSize > length)
                {
                    throw new InvalidDataException("A topologia de processadores retornou um registro inválido.");
                }

                if (relationship == 0)
                {
                    var groupCount = Marshal.ReadInt16(buffer, offset + 30);
                    var groupMaskOffset = offset + 32;
                    var affinitySize = IntPtr.Size == 8 ? 16 : 12;
                    if (groupCount < 1 || groupMaskOffset + groupCount * affinitySize > offset + recordSize)
                    {
                        throw new InvalidDataException("A topologia de núcleo retornou uma máscara inválida.");
                    }

                    for (var index = 0; index < groupCount; index++)
                    {
                        var itemOffset = groupMaskOffset + index * affinitySize;
                        var mask = (IntPtr.Size == 8
                            ? unchecked((ulong)Marshal.ReadInt64(buffer, itemOffset))
                            : unchecked((uint)Marshal.ReadInt32(buffer, itemOffset))) & allowedMask;
                        var group = unchecked((ushort)Marshal.ReadInt16(buffer, itemOffset + IntPtr.Size));
                        if (group != targetGroup || mask == 0)
                        {
                            continue;
                        }

                        var firstThread = mask & (~mask + 1);
                        physicalMask |= firstThread;
                        smtMask |= mask & ~firstThread;
                    }
                }

                offset += recordSize;
            }

            if (offset != length)
            {
                throw new InvalidDataException("A topologia de processadores terminou em um limite inválido.");
            }

            return (physicalMask, smtMask);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void AddSuccess(string action, OriginalProcessState state, string original, string applied) =>
        _currentActions.Add(new ProcessActionDetail(action, state.Executable, state.Pid, true, original, applied, null));

    private void AddFailure(string action, string executable, int pid, string message) =>
        _currentActions.Add(new ProcessActionDetail(action, executable, pid, false, null, null, message));

    private static ProcessRestorationDetail RestorationFailure(OriginalProcessState state, string message) =>
        new(state.Executable, state.Pid, false, FormatOriginalState(state), null, message);

    private static string FormatOriginalState(OriginalProcessState state) =>
        $"Priority:{state.OriginalPriority}, Affinity:{FormatMask(unchecked((ulong)state.OriginalAffinity))}";

    private static string FormatMask(ulong mask) => FormattableString.Invariant($"0x{mask:X}");

    [SupportedOSPlatform("windows")]
    private static long ReadProcessorAffinity(Process process) => process.ProcessorAffinity.ToInt64();

    [SupportedOSPlatform("windows")]
    private static void SetProcessorAffinity(Process process, long affinity) =>
        process.ProcessorAffinity = new IntPtr(affinity);

    [SupportedOSPlatform("windows")]
    private static void RestoreAffinity(Process process, long originalAffinity)
    {
        SetProcessorAffinity(process, originalAffinity);
        if (ReadProcessorAffinity(process) != originalAffinity)
        {
            throw new InvalidOperationException("A afinidade original não foi confirmada.");
        }
    }
    private static string NormalizeExeName(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : $"{name}.exe";

    private static Process? TryGetProcessById(int pid)
    {
        try
        {
            return Process.GetProcessById(pid);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    private static bool IsProcessException(Exception ex) =>
        ex is Win32Exception or InvalidOperationException or NotSupportedException or PlatformNotSupportedException or UnauthorizedAccessException;

    private static bool IsJournalException(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or JsonException or InvalidDataException;

    public void Dispose()
    {
        lock (_lock)
        {
            _ = RestoreOriginalStatesLocked();
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(
        int relationshipType,
        IntPtr buffer,
        ref uint returnedLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessGroupAffinity(
        IntPtr hProcess,
        ref ushort groupCount,
        [Out] ushort[] groupArray);

    private sealed class OriginalProcessState(
        int Pid,
        string Executable,
        DateTimeOffset StartTimeUtc,
        string OriginalPriority,
        long OriginalAffinity,
        bool RestorePriority,
        bool RestoreAffinity)
    {
        public int Pid { get; } = Pid;
        public string Executable { get; } = Executable;
        public DateTimeOffset StartTimeUtc { get; } = StartTimeUtc;
        public string OriginalPriority { get; } = OriginalPriority;
        public long OriginalAffinity { get; } = OriginalAffinity;
        public bool RestorePriority { get; set; } = RestorePriority;
        public bool RestoreAffinity { get; set; } = RestoreAffinity;

        public ProcessStateJournalEntry ToJournal() => new(
            Pid, Executable, StartTimeUtc, OriginalPriority, OriginalAffinity, RestorePriority, RestoreAffinity);

        public static OriginalProcessState FromJournal(ProcessStateJournalEntry entry) => new(
            entry.Pid,
            entry.Executable,
            entry.StartTimeUtc,
            entry.OriginalPriority ?? string.Empty,
            entry.OriginalAffinity ?? 0,
            entry.RestorePriority,
            entry.RestoreAffinity);
    }
}
