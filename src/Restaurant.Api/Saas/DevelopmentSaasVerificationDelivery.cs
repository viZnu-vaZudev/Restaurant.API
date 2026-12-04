using System.Text.Json;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Saas;

internal sealed class DevelopmentSaasVerificationDelivery(string directory) : ISaasVerificationDelivery
{
    public bool IsAvailable => Directory.Exists(directory);

    public async Task Deliver(string email, string token, string purpose, CancellationToken cancellation)
    {
        var path = Path.Combine(directory, Guid.CreateVersion7().ToString("N"));
        var options = new FileStreamOptions
        {
            Access = FileAccess.Write,
            Mode = FileMode.CreateNew,
            Options = FileOptions.Asynchronous
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var created = false;
        try
        {
            await using (var stream = new FileStream(path, options))
            {
                created = true;
                await JsonSerializer.SerializeAsync(stream, new { email, token, purpose },
                    cancellationToken: cancellation);
            }
            File.Move(path, path + ".json");
            created = false;
        }
        finally
        {
            if (created)
            {
                File.Delete(path);
            }
        }
    }
}
