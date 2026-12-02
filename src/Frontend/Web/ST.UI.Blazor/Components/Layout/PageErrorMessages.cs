using Microsoft.JSInterop;

namespace ST.UI.Blazor.Components.Layout;

/// <summary>
/// Plain-language messages for errors that reach the page error boundary. They say what happened and what to do next,
/// chosen by the kind of failure, and never include exception text, types or stack traces (those go to the logs).
/// Passing failures (timeouts, lost connections) can be retried; anything else is acknowledged with OK, because
/// retrying would fail the same way, and faults that need technical attention carry a reference for the administrator.
/// </summary>
internal static class PageErrorMessages
{
    public static PageErrorMessage For(Exception exception)
    {
        return exception switch
        {
            TimeoutException or TaskCanceledException or OperationCanceledException => new(
                "This is taking longer than expected",
                "The request didn't finish in time. This can happen on a slow connection or with a large file. Try again.",
                CanRetry: true, NeedsSupport: false),
            HttpRequestException => new(
                "We couldn't reach the service",
                "Check your internet connection, then try again. If the service is restarting, wait a minute and retry.",
                CanRetry: true, NeedsSupport: false),
            JSDisconnectedException or JSException => new(
                "The connection was interrupted",
                "Your browser lost its connection to the application. Try again to reconnect.",
                CanRetry: true, NeedsSupport: false),
            UnauthorizedAccessException => new(
                "You don't have access to this",
                "Your permissions may have changed. If you need this page, ask your administrator for access.",
                CanRetry: false, NeedsSupport: false),
            _ => new(
                "Something went wrong on this page",
                "This needs attention from your administrator. Share the reference below and what you were doing. Your other work is safe.",
                CanRetry: false, NeedsSupport: true)
        };
    }
}
