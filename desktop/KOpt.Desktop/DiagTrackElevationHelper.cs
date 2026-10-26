using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace KOpt.Desktop;

internal static class DiagTrackElevationHelper
{
    private const string Invocation = "--kopt-diagtrack-helper";
    private const string ServiceName = "DiagTrack";
    private const int MaxSnapshotLength = 4096;
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceControlStop = 1;
    private const uint ServiceStopped = 1;
    private const uint ServiceStartPending = 2;
    private const uint ServiceStopPending = 3;
    private const uint ServiceRunning = 4;
    private const uint ServiceContinuePending = 5;
    private const uint ServicePausePending = 6;
    private const uint ServicePaused = 7;
    private const uint ErrorInsufficientBuffer = 122;
    private const uint ErrorServiceNotActive = 1062;
    private const uint ErrorServiceAlreadyRunning = 1056;
    private static readonly TimeSpan StateChangeTimeout = TimeSpan.FromSeconds(20);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool IsInvocation(string[] args) =>
        args.Length > 0 && args[0] == Invocation;

    public static int Run(string[] args)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !TryReadArguments(args, out var operation, out var snapshot))
                throw new InvalidDataException("Parâmetros inválidos para a operação fixa do DiagTrack.");

            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException("O helper não recebeu privilégios administrativos.");

            if (operation == "pause")
                Pause(snapshot);
            else
                Restore(snapshot);

            return 0;
        }
        catch (Exception ex) when (
            ex is InvalidDataException or FormatException or JsonException or
            UnauthorizedAccessException or IOException or ArgumentException or
            System.Security.SecurityException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            MessageBox.Show(
                $"A operação fixa do DiagTrack falhou e não foi confirmada.\n\n{ex.Message}",
                "K-OPT · Telemetria do Windows",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return GetFailureExitCode(ex);
        }
    }

    internal static bool IsValidOperationArguments(string[] args) =>
        TryReadArguments(args, out _, out _);

    private static bool TryReadArguments(
        string[] args,
        out string operation,
        out DiagTrackServiceSnapshot snapshot)
    {
        operation = string.Empty;
        snapshot = default!;
        if (args.Length != 3 ||
            args[0] != Invocation ||
            args[1] is not ("pause" or "restore") ||
            args[2].Length is 0 or > MaxSnapshotLength)
            return false;

        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(args[2]));
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            var propertyNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!propertyNames.Add(property.Name) ||
                    property.Name is not ("startType" or "wasRunning"))
                    return false;
            }

            if (propertyNames.Count != 2)
                return false;

            var parsed = JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(json, JsonOptions)
                ?? throw new InvalidDataException("O backup do DiagTrack está vazio.");
            if (parsed.StartType is < 2 or > 4)
                return false;

            operation = args[1];
            snapshot = parsed;
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidDataException)
        {
            return false;
        }
    }

    private static int GetFailureExitCode(Exception exception) =>
        exception is Win32Exception win32 && win32.NativeErrorCode > 0
            ? win32.NativeErrorCode
            : exception is UnauthorizedAccessException ? 5 : 1;

    private static void Pause(DiagTrackServiceSnapshot original)
    {
        using var service = OpenDiagTrack();
        if (ReadSnapshot(service) != original)
            throw new InvalidOperationException("O estado do DiagTrack mudou antes da operação; atualize o estado e tente novamente.");

        ChangeStartType(service, 4);
        StopServiceIfRunning(service);
        if (ReadSnapshot(service) != new DiagTrackServiceSnapshot(4, false))
            throw new IOException("O Windows não confirmou que o DiagTrack foi parado e impedido de iniciar automaticamente.");
    }

    private static void Restore(DiagTrackServiceSnapshot original)
    {
        using var service = OpenDiagTrack();
        ChangeStartType(service, checked((uint)original.StartType));

        var state = ReadServiceState(service);
        if (original.WasRunning)
        {
            if (state is ServicePaused or ServicePausePending)
            {
                StopServiceIfRunning(service);
                state = ReadServiceState(service);
            }

            if (state == ServiceStopped)
            {
                if (original.StartType == 4)
                    ChangeStartType(service, 3);
                StartService(service);
                if (original.StartType == 4)
                    ChangeStartType(service, 4);
            }
            else if (state != ServiceRunning)
                throw new IOException("O estado do DiagTrack não permite restaurar sua execução com segurança.");
        }
        else
        {
            StopServiceIfRunning(service);
        }

        if (ReadSnapshot(service) != original)
            throw new IOException("O Windows não confirmou a configuração e o estado de execução originais do DiagTrack.");
    }

    private static SafeServiceHandle OpenDiagTrack()
    {
        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Não foi possível conectar ao Service Control Manager.");

        using (scm)
        {
            var service = OpenServiceW(
            scm,
            ServiceName,
            ServiceQueryConfig | ServiceChangeConfig | ServiceQueryStatus | ServiceStart | ServiceStop);
            if (service.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                service.Dispose();
                throw new Win32Exception(error, "Não foi possível abrir o serviço DiagTrack.");
            }

            return service;
        }
    }

    private static DiagTrackServiceSnapshot ReadSnapshot(SafeServiceHandle service)
    {
        var startType = ReadStartType(service);
        var state = WaitForStableState(service);
        if (state is not (ServiceRunning or ServiceStopped))
            throw new InvalidDataException("O estado atual do DiagTrack não pode ser salvo com segurança.");
        return new DiagTrackServiceSnapshot(checked((int)startType), state == ServiceRunning);
    }

    private static uint ReadStartType(SafeServiceHandle service)
    {
        QueryServiceConfigW(service, IntPtr.Zero, 0, out var requiredBytes);
        var error = Marshal.GetLastWin32Error();
        if (requiredBytes == 0 || error != ErrorInsufficientBuffer)
            throw new Win32Exception(error, "Não foi possível consultar a configuração de inicialização do DiagTrack.");

        var buffer = Marshal.AllocHGlobal(checked((int)requiredBytes));
        try
        {
            if (!QueryServiceConfigW(service, buffer, requiredBytes, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Não foi possível ler a configuração de inicialização do DiagTrack.");
            var config = Marshal.PtrToStructure<QueryServiceConfigData>(buffer);
            if (config.StartType > 4)
                throw new InvalidDataException("O Windows retornou um modo de inicialização do DiagTrack não reconhecido.");
            return config.StartType;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static uint ReadServiceState(SafeServiceHandle service)
    {
        if (!QueryServiceStatusEx(
                service,
                0,
                out var status,
                checked((uint)Marshal.SizeOf<ServiceStatusProcess>()),
                out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Não foi possível consultar o estado do DiagTrack.");
        return status.CurrentState;
    }

    private static uint WaitForStableState(SafeServiceHandle service)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            var state = ReadServiceState(service);
            if (state is not (ServiceStartPending or ServiceStopPending or ServiceContinuePending or ServicePausePending))
                return state;
            if (timer.Elapsed >= StateChangeTimeout)
                throw new TimeoutException("O Windows não concluiu a mudança de estado do DiagTrack dentro do prazo.");
            Thread.Sleep(200);
        }
    }

    private static void ChangeStartType(SafeServiceHandle service, uint startType)
    {
        if (!ChangeServiceConfigW(
                service,
                ServiceNoChange,
                startType,
                ServiceNoChange,
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "O Windows não permitiu alterar o modo de inicialização do DiagTrack.");
    }

    private static void StopServiceIfRunning(SafeServiceHandle service)
    {
        var state = WaitForStableState(service);
        if (state == ServiceStopped)
            return;
        if (state is not (ServiceRunning or ServicePaused))
            throw new IOException("O estado atual do DiagTrack não permite interrompê-lo com segurança.");

        if (!ControlService(service, ServiceControlStop, out _) &&
            unchecked((uint)Marshal.GetLastWin32Error()) != ErrorServiceNotActive)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "O Windows não permitiu parar o DiagTrack.");
        if (WaitForStableState(service) != ServiceStopped)
            throw new IOException("O DiagTrack não confirmou o estado parado.");
    }

    private static void StartService(SafeServiceHandle service)
    {
        if (!StartServiceW(service, 0, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            if (unchecked((uint)error) != ErrorServiceAlreadyRunning)
                throw new Win32Exception(error, "O Windows não permitiu restaurar a execução do DiagTrack.");
        }

        if (WaitForStableState(service) != ServiceRunning)
            throw new IOException("O DiagTrack não confirmou o estado em execução.");
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeServiceHandle OpenSCManagerW(
        [MarshalAs(UnmanagedType.LPWStr)] string? machineName,
        [MarshalAs(UnmanagedType.LPWStr)] string? databaseName,
        uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeServiceHandle OpenServiceW(
        SafeServiceHandle scm,
        [MarshalAs(UnmanagedType.LPWStr)] string serviceName,
        uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "CloseServiceHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfigW(
        SafeServiceHandle service,
        IntPtr config,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", EntryPoint = "QueryServiceStatusEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(
        SafeServiceHandle service,
        int infoLevel,
        out ServiceStatusProcess status,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(
        SafeServiceHandle service,
        uint serviceType,
        uint startType,
        uint errorControl,
        [MarshalAs(UnmanagedType.LPWStr)] string? binaryPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? loadOrderGroup,
        IntPtr tagId,
        [MarshalAs(UnmanagedType.LPWStr)] string? dependencies,
        [MarshalAs(UnmanagedType.LPWStr)] string? serviceStartName,
        [MarshalAs(UnmanagedType.LPWStr)] string? password,
        [MarshalAs(UnmanagedType.LPWStr)] string? displayName);

    [DllImport("advapi32.dll", EntryPoint = "ControlService", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(
        SafeServiceHandle service,
        uint control,
        out ServiceStatus status);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceW(SafeServiceHandle service, uint argumentCount, IntPtr arguments);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct QueryServiceConfigData
    {
        public uint ServiceType;
        public uint StartType;
        public uint ErrorControl;
        public IntPtr BinaryPathName;
        public IntPtr LoadOrderGroup;
        public IntPtr TagId;
        public IntPtr Dependencies;
        public IntPtr ServiceStartName;
        public IntPtr DisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    private sealed class SafeServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    private sealed record DiagTrackServiceSnapshot(int StartType, bool WasRunning);
}
