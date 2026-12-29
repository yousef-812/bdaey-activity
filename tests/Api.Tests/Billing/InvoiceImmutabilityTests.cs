using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// An invoice is a record of what was billed, not a draft: once it is issued, the lines it
/// carries, its total and its due date are fixed. The code only ever writes status, paid_at and
/// reminded_at after issue, and this is the rule that keeps that true when someone - a future
/// handler, a migration, a person with psql - tries to write the rest.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InvoiceImmutabilityTests
{
    private readonly TenancyFixture _fixture;

    public InvoiceImmutabilityTests(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task The_Lines_The_Total_And_The_Due_Date_Of_An_Issued_Invoice_Do_Not_Change()
    {
        var invoiceId = await InsertInvoiceAsync();

        foreach (var statement in new[]
                 {
                     "update invoices set total = total + 1 where id = @id",
                     "update invoices set lines = '[]'::jsonb where id = @id",
                     "update invoices set due_at = due_at + interval '1 day' where id = @id",
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(
                () => ExecuteAsync(statement, invoiceId));

            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Contains("an issued invoice does not change", failure.MessageText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_Status_And_The_Two_Timestamps_Are_Still_Writable()
    {
        var invoiceId = await InsertInvoiceAsync();

        // Paying: the one transition the code makes, and the reason the rule cannot simply
        // freeze the whole row.
        Assert.Equal(1, await ExecuteAsync(
            "update invoices set status = 'paid', paid_at = now() where id = @id", invoiceId));

        // Reminding: the overdue job's only write.
        Assert.Equal(1, await ExecuteAsync(
            "update invoices set reminded_at = now() where id = @id", invoiceId));
    }

    [Fact]
    public async Task An_Issued_Invoice_Is_Not_Deleted()
    {
        var invoiceId = await InsertInvoiceAsync();

        // A correction is a new document, not a missing one: removing the row would take the
        // evidence with it.
        var failure = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync("delete from invoices where id = @id", invoiceId));

        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Contains("is not deleted", failure.MessageText, StringComparison.Ordinal);
    }

    private async Task<Guid> InsertInvoiceAsync()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into invoices (number, subject_tenant_id, lines, total, due_at, status)
            values (@number, @tenant, '[{"description":"test","amount":100.00}]'::jsonb, 100.00, now(), 'open')
            returning id
            """;
        command.Parameters.AddWithValue("@number", "INV-IMMUTABLE-" + Guid.NewGuid().ToString("N")[..8]);
        command.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);

        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    private async Task<int> ExecuteAsync(string sql, Guid invoiceId)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", invoiceId);

        return await command.ExecuteNonQueryAsync();
    }
}
