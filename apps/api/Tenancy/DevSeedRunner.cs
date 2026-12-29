using Bdaey.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Development seed: the Acme, Globex and Suspended Co tenants with their localhost
/// domains, so a request with <c>Host: acme.localhost</c> resolves without a manual
/// insert, and <c>Host: suspended.localhost</c> shows the 403 a non-active tenant
/// gets; plus one owner user per tenant, so login can be exercised locally.
/// It is deliberately not a migration: it runs only in the Development environment
/// and only when <c>BDAEY_SEED_DEV=1</c>, and it is idempotent, so restarting the API
/// never adds rows.
/// The password comes from <c>BDAEY_SEED_DEV_PASSWORD</c> and is hashed here, at seed
/// time: no password and no hash is ever committed, and an empty value seeds no users
/// at all rather than a blank password.
/// </summary>
public static class DevSeedRunner
{
    private const string FlagName = "BDAEY_SEED_DEV";
    private const string PasswordSettingName = "BDAEY_SEED_DEV_PASSWORD";
    private const string SeedResourceName = "Bdaey.Api.Tenancy.DevSeed.sql";

    /// <summary>Fixed ids: the same tenants every time this runs.</summary>
    public static readonly Guid AcmeId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid GlobexId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>Seeded with status suspended: every request to it is refused with 403.</summary>
    public static readonly Guid SuspendedId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    /// <summary>
    /// The one currency the product sells in. A development shop is not an exception: the seed
    /// writes settings nothing else validates, so this is where the rule is enforced for seeded
    /// data, and a second currency here is a bug rather than a fixture.
    /// </summary>
    public const string ProductCurrency = "EGP";

    private static readonly (Guid TenantId, string Key, string Value)[] Settings =
    [
        (AcmeId, "currency", "[\"" + ProductCurrency + "\"]"),
        (GlobexId, "currency", "[\"" + ProductCurrency + "\"]"),
    ];

    /// <summary>
    /// Null when every seeded setting is one the product supports, otherwise the first value it
    /// does not. A test calls this, which is what stops a second currency creeping back in.
    /// </summary>
    public static string? UnsupportedSeededCurrency() =>
        Settings
            .Where(setting => setting.Key == "currency")
            .Select(setting => setting.Value.Replace("\"", string.Empty).Trim('[', ']'))
            .FirstOrDefault(value => !string.Equals(value, ProductCurrency, StringComparison.Ordinal));

    /// <summary>One owner per tenant, with fixed ids so a reseed updates nothing twice.</summary>
    private static readonly (Guid TenantId, Guid UserId, string Email)[] Owners =
    [
        (AcmeId, Guid.Parse("a0000000-0000-0000-0000-000000000001"), "owner@acme.localhost"),
        (GlobexId, Guid.Parse("b0000000-0000-0000-0000-000000000002"), "owner@globex.localhost"),
        (SuspendedId, Guid.Parse("c0000000-0000-0000-0000-000000000003"), "owner@suspended.localhost"),
    ];

    public static async Task ApplyAsync(
        IServiceProvider services,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DevSeedRunner");

        // Refuse to run anywhere but Development. This writes development passwords,
        // so a staging or production database must never be touched even when the flag
        // is set by mistake.
        if (!environment.IsDevelopment())
        {
            if (configuration[FlagName] == "1")
            {
                logger.LogWarning(
                    "Refusing to run the development seed: the environment is {Environment}. " +
                    "It only ever runs in Development.",
                    environment.EnvironmentName);
            }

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
            await ExecuteSeedSqlAsync(context, ReadSeedSql(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // tenant_settings is under FORCE row level security, so even this owner
        // connection may only write a row whose tenant_id matches app.tenant_id:
        // set the context inside the same transaction as the insert.
        if (UnsupportedSeededCurrency() is { } unsupported)
        {
            throw new InvalidOperationException(
                $"The development seed writes {unsupported}, and the product sells in {ProductCurrency} only.");
        }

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

        await SeedOwnersAsync(services, configuration, logger, cancellationToken);

        logger.LogInformation(
            "Development seed applied: Acme, Globex and Suspended Co tenants, their localhost domains and settings.");
    }

    /// <summary>
    /// One owner per tenant. The hash is computed here, from
    /// BDAEY_SEED_DEV_PASSWORD, so no password and no hash is ever stored in the
    /// repository. An empty password seeds no users: a blank password is not a
    /// development convenience, it is a hole.
    /// </summary>
    private static async Task SeedOwnersAsync(
        IServiceProvider services,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var password = configuration[PasswordSettingName];
        if (string.IsNullOrEmpty(password))
        {
            logger.LogWarning(
                "Not seeding development users: {Setting} is empty.",
                PasswordSettingName);
            return;
        }

        var hasher = services.GetRequiredService<IPasswordHasher<User>>();
        var connectionString = configuration.GetConnectionString("Migrations");
        if (string.IsNullOrEmpty(connectionString))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var context = new AppDbContext(options);

        foreach (var (tenantId, userId, email) in Owners)
        {
            var passwordHash = hasher.HashPassword(
                new User { Id = userId, Email = email, PasswordHash = string.Empty, Role = "owner" },
                password);

            // users is under FORCE row level security too, so the tenant context has
            // to be set inside the same transaction as the insert.
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"select set_config('app.tenant_id', {tenantId.ToString()}, true)",
                cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                insert into users (tenant_id, id, email, password_hash, role)
                values ({tenantId}, {userId}, {email}, {passwordHash}, 'owner')
                on conflict do nothing
                """,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }

        logger.LogInformation(
            "Development users seeded: one owner per tenant, password from {Setting}.",
            PasswordSettingName);
    }

    /// <summary>
    /// Runs the seed text as SQL. A DbCommand rather than ExecuteSqlRaw: that API formats its
    /// argument, so SQL holding a brace pair - a jsonb literal, say - is read as a placeholder
    /// and throws a FormatException before a single statement is sent.
    /// </summary>
    private static async Task ExecuteSeedSqlAsync(
        AppDbContext context,
        string sql,
        CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        await context.Database.OpenConnectionAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string ReadSeedSql()
    {
        using var stream = typeof(DevSeedRunner).Assembly.GetManifestResourceStream(SeedResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{SeedResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
