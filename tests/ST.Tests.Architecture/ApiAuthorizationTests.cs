using ST.Api.Common.Authorization;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using System.Reflection;

namespace ST.Tests.Architecture;

public sealed class ApiAuthorizationTests
{
    private static readonly string[] ControllersAllowedWithoutPermissionRequirement =
    [
        "AuthController",
        "TotpController"
    ];

    private static readonly string[] ActionsAllowedWithoutPermissionRequirement =
    [
        "IamAdminController.GetNavigationMenus",
        "OrgSettingsController.GetPresentation", // Authenticated tenant-scoped allowlisted display projection; no arbitrary values or secrets.
        "DashboardController.Attention", // Authenticated, module/page guarded actor-scoped snapshot; each category uses native operation authorization before its query.
        "TenantSupportController.Exit", // Live support grant must match the current proxy; self-exit grants no customer authority.
        "StampProvisioningController.Complete", // Dedicated GitHub OIDC policy; ordinary IAM bearer permissions cannot authenticate this endpoint.
        "KycSubmissionController.Inspect", // Expiring, hashed workspace submission capability; returns only that issuance's document status.
        "KycSubmissionController.Upload", // Same scoped capability; accepts evidence without granting IAM or download access.
        "AdministratorInvitationController.Inspect",
        "AdministratorInvitationController.Accept",
        "AdministratorInvitationController.Complete",
        "ExternalSignInController.Providers",
        "ExternalSignInController.SsoLogin",
        "ExternalSignInController.AcceptWithProvider",
        "ExternalSignInController.AcceptAccountWithProvider", // Ordinary account invitation link, checked before the provider redirect.
        "ExternalSignInController.PrepareConnection",
        "ExternalSignInController.StartConnection",
        "ExternalSignInController.SsoCallback",
        "ExternalSignInController.StartBinding", // Expiring, hashed, single-use workspace binding link; grants no IAM access.
        "ExternalSignInController.CompleteConsent", // Data-protected state; the unsigned consent reply is only checked against a signed token.
        "PublicWorkspaceController.Resolve", // Public routing metadata only; no customer data or privileges.
        "PaymentsController.StripeWebhook",
        "PaymentsController.MpesaStkCallback",
        "PaymentsController.MpesaC2BValidation",
        "PaymentsController.MpesaC2BConfirmation",
        "ProfileController.GetProfilePicture",
        "ProfileController.UpdateProfilePicture"
    ];

    private static readonly string[] AuthControllerAllowedActions =
    [
        "AcceptInvitation",
        "ForgotPassword",
        "GetCurrentUser",
        "Login",
        "Logout",
        "RefreshToken",
        "ResetPassword",
        "ValidatePasswordResetLink",
        "ValidateInvitation",
        "SendEmailOtp",
        "VerifyEmailOtp",
        "VerifyPasswordResetOtp",
        "VerifyPassword",
        "ChangePassword",
        "SsoLogin",
        "SsoCallback",
        "ExchangeSsoCode",
        "LoginWithPasskey",
        "RegisterPasskey",
        "RequestPasskeyLoginOptions",
        "RequestPasskeyRegistrationOptions",
        "GetPasskeys",
        "RemovePasskey"
    ];

    [Fact]
    public void Api_Controller_Actions_Should_Declare_Authorization_Intent()
    {
        var unsecuredActions = GetControllerActions()
            .Where(action => !HasAuthorizationIntent(action.Controller, action.Method))
            .Select(action => $"{action.Controller.Name}.{action.Method.Name}")
            .Order(StringComparer.Ordinal)
            .ToList();

        unsecuredActions.Should().BeEmpty(
            because: "every API action must explicitly declare [Authorize], [AllowAnonymous], or a permission policy. Found: {0}",
            string.Join(", ", unsecuredActions));
    }

    [Fact]
    public void Feature_Controller_Actions_Should_Use_Permission_Requirements()
    {
        var actionsWithoutPermissions = GetControllerActions()
            .Where(action => !ControllersAllowedWithoutPermissionRequirement.Contains(action.Controller.Name, StringComparer.Ordinal))
            .Where(action => !ActionsAllowedWithoutPermissionRequirement.Contains($"{action.Controller.Name}.{action.Method.Name}", StringComparer.Ordinal))
            .Where(action => !HasPermissionRequirement(action.Controller, action.Method))
            .Select(action => $"{action.Controller.Name}.{action.Method.Name}")
            .Order(StringComparer.Ordinal)
            .ToList();

        actionsWithoutPermissions.Should().BeEmpty(
            because: "feature/admin API actions must use [RequirePermission] so authorization stays permission-driven. Found: {0}",
            string.Join(", ", actionsWithoutPermissions));
    }

    [Fact]
    public void ProvisioningCallbackRequiresItsDedicatedMachineIdentityPolicy()
    {
        var controller = AssemblyReferences.Api.GetTypes().Single(type => type.Name == "StampProvisioningController");
        var action = controller.GetMethod("Complete")!;
        controller.GetCustomAttribute<AllowAnonymousAttribute>().Should().BeNull();
        action.GetCustomAttribute<AllowAnonymousAttribute>().Should().BeNull();
        controller.GetCustomAttribute<AuthorizeAttribute>()!.Policy.Should().Be("StampProvisioning.Complete");
    }

    [Fact]
    public void AuthController_Should_Only_Expose_Authentication_Actions()
    {
        var unexpectedActions = GetControllerActions()
            .Where(static action => action.Controller.Name == "AuthController")
            .Select(static action => action.Method.Name)
            .Except(AuthControllerAllowedActions, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        unexpectedActions.Should().BeEmpty(
            because: "AuthController must stay limited to authentication/session endpoints. Admin or provisioning endpoints belong in IamAdminController. Found: {0}",
            string.Join(", ", unexpectedActions));
    }

    private static IEnumerable<(Type Controller, MethodInfo Method)> GetControllerActions()
    {
        return AssemblyReferences.Api
            .GetTypes()
            .Where(static type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .Where(static type => type.Namespace?.StartsWith("ST.Api.Features.", StringComparison.Ordinal) == true)
            .SelectMany(static controller => controller
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(HasHttpMethodAttribute)
                .Select(method => (controller, method)));
    }

    private static bool HasHttpMethodAttribute(MethodInfo method)
    {
        return method.GetCustomAttributes(inherit: true).OfType<HttpMethodAttribute>().Any();
    }

    private static bool HasAuthorizationIntent(Type controller, MethodInfo method)
    {
        return HasAttribute<AllowAnonymousAttribute>(controller, method)
            || HasAttribute<AuthorizeAttribute>(controller, method);
    }

    private static bool HasPermissionRequirement(Type controller, MethodInfo method)
    {
        return HasAttribute<RequirePermissionAttribute>(controller, method)
            || HasAttribute<RequireTaskPermissionAttribute>(controller, method);
    }

    private static bool HasAttribute<TAttribute>(Type controller, MethodInfo method)
        where TAttribute : Attribute
    {
        return controller.GetCustomAttributes(inherit: true).OfType<TAttribute>().Any()
            || method.GetCustomAttributes(inherit: true).OfType<TAttribute>().Any();
    }
}
