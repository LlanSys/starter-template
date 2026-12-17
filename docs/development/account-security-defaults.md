# Account security defaults

## Required password change

`AppUser.RequirePasswordChange` is set when an administrator grants access to an account (`AppUser.GrantAccess`, used by activation).
It is cleared when the person sets their own password: accepting an invitation, a password reset, or a change of password while
signed in (`AppUser.CompletePasswordChange`, staged before `ChangePasswordAsync` so Identity saves it with the new hash and a
rejected password changes nothing).

The flag is enforced, not only shown:

- **Claim.** `ClaimsService` adds `pwd_change_required` = `true` (`IamClaimTypes.PasswordChangeRequired`) to every access token
  issued at sign-in, second factor, passkey, single sign-on, and refresh.
- **Live check.** `LiveAuthorityMiddleware` drops that claim from the token and re-adds it from the live account on every
  request, so the gate lifts on the first request after the change and a stale token cannot keep or lose it.
- **Gate.** `PasswordChangeEnforcementMiddleware` answers `403` with code `PASSWORD_CHANGE_REQUIRED` and `redirectUrl`
  `/iam/security` for every authenticated request except `iam/auth/password/change`, `iam/auth/logout`, `iam/auth/refresh-token`
  and `iam/auth/me` (plus health and API documentation). Anonymous requests pass to normal authorization.
- **No deadlock with MFA.** `MfaEnrollmentMiddleware` also allows `iam/auth/password/change`, so an administrator who needs both
  changes the password first and then enrols an authenticator.
- **UI.** `CurrentUserResponse.PasswordChangeRequired` feeds `IAuthSession.PasswordChangeRequired`. Sign-in, SSO callback,
  `RequireAuthenticated` and the profile page send the user to `/iam/security`, where a notice explains it. After a successful
  change the page reloads the account and opens the dashboard.

Anything that clears or sets the flag must keep the tests in `PasswordChangeEnforcementTests` (integration),
`PasswordChangeEnforcementMiddlewareTests` and `IndependentAccountTests` (unit) passing.

## Device trust is opt-in

Enrolling an authenticator on the security page shows an unticked "Trust this device where supported" box. A device is trusted
for later second-factor prompts only when the person ticks it; nothing is trusted by default.

## Link checks before the form

A link that cannot be used is refused when its page opens, not after the person has typed a password:

- `POST iam/auth/password/reset/validate` (`ValidatePasswordResetLinkQuery`, uncached) applies the rules of the reset itself
  (human, active, not deleted, this workspace, valid token) without using the token. Every refusal, including an unknown email,
  has the same answer.
- `POST iam/auth/invitation/validate` (`InspectAccountInvitationQuery`) does the same for an account invitation: revoked,
  already accepted, expired and unknown links are refused.
- Both are anonymous and use `TwoFactorPolicy`. They must not use `PasswordResetPolicy`: forgot-password, code verification and
  reset already use its three permits per window.
- The pages block the form only on the server's refusal. An outage or throttling falls through to the form, whose submit reports it.

## Session timeout card

The timeout warning card (`SessionLifecycle.razor.css`) keeps a 1.5 rem margin on each side on phones
(`min(26rem, calc(100vw - 3rem))`) inside a centred host.
