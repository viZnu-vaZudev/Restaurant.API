using System.Security.Claims;
using System.Text.Json;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.RestaurantManagement;

public sealed class RestaurantProfileService(SaasStore store)
{
    public Task<ItemList<RestaurantTenant>> ListTenants(ClaimsPrincipal user, CancellationToken ct) =>
        store.Run(SaasAccess.RequireUser(user), null, async data => new ItemList<RestaurantTenant>(
            await data.Read<RestaurantTenant>("SELECT id, name, is_owner AS IsOwner FROM restaurant.list_tenants()")), ct);

    public Task<bool> HasPortalAccess(ClaimsPrincipal user, CancellationToken ct) =>
        store.Run(SaasAccess.RequireUser(user), null,
            data => data.Scalar<bool>("SELECT EXISTS (SELECT 1 FROM restaurant.list_tenants())"), ct);

    public Task<ItemList<RestaurantBranch>> ListBranches(ClaimsPrincipal user, Guid tenantId, CancellationToken ct) =>
        store.Run(SaasAccess.RequireUser(user), tenantId, async data => new ItemList<RestaurantBranch>(
            await data.Read<RestaurantBranch>(
                "SELECT id, name, can_manage_profile AS CanManageProfile FROM restaurant.list_branches(@tenantId)", new { tenantId })), ct);

    public Task<RestaurantProfile> ReadRestaurant(ClaimsPrincipal user, Guid tenantId, CancellationToken ct) =>
        RunProfile(user, tenantId, null, null, async data =>
        {
            var row = await Read(data, tenantId, null);
            return new RestaurantProfile(tenantId, row.Name, row.Address, row.Phone, row.Email, Parse(row.Branding), row.Version);
        }, ct);

    public Task<RestaurantProfile> SaveRestaurant(ClaimsPrincipal user, Guid tenantId, RestaurantProfileInput input, CancellationToken ct) =>
        RunProfile(user, tenantId, null, input, async data =>
        {
            var row = await Read(data, tenantId, null);
            return new RestaurantProfile(tenantId, row.Name, row.Address, row.Phone, row.Email, Parse(row.Branding), row.Version);
        }, ct);

    public Task<BranchProfile> ReadBranch(ClaimsPrincipal user, Guid tenantId, Guid branchId, CancellationToken ct) =>
        RunProfile(user, tenantId, branchId, null, data => ReadBranch(data, tenantId, branchId), ct);

    public Task<BranchProfile> SaveBranch(ClaimsPrincipal user, Guid tenantId, Guid branchId, RestaurantProfileInput input,
        CancellationToken ct) =>
        RunProfile(user, tenantId, branchId, input, data => ReadBranch(data, tenantId, branchId), ct);

    private Task<T> RunProfile<T>(ClaimsPrincipal user, Guid tenantId, Guid? branchId, RestaurantProfileInput? input,
        Func<SaasData, Task<T>> read, CancellationToken ct) =>
        store.Run(SaasAccess.RequireUser(user), tenantId, async data =>
        {
            await data.Execute("SELECT set_config('restaurant.branch_id', @scope, true)",
                new { scope = branchId?.ToString("D") ?? "" });
            if (input is not null)
            {
                await data.Execute("""
                    SELECT restaurant.save_profile(@tenantId, @branchId, @name, @address, @phone, @email,
                        CAST(@branding AS jsonb), @version)
                    """, new
                    {
                        tenantId,
                        branchId,
                        name = RestaurantValidation.RequiredText(input.Name, 128, "Name"),
                        address = RestaurantValidation.OptionalText(input.Address, 500, "Address"),
                        phone = RestaurantValidation.OptionalText(input.Phone, 50, "Phone"),
                        email = RestaurantValidation.Email(input.Email, "Email"),
                        branding = JsonSerializer.Serialize(RestaurantValidation.Branding(input.Branding), SaasData.JsonOptions),
                        version = RestaurantValidation.Version(input.Version)
                    });
            }

            return await read(data);
        }, ct);

    private static Task<ProfileRow> Read(SaasData data, Guid tenantId, Guid? branchId) =>
        data.Require<ProfileRow>("""
            SELECT name, address, phone, email, branding::text, version, inherited_branding::text AS InheritedBranding
            FROM restaurant.read_profile(@tenantId, @branchId)
            """, new { tenantId, branchId });

    private static async Task<BranchProfile> ReadBranch(SaasData data, Guid tenantId, Guid branchId)
    {
        var row = await Read(data, tenantId, branchId);
        var branding = Parse(row.Branding);
        var inherited = Parse(row.InheritedBranding);
        return new BranchProfile(branchId, row.Name, row.Address, row.Phone, row.Email, branding, row.Version,
            branding.WithDefaults(inherited), inherited);
    }

    private static RestaurantBranding Parse(string? json) =>
        json is null ? RestaurantBranding.Empty :
        JsonSerializer.Deserialize<RestaurantBranding>(json, SaasData.JsonOptions) ?? RestaurantBranding.Empty;

    private sealed record ProfileRow(string Name, string? Address, string? Phone, string? Email,
        string? Branding, long Version, string? InheritedBranding);
}
