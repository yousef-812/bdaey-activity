using Microsoft.EntityFrameworkCore;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Development seed: the Acme, Globex and Suspended Co tenants with their
/// localhost domains, so a request with <c>Host: acme.localhost</c> resolves
/// without a manual insert, and <c>Host: suspended.localhost</c> shows the 403
/// a non-active tenant gets.
/// It is deliberately not a migration: it runs only in the Development
/// environment and only when <c>BDAEY_SEED_DEV=1</c>, and it is idempotent, so
/// restarting the API never adds rows.
/// </summary>
public static class DevSeedRunner
{
    private const string FlagName = "BDAEY_SEED_DEV";
    private const string SeedResourceName = "Bdaey.Api.Tenancy.DevSeed.sql";

    /// <summary>Fixed ids: the same tenants every time this runs.</summary>
    public static readonly Guid AcmeId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid GlobexId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>Seeded with status suspended: every request to it is refused with 403.</summary>
    public static readonly Guid SuspendedId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly (Guid TenantId, string Key, string Value)[] Settings =
    [
        (AcmeId, "currency", """["EGP"]"""),
        (GlobexId, "currency", """["USD"]"""),
    ];

    public static async Task ApplyAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var environment = services.GetRequiredService<IHostEnvironment>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DevSeedRunner");

        if (!environment.IsDevelopment())
        {
            logger.LogDebug(
                "Not seeding development data: the environment is {Environment}.",
                environment.EnvironmentName);
            return;
        }

        if (configuration[FlagName] != "1")
        {
            logger.LogDebug("Not seeding development data: {Flag} is not 1.", FlagName);
            return;
        }

        var connectionString = configuration.GetConnectionString("Migrations");
        if (string.IsNullOrEmpty(connectionString))
        {
            logger.LogWarning(
                "Connection string 'Migrations' is not configured; skipping the development seed.");
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var context = new AppDbContext(options);

        // tenants and domains carry no row level security.
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            await context.Database.ExecuteSqlRawAsync(ReadSeedSql(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // tenant_settings is under FORCE row level security, so even this owner
        // connection may only write a row whose tenant_id matches app.tenant_id:
        // set the context inside the same transaction as the insert.
        foreach (var (tenantId, key, value) in Settings)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"select set_config('app.tenant_id', {tenantId.ToString()}, true)",
                cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                insert into tenant_settings (tenant_id, "key", "value")
                values ({tenantId}, {key}, cast({value} as jsonb))
                on conflict (tenant_id, "key") do nothing
                """,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }

        logger.LogInformation(
            "Development seed applied: Acme, Globex and Suspended Co tenants, their localhost domains and settings.");
    }

    private static string ReadSeedSql()
    {
        using var stream = typeof(DevSeedRunner).Assembly.GetManifestResourceStream(SeedResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{SeedResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
