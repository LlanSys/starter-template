namespace ST.Application.Features.IAM.ExternalSignIn.Contracts.Interfaces;

/// <summary>Answers whether the current workspace may be entered through a provider's directory or domain.</summary>
public interface ISignInDirectoryPolicy
{
    Task<bool> HasBindingAsync(string provider, CancellationToken cancellationToken);

    Task<bool> IsBoundAsync(string provider, string directoryKey, CancellationToken cancellationToken);
}
