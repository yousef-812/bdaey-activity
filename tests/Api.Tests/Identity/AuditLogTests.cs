using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The audit trail: one row per sensitive action, written in the same transaction as the
/// change, scoped to its tenant, and append-only for the application's own database role.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class AuditLogTests : IClassFixture<TenancyApiFactory>
{
    private const string UsersPath = "/api/users";
    private const string AuditPath = "/api/audit";
    private const string PasswordPath = "/api/auth/password";
    private const string InitialPassword = "the password the owner set";

    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public AuditLogTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Each_Sensitive_Action_Writes_Exactly_One_Row()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = $"{Guid.NewGuid():N}@acme.test";

        var created = await owner.PostJsonAsync(
            UsersPath, new { email, role = "cashier", password = InitialPassword });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var userId = ReadGuid(await created.Content.ReadAsStringAsync(), "id");

        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"{UsersPath}/{userId}", new { displayName = "Audited" })).StatusCode);

        var reset = await owner.PostJsonAsync($"{UsersPath}/{userId}/password");
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        using var resetBody = JsonDocument.Parse(await reset.Content.ReadAsStringAsync());
        var temporary = resetBody.RootElement.GetProperty("temporaryPassword").GetString()!;

        // The reset ended any session the account had, so the self change starts from a
        // fresh login with the temporary password.
        var user = await LoginAsync(TenancyFixture.HostA, email, temporary);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await user.PostJsonAsync(
                PasswordPath, new { currentPassword = temporary, newPassword = "a chosen password now" })).StatusCode);

        Assert.Equal(1L, await CountAsync("user.created", userId));
        Assert.Equal(1L, await CountAsync("user.updated", userId));
        Assert.Equal(1L, await CountAsync("user.password_reset", userId));
        Assert.Equal(1L, await CountAsync("auth.password_changed", userId));

        // Every row names the actor, and none of them carries a password or a hash.
        var rows = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            """
            select count(*)
            from audit_logs
            where target_id = @id
              and target_type = 'user'
              and actor_user_id is not null
              and not (details ? 'password')
              and not (details ? 'passwordHash')
            """,
            parameters => parameters.AddWithValue("@id", userId));
        Assert.Equal(4, rows);
    }

    [Fact]
    public async Task A_Change_That_Fails_Takes_Its_Audit_Row_With_It()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = $"{Guid.NewGuid():N}@acme.test";

        // A trigger that refuses this one insert. The store writes its audit row before
        // it writes the user, so a failure here is exactly the case the requirement is
        // about: the trail must not describe a change that did not happen.
        await ExecAsOwnerAsync(
            $"""
             create or replace function test_fail_users_insert() returns trigger
             language plpgsql as $$
             begin
               if new.email = '{email}' then
                 raise exception 'test: the insert was refused';
               end if;
               return new;
             end
             $$;
             create trigger test_fail_users_insert
               before insert on users
               for each row execute function test_fail_users_insert();
             """);

        try
        {
            var response = await owner.PostJsonAsync(
                UsersPath, new { email, role = "cashier", password = InitialPassword });

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        finally
        {
            await ExecAsOwnerAsync(
                "drop trigger if exists test_fail_users_insert on users; " +
                "drop function if exists test_fail_users_insert();");
        }

        // Neither the account nor its audit row survived.
        Assert.Equal(
            0,
            await TenantDatabase.ScalarAsync<long>(
                _fixture,
                TenancyFixture.TenantA,
                "select count(*) from users where email = @email",
                parameters => parameters.AddWithValue("@email", email)));

        Assert.Equal(
            0,
            await TenantDatabase.ScalarAsync<long>(
                _fixture,
                TenancyFixture.TenantA,
                "select count(*) from audit_logs where details->>'email' = @email",
                parameters => parameters.AddWithValue("@email", email)));
    }

    [Fact]
    public async Task The_App_Role_Cannot_Update_Or_Delete_Audit_Rows()
    {
        // Nothing to read first: the grant is the guarantee, not the row.
        await AssertInsufficientPrivilegeAsync("update audit_logs set action = 'rewritten'");
        await AssertInsufficientPrivilegeAsync("delete from audit_logs");

        // And it can still do the two things it is allowed to do, so the refusal above is
        // the grant and not a broken connection.
        Assert.Equal(
            0L,
            await TenantDatabase.ScalarAsync<long>(
                _fixture, TenancyFixture.TenantA, "select count(*) from audit_logs where false"));
    }

    [Fact]
    public async Task Audit_Rows_Are_Scoped_To_Their_Tenant()
    {
        var acme = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var created = await acme.PostJsonAsync(
            UsersPath,
            new { email = $"{Guid.NewGuid():N}@acme.test", role = "cashier", password = InitialPassword });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var target = ReadGuid(await created.Content.ReadAsStringAsync(), "id");

        var acmeAudit = await acme.GetAsync($"{AuditPath}?limit=200");
        Assert.Equal(HttpStatusCode.OK, acmeAudit.StatusCode);
        Assert.Contains(target.ToString(), await acmeAudit.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // The other tenant's owner sees an audit trail with none of it in.
        var globex = await LoginAsync(TenancyFixture.HostB, TenancyFixture.GlobexOwnerEmail);
        var globexAudit = await globex.GetAsync($"{AuditPath}?limit=200");
        Assert.Equal(HttpStatusCode.OK, globexAudit.StatusCode);
        Assert.DoesNotContain(
            target.ToString(),
            await globexAudit.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            0L,
            await TenantDatabase.ScalarAsync<long>(
                _fixture,
                TenancyFixture.TenantB,
                "select count(*) from audit_logs where target_id = @id",
                parameters => parameters.AddWithValue("@id", target)));
    }

    private async Task<long> CountAsync(string action, Guid targetId) =>
        await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            "select count(*) from audit_logs where action = @action and target_id = @id",
            parameters =>
            {
                parameters.AddWithValue("@action", action);
                parameters.AddWithValue("@id", targetId);
            });

    private async Task AssertInsufficientPrivilegeAsync(string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.ExecuteAsync(_fixture, TenancyFixture.TenantA, sql));

        // 42501: insufficient_privilege. Not "no rows" - the statement itself is refused.
        Assert.Equal("42501", error.SqlState);
    }

    private async Task ExecAsOwnerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email, string? password = null)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, password ?? TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static Guid ReadGuid(string json, string property)
    {
        using var body = JsonDocument.Parse(json);
        return body.RootElement.GetProperty(property).GetGuid();
    }
}
