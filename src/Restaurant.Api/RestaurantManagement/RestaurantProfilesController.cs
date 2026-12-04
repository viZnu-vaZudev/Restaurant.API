using Microsoft.AspNetCore.Mvc;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.RestaurantManagement;

namespace Restaurant.Api.RestaurantManagement;

[Route("api/v1/restaurant/tenants")]
public sealed class RestaurantProfilesController(RestaurantProfileService profiles) : RestaurantController
{
    [HttpGet]
    public Task<ItemList<RestaurantTenant>> ListTenants(CancellationToken ct) => profiles.ListTenants(User, ct);

    [HttpGet("{tenantId:guid}/profile")]
    public Task<RestaurantProfile> GetRestaurant(Guid tenantId, CancellationToken ct) =>
        profiles.ReadRestaurant(User, tenantId, ct);

    [HttpPut("{tenantId:guid}/profile")]
    public Task<RestaurantProfile> PutRestaurant(Guid tenantId, RestaurantProfileInput input, CancellationToken ct) =>
        profiles.SaveRestaurant(User, tenantId, input, ct);

    [HttpGet("{tenantId:guid}/branches")]
    public Task<ItemList<RestaurantBranch>> ListBranches(Guid tenantId, CancellationToken ct) =>
        profiles.ListBranches(User, tenantId, ct);

    [HttpGet("{tenantId:guid}/branches/{branchId:guid}/profile")]
    public Task<BranchProfile> GetBranch(Guid tenantId, Guid branchId, CancellationToken ct) =>
        profiles.ReadBranch(User, tenantId, branchId, ct);

    [HttpPut("{tenantId:guid}/branches/{branchId:guid}/profile")]
    public Task<BranchProfile> PutBranch(Guid tenantId, Guid branchId, RestaurantProfileInput input, CancellationToken ct) =>
        profiles.SaveBranch(User, tenantId, branchId, input, ct);
}
