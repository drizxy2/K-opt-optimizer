using System.Text.Json;
using System.Text.RegularExpressions;

namespace KOpt.Desktop;

internal enum WebViewHostAction
{
    CloseApplication,
    OpenSystemProtection,
}

internal enum WebViewMessageRejection
{
    None,
    InvalidSource,
    Oversized,
    InvalidJson,
    InvalidSchema,
    UnknownAction,
}

internal sealed record FrontendDiagnosticMessage(
    string Component,
    string ErrorType,
    string? ErrorCode,
    int? HttpStatus,
    IReadOnlyList<string> Frames);

internal sealed record GameExecutablePickerRequest(string RequestId);

internal static class WebViewMessageValidator
{
    internal const string TrustedVirtualHostName = "appassets.kopt.local";
    internal const int MaximumMessageLength = 4096;
    internal static readonly Uri AppOrigin = new($"https://{TrustedVirtualHostName}/");

    internal static bool IsTrustedSource(string? source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, TrustedVirtualHostName, StringComparison.OrdinalIgnoreCase) &&
        uri.Port == 443 &&
        string.IsNullOrEmpty(uri.UserInfo);

    internal static bool TryParseGameExecutablePickerRequest(
        string? json,
        out GameExecutablePickerRequest? request,
        out WebViewMessageRejection rejection)
    {
        request = null;
        rejection = WebViewMessageRejection.None;
        if (json is null || json.Length > MaximumMessageLength)
        {
            rejection = json is null ? WebViewMessageRejection.InvalidJson : WebViewMessageRejection.Oversized;
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            rejection = WebViewMessageRejection.InvalidJson;
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                rejection = WebViewMessageRejection.InvalidSchema;
                return false;
            }

            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!properties.TryAdd(property.Name, property.Value))
                {
                    rejection = WebViewMessageRejection.InvalidSchema;
                    return false;
                }
            }

            if (properties.Count != 2 ||
                !properties.TryGetValue("action", out var action) ||
                action.ValueKind != JsonValueKind.String ||
                action.GetString() != "selectGameExecutable" ||
                !properties.TryGetValue("requestId", out var requestId) ||
                requestId.ValueKind != JsonValueKind.String ||
                !Guid.TryParseExact(requestId.GetString(), "D", out var parsedRequestId))
            {
                rejection = WebViewMessageRejection.InvalidSchema;
                return false;
            }

            request = new GameExecutablePickerRequest(parsedRequestId.ToString("D"));
            return true;
        }
    }

    internal static bool TryParseAction(
        string? json,
        out WebViewHostAction action,
        out WebViewMessageRejection rejection)
    {
        action = default;
        rejection = WebViewMessageRejection.None;

        if (json is null)
        {
            rejection = WebViewMessageRejection.InvalidJson;
            return false;
        }

        if (json.Length > MaximumMessageLength)
        {
            rejection = WebViewMessageRejection.Oversized;
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            rejection = WebViewMessageRejection.InvalidJson;
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                rejection = WebViewMessageRejection.InvalidSchema;
                return false;
            }

            JsonElement actionValue = default;
            var hasAction = false;
            foreach (var property in root.EnumerateObject())
            {
                if (!string.Equals(property.Name, "action", StringComparison.Ordinal) || hasAction)
                {
                    rejection = WebViewMessageRejection.InvalidSchema;
                    return false;
                }

                actionValue = property.Value;
                hasAction = true;
            }

            if (!hasAction || actionValue.ValueKind != JsonValueKind.String)
            {
                rejection = WebViewMessageRejection.InvalidSchema;
                return false;
            }

            var actionName = actionValue.GetString();
            if (string.Equals(actionName, "closeApplication", StringComparison.Ordinal))
            {
                action = WebViewHostAction.CloseApplication;
                return true;
            }
            if (!string.Equals(actionName, "openSystemProtection", StringComparison.Ordinal))
            {
                rejection = WebViewMessageRejection.UnknownAction;
                return false;
            }

            action = WebViewHostAction.OpenSystemProtection;
            return true;
        }
    }

    internal static bool TryParseDiagnostic(
        string? json,
        out FrontendDiagnosticMessage? diagnostic,
        out WebViewMessageRejection rejection)
    {
        diagnostic = null;
        rejection = WebViewMessageRejection.None;
        if (json is null || json.Length > MaximumMessageLength)
        {
            rejection = json is null ? WebViewMessageRejection.InvalidJson : WebViewMessageRejection.Oversized;
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            rejection = WebViewMessageRejection.InvalidJson;
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                rejection = WebViewMessageRejection.InvalidSchema;
                return false;
            }

            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!properties.TryAdd(property.Name, property.Value))
                {
                    rejection = WebViewMessageRejection.InvalidSchema;
                    return false;
                }
            }

            if (properties.Count != 6 ||
                !TryGetString(properties, "action", out var action) ||
                action != "reportDiagnosticError" ||
                !TryGetString(properties, "component", out var component) ||
                component is not ("Frontend" or "API") ||
                !TryGetString(properties, "errorType", out var errorType) ||
                errorType is not (
                    "Error" or "TypeError" or "ReferenceError" or "SyntaxError" or "RangeError" or
                    "URIError" or "EvalError" or "KoptApiError" or "DOMException" or "AbortError") ||
                !TryGetString(properties, "errorCode", out var errorCode) ||
                (errorCode != "none" && !Regex.IsMatch(errorCode, "^[A-Z0-9_]{1,64}$", RegexOptions.CultureInvariant)) ||
                !properties.TryGetValue("httpStatus", out var statusElement) ||
                statusElement.ValueKind != JsonValueKind.Number ||
                !statusElement.TryGetInt32(out var httpStatus) ||
                httpStatus is not (0 or >= 100 and <= 599) ||
                !properties.TryGetValue("frames", out var framesElement) ||
                framesElement.ValueKind != JsonValueKind.Array ||
                framesElement.GetArrayLength() > 8)
            {
                rejection = WebViewMessageRejection.InvalidSchema;
                return false;
            }

            var frames = new List<string>();
            foreach (var frame in framesElement.EnumerateArray())
            {
                if (frame.ValueKind != JsonValueKind.String)
                {
                    rejection = WebViewMessageRejection.InvalidSchema;
                    return false;
                }

                var value = frame.GetString() ?? string.Empty;
                if (!Regex.IsMatch(value, "^[A-Za-z0-9_.-]{1,64}:\\d{1,6}:\\d{1,6}$", RegexOptions.CultureInvariant))
                {
                    rejection = WebViewMessageRejection.InvalidSchema;
                    return false;
                }
                frames.Add(value);
            }

            diagnostic = new FrontendDiagnosticMessage(
                component,
                errorType,
                errorCode == "none" ? null : errorCode,
                httpStatus == 0 ? null : httpStatus,
                frames);
            return true;
        }
    }

    private static bool TryGetString(
        IReadOnlyDictionary<string, JsonElement> properties,
        string name,
        out string value)
    {
        value = string.Empty;
        return properties.TryGetValue(name, out var element) &&
            element.ValueKind == JsonValueKind.String &&
            (value = element.GetString() ?? string.Empty).Length <= 128;
    }
}
