using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using NetArchTest.Rules;
using ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Tests.Architecture.Features.BoundaryProbe;
using ST.Tests.Architecture.Features.ProductProbe;
using ST.Tests.Architecture.Guardrails;

namespace ST.Tests.Architecture;

public sealed class ContextDependencyTests
{
    private const string ApplicationFeatures = "ST.Application.Features.";
    private const string InfrastructureFeatures = "ST.Infrastructure.Features.";
    private const string DomainFeatures = "ST.Domain.Features.";
    private const string PersistenceFeatures = "ST.Persistence.Features.";

    private static readonly string[] PlatformContexts = BoundedContextRegistry.PlatformNames(BoundedContextRegistry.Read());

    private static readonly Assembly[] FeatureAssemblies =
    [
        AssemblyReferences.Domain, AssemblyReferences.Application, AssemblyReferences.Infrastructure,
        AssemblyReferences.Persistence, AssemblyReferences.Api, AssemblyReferences.SharedKernel,
        AssemblyReferences.SharedKernelValidation
    ];

    private static readonly Dictionary<string, string[]> ForeignUnitOfWorkCallers = new(StringComparer.Ordinal)
    {
        ["IAM"] =
        [
            ApplicationFeatures + "Shared.Dashboard.QueryHandlers.GetDashboardSummaryQueryHandler",
            InfrastructureFeatures + "ControlPlane.Demo.EnterDemoHandler",
            InfrastructureFeatures + "ControlPlane.Demo.ResetDemoHandler",
            InfrastructureFeatures + "ControlPlane.Modules.ApplyRoleTemplateHandler",
            InfrastructureFeatures + "ControlPlane.Modules.EffectiveModulePolicy",
            InfrastructureFeatures + "ControlPlane.Provisioning.TenantWorkspaceProvisioner",
            InfrastructureFeatures + "ControlPlane.Provisioning.WorkspaceAdministratorAccess",
            InfrastructureFeatures + "ControlPlane.Staff.PlatformStaffService",
            InfrastructureFeatures + "ControlPlane.Support.SupportHandler",
            InfrastructureFeatures + "ControlPlane.Tenants.Services.AdministratorInvitationService"
        ],
        ["ControlPlane"] =
        [
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.CommandHandlers.AcceptAccountInvitation",
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.CommandHandlers.AcceptAccountInvitationWithProvider",
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.CommandHandlers.ExchangeSsoCode",
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.CommandHandlers.GetCurrentUser",
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.CommandHandlers.InviteAdminUser",
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.CommandHandlers.RefreshToken",
            InfrastructureFeatures + "IAM.AspNetCoreIdentity.QueryHandlers.InspectAccountInvitation",
            InfrastructureFeatures + "IAM.Users.Contracts.Implementations.Services.SessionService",
            InfrastructureFeatures + "Shared.Dashboard.GetDashboardAttentionQueryHandler",
            InfrastructureFeatures + "Shared.WorkTasks.WorkTaskService",
            InfrastructureFeatures + "Shared.WorkTasks.WorkTaskSourceQuery"
        ]
    };

    private static readonly Dictionary<string, string[]> ForeignPersistenceCallers = new(StringComparer.Ordinal)
    {
        ["IAM"] =
        [
            InfrastructureFeatures + "ControlPlane.Demo.EnterDemoHandler",
            InfrastructureFeatures + "ControlPlane.Demo.NavigationDemoFixture",
            InfrastructureFeatures + "ControlPlane.Demo.ResetDemoHandler",
            InfrastructureFeatures + "ControlPlane.Provisioning.TenantDatabaseReadiness",
            InfrastructureFeatures + "ControlPlane.Staff.PlatformStaffService",
            InfrastructureFeatures + "Shared.WorkTasks.TaskAssigneeEligibility",
            InfrastructureFeatures + "Shared.WorkTasks.WorkTaskService"
        ],
        ["ControlPlane"] = [InfrastructureFeatures + "IAM.Authorization.TenantAccountLimitProvider"],
        ["Shared"] = [InfrastructureFeatures + "ControlPlane.Provisioning.TenantDatabaseReadiness"]
    };

    [Fact]
    public void Product_Features_Do_Not_Use_Iam_Internals()
    {
        var iamInternals = IamInternalNamespaces();
        var violations = FeatureAssemblies
            .SelectMany(assembly => ProductContexts().SelectMany(context => FindViolations(assembly, context, iamInternals, [])))
            .ToList();

        violations.Should().BeEmpty(because: "product contexts use IAM through stable contracts, never its entities or internals");
    }

    [Fact]
    public void Iam_Does_Not_Depend_On_Product_Features()
    {
        var violations = FeatureAssemblies
            .SelectMany(assembly => FindViolations(assembly, "IAM", ProductFeatureNamespaces(), []))
            .ToList();

        violations.Should().BeEmpty(because: "IAM is a platform context and works without any product feature");
    }

    [Fact]
    public void Feature_Workflows_Use_Their_Own_Context_Persistence()
    {
        var violations = new List<string>();
        var domainTypes = AssemblyReferences.Domain.GetTypes().Where(type => type.IsInterface).ToArray();
        var domainContexts = GetFeatureContexts(AssemblyReferences.Domain).ToArray();

        foreach (var assembly in new[] { AssemblyReferences.Application, AssemblyReferences.Infrastructure })
        {
            foreach (var context in GetFeatureContexts(assembly))
            {
                foreach (var owner in domainContexts.Where(owner => owner != context))
                {
                    var dataPorts = domainTypes
                        .Where(type => type.Namespace?.StartsWith(DomainFeatures + owner + ".", StringComparison.Ordinal) == true)
                        .Where(type => type.Name.EndsWith("UnitOfWork", StringComparison.Ordinal) ||
                                       type.Namespace!.EndsWith(".Contracts.Repositories", StringComparison.Ordinal))
                        .Select(type => type.FullName!)
                        .ToArray();

                    var unitCallers = ForeignUnitOfWorkCallers.GetValueOrDefault(owner) ?? [];
                    var persistenceCallers = ForeignPersistenceCallers.GetValueOrDefault(owner) ?? [];

                    violations.AddRange(FindViolations(assembly, context, dataPorts, unitCallers));
                    violations.AddRange(FindViolations(
                        assembly, context, [PersistenceNamespace(owner)], persistenceCallers));
                }
            }
        }

        violations.Should().BeEmpty(
            because: "cross-context data access belongs behind the owning context or in a named platform workflow");
    }

    [Fact]
    public void Rule_Detects_A_Foreign_Repository_Resolved_Inside_A_Method()
    {
        var fixture = typeof(ForeignRepositoryProbe);
        string[] dependencies = [typeof(ITenantRepository).FullName!];

        FindViolations(fixture.Assembly, "BoundaryProbe", dependencies, []).Should().ContainSingle()
            .Which.Should().Contain(fixture.FullName);

        FindViolations(fixture.Assembly, "BoundaryProbe", dependencies, [fixture.FullName!])
            .Should().BeEmpty();
    }

    [Fact]
    public void Iam_Ownership_Rule_Detects_A_Product_Using_Iam_Internals()
    {
        var violations = FindViolations(ProbeAssembly, "BoundaryProbe", IamInternalNamespaces(), []).ToList();

        violations.Should().ContainSingle(violation => violation.StartsWith(typeof(IamEntityProbe).FullName + " ", StringComparison.Ordinal));
        violations.Should().ContainSingle(violation => violation.StartsWith(typeof(IamPersistenceProbe).FullName + " ", StringComparison.Ordinal));
        violations.Should().NotContain(violation => violation.StartsWith(typeof(SiblingNamespaceProbe).FullName + " ", StringComparison.Ordinal));
    }

    [Fact]
    public void Iam_Independence_Rule_Detects_A_Product_Feature_Dependency()
    {
        string[] productFeature = [typeof(ProductThing).Namespace!];
        var violations = FindViolations(ProbeAssembly, "BoundaryProbe", productFeature, []).ToList();

        violations.Should().ContainSingle(violation => violation.StartsWith(typeof(ProductFeatureUseProbe).FullName + " ", StringComparison.Ordinal));
        violations.Should().NotContain(violation => violation.StartsWith(typeof(SiblingNamespaceProbe).FullName + " ", StringComparison.Ordinal));
    }

    [Fact]
    public void Own_Persistence_Rule_Detects_Another_Contexts_DbContext()
    {
        var violations = FindViolations(ProbeAssembly, "BoundaryProbe", [PersistenceNamespace("IAM")], []).ToList();

        violations.Should().ContainSingle(violation => violation.StartsWith(typeof(IamPersistenceProbe).FullName + " ", StringComparison.Ordinal));
        violations.Should().NotContain(violation => violation.StartsWith(typeof(SiblingNamespaceProbe).FullName + " ", StringComparison.Ordinal));
        typeof(ControlPlaneDBContext).Namespace.Should().StartWith(PersistenceNamespace("ControlPlane"));
    }

    [Fact]
    public void A_Dependency_Ending_In_A_Dot_Is_Rejected_Because_It_Matches_Nothing()
    {
        var act = () => FindViolations(ProbeAssembly, "BoundaryProbe", [PersistenceNamespace("IAM") + "."], []);

        act.Should().Throw<ArgumentException>().WithMessage("*ends with a dot*");
    }

    [Fact]
    public void Registry_Matches_The_Contexts_In_Every_Layer_And_The_Contract()
    {
        var registry = BoundedContextRegistry.Read();
        var names = registry.Select(context => context.Name).Order(StringComparer.Ordinal).ToArray();

        names.Should().NotBeEmpty().And.OnlyHaveUniqueItems();
        registry.Should().OnlyContain(context => context.Kind == "platform" || context.Kind == "product");
        GetFeatureContexts(AssemblyReferences.Domain).Order(StringComparer.Ordinal)
            .Should().Equal(names, "bounded-contexts.json lists every context folder under ST.Domain Features");
        GetFeatureContexts(AssemblyReferences.Persistence).Order(StringComparer.Ordinal)
            .Should().Equal(names, "every context owns one persistence folder");

        var dbContexts = AssemblyReferences.Persistence.GetTypes().Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        registry.Should().OnlyContain(context => dbContexts.Contains(context.DbContext), "each context names its own DbContext");

        var contract = File.ReadAllText(Path.Combine(AssemblyReferences.RepoRoot, "AGENTS.md"));
        foreach (var name in names)
        {
            contract.Should().Contain($"`{name}`", "AGENTS.md names every registered context");
        }
    }

    private static Assembly ProbeAssembly => typeof(ForeignRepositoryProbe).Assembly;

    private static string[] ProductContexts() => FeatureAssemblies
        .SelectMany(GetFeatureContexts)
        .Except(PlatformContexts, StringComparer.Ordinal)
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    private static string[] ProductFeatureNamespaces()
    {
        var productContexts = ProductContexts();

        return FeatureAssemblies
            .SelectMany(assembly => productContexts.Select(context => FeatureNamespace(assembly, context).TrimEnd('.')))
            .ToArray();
    }

    private static string[] IamInternalNamespaces()
    {
        var iamEntityNamespaces = AssemblyReferences.Domain.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(ns => ns.StartsWith(DomainFeatures + "IAM.", StringComparison.Ordinal) &&
                         ns.EndsWith(".Entities", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);

        return iamEntityNamespaces
            .Append(InfrastructureFeatures + "IAM")
            .Append(PersistenceNamespace("IAM"))
            .ToArray();
    }

    private static string PersistenceNamespace(string context) => PersistenceFeatures + context;

    private static IEnumerable<string> GetFeatureContexts(Assembly assembly)
    {
        var prefix = FeatureNamespace(assembly, string.Empty);

        return assembly.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(ns => ns.StartsWith(prefix, StringComparison.Ordinal))
            .Select(ns => ns[prefix.Length..].Split('.')[0])
            .Where(context => context.Length > 0)
            .Distinct(StringComparer.Ordinal);
    }

    private static string FeatureNamespace(Assembly assembly, string context)
    {
        var prefix = assembly.GetName().Name + ".Features.";

        return context.Length == 0 ? prefix : prefix + context + ".";
    }

    private static IEnumerable<string> FindViolations(
        Assembly assembly, string context, string[] dependencies, string[] allowedCallers)
    {
        // NetArchTest matches a dependency by whole namespace segments: "A.IAM" matches A.IAM and A.IAM.*, but not
        // A.IAMX. A dependency ending in a dot matches nothing at all, so a rule given one would always pass.
        var dotted = dependencies.FirstOrDefault(dependency => dependency.EndsWith('.'));

        if (dotted is not null)
        {
            throw new ArgumentException($"Dependency '{dotted}' ends with a dot and would match nothing.", nameof(dependencies));
        }

        if (dependencies.Length == 0)
        {
            return [];
        }

        var contextNamespace = FeatureNamespace(assembly, context).TrimEnd('.');
        var result = Types.InAssembly(assembly)
            .That()
            .ResideInNamespaceMatching("^" + Regex.Escape(contextNamespace) + @"(?:\.|$)")
            .ShouldNot()
            .HaveDependencyOnAny(dependencies)
            .GetResult();

        return (result.FailingTypeNames ?? [])
            .Where(name => !allowedCallers.Contains(name.Split('+', '/')[0], StringComparer.Ordinal))
            .Select(name => $"{name} has a dependency on one of [{string.Join(", ", dependencies)}]");
    }
}
