namespace Bdaey.Api;

/// <summary>
/// What a deployment must provide, checked before anything else is wired.
///
/// Development is allowed to run on defaults so a developer machine needs no setup. Every
/// other environment must say where its database is and which host the platform answers
/// on: a missing connection string would otherwise show up as a 503 on the first request,
/// long after the container reported itself healthy.
///
/// The secrets (BDAEY_CSRF_KEY, BDAEY_SECRETS_KEY, BDAEY_INTERNAL_TOKEN) are validated where
/// they are resolved, with the same rule: a published default is refused outside Development.
/// The internal token is resolved here as well, at startup, because a deployment without it
/// would start healthy and then render every shop as unavailable.
/// </summary>
public static class StartupRequirements
{
    /// <summary>The connection strings the web process needs. The owner's is not one of them.</summary>
    private static readonly string[] RequiredConnectionStrings = ["App", "Platform"];

    public static void Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            return;
        }

        // Throws with the reason when it is absent, short, or the published default.
        Tenancy.InternalTenantHeader.ResolveToken(configuration, isDevelopment: false);

        var missing = RequiredConnectionStrings
            .Where(name => string.IsNullOrEmpty(configuration.GetConnectionString(name)))
            .Select(name => $"ConnectionStrings:{name}")
            .ToList();

        if (missing.Count == 0)
        {
            return;
        }

        throw new InvalidOperationException(
            $"The application cannot start in the {environment.EnvironmentName} environment: " +
            $"{string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} not configured. " +
            "The web process runs as the application's database role only; the schema owner's " +
            "connection belongs to the migrate and purge commands.");
    }
}
