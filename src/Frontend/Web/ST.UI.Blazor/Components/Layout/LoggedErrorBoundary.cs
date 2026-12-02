using System.Security.Cryptography;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace ST.UI.Blazor.Components.Layout;

/// <summary>
/// An ErrorBoundary that logs each error with a short reference (for example 7F3K-92QD). The user sees only the
/// reference; an administrator finds the full exception in the logs by searching for it.
/// </summary>
public sealed partial class LoggedErrorBoundary : ErrorBoundary
{
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    [Inject]
    private ILogger<LoggedErrorBoundary> Logger { get; set; } = default!;

    public string? Reference
    {
        get; private set;
    }

    protected override Task OnErrorAsync(Exception exception)
    {
        Reference = NewReference();
        LogPageError(Logger, Reference, exception);
        return Task.CompletedTask;
    }

    private static string NewReference()
    {
        var characters = RandomNumberGenerator.GetItems<char>(Alphabet, 8);
        return $"{new string(characters, 0, 4)}-{new string(characters, 4, 4)}";
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Page error {Reference} was shown to the user.")]
    private static partial void LogPageError(ILogger logger, string reference, Exception exception);
}
