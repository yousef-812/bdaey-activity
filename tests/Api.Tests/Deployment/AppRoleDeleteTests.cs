using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// Every table the tenant application deletes from, checked as the role that deletes.
///
/// A missing grant is invisible until the one code path that needs it runs, and then it looks
/// like a broken screen: the storefront's home sections could not be replaced, and unblocking
/// a phone could not delete its row, because bdaey_app held SELECT, INSERT and UPDATE and no
/// DELETE. A database created from scratch has the grants and hides the gap entirely, so the
/// list is written down here rather than trusted, and a table added to the code has to be
/// added here too.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class AppRoleDeleteTests : IClassFixture<TenancyFixture>
{
    /// <summary>
    /// The tables the tenant code issues a delete against, from a search of apps/api for
    /// "delete from": sessions, tenant_settings, the three catalog tables that are replaced on
    /// save, home_sections, and blocked_phones. The maintenance commands are not here: they run
    /// on the owner's connection.
    /// </summary>
    private static readonly string[] DeletedTables =
    [
        "sessions",
        "tenant_settings",
        "product_images",
        "product_options",
        "variant_option_values",
        "home_sections",
        "blocked_phones",
    ];

    private readonly TenancyFixture _fixture;

    public AppRoleDeleteTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task The_App_Role_Can_Delete_What_The_Code_Deletes()
    {
        var missing = new List<string>();

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        foreach (var table in DeletedTables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "select has_table_privilege('bdaey_app', @table, 'DELETE')";
            command.Parameters.AddWithValue("@table", table);

            if (!(bool)(await command.ExecuteScalarAsync())!)
            {
                missing.Add(table);
            }
        }

        Assert.True(
            missing.Count == 0,
            "bdaey_app cannot delete from: " + string.Join(", ", missing) +
            ". Add the grant in a migration, and the table here.");
    }
}
