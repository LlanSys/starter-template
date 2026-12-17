using ST.SharedKernel.Features.IAM.Users.Dtos;
using FluentValidation;

namespace ST.SharedKernel.Validation.Features.IAM.Users.Validators;

public sealed class InspectAccountInvitationRequestValidator : AbstractValidator<InspectAccountInvitationRequest>
{
    public InspectAccountInvitationRequestValidator()
    {
        RuleFor(request => request.UserId).NotEmpty().MaximumLength(450);
        RuleFor(request => request.Token).NotEmpty().MaximumLength(8192);
    }
}
