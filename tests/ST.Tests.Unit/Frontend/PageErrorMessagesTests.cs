using ST.UI.Blazor.Components.Layout;
using Microsoft.JSInterop;

namespace ST.Tests.Unit.Frontend;

/// <summary>
/// The page error boundary shows a message chosen by the kind of failure, and never the exception's own text. Passing
/// failures offer Try Again; anything retrying cannot fix is acknowledged with OK, and real faults carry a reference.
/// </summary>
public sealed class PageErrorMessagesTests
{
    public static TheoryData<Exception, string, bool, bool> Failures => new()
    {
        { new TimeoutException("Did not receive any data in the allotted time."), "This is taking longer than expected", true, false },
        { new TaskCanceledException("The operation was canceled."), "This is taking longer than expected", true, false },
        { new HttpRequestException("Connection refused (api:8080)"), "We couldn't reach the service", true, false },
        { new JSDisconnectedException("JavaScript interop calls cannot be issued at this time."), "The connection was interrupted", true, false },
        { new UnauthorizedAccessException("Access to the path '/app/x' is denied."), "You don't have access to this", false, false },
        { new InvalidOperationException("Sequence contains no elements"), "Something went wrong on this page", false, true }
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void EachKindOfFailureGetsARelevantMessageAndTheRightAction(Exception exception, string title, bool canRetry, bool needsSupport)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var message = PageErrorMessages.For(exception);

        Assert.Equal(title, message.Title);
        Assert.Equal(canRetry, message.CanRetry);
        Assert.Equal(needsSupport, message.NeedsSupport);
        Assert.DoesNotContain(exception.Message, message.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain(exception.GetType().Name, $"{message.Title} {message.Advice}", StringComparison.Ordinal);
    }
}
