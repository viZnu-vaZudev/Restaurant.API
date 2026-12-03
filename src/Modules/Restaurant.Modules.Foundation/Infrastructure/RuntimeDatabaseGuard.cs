using Microsoft.Extensions.Logging;
using Npgsql;

namespace Restaurant.Modules.Foundation.Infrastructure;

public sealed class RuntimeDatabaseGuard(NpgsqlDataSource dataSource, ILogger<RuntimeDatabaseGuard> logger)
{
    public async Task<bool> IsIsolatedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT tenant.runtime_is_isolated()");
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
