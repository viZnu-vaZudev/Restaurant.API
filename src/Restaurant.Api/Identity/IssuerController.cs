using Microsoft.AspNetCore;
using System.Collections.Immutable;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Restaurant.Modules.Foundation.Domain;
using Restaurant.Modules.Foundation.Identity;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Restaurant.Api.Identity;

[ResponseCache(NoStore = true)]
public sealed class IssuerController(UserManager<RestaurantUser> users) : Controller
{
    [HttpGet("/connect/authorize")]
    public async Task<IActionResult> AuthorizeClient()
    {
        var request = HttpContext.GetOpenIddictServerRequest();
        if (request is null)
        {
            return BadRequest();
        }

        var result = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!result.Succeeded)
        {
            return Challenge(new AuthenticationProperties
            {
                RedirectUri = Request.Path + Request.QueryString
            }, IdentityConstants.ApplicationScheme);
        }

        var user = await users.GetUserAsync(result.Principal);
        if (user is null || !user.IsActive || await users.IsLockedOutAsync(user))
        {
            await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return OidcDenied();
        }

        var roles = await users.GetRolesAsync(user);
        var verifiedMfa = result.Principal.HasClaim(FoundationIdentitySettings.IdentityMfaClaim, "mfa");
        if (roles.Contains(FoundationAccess.GlobalAdminRole) &&
            (!verifiedMfa || !await users.GetTwoFactorEnabledAsync(user)))
        {
            await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return OidcDenied();
        }

        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id.ToString("D"));
        identity.SetClaim(Claims.Name, user.DisplayName);
        identity.SetClaim(FoundationIdentitySettings.IdentityMfaClaim, verifiedMfa ? "mfa" : "pwd");
        identity.SetClaim(FoundationIdentitySettings.SecurityStampClaim, await users.GetSecurityStampAsync(user));
        identity.SetClaims(Claims.Role, roles.ToImmutableArray());
        identity.SetScopes(request.GetScopes());
        identity.SetDestinations(claim => claim.Type switch
        {
            Claims.Name or Claims.Role or FoundationIdentitySettings.IdentityMfaClaim or
                FoundationIdentitySettings.SecurityStampClaim => [Destinations.IdentityToken],
            _ => []
        });

        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private ForbidResult OidcDenied() => Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied
        }),
        OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
}
