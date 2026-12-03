using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Restaurant.Modules.Foundation.Application;
using Restaurant.Modules.Foundation.Domain;

namespace Restaurant.Modules.Foundation.Infrastructure;

public sealed class FoundationRepository(
    IdentityDbContext identity,
    NpgsqlDataSource dataSource,
    RuntimeDatabaseGuard databaseGuard,
    ILogger<FoundationRepository> logger) : IFoundationRepository
{
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!await identity.Database.CanConnectAsync(cancellationToken) ||
                (await identity.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
            {
                return false;
            }

            return await databaseGuard.IsIsolatedAsync(cancellationToken);
        }
        catch (NpgsqlException)
        {
            logger.LogWarning("Foundation database readiness check failed.");
            return false;
        }
        catch (TimeoutException)
        {
            logger.LogWarning("Foundation database readiness check timed out.");
            return false;
        }
    }

    public async Task<bool> HasActivePortalMembershipAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var setUser = new NpgsqlCommand(
            "SELECT set_config('restaurant.user_id', @user_id, true)", connection, transaction);
        setUser.Parameters.AddWithValue("user_id", userId.ToString("D"));
        await setUser.ExecuteNonQueryAsync(cancellationToken);

        await using var membership = new NpgsqlCommand("""
            SELECT tenant_id, branch_id
            FROM tenant.branch_memberships
            WHERE user_id = @user_id AND permission = @permission
            ORDER BY tenant_id, branch_id
            """, connection, transaction);
        membership.Parameters.AddWithValue("user_id", userId);
        membership.Parameters.AddWithValue("permission", FoundationAccess.PortalPermission);
        await using var rows = await membership.ExecuteReaderAsync(cancellationToken);
        var scopes = new List<(Guid TenantId, Guid BranchId)>();
        while (await rows.ReadAsync(cancellationToken))
        {
            scopes.Add((rows.GetGuid(0), rows.GetGuid(1)));
        }
        await rows.CloseAsync();

        foreach (var (tenantId, branchId) in scopes)
        {
            await using var setScope = new NpgsqlCommand("""
                SELECT set_config('restaurant.tenant_id', @tenant_id, true),
                       set_config('restaurant.branch_id', @branch_id, true)
                """, connection, transaction);
            setScope.Parameters.AddWithValue("tenant_id", tenantId.ToString("D"));
            setScope.Parameters.AddWithValue("branch_id", branchId.ToString("D"));
            await setScope.ExecuteNonQueryAsync(cancellationToken);

            await using var branch = new NpgsqlCommand("""
                SELECT EXISTS (
                    SELECT 1
                    FROM tenant.branches
                    WHERE tenant_id = @tenant_id AND id = @branch_id
                      AND EXISTS (
                        SELECT 1
                        FROM tenant.branch_memberships
                        WHERE tenant_id = @tenant_id AND branch_id = @branch_id
                          AND user_id = @user_id AND permission = @permission
                      )
                )
                """, connection, transaction);
            branch.Parameters.AddWithValue("tenant_id", tenantId);
            branch.Parameters.AddWithValue("branch_id", branchId);
            branch.Parameters.AddWithValue("user_id", userId);
            branch.Parameters.AddWithValue("permission", FoundationAccess.PortalPermission);
            if (await branch.ExecuteScalarAsync(cancellationToken) is true)
            {
                await transaction.CommitAsync(cancellationToken);
                return true;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return false;
    }
}
