using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Common.Enums;

namespace ST.UI.Blazor.Features.IAM.Users.Contracts.Implementations;

internal static class SessionFailures
{
    /// <summary>
    /// True when the API could not be reached or failed, which says nothing about the session. Only an answer that
    /// rejects the session may sign the user out; the API still authorizes every request meanwhile.
    /// </summary>
    public static bool IsServiceFailure(this AppError? error)
    {
        return error?.Type is ErrorType.DependencyUnavailable or ErrorType.Unexpected;
    }
}
