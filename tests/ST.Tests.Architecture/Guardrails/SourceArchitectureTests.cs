using FluentAssertions;

namespace ST.Tests.Architecture.Guardrails;

public sealed class SourceArchitectureTests
{
    private const string RepositoryUsings =
        "using ST.Domain.Shared.Contracts.Repositories; using ST.SharedKernel.Dtos.Common; using MediatR;";

    [Fact]
    public void Authored_source_must_not_add_architecture_debt()
    {
        var sources = SourceArchitectureRules.RepositorySources();
        sources.Count.Should().BeGreaterThan(100, "a missing source inventory must not silently pass");
        var findings = SourceArchitectureRules.Analyze(sources);
        var failures = new List<Exception>();

        foreach (var rule in SourceArchitectureRules.RuleIds)
        {
            try
            {
                ArchitectureDebt.AssertKnown(rule, findings.Where(f => string.Equals(f.Rule, rule, StringComparison.Ordinal)));
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        if (failures.Count != 0)
        {
            throw new AggregateException("Architecture drift register mismatch", failures);
        }
    }

    [Fact]
    public void The_debt_register_is_well_formed()
    {
        ArchitectureDebt.Validate(ArchitectureDebt.Read(), SourceArchitectureRules.RuleIds).Should().BeEmpty();
    }

    [Fact]
    public void Register_validation_rejects_unknown_rules_wildcards_and_missing_reasons()
    {
        string[] rules = ["DEP001"];
        var good = new DebtEntry("DEP001", "src/A.cs", "A.B", "detail", "legacy", "platform team");

        ArchitectureDebt.Validate([good], rules).Should().BeEmpty();
        ArchitectureDebt.Validate([good with { Rule = "NOPE001" }], rules).Should().ContainSingle(p => p.Contains("Unknown rule", StringComparison.Ordinal));
        ArchitectureDebt.Validate([good with { Path = "src/*.cs" }], rules).Should().ContainSingle();
        ArchitectureDebt.Validate([good with { Path = "docs/A.cs" }], rules).Should().ContainSingle();
        ArchitectureDebt.Validate([good with { Reason = " " }], rules).Should().ContainSingle();
        ArchitectureDebt.Validate([good with { Owner = "" }], rules).Should().ContainSingle();
        ArchitectureDebt.Validate([good, good], rules).Should().ContainSingle(p => p.Contains("Duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public void New_and_resolved_debt_are_both_detected_without_treating_line_movement_as_new_debt()
    {
        var original = new ArchitectureFinding("DEP001", "src/Example.cs", "Example.Items", 3, "raw repository");
        var moved = original with { Line = 8 };

        ArchitectureDebt.Compare([moved], [original]).Added.Should().BeEmpty();
        ArchitectureDebt.Compare([moved], [original]).Stale.Should().BeEmpty();
        ArchitectureDebt.Compare([original], []).Added.Should().ContainSingle();
        ArchitectureDebt.Compare([], [original]).Stale.Should().ContainSingle();
        ArchitectureDebt.Compare([original with { Symbol = "Example.MoreItems" }], [original]).Added.Should().ContainSingle();
    }

    [Theory]
    [InlineData("IRepository<Widget> widgets", true)]
    [InlineData("ProbeContext context", true)]
    [InlineData("IProbeUnitOfWork unitOfWork", false)]
    public void Handler_persistence_must_use_a_unit_of_work(string parameter, bool flagged)
    {
        var source = $$"""
            {{RepositoryUsings}}
            using Microsoft.EntityFrameworkCore;
            namespace ST.Domain.Features.Probe.Entities { public class Widget { } }
            namespace ST.Application.Features.Probe.Widgets
            {
                using ST.Domain.Features.Probe.Entities;
                public interface IProbeUnitOfWork { }
                public class ProbeContext : DbContext { }
                public record CreateWidgetCommand : IRequest<bool>;
                internal class CreateWidgetCommandHandler({{parameter}}) : IRequestHandler<CreateWidgetCommand, bool>
                {
                    public Task<bool> Handle(CreateWidgetCommand request, CancellationToken cancellationToken) => Task.FromResult(true);
                }
            }
            """;

        Analyze(source).Any(f => f.Rule == "DEP001").Should().Be(flagged);
    }

    [Fact]
    public void An_aliased_raw_repository_is_still_a_raw_repository()
    {
        const string source = """
            using MediatR;
            using Raw = ST.Domain.Shared.Contracts.Repositories.IRepository<ST.Domain.Features.Probe.Entities.Widget>;
            namespace ST.Domain.Features.Probe.Entities { public class Widget { } }
            namespace ST.Application.Features.Probe.Widgets
            {
                public record CreateWidgetCommand : IRequest<bool>;
                internal class CreateWidgetCommandHandler(Raw widgets) : IRequestHandler<CreateWidgetCommand, bool>
                {
                    public Task<bool> Handle(CreateWidgetCommand request, CancellationToken cancellationToken) => Task.FromResult(true);
                }
            }
            """;

        Analyze(source).Should().Contain(f => f.Rule == "DEP001");
    }

    [Fact]
    public void A_handler_outside_the_application_layer_is_not_checked_by_DEP001()
    {
        const string source = """
            using MediatR;
            using ST.Domain.Shared.Contracts.Repositories;
            namespace ST.Infrastructure.Features.Probe
            {
                public record ReadCommand : IRequest<bool>;
                internal class ReadCommandHandler(IRepository<string> rows) : IRequestHandler<ReadCommand, bool>
                {
                    public Task<bool> Handle(ReadCommand request, CancellationToken cancellationToken) => Task.FromResult(true);
                }
            }
            """;

        Analyze(source).Should().NotContain(f => f.Rule == "DEP001");
    }

    [Theory]
    [InlineData("public class ProbeValidator : FluentValidation.AbstractValidator<string> {}", "ProbeValidator.cs", false)]
    [InlineData("internal class ProbeValidator : FluentValidation.AbstractValidator<string> {}", "ProbeValidator.cs", false)]
    [InlineData("internal class ProbeValidator : FluentValidation.AbstractValidator<string> {}", "Other.cs", true)]
    [InlineData("internal class ProbeValidator : FluentValidation.AbstractValidator<string> {} internal class Helper {}", "ProbeValidator.cs", true)]
    public void A_validator_occupies_its_own_type_named_file(string source, string file, bool flagged)
    {
        var findings = SourceArchitectureRules.Analyze(new Dictionary<string, string> { [file] = source });

        findings.Any(f => f.Rule == "VAL001").Should().Be(flagged);
    }

    [Theory]
    [InlineData("new AppResponse<bool> { IsSuccess = false, Message = \"Rejected\" }", true)]
    [InlineData("new AppResponse<bool> { IsSuccess = false, Error = null }", true)]
    [InlineData("new AppResponse<bool> { IsSuccess = false, Error = new AppError() }", false)]
    [InlineData("new AppResponse<bool> { IsSuccess = true, Message = \"Done\" }", false)]
    [InlineData("new AppResponse<bool>(true)", false)]
    public void A_failed_response_carries_a_typed_error(string creation, bool flagged)
    {
        var source = $$"""
            {{RepositoryUsings}}
            namespace ST.Application.Features.Probe
            {
                internal static class Probe { internal static AppResponse<bool> Run() => {{creation}}; }
            }
            """;

        Analyze(source, "src/Backend/Probe.cs").Any(f => f.Rule == "ERR001").Should().Be(flagged);
    }

    [Theory]
    [InlineData("var run = await runs.FirstOrDefaultAsync(r => r.Id == id); run!.Finish();", true)]
    [InlineData("var run = await runs.FirstOrDefaultAsync(r => r.Id == id); run!.Name = string.Empty;", true)]
    [InlineData("if (await runs.FirstOrDefaultAsync(r => r.Id == id) is { } run && run.Finish()) { }", true)]
    [InlineData("foreach (var run in await runs.ListAsync()) { run.Finish(); }", true)]
    [InlineData("var all = await runs.ListAsync(); var run = all.First(); run.Finish();", true)]
    [InlineData("var run = await runs.FirstOrDefaultAsync(r => r.Id == id); run!.Lines.Add(new ProbeLine());", true)]
    [InlineData("var run = await runs.FirstOrDefaultAsync(r => r.Id == id); run!.Finish(); await runs.UpdateAsync(run);", false)]
    [InlineData("var all = await runs.ListAsync(); foreach (var run in all) { run.Finish(); } await runs.UpdateRangeAsync([.. all]);", false)]
    [InlineData("var run = await runs.FindByIdAsync(id); run!.Finish();", false)]
    [InlineData("var all = await runs.ListAsync(q => q.AsTracking()); all[0].Finish();", false)]
    [InlineData("var run = await runs.FirstOrDefaultAsync(r => r.Id == id); run!.Describe();", false)]
    [InlineData("var all = await runs.ListAsync(); all.RemoveAt(0);", false)]
    public void An_untracked_entity_that_is_changed_must_be_staged(string body, bool flagged)
    {
        var source = $$"""
            using ST.Domain.Shared.Contracts.Repositories;
            namespace ST.Domain.Features.Probe.Entities
            {
                public class ProbeLine { public bool Paid { get; set; } }
                public class ProbeRun
                {
                    public Guid Id { get; private set; }
                    public string Name { get; set; } = "";
                    public List<ProbeLine> Lines { get; } = [];
                    public bool Finish() { Name = "done"; return true; }
                    public string Describe() { var text = Name; text = text + "."; return text; }
                }
            }
            namespace ST.Application.Features.Probe
            {
                using ST.Domain.Features.Probe.Entities;
                internal static class Queries { internal static IQueryable<T> AsTracking<T>(this IQueryable<T> query) => query; }
                internal sealed class Probe(IRepository<ProbeRun> runs) { internal async Task RunAsync(Guid id) { {{body}} } }
            }
            """;

        Analyze(source, "src/Backend/Probe.cs").Any(f => f.Rule == "TRK001").Should().Be(flagged);
    }

    [Fact]
    public void TRK001_only_inspects_backend_source()
    {
        const string source = """
            using ST.Domain.Shared.Contracts.Repositories;
            namespace ST.Domain.Features.Probe.Entities { public class ProbeRun { public string Name { get; set; } = ""; } }
            namespace ST.Application.Features.Probe
            {
                using ST.Domain.Features.Probe.Entities;
                internal sealed class Probe(IRepository<ProbeRun> runs)
                {
                    internal async Task RunAsync(Guid id) { var run = await runs.FirstOrDefaultAsync(r => true); run!.Name = "x"; }
                }
            }
            """;

        Analyze(source, "tests/Probe.cs").Should().NotContain(f => f.Rule == "TRK001");
    }

    private static IReadOnlyList<ArchitectureFinding> Analyze(string source, string path = "src/Backend/Probe.cs") =>
        SourceArchitectureRules.Analyze(new Dictionary<string, string> { [path] = source });
}
