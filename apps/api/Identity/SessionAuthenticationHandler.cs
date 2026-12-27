using System.Security.Claims;
using System.Text.Encodings.Web;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Bdaey.Api.Identity;

public static class SessionAuthenticationDefaults
{
    public const string Scheme = "BdaeySession";
}

/// <summary>
/// Resolves the __Host-bdaey_session cookie to a user inside the request's own tenant
/// transaction.
///
/// The lookup joins sessions to users on (tenant_id, user_id) and matches the SHA-256
/// of the cookie, so:
/// - a cookie minted for another tenant matches nothing (the query is tenant-scoped
///   and row level security restricts it again) and the request stays unauthenticated;
/// - an expired session matches nothing;
/// - a deactivated user matches nothing, so access is lost on the very next request.
///
/// The handler runs after TenantMiddleware on purpose: there is no session without a
/// tenant, and nothing may resolve one before the tenant context exists.
/// </summary>
public sealed class SessionAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly TenantSession _session;
    private readonly IdentityStore _store;

    public SessionAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        TenantSession session,
        IdentityStore store)
        : base(options, logger, encoder)
    {
        _session = session;
        _store = store;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // An anonymous path has no tenant, and therefore no session. A read request has
        // a tenant but no transaction: the lookup below opens its own short READ ONLY
        // transaction, so authentication never needs the request to hold one.
        if (!_session.IsResolved)
        {
            return AuthenticateResult.NoResult();
        }

        var token = Request.Cookies[SessionCookie.Name];
        if (string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        var tokenHash = SessionToken.Hash(token);
        var found = await _store.FindSessionAsync(tokenHash, Context.RequestAborted);
        if (found is null)
        {
            return AuthenticateResult.NoResult();
        }

        // Bookkeeping only, and only when it is actually due: the lookup already
        // returned last_seen_at, so a fresh session costs no write at all. It is not a
        // sliding lifetime either, the session still ends at expires_at.
        if (DateTime.UtcNow - found.LastSeenAt >= IdentityStore.LastSeenInterval)
        {
            await TouchAsync(tokenHash);
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, found.UserId.ToString()),
            new Claim(ClaimTypes.Email, found.Email),
            new Claim(ClaimTypes.Name, found.DisplayName ?? found.Email),
            new Claim(ClaimTypes.Role, found.Role),
            new Claim(IdentityClaims.MustChangePassword, found.MustChangePassword ? "true" : "false"),
        ], SessionAuthenticationDefaults.Scheme);

        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SessionAuthenticationDefaults.Scheme));
    }

    /// <summary>
    /// Refreshes last_seen_at, and never fails the request over it: the session is valid
    /// whether or not the timestamp moved, so a database hiccup here must not turn a
    /// good request into an error. A client that went away is different, and is left to
    /// the pipeline.
    /// </summary>
    private async Task TouchAsync(byte[] tokenHash)
    {
        try
        {
            await _store.TouchSessionAsync(tokenHash, IdentityStore.LastSeenInterval, Context.RequestAborted);
        }
        catch (OperationCanceledException) when (Context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not refresh the session's last_seen_at.");
        }
    }
}
