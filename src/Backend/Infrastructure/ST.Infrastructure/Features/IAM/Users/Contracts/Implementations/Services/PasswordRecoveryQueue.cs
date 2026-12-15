using System.Threading.Channels;

namespace ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

/// <summary>
/// Holds password recovery requests until <see cref="PasswordRecoveryWorker"/> delivers them. It is kept in memory, not
/// in the IAM outbox or a Quartz job: both are optional and drop work when switched off, and both would store typed
/// emails of people who have no account. A restart loses waiting requests; the person can ask again.
/// </summary>
internal sealed class PasswordRecoveryQueue
{
    internal const int Capacity = 1000;

    // Wait mode makes TryWrite return false when the queue is full, instead of discarding silently.
    private readonly Channel<PasswordRecoveryItem> _items = Channel.CreateBounded<PasswordRecoveryItem>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

    public bool TryAdd(PasswordRecoveryItem item)
    {
        return _items.Writer.TryWrite(item);
    }

    public IAsyncEnumerable<PasswordRecoveryItem> ReadAllAsync(CancellationToken cancellationToken)
    {
        return _items.Reader.ReadAllAsync(cancellationToken);
    }
}
