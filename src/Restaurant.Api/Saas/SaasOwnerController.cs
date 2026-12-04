using Microsoft.AspNetCore.Mvc;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Saas;

[Route("api/v1/saas/owner/tenants")]
public sealed class SaasOwnerController(
    SaasTenantService tenants,
    SaasCommercialService commercial,
    SaasOperationsService operations) : SaasController
{
    [HttpGet]
    public Task<ItemList<Tenant>> List(CancellationToken ct) => tenants.List(User, false, ct);

    [HttpPost]
    public Task<Tenant> Create(OwnerTenantInput input, CancellationToken ct) => tenants.Create(User, input, ct);

    [HttpGet("{tenantId:guid}")]
    public Task<Tenant> Get(Guid tenantId, CancellationToken ct) => tenants.Get(User, false, tenantId, ct);

    [HttpPut("{tenantId:guid}/onboarding")]
    public Task<Tenant> UpdateOnboarding(Guid tenantId, OnboardingInput input, CancellationToken ct) =>
        tenants.SetStep(User, tenantId, input, ct);

    [HttpGet("{tenantId:guid}/branches")]
    public Task<ItemList<Branch>> Branches(Guid tenantId, CancellationToken ct) =>
        tenants.Branches(User, false, tenantId, ct);

    [HttpPost("{tenantId:guid}/branches")]
    public Task<Branch> CreateBranch(Guid tenantId, NameInput input, CancellationToken ct) =>
        tenants.Branch(User, false, tenantId, null, input, ct);

    [HttpGet("{tenantId:guid}/plans")]
    public Task<ItemList<Plan>> Plans(Guid tenantId, CancellationToken ct) => commercial.Plans(User, false, tenantId, ct);

    [HttpGet("{tenantId:guid}/subscriptions")]
    public Task<ItemList<Subscription>> Subscriptions(Guid tenantId, CancellationToken ct) =>
        commercial.Subscriptions(User, false, tenantId, ct);

    [HttpPost("{tenantId:guid}/subscriptions")]
    public Task<Subscription> Subscribe(Guid tenantId, SubscribeInput input, CancellationToken ct) =>
        commercial.Subscribe(User, tenantId, input, ct);

    [HttpGet("{tenantId:guid}/payments")]
    public Task<ItemList<Payment>> Payments(Guid tenantId, CancellationToken ct) =>
        commercial.Payments(User, false, tenantId, ct);

    [HttpPost("{tenantId:guid}/payments")]
    public Task<Payment> RequestPayment(Guid tenantId, PaymentInput input, CancellationToken ct) =>
        commercial.RequestPayment(User, tenantId, input, ct);

    [HttpGet("{tenantId:guid}/eligibility")]
    public Task<Eligibility> Eligibility(Guid tenantId, CancellationToken ct) =>
        tenants.ReadEligibility(User, tenantId, ct);

    [HttpGet("{tenantId:guid}/reminders")]
    public Task<ItemList<Reminder>> Reminders(Guid tenantId, CancellationToken ct) =>
        operations.Reminders(User, false, tenantId, ct);

    [HttpGet("{tenantId:guid}/announcements")]
    public Task<ItemList<Announcement>> Announcements(Guid tenantId, CancellationToken ct) =>
        operations.Announcements(User, false, tenantId, ct);

    [HttpGet("{tenantId:guid}/tickets")]
    public Task<ItemList<SupportTicket>> Tickets(Guid tenantId, CancellationToken ct) =>
        operations.Tickets(User, false, tenantId, ct);

    [HttpPost("{tenantId:guid}/tickets")]
    public Task<SupportTicket> CreateTicket(Guid tenantId, TicketInput input, CancellationToken ct) =>
        operations.CreateTicket(User, false, input with { TenantId = tenantId }, ct);
}
