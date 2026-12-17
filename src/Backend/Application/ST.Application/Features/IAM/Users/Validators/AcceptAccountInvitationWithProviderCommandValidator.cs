using FluentValidation;
using ST.Application.Features.IAM.Users.Commands;

namespace ST.Application.Features.IAM.Users.Validators;

public sealed class AcceptAccountInvitationWithProviderCommandValidator : AbstractValidator<AcceptAccountInvitationWithProviderCommand>
{
    public AcceptAccountInvitationWithProviderCommandValidator()
    {
        RuleFor(command => command.UserId).NotEmpty().MaximumLength(450);
        RuleFor(command => command.Token).NotEmpty().MaximumLength(2048);
        RuleFor(command => command.Provider).NotEmpty().MaximumLength(32);
        RuleFor(command => command.ProviderKey).NotEmpty().MaximumLength(450);
    }
}
