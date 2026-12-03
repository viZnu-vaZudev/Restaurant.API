using System.Security.Claims;
using Restaurant.Modules.Foundation.Domain;

namespace Restaurant.Modules.Foundation.Application;

public interface IFoundationRepository
{
    Task<bool> IsReadyAsync(CancellationToken cancellationToken);
    Task<bool> HasActivePortalMembershipAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed class FoundationService(IFoundationRepository repository)
{
    public Task<bool> IsReadyAsync(CancellationToken cancellationToken) =>
        repository.IsReadyAsync(cancellationToken);

    public Task<bool> HasAppAccessAsync(
        ClaimsPrincipal principal,
        FoundationApp app,
        CancellationToken cancellationToken)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Task.FromResult(false);
        }

        return app switch
        {
            FoundationApp.GlobalAdmin => Task.FromResult(
                principal.IsInRole(FoundationAccess.GlobalAdminRole) &&
                principal.HasClaim(FoundationAccess.MfaClaim, "true")),
            FoundationApp.Portal => repository.HasActivePortalMembershipAsync(userId, cancellationToken),
            _ => Task.FromResult(false)
        };
    }
}
