using Microsoft.AspNetCore.Mvc;
using Restaurant.Api.Saas;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.MenuManagement;
using Restaurant.Modules.Saas.RestaurantManagement;

namespace Restaurant.Api.MenuManagement;

[ApiController]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true)]
[TypeFilter(typeof(SaasExceptionFilter))]
[RequestSizeLimit(524288)]
[Route("api/v1/menu/tenants/{tenantId:guid}")]
public sealed class MenuController(MenuService menus, RestaurantStaffService staff) : ControllerBase
{
    [HttpGet("catalog")]
    public Task<MenuCatalog> Catalog(Guid tenantId, CancellationToken ct) => menus.Catalog(User, tenantId, ct);

    [HttpPut("categories/{categoryId:guid}")]
    public async Task<IActionResult> SaveCategory(Guid tenantId, Guid categoryId, MenuCategoryInput input,
        CancellationToken ct)
    {
        await menus.SaveCategory(User, tenantId, categoryId, input, ct);
        return NoContent();
    }

    [HttpPut("items/{itemId:guid}")]
    public async Task<IActionResult> SaveItem(Guid tenantId, Guid itemId, MenuItemInput input, CancellationToken ct)
    {
        await menus.SaveItem(User, tenantId, itemId, input, ct);
        return NoContent();
    }

    [HttpGet("roles")]
    public Task<ItemList<RestaurantRole>> ListRoles(Guid tenantId, CancellationToken ct) =>
        staff.ListRoles(User, tenantId, ct, includeMenuPermissions: true);

    [HttpPost("roles")]
    public Task<RestaurantRole> CreateRole(Guid tenantId, CreateRestaurantRoleInput input, CancellationToken ct) =>
        staff.CreateRole(User, tenantId, input, ct, includeMenuPermissions: true);

    [HttpPut("roles/{roleId:guid}")]
    public Task<RestaurantRole> UpdateRole(Guid tenantId, Guid roleId, UpdateRestaurantRoleInput input, CancellationToken ct) =>
        staff.UpdateRole(User, tenantId, roleId, input, ct, includeMenuPermissions: true);

    [HttpGet("branches")]
    public Task<MenuBranch[]> Branches(Guid tenantId, CancellationToken ct) => menus.Branches(User, tenantId, ct);

    [HttpGet("branches/{branchId:guid}/overrides")]
    public Task<MenuBranchManagement> BranchManagement(Guid tenantId, Guid branchId, CancellationToken ct) =>
        menus.BranchManagement(User, tenantId, branchId, ct);

    [HttpPut("branches/{branchId:guid}/overrides/{itemId:guid}")]
    public async Task<IActionResult> SaveOverride(Guid tenantId, Guid branchId, Guid itemId, MenuOverrideInput input,
        CancellationToken ct)
    {
        await menus.SaveOverride(User, tenantId, branchId, itemId, input, ct);
        return NoContent();
    }

    [HttpPut("branches/{branchId:guid}/timezone")]
    public async Task<IActionResult> SaveTimeZone(Guid tenantId, Guid branchId, MenuTimeZoneInput input, CancellationToken ct)
    {
        await menus.SaveTimeZone(User, tenantId, branchId, input, ct);
        return NoContent();
    }

    [HttpGet("branches/{branchId:guid}/public-catalog")]
    public Task<ResolvedMenuCatalog> PublicCatalog(Guid tenantId, Guid branchId,
        CancellationToken ct) =>
        menus.PublicCatalog(tenantId, branchId, ct);

    [HttpGet("branches/{branchId:guid}/catalog")]
    public Task<ResolvedMenuCatalog> BranchCatalog(Guid tenantId, Guid branchId,
        [FromQuery] bool includeScheduledUnavailable, CancellationToken ct) =>
        menus.BranchCatalog(User, tenantId, branchId, includeScheduledUnavailable, ct);
}
