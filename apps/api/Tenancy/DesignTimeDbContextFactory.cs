using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Used by `dotnet ef migrations add`. It never connects to a database, so the
/// connection string only has to exist; `database update` is done by
/// <see cref="MigrationsRunner"/> at startup (or by the tests).
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Migrations")
            ?? "Host=localhost;Port=15432;Database=bdaey;Username=bdaey_owner;Password=bdaey_owner_dev";

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options);
    }
}
