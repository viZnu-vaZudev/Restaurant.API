using System.ComponentModel.DataAnnotations;

namespace Restaurant.Modules.Saas.RestaurantManagement;

public sealed record RestaurantTenant(Guid Id, string Name, bool IsOwner);
public sealed record RestaurantBranch(Guid Id, string Name, bool CanManageProfile);
public sealed record RestaurantBranding(
    string? LogoUrl, string? PrimaryColor, string? SecondaryColor, string? BannerUrl,
    string? ContactEmail, string? ContactPhone, string? WebsiteUrl, string? FacebookUrl, string? InstagramUrl,
    string? WelcomeMessage, string? ThanksMessage, string? Language)
{
    public static RestaurantBranding Empty { get; } = new(null, null, null, null, null, null, null, null, null, null, null, null);

    public RestaurantBranding WithDefaults(RestaurantBranding defaults) => new(
        LogoUrl ?? defaults.LogoUrl, PrimaryColor ?? defaults.PrimaryColor, SecondaryColor ?? defaults.SecondaryColor,
        BannerUrl ?? defaults.BannerUrl, ContactEmail ?? defaults.ContactEmail, ContactPhone ?? defaults.ContactPhone,
        WebsiteUrl ?? defaults.WebsiteUrl, FacebookUrl ?? defaults.FacebookUrl, InstagramUrl ?? defaults.InstagramUrl,
        WelcomeMessage ?? defaults.WelcomeMessage, ThanksMessage ?? defaults.ThanksMessage, Language ?? defaults.Language);
}

public sealed record RestaurantProfile(
    Guid Id, string Name, string? Address, string? Phone, string? Email, RestaurantBranding Branding, long Version);
public sealed record BranchProfile(
    Guid Id, string Name, string? Address, string? Phone, string? Email, RestaurantBranding Branding, long Version,
    RestaurantBranding EffectiveBranding, RestaurantBranding InheritedBranding);
public sealed record RestaurantProfileInput(
    [Required, StringLength(128)] string Name, [StringLength(500)] string? Address,
    [StringLength(50)] string? Phone, [StringLength(254)] string? Email,
    [Required] RestaurantBranding Branding, [Required] long? Version);

public sealed record RestaurantRole(Guid Id, string Name, string[] Permissions, long Version)
{
    // Npgsql exposes SQL arrays as System.Array in result metadata.
    internal RestaurantRole(Guid id, string name, Array permissions, long version)
        : this(id, name, (string[])permissions, version) { }
}
public sealed record CreateRestaurantRoleInput([Required, StringLength(128)] string Name, [Required] string[] Permissions);
public sealed record UpdateRestaurantRoleInput(
    [Required, StringLength(128)] string Name, [Required] string[] Permissions, [Required] long? Version);
public sealed record RestaurantStaffMember(Guid UserId, string Email, Guid RoleId, Guid[] BranchIds, long Version)
{
    internal RestaurantStaffMember(Guid userId, string email, Guid roleId, Array branchIds, long version)
        : this(userId, email, roleId, (Guid[])branchIds, version) { }
}
public sealed record UpdateRestaurantStaffInput(Guid RoleId, [Required] Guid[] BranchIds, [Required] long? Version);
public sealed record RestaurantInvitation(Guid Id, string Email, Guid RoleId, Guid[] BranchIds, DateTimeOffset ExpiresAt)
{
    internal RestaurantInvitation(Guid id, string email, Guid roleId, Array branchIds, DateTimeOffset expiresAt)
        : this(id, email, roleId, (Guid[])branchIds, expiresAt) { }
}
public sealed record CreateRestaurantInvitationInput([Required, StringLength(254)] string Email, Guid RoleId, [Required] Guid[] BranchIds);
public sealed record AcceptRestaurantInvitationInput([Required, StringLength(64, MinimumLength = 64)] string Token);
public sealed record RegisterRestaurantInvitationInput(
    [Required, StringLength(64, MinimumLength = 64)] string Token,
    [Required, StringLength(128)] string DisplayName,
    [Required, StringLength(128, MinimumLength = 12)] string Password);
public sealed record RestaurantInvitationAccepted(Guid TenantId);
