using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Restaurant.Modules.Foundation.Identity;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.Application;

public interface ISaasVerificationDelivery
{
    bool IsAvailable { get; }
    Task Deliver(string email, string token, string purpose, CancellationToken cancellation);
}

public sealed class SaasRegistrationService(
    SaasStore store,
    UserManager<RestaurantUser> users,
    ISaasVerificationDelivery delivery,
    TimeProvider clock,
    ILogger<SaasRegistrationService> logger)
{
    public Task Signup(SignupInput input, CancellationToken cancellation) =>
        Issue(null, input.Email, input.Name, input.RequestId, cancellation);

    public Task Invite(ClaimsPrincipal principal, AdminTenantInput input, CancellationToken cancellation) =>
        Issue(SaasAccess.RequireAdmin(principal), input.OwnerEmail, input.Name, input.RequestId, cancellation);

    private async Task Issue(Guid? invitedBy, string emailAddress, string tenantName, Guid id, CancellationToken cancellation)
    {
        var email = SaasAccess.RequiredText(emailAddress);
        var name = SaasAccess.RequiredText(tenantName);
        var requestId = SaasAccess.RequiredId(id);
        if (!MailAddress.TryCreate(email, out var parsed) || !string.Equals(email, parsed.Address, StringComparison.Ordinal))
        {
            throw new SaasProblem(400, "Enter a valid email address");
        }

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var hash = TokenHash(token);
        var shouldDeliver = await store.Run(invitedBy, null, async data =>
        {
            if (invitedBy is { } actor)
            {
                await data.RequirePermission("saas.tenants.write");
                await data.Audit(actor, null, "tenant.invite", null, new { requestId }, "requested");
            }

            if (!delivery.IsAvailable)
            {
                throw new SaasProblem(503, "Verification delivery is unavailable");
            }

            // A signup request never discloses whether Identity already knows the address.
            if (invitedBy is null && await users.FindByEmailAsync(email) is not null)
            {
                return false;
            }

            await ScopeVerification(data, hash);
            await data.Execute("""
                INSERT INTO saas.owner_verifications (token_hash, email, tenant_name, request_id, invited_by, expires_at)
                VALUES (@hash, @email, @name, @requestId, @invitedBy, @expiresAt)
                """, new { hash, email, name, requestId, invitedBy, expiresAt = clock.GetUtcNow().AddMinutes(30) });
            return true;
        }, cancellation);

        if (!shouldDeliver)
        {
            return;
        }

        try
        {
            await delivery.Deliver(email, token, invitedBy is null ? "signup" : "invitation", cancellation);
        }
        catch (Exception error) when (error is SmtpException or IOException or TimeoutException)
        {
            logger.LogWarning("SaaS verification delivery failed.");
            throw new SaasProblem(503, "Verification delivery is unavailable");
        }
    }

    public Task Verify(ClaimsPrincipal principal, SignupVerifyInput input, CancellationToken cancellation) =>
        store.Run(null, null, async data =>
        {
            var hash = TokenHash(input.Token.Trim());
            await ScopeVerification(data, hash);
            await data.Execute("SELECT pg_advisory_xact_lock(hashtextextended(@hash, 72004))", new { hash });
            var verification = await data.Find<OwnerVerification>("""
                SELECT email, tenant_name AS Name, request_id AS RequestId, invited_by AS InvitedBy,
                       expires_at AS ExpiresAt, consumed_at AS ConsumedAt
                FROM saas.owner_verifications WHERE token_hash = @hash
                """, new { hash });
            if (verification is null || verification.ExpiresAt <= clock.GetUtcNow())
            {
                throw new SaasProblem(400, "The verification code is invalid or expired");
            }

            if (verification.ConsumedAt is not null)
            {
                return false;
            }

            await data.Execute("SELECT pg_advisory_xact_lock(hashtextextended(@email, 72003))",
                new { email = users.NormalizeEmail(verification.Email) });
            var owner = await users.FindByEmailAsync(verification.Email);
            var existingAccount = owner is not null;
            if (owner is null)
            {
                if (principal.Identity?.IsAuthenticated == true)
                {
                    throw new SaasProblem(403, "Sign out before creating an owner account");
                }

                if (string.IsNullOrWhiteSpace(input.Password))
                {
                    throw new SaasProblem(400, "An account password is required");
                }
                owner = new RestaurantUser
                {
                    Id = Guid.CreateVersion7(),
                    UserName = verification.Email,
                    Email = verification.Email,
                    EmailConfirmed = true,
                    DisplayName = SaasAccess.RequiredText(input.DisplayName)
                };
                var result = await users.CreateAsync(owner, input.Password);
                if (!result.Succeeded)
                {
                    throw new SaasProblem(400, "The owner account could not be created",
                        "Use a valid email and a password with at least 12 characters, uppercase and lowercase letters, a digit and a symbol.");
                }
            }
            var parameters = new { id = Guid.CreateVersion7(), verification.Name, ownerId = owner.Id, verification.RequestId };
            await data.Execute("SELECT set_config('restaurant.user_id', @actor, true)",
                new { actor = (verification.InvitedBy ?? owner.Id).ToString("D") });

            // Multiple delivery attempts can issue different codes for the same tenant request.
            if (!await data.Scalar<bool>("SELECT saas.was_tenant_created(@RequestId, @Name, @ownerId)", parameters))
            {
                if (verification.InvitedBy is not null)
                {
                    await data.RequirePermission("saas.tenants.write");
                }
                if (existingAccount && (principal.Identity?.IsAuthenticated != true || SaasAccess.RequireUser(principal) != owner.Id))
                {
                    throw new SaasProblem(403, "Sign in to the owner account before accepting");
                }

                await data.Scalar<Guid>("SELECT saas.create_tenant(@id, @Name, @ownerId, @RequestId)", parameters);
            }
            var consumed = await data.Execute("""
                UPDATE saas.owner_verifications SET consumed_at = statement_timestamp() WHERE token_hash = @hash
                """, new { hash });
            if (consumed != 1)
            {
                throw new SaasProblem(400, "The verification code is invalid or expired");
            }

            return true;
        }, cancellation);

    private static string TokenHash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static Task ScopeVerification(SaasData data, string hash) =>
        data.Execute("SELECT set_config('restaurant.verification_hash', @hash, true)", new { hash });

    private sealed record OwnerVerification(string Email, string Name, Guid RequestId, Guid? InvitedBy,
        DateTimeOffset ExpiresAt, DateTimeOffset? ConsumedAt);
}
