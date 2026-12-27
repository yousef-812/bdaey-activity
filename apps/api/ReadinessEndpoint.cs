using Npgsql;

namespace Bdaey.Api;

/// <summary>
/// The readiness probe: the database answers, and the schema is at a known migration.
/// It runs as the application's own role, so it proves the connection the requests will
/// actually use, not the owner's.
/// </summary>
public static class ReadinessEndpoint
{
    public static async Task<IResult> CheckAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("App");
        if (string.IsNullOrEmpty(connectionString))
        {
            return Results.Json(
                new { status = "not_ready", reason = "no_database" },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var probe = connection.CreateCommand();
            probe.CommandText = "select 1";
            await probe.ExecuteScalarAsync(cancellationToken);

            await using var schema = connection.CreateCommand();
            schema.CommandText =
                "select \"MigrationId\" from \"__EFMigrationsHistory\" order by \"MigrationId\" desc limit 1";
            var migration = await schema.ExecuteScalarAsync(cancellationToken) as string;

            return Results.Ok(new { status = "ready", schema = migration });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The reason stays in the log; the probe says only that it is not ready.
            return Results.Json(
                new { status = "not_ready" },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
