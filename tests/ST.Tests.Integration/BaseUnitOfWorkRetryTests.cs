using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using NSubstitute;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Common;

namespace ST.Tests.Integration;

/// <summary>
/// The retry path of <see cref="BaseUnitOfWork{TContext}"/>: a failed attempt gives its connection back before waiting,
/// forgets what it collected, keeps its own error when the rollback fails too, and stops waiting when cancelled.
/// </summary>
public sealed class BaseUnitOfWorkRetryTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ManualTimeProvider _time = new();
    private readonly RecordingLogger _logger = new();
    private readonly ThrowingRollback _rollback = new();
    private ProbeContext _context = null!;
    private ProbeUnitOfWork _unit = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ProbeContext>().UseSqlite(_connection).AddInterceptors(_rollback).Options;
        _context = new ProbeContext(options);
        await _context.Database.EnsureCreatedAsync();
        _unit = new ProbeUnitOfWork(_context, _logger, _time);
    }

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task A_successful_attempt_commits_once()
    {
        var calls = 0;

        var result = await _unit.ExecuteInTransactionWithRetryAsync(() =>
        {
            calls++;
            _context.Probes.Add(new Probe { Name = "kept" });
            return Task.FromResult("done");
        });

        Assert.Equal("done", result);
        Assert.Equal(1, calls);
        Assert.Equal(["kept"], await _context.Probes.AsNoTracking().Select(probe => probe.Name).ToListAsync());
    }

    [Fact]
    public async Task A_failed_attempt_releases_its_transaction_before_the_back_off_delay()
    {
        var attempts = 0;
        var task = _unit.ExecuteInTransactionWithRetryAsync(() =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new DbUpdateConcurrencyException("lost the race");
            }

            return Task.FromResult(attempts);
        });

        await _time.WaitForTimerAsync();

        Assert.Null(_context.Database.CurrentTransaction);
        Assert.False(task.IsCompleted);

        _time.FireTimer();
        Assert.Equal(2, await task);
    }

    [Fact]
    public async Task Cancelling_during_the_delay_stops_retrying()
    {
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;
        var task = _unit.ExecuteInTransactionWithRetryAsync<int>(
            () =>
            {
                attempts++;
                throw new DbUpdateConcurrencyException("lost the race");
            },
            cancellationToken: cancellation.Token);

        await _time.WaitForTimerAsync();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task A_cancelled_token_starts_nothing()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _unit.ExecuteInTransactionWithRetryAsync(
            () =>
            {
                calls++;
                return Task.FromResult(0);
            },
            cancellationToken: cancellation.Token));

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task A_discarded_attempt_forgets_what_it_tracked_and_collected()
    {
        var attempts = 0;
        IReadOnlyList<IDomainEvent>? seenByRetry = null;
        var tracked = -1;
        var task = _unit.ExecuteInTransactionWithRetryAsync(() =>
        {
            attempts++;

            if (attempts == 1)
            {
                _context.Probes.Add(new Probe { Name = "discarded" });
                _context.Collect(new ProbeEvent());
                throw new DbUpdateConcurrencyException("lost the race");
            }

            seenByRetry = _context.GetCollectedDomainEvents();
            tracked = _context.ChangeTracker.Entries().Count();
            return Task.FromResult(attempts);
        });

        await _time.WaitForTimerAsync();
        _time.FireTimer();
        await task;

        Assert.Empty(seenByRetry!);
        Assert.Equal(0, tracked);
        Assert.Empty(await _context.Probes.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_rollback_that_fails_too_keeps_the_original_error_and_is_logged()
    {
        _rollback.Fail = true;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _unit.ExecuteInTransactionWithRetryAsync<int>(
            () => throw new InvalidOperationException("the real problem")));

        Assert.Equal("the real problem", error.Message);
        Assert.Contains(_logger.Entries, entry => entry.Exception is TimeoutException && entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task The_last_conflict_is_rethrown_after_the_final_attempt()
    {
        var attempts = 0;
        var task = _unit.ExecuteInTransactionWithRetryAsync<int>(
            () =>
            {
                attempts++;
                throw new DbUpdateConcurrencyException("lost the race");
            },
            maxRetries: 2);

        await _time.WaitForTimerAsync();
        _time.FireTimer();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => task);
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(-1, 50)]
    [InlineData(3, -1)]
    public async Task Retry_settings_that_make_no_sense_are_refused(int maxRetries, int baseDelayMs)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _unit.ExecuteInTransactionWithRetryAsync(
            () => Task.FromResult(1), maxRetries, baseDelayMs));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _unit.ExecuteInTransactionWithRetryAsync<int>(null!));
    }

    private sealed class Probe
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    private sealed class ProbeEvent : IDomainEvent
    {
        public DateTimeOffset OccurredAt => DateTimeOffset.UnixEpoch;
    }

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options), IDomainEventBuffer
    {
        private readonly List<IDomainEvent> _events = [];

        public DbSet<Probe> Probes => Set<Probe>();

        public IReadOnlyList<IDomainEvent>? GetCollectedDomainEvents() => _events.AsReadOnly();

        public void ClearCollectedDomainEvents() => _events.Clear();

        public void Collect(IDomainEvent domainEvent) => _events.Add(domainEvent);
    }

    private sealed class ProbeUnitOfWork(ProbeContext context, ILogger logger, TimeProvider time)
        : BaseUnitOfWork<ProbeContext>(context, Substitute.For<IPublisher>(), logger, time);

    private sealed class ThrowingRollback : DbTransactionInterceptor
    {
        public bool Fail { get; set; }

        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            System.Data.Common.DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
            => Fail ? throw new TimeoutException("the connection is gone") : base.TransactionRollingBackAsync(transaction, eventData, result, cancellationToken);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, exception));
    }

    /// <summary>A clock whose timers fire only when the test says so, so a back-off delay can be inspected while it waits.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly TaskCompletionSource _created = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ManualTimer? _timer;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timer = new ManualTimer(callback, state);
            _created.TrySetResult();
            return _timer;
        }

        public Task WaitForTimerAsync() => _created.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void FireTimer() => _timer!.Fire();

        private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
