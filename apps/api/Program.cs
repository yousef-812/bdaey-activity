using Bdaey.Api.Identity;
using Bdaey.Api.Platform;
using Bdaey.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Tenant plumbing: one session (connection + transaction) per request, resolved
// from the Host by TenantMiddleware before any endpoint runs.
builder.Services.AddScoped<TenantSession>();
builder.Services.AddScoped<ITenantContext>(services => services.GetRequiredService<TenantSession>());

// Reads: one short READ ONLY transaction per unit of work, committed before anything
// is serialized. This is what keeps a GET from holding a connection for its duration.
builder.Services.AddScoped<TenantDb>();

// The daily cleanup of expired sessions and reset tokens. It runs as the schema owner
// and says so loudly when that connection is not configured.
builder.Services.AddSingleton<ExpiredDataPurger>();
builder.Services.AddHostedService(services => services.GetRequiredService<ExpiredDataPurger>());
builder.Services.AddScoped<AppDbContext>(services =>
{
    var session = services.GetRequiredService<TenantSession>();
    if (session.Connection is null || session.Transaction is null)
    {
        // Fail closed: this context is the request's write context and only exists
        // while TenantMiddleware holds a transaction for a non-safe method. On a read
        // request there is no transaction, and reads go through TenantDb instead.
        throw new InvalidOperationException(
            "The write context needs the request's tenant transaction; a read request has none. " +
            "Reads go through TenantDb.InTenantAsync.");
    }

    var options = new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(session.Connection)
        .Options;

    var context = new AppDbContext(options);
    context.Database.UseTransaction(session.Transaction);
    return context;
});

// Identity: password hashing, session authentication, deny-by-default authorization,
// the login rate limiter and the forwarded-header rules the limiter depends on.
builder.Services.AddBdaeyIdentity(builder.Configuration, builder.Environment);

// The platform administration: its own host, its own session scheme, its own
// connection string and the tables no tenant role can touch.
builder.Services.AddBdaeyPlatform(builder.Configuration, builder.Environment);

// One shape for an unhandled exception: a 500 with no internal detail. An unreachable
// database is the exception that gets the pipeline's empty 503 instead.
builder.Services.AddExceptionHandler<TenantDatabaseUnavailableExceptionHandler>();
builder.Services.AddProblemDetails();

// A maintenance command runs instead of the web host: no listener, no seed, no
// migration. `platform create-admin` is how the first administrator exists at all.
var commandExit = await PlatformCli.TryRunAsync(args, builder.Configuration, Console.In, Console.Out);
if (commandExit is not null)
{
    return commandExit.Value;
}

var app = builder.Build();

// Schema first: runs with the migrations connection string (table owner).
// The api migrates itself at startup, which is only safe while it runs as a
// single replica: two replicas starting together would race the same migration
// and one of them would fail. Before the api scales out, this call has to move
// into its own one-shot migrate job that runs before the replicas start.
await MigrationsRunner.ApplyAsync(app.Services);

// Then development data, if BDAEY_SEED_DEV=1 and this is Development.
await DevSeedRunner.ApplyAsync(app.Services);

if (app.Services.GetRequiredService<SecretsKey>().UsedDevelopmentDefault)
{
    app.Logger.LogWarning(
        "BDAEY_SECRETS_KEY is not set; the documented development default is in use. " +
        "Set it before this application runs anywhere but a developer machine.");
}

if (app.Services.GetRequiredService<CsrfKey>().UsedDevelopmentDefault)
{
    app.Logger.LogWarning(
        "BDAEY_CSRF_KEY is not set; the documented development default is in use. " +
        "Set it before this application runs anywhere but a developer machine.");
}

// The order below is part of the security contract, not a style choice:
//   1. forwarded headers, so the rate limiter sees the real client IP and scheme
//      when, and only when, a configured proxy set them;
//   2. one place that turns an unhandled exception into a 500 without leaking it;
//   3. routing, so the rate limiter can be attached per endpoint;
//   4. the login rate limiter, before any tenant work and before any user lookup;
//   5. the tenant, resolved from the Host and scoped to the whole request;
//   6. authentication, deliberately after the tenant: a session is only ever
//      resolved inside the tenant transaction, so a cookie from another tenant
//      finds nothing;
//   7. the password-change gate, then CSRF and Origin, which both need the session;
//   8. authorization last, so nothing runs before the request is authorized.
// Forwarded headers only when a proxy is configured: with none, the headers are never
// read, so no client can choose its own address (which the login limiter partitions
// on) or its own scheme (which the Origin check compares).
if (TrustedProxies.IsConfigured(app.Configuration))
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler();
app.UseRouting();
app.UseRateLimiter();

// The host split comes first: a platform request never resolves a tenant, and a tenant
// request never reaches a platform endpoint. Both wrong combinations are a 404.
app.UseMiddleware<PlatformMiddleware>();
app.UseMiddleware<TenantMiddleware>();
app.UseAuthentication();
app.UseMiddleware<PasswordChangeGateMiddleware>();
app.UseMiddleware<CsrfProtectionMiddleware>();
app.UseAuthorization();

// Anonymous on purpose, and this is the whole list: the health probe, the root
// greeting, the tenancy host probe CI depends on, and login itself (mapped with its
// own AllowAnonymous in IdentityEndpoints). Everything else needs a session.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

app.MapGet("/", () => "Hello from bdaey API").AllowAnonymous();

app.MapTenancyEndpoints();
app.MapIdentityEndpoints();
app.MapUserEndpoints();
app.MapPlatformEndpoints();

app.Run();
return 0;

// Exposed so WebApplicationFactory<Program> can start the app in tests.
public partial class Program;
