using System.Text.Json.Serialization;

namespace Restaurant.Modules.Saas.MenuManagement;

public sealed record MenuCategory(Guid Id, Guid? ParentId, string Name, int SortOrder, bool Archived, long Version);
public sealed record MenuCategoryInput(Guid? ParentId, [property: JsonRequired] string Name,
    [property: JsonRequired] int SortOrder, [property: JsonRequired] bool Archived, [property: JsonRequired] long Version);
public sealed record MenuItem(Guid Id, Guid CategoryId, string Name, int SortOrder, bool Archived,
    decimal Price, int PreparationMinutes, MenuDetails Details, long Version, MenuOffer? Offer = null);
public sealed record MenuItemInput([property: JsonRequired] Guid CategoryId, [property: JsonRequired] string Name,
    [property: JsonRequired] int SortOrder, [property: JsonRequired] bool Archived,
    [property: JsonRequired] decimal Price, [property: JsonRequired] int PreparationMinutes,
    [property: JsonRequired] MenuDetails Details, [property: JsonRequired] long Version, MenuOffer? Offer = null);
public sealed record MenuDetails(string? Description, [property: JsonRequired] string[] Images,
    [property: JsonRequired] string[] Ingredients, [property: JsonRequired] string[]? Allergens,
    [property: JsonRequired] string[] DietLabels, [property: JsonRequired] MenuOption[] Variants,
    [property: JsonRequired] MenuOption[] Portions, [property: JsonRequired] MenuOption[] AddOns,
    [property: JsonRequired] string[] SpiceOptions, [property: JsonRequired] bool AllowSpecialInstructions);
public sealed record MenuOption([property: JsonRequired] string Name, [property: JsonRequired] decimal PriceAdjustment);
public sealed record MenuWindow([property: JsonRequired] int DayOfWeek, [property: JsonRequired] string Start,
    [property: JsonRequired] string End);
public sealed record MenuOverride(Guid ItemId, decimal? Price, int? PreparationMinutes,
    bool? SoldOut, MenuWindow[]? Windows, long Version, MenuOffer? Offer = null);
public sealed record MenuOverrideInput([property: JsonRequired] decimal? Price,
    [property: JsonRequired] int? PreparationMinutes, [property: JsonRequired] bool? SoldOut,
    [property: JsonRequired] MenuWindow[]? Windows, [property: JsonRequired] long Version, MenuOffer? Offer = null);
public sealed record MenuBranch(Guid Id, string Name, bool CanWrite);
public sealed record MenuBranchManagement(string TimeZone, long TimeZoneVersion, MenuOverride[] Overrides,
    MenuCategory[] Categories, MenuItem[] Items);
public sealed record MenuTimeZoneInput([property: JsonRequired] string TimeZone, [property: JsonRequired] long Version);
public sealed record MenuCatalog(MenuCategory[] Categories, MenuItem[] Items);
public sealed record ResolvedMenuCatalog(ResolvedMenuCategory[] Categories, ResolvedMenuItem[] Items);
public sealed record ResolvedMenuCategory(Guid Id, Guid? ParentId, string Name, int SortOrder);
public sealed record ResolvedMenuItem(Guid Id, Guid CategoryId, string Name, int SortOrder, decimal Price,
    int PreparationMinutes, MenuDetails Details, string Status, decimal OriginalPrice, decimal DiscountedPrice, MenuOffer? Offer);

public sealed record MenuOffer([property: JsonRequired] string Kind, [property: JsonRequired] decimal Value,
    [property: JsonRequired] DateTimeOffset StartsAt, [property: JsonRequired] DateTimeOffset EndsAt);
