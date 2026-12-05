using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Restaurant.Modules.Foundation.Identity;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.RestaurantManagement;

public sealed class RestaurantStaffService(
    SaasStore store,
    UserManager<RestaurantUser> users,
    ISaasVerificationDelivery delivery,
    TimeProvider clock,
    ILogger<RestaurantStaffService> logger)
{
    private const string RoleSelect = "SELECT id, name, permissions, version FROM restaurant.roles WHERE tenant_id = @tenantId";

    private const string StaffSelect = """
        SELECT user_id AS UserId, email, role_id AS RoleId, branch_ids AS BranchIds, version
        FROM restaurant.staff WHERE tenant_id = @tenantId
        """;

    private const string InvitationSelect = """
        SELECT id, email, role_id AS RoleId, branch_ids AS BranchIds, expires_at AS ExpiresAt
        FROM restaurant.invitations WHERE tenant_id = @tenantId AND accepted_at IS NULL AND revoked_at IS NULL
        """;

    public Task<ItemList<RestaurantRole>> ListRoles(ClaimsPrincipal user, Guid tenantId, CancellationToken ct,
        bool includeMenuPermissions = false) =>
        RunOwner(user, tenantId, async data =>
        {
            var roles = await data.Read<RestaurantRole>(RoleSelect + " ORDER BY name, id", new { tenantId });
            return new ItemList<RestaurantRole>(roles.Select(role => FilterRole(role, includeMenuPermissions)));
        }, ct);

    public Task<RestaurantRole> CreateRole(ClaimsPrincipal user, Guid tenantId, CreateRestaurantRoleInput input,
        CancellationToken ct, bool includeMenuPermissions = false) =>
        SaveRole(user, tenantId, Guid.CreateVersion7(), input.Name, input.Permissions, 0, ct, includeMenuPermissions);

    public Task<RestaurantRole> UpdateRole(ClaimsPrincipal user, Guid tenantId, Guid roleId, UpdateRestaurantRoleInput input,
        CancellationToken ct, bool includeMenuPermissions = false)
    {
        if (input.Version is null or <= 0)
        {
            throw new SaasProblem(400, "Role version is invalid", "Reload the role and submit its current version.");
        }

        return SaveRole(user, tenantId, roleId, input.Name, input.Permissions, input.Version.Value, ct, includeMenuPermissions);
    }

    private Task<RestaurantRole> SaveRole(ClaimsPrincipal user, Guid tenantId, Guid roleId, string name,
        string[] permissions, long version, CancellationToken ct, bool includeMenuPermissions) =>
        RunOwner(user, tenantId, async data =>
        {
            var roleName = RestaurantValidation.RequiredText(name, 128, "Role name");
            var grants = RestaurantValidation.RolePermissions(permissions, includeMenuPermissions);
            if (!includeMenuPermissions && version > 0)
            {
                // The write checks the same version, so a concurrent permission change cannot be overwritten.
                var stored = await data.Scalar<string[]>("""
                    SELECT permissions FROM restaurant.roles
                    WHERE tenant_id = @tenantId AND id = @roleId AND version = @version
                    """, new { tenantId, roleId, version });
                if (stored is null)
                {
                    throw new SaasProblem(409, "The record changed or already exists",
                        "Reload the latest record before retrying.");
                }

                grants = [.. grants, .. stored.Where(RestaurantValidation.IsMenuPermission)];
            }

            await data.Execute("SELECT restaurant.save_role(@tenantId, @roleId, @roleName, @grants, @version)",
                new { tenantId, roleId, roleName, grants, version });
            var role = await data.Require<RestaurantRole>(RoleSelect + " AND id = @roleId", new { tenantId, roleId });
            return FilterRole(role, includeMenuPermissions);
        }, ct);

    private static RestaurantRole FilterRole(RestaurantRole role, bool includeMenuPermissions) =>
        includeMenuPermissions ? role : role with
        {
            Permissions = role.Permissions.Where(permission => !RestaurantValidation.IsMenuPermission(permission)).ToArray()
        };

    public Task<ItemList<RestaurantStaffMember>> ListStaff(ClaimsPrincipal user, Guid tenantId, CancellationToken ct) =>
        RunOwner(user, tenantId, async data => new ItemList<RestaurantStaffMember>(
            await data.Read<RestaurantStaffMember>(StaffSelect + " ORDER BY email, user_id", new { tenantId })), ct);

    public Task<RestaurantStaffMember> SaveStaff(ClaimsPrincipal user, Guid tenantId, Guid userId,
        UpdateRestaurantStaffInput input, CancellationToken ct) =>
        RunOwner(user, tenantId, async data =>
        {
            await data.Execute("SELECT restaurant.save_staff(@tenantId, @userId, @roleId, @branches, @version)", new
            {
                tenantId,
                userId,
                roleId = SaasAccess.RequiredId(input.RoleId),
                branches = RestaurantValidation.Branches(input.BranchIds),
                version = RestaurantValidation.Version(input.Version)
            });
            return await data.Require<RestaurantStaffMember>(StaffSelect + " AND user_id = @userId", new { tenantId, userId });
        }, ct);

    public Task<int> RemoveStaff(ClaimsPrincipal user, Guid tenantId, Guid userId, long? version, CancellationToken ct) =>
        RunOwner(user, tenantId, data => data.Execute("SELECT restaurant.remove_staff(@tenantId, @userId, @version)",
            new { tenantId, userId, version = RestaurantValidation.Version(version) }), ct);

    public Task<ItemList<RestaurantInvitation>> ListInvitations(ClaimsPrincipal user, Guid tenantId, CancellationToken ct) =>
        RunOwner(user, tenantId, async data => new ItemList<RestaurantInvitation>(
            await data.Read<RestaurantInvitation>(InvitationSelect + " ORDER BY expires_at DESC, id", new { tenantId })), ct);

    public async Task<RestaurantInvitation> Invite(ClaimsPrincipal user, Guid tenantId, CreateRestaurantInvitationInput input,
        CancellationToken ct)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var invitation = await RunOwner(user, tenantId, async data =>
        {
            if (!delivery.IsAvailable)
            {
                throw new SaasProblem(503, "Staff invitation delivery is unavailable");
            }

            var email = RestaurantValidation.Email(input.Email, "Staff email")
                ?? throw new SaasProblem(400, "Enter an email address for the invitation");
            var id = Guid.CreateVersion7();
            await data.Execute("""
                SELECT restaurant.invite_staff(@tenantId, @id, @email, @roleId, @branches, @tokenHash, @expiresAt)
                """, new
                {
                    tenantId,
                    id,
                    email,
                    roleId = SaasAccess.RequiredId(input.RoleId),
                    branches = RestaurantValidation.Branches(input.BranchIds),
                    tokenHash = RestaurantValidation.TokenHash(token),
                    expiresAt = clock.GetUtcNow().AddHours(24)
                });
            return await data.Require<RestaurantInvitation>(InvitationSelect + " AND id = @id", new { tenantId, id });
        }, ct);

        try
        {
            await delivery.Deliver(invitation.Email, token, "staff-invitation", ct);
        }
        catch (Exception error) when (error is SmtpException or IOException or TimeoutException)
        {
            logger.LogWarning("Staff invitation delivery failed.");
            throw new SaasProblem(503, "Staff invitation delivery is unavailable",
                "Revoke the pending invitation before retrying.");
        }

        return invitation;
    }

    public Task<int> RevokeInvitation(ClaimsPrincipal user, Guid tenantId, Guid invitationId, CancellationToken ct) =>
        RunOwner(user, tenantId, data => data.Execute("SELECT restaurant.revoke_invitation(@tenantId, @invitationId)",
            new { tenantId, invitationId }), ct);

    public Task<RestaurantInvitationAccepted> Accept(ClaimsPrincipal user, AcceptRestaurantInvitationInput input,
        CancellationToken ct) =>
        store.Run(SaasAccess.RequireUser(user), null, data => Accept(data, RestaurantValidation.TokenHash(input.Token)), ct);

    public Task<RestaurantInvitationAccepted> Register(ClaimsPrincipal user, RegisterRestaurantInvitationInput input,
        CancellationToken ct)
    {
        if (user.Identity?.IsAuthenticated == true)
        {
            return Accept(user, new AcceptRestaurantInvitationInput(input.Token), ct);
        }

        var tokenHash = RestaurantValidation.TokenHash(input.Token);
        var displayName = RestaurantValidation.RequiredText(input.DisplayName, 128, "Display name");
        return store.Run(null, null, async data =>
        {
            var email = await data.Scalar<string>("SELECT restaurant.invitation_email(@tokenHash)", new { tokenHash })
                ?? throw new SaasProblem(404, "Invitation unavailable");
            await data.Execute("SELECT pg_advisory_xact_lock(hashtextextended(@email, 72003))",
                new { email = users.NormalizeEmail(email) });
            if (await users.FindByEmailAsync(email) is not null)
            {
                throw new SaasProblem(409, "An account already exists for this email",
                    "Sign in to that account and enter your invitation code.");
            }

            var account = new RestaurantUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = displayName
            };
            var result = await users.CreateAsync(account, input.Password);
            if (!result.Succeeded)
            {
                throw new SaasProblem(400, "The account could not be created",
                    "Use a password with at least 12 characters, uppercase and lowercase letters, a digit and a symbol.");
            }

            await data.Execute("SELECT set_config('restaurant.user_id', @actor, true)",
                new { actor = account.Id.ToString("D") });
            return await Accept(data, tokenHash);
        }, ct);
    }

    private static async Task<RestaurantInvitationAccepted> Accept(SaasData data, string tokenHash) =>
        new(await data.Scalar<Guid>("SELECT restaurant.accept_invitation(@tokenHash)", new { tokenHash }));

    private Task<T> RunOwner<T>(ClaimsPrincipal user, Guid tenantId, Func<SaasData, Task<T>> operation, CancellationToken ct) =>
        store.Run(SaasAccess.RequireUser(user), tenantId, async data =>
        {
            await data.RequireOwner(tenantId);
            return await operation(data);
        }, ct);
}
