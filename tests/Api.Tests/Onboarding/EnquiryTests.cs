using System.Net;
using Bdaey.Api.Onboarding;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Onboarding;

/// <summary>
/// The signup form, end to end through the public route: an enquiry stored once, a coupon spent
/// in the same transaction that stores it, and the two fields a person can get wrong refused
/// with a sentence that says which one.
///
/// Nothing here creates a shop: the point of an enquiry is that the owner calls the person back
/// first, so the tests also assert that no tenant appeared.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class EnquiryTests : IClassFixture<TenancyApiFactory>
{
    /// <summary>The marketing site's host: not a shop, not the platform.</summary>
    private const string PublicHost = "bdaey.test";

    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public EnquiryTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Valid_Submission_Is_Stored_Once_And_Opens_No_Shop()
    {
        var phone = UniquePhone();
        var visitor = AuthTestClient.Create(_factory, PublicHost);

        var response = await visitor.PostJsonAsync(EnquiryEndpoints.PublicPath, new
        {
            shopName = "Nour",
            ownerName = "Nour Hassan",
            phone,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await PlatformTestClient.BodyAsync(response);
        Assert.NotEqual(Guid.Empty, body.GetProperty("id").GetGuid());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("discountPercent").ValueKind);

        Assert.Equal(1, await CountForPhoneAsync(phone));
        Assert.Equal(0, await TenantsNamedAsync("Nour"));
    }

    [Fact]
    public async Task A_Coupon_Is_Applied_And_Counted_Only_On_A_Successful_Submission()
    {
        var code = await SeedCouponAsync(percent: 25, maxUses: 5);
        var phone = UniquePhone();
        var visitor = AuthTestClient.Create(_factory, PublicHost);

        // The phone number is wrong, so nothing is stored - and the coupon must not be spent.
        var refused = await visitor.PostJsonAsync(EnquiryEndpoints.PublicPath, new
        {
            shopName = "Nour",
            ownerName = "Nour Hassan",
            phone = "12ab",
            couponCode = code,
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(0, await CouponUsesAsync(code));
        Assert.Equal(0, await CountForPhoneAsync("12ab"));

        // The same person, with a number that works.
        var accepted = await visitor.PostJsonAsync(EnquiryEndpoints.PublicPath, new
        {
            shopName = "Nour",
            ownerName = "Nour Hassan",
            phone,
            couponCode = code,
        });

        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var body = await PlatformTestClient.BodyAsync(accepted);
        Assert.Equal(25, body.GetProperty("discountPercent").GetInt32());

        Assert.Equal(1, await CouponUsesAsync(code));
        Assert.Equal(1, await CountForPhoneAsync(phone));

        // The percentage is copied onto the enquiry: what was promised does not move when the
        // coupon is used up later.
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select coupon_code, discount_percent from enquiries where phone = @phone";
        command.Parameters.AddWithValue("@phone", phone);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(code, reader.GetString(0));
        Assert.Equal(25, reader.GetInt32(1));
    }

    [Fact]
    public async Task A_Bad_Phone_Or_An_Empty_Shop_Name_Is_Refused_With_A_Reason()
    {
        var visitor = AuthTestClient.Create(_factory, PublicHost);
        var phone = UniquePhone();

        var noName = await visitor.PostJsonAsync(EnquiryEndpoints.PublicPath, new
        {
            shopName = "   ",
            ownerName = "Nour Hassan",
            phone,
        });
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(
            EnquiryRules.ShopNameMessage,
            (await PlatformTestClient.BodyAsync(noName)).GetProperty("error").GetString());

        var badPhone = await visitor.PostJsonAsync(EnquiryEndpoints.PublicPath, new
        {
            shopName = "Nour",
            ownerName = "Nour Hassan",
            phone = "12345",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badPhone.StatusCode);
        Assert.Equal(
            EnquiryRules.PhoneMessage,
            (await PlatformTestClient.BodyAsync(badPhone)).GetProperty("error").GetString());

        Assert.Equal(0, await CountForPhoneAsync(phone));
        Assert.Equal(0, await CountForPhoneAsync("12345"));
    }

    [Fact]
    public async Task The_Signup_Form_Does_Not_Exist_On_A_Shops_Host()
    {
        var shop = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await shop.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var response = await shop.PostJsonAsync(EnquiryEndpoints.PublicPath, new
        {
            shopName = "Nour",
            ownerName = "Nour Hassan",
            phone = UniquePhone(),
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string UniquePhone() => $"010{Random.Shared.Next(10000000, 99999999)}";

    private async Task<string> SeedCouponAsync(int percent, int maxUses)
    {
        var code = $"E{Guid.NewGuid():N}"[..10].ToUpperInvariant();

        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into coupons (code, discount_percent, max_uses, expires_on)
            values (@code, @percent, @maxUses, @expiresOn)
            """;
        command.Parameters.AddWithValue("@code", code);
        command.Parameters.AddWithValue("@percent", percent);
        command.Parameters.AddWithValue("@maxUses", maxUses);
        command.Parameters.AddWithValue("@expiresOn", DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30));
        await command.ExecuteNonQueryAsync();

        return code;
    }

    private async Task<int> CountForPhoneAsync(string phone)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*)::int from enquiries where phone = @phone";
        command.Parameters.AddWithValue("@phone", phone);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task<int> CouponUsesAsync(string code)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select used_count from coupons where code = @code";
        command.Parameters.AddWithValue("@code", code);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task<int> TenantsNamedAsync(string name)
    {
        await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*)::int from tenants where name = @name";
        command.Parameters.AddWithValue("@name", name);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
