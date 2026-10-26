using System.Diagnostics;
using System.Text.Json;

namespace KOpt.Api.Diagnostics;

internal sealed class KOptDiagnosticLoggerProvider : ILoggerProvider
{
    private const string Prefix = "KOPT-DIAGNOSTIC:";
    private static readonly object OutputLock = new();
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public ILogger CreateLogger(string categoryName) => new KOptDiagnosticLogger(categoryName);

    public void Dispose()
    {
    }

    private sealed class KOptDiagnosticLogger(string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel >= LogLevel.Warning &&
            categoryName.StartsWith("KOpt.Api", StringComparison.Ordinal);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var eventRecord = new DiagnosticEvent(
                logLevel.ToString(),
                categoryName,
                eventId.Id,
                GetMessageTemplate(state),
                exception?.GetType().FullName,
                GetKOptFrames(exception));
            var json = JsonSerializer.Serialize(eventRecord, SerializerOptions);
            lock (OutputLock)
            {
                Console.Out.WriteLine(Prefix + json);
            }
        }

        private static string[] GetKOptFrames(Exception? exception) =>
            exception is null
                ? []
                : new StackTrace(exception, false)
                    .GetFrames()?
                    .Select(frame => frame.GetMethod())
                    .Where(method => method?.DeclaringType?.FullName?.StartsWith("KOpt.Api", StringComparison.Ordinal) == true)
                    .Take(12)
                    .Select(method => $"{method!.DeclaringType!.FullName}.{method.Name}")
                    .ToArray() ?? [];

        private static string? GetMessageTemplate<TState>(TState state)
        {
            if (state is not IEnumerable<KeyValuePair<string, object?>> values)
            {
                return null;
            }

            var template = values.FirstOrDefault(value => value.Key == "{OriginalFormat}").Value as string;
            return template is not null && template.Length <= 512 ? template : null;
        }
    }

    private sealed record DiagnosticEvent(
        string Level,
        string Category,
        int EventId,
        string? MessageTemplate,
        string? ExceptionType,
        string[] Frames);
}
