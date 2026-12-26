using Microsoft.EntityFrameworkCore;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Applies committed migrations at startup, using the migrations connection
/// string (the table owner). The runtime never uses that connection string:
/// requests run as the app user through <see cref="TenantSession"/>.
/// </summary>
public static class MigrationsRunner
{
    public static async Task ApplyAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("MigrationsRunner");

        var migrationsConnectionString = configuration.GetConnectionString("Migrations");
        if (string.IsNullOrEmpty(migrationsConnectionString))
        {
            logger.LogWarning(
                "Connection string 'Migrations' is not configured; skipping database migration.");
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(migrationsConnectionString)
            .Options;

        await using var context = new AppDbContext(options);
        await context.Database.MigrateAsync(cancellationToken);

        logger.LogInformation("Database is up to date.");
    }
}
