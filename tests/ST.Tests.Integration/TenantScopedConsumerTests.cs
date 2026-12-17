using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.Infrastructure.Messaging;

namespace ST.Tests.Integration;

/// <summary>A consumer runs as the workspace its message names: a message for one workspace never reads another's.</summary>
public sealed class TenantScopedConsumerTests
{
    [Fact]
    public async Task EachMessageIsConsumedAsItsOwnWorkspaceAndAnEmptyWorkspaceFaults()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var host = Guid.CreateVersion7();
        TenantProbeConsumer.Seen.Clear();

        await using var provider = new ServiceCollection()
            .AddScoped<BackgroundExecutionContext>()
            .AddScoped<ICurrentTenantProvider>(services => new CurrentTenantProvider(
                new HttpContextAccessor(), Options.Create(new OrgSettings { DefaultTenantId = host }), null,
                services.GetRequiredService<BackgroundExecutionContext>()))
            .AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<TenantProbeConsumer>();
                x.UsingInMemory((context, cfg) =>
                {
                    cfg.UseMessageScope(context);
                    cfg.UseConsumeFilter(typeof(TenantConsumeFilter<>), context);
                    cfg.ConfigureEndpoints(context);
                });
            })
            .BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        await harness.Bus.Publish(new ForTenant(first, "one"));
        await harness.Bus.Publish(new ForTenant(second, "two"));
        await harness.Bus.Publish(new ForTenant(Guid.Empty, "none"));
        await harness.Bus.Publish(new ForHost("host"));
        Assert.True(await harness.Consumed.Any<ForHost>());
        Assert.True(await harness.Consumed.Any<ForTenant>(x => x.Context.Message.Name == "two"));

        Assert.Equal(first, TenantProbeConsumer.Seen["one"]);
        Assert.Equal(second, TenantProbeConsumer.Seen["two"]);
        Assert.Equal(host, TenantProbeConsumer.Seen["host"]);
        Assert.False(TenantProbeConsumer.Seen.ContainsKey("none"));
    }

    public sealed record ForTenant(Guid TenantId, string Name) : ITenantIntegrationEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    }

    public sealed record ForHost(string Name) : IIntegrationEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    }

    private sealed class TenantProbeConsumer(ICurrentTenantProvider tenant) : IConsumer<ForTenant>, IConsumer<ForHost>
    {
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Guid> Seen = new(StringComparer.Ordinal);

        public Task Consume(ConsumeContext<ForTenant> context)
        {
            Seen[context.Message.Name] = tenant.TenantId;
            return Task.CompletedTask;
        }

        public Task Consume(ConsumeContext<ForHost> context)
        {
            Seen[context.Message.Name] = tenant.TenantId;
            return Task.CompletedTask;
        }
    }
}
