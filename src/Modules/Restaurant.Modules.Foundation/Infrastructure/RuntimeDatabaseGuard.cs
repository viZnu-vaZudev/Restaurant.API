using Microsoft.Extensions.Logging;
using Npgsql;

namespace Restaurant.Modules.Foundation.Infrastructure;

public sealed class RuntimeDatabaseGuard(NpgsqlDataSource dataSource, ILogger<RuntimeDatabaseGuard> logger)
{
    public Task<bool> IsIsolatedAsync(CancellationToken cancellationToken) =>
        CheckAsync("SELECT tenant.runtime_is_isolated()", cancellationToken);

    public Task<bool> IsSaasIsolatedAsync(CancellationToken cancellationToken) =>
        CheckAsync("SELECT saas.runtime_is_isolated()", cancellationToken);

    public Task<bool> IsRestaurantIsolatedAsync(CancellationToken cancellationToken) =>
        CheckAsync("SELECT restaurant.runtime_is_isolated()", cancellationToken);

    public Task<bool> IsMenuIsolatedAsync(CancellationToken cancellationToken) =>
        CheckAsync("SELECT menu.runtime_is_isolated()", cancellationToken);

    private async Task<bool> CheckAsync(string sql, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand(sql);
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (NpgsqlException)
        {
            logger.LogWarning("Foundation database isolation check could not complete.");
            return false;
        }
        catch (TimeoutException)
        {
            logger.LogWarning("Foundation database isolation check timed out.");
            return false;
        }
    }
}
