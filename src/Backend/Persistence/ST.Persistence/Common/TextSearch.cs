using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace ST.Persistence.Common;

/// <summary>
/// Case-insensitive "contains" search that gives the same answer on every database provider. A plain
/// <c>Contains</c> follows the column's collation, and providers differ in whether that ignores case; changing case in
/// the query defeats the index and depends on culture. Searched text is kept as people typed it.
/// </summary>
public static class TextSearch
{
    private const string Escape = @"\";

    private static readonly MethodInfo Like = typeof(DbFunctionsExtensions).GetMethod(
        nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)])!;

    // <db:PostgreSql>
    private static readonly MethodInfo ILike = typeof(NpgsqlDbFunctionsExtensions).GetMethod(
        nameof(NpgsqlDbFunctionsExtensions.ILike), [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)])!;
    // </db:PostgreSql>

    /// <summary>
    /// Narrows <paramref name="query"/> to rows where any of <paramref name="columns"/> contains <paramref name="text"/>
    /// (trimmed), ignoring case. Wildcards typed in the search ("%", "_" and "[") match literally; null columns never match.
    /// </summary>
    public static IQueryable<T> WhereAnyContains<T>(
        this IQueryable<T> query,
        DbContext context,
        string text,
        params Expression<Func<T, string?>>[] columns)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(columns);

        if (columns.Length == 0)
        {
            throw new ArgumentException("Name at least one column to search.", nameof(columns));
        }

        var match = Like;
        // <db:PostgreSql>
        // This provider compares text case-sensitively, so LIKE would miss "acme" in "Acme Ltd": ILIKE ignores case.
        if (context.Database.IsNpgsql())
        {
            match = ILike;
        }
        // </db:PostgreSql>
        // Elsewhere LIKE follows the column's collation, whose default ignores case.

        var row = Expression.Parameter(typeof(T), "row");
        // Read from a closure, so the provider sends the pattern as a parameter rather than inlining it.
        var pattern = Expression.Property(Expression.Constant(new SearchPattern(ContainsPattern(text))), nameof(SearchPattern.Value));
        var functions = Expression.Property(null, typeof(EF), nameof(EF.Functions));
        Expression? any = null;

        foreach (var column in columns)
        {
            var value = new ReplaceExpressionVisitor(column.Parameters[0], row).Visit(column.Body)!;
            Expression test = Expression.Call(match, functions, value, pattern, Expression.Constant(Escape));
            any = any is null ? test : Expression.OrElse(any, test);
        }

        return query.Where(Expression.Lambda<Func<T, bool>>(any!, row));
    }

    /// <summary>The LIKE pattern for "contains <paramref name="text"/>", with wildcards escaped by a backslash.</summary>
    public static string ContainsPattern(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var pattern = new StringBuilder("%");

        foreach (var character in text.Trim())
        {
            if (character is '\\' or '%' or '_' or '[')
            {
                pattern.Append('\\');
            }

            pattern.Append(character);
        }

        return pattern.Append('%').ToString();
    }

    private sealed record SearchPattern(string Value);
}
