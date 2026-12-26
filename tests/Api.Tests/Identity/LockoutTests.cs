using System.Net;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The lockout: five consecutive failures lock the account for fifteen minutes, a
/// correct password during the lock is indistinguishable from a wrong one, the lock
/// expires on its own, and parallel guesses cannot get past it.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class LockoutTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public LockoutTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Five_Consecutive_Failures_Lock_The_Account_For_Fifteen_Minutes()
    {
        await ResetLockStateAsync(TenancyFixture.AcmeLockoutId);

        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        for (var attempt = 1; attempt <= IdentityStore.MaxFailedAttempts; attempt++)
        {
            var response = await client.LoginAsync(TenancyFixture.AcmeLockoutEmail, TenancyFixture.WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            var (failed, lockedUntil) = await ReadLockStateAsync(TenancyFixture.AcmeLockoutId);
            Assert.Equal(attempt, failed);

            if (attempt < IdentityStore.MaxFailedAttempts)
            {
                Assert.Null(lockedUntil);
            }
            else
            {
                Assert.NotNull(lockedUntil);
                Assert.InRange(
                    lockedUntil!.Value - DateTime.UtcNow,
                    TimeSpan.FromMinutes(14),
                    TimeSpan.FromMinutes(15));
            }
        }
    }

    [Fact]
    public async Task A_Correct_Password_During_The_Lock_Returns_The_Same_401()
    {
        await LockAsync(TenancyFixture.AcmeLockoutId);

        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var correct = await client.LoginAsync(TenancyFixture.AcmeLockoutEmail, TenancyFixture.Password);
        var wrong = await client.LoginAsync(TenancyFixture.AcmeLockoutEmail, TenancyFixture.WrongPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
        Assert.False(correct.Headers.Contains("Set-Cookie"));
        Assert.Equal(
            await wrong.Content.ReadAsByteArrayAsync(),
            await correct.Content.ReadAsByteArrayAsync());

        // The lock is not extended by the attempts made during it either.
        var (failed, lockedUntil) = await ReadLockStateAsync(TenancyFixture.AcmeLockoutId);
        Assert.Equal(IdentityStore.MaxFailedAttempts, failed);
        Assert.NotNull(lockedUntil);
    }

    [Fact]
    public async Task The_Same_Login_Succeeds_Once_The_Lock_Has_Passed()
    {
        await LockAsync(TenancyFixture.AcmeLockoutId);

        // Move the lock into the past instead of waiting fifteen minutes: the check
        // is locked_until <= now(), and that is what this asserts.
        await TenantDatabase.ExecuteAsync(
            _fixture,
            TenancyFixture.TenantA,
            "update users set locked_until = now() - interval '1 second' where id = @id",
            parameters => parameters.AddWithValue("@id", TenancyFixture.AcmeLockoutId));

        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var response = await client.LoginAsync(TenancyFixture.AcmeLockoutEmail, TenancyFixture.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var (failed, lockedUntil) = await ReadLockStateAsync(TenancyFixture.AcmeLockoutId);
        Assert.Equal(0, failed);
        Assert.Null(lockedUntil);
    }

    [Fact]
    public async Task An_Expired_Lock_Starts_A_Fresh_Window()
    {
        await LockAsync(TenancyFixture.AcmeLockoutId);

        // The lock lapses on its own.
        await TenantDatabase.ExecuteAsync(
            _fixture,
            TenancyFixture.TenantA,
            "update users set locked_until = now() - interval '1 second' where id = @id",
            parameters => parameters.AddWithValue("@id", TenancyFixture.AcmeLockoutId));

        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var response = await client.LoginAsync(TenancyFixture.AcmeLockoutEmail, TenancyFixture.WrongPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        // One wrong guess after the lock, not six: the counter starts again at one and
        // the account is not locked for another fifteen minutes.
        var (failed, lockedUntil) = await ReadLockStateAsync(TenancyFixture.AcmeLockoutId);
        Assert.Equal(1, failed);
        Assert.Null(lockedUntil);
    }

    [Fact]
    public async Task Parallel_Attempts_Cannot_Get_Past_The_Lockout()
    {
        await ResetLockStateAsync(TenancyFixture.AcmeParallelId);

        // Eight concurrent wrong passwords against an account with no failures yet.
        // The reservation UPDATE takes the row lock, so they serialise: five count,
        // the rest match no row because the account is locked by then.
        var attempts = Enumerable.Range(0, 8).Select(_ =>
        {
            var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
            return client.LoginAsync(TenancyFixture.AcmeParallelEmail, TenancyFixture.WrongPassword);
        });

        var responses = await Task.WhenAll(attempts);

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }

        // Identical bodies: nothing says how far any single guess got.
        var bodies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var response in responses)
        {
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        Assert.Single(bodies);

        // Exactly five failures were counted, never eight: the lock held under load.
        var (failed, lockedUntil) = await ReadLockStateAsync(TenancyFixture.AcmeParallelId);
        Assert.Equal(IdentityStore.MaxFailedAttempts, failed);
        Assert.NotNull(lockedUntil);
    }

    private Task ResetLockStateAsync(Guid userId) =>
        TenantDatabase.ExecuteAsync(
            _fixture,
            TenancyFixture.TenantA,
            "update users set failed_login_count = 0, locked_until = null where id = @id",
            parameters => parameters.AddWithValue("@id", userId));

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

    private async Task<(int Failed, DateTime? LockedUntil)> ReadLockStateAsync(Guid userId)
    {
        var failed = 0;
        DateTime? lockedUntil = null;

        await TenantDatabase.WithTransactionAsync(
            _fixture,
            TenancyFixture.TenantA,
            async (connection, transaction) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "select failed_login_count, locked_until from users where id = @id";
                command.Parameters.AddWithValue("@id", userId);

                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync(), $"user {userId} is missing");
                failed = reader.GetInt32(0);
                lockedUntil = reader.IsDBNull(1) ? null : reader.GetDateTime(1);
            });

        return (failed, lockedUntil);
    }
}
