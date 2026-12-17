using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ST.Tests.Architecture.Guardrails;

/// <summary>
/// TRK001: the generic repository reads without tracking, so changing what it returns saves nothing until the entity is
/// staged. The rule follows local variables inside one member. It does not see a change made by another method that
/// receives the entity.
/// </summary>
internal static class UntrackedChangeRule
{
    private static readonly HashSet<string> UntrackedReads = new(StringComparer.Ordinal)
    {
        "FirstOrDefaultAsync", "ListAsync", "SearchAsync", "FindByCondition", "FindAll"
    };

    private static readonly HashSet<string> StagingCalls = new(StringComparer.Ordinal)
    {
        "UpdateAsync", "UpdateRangeAsync", "Update", "UpdateRange", "Attach", "AttachRange", "Entry"
    };

    private static readonly HashSet<string> CollectionChanges = new(StringComparer.Ordinal) { "Add", "AddRange", "Remove", "RemoveAll", "Clear" };

    internal static IEnumerable<ArchitectureFinding> Analyze(SyntaxTree tree, CSharpCompilation compilation)
    {
        var model = compilation.GetSemanticModel(tree);

        foreach (var member in tree.GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
        {
            // Every local that holds an untracked entity, with the read it came from.
            var origins = new Dictionary<ISymbol, SyntaxNode>(SymbolEqualityComparer.Default);

            foreach (var node in member.DescendantNodes())
            {
                var (target, source) = node switch
                {
                    VariableDeclaratorSyntax { Initializer.Value: var value } declarator => (model.GetDeclaredSymbol(declarator), value),
                    ForEachStatementSyntax loop => (model.GetDeclaredSymbol(loop), loop.Expression),
                    AssignmentExpressionSyntax { Left: IdentifierNameSyntax left, Right: var value } => (model.GetSymbolInfo(left).Symbol, value),
                    SingleVariableDesignationSyntax designation when designation.FirstAncestorOrSelf<IsPatternExpressionSyntax>() is { } pattern
                        => (model.GetDeclaredSymbol(designation), pattern.Expression),
                    _ => (default(ISymbol), default(ExpressionSyntax))
                };

                if (target is not (ILocalSymbol or IParameterSymbol) || source is null || EntityType(TypeOf(target)) is not { } entity)
                {
                    continue;
                }

                if (Origin(source, entity) is { } origin)
                {
                    origins.TryAdd(target, origin);
                }
            }

            if (origins.Count == 0)
            {
                continue;
            }

            var staged = member.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => StagingCalls.Contains(NameOf(call)))
                .SelectMany(call => call.ArgumentList.DescendantNodes().OfType<IdentifierNameSyntax>())
                .Select(name => model.GetSymbolInfo(name).Symbol)
                .Where(symbol => symbol is not null && origins.ContainsKey(symbol))
                .Select(symbol => origins[symbol!])
                .ToHashSet();

            foreach (var (changed, node) in Changes(member))
            {
                if (origins.TryGetValue(changed, out var origin) && !staged.Contains(origin))
                {
                    yield return new(
                        "TRK001",
                        tree.FilePath,
                        model.GetDeclaredSymbol(member)!.ToDisplayString(),
                        node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        $"{changed.Name} is read without tracking and changed but never staged: pass it to UpdateAsync/UpdateRangeAsync or read it tracked");
                }
            }

            SyntaxNode? Origin(ExpressionSyntax source, INamedTypeSymbol entity)
            {
                var expressions = source.DescendantNodesAndSelf().ToArray();

                if (expressions.OfType<IdentifierNameSyntax>().Any(name => name.Identifier.ValueText == "AsTracking"))
                {
                    return null;
                }

                var read = expressions.OfType<InvocationExpressionSyntax>().FirstOrDefault(call =>
                    UntrackedReads.Contains(NameOf(call))
                    && model.GetSymbolInfo(call).Symbol is IMethodSymbol { ContainingType.Name: "IRepository" or "Repository" } method
                    && SymbolEqualityComparer.Default.Equals(EntityType(method.ReturnType), entity));

                // Otherwise the local may come from one that is already followed: an item of its list, or a child it holds.
                var root = Root(source);
                return read ?? expressions.OfType<IdentifierNameSyntax>()
                    .Select(name => (Node: (SyntaxNode)name, model.GetSymbolInfo(name).Symbol))
                    .Where(item => item.Symbol is not null
                        && (item.Node == root || SymbolEqualityComparer.Default.Equals(EntityType(TypeOf(item.Symbol)), entity)))
                    .Select(item => item.Symbol)
                    .Select(symbol => origins.GetValueOrDefault(symbol!))
                    .FirstOrDefault(known => known is not null);
            }
        }

        IEnumerable<(ISymbol Changed, SyntaxNode Node)> Changes(SyntaxNode member)
        {
            foreach (var node in member.DescendantNodes())
            {
                var receiver = node switch
                {
                    AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax left } => left.Expression,
                    InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call when Changes(call, access.Expression) => access.Expression,
                    InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax, Parent: ConditionalAccessExpressionSyntax conditional } call
                        when Changes(call, conditional.Expression) => conditional.Expression,
                    _ => null
                };

                receiver = receiver is null ? null : Root(receiver);

                if (receiver is IdentifierNameSyntax && model.GetSymbolInfo(receiver).Symbol is { } symbol)
                {
                    yield return (symbol, node);
                }
            }

            bool Changes(InvocationExpressionSyntax call, ExpressionSyntax receiver) =>
                model.GetSymbolInfo(call).Symbol is IMethodSymbol method
                && (method.Name == "RaiseDomainEvent"
                    || ChangesItsObject(method, compilation, [])
                    // A collection the entity holds, not a list of entities that was read.
                    || (CollectionChanges.Contains(method.Name)
                        && receiver is MemberAccessExpressionSyntax
                        && EntityType(model.GetTypeInfo(receiver).Type) is not null));
        }
    }

    /// <summary>Whether an entity's own method writes one of its members, directly or through another of its methods.</summary>
    private static bool ChangesItsObject(IMethodSymbol method, CSharpCompilation compilation, HashSet<ISymbol> visited)
    {
        if (method.IsStatic || EntityType(method.ContainingType) is null || !visited.Add(method.OriginalDefinition))
        {
            return false;
        }

        foreach (var declaration in method.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()))
        {
            var model = compilation.GetSemanticModel(declaration.SyntaxTree);

            foreach (var node in declaration.DescendantNodes())
            {
                var written = node switch
                {
                    AssignmentExpressionSyntax assignment => assignment.Left,
                    PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } step => step.Operand,
                    PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } step => step.Operand,
                    _ => null
                };

                if (written is IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax }
                    && node.Parent is not InitializerExpressionSyntax
                    && model.GetSymbolInfo(written).Symbol is IPropertySymbol or IFieldSymbol)
                {
                    return true;
                }

                if (node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax } call
                    && model.GetSymbolInfo(call).Symbol is IMethodSymbol inner
                    && ChangesItsObject(inner, compilation, visited))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The local at the start of a chain such as <c>tenant.Modules.First(...)</c>.</summary>
    private static ExpressionSyntax Root(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax access => Root(access.Expression),
        InvocationExpressionSyntax call => Root(call.Expression),
        ElementAccessExpressionSyntax element => Root(element.Expression),
        ConditionalAccessExpressionSyntax conditional => Root(conditional.Expression),
        PostfixUnaryExpressionSyntax suppressed => Root(suppressed.Operand),
        ParenthesizedExpressionSyntax inner => Root(inner.Expression),
        AwaitExpressionSyntax awaited => Root(awaited.Expression),
        _ => expression
    };

    private static string NameOf(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        SimpleNameSyntax name => name.Identifier.ValueText,
        _ => string.Empty
    };

    private static ITypeSymbol? TypeOf(ISymbol? symbol) => symbol switch
    {
        ILocalSymbol local => local.Type,
        IParameterSymbol parameter => parameter.Type,
        _ => null
    };

    /// <summary>The domain entity a type is, or holds as its last type argument (a task, a list, a dictionary's values).</summary>
    private static INamedTypeSymbol? EntityType(ITypeSymbol? type) => type switch
    {
        IArrayTypeSymbol array => EntityType(array.ElementType),
        INamedTypeSymbol { TypeArguments.Length: > 0 } generic => EntityType(generic.TypeArguments[^1]),
        INamedTypeSymbol { TypeKind: TypeKind.Class } named when IsEntityNamespace(named.ContainingNamespace) => named,
        _ => null
    };

    private static bool IsEntityNamespace(INamespaceSymbol? space) =>
        space?.ToDisplayString() is { } name
        && name.StartsWith("ST.Domain.", StringComparison.Ordinal)
        && name.EndsWith(".Entities", StringComparison.Ordinal);
}
