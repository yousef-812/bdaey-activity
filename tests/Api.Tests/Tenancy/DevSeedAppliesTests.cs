using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The development seed has to run in the path a deployment uses, against a database that has
/// only ever had migrations applied to it. That is where a seed that dies before its first
/// statement, or one that only works because the test fixture seeded the rows it expects,
/// shows up: the migration container runs this exact call before the API starts.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class DevSeedAppliesTests
{
    private readonly TenancyFixture _fixture;

    public DevSeedAppliesTests(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task The_Development_Seed_Applies_To_A_Database_That_Has_Only_Been_Migrated()
    {
        var database = "bdaey_seed_" + Guid.NewGuid().ToString("N")[..12];
        // Owned by the migration role: since PostgreSQL 15 a database's public schema belongs to
        // its owner, so a database created by postgres would refuse bdaey_owner's CREATE TABLE.
        var owner = new NpgsqlConnectionStringBuilder(_fixture.OwnerConnectionString).Username;
        var admin = new NpgsqlConnectionStringBuilder(_fixture.AdminConnectionString)
        {
            Database = "postgres",
        };

        await using var adminConnection = new NpgsqlConnection(admin.ConnectionString);
        await adminConnection.OpenAsync();
        await using (var create = adminConnection.CreateCommand())
        {
            create.CommandText = $"create database \"{database}\" owner \"{owner}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var fresh = new NpgsqlConnectionStringBuilder(_fixture.OwnerConnectionString)
            {
                Database = database,
            }.ConnectionString;

            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(fresh).Options;
            await using (var context = new AppDbContext(options))
            {
                await context.Database.MigrateAsync();
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["BDAEY_SEED_DEV"] = "1",
                    ["BDAEY_SEED_DEV_PASSWORD"] = "a development password",
                    ["ConnectionStrings:Migrations"] = fresh,
                })
                .Build();

            await using var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>()
                .BuildServiceProvider();

            await DevSeedRunner.ApplyAsync(services, configuration, new DevelopmentEnvironment());

            // Read back as the superuser: store_profile is under FORCE row level security, so the
            // owner role could only see a row whose app.tenant_id it had set.
            var superuser = new NpgsqlConnectionStringBuilder(_fixture.AdminConnectionString)
            {
                Database = database,
            }.ConnectionString;

            await using var check = new NpgsqlConnection(superuser);
            await check.OpenAsync();
            await using var command = check.CreateCommand();
            command.CommandText = $"""
                select t.name, p.name
                from tenants t
                left join store_profile p on p.tenant_id = t.id
                where t.id in ('{DevSeedRunner.AcmeId}', '{DevSeedRunner.GlobexId}', '{DevSeedRunner.SuspendedId}')
                order by t.name
                """;

            var profiles = new List<(string Tenant, string? Profile)>();
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    profiles.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
                }
            }

            Assert.Equal(3, profiles.Count);
            Assert.All(profiles, row => Assert.Equal(row.Tenant, row.Profile));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();

            await using var drop = new NpgsqlConnection(admin.ConnectionString);
            await drop.OpenAsync();
            await using var command = drop.CreateCommand();
            command.CommandText = $"drop database if exists \"{database}\" with (force)";
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>The runner refuses to seed outside Development, so the environment is explicit.</summary>
    private sealed class DevelopmentEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "Bdaey.Api.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
