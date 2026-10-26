using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class WebViewMessageValidatorTests
{
    [Theory]
    [InlineData("https://appassets.kopt.local/")]
    [InlineData("https://APPASSETS.KOPT.LOCAL/index.html")]
    [InlineData("https://appassets.kopt.local/assets/page.html?section=legal#terms")]
    public void IsTrustedSource_AcceptsTheConfiguredHttpsOrigin(string source)
    {
        Assert.True(WebViewMessageValidator.IsTrustedSource(source));
    }

    [Theory]
    [InlineData("http://appassets.kopt.local/")]
    [InlineData("https://appassets.kopt.local:444/")]
    [InlineData("https://appassets.kopt.local.evil.example/")]
    [InlineData("https://evil.example/appassets.kopt.local/")]
    [InlineData("https://user@appassets.kopt.local/")]
    [InlineData("https://appassets.kopt.local@evil.example/")]
    [InlineData("http://localhost/")]
    [InlineData("/index.html")]
    [InlineData("")]
    [InlineData(null)]
    public void IsTrustedSource_RejectsOriginsOutsideTheConfiguredHttpsOrigin(string? source)
    {
        Assert.False(WebViewMessageValidator.IsTrustedSource(source));
    }

    [Theory]
    [InlineData("""{"action":"closeApplication"}""", "CloseApplication")]
    [InlineData("""{"action":"openSystemProtection"}""", "OpenSystemProtection")]
    public void TryParseAction_AcceptsAllowlistedActions(string json, string expectedAction)
    {
        var accepted = WebViewMessageValidator.TryParseAction(
            json,
            out var action,
            out var rejection);

        Assert.True(accepted);
        Assert.Equal(expectedAction, action.ToString());
        Assert.Equal(WebViewMessageRejection.None, rejection);
    }

    [Fact]
    public void TryParseGameExecutablePickerRequest_AcceptsAValidRequestId()
    {
        const string requestId = "469c6e85-2aaf-4a21-9b2d-9add403ac121";

        var accepted = WebViewMessageValidator.TryParseGameExecutablePickerRequest(
            $$"""{"action":"selectGameExecutable","requestId":"{{requestId}}"}""",
            out var request,
            out var rejection);

        Assert.True(accepted);
        Assert.Equal(requestId, request?.RequestId);
        Assert.Equal(WebViewMessageRejection.None, rejection);
    }

    [Theory]
    [InlineData("""{"action":"selectGameExecutable","requestId":"invalid"}""")]
    [InlineData("""{"action":"selectGameExecutable","requestId":"469c6e85-2aaf-4a21-9b2d-9add403ac121","path":"C:\\evil.exe"}""")]
    [InlineData("""{"action":"selectGameExecutable","requestId":"469c6e85-2aaf-4a21-9b2d-9add403ac121","requestId":"469c6e85-2aaf-4a21-9b2d-9add403ac121"}""")]
    public void TryParseGameExecutablePickerRequest_RejectsInvalidOrExpandedRequests(string json)
    {
        var accepted = WebViewMessageValidator.TryParseGameExecutablePickerRequest(json, out _, out var rejection);

        Assert.False(accepted);
        Assert.Equal(WebViewMessageRejection.InvalidSchema, rejection);
    }

    [Theory]
    [InlineData("{", "InvalidJson")]
    [InlineData("", "InvalidJson")]
    [InlineData("null", "InvalidSchema")]
    [InlineData("[]", "InvalidSchema")]
    [InlineData("\"closeApplication\"", "InvalidSchema")]
    public void TryParseAction_RejectsMalformedJsonAndNonObjectRoots(
        string json,
        string expectedRejection)
    {
        var accepted = WebViewMessageValidator.TryParseAction(json, out _, out var rejection);

        Assert.False(accepted);
        Assert.Equal(expectedRejection, rejection.ToString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"action":null}""")]
    [InlineData("""{"action":42}""")]
    [InlineData("""{"action":true}""")]
    [InlineData("""{"action":"closeApplication","unexpected":true}""")]
    [InlineData("""{"action":"closeApplication","action":"closeApplication"}""")]
    public void TryParseAction_RejectsUnexpectedSchema(string json)
    {
        AssertRejected(json, WebViewMessageRejection.InvalidSchema);
    }

    [Theory]
    [InlineData("""{"action":"shutdownBackend"}""")]
    [InlineData("""{"action":"closeapplication"}""")]
    public void TryParseAction_RejectsUnknownActions(string json)
    {
        AssertRejected(json, WebViewMessageRejection.UnknownAction);
    }

    [Fact]
    public void TryParseAction_RejectsMessagesOverTheSizeLimit()
    {
        var json = "{\"action\":\"closeApplication\",\"padding\":\"" +
                   new string('x', WebViewMessageValidator.MaximumMessageLength) +
                   "\"}";

        AssertRejected(json, WebViewMessageRejection.Oversized);
    }

    [Fact]
    public void TryParseDiagnostic_AcceptsTechnicalMetadataWithoutErrorMessages()
    {
        const string json = """
            {"action":"reportDiagnosticError","component":"Frontend","errorType":"TypeError","errorCode":"none","httpStatus":0,"frames":["script.js:42:3"]}
            """;

        var accepted = WebViewMessageValidator.TryParseDiagnostic(json, out var diagnostic, out var rejection);

        Assert.True(accepted);
        Assert.Equal(WebViewMessageRejection.None, rejection);
        Assert.NotNull(diagnostic);
        Assert.Equal("Frontend", diagnostic.Component);
        Assert.Equal("TypeError", diagnostic.ErrorType);
        Assert.Equal(["script.js:42:3"], diagnostic.Frames);
    }

    [Theory]
    [InlineData("""{"action":"reportDiagnosticError","component":"Frontend","errorType":"TypeError","errorCode":"none","httpStatus":0,"frames":[],"message":"private"}""")]
    [InlineData("""{"action":"reportDiagnosticError","component":"Frontend","errorType":"TypeError","errorCode":"none","httpStatus":0,"frames":["C:\\Users\\Private\\script.js"]}""")]
    [InlineData("""{"action":"reportDiagnosticError","component":"Backend","errorType":"TypeError","errorCode":"none","httpStatus":0,"frames":[]}""")]
    public void TryParseDiagnostic_RejectsUnapprovedOrPotentiallyPrivateData(string json)
    {
        var accepted = WebViewMessageValidator.TryParseDiagnostic(json, out _, out var rejection);

        Assert.False(accepted);
        Assert.Equal(WebViewMessageRejection.InvalidSchema, rejection);
    }

    private static void AssertRejected(string json, WebViewMessageRejection expectedRejection)
    {
        var accepted = WebViewMessageValidator.TryParseAction(json, out _, out var rejection);

        Assert.False(accepted);
        Assert.Equal(expectedRejection, rejection);
    }
}
