using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KOpt.Desktop;

internal static class DiagnosticLog
{
    private const int MaximumBufferedRecords = 256;
    private const int MaximumBufferedCharacters = 32_768;
    private static readonly object Sync = new();
    private static readonly Queue<string> BufferedRecords = new();
    private static StreamWriter? _writer;
    private static int _bufferedCharacters;
    private static bool _failureReported;
    private static bool _sessionStarted;

    public static string? FilePath { get; private set; }
    public static event Action<string>? LoggingFailed;

    public static void StartSession()
    {
        lock (Sync)
        {
            CloseWriter();
            BufferedRecords.Clear();
            _bufferedCharacters = 0;
            _failureReported = false;
            _sessionStarted = true;
            FilePath = null;
            BufferRecord($"K-OPT diagnostic log started at {DateTimeOffset.UtcNow:O}");
            BufferRecord($"Application version: {typeof(DiagnosticLog).Assembly.GetName().Version}");
        }
    }

    public static void Write(string component, string message)
    {
        var record = FormatRecord(component, message);
        string? failure = null;
        lock (Sync)
        {
            if (!_sessionStarted)
            {
                return;
            }

            if (_writer is null)
            {
                BufferRecord(record);
                return;
            }

            try
            {
                _writer.WriteLine(record);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                CloseWriter();
                failure = ex.GetType().Name;
            }
        }

        if (failure is not null)
        {
            ReportFailureOnce(failure);
        }
    }

    public static void WriteException(string component, string operation, Exception exception)
    {
        var exceptionType = SafeIdentifier(exception.GetType().FullName ?? exception.GetType().Name);
        var frames = new System.Diagnostics.StackTrace(exception, false)
            .GetFrames()?
            .Select(frame => frame.GetMethod())
            .Where(method => method?.DeclaringType?.FullName?.StartsWith("KOpt.", StringComparison.Ordinal) == true)
            .Take(12)
            .Select(method => $"{SafeIdentifier(method!.DeclaringType!.FullName!)}.{SafeIdentifier(method.Name)}")
            .ToArray() ?? [];

        WriteError(component, $"{operation}; exception={exceptionType}; frames={string.Join(" | ", frames)}");
    }

    public static void RecordBackendDiagnostic(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !TryGetString(root, "level", out var level) ||
                !TryGetString(root, "category", out var category) ||
                !Regex.IsMatch(level, "^(Warning|Error|Critical)$", RegexOptions.CultureInvariant) ||
                !Regex.IsMatch(category, "^KOpt\\.Api(?:\\.[A-Za-z0-9_]+)*$", RegexOptions.CultureInvariant))
            {
                Write("Backend", "Rejected malformed diagnostic event.");
                return;
            }

            var eventId = root.TryGetProperty("eventId", out var eventIdElement) &&
                eventIdElement.TryGetInt32(out var parsedEventId)
                ? parsedEventId
                : 0;
            var exception = TryGetString(root, "exceptionType", out var exceptionType)
                ? SafeIdentifier(exceptionType)
                : "none";
            var template = TryGetMessageTemplate(root);
            var frames = ReadSafeFrames(root);
            WriteError("Backend", $"{level}; category={category}; event={eventId}; template={template}; exception={exception}; frames={string.Join(" | ", frames)}");
        }
        catch (JsonException)
        {
            Write("Backend", "Rejected malformed diagnostic event.");
        }
    }

    public static void RecordBackendOutput(string? line)
    {
        const string prefix = "KOPT-DIAGNOSTIC:";
        if (line?.StartsWith(prefix, StringComparison.Ordinal) == true)
        {
            RecordBackendDiagnostic(line[prefix.Length..]);
        }
    }

    public static void RecordFrontendDiagnostic(
        string component,
        string errorType,
        string? errorCode,
        int? httpStatus,
        IReadOnlyList<string> frames)
    {
        var safeComponent = component is "Frontend" or "API" ? component : "Frontend";
        var safeErrorType = SafeIdentifier(errorType);
        var safeErrorCode = errorCode is not null &&
            Regex.IsMatch(errorCode, "^[A-Z0-9_]{1,64}$", RegexOptions.CultureInvariant)
                ? errorCode
                : "none";
        var safeFrames = frames
            .Where(frame => Regex.IsMatch(frame, "^[A-Za-z0-9_.-]{1,64}:\\d{1,6}:\\d{1,6}$", RegexOptions.CultureInvariant))
            .Take(8);
        var status = httpStatus is >= 100 and <= 599 ? httpStatus.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";
        WriteError(safeComponent, $"Frontend error; type={safeErrorType}; code={safeErrorCode}; status={status}; frames={string.Join(" | ", safeFrames)}");
    }

    public static void WriteError(string component, string message)
    {
        string? failure = null;
        lock (Sync)
        {
            if (!_sessionStarted)
            {
                return;
            }

            if (_writer is null && !TryActivateDetailedMode(out failure))
            {
                failure ??= "Diagnostic log could not be created.";
            }
            else
            {
                Write(component, message);
                return;
            }
        }

        ReportFailureOnce(failure);
    }

    public static void Close()
    {
        lock (Sync)
        {
            CloseWriter();
            BufferedRecords.Clear();
            _bufferedCharacters = 0;
            _sessionStarted = false;
            FilePath = null;
        }
    }

    internal static bool TryInitialize(string directory, out string? failureReason)
    {
        StartSession();
        return TryActivateDetailedMode(directory, "Test", "test trigger", out failureReason);
    }

    private static bool TryActivateDetailedMode(out string? failureReason)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            failureReason = "Local diagnostic storage is unavailable.";
            return false;
        }

        return TryActivateDetailedMode(Path.Combine(localAppData, "KOpt", "logs"), "Host", "Diagnostic error detected.", out failureReason);
    }

    internal static bool TryActivateDetailedMode(
        string directory,
        string component,
        string trigger,
        out string? failureReason)
    {
        lock (Sync)
        {
            if (_writer is not null)
            {
                failureReason = null;
                return true;
            }

            try
            {
                Directory.CreateDirectory(directory);
                FilePath = Path.Combine(
                    directory,
                    $"kopt-debug-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
                _writer = new StreamWriter(
                    new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                {
                    AutoFlush = true,
                };
                foreach (var record in BufferedRecords)
                {
                    _writer.WriteLine(record);
                }

                BufferedRecords.Clear();
                _bufferedCharacters = 0;
                _writer.WriteLine(FormatRecord(component, trigger));
                failureReason = null;
                return true;
            }
            catch (Exception ex) when (
                ex is IOException or
                UnauthorizedAccessException or
                ArgumentException or
                NotSupportedException or
                System.Security.SecurityException)
            {
                CloseWriter();
                FilePath = null;
                failureReason = ex.GetType().Name;
                return false;
            }
        }
    }

    private static string[] ReadSafeFrames(JsonElement root)
    {
        if (!root.TryGetProperty("frames", out var framesElement) || framesElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return framesElement.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)
            .Where(frame => Regex.IsMatch(frame, "^[A-Za-z0-9_.$+<>]+\\.[A-Za-z0-9_.$+<>]+$", RegexOptions.CultureInvariant))
            .Take(12)
            .ToArray();
    }

    private static string TryGetMessageTemplate(JsonElement root)
    {
        if (!root.TryGetProperty("messageTemplate", out var element) ||
            element.ValueKind != JsonValueKind.String)
        {
            return "none";
        }

        var template = element.GetString();
        if (string.IsNullOrEmpty(template) || template.Length > 512)
        {
            return "none";
        }

        var safeTemplate = Regex.Replace(template, "[^\\p{L}\\p{N} _.,:;(){}<>/'-]", "_", RegexOptions.CultureInvariant);
        return safeTemplate.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
    }

    private static bool TryGetString(JsonElement root, string property, out string value)
    {
        value = string.Empty;
        return root.TryGetProperty(property, out var element) &&
            element.ValueKind == JsonValueKind.String &&
            (value = element.GetString() ?? string.Empty).Length <= 128;
    }

    private static string FormatRecord(string component, string message)
    {
        var safeComponent = SafeIdentifier(component);
        var safeMessage = message.Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        if (safeMessage.Length > 4_096)
        {
            safeMessage = safeMessage[..4_096] + " [truncated]";
        }

        return $"{DateTimeOffset.UtcNow:O} [{safeComponent}] {safeMessage}";
    }

    private static string SafeIdentifier(string value)
    {
        var safeValue = Regex.Replace(value, "[^A-Za-z0-9_.$+<>-]", "_", RegexOptions.CultureInvariant);
        return safeValue.Length <= 128 ? safeValue : safeValue[..128];
    }

    private static void BufferRecord(string record)
    {
        BufferedRecords.Enqueue(record);
        _bufferedCharacters += record.Length;
        while (BufferedRecords.Count > MaximumBufferedRecords || _bufferedCharacters > MaximumBufferedCharacters)
        {
            _bufferedCharacters -= BufferedRecords.Dequeue().Length;
        }
    }

    private static void CloseWriter()
    {
        try
        {
            _writer?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            ReportFailureOnce(ex.GetType().Name);
        }

        _writer = null;
    }

    private static void ReportFailureOnce(string failure)
    {
        lock (Sync)
        {
            if (_failureReported)
            {
                return;
            }

            _failureReported = true;
        }

        LoggingFailed?.Invoke(failure);
    }
}
