namespace ST.UI.Blazor.Components.Layout;

/// <summary>
/// What the page error boundary shows: a title, advice, whether retrying can help (Try Again) or the user only
/// acknowledges it (OK), and whether to show a support reference.
/// </summary>
internal sealed record PageErrorMessage(string Title, string Advice, bool CanRetry, bool NeedsSupport);
