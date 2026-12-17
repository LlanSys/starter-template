
using ST.SharedKernel.Dtos.Utilities;
using ST.SharedKernel.Features.Shared.Common.Enums;

using System;
using System.Collections.Generic;
using System.Text;

namespace ST.SharedKernel.Dtos.Common;

public sealed record AppError(ErrorType Type, string Code, string Message, IReadOnlyDictionary<string, string[]>? ValidationErrors = null)
{
    public static AppError Validation(IReadOnlyDictionary<string, string[]> validationErrors)
    {
        ArgumentNullException.ThrowIfNull(validationErrors);

        return new AppError(
            ErrorType.Validation,
            ErrorCodes.Validation,
            "One or more validation failures have occurred.",
            validationErrors);
    }

    public static AppError Unexpected()
    {
        return new(
            ErrorType.Unexpected,
            ErrorCodes.Unexpected,
            "An unexpected error occurred.");
    }

    public static AppError NotFound(string message)
    {
        return new(
            ErrorType.NotFound,
            ErrorCodes.NotFound,
            message);
    }

    /// <summary>The save lost a race to another writer (HTTP 409, code <see cref="ErrorCodes.Conflict"/>).</summary>
    public static AppError Conflict(string message)
    {
        return new(
            ErrorType.Conflict,
            ErrorCodes.Conflict,
            message);
    }

    public static AppError Unauthorized(string message)
    {
        return new(
            ErrorType.Unauthorized,
            ErrorCodes.Unauthorized,
            message);
    }

    public static AppError Forbidden(string message)
    {
        return new(
            ErrorType.Forbidden,
            ErrorCodes.Forbidden,
            message);
    }

    public static AppError BusinessRule(string message)
    {
        return new(
            ErrorType.BusinessRule,
            ErrorCodes.BusinessRule,
            message);
    }

    public static AppError DependencyUnavailable(string message)
    {
        return new(
            ErrorType.DependencyUnavailable,
            ErrorCodes.DependencyUnavailable,
            message);
    }
}
