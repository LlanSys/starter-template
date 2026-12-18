using ST.Application.Exceptions;
using ST.Domain.Exceptions;
using ST.Domain.Shared.Exceptions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ST.SharedKernel.Dtos.Utilities;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using System.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.ComponentModel.DataAnnotations;
using System.Net;
using DataAnnotationsValidationException = System.ComponentModel.DataAnnotations.ValidationException;
using FluentValidationValidationException = FluentValidation.ValidationException;

namespace ST.Api.Middleware;

internal sealed partial class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var status = (int)HttpStatusCode.InternalServerError;
        var title = "Internal Server Error";
        var detail = "An internal server error occurred. Please contact support if the problem persists.";

        var problemDetails = new ProblemDetails
        {
            Instance = httpContext.Request.Path,
        };

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return true;
        }

        switch (exception)
        {
            case AuthenticationException:
                status = (int)HttpStatusCode.Unauthorized;
                title = "Authentication Failed";
                detail = "We could not sign you in. Please check your account status or contact support.";
                break;

            case TenantNotResolvedException:
                status = (int)HttpStatusCode.NotFound;
                title = "Workspace Unavailable";
                detail = "This workspace is unavailable.";
                break;

            case UnauthorizedAccessException:
                status = (int)HttpStatusCode.Forbidden;
                title = "Forbidden";
                detail = "You are not authorized to perform this action.";
                break;

            case SecurityException:
                status = (int)HttpStatusCode.Forbidden;
                title = "Security Check Failed";
                detail = "A security check prevented this action. Please contact support if this seems wrong.";
                break;

            case CryptographicException:
                status = (int)HttpStatusCode.ServiceUnavailable;
                title = "Security Service Unavailable";
                detail = "A security service is temporarily unavailable. Please try again.";
                break;

            case ServiceUnavailableException:
                status = (int)HttpStatusCode.ServiceUnavailable;
                title = "Service Unavailable";
                detail = "The requested operation could not be completed.";
                break;

            case ResourceNotFoundException:
            case KeyNotFoundException:
                status = (int)HttpStatusCode.NotFound;
                title = "Resource Not Found";
                detail = "The requested operation could not be completed.";
                break;

            case DataAnnotationsValidationException validationException:
                status = (int)HttpStatusCode.UnprocessableEntity;
                title = "Validation Error";
                detail = "One or more validation errors occurred.";

                var errors = new Dictionary<string, string[]>();
                foreach (var memberName in validationException.ValidationResult?.MemberNames ?? [])
                {
                    errors[memberName] = [validationException.ValidationResult?.ErrorMessage ?? "Validation error"];
                }

                problemDetails.Extensions["errors"] = errors;
                break;

            case FluentValidationValidationException fluentEx:
                status = (int)HttpStatusCode.BadRequest;
                title = "Validation Error";
                detail = "One or more validation errors occurred.";

                var validationErrors = fluentEx.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(e => e.ErrorMessage).ToArray());

                problemDetails.Extensions["errors"] = validationErrors;
                break;

            case CreatingDuplicateException:
                status = StatusCodes.Status409Conflict;
                title = "Conflict";
                detail = "A resource with the same identifier already exists.";
                break;

            case DbUpdateConcurrencyException:
                status = StatusCodes.Status409Conflict;
                title = "Conflict";
                detail = "Someone else changed this record while you were saving it. Reload and try again.";
                break;

            case DomainException:
            case ArgumentException:
            case FormatException:
                status = (int)HttpStatusCode.BadRequest;
                title = "Bad Request";
                detail = "The requested operation could not be completed.";
                break;

            case CustomException customException:
                status = (int)customException.StatusCode;
                title = customException.StatusCode.ToString();
                detail = "The requested operation could not be completed.";

                if (customException.ErrorMessages is { Count: > 0 })
                {
                    problemDetails.Extensions["errors"] = customException.ErrorMessages;
                }
                break;

            case TimeoutException:
            case OperationCanceledException:
                status = (int)HttpStatusCode.GatewayTimeout;
                title = "Gateway Timeout";
                detail = "The request timed out while waiting for a downstream service. Please try again.";
                break;

            case HttpRequestException:
                status = (int)HttpStatusCode.ServiceUnavailable;
                title = "Service Unavailable";
                detail = "A downstream service is temporarily unavailable. Please try again.";
                break;

            default:
                status = (int)HttpStatusCode.InternalServerError;
                title = "Internal Server Error";
                detail = "An internal server error occurred. Please contact support if the problem persists.";
                break;

        }

        problemDetails.Status = status;
        problemDetails.Title = title;
        problemDetails.Detail = detail;
        problemDetails.Type = $"https://httpstatuses.com/{status}";
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;
        problemDetails.Extensions["code"] = CodeFor(status);

        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogServerError(logger, httpContext.TraceIdentifier, exception);
        }

        httpContext.Response.StatusCode = problemDetails.Status.Value;

        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>The machine-readable code a client reads from the problem body, from the response status.</summary>
    internal static string CodeFor(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthorized,
        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
        StatusCodes.Status409Conflict => ErrorCodes.Conflict,
        StatusCodes.Status400BadRequest or StatusCodes.Status422UnprocessableEntity => ErrorCodes.Validation,
        StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout => ErrorCodes.DependencyUnavailable,
        _ => ErrorCodes.Unexpected
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "Request failed with trace identifier {TraceId}")]
    private static partial void LogServerError(ILogger logger, string traceId, Exception exception);

}
