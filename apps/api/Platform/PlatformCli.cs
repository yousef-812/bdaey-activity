using Bdaey.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Bdaey.Api.Platform;

/// <summary>
/// The maintenance commands the platform needs, run by the operator on the server:
///
///   dotnet Bdaey.Api.dll platform create-admin --email you@bdaey.com
///
/// The password is read from stdin, never from an argument: an argument ends up in the
/// shell history and in the process list. There is deliberately no way to create the
/// first administrator over HTTP and no seed: the only account that can create another
/// is one that already exists, and the first one is created here.
/// </summary>
public static class PlatformCli
{
    /// <summary>
    /// The floor for this one account. Every password in the product goes through
    /// <see cref="PasswordPolicy"/>; a platform administrator's own password is held to a
    /// higher minimum than a shop's, because this account can create other administrators.
    /// </summary>
    private const int MinPasswordLength = 12;

    /// <summary>
    /// Runs a maintenance command when the arguments ask for one, and returns its exit
    /// code. Null means "no command": the caller starts the web host.
    /// </summary>
    public static async Task<int?> TryRunAsync(
        string[] args,
        IConfiguration configuration,
        TextReader input,
        TextWriter output)
    {
        if (args.Length < 2 || !string.Equals(args[0], "platform", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(args[1], "create-admin", StringComparison.OrdinalIgnoreCase))
        {
            return await CreateAdminAsync(args, configuration, input, output);
        }

        await output.WriteLineAsync($"Unknown platform command '{args[1]}'. Known: create-admin.");
        return 2;
    }

    private static async Task<int> CreateAdminAsync(
        string[] args,
        IConfiguration configuration,
        TextReader input,
        TextWriter output)
    {
        var email = ReadOption(args, "--email")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || !email.Contains('@', StringComparison.Ordinal) || email.Contains(' '))
        {
            await output.WriteLineAsync("A valid --email is required.");
            return 2;
        }

        var connectionString = configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            await output.WriteLineAsync("Connection string 'Platform' is not configured.");
            return 2;
        }

        await output.WriteLineAsync($"Password for {email} (read from stdin):");
        var password = await input.ReadLineAsync();
        // The same policy every other password in the product is checked against, so the
        // rule cannot drift between the CLI and the API, plus this account's own floor.
        if (PasswordPolicy.Check(password, email) is { } refusal)
        {
            await output.WriteLineAsync($"That password is refused: {refusal}.");
            return 2;
        }

        if (password!.Length < MinPasswordLength)
        {
            await output.WriteLineAsync(
                $"A platform password must be at least {MinPasswordLength} characters.");
            return 2;
        }

        var hasher = new PasswordHasher<PlatformAdmin>();
        var admin = new PlatformAdmin { Email = email, PasswordHash = string.Empty };
        var hash = hasher.HashPassword(admin, password);

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            await using var command = connection.CreateCommand();
            command.CommandText = """
                insert into platform_admins (email, password_hash)
                values (@email, @hash)
                returning id
                """;
            command.Parameters.AddWithValue("@email", email);
            command.Parameters.AddWithValue("@hash", hash);

            var id = (Guid)(await command.ExecuteScalarAsync())!;
            await output.WriteLineAsync($"Created platform administrator {id}.");
            return 0;
        }
        catch (PostgresException exception) when (exception.SqlState == "23505")
        {
            await output.WriteLineAsync($"A platform administrator with {email} already exists.");
            return 1;
        }
        catch (Exception exception)
        {
            await output.WriteLineAsync($"Could not create the administrator: {exception.Message}");
            return 1;
        }
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}
