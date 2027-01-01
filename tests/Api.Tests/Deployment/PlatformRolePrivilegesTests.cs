using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// What the platform role may touch, checked on a database built by the migrations.
///
/// The platform administration connects as its own role, and that role's privileges are
/// written by the migrations rather than by the application. A role that was created after
/// the migration that granted them gets nothing, and the only symptom is a 500 on the first
/// sign-in — on a deployment whose readiness probe, health endpoint and tests all pass. So
/// the privileges are asserted here, in full, rather than trusted.
///
/// The expectation is written out table by table instead of sampled. A sample proves only
/// what it names: a migration that hands the role a privilege nobody intended, or that
/// re-states one a later migration took away, passes a test that only checks the grants it
/// expects to be missing. Here a table that is not listed must hold no privilege at all, so
/// any widening fails the build and has to be written down on purpose.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformRolePrivilegesTests : IClassFixture<TenancyFixture>
{
    /// <summary>
    /// Every table privilege the platform role is meant to hold. Space-separated, and a
    /// table that is absent from this list is expected to have none.
    /// </summary>
    private static readonly (string Name, string Privileges)[] ExpectedTablePrivileges =
    [
        // Its own administration: it signs in, keeps sessions, burns recovery codes.
        ("platform_admins", "SELECT INSERT UPDATE DELETE"),
        ("platform_sessions", "SELECT INSERT UPDATE DELETE"),
        ("platform_recovery_codes", "SELECT INSERT UPDATE DELETE"),

        // Append only, for this role too. A trail the reader can rewrite is not a trail.
        ("platform_audit_logs", "SELECT INSERT"),

        // Provisioning: it creates a shop, its first user and its hostname.
        ("tenants", "SELECT INSERT UPDATE"),
        ("domains", "SELECT INSERT UPDATE DELETE"),
        ("users", "SELECT INSERT"),
        ("audit_logs", "SELECT INSERT"),
        ("password_reset_tokens", "SELECT INSERT"),

        // What the platform sells, and what a shop owes for it.
        ("services", "SELECT INSERT UPDATE DELETE"),
        ("service_prices", "SELECT INSERT UPDATE DELETE"),
        ("subscriptions", "SELECT INSERT UPDATE DELETE"),
        ("tenant_services", "SELECT INSERT UPDATE DELETE"),
        ("entitlements", "SELECT INSERT UPDATE DELETE"),
        ("billing_versions", "SELECT INSERT UPDATE DELETE"),

        // The coupons it hands out and the signup that spends one: the platform role is the
        // only role with any privilege on this table, and it needs all four.
        ("coupons", "SELECT INSERT UPDATE DELETE"),

        // The signup form's enquiries: written by the public submission, read by the screen.
        // Nobody edits one and nothing deletes one, so there is no DELETE here.
        ("enquiries", "SELECT INSERT UPDATE"),

        // A shop asking to leave: the platform reads it and marks it handled. Nothing deletes
        // the row, and nothing deletes the shop automatically.
        ("deletion_requests", "SELECT INSERT UPDATE"),

        // An issued invoice never changes and nothing deletes one, so the platform may add
        // and correct one but not remove it. Nothing in the codebase deletes an invoice or a
        // payment; the DELETE the billing migration granted is revoked by the regrant.
        ("invoices", "SELECT INSERT UPDATE"),
        ("payments", "SELECT INSERT UPDATE"),

        ("expenses", "SELECT INSERT UPDATE DELETE"),
        ("notifications", "SELECT INSERT UPDATE DELETE"),
        ("tickets", "SELECT INSERT UPDATE DELETE"),
        ("ticket_messages", "SELECT INSERT UPDATE DELETE"),
        ("feedback", "SELECT INSERT UPDATE DELETE"),
        ("branches", "SELECT INSERT"),

        // Read only: the platform reads a shop's usage, it never writes the meter.
        ("usage_records", "SELECT"),

        // Append only for every role: it may add a row and read it, and nothing may rewrite
        // or remove one.
        ("sales_ledger", "SELECT INSERT"),

        // Which migration the schema is at, so the API can refuse to serve an old one.
        ("__EFMigrationsHistory", "SELECT"),
    ];

    /// <summary>
    /// The one column the platform reaches without a table-wide grant: it may mark a reset
    /// token used, and cannot rewrite the token itself.
    /// </summary>
    private static readonly (string Name, string Privilege)[] ExpectedColumnPrivileges =
    [
        ("password_reset_tokens", "UPDATE on used_at"),
    ];

    /// <summary>
    /// The one sequence the platform may draw from: invoice numbers are its own, and every
    /// other sequence belongs to a shop.
    /// </summary>
    private static readonly (string Name, string Privilege)[] ExpectedSequencePrivileges =
    [
        ("invoice_number_seq", "USAGE"),
    ];

    private readonly TenancyFixture _fixture;

    public PlatformRolePrivilegesTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task The_Platform_Role_Has_Exactly_The_Table_Privileges_The_Migrations_Intend()
    {
        var expected = new HashSet<(string Name, string Privilege)>();
        foreach (var (table, privileges) in ExpectedTablePrivileges)
        {
            foreach (var privilege in privileges.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                expected.Add((table, privilege));
            }
        }

        var actual = await ReadGrantedAsync(
            """
            select c.relname, p.privilege
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            cross join (values ('SELECT'), ('INSERT'), ('UPDATE'), ('DELETE'),
                               ('TRUNCATE'), ('REFERENCES'), ('TRIGGER')) as p(privilege)
            where n.nspname = 'public'
              and c.relkind in ('r', 'p')
              and has_table_privilege('bdaey_platform', c.oid, p.privilege)
            """);

        AssertGrantedExactly(expected, actual);
    }

    [Fact]
    public async Task The_Platform_Role_Has_Exactly_The_Column_Privileges_The_Migrations_Intend()
    {
        // A column grant that sits under a table-wide grant says nothing new, so only the
        // ones the table grant does not already cover are compared here.
        var actual = await ReadGrantedAsync(
            """
            select c.relname, p.privilege || ' on ' || a.attname
            from pg_attribute a
            join pg_class c on c.oid = a.attrelid
            join pg_namespace n on n.oid = c.relnamespace
            cross join (values ('SELECT'), ('INSERT'), ('UPDATE'), ('REFERENCES')) as p(privilege)
            where n.nspname = 'public'
              and c.relkind in ('r', 'p')
              and a.attnum > 0
              and not a.attisdropped
              and has_column_privilege('bdaey_platform', c.oid, a.attnum, p.privilege)
              and not has_table_privilege('bdaey_platform', c.oid, p.privilege)
            """);

        AssertGrantedExactly(ExpectedColumnPrivileges.ToHashSet(), actual);
    }

    [Fact]
    public async Task The_Platform_Role_Has_Exactly_The_Sequence_Privileges_The_Migrations_Intend()
    {
        var actual = await ReadGrantedAsync(
            """
            select c.relname, p.privilege
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            cross join (values ('USAGE'), ('SELECT'), ('UPDATE')) as p(privilege)
            where n.nspname = 'public'
              and c.relkind = 'S'
              and has_sequence_privilege('bdaey_platform', c.oid, p.privilege)
            """);

        AssertGrantedExactly(ExpectedSequencePrivileges.ToHashSet(), actual);
    }

    [Fact]
    public async Task The_Platform_Role_Can_Take_An_Invoice_Number()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select has_sequence_privilege('bdaey_platform', 'invoice_number_seq', 'USAGE')";
        Assert.True((bool)(await command.ExecuteScalarAsync())!, "bdaey_platform cannot take an invoice number");
    }

    /// <summary>
    /// Reads one (name, privilege) pair per row, from a query that returns the grants the
    /// platform role holds. The query decides what "granted" means; this only collects it.
    /// </summary>
    private async Task<HashSet<(string Name, string Privilege)>> ReadGrantedAsync(string query)
    {
        var granted = new HashSet<(string Name, string Privilege)>();

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = query;

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            granted.Add((reader.GetString(0), reader.GetString(1)));
        }

        return granted;
    }

    private static void AssertGrantedExactly(
        HashSet<(string Name, string Privilege)> expected,
        HashSet<(string Name, string Privilege)> actual)
    {
        var missing = expected.Except(actual)
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ThenBy(x => x.Privilege, StringComparer.Ordinal)
            .Select(x => $"{x.Privilege} on {x.Name}")
            .ToList();

        var notIntended = actual.Except(expected)
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ThenBy(x => x.Privilege, StringComparer.Ordinal)
            .Select(x => $"{x.Privilege} on {x.Name}")
            .ToList();

        Assert.True(
            missing.Count == 0 && notIntended.Count == 0,
            "bdaey_platform's grants are not what the migrations intend."
                + Environment.NewLine
                + "Missing: "
                + (missing.Count == 0 ? "none" : string.Join(", ", missing))
                + Environment.NewLine
                + "Not intended: "
                + (notIntended.Count == 0 ? "none" : string.Join(", ", notIntended)));
    }
}
