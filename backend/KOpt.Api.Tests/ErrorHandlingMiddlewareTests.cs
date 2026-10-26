using System.Net;
using System.Text.Json;
using KOpt.Api.Middleware;
using KOpt.Api.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public class ErrorHandlingMiddlewareTests
{
    [Fact]
    public async Task ApiException_IsConvertedToStandardizedPayload()
    {
        var middleware = CreateMiddleware(_ => throw ApiException.Validation(
            "Nome de executável inválido.",
            new { field = "games", reason = "invalid_format" }));

        var context = CreateContext();
        await middleware.InvokeAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.StartsWith("application/json", context.Response.ContentType);

        var json = await ReadJsonAsync(context);
        Assert.Equal(ErrorCodes.ValidationError, json.GetProperty("code").GetString());
        Assert.Equal("games", json.GetProperty("details").GetProperty("field").GetString());
    }

    [Fact]
    public async Task ApiException_WithNotFoundStatus_IsPreserved()
    {
        var middleware = CreateMiddleware(_ => throw ApiException.NotFound("cs2.exe não está cadastrado."));

        var context = CreateContext();
        await middleware.InvokeAsync(context);

        Assert.Equal(404, context.Response.StatusCode);
        var json = await ReadJsonAsync(context);
        Assert.Equal(ErrorCodes.NotFound, json.GetProperty("code").GetString());
    }

    [Fact]
    public async Task BadHttpRequestException_IsReportedAsValidationError()
    {
        var middleware = CreateMiddleware(_ => throw new BadHttpRequestException("Corpo JSON inválido."));

        var context = CreateContext();
        await middleware.InvokeAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        var json = await ReadJsonAsync(context);
        Assert.Equal(ErrorCodes.ValidationError, json.GetProperty("code").GetString());
        Assert.StartsWith("Corpo JSON inválido.", json.GetProperty("details").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task UnexpectedException_IsReportedAsInternalError()
    {
        var middleware = CreateMiddleware(_ => throw new InvalidOperationException("boom"));

        var context = CreateContext();
        await middleware.InvokeAsync(context);

        Assert.Equal((int)HttpStatusCode.InternalServerError, context.Response.StatusCode);
        var json = await ReadJsonAsync(context);
        Assert.Equal(ErrorCodes.InternalError, json.GetProperty("code").GetString());
        Assert.Equal("An unexpected error occurred.", json.GetProperty("message").GetString());
    }

    private static ErrorHandlingMiddleware CreateMiddleware(RequestDelegate next) =>
        new(next, NullLogger<ErrorHandlingMiddleware>.Instance);

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/v1/preferences";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpContext context)
    {
        context.Response.Body.Seek(0, SeekOrigin.Begin);
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return document.RootElement.Clone();
    }
}
