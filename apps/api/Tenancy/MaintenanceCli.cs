using Bdaey.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// The commands an operator runs instead of starting the web host:
///
///   dotnet Bdaey.Api.dll migrate   apply the committed migrations, and the development
///                                  seed when BDAEY_SEED_DEV=1 in Development
///   dotnet Bdaey.Api.dll purge     remove expired sessions and reset tokens, every tenant
///   dotnet Bdaey.Api.dll expire-orders  cancel unpaid transfer orders whose hold ran out
///   dotnet Bdaey.Api.dll platform create-admin --email ...
///
/// They exist so the web process never needs the schema owner's credentials. The
/// migrations and the purge both run as the owner; the web process runs as bdaey_app and
/// nothing else. In a deployment these run as their own one-shot container, before the
/// replicas start and on a daily schedule.
/// </summary>
public static class MaintenanceCli
{
    /// <summary>
    /// Runs a maintenance command when the arguments ask for one and returns its exit
    /// code. Null means "no command": the caller starts the web host.
    /// </summary>
    public static async Task<int?> TryRunAsync(
        string[] args,
        IConfiguration configuration,
        IHostEnvironment environment,
        TextReader input,
        TextWriter output)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (string.Equals(args[0], "platform", StringComparison.OrdinalIgnoreCase))
        {
            return await Platform.PlatformCli.TryRunAsync(args, configuration, input, output);
        }

        if (string.Equals(args[0], "migrate", StringComparison.OrdinalIgnoreCase))
        {
            return await MigrateAsync(configuration, environment, output);
        }

        if (string.Equals(args[0], "purge", StringComparison.OrdinalIgnoreCase))
        {
            return await PurgeAsync(configuration, output);
        }

        if (string.Equals(args[0], "expire-orders", StringComparison.OrdinalIgnoreCase))
        {
            return await ExpireOrdersAsync(configuration, output);
        }

        return null;
    }

    private static async Task<int> MigrateAsync(
        IConfiguration configuration,
        IHostEnvironment environment,
        TextWriter output)
    {
        if (string.IsNullOrEmpty(configuration.GetConnectionString("Migrations")))
        {
            await output.WriteLineAsync("Connection string 'Migrations' is not configured.");
            return 2;
        }

        // The development seed hashes an owner's password, so it needs the same hasher
        // the application registers. Without it the seed fails with "no service for
        // IPasswordHasher<User>" — which is exactly what the container did.
        var services = new ServiceCollection()
            .AddLogging(builder => builder.AddSimpleConsole(options => options.SingleLine = true))
            .AddSingleton<IPasswordHasher<User>>(_ => new PasswordHasher<User>())
            .BuildServiceProvider();

        await MigrationsRunner.ApplyAsync(services, configuration);

        // The development seed belongs here for the same reason: it writes with the owner
        // connection, and the web process no longer has one.
        if (environment.IsDevelopment())
        {
            await DevSeedRunner.ApplyAsync(services, configuration, environment);
        }

        await output.WriteLineAsync("Migrations applied.");
        return 0;
    }

    private static async Task<int> ExpireOrdersAsync(IConfiguration configuration, TextWriter output)
    {
        if (string.IsNullOrEmpty(configuration.GetConnectionString("Migrations")))
        {
            await output.WriteLineAsync("Connection string 'Migrations' is not configured.");
            return 2;
        }

        var job = new Storefront.OrderExpiryJob(configuration);
        var cancelled = await job.RunAsync(CancellationToken.None);
        await output.WriteLineAsync($"Cancelled {cancelled.Count} expired order(s).");
        return 0;
    }

    private static async Task<int> PurgeAsync(IConfiguration configuration, TextWriter output)
    {
        if (string.IsNullOrEmpty(configuration.GetConnectionString("Migrations")))
        {
            await output.WriteLineAsync("Connection string 'Migrations' is not configured.");
            return 2;
        }

        var purger = new ExpiredDataPurger(configuration, NullLogger<ExpiredDataPurger>.Instance);
        var removed = await purger.PurgeAsync(CancellationToken.None);
        await output.WriteLineAsync($"Purged {removed} expired rows.");
        return 0;
    }
}
