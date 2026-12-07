using FluentValidation;

namespace ST.Application.Features.ControlPlane.Tenants.Validators;

internal static class CustomerReferenceRule
{
    public static IRuleBuilderOptions<T, string?> CustomerReference<T>(this IRuleBuilder<T, string?> rule)
    {
        return rule
            .MaximumLength(64).WithMessage("Customer Reference must not exceed 64 characters.")
            .Matches(@"^\s*([A-Za-z0-9]+(-[A-Za-z0-9]+)*)?\s*$")
            .WithMessage("Customer Reference can contain only letters, numbers and single hyphens.");
    }
}
