using System.Security.Claims;
using Restaurant.Modules.Foundation.Domain;

namespace Restaurant.Modules.Saas.Application;

public sealed class SaasProblem(int status, string title, string? detail = null) : Exception(title)
{
    public int Status { get; } = status;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
}

public static class SaasAccess
{
    public static IReadOnlySet<string> PermissionNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "saas.tenants.read", "saas.tenants.write", "saas.plans.read", "saas.plans.write",
        "saas.subscriptions.read", "saas.subscriptions.write", "saas.payments.verify",
        "saas.settings.read", "saas.settings.write", "saas.support.read", "saas.support.write",
        "saas.support.access", "saas.announcements.read", "saas.announcements.write",
        "saas.platform.read", "saas.audit.read", "saas.admin_permissions.manage"
    };

    public static Guid RequireUser(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
        {
            throw new SaasProblem(401, "Sign-in required");
        }

        return userId;
    }

    public static Guid RequireAdmin(ClaimsPrincipal principal)
    {
        var user = RequireUser(principal);
        if (!principal.IsInRole(FoundationAccess.GlobalAdminRole) || !principal.HasClaim(FoundationAccess.MfaClaim, "true"))
        {
            throw new SaasProblem(403, "Global Admin authentication required");
        }

        return user;
    }

    public static string RequiredText(string? value) => string.IsNullOrWhiteSpace(value)
        ? throw new SaasProblem(400, "A required value is empty")
        : value.Trim();

    public static Guid RequiredId(Guid value) => value == Guid.Empty
        ? throw new SaasProblem(400, "A required identifier is invalid")
        : value;
}
