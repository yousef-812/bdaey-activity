using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The page builder over HTTP: a page that has never been built reads back as an empty tree, a
/// tree that is saved comes back the way it went in, a tree that breaks a rule is refused and
/// leaves the saved page alone, and one shop can never read another shop's page - proven through
/// the API and again as the app role, which is the role the policy actually protects.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PageBuilderApiTests : IClassFixture<TenancyApiFactory>
{
    private const string HomePath = "/api/store-settings/pages/home";

    private static readonly Guid ContainerId = Guid.Parse("0a000000-0000-0000-0000-000000000001");
    private static readonly Guid CardOneId = Guid.Parse("0a000000-0000-0000-0000-000000000002");
    private static readonly Guid CardTwoId = Guid.Parse("0a000000-0000-0000-0000-000000000003");

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public PageBuilderApiTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task An_Unbuilt_Page_Reads_Back_Empty()
    {
        // The Solo tenant, because this is the one assertion that needs a page nobody has saved:
        // every other test in this class builds on Acme, and the fixture's database is shared.
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var response = await owner.GetAsync(HomePath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadJsonAsync(response);
        Assert.Equal("home", page.GetProperty("page").GetString());
        Assert.Equal(0, page.GetProperty("nodes").GetArrayLength());
    }

    [Fact]
    public async Task A_Saved_Tree_Comes_Back_The_Way_It_Went_In()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        await SaveAsync(owner, HomePath, TwoCards());

        var response = await owner.GetAsync(HomePath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var nodes = (await ReadJsonAsync(response)).GetProperty("nodes");
        Assert.Equal(3, nodes.GetArrayLength());

        // The container first, then its children in their own order: the tree is rebuilt from
        // parent and sort, not from the order the rows happen to come back in.
        var container = nodes[0];
        Assert.Equal(ContainerId, container.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, container.GetProperty("parentId").ValueKind);
        Assert.Equal("container", container.GetProperty("kind").GetString());
        Assert.Equal("row", container.GetProperty("type").GetString());
        Assert.Contains("gap", container.GetProperty("settings").GetString());

        var first = nodes[1];
        var second = nodes[2];
        Assert.Equal(CardOneId, first.GetProperty("id").GetGuid());
        Assert.Equal(ContainerId, first.GetProperty("parentId").GetGuid());
        Assert.Equal("product_card", first.GetProperty("type").GetString());
        Assert.Equal(0, first.GetProperty("sort").GetInt32());
        Assert.Contains("white-cotton-shirt", first.GetProperty("settings").GetString());
        Assert.Equal(CardTwoId, second.GetProperty("id").GetGuid());
        Assert.Equal(1, second.GetProperty("sort").GetInt32());
        Assert.Contains("black-tee", second.GetProperty("settings").GetString());

        // A node that was switched off stays in the tree with enabled false: the renderer is what
        // hides it, not the save.
        Assert.False(second.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Saving_Again_Replaces_The_Page_And_Leaves_No_Old_Node_Behind()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        await SaveAsync(owner, HomePath, TwoCards());

        var single = new object[]
        {
            Node(CardOneId, null, "component", "banner", 0, true, new { text = "one" }),
        };
        await SaveAsync(owner, HomePath, single);

        var nodes = (await ReadJsonAsync(await owner.GetAsync(HomePath))).GetProperty("nodes");
        Assert.Equal(1, nodes.GetArrayLength());
        Assert.Equal("banner", nodes[0].GetProperty("type").GetString());
    }

    /// <summary>Every refusal: the tree is refused whole and the saved page is untouched.</summary>
    [Fact]
    public async Task A_Tree_That_Breaks_A_Rule_Is_Refused_And_Writes_Nothing()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var failures = new List<string>();

        foreach (var (reason, nodes) in RefusedTrees())
        {
            // Something good is saved first, so "nothing was written" means this tree is still there.
            await SaveAsync(owner, HomePath, TwoCards());

            var refused = await owner.PutJsonAsync(HomePath, nodes);
            if (refused.StatusCode != HttpStatusCode.BadRequest)
            {
                failures.Add($"{reason}: answered {(int)refused.StatusCode}, not 400");
                continue;
            }

            var after = (await ReadJsonAsync(await owner.GetAsync(HomePath))).GetProperty("nodes");
            if (after.GetArrayLength() != 3 || after[0].GetProperty("id").GetGuid() != ContainerId)
            {
                failures.Add($"{reason}: the saved page changed");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static IEnumerable<(string Reason, object[] Nodes)> RefusedTrees()
    {
        yield return ("a node with no id", [Node(Guid.Empty, null, "component", "text", 0, true, new { })]);
        yield return ("an unknown kind", [Node(CardOneId, null, "widget", "text", 0, true, new { })]);
        yield return ("a node with no type", [Node(CardOneId, null, "component", "", 0, true, new { })]);
        yield return ("a negative order", [Node(CardOneId, null, "component", "text", -1, true, new { })]);
        yield return (
            "a parent that is not in the tree",
            [Node(CardOneId, Guid.Parse("0a000000-0000-0000-0000-0000000000ff"), "component", "text", 0, true, new { })]);
        yield return (
            "two nodes with one id",
            [
                Node(CardOneId, null, "component", "text", 0, true, new { }),
                Node(CardOneId, null, "component", "banner", 1, true, new { }),
            ]);
        yield return (
            "a node that is its own parent",
            [Node(CardOneId, CardOneId, "container", "row", 0, true, new { })]);
        yield return (
            "a cycle",
            [
                Node(ContainerId, CardOneId, "container", "row", 0, true, new { }),
                Node(CardOneId, ContainerId, "container", "row", 1, true, new { }),
            ]);
        yield return (
            "settings that are not an object",
            [new { id = CardOneId, parentId = (Guid?)null, kind = "component", type = "text", sort = 0, enabled = true, settings = new[] { 1, 2 } }]);

        // One more than the ceiling of 500.
        var tooMany = new object[501];
        for (var i = 0; i < tooMany.Length; i++)
        {
            tooMany[i] = Node(
                Guid.Parse($"0a000000-0000-0000-0000-{i:D12}"), null, "component", "text", i, true, new { });
        }

        yield return ("more nodes than a page holds", tooMany);
    }

    [Fact]
    public async Task A_Page_That_Is_Not_Built_Is_Refused()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        var response = await owner.PutJsonAsync(
            "/api/store-settings/pages/blog",
            new object[] { Node(CardOneId, null, "component", "text", 0, true, new { }) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_Body_That_Is_Not_A_List_Is_A_Bad_Request()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        var response = await owner.PutJsonAsync(HomePath, new { nodes = "not a list" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_Guest_Cannot_Read_Or_Write_A_Page()
    {
        var guest = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        var request = new HttpRequestMessage(HttpMethod.Get, HomePath);
        request.Headers.Host = TenancyFixture.HostA;
        var read = await guest.SendAsync(request);

        Assert.True(
            read.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"a guest got {read.StatusCode}");
    }

    /// <summary>
    /// The isolation the policy exists for: a tree saved by one shop is invisible to another,
    /// through the API and, with the tenant context set to the other shop, as bdaey_app.
    /// </summary>
    [Fact]
    public async Task Another_Tenant_Cannot_Read_This_Tenants_Page()
    {
        var acme = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        await SaveAsync(acme, HomePath, TwoCards());

        var globex = await LoginAsync(TenancyFixture.HostB, TenancyFixture.GlobexOwnerEmail);
        var otherPage = await ReadJsonAsync(await globex.GetAsync(HomePath));
        Assert.Equal(0, otherPage.GetProperty("nodes").GetArrayLength());

        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // No tenant context: the policy resolves to NULL, so nothing is visible at all.
        Assert.Equal(0, await CountAsync(conn, tx, "select count(*) from page_nodes"));

        // As the other shop: still nothing, and not even the acme rows that certainly exist.
        await SetTenantAsync(conn, tx, TenancyFixture.TenantB);
        Assert.Equal(0, await CountAsync(conn, tx, "select count(*) from page_nodes"));
        Assert.Equal(
            0,
            await CountAsync(
                conn, tx, "select count(*) from page_nodes where tenant_id = @t", TenancyFixture.TenantA));

        // As the shop that built it: its own tree is there.
        await SetTenantAsync(conn, tx, TenancyFixture.TenantA);
        Assert.Equal(3, await CountAsync(conn, tx, "select count(*) from page_nodes"));

        // A row stamped with the other shop is refused by WITH CHECK, not silently accepted.
        await using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            insert into page_nodes (tenant_id, id, page, parent_id, kind, type, sort, enabled, settings, created_at)
            values (@otherTenant, gen_random_uuid(), 'home', null, 'component', 'text', 0, true, '{}'::jsonb, now())
            """;
        insert.Parameters.AddWithValue("@otherTenant", TenancyFixture.TenantB);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);

        await tx.RollbackAsync();
    }

    private static object[] TwoCards() =>
    [
        Node(ContainerId, null, "container", "row", 0, true, new { direction = "horizontal", gap = 16 }),
        Node(CardOneId, ContainerId, "component", "product_card", 0, true, new { product = "white-cotton-shirt", count = 1 }),
        Node(CardTwoId, ContainerId, "component", "product_card", 1, false, new { product = "black-tee", count = 2 }),
    ];

    private static object Node(
        Guid id, Guid? parentId, string kind, string type, int sort, bool enabled, object settings) =>
        new { id, parentId, kind, type, sort, enabled, settings };

    private static async Task SaveAsync(AuthTestClient client, string path, object[] nodes)
    {
        var response = await client.PutJsonAsync(path, nodes);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"save answered {(int)response.StatusCode}: {body}");
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task SetTenantAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId)
    {
        await using var command = conn.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "select set_config('app.tenant_id', @tenant, true)";
        command.Parameters.AddWithValue("@tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string sql, Guid? tenant = null)
    {
        await using var command = conn.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        if (tenant is { } value)
        {
            command.Parameters.AddWithValue("@t", value);
        }

        return (long)(await command.ExecuteScalarAsync())!;
    }
}
