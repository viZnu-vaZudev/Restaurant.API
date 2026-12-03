using Microsoft.AspNetCore.Identity;

namespace Restaurant.Modules.Foundation.Identity;

public sealed class RestaurantUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public bool IsActive { get; set; } = true;
}
