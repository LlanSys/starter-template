using FluentValidation;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.SharedKernel.Features.IAM.ExternalSignIn;

namespace ST.Application.Features.IAM.ExternalSignIn.Validators;

public sealed class RequestSignInBindingCommandValidator : AbstractValidator<RequestSignInBindingCommand>
{
    public RequestSignInBindingCommandValidator()
    {
        RuleFor(command => command.Provider).Must(ExternalSignInProviders.IsKnown).WithMessage("Choose Microsoft or Google.");
    }
}
