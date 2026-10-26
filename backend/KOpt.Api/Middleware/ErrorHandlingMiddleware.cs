using System.Net;
using System.Text.Json;
using KOpt.Api.Models;

namespace KOpt.Api.Middleware;

public class ErrorHandlingMiddleware
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;

    public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ApiException ex)
        {
            _logger.LogWarning(ex, "{Method} {Path} failed with {Code}.",
                context.Request.Method, context.Request.Path, ex.Code);
            await WriteErrorAsync(context, ex.StatusCode, ex.ToErrorResponse(), ex);
        }
        catch (BadHttpRequestException ex)
        {
            _logger.LogWarning(ex, "{Method} {Path} sent a request that could not be interpreted.",
                context.Request.Method, context.Request.Path);
            await WriteErrorAsync(
                context,
                HttpStatusCode.BadRequest,
                new ErrorResponse(
                    ErrorCodes.ValidationError,
                    "A requisição enviada não pôde ser interpretada.",
                    new { reason = ex.Message }),
                ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception processing {Method} {Path}",
                context.Request.Method, context.Request.Path);
            await WriteErrorAsync(
                context,
                HttpStatusCode.InternalServerError,
                new ErrorResponse(ErrorCodes.InternalError, "An unexpected error occurred."),
                ex);
        }
    }

    private static async Task WriteErrorAsync(
        HttpContext context,
        HttpStatusCode statusCode,
        ErrorResponse error,
        Exception exception)
    {
        if (context.Response.HasStarted)
        {
            // A resposta já começou a ser enviada: não é possível reescrever o payload.
            throw exception;
        }

        context.Response.Clear();
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(error, SerializerOptions);
    }
}

