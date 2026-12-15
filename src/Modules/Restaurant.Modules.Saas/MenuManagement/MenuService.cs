using System.Security.Claims;
using System.Text.Json;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.MenuManagement;

public sealed class MenuService(SaasStore store, TimeProvider clock)
{
    public Task<MenuCatalog> Catalog(ClaimsPrincipal user, Guid tenantId, CancellationToken ct) =>
        Read<MenuCatalog>(user, tenantId, "SELECT menu.read_catalog(@tenantId)::text", new { tenantId }, ct);

    public Task<MenuBranch[]> Branches(ClaimsPrincipal user, Guid tenantId, CancellationToken ct) =>
        Read<MenuBranch[]>(user, tenantId, "SELECT menu.list_branches(@tenantId)::text", new { tenantId }, ct);

    public Task<MenuBranchManagement> BranchManagement(ClaimsPrincipal user, Guid tenantId, Guid branchId,
        CancellationToken ct) => Read<MenuBranchManagement>(user, tenantId,
            "SELECT menu.resolve_branch(@tenantId, @branchId)::text",
            new { tenantId, branchId }, ct, branchId);

    public async Task<ResolvedMenuCatalog> BranchCatalog(ClaimsPrincipal user, Guid tenantId, Guid branchId,
        bool includeScheduledUnavailable, CancellationToken ct)
    {
        var branch = await BranchManagement(user, tenantId, branchId, ct);
        return Resolve(branch, includeScheduledUnavailable);
    }

    public Task<ResolvedMenuCatalog> PublicCatalog(Guid tenantId, Guid branchId, CancellationToken ct) =>
        store.Run(null, SaasAccess.RequiredId(tenantId), async data =>
        {
            var json = await data.Scalar<string>("SELECT menu.public_branch(@tenantId, @branchId)::text",
                new { tenantId, branchId = SaasAccess.RequiredId(branchId) });
            var branch = JsonSerializer.Deserialize<MenuBranchManagement>(json!, SaasData.JsonOptions)!;
            return Resolve(branch, false);
        }, ct);

    private ResolvedMenuCatalog Resolve(MenuBranchManagement branch, bool includeScheduledUnavailable)
    {
        var zone = MenuSchedule.Zone(branch.TimeZone);
        var instant = clock.GetUtcNow();
        var roots = branch.Categories.Where(category => category is { Archived: false, ParentId: null })
            .Select(category => category.Id).ToHashSet();
        var categories = branch.Categories.Where(category =>
            !category.Archived && (category.ParentId is not Guid parent || roots.Contains(parent)))
            .Select(category => new ResolvedMenuCategory(category.Id, category.ParentId, category.Name, category.SortOrder))
            .ToArray();
        var activeCategories = categories.Select(category => category.Id).ToHashSet();
        var overrides = branch.Overrides.ToDictionary(value => value.ItemId);
        var items = branch.Items.Where(item => !item.Archived && activeCategories.Contains(item.CategoryId))
            .Select(item =>
            {
                var local = overrides.GetValueOrDefault(item.Id);
                var status = local?.SoldOut == true ? "soldOut"
                    : MenuSchedule.IsAvailable(local?.Windows, zone, instant) ? "available" : "scheduledUnavailable";
                var original = local?.Price ?? item.Price;
                var offer = MenuOffers.Active(local?.Offer, instant) ?? MenuOffers.Active(item.Offer, instant);
                var discounted = MenuOffers.Discount(original, offer);
                return new ResolvedMenuItem(item.Id, item.CategoryId, item.Name, item.SortOrder,
                    discounted, local?.PreparationMinutes ?? item.PreparationMinutes,
                    item.Details, status, original, discounted, offer);
            })
            .Where(item => includeScheduledUnavailable || item.Status != "scheduledUnavailable")
            .ToArray();
        return new ResolvedMenuCatalog(categories, items);
    }

    public Task SaveCategory(ClaimsPrincipal user, Guid tenantId, Guid categoryId, MenuCategoryInput input,
        CancellationToken ct) => Write(user, tenantId, """
            SELECT menu.save_category(@tenantId, @categoryId, @parentId, @name, @sortOrder, @archived, @version)
            """, () => new
        {
            tenantId,
            categoryId = SaasAccess.RequiredId(categoryId),
            parentId = input.ParentId is Guid id ? SaasAccess.RequiredId(id) : (Guid?)null,
            name = MenuValidation.Name(input.Name),
            sortOrder = MenuValidation.Order(input.SortOrder),
            archived = input.Archived,
            version = MenuValidation.Version(input.Version)
        }, ct);

    public Task SaveItem(ClaimsPrincipal user, Guid tenantId, Guid itemId, MenuItemInput input,
        CancellationToken ct) => Write(user, tenantId, """
            SELECT menu.save_item_with_offer(@tenantId, @itemId, @categoryId, @name, @sortOrder, @archived, @price,
                @preparationMinutes, CAST(@details AS jsonb), @version, CAST(@offer AS jsonb))
            """, () => new
        {
            tenantId,
            itemId = SaasAccess.RequiredId(itemId),
            categoryId = SaasAccess.RequiredId(input.CategoryId),
            name = MenuValidation.Name(input.Name),
            sortOrder = MenuValidation.Order(input.SortOrder),
            archived = input.Archived,
            price = MenuValidation.Price(input.Price),
            preparationMinutes = MenuValidation.Minutes(input.PreparationMinutes),
            details = JsonSerializer.Serialize(MenuValidation.Details(input.Details), SaasData.JsonOptions),
            offer = OfferJson(input.Offer),
            version = MenuValidation.Version(input.Version)
        }, ct);

    public Task SaveOverride(ClaimsPrincipal user, Guid tenantId, Guid branchId, Guid itemId,
        MenuOverrideInput input, CancellationToken ct) => Write(user, tenantId, """
            SELECT menu.save_override_with_offer(@tenantId, @branchId, @itemId, @price, @preparationMinutes,
                @soldOut, CAST(@windows AS jsonb), @version, CAST(@offer AS jsonb))
            """, () =>
        {
            MenuSchedule.Validate(input.Windows);
            return new
            {
                tenantId,
                branchId = SaasAccess.RequiredId(branchId),
                itemId = SaasAccess.RequiredId(itemId),
                price = input.Price is decimal price ? MenuValidation.Price(price) : (decimal?)null,
                preparationMinutes = input.PreparationMinutes is int minutes ? MenuValidation.Minutes(minutes) : (int?)null,
                soldOut = input.SoldOut,
                offer = OfferJson(input.Offer),
                windows = input.Windows is null ? null : JsonSerializer.Serialize(input.Windows, SaasData.JsonOptions),
                version = MenuValidation.Version(input.Version)
            };
        }, ct, branchId);

    public Task SaveTimeZone(ClaimsPrincipal user, Guid tenantId, Guid branchId, MenuTimeZoneInput input,
        CancellationToken ct) => Write(user, tenantId, """
            SELECT menu.save_branch_timezone(@tenantId, @branchId, @timeZone, @version)
            """, () => new
        {
            tenantId,
            branchId = SaasAccess.RequiredId(branchId),
            timeZone = MenuSchedule.Zone(input.TimeZone).Id,
            version = MenuValidation.Version(input.Version)
        }, ct, branchId);

    private static string? OfferJson(MenuOffer? offer)
    {
        MenuOffers.Validate(offer);
        return offer is null ? null : JsonSerializer.Serialize(offer, SaasData.JsonOptions);
    }

    private Task<T> Read<T>(ClaimsPrincipal user, Guid tenantId, string sql, object parameters,
        CancellationToken ct, Guid? branchId = null) => Run(user, tenantId, branchId, async data =>
        {
            var json = await data.Scalar<string>(sql, parameters)
                ?? throw new InvalidOperationException("The menu query did not return its projection.");
            return JsonSerializer.Deserialize<T>(json, SaasData.JsonOptions)
                ?? throw new InvalidOperationException("The menu query returned an invalid projection.");
        }, ct);

    private Task Write(ClaimsPrincipal user, Guid tenantId, string sql, Func<object> parameters,
        CancellationToken ct, Guid? branchId = null) =>
        Run(user, tenantId, branchId, data => data.Execute(sql, parameters()), ct);

    private Task<T> Run<T>(ClaimsPrincipal user, Guid tenantId, Guid? branchId, Func<SaasData, Task<T>> execute,
        CancellationToken ct) => store.Run(SaasAccess.RequireUser(user), SaasAccess.RequiredId(tenantId), async data =>
        {
            if (branchId is Guid id)
            {
                var scope = SaasAccess.RequiredId(id).ToString("D");
                await data.Execute("SELECT set_config('restaurant.branch_id', @scope, true)", new { scope });
            }

            return await execute(data);
        }, ct);
}
