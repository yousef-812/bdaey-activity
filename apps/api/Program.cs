using Bdaey.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Tenant plumbing: one session (connection + transaction) per request, resolved
// from the Host by TenantMiddleware before any endpoint runs.
builder.Services.AddScoped<TenantSession>();
builder.Services.AddScoped<ITenantContext>(services => services.GetRequiredService<TenantSession>());
builder.Services.AddScoped<AppDbContext>(services =>
{
    var session = services.GetRequiredService<TenantSession>();
    if (session.Connection is null || session.Transaction is null)
    {
        // Fail closed: no tenant session means TenantMiddleware did not run
        // (or rejected the request), so no database access is allowed.
        throw new InvalidOperationException(
            "Tenant session is not attached; the request was not scoped to a tenant.");
    }

    var options = new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(session.Connection)
        .Options;

    var context = new AppDbContext(options);
    context.Database.UseTransaction(session.Transaction);
    return context;
});

var app = builder.Build();

// Schema first: runs with the migrations connection string (table owner).
// The api migrates itself at startup, which is only safe while it runs as a
// single replica: two replicas starting together would race the same migration
// and one of them would fail. Before the api scales out, this call has to move
// into its own one-shot migrate job that runs before the replicas start.
await MigrationsRunner.ApplyAsync(app.Services);

// Then development data, if BDAEY_SEED_DEV=1 and this is Development.
await DevSeedRunner.ApplyAsync(app.Services);

// Rejects anything that is not an explicit anonymous path and has no tenant.
app.UseMiddleware<TenantMiddleware>();

// Platform-level anonymous endpoints (explicitly listed in TenantMiddleware):
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/", () => "Hello from bdaey API");

// Tenant-scoped endpoints. The /settings probe endpoints are test/development
// only until the real Identity module lands; they are not mapped in Production.
app.MapTenancyEndpoints(app.Environment.IsDevelopment());

app.Run();

// Exposed so WebApplicationFactory<Program> can start the app in tests.
public partial class Program;
