using System.Net;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Catalog;

/// <summary>
/// The database's half of the contract: row level security on every catalog table with one
/// policy each, composite keys so a row cannot point at another tenant's row, and a grant
/// list that makes a product impossible to delete.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class CatalogSchemaTests : IClassFixture<TenancyApiFactory>
{
    private static readonly string[] Tables =
    [
        "categories", "products", "product_options", "product_option_values", "variants",
        "variant_option_values", "variant_costs", "product_images", "import_jobs",
    ];

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public CatalogSchemaTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task Every_Catalog_Table_Is_Forced_And_Has_Exactly_One_Policy()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        foreach (var table in Tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                select c.relrowsecurity, c.relforcerowsecurity,
                       (select count(*) from pg_policies p
                         where p.schemaname = 'public' and p.tablename = c.relname) as policies,
                       (select count(*) from pg_policies p
                         where p.schemaname = 'public' and p.tablename = c.relname
                           and p.cmd = 'ALL') as for_all
                from pg_class c
                join pg_namespace n on n.oid = c.relnamespace
                where n.nspname = 'public' and c.relname = @name
                """;
            command.Parameters.AddWithValue("@name", table);

            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync(), $"the table {table} does not exist");

            Assert.True(reader.GetBoolean(0), $"{table} does not enable row level security");
            Assert.True(reader.GetBoolean(1), $"{table} does not force row level security");
            Assert.Equal(1, (int)reader.GetInt64(2));
            Assert.Equal(1, (int)reader.GetInt64(3));
        }
    }

    [Fact]
    public async Task The_Application_May_Not_Delete_A_Product_Or_A_Variant()
    {
        foreach (var table in new[] { "products", "variants", "variant_costs", "categories", "import_jobs" })
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                TenantDatabase.ExecuteAsync(_fixture, TenancyFixture.TenantA, $"delete from {table}"));

            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        }
    }

    [Fact]
    public async Task The_Application_May_Delete_An_Option_A_Link_And_An_Image()
    {
        foreach (var table in new[] { "product_options", "product_option_values", "variant_option_values", "product_images" })
        {
            // No rows to delete, and that is the point: the grant is there, the statement
            // succeeds, and nothing crosses a tenant to do it.
            await TenantDatabase.ExecuteAsync(_fixture, TenancyFixture.TenantA, $"delete from {table}");
        }
    }

    [Fact]
    public async Task A_Row_Cannot_Point_At_Another_Tenants_Product()
    {
        var globex = AuthTestClient.Create(_factory, TenancyFixture.HostB);
        var login = await globex.LoginAsync(TenancyFixture.GlobexOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var slug = $"xt-{Guid.NewGuid():N}"[..20];
        var created = await globex.PostJsonAsync("/api/products", new
        {
            nameAr = "منتج",
            slug,
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = true } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var foreignProduct = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("id").GetGuid();

        // Acme's context, pointing at Globex's product: the composite key refuses it.
        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                """
                insert into variants (tenant_id, id, product_id, sku, price)
                values (@tenantId, gen_random_uuid(), @productId, @sku, 10)
                """,
                parameters =>
                {
                    parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
                    parameters.AddWithValue("@productId", foreignProduct);
                    parameters.AddWithValue("@sku", "SKU-XT-" + Guid.NewGuid().ToString("N")[..8]);
                }));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }

    [Fact]
    public async Task Another_Tenants_Product_Is_Invisible_Even_By_Id()
    {
        var globex = AuthTestClient.Create(_factory, TenancyFixture.HostB);
        Assert.Equal(
            HttpStatusCode.OK,
            (await globex.LoginAsync(TenancyFixture.GlobexOwnerEmail, TenancyFixture.Password)).StatusCode);

        var slug = $"rl-{Guid.NewGuid():N}"[..20];
        var created = await globex.PostJsonAsync("/api/products", new
        {
            nameAr = "منتج",
            slug,
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = true } },
        });
        var foreignProduct = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("id").GetGuid();

        // Acme's transaction cannot see the row at all.
        var visible = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            "select count(*) from products where id = @id",
            parameters => parameters.AddWithValue("@id", foreignProduct));
        Assert.Equal(0, visible);

        var acme = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await acme.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acme.GetAsync($"/api/products/{foreignProduct}")).StatusCode);
    }
}
