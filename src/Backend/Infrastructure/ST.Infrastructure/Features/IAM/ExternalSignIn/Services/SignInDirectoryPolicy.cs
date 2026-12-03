using ST.Application.Features.IAM.ExternalSignIn.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

/// <summary>Reads the current workspace's active bindings (tenant and soft-delete filters apply).</summary>
internal sealed class SignInDirectoryPolicy(IIamUnitOfWork unitOfWork) : ISignInDirectoryPolicy
{
    public Task<bool> HasBindingAsync(string provider, CancellationToken cancellationToken)
    {
        return unitOfWork.SignInBindingRepository.AnyAsync(binding => binding.Provider == provider, cancellationToken);
    }

    public Task<bool> IsBoundAsync(string provider, string directoryKey, CancellationToken cancellationToken)
    {
        var key = SignInDirectoryKey.Normalize(directoryKey);
        return unitOfWork.SignInBindingRepository.AnyAsync(
            binding => binding.Provider == provider && binding.DirectoryKey == key, cancellationToken);
    }
}
