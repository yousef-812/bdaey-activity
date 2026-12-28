using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// The deployment files, asserted rather than trusted: the production compose file must
/// keep the owner's credential out of the web process, must require every secret, and
/// must never seed. These are cheap checks for a mistake that no runtime test would catch
/// until a production deploy.
/// </summary>
public sealed class DeploymentFilesTests
{
    [Fact]
    public void The_Web_Service_Has_No_Owner_Credential_And_The_Migrate_Service_Does()
    {
        var compose = ReadRepositoryFile("docker-compose.prod.yml");
        var api = ServiceBlock(compose, "api");
        var migrate = ServiceBlock(compose, "migrate");

        Assert.DoesNotContain("ConnectionStrings__Migrations", api, StringComparison.Ordinal);
        Assert.DoesNotContain("bdaey_owner", api, StringComparison.Ordinal);
        Assert.DoesNotContain("BDAEY_OWNER_PASSWORD", api, StringComparison.Ordinal);

        Assert.Contains("ConnectionStrings__Migrations", migrate, StringComparison.Ordinal);
        Assert.Contains("bdaey_owner", migrate, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Development_Compose_Keeps_The_Owner_Out_Of_The_Api_Too()
    {
        var compose = ReadRepositoryFile("docker-compose.yml");
        var api = ServiceBlock(compose, "api");
        var migrate = ServiceBlock(compose, "migrate");

        Assert.DoesNotContain("ConnectionStrings__Migrations", api, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Migrations", migrate, StringComparison.Ordinal);
        Assert.Contains("service_completed_successfully", api, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_Requires_Every_Secret_And_Never_Seeds()
    {
        var compose = ReadRepositoryFile("docker-compose.prod.yml");

        foreach (var secret in new[]
                 {
                     "POSTGRES_PASSWORD", "BDAEY_OWNER_PASSWORD", "BDAEY_APP_PASSWORD",
                     "BDAEY_PLATFORM_PASSWORD", "BDAEY_CSRF_KEY", "BDAEY_SECRETS_KEY", "BDAEY_PLATFORM_HOST",
                     "BDAEY_BACKUP_PASSWORD",
                 })
        {
            Assert.Contains($"${{{secret}:?", compose, StringComparison.Ordinal);
        }

        Assert.Contains("ASPNETCORE_ENVIRONMENT: Production", compose, StringComparison.Ordinal);
        Assert.Contains("BDAEY_SEED_DEV: \"0\"", compose, StringComparison.Ordinal);

        // Only the proxy publishes a port.
        var api = ServiceBlock(compose, "api");
        Assert.DoesNotContain("ports:", api, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_Purges_Daily_And_Trusts_Only_The_Proxy()
    {
        var compose = ReadRepositoryFile("docker-compose.prod.yml");

        // The purge left the web process and nothing called it: the compose file has to run
        // it, with the owner credential it needs, on its own daily schedule.
        var purge = ServiceBlock(compose, "purge");
        Assert.Contains("purge", purge, StringComparison.Ordinal);
        Assert.Contains("expire-orders", purge, StringComparison.Ordinal);
        Assert.Contains("sleep 3600", purge, StringComparison.Ordinal);
        Assert.Contains("i % 24", purge, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Migrations", purge, StringComparison.Ordinal);
        Assert.Contains("bdaey_owner", purge, StringComparison.Ordinal);

        // Forwarded headers are trusted from one address only, so the proxy has to have a
        // fixed one, and a deployment that leaves the setting empty stops instead of
        // refusing every login behind the proxy.
        Assert.Contains("${BDAEY_KNOWN_PROXIES:?", compose, StringComparison.Ordinal);
        Assert.Contains("subnet: 172.28.0.0/16", compose, StringComparison.Ordinal);
        Assert.Contains("ipv4_address: 172.28.0.10", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Monthly_Invoice_Run_Is_Scheduled_And_Reachable_In_Development()
    {
        // The run is a maintenance command, so the compose file is what schedules it. It is
        // daily and not gated on the first of the month: the command bills the month before
        // the one it is in, so a missed first day costs nothing and a repeat issues nothing.
        var purge = ServiceBlock(ReadRepositoryFile("docker-compose.prod.yml"), "purge");
        Assert.Contains("invoice-run", purge, StringComparison.Ordinal);
        Assert.Contains("i % 24", purge, StringComparison.Ordinal);

        // The development stack can run the same loop, off by default, and holds the owner
        // credential the run needs.
        var jobs = ServiceBlock(ReadRepositoryFile("docker-compose.yml"), "jobs");
        Assert.Contains("invoice-run", jobs, StringComparison.Ordinal);
        Assert.Contains("profiles:", jobs, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Migrations", jobs, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Backup_And_Restore_Scripts_Exist_And_Refuse_Unsafe_Restores()
    {
        var backup = ReadRepositoryFile("scripts/backup.sh");
        var restore = ReadRepositoryFile("scripts/restore.sh");

        Assert.StartsWith("#!/usr/bin/env bash", backup, StringComparison.Ordinal);
        Assert.StartsWith("#!/usr/bin/env bash", restore, StringComparison.Ordinal);

        // A restore that does not check the target would merge two databases.
        Assert.Contains("information_schema.tables", restore, StringComparison.Ordinal);
        Assert.Contains("Refusing to restore", restore, StringComparison.Ordinal);

        // The backup keeps privileges and ownership: without the grants a restored database
        // is unprotected, and a table restored under the wrong owner cannot be altered by
        // the role that owns it.
        Assert.Contains("pg_dump --format=custom --file", backup, StringComparison.Ordinal);
        Assert.DoesNotContain("--no-privileges", backup, StringComparison.Ordinal);
        Assert.DoesNotContain("--no-owner", backup, StringComparison.Ordinal);
        Assert.DoesNotContain("--no-owner", restore, StringComparison.Ordinal);
        Assert.Contains("rolsuper", restore, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Failed_Backup_Never_Prunes_The_Backups_That_Still_Work()
    {
        // The dangerous shape is the old one: five attempts, then delete everything past the
        // retention window, whether or not any of them produced a backup. A wrong password
        // would then empty the backups directory in the keep-days window and the container
        // would still look healthy.
        var backup = ServiceBlock(ReadRepositoryFile("docker-compose.prod.yml"), "backup");

        Assert.Contains("if /scripts/backup.sh /backups; then", backup, StringComparison.Ordinal);
        Assert.Contains("keeping every existing backup", backup, StringComparison.Ordinal);
        Assert.DoesNotContain("for attempt in 1 2 3 4 5", backup, StringComparison.Ordinal);

        // The retention sweep sits inside the success branch, after the script returns 0.
        var successBranch = backup.IndexOf("then find /backups", StringComparison.Ordinal);
        Assert.True(successBranch > 0, "retention has to run inside the successful branch");
    }

    [Fact]
    public void A_Backup_That_Stops_Working_Is_Visible_Rather_Than_Silent()
    {
        // A container that fails every night and a container that works look the same from
        // outside unless something records it. The script writes the record and the compose
        // file makes it the health of the service.
        var script = ReadRepositoryFile("scripts/backup.sh");
        Assert.Contains(".backup-status", script, StringComparison.Ordinal);
        Assert.Contains("consecutive_failures", script, StringComparison.Ordinal);
        Assert.Contains("last_success_epoch", script, StringComparison.Ordinal);

        var backup = ServiceBlock(ReadRepositoryFile("docker-compose.prod.yml"), "backup");
        Assert.Contains("healthcheck:", backup, StringComparison.Ordinal);
        Assert.Contains("/backups/.backup-status", backup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Backup_Is_Checked_Before_It_Counts_And_Restore_Admits_What_It_Skipped()
    {
        var script = ReadRepositoryFile("scripts/backup.sh");

        // A dump is verified by reading it back, not by its size, and an empty storage mount
        // fails the run instead of archiving nothing.
        Assert.Contains("pg_restore --list", script, StringComparison.Ordinal);
        Assert.Contains("does not exist", script, StringComparison.Ordinal);
        Assert.Contains("is empty and is not a mount", script, StringComparison.Ordinal);

        // A restore that leaves the images behind says so, and can restore them when asked.
        var restore = ReadRepositoryFile("scripts/restore.sh");
        Assert.Contains("--images", restore, StringComparison.Ordinal);
        Assert.Contains("were NOT restored", restore, StringComparison.Ordinal);
        Assert.Contains("STORAGE_DIR", restore, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Image_Storage_Survives_A_Deploy_And_The_Edge_Routes_It()
    {
        // The images are files on disk, so they need somewhere that outlives the container.
        // Both compose files mount one named volume, and it is declared at the top level.
        foreach (var file in new[] { "docker-compose.yml", "docker-compose.prod.yml" })
        {
            var compose = ReadRepositoryFile(file).Replace("\r\n", "\n", StringComparison.Ordinal);
            var api = ServiceBlock(compose, "api");

            Assert.Contains("- storage:/var/lib/bdaey/storage", api, StringComparison.Ordinal);
            Assert.Contains("\n  storage:", compose, StringComparison.Ordinal);
        }

        // The directory exists in the image and the app user owns it, so a fresh volume
        // mounted there inherits an owner that can write.
        var dockerfile = ReadRepositoryFile("apps/api/Dockerfile");
        Assert.Contains("ENV Storage__Root=/var/lib/bdaey/storage", dockerfile, StringComparison.Ordinal);
        Assert.Contains("chown -R app:app /var/lib/bdaey/storage", dockerfile, StringComparison.Ordinal);

        // The edge forwards the images to the API. A route for /api/ alone leaves every
        // product image 404 behind TLS.
        var nginx = ReadRepositoryFile("docker/proxy/nginx.conf");
        Assert.Contains("location /images/", nginx, StringComparison.Ordinal);

        // The backup covers them too: a restore without the files is a database full of
        // rows pointing at nothing.
        var backup = ReadRepositoryFile("scripts/backup.sh");
        Assert.Contains("STORAGE_VOLUME", backup, StringComparison.Ordinal);
        Assert.Contains("tar -czf", backup, StringComparison.Ordinal);
    }

    /// <summary>
    /// One service's block from a compose file: from its name to the next line that starts
    /// a new service. Enough for these assertions, and no YAML parser in the test project.
    /// </summary>
    private static string ServiceBlock(string compose, string service)
    {
        var lines = compose.Split('\n');
        var start = Array.FindIndex(lines, line => line.TrimEnd() == $"  {service}:");
        Assert.True(start >= 0, $"service '{service}' is not in the compose file");

        var end = lines.Length;
        for (var index = start + 1; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Length > 2 && line[0] == ' ' && line[1] == ' ' && line[2] != ' ' && line.TrimEnd().EndsWith(':'))
            {
                end = index;
                break;
            }
        }

        return string.Join('\n', lines[start..end]);
    }

    /// <summary>Reads a file from the repository root, found by walking up from the tests.</summary>
    private static string ReadRepositoryFile(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Bdaey.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var path = Path.Combine(directory!.FullName, relativePath);
        Assert.True(File.Exists(path), $"{relativePath} is missing from the repository");
        return File.ReadAllText(path);
    }
}
