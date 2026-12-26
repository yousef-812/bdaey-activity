using Bdaey.Api.Platform;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// Creates platform administrators the way the CLI command does: one row, a real
/// password hash, no TOTP secret. Tests then drive the real setup flow, so the second
/// factor is exercised through the API rather than seeded around it.
/// </summary>
internal static class PlatformAdminSeeder
{
    public const string Password = "platform test password";

    public static async Task<Guid> CreateAsync(TenancyFixture fixture, string email, string? password = null)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var admin = new PlatformAdmin { Email = normalized, PasswordHash = string.Empty };
        var hash = new PasswordHasher<PlatformAdmin>().HashPassword(admin, password ?? Password);

        await using var connection = new NpgsqlConnection(fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into platform_admins (email, password_hash)
            values (@email, @hash)
            returning id
            """;
        command.Parameters.AddWithValue("@email", normalized);
        command.Parameters.AddWithValue("@hash", hash);

        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>A fresh address, so a test never collides with another.</summary>
    public static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@bdaey.test";

    /// <summary>Reads a column of one administrator, for assertions about stored state.</summary>
    public static async Task<T> ReadAsync<T>(TenancyFixture fixture, Guid adminId, string column)
    {
        await using var connection = new NpgsqlConnection(fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"select {column} from platform_admins where id = @id";
        command.Parameters.AddWithValue("@id", adminId);

        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }
}
