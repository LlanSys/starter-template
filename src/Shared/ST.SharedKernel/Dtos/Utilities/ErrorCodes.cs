using System;
using System.Collections.Generic;
using System.Text;

namespace ST.SharedKernel.Dtos.Utilities;

public static class ErrorCodes
{
    public const string Validation = "VALIDATION_ERROR";
    public const string Unauthorized = "UNAUTHORIZED";
    public const string Forbidden = "FORBIDDEN";
    public const string BusinessRule = "BUSINESS_RULE";
    public const string DependencyUnavailable = "DEPENDENCY_UNAVAILABLE";
    public const string Unexpected = "UNEXPECTED_ERROR";
    public const string NotFound = "NOT_FOUND";
    /// <summary>The request lost a race: another change to the same record or a unique value was saved first.</summary>
    public const string Conflict = "CONFLICT";
    /// <summary>The approver is one of the people who prepared or earlier approved the same item (maker-checker).</summary>
    public const string ApprovalNotIndependent = "APPROVAL_NOT_INDEPENDENT";
    /// <summary>The approver is not an active person who can sign off (see <c>IActiveHumanAccount</c>).</summary>
    public const string ApproverNotEligible = "APPROVER_NOT_ELIGIBLE";
}
