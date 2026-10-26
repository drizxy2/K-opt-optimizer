using System.Net;

namespace KOpt.Api.Models;

/// <summary>
/// Erro de domínio tipado. O <c>ErrorHandlingMiddleware</c> converte a exceção no
/// payload padronizado <see cref="ErrorResponse"/> e no status HTTP correspondente,
/// em vez de responder 500 INTERNAL_ERROR para falhas esperadas.
/// </summary>
public class ApiException : Exception
{
    public ApiException(
        HttpStatusCode statusCode,
        string code,
        string message,
        object? details = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        Code = code;
        Details = details;
    }

    public HttpStatusCode StatusCode { get; }

    public string Code { get; }

    public object? Details { get; }

    public ErrorResponse ToErrorResponse() => new(Code, Message, Details);

    public static ApiException Validation(string message, object? details = null) =>
        new(HttpStatusCode.BadRequest, ErrorCodes.ValidationError, message, details);

    public static ApiException NotFound(string message, object? details = null) =>
        new(HttpStatusCode.NotFound, ErrorCodes.NotFound, message, details);

    public static ApiException AlreadyExists(string message, object? details = null) =>
        new(HttpStatusCode.Conflict, ErrorCodes.AlreadyExists, message, details);

    public static ApiException PersistenceFailure(string message, object? details = null) =>
        new(HttpStatusCode.InternalServerError, ErrorCodes.PreferencesWriteFailed, message, details);

    public static ApiException StorageUnavailable(string message, object? details = null) =>
        new(HttpStatusCode.ServiceUnavailable, ErrorCodes.PreferencesUnavailable, message, details);
}

public static class ErrorCodes
{
    public const string ValidationError = "VALIDATION_ERROR";
    public const string NotFound = "NOT_FOUND";
    public const string AlreadyExists = "ALREADY_EXISTS";
    public const string PreferencesWriteFailed = "PREFERENCES_WRITE_FAILED";
    public const string PreferencesUnavailable = "PREFERENCES_UNAVAILABLE";
    public const string InternalError = "INTERNAL_ERROR";
}
