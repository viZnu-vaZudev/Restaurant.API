using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Restaurant.Modules.Saas.Application;

public sealed record ItemList<T>(IEnumerable<T> Items);
public sealed record Tenant(Guid Id, string Name, string Status, Guid? OwnerId, IEnumerable<OnboardingStep> Steps);
public sealed record OnboardingStep(string Step, bool Completed);
public sealed record Branch(Guid Id, string Name);
public sealed record Plan(Guid Id, string Name, string Tier, string BillingCycle, long PriceMinor, int TrialDays,
    string[] Features, Dictionary<string, int> FeatureLimits, bool Active);
public sealed record Subscription(Guid Id, Guid TenantId, Guid PlanId, string Status, int BranchCount, long PriceMinor,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, long Version);
public sealed record Payment(Guid Id, Guid SubscriptionId, string Reference, long AmountMinor, string Status,
    DateTimeOffset RecordedAt);
public sealed record Reminder(Guid Id, Guid TenantId, Guid SubscriptionId, DateTimeOffset DueAt);
public sealed record Platform(long VerifiedRevenueMinor, string Currency, string Health, bool ErrorTelemetryAvailable);
public sealed record PlatformSetting(string Key, JsonElement Value);
public sealed record SupportTicket(Guid Id, Guid TenantId, string Title, string Description, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record Announcement(Guid Id, string Title, string Message, bool Published);
public sealed record SupportGrant(Guid Id, Guid ActorId, Guid TenantId, string Permission, string Reason,
    DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt);
public sealed record AuditEvent(Guid Id, Guid ActorId, Guid? TenantId, string Action, Guid? TargetId,
    string Outcome, DateTimeOffset OccurredAt, JsonElement Details);

public sealed record OwnerTenantInput([Required, StringLength(128)] string Name, Guid RequestId);
public sealed record AdminTenantInput([Required, StringLength(128)] string Name,
    [Required, EmailAddress, StringLength(256)] string OwnerEmail, Guid RequestId);
public sealed record NameInput([Required, StringLength(128)] string Name);
public sealed record OnboardingInput([Required] string Step, bool Completed);
public sealed record PlanInput([Required, StringLength(120)] string Name, [Required, StringLength(64)] string Tier,
    [Required] string BillingCycle, [Range(0, 1000000000)] long PriceMinor, [Range(0, 730)] int TrialDays,
    [Required, MaxLength(100)] string[] Features, [Required] Dictionary<string, int> FeatureLimits, bool Active);
public sealed record SubscribeInput(Guid PlanId, [Range(1, 10000)] int BranchCount, Guid RequestId);
public sealed record PaymentInput(Guid SubscriptionId, [Required, StringLength(120)] string Reference, Guid RequestId);
public sealed record VerifyPaymentInput(bool Approved, [Required, StringLength(500)] string Reason);
public sealed record TransitionInput([Required] string Action, [Range(1, long.MaxValue)] long Version,
    DateTimeOffset? EndsAt, [Required, StringLength(500)] string Reason);
public sealed record ReminderInput(DateTimeOffset Through);
public sealed record SettingInput(JsonElement Value);
public sealed record TicketInput(Guid TenantId, [Required, StringLength(160)] string Title, [Required, StringLength(2000)] string Description);
public sealed record TicketUpdateInput([Required] string Status, [Required, StringLength(2000)] string Description);
public sealed record AnnouncementInput([Required, StringLength(160)] string Title, [Required, StringLength(4000)] string Message, bool Published);
public sealed record SupportGrantInput(Guid TenantId, [Required] string Permission,
    [Required, StringLength(400)] string Reason, DateTimeOffset ExpiresAt);
public sealed record ReasonInput([Required, StringLength(500)] string Reason);
public sealed record PermissionInput(Guid UserId, [Required] string Permission, bool Granted);
public sealed record SignupInput([Required, EmailAddress, StringLength(256)] string Email,
    [Required, StringLength(128)] string Name, Guid RequestId);
public sealed record SignupVerifyInput([Required, StringLength(128)] string Token,
    [StringLength(1024, MinimumLength = 12)] string? Password, [StringLength(128)] string? DisplayName);

public sealed record Eligibility(bool MayStartDining);
public sealed record GeneratedReminders(int CreatedCount);
public sealed record SupportAccess(Guid TenantId, string Permission, Tenant? Tenant, IEnumerable<Subscription>? Subscriptions);

public sealed record Administrator(Guid Id, string DisplayName, string Email);
public sealed record AdministratorPage(IEnumerable<Administrator> Items, int Page, int PageSize, long Total);
public sealed record PermissionDefinition(string Name, string Group);
public sealed record AdministratorPermissions(Guid UserId, string[] Permissions, string Version);
public sealed record ReplacePermissionsInput([Required, MaxLength(100)] string[] Permissions,
    [Required, StringLength(64, MinimumLength = 64)] string Version);
