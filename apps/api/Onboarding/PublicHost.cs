using Npgsql;

namespace Bdaey.Api.Onboarding;

/// <summary>
/// Answers one question about the host a public request arrived on: is this a shop?
///
/// The public signup routes belong to the platform's front door. A shop's host resolves to a
/// tenant, and a shop's session lives there, so a coupon must never be checked or spent from
/// it: this is what keeps a storefront from becoming a second, unaudited way into the coupon
/// table. The lookup runs on the application connection, which holds SELECT on domains for
/// exactly this kind of host question.
/// </summary>
public sealed class PublicHost
{
    private readonly IConfiguration _configuration;

    public PublicHost(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public async Task<bool> IsShopAsync(string host, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var connectionString = _configuration.GetConnectionString("App");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'App' is not configured.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "select 1 from domains where host = @host";
        command.Parameters.AddWithValue("@host", host.Trim().ToLowerInvariant());

        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }
}
