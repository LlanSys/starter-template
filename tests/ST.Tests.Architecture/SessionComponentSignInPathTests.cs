using ST.UI.Blazor.Components.Security;

namespace ST.Tests.Architecture;

/// <summary>
/// A product that signs in elsewhere sets <c>SessionLifecycle:SignInPath</c> once, or passes <c>SignInPath</c> to a
/// component. Neither session component may send people to a hard-coded sign-in page.
/// </summary>
public sealed class SessionComponentSignInPathTests
{
    [Theory]
    [InlineData(typeof(RequireAuthenticated))]
    [InlineData(typeof(SessionLifecycle))]
    public void Session_components_take_a_sign_in_path(Type component)
    {
        var parameter = component.GetProperty("SignInPath");

        Assert.NotNull(parameter);
        Assert.Equal(typeof(string), parameter.PropertyType);
        Assert.Contains(
            parameter.GetCustomAttributes(inherit: false),
            attribute => attribute is Microsoft.AspNetCore.Components.ParameterAttribute);
    }

    [Theory]
    [InlineData("RequireAuthenticated.razor")]
    [InlineData("SessionLifecycle.razor")]
    public void Session_components_do_not_hard_code_the_sign_in_page(string file)
    {
        var path = Path.Combine(AssemblyReferences.RepoRoot, "src", "Frontend", "Web", "ST.UI.Blazor", "Components", "Security", file);

        Assert.DoesNotContain("/iam/sign-in", File.ReadAllText(path), StringComparison.Ordinal);
    }
}
