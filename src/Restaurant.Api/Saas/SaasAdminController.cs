using Microsoft.AspNetCore.Mvc;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Saas;

[Route("api/v1/saas/admin")]
public sealed class SaasAdminController(
    SaasTenantService tenants,
    SaasCommercialService commercial,
    SaasOperationsService operations,
    SaasRegistrationService registration,
    SaasAdminQueryService queries) : SaasController
{
    [HttpGet("dashboard")]
    public Task<AdminDashboard> Dashboard(CancellationToken ct) => queries.Dashboard(User, ct);

    [HttpGet("tenants/page")]
    public Task<AdminPage<AdminTenant>> TenantPage([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Tenants(User, query, ct);

    [HttpGet("plans/page")]
    public Task<AdminPage<Plan>> PlanPage([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Plans(User, query, ct);

    [HttpGet("subscriptions/page")]
    public Task<AdminPage<Subscription>> SubscriptionPage([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Subscriptions(User, query, ct);

    [HttpGet("payments/page")]
    public Task<AdminPage<AdminPayment>> PaymentPage([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Payments(User, query, ct);

    [HttpGet("tenants/export")]
    public Task<AdminPage<AdminTenant>> ExportTenants([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Tenants(User, query, ct, true);

    [HttpGet("plans/export")]
    public Task<AdminPage<Plan>> ExportPlans([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Plans(User, query, ct, true);

    [HttpGet("subscriptions/export")]
    public Task<AdminPage<Subscription>> ExportSubscriptions([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Subscriptions(User, query, ct, true);

    [HttpGet("payments/export")]
    public Task<AdminPage<AdminPayment>> ExportPayments([FromQuery] AdminListQuery query, CancellationToken ct) => queries.Payments(User, query, ct, true);

    [HttpGet("reports/revenue")]
    public Task<RevenueReport> Revenue(CancellationToken ct, DateTimeOffset? from = null, DateTimeOffset? to = null) => queries.Revenue(User, from, to, ct);

    [HttpGet("reports/revenue/export")]
    public async Task<IActionResult> ExportRevenue(CancellationToken ct, string format = "pdf", DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        File(await queries.ExportRevenue(User, from, to, format, ct), format == "csv" ? "text/csv" : "application/pdf", "verified-revenue." + format);

    [HttpGet("permissions")]
    public Task<ItemList<string>> Permissions(CancellationToken ct) => operations.Permissions(User, ct);

    [HttpPut("permissions")]
    public async Task<IActionResult> SetPermission(PermissionInput input, CancellationToken ct)
    {
        await operations.SetPermission(User, input, ct);
        return NoContent();
    }

    [HttpGet("administrators")]
    public Task<AdministratorPage> Administrators(CancellationToken ct, string? search = null, int page = 1, int pageSize = 20) =>
        operations.Administrators(User, search, page, pageSize, ct);

    [HttpGet("permissions/catalogue")]
    public Task<ItemList<PermissionDefinition>> PermissionCatalogue(CancellationToken ct) => operations.PermissionCatalogue(User, ct);

    [HttpGet("administrators/{userId:guid}/permissions")]
    public Task<AdministratorPermissions> AdministratorPermissions(Guid userId, CancellationToken ct) =>
        operations.AdministratorPermissions(User, userId, ct);

    [HttpPut("administrators/{userId:guid}/permissions")]
    public Task<AdministratorPermissions> ReplacePermissions(Guid userId, ReplacePermissionsInput input, CancellationToken ct) =>
        operations.ReplacePermissions(User, userId, input, ct);

    [HttpGet("tenants")]
    public Task<ItemList<Tenant>> Tenants(CancellationToken ct) => tenants.List(User, true, ct);

    [HttpPost("tenants")]
    public async Task<IActionResult> InviteTenant(AdminTenantInput input, CancellationToken ct)
    {
        await registration.Invite(User, input, ct);
        return Accepted();
    }

    [HttpGet("tenants/{tenantId:guid}")]
    public Task<Tenant> Tenant(Guid tenantId, CancellationToken ct) => tenants.Get(User, true, tenantId, ct);

    [HttpPatch("tenants/{tenantId:guid}")]
    public Task<Tenant> RenameTenant(Guid tenantId, NameInput input, CancellationToken ct) =>
        tenants.Rename(User, tenantId, input, ct);

    [HttpGet("tenants/{tenantId:guid}/branches")]
    public Task<ItemList<Branch>> Branches(Guid tenantId, CancellationToken ct) =>
        tenants.Branches(User, true, tenantId, ct);

    [HttpPost("tenants/{tenantId:guid}/branches")]
    public Task<Branch> CreateBranch(Guid tenantId, NameInput input, CancellationToken ct) =>
        tenants.Branch(User, true, tenantId, null, input, ct);

    [HttpPatch("tenants/{tenantId:guid}/branches/{branchId:guid}")]
    public Task<Branch> RenameBranch(Guid tenantId, Guid branchId, NameInput input, CancellationToken ct) =>
        tenants.Branch(User, true, tenantId, branchId, input, ct);

    [HttpGet("plans")]
    public Task<ItemList<Plan>> Plans(CancellationToken ct) => commercial.Plans(User, true, null, ct);

    [HttpPost("plans")]
    public Task<Plan> CreatePlan(PlanInput input, CancellationToken ct) => commercial.SavePlan(User, null, input, ct);

    [HttpPut("plans/{planId:guid}")]
    public Task<Plan> UpdatePlan(Guid planId, PlanInput input, CancellationToken ct) =>
        commercial.SavePlan(User, planId, input, ct);

    [HttpGet("tenants/{tenantId:guid}/subscriptions")]
    public Task<ItemList<Subscription>> Subscriptions(Guid tenantId, CancellationToken ct) =>
        commercial.Subscriptions(User, true, tenantId, ct);

    [HttpPost("tenants/{tenantId:guid}/subscriptions/{subscriptionId:guid}/transition")]
    public Task<Subscription> Transition(Guid tenantId, Guid subscriptionId, TransitionInput input, CancellationToken ct) =>
        commercial.Transition(User, tenantId, subscriptionId, input, ct);

    [HttpGet("tenants/{tenantId:guid}/payments")]
    public Task<ItemList<Payment>> Payments(Guid tenantId, CancellationToken ct) =>
        commercial.Payments(User, true, tenantId, ct);

    [HttpPost("tenants/{tenantId:guid}/payments/{paymentId:guid}/verify")]
    public Task<Payment> VerifyPayment(Guid tenantId, Guid paymentId, VerifyPaymentInput input, CancellationToken ct) =>
        commercial.VerifyPayment(User, tenantId, paymentId, input, ct);

    [HttpGet("platform")]
    public Task<Platform> Platform(CancellationToken ct) => operations.Platform(User, ct);

    [HttpGet("reminders")]
    public Task<ItemList<Reminder>> Reminders(CancellationToken ct) => operations.Reminders(User, true, null, ct);

    [HttpPost("reminders/generate")]
    public Task<GeneratedReminders> GenerateReminders(ReminderInput input, CancellationToken ct) =>
        operations.GenerateReminders(User, input, ct);

    [HttpGet("settings")]
    public Task<ItemList<PlatformSetting>> Settings(CancellationToken ct) => operations.Settings(User, ct);

    [HttpPut("settings/{key}")]
    public Task<PlatformSetting> SaveSetting(string key, SettingInput input, CancellationToken ct) =>
        operations.SaveSetting(User, key, input, ct);

    [HttpGet("tickets")]
    public Task<ItemList<SupportTicket>> Tickets(CancellationToken ct) => operations.Tickets(User, true, null, ct);

    [HttpPost("tickets")]
    public Task<SupportTicket> CreateTicket(TicketInput input, CancellationToken ct) =>
        operations.CreateTicket(User, true, input, ct);

    [HttpPut("tickets/{ticketId:guid}")]
    public Task<SupportTicket> UpdateTicket(Guid ticketId, TicketUpdateInput input, CancellationToken ct) =>
        operations.UpdateTicket(User, ticketId, input, ct);

    [HttpGet("announcements")]
    public Task<ItemList<Announcement>> Announcements(CancellationToken ct) => operations.Announcements(User, true, null, ct);

    [HttpPost("announcements")]
    public Task<Announcement> CreateAnnouncement(AnnouncementInput input, CancellationToken ct) =>
        operations.SaveAnnouncement(User, null, input, ct);

    [HttpPut("announcements/{id:guid}")]
    public Task<Announcement> UpdateAnnouncement(Guid id, AnnouncementInput input, CancellationToken ct) =>
        operations.SaveAnnouncement(User, id, input, ct);

    [HttpGet("support-grants")]
    public Task<ItemList<SupportGrant>> SupportGrants(CancellationToken ct) => operations.Grants(User, ct);

    [HttpPost("support-grants")]
    public Task<SupportGrant> Grant(SupportGrantInput input, CancellationToken ct) => operations.Grant(User, input, ct);

    [HttpPost("support-grants/{id:guid}/revoke")]
    public Task<SupportGrant> Revoke(Guid id, ReasonInput input, CancellationToken ct) =>
        operations.Revoke(User, id, input, ct);

    [HttpGet("support-grants/{id:guid}/access")]
    public Task<SupportAccess> Access(Guid id, CancellationToken ct) => operations.Access(User, id, ct);

    [HttpGet("audit")]
    public Task<ItemList<AuditEvent>> Audit(CancellationToken ct) => operations.Audit(User, ct);
}
