using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace KOpt.Desktop;

public partial class MainWindow : Window
{
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(1) };
    private Process? _backendProcess;
    private string? _shutdownToken;
    private int _apiPort;
    private bool _allowClose;
    private bool _shutdownStarted;
    private string? _resizeDirection;
    private NativePoint _resizeStartPoint;
    private NativeRect _resizeStartBounds;

    public MainWindow()
    {
        InitializeComponent();
        DiagnosticLog.LoggingFailed += DiagnosticLog_LoggingFailed;
    }

    private void DiagnosticLog_LoggingFailed(string reason)
    {
        Dispatcher.BeginInvoke(() => MessageBox.Show(
            this,
            $"O K-OPT continua funcionando, mas a gravação do diagnóstico parou.\n\n{reason}",
            "Diagnóstico do K-OPT",
            MessageBoxButton.OK,
            MessageBoxImage.Warning));
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        DiagnosticLog.StartSession();
        DiagnosticLog.Write("Host", "Application startup.");

        try
        {
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            DiagnosticLog.WriteError("Host", "The WebView2 Evergreen Runtime was not detected.");
            MessageBox.Show(
                this,
                "O K-OPT precisa do Microsoft Edge WebView2 Evergreen Runtime, mas ele não foi encontrado.\n\nInstale o runtime em https://developer.microsoft.com/microsoft-edge/webview2/ e abra o K-OPT novamente.",
                "Requisito do K-OPT",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Close();
            return;
        }

        try
        {
            StartBackend();
            await WaitForBackendAsync();
            BackendStatusText.Text = "BACKEND CONECTADO";
            await InitializeWebViewAsync();
        }
        catch (Exception ex)
        {
            DiagnosticLog.WriteException("Host", "Startup failure", ex);
            MessageBox.Show(
                this,
                $"Não foi possível iniciar o K-OPT.\n\n{ex.Message}",
                "K-OPT",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private void StartBackend()
    {
        var backendPath = Path.Combine(AppContext.BaseDirectory, "backend", "KOpt.Api.exe");
        if (!File.Exists(backendPath))
        {
            throw new FileNotFoundException("O backend do K-OPT não foi encontrado ao lado do aplicativo.", backendPath);
        }

        var webRoot = Path.Combine(AppContext.BaseDirectory, "web");
        if (!File.Exists(Path.Combine(webRoot, "index.html")))
        {
            throw new FileNotFoundException("Os arquivos da interface do K-OPT não foram encontrados.", webRoot);
        }

        _apiPort = GetAvailableLoopbackPort();
        _shutdownToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var startInfo = new ProcessStartInfo
        {
            FileName = backendPath,
            WorkingDirectory = Path.GetDirectoryName(backendPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["KOpt__ApiPort"] = _apiPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        startInfo.Environment["KOpt__HostShutdownToken"] = _shutdownToken;

        _backendProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _backendProcess.Exited += BackendProcess_Exited;
        _backendProcess.OutputDataReceived += (_, e) =>
        {
            DiagnosticLog.RecordBackendOutput(e.Data);
        };
        _backendProcess.ErrorDataReceived += (_, e) =>
        {
            DiagnosticLog.RecordBackendOutput(e.Data);
        };
        if (!_backendProcess.Start())
        {
            throw new InvalidOperationException("O processo do backend não pôde ser iniciado.");
        }

        _backendProcess.BeginOutputReadLine();
        _backendProcess.BeginErrorReadLine();
    }

    private async Task WaitForBackendAsync()
    {
        var healthUri = new Uri($"http://127.0.0.1:{_apiPort}/api/v1/health");
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (_backendProcess is null || _backendProcess.HasExited)
            {
                throw new InvalidOperationException("O processo do backend encerrou antes de ficar pronto.");
            }

            try
            {
                using var response = await _httpClient.GetAsync(healthUri);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            await Task.Delay(150);
        }

        throw new TimeoutException("O backend não respondeu dentro do tempo esperado.");
    }

    private async Task InitializeWebViewAsync()
    {
        await Browser.EnsureCoreWebView2Async();
        var core = Browser.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(
            WebViewMessageValidator.TrustedVirtualHostName,
            Path.Combine(AppContext.BaseDirectory, "web"),
            CoreWebView2HostResourceAccessKind.DenyCors);
        core.Settings.IsWebMessageEnabled = true;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.NavigationStarting += CoreWebView2_NavigationStarting;
        core.WebMessageReceived += CoreWebView2_WebMessageReceived;
        core.ProcessFailed += CoreWebView2_ProcessFailed;

        var config = CreateWebViewConfigurationJson($"http://127.0.0.1:{_apiPort}/api/v1");
        await core.AddScriptToExecuteOnDocumentCreatedAsync(
            $"window.KOPT_CONFIG = Object.freeze({config});");
        core.Navigate(new Uri(WebViewMessageValidator.AppOrigin, "index.html").AbsoluteUri);
    }

    internal static string CreateWebViewConfigurationJson(string apiBaseUrl) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["apiBaseUrl"] = apiBaseUrl,
            ["apiEnabled"] = true,
            ["requestTimeoutMs"] = 5000,
        });

    private void CoreWebView2_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!WebViewMessageValidator.IsTrustedSource(e.Uri))
        {
            e.Cancel = true;
            DiagnosticLog.Write("WebView2", "Blocked navigation to an untrusted origin.");
        }
    }

    private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!WebViewMessageValidator.IsTrustedSource(e.Source))
        {
            DiagnosticLog.Write("WebView2", "Rejected message from an untrusted origin.");
            return;
        }

        if (WebViewMessageValidator.TryParseDiagnostic(
                e.WebMessageAsJson,
                out var diagnostic,
                out _))
        {
            DiagnosticLog.RecordFrontendDiagnostic(
                diagnostic!.Component,
                diagnostic.ErrorType,
                diagnostic.ErrorCode,
                diagnostic.HttpStatus,
                diagnostic.Frames);
            return;
        }

        if (WebViewMessageValidator.TryParseGameExecutablePickerRequest(
                e.WebMessageAsJson,
                out var pickerRequest,
                out _))
        {
            Dispatcher.BeginInvoke(() => SelectGameExecutable(pickerRequest!.RequestId));
            return;
        }

        if (!WebViewMessageValidator.TryParseAction(
                e.WebMessageAsJson,
                out var action,
                out var rejection))
        {
            DiagnosticLog.Write("WebView2", $"Rejected message ({rejection}).");
            return;
        }

        if (action == WebViewHostAction.CloseApplication)
        {
            Dispatcher.BeginInvoke(Close);
            return;
        }

        if (action == WebViewHostAction.OpenSystemProtection)
        {
            try
            {
                SystemProtectionLauncher.Launch();
            }
            catch (Exception ex) when (
                ex is InvalidOperationException or
                    System.ComponentModel.Win32Exception or
                    FileNotFoundException or
                    PlatformNotSupportedException or
                    System.Security.SecurityException)
            {
                DiagnosticLog.WriteException("Host", "Could not open Windows System Protection", ex);
                Dispatcher.BeginInvoke(() => MessageBox.Show(
                    this,
                    $"Não foi possível abrir Proteção do Sistema.\n\n{ex.Message}",
                    "K-OPT",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning));
            }
        }
    }

    private void SelectGameExecutable(string requestId)
    {
        string? selectedPath = null;
        var failed = false;
        try
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Arquivos executáveis (*.exe)|*.exe",
                CheckFileExists = true,
                Multiselect = false,
                ValidateNames = true,
            };

            if (dialog.ShowDialog(this) == true)
            {
                if (string.Equals(Path.GetExtension(dialog.FileName), ".exe", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(dialog.FileName))
                {
                    selectedPath = Path.GetFullPath(dialog.FileName);
                }
                else
                {
                    failed = true;
                    DiagnosticLog.WriteError("Host", "Rejected a game executable picker result that was not an existing .exe file.");
                }
            }
            }
        catch (Exception ex) when (
            ex is InvalidOperationException or
                System.ComponentModel.Win32Exception or
                System.Security.SecurityException or
                ArgumentException or
                NotSupportedException or
                PathTooLongException)
        {
            failed = true;
            DiagnosticLog.WriteError("Host", "Could not open or validate the game executable picker result.");
        }

        var response = JsonSerializer.Serialize(new
        {
            action = "gameExecutableSelected",
            requestId,
            path = selectedPath,
            fileExists = selectedPath is not null,
            error = failed,
        });
        Browser.CoreWebView2.PostWebMessageAsJson(response);
    }

    private void CoreWebView2_ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        DiagnosticLog.WriteError("WebView2", $"Process failed ({e.ProcessFailedKind}).");
        Dispatcher.BeginInvoke(Close);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        RemoveNativeResizeFrame(handle);
        SetNativeRoundedCorners(handle);
    }

    private void Window_StateChanged(object? sender, EventArgs e) =>
        // Janela maximizada não é arredondada pelo DWM; manter o raio abriria recortes escuros nos cantos.
        TitleBarBorder.CornerRadius = WindowState == WindowState.Maximized
            ? new CornerRadius(0)
            : new CornerRadius(16, 16, 0, 0);

    private void ResizeHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (WindowState == WindowState.Maximized ||
            sender is not FrameworkElement { Tag: string direction } handle)
        {
            return;
        }

        var windowHandle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(windowHandle, out _resizeStartBounds) ||
            !GetCursorPos(out _resizeStartPoint))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        _resizeDirection = direction;
        Mouse.Capture(handle, CaptureMode.Element);
        e.Handled = true;
    }

    private void ResizeHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (_resizeDirection is null ||
            e.LeftButton != MouseButtonState.Pressed ||
            !GetCursorPos(out var cursor))
        {
            return;
        }

        var deltaX = cursor.X - _resizeStartPoint.X;
        var deltaY = cursor.Y - _resizeStartPoint.Y;
        var resizedLeft = _resizeStartBounds.Left;
        var resizedTop = _resizeStartBounds.Top;
        var resizedRight = _resizeStartBounds.Right;
        var resizedBottom = _resizeStartBounds.Bottom;
        var dpi = GetDpiForWindow(new WindowInteropHelper(this).Handle);
        var minWidth = (int)Math.Ceiling(MinWidth * dpi / 96d);
        var minHeight = (int)Math.Ceiling(MinHeight * dpi / 96d);

        if (_resizeDirection.Contains("Left", StringComparison.Ordinal))
        {
            resizedLeft = Math.Min(_resizeStartBounds.Left + deltaX, resizedRight - minWidth);
        }
        if (_resizeDirection.Contains("Right", StringComparison.Ordinal))
        {
            resizedRight = Math.Max(_resizeStartBounds.Right + deltaX, resizedLeft + minWidth);
        }
        if (_resizeDirection.Contains("Top", StringComparison.Ordinal))
        {
            resizedTop = Math.Min(_resizeStartBounds.Top + deltaY, resizedBottom - minHeight);
        }
        if (_resizeDirection.Contains("Bottom", StringComparison.Ordinal))
        {
            resizedBottom = Math.Max(_resizeStartBounds.Bottom + deltaY, resizedTop + minHeight);
        }

        const uint SwpNoZOrder = 0x0004;
        const uint SwpNoActivate = 0x0010;
        var resized = SetWindowPos(
            new WindowInteropHelper(this).Handle,
            IntPtr.Zero,
            resizedLeft,
            resizedTop,
            resizedRight - resizedLeft,
            resizedBottom - resizedTop,
            SwpNoZOrder | SwpNoActivate);
        if (!resized)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        e.Handled = true;
    }

    private void ResizeHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _resizeDirection = null;
        Mouse.Capture(null);
        e.Handled = true;
    }

    private void ResizeHandle_LostMouseCapture(object sender, MouseEventArgs e) =>
        _resizeDirection = null;

    private static void RemoveNativeResizeFrame(IntPtr handle)
    {
        const int GwlStyle = -16;
        const int GwlExStyle = -20;
        const long WsThickFrame = 0x00040000L;
        const long WsExDlgModalFrame = 0x00000001L;
        const long WsExClientEdge = 0x00000200L;
        const long WsExWindowEdge = 0x00000100L;
        const long WsExStaticEdge = 0x00020000L;
        const uint SwpNoSize = 0x0001;
        const uint SwpNoMove = 0x0002;
        const uint SwpNoZOrder = 0x0004;
        const uint SwpFrameChanged = 0x0020;

        var style = GetWindowStyle(handle, GwlStyle).ToInt64();
        SetWindowStyleChecked(handle, GwlStyle, style & ~WsThickFrame);

        var extendedStyle = GetWindowStyle(handle, GwlExStyle).ToInt64();
        var shadowStyles = WsExDlgModalFrame | WsExClientEdge | WsExWindowEdge | WsExStaticEdge;
        SetWindowStyleChecked(handle, GwlExStyle, extendedStyle & ~shadowStyles);

        if (!SetWindowPos(
                handle,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                SwpNoSize | SwpNoMove | SwpNoZOrder | SwpFrameChanged))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

    }

    private static void SetWindowStyleChecked(IntPtr handle, int index, long style)
    {
        Marshal.SetLastPInvokeError(0);
        var previousStyle = SetWindowStyle(handle, index, new IntPtr(style));
        var error = Marshal.GetLastPInvokeError();
        if (previousStyle == IntPtr.Zero && error != 0)
        {
            throw new System.ComponentModel.Win32Exception(error);
        }
    }

    private static void SetNativeRoundedCorners(IntPtr handle)
    {
        const int DwmwaWindowCornerPreference = 33;
        const int DwmcpRound = 2;
        var preference = DwmcpRound;
        var result = DwmSetWindowAttribute(
            handle,
            DwmwaWindowCornerPreference,
            ref preference,
            sizeof(int));
        if (result != 0)
        {
            DiagnosticLog.Write(
                "Host",
                $"Windows does not support antialiased rounded window corners (HRESULT 0x{result:X8}).");
        }
    }

    private static IntPtr GetWindowStyle(IntPtr hWnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, index)
            : new IntPtr(GetWindowLong32(hWnd, index));

    private static IntPtr SetWindowStyle(IntPtr hWnd, int index, IntPtr value) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, index, value)
            : new IntPtr(SetWindowLong32(hWnd, index, value.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        Close();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = WindowState == WindowState.Maximized ? "Restaurar" : "Maximizar";
        MaximizeButton.SetValue(
            System.Windows.Automation.AutomationProperties.NameProperty,
            MaximizeButton.ToolTip);
    }

    private static int GetAvailableLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void BackendProcess_Exited(object? sender, EventArgs e)
    {
        if (_shutdownStarted)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_shutdownStarted)
            {
                return;
            }

            MessageBox.Show(
                this,
                "O serviço local do K-OPT encerrou inesperadamente. O aplicativo será fechado.",
                "K-OPT",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            DiagnosticLog.WriteError(
                "Host",
                $"Backend exited unexpectedly with code {(_backendProcess?.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown")}.");
            Close();
        });
    }

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (_shutdownStarted)
        {
            return;
        }

        _shutdownStarted = true;
        DiagnosticLog.Write("Host", "Application shutdown started.");
        await StopBackendAsync();
        DiagnosticLog.Write("Host", "Application shutdown completed.");
        DiagnosticLog.Close();
        _allowClose = true;
        Close();
    }

    private async Task StopBackendAsync()
    {
        if (_backendProcess is null)
        {
            return;
        }

        if (!_backendProcess.HasExited && _shutdownToken is not null)
        {
            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"http://127.0.0.1:{_apiPort}/api/v1/host/shutdown");
                request.Headers.Add("X-KOpt-Host-Token", _shutdownToken);
                using var response = await _httpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                DiagnosticLog.Write("Host", $"Graceful backend shutdown request failed ({ex.GetType().Name}).");
            }

            try
            {
                await _backendProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            }
            catch (TimeoutException)
            {
                DiagnosticLog.Write("Host", "Backend did not stop gracefully; terminating its process tree.");
                try
                {
                    if (!_backendProcess.HasExited)
                    {
                        _backendProcess.Kill(entireProcessTree: true);
                    }
                    await _backendProcess.WaitForExitAsync();
                }
                catch (InvalidOperationException) when (_backendProcess.HasExited)
                {
                }
            }
        }

        _backendProcess.Dispose();
        _backendProcess = null;
        _httpClient.Dispose();
    }
}
