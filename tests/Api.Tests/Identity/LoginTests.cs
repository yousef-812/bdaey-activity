using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// Login and me: the happy path, the one response every credential failure gets, and
/// what actually lands in the database.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class LoginTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public LoginTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Correct_Login_Returns_The_User_And_A_Working_Session()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        var response = await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // The cookie: __Host- needs Secure, Path=/ and no Domain, and it carries the
        // token, never the hash.
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(SessionCookie.Name + "=", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.OrdinalIgnoreCase);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var user = body.RootElement.GetProperty("user");
        Assert.Equal(TenancyFixture.AcmeOwnerId, user.GetProperty("id").GetGuid());
        Assert.Equal(TenancyFixture.AcmeOwnerEmail, user.GetProperty("email").GetString());
        Assert.Equal("owner", user.GetProperty("role").GetString());

        var csrfToken = body.RootElement.GetProperty("csrfToken").GetString();
        Assert.False(string.IsNullOrEmpty(csrfToken));

        // /me returns the same user, and the same token because it is derived from
        // the session.
        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        using var meBody = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        var meUser = meBody.RootElement.GetProperty("user");
        Assert.Equal(user.GetProperty("id").GetGuid(), meUser.GetProperty("id").GetGuid());
        Assert.Equal(user.GetProperty("email").GetString(), meUser.GetProperty("email").GetString());
        Assert.Equal(user.GetProperty("role").GetString(), meUser.GetProperty("role").GetString());
        Assert.Equal(csrfToken, meBody.RootElement.GetProperty("csrfToken").GetString());

        // The row holds the SHA-256 of the token, and not the token.
        var sessionToken = client.Cookie![(SessionCookie.Name.Length + 1)..];
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sessionToken));

        var storedByHash = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            "select count(*) from sessions where token_hash = @hash and user_id = @userId",
            parameters =>
            {
                parameters.AddWithValue("@hash", hash);
                parameters.AddWithValue("@userId", TenancyFixture.AcmeOwnerId);
            });
        Assert.Equal(1L, storedByHash);

        var storedRaw = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            "select count(*) from sessions where token_hash = convert_to(@raw, 'UTF8')",
            parameters => parameters.AddWithValue("@raw", sessionToken));
        Assert.Equal(0L, storedRaw);
    }

    [Fact]
    public async Task Every_Credential_Failure_Returns_The_Same_401()
    {
        await LockAsync(TenancyFixture.AcmeLockoutId);

        // Unknown email, wrong password, inactive user, locked account: four different
        // reasons, one response.
        var unknown = await AttemptAsync("nobody@acme.test", TenancyFixture.Password);
        var wrong = await AttemptAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.WrongPassword);
        var inactive = await AttemptAsync(TenancyFixture.AcmeInactiveEmail, TenancyFixture.Password);
        var locked = await AttemptAsync(TenancyFixture.AcmeLockoutEmail, TenancyFixture.Password);

        foreach (var (reason, response) in new[]
        {
            ("unknown email", unknown),
            ("wrong password", wrong),
            ("inactive user", inactive),
            ("locked account", locked),
        })
        {
            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized,
                $"{reason} answered {(int)response.StatusCode}, expected 401.");
            Assert.False(
                response.Headers.Contains("Set-Cookie"),
                $"{reason} set a session cookie on a failure.");
        }

        var expected = await unknown.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, await wrong.Content.ReadAsByteArrayAsync());
        Assert.Equal(expected, await inactive.Content.ReadAsByteArrayAsync());
        Assert.Equal(expected, await locked.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task The_Stored_Password_Is_An_Identity_V3_Hash_And_Never_The_Plaintext()
    {
        var hash = await TenantDatabase.ScalarAsync<string>(
            _fixture,
            TenancyFixture.TenantA,
            "select password_hash from users where id = @id",
            parameters => parameters.AddWithValue("@id", TenancyFixture.AcmeOwnerId));

        // ASP.NET Core Identity V3: version 1, then the PRF, the iteration count and
        // the salt, base64 encoded. Every V3 hash starts with AQAAAA.
        Assert.StartsWith("AQAAAA", hash, StringComparison.Ordinal);
        Assert.True(hash.Length > 80, $"The hash is only {hash.Length} characters; that is not a V3 hash.");
        Assert.DoesNotContain(TenancyFixture.Password, hash, StringComparison.Ordinal);

        var plaintextRows = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            """
            select (select count(*) from users where password_hash like '%' || @password || '%')
                 + (select count(*) from users where email like '%' || @password || '%')
            """,
            parameters => parameters.AddWithValue("@password", TenancyFixture.Password));
        Assert.Equal(0L, plaintextRows);
    }

    private async Task<HttpResponseMessage> AttemptAsync(string email, string password)
    {
        // A fresh client per attempt: no cookie is carried between them.
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        return await client.LoginAsync(email, password);
    }

    /// <summary>Puts a user straight into the locked state, so the test does not wait 15 minutes.</summary>
    private Task LockAsync(Guid userId) =>
        TenantDatabase.ExecuteAsync(
            _fixture,
            TenancyFixture.TenantA,
            """
            update users
            set failed_login_count = @maxFailedAttempts,
                locked_until = now() + interval '15 minutes'
            where id = @id
            """,
            parameters =>
            {
                parameters.AddWithValue("@id", userId);
                parameters.AddWithValue("@maxFailedAttempts", IdentityStore.MaxFailedAttempts);
            });
}
