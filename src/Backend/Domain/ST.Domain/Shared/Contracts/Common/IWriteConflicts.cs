namespace ST.Domain.Shared.Contracts.Common;

/// <summary>
/// Recognises a save that lost a race to a concurrent writer: refused by a unique index or by a row-version check.
/// A handler can then answer Conflict instead of failing. Persistence provides the provider-specific rules.
/// </summary>
public interface IWriteConflicts
{
    /// <summary>True when the exception is a row-version conflict or a unique-index violation.</summary>
    bool IsConflict(Exception exception);
}
