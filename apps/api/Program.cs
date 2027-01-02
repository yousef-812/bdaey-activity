using Bdaey.Api;
using Bdaey.Api.Billing;
using Bdaey.Api.Catalog;
using Bdaey.Api.Inventory;
using Bdaey.Api.Storefront;
using Bdaey.Api.Identity;
using Bdaey.Api.Leaving;
using Bdaey.Api.Onboarding;
using Bdaey.Api.Platform;
using Bdaey.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// A maintenance command runs instead of the web host: no listener, no seed, no
// migration. `migrate` and `purge` need the schema owner's connection and are the only
// things that do; `platform create-admin` is how the first administrator exists at all.
var commandExit = await MaintenanceCli.TryRunAsync(
    args, builder.Configuration, builder.Environment, Console.In, Console.Out);
if (commandExit is not null)
{
    return commandExit.Value;
}


// A deployment that is missing a setting stops here, not on its first request.
StartupRequirements.Validate(builder.Configuration, builder.Environment);

// Tenant plumbing: one session (connection + transaction) per request, resolved
// from the Host by TenantMiddleware before any endpoint runs.
builder.Services.AddScoped<TenantSession>();
builder.Services.AddScoped<ITenantContext>(services => services.GetRequiredService<TenantSession>());

// Reads: one short READ ONLY transaction per unit of work, committed before anything
// is serialized. This is what keeps a GET from holding a connection for its duration.
builder.Services.AddScoped<TenantDb>();

// The cleanup of expired sessions and reset tokens. It is not a hosted service: it needs
// the schema owner's connection, and the web process no longer holds one. `dotnet
// Bdaey.Api.dll purge` runs it from the daily job; the registration stays so the tests can
// call it directly.
builder.Services.AddSingleton<ExpiredDataPurger>();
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

// The catalog: categories, products, variants, images and the CSV import.
//
// Images go to Cloudflare R2 when the object store is configured, and to local disk when it
// is not, so a development stack runs with no credentials at all. The rest of the code only
// knows IObjectStorage, and the two implementations answer the same three calls.
var objectStore = new R2Options
{
    Endpoint = builder.Configuration["Storage:R2:Endpoint"],
    Bucket = builder.Configuration["Storage:R2:Bucket"],
    AccessKeyId = builder.Configuration["Storage:R2:AccessKeyId"],
    SecretAccessKey = builder.Configuration["Storage:R2:SecretAccessKey"],
    PublicBaseUrl = builder.Configuration["Storage:R2:PublicBaseUrl"],
};
builder.Services.AddSingleton(objectStore);
if (objectStore.IsConfigured)
{
    builder.Services.AddSingleton<IObjectStorage, R2ObjectStorage>();
}
else
{
    builder.Services.AddSingleton<IObjectStorage, LocalDiskObjectStorage>();
}
builder.Services.AddScoped<CategoryStore>();
builder.Services.AddScoped<ProductStore>();
builder.Services.AddScoped<ImageStore>();
builder.Services.AddScoped<ProductImporter>();

// The inventory: the one writer of stock, and every document that moves it.
builder.Services.AddScoped<InventoryService>();

// The storefront: what a guest sees, and the orders the shop processes.
builder.Services.AddScoped<StorefrontService>();
builder.Services.AddScoped<StoreAssetStore>();
builder.Services.AddScoped<StoreFaceStore>();
builder.Services.AddScoped<Bdaey.Api.Pages.PageNodeStore>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<OrderExpiryJob>();
// Billing and platform operations: what the platform sells, what a shop owes, and the gate
// that decides which modules a shop may use at all.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<BillingStore>();
builder.Services.AddScoped<AccountStore>();
builder.Services.AddScoped<OverdueJob>();
builder.Services.AddScoped<PriceStore>();
builder.Services.AddScoped<BillingVersionStore>();
builder.Services.AddScoped<InvoiceRunStore>();
builder.Services.AddScoped<PriceNoticeJob>();

// Onboarding: the coupons the platform hands out and the people who ask to join. The
// coupon table is the platform's, so the store reaches it on the platform connection.
builder.Services.AddScoped<CouponStore>();
builder.Services.AddScoped<EnquiryStore>();

// Leaving: the shop's own data as a file, and the request that tells us it wants to go.
builder.Services.AddScoped<LeavingStore>();
builder.Services.AddScoped<PublicHost>();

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


var app = builder.Build();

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

// Headers first, so even a rejected request carries them.
app.UseMiddleware<SecurityHeadersMiddleware>();

// The API is not browser-facing: every request must carry the shared token the front end
// adds, and /health and /ready are the only exceptions. It runs before routing, the rate
// limiter, the host split and any tenant work, so a request without the token costs one
// header read and no connection.
app.UseMiddleware<InternalOnlyMiddleware>();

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
app.UseMiddleware<ServiceGateMiddleware>();

// Anonymous on purpose, and this is the whole list: the health probe, the root
// greeting, the tenancy host probe CI depends on, and login itself (mapped with its
// own AllowAnonymous in IdentityEndpoints). Everything else needs a session.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

// Readiness: the process is up and the database answers, and it says which migration the
// schema is at. A deploy that has not run `migrate` yet is visible here rather than as a
// 500 on the first request.
app.MapGet("/ready", ReadinessEndpoint.CheckAsync).AllowAnonymous();

app.MapGet("/", () => "Hello from bdaey API").AllowAnonymous();

app.MapTenancyEndpoints();
app.MapIdentityEndpoints();
app.MapUserEndpoints();
app.MapCatalogEndpoints();
app.MapInventoryEndpoints();
app.MapStorefrontEndpoints();
app.MapPlatformEndpoints();
app.MapBillingEndpoints();
app.MapAccountEndpoints();
app.MapBillingPricingEndpoints();
app.MapBillingVersionEndpoints();
app.MapPublicOnboardingEndpoints();
app.MapLeavingEndpoints();

app.Run();
return 0;

// Exposed so WebApplicationFactory<Program> can start the app in tests.
public partial class Program;
