using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.RestaurantManagement;

namespace Restaurant.Api.RestaurantManagement;

[Route("api/v1/restaurant/tenants/{tenantId:guid}")]
public sealed class RestaurantStaffController(RestaurantStaffService staff) : RestaurantController
{
    [HttpGet("roles")]
    public Task<ItemList<RestaurantRole>> ListRoles(Guid tenantId, CancellationToken ct) =>
        staff.ListRoles(User, tenantId, ct);

    [HttpPost("roles")]
    public Task<RestaurantRole> CreateRole(Guid tenantId, CreateRestaurantRoleInput input, CancellationToken ct) =>
        staff.CreateRole(User, tenantId, input, ct);

    [HttpPut("roles/{roleId:guid}")]
    public Task<RestaurantRole> UpdateRole(Guid tenantId, Guid roleId, UpdateRestaurantRoleInput input, CancellationToken ct) =>
        staff.UpdateRole(User, tenantId, roleId, input, ct);

    [HttpGet("staff")]
    public Task<ItemList<RestaurantStaffMember>> ListStaff(Guid tenantId, CancellationToken ct) =>
        staff.ListStaff(User, tenantId, ct);

    [HttpPut("staff/{userId:guid}")]
    public Task<RestaurantStaffMember> UpdateStaff(Guid tenantId, Guid userId, UpdateRestaurantStaffInput input, CancellationToken ct) =>
        staff.SaveStaff(User, tenantId, userId, input, ct);

    [HttpDelete("staff/{userId:guid}")]
    public async Task<IActionResult> RemoveStaff(Guid tenantId, Guid userId, [FromQuery] long? version, CancellationToken ct)
    {
        await staff.RemoveStaff(User, tenantId, userId, version, ct);
        return NoContent();
    }

    [HttpGet("invitations")]
    public Task<ItemList<RestaurantInvitation>> ListInvitations(Guid tenantId, CancellationToken ct) =>
        staff.ListInvitations(User, tenantId, ct);

    [HttpPost("invitations")]
    public Task<RestaurantInvitation> Invite(Guid tenantId, CreateRestaurantInvitationInput input, CancellationToken ct) =>
        staff.Invite(User, tenantId, input, ct);

    [HttpDelete("invitations/{invitationId:guid}")]
    public async Task<IActionResult> RevokeInvitation(Guid tenantId, Guid invitationId, CancellationToken ct)
    {
        await staff.RevokeInvitation(User, tenantId, invitationId, ct);
        return NoContent();
    }
}

[Route("api/v1/restaurant/invitations")]
[EnableRateLimiting("identity")]
public sealed class RestaurantInvitationController(RestaurantStaffService staff) : RestaurantController
{
    [HttpPost("accept")]
    public Task<RestaurantInvitationAccepted> Accept(AcceptRestaurantInvitationInput input, CancellationToken ct) =>
        staff.Accept(User, input, ct);

    [HttpPost("register")]
    public Task<RestaurantInvitationAccepted> Register(RegisterRestaurantInvitationInput input, CancellationToken ct) =>
        staff.Register(User, input, ct);
}
