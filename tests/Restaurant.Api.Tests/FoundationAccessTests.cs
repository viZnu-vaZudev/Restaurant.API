using System.Security.Claims;
using Restaurant.Modules.Foundation.Application;
using Restaurant.Modules.Foundation.Domain;

namespace Restaurant.Api.Tests;

public sealed class FoundationAccessTests
{
    [Fact]
    public async Task Portal_access_uses_only_the_authenticated_user_membership()
    {
        var userId = Guid.NewGuid();
        var repository = new MembershipRepository(userId);
        var handler = new FoundationService(repository);

        Assert.True(await handler.HasAppAccessAsync(Principal(userId), FoundationApp.Portal, default));
        Assert.Equal(userId, repository.ObservedUser);

        var other = Guid.NewGuid();
        Assert.False(await handler.HasAppAccessAsync(Principal(other), FoundationApp.Portal, default));
        Assert.Equal(other, repository.ObservedUser);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task Global_admin_requires_role_and_verified_mfa(bool role, bool mfa, bool expected)
    {
        var user = Guid.NewGuid();
        var repository = new MembershipRepository(user);
        var handler = new FoundationService(repository);
        var identity = (ClaimsIdentity)Principal(user).Identity!;
        if (role)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, FoundationAccess.GlobalAdminRole));
        }
        if (mfa)
        {
            identity.AddClaim(new Claim(FoundationAccess.MfaClaim, "true"));
        }

        Assert.Equal(expected, await handler.HasAppAccessAsync(
            new ClaimsPrincipal(identity), FoundationApp.GlobalAdmin, default));
        Assert.Null(repository.ObservedUser);
    }

    [Fact]
    public void Foundation_module_does_not_depend_on_api_host()
    {
        var references = typeof(FoundationService).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(references, assembly => assembly.Name == "Restaurant.Api");
    }

    private static ClaimsPrincipal Principal(Guid userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString("D"))], "test"));

    private sealed class MembershipRepository(Guid memberId) : IFoundationRepository
    {
        public Guid? ObservedUser { get; private set; }

        public Task<bool> IsReadyAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> HasActivePortalMembershipAsync(Guid userId, CancellationToken cancellationToken)
        {
            ObservedUser = userId;
            return Task.FromResult(userId == memberId);
        }
    }
}
