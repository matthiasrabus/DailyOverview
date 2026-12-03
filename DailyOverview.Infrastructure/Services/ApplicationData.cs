using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TeamsMessageFetcher;

/// <summary>Initializes the shared data directory and imports the previous installation once.</summary>
public static class ApplicationData
{
    public static (string DataDirectory, SqliteConfigStore Store, AppConfig Config) Open(
        string? configuredDirectory, string baseDirectory, Func<string, string?>? prompt = null, string? defaultDirectory = null)
    {
        var dataDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredDirectory)
            ? defaultDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyOverview")
            : configuredDirectory);
        Directory.CreateDirectory(dataDirectory);
        using var migrationLock = AcquireLock(Path.Combine(dataDirectory, ".migration.lock"));

        var dbPath = Path.Combine(dataDirectory, "dailyoverview.db");
        var legacyDirectory = !HasStoredSettings(dbPath) && string.IsNullOrWhiteSpace(configuredDirectory) && !ContainsLegacySettings(Path.Combine(dataDirectory, "appsettings.json"))
            ? FindLegacyDirectory(baseDirectory)
            : dataDirectory;
        var legacyDb = Path.Combine(legacyDirectory, "dailyoverview.db");
        var differentDirectories = !SamePath(dataDirectory, legacyDirectory);
        var destinationExisted = File.Exists(dbPath);
        if (differentDirectories && File.Exists(legacyDb) && !destinationExisted)
        {
            CopyKeys(Path.Combine(legacyDirectory, "keys"), Path.Combine(dataDirectory, "keys"));
            CopyDatabase(legacyDb, dbPath);
            Console.Error.WriteLine($"Migrated database from '{legacyDb}' to '{dbPath}'.");
        }

        var secrets = SqliteSecretStore.Create(dbPath, Path.Combine(dataDirectory, "keys"));
        var store = new SqliteConfigStore(dbPath, secrets, prompt);
        var legacySettings = Path.Combine(legacyDirectory, "appsettings.json");
        if (!store.HasSettings() && differentDirectories && destinationExisted && File.Exists(legacyDb))
            Console.Error.WriteLine($"Existing database '{dbPath}' was not overwritten; legacy cache remains in '{legacyDb}'.");
        if (!store.HasSettings() && ContainsLegacySettings(legacySettings))
        {
            string? LegacyPrompt(string label)
            {
                var variable = label.Contains("Tenant", StringComparison.Ordinal) ? "TEAMS_TENANT_ID" : "TEAMS_CLIENT_ID";
                return Environment.GetEnvironmentVariable(variable) ?? (prompt is null ? ReadPrompt(label) : prompt(label));
            }
            var legacyStore = new JsonConfigStore(legacySettings, LegacyPrompt, useEnvironmentVariables: false);
            var config = legacyStore.Load();
            var existingPat = secrets.Get("DevOpsPat");
            if (existingPat is null && !SamePath(dataDirectory, legacyDirectory) && File.Exists(legacyDb))
            {
                var oldSecrets = SqliteSecretStore.Create(legacyDb, Path.Combine(legacyDirectory, "keys"));
                existingPat = oldSecrets.Get("DevOpsPat");
            }
            config.DevOpsPat = existingPat ?? config.DevOpsPat;
            store.Save(config);
            legacyStore.RemovePlaintextPat();
            Console.Error.WriteLine($"Migrated settings from '{legacySettings}' to '{dbPath}'.");
        }

        var loaded = store.Load();
        if (!store.HasSettings()) store.Save(loaded);
        return (dataDirectory, store, loaded);
    }

    private static string? ReadPrompt(string label)
    {
        Console.Write(label);
        return Console.ReadLine();
    }

    private static FileStream AcquireLock(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(100); }
        }
    }

    private static string FindLegacyDirectory(string baseDirectory)
    {
        var basePath = Path.GetFullPath(baseDirectory);
        var framework = new DirectoryInfo(basePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var configuration = framework.Parent;
        for (var directory = framework; directory is not null; directory = directory.Parent)
        {
            var project = Path.Combine(directory.FullName, "TeamsMessageFetcher", "TeamsMessageFetcher.csproj");
            if (File.Exists(project) && configuration is not null)
            {
                var webOutput = Path.Combine(directory.FullName, "TeamsMessageFetcher", "bin", configuration.Name, framework.Name);
                if (ContainsLegacySettings(Path.Combine(webOutput, "appsettings.json")) || File.Exists(Path.Combine(webOutput, "dailyoverview.db")))
                    return webOutput;
                break;
            }
        }
        return basePath;
    }

    private static bool HasStoredSettings(string path)
    {
        if (!File.Exists(path)) return false;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'AppSettings')";
        if (Convert.ToInt64(command.ExecuteScalar()) == 0) return false;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM AppSettings WHERE Id = 1)";
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    private static bool ContainsLegacySettings(string path)
    {
        if (!File.Exists(path)) return false;
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.ValueKind == JsonValueKind.Object &&
            (document.RootElement.TryGetProperty("TenantId", out _) || document.RootElement.TryGetProperty("ClientId", out _) ||
             document.RootElement.TryGetProperty("DevOpsOrganization", out _) || document.RootElement.TryGetProperty("DevOpsPat", out _));
    }

    private static void CopyDatabase(string sourcePath, string destinationPath)
    {
        var temporaryPath = destinationPath + ".migration-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporaryPath, Pooling = false }.ToString()))
            {
                source.Open();
                destination.Open();
                source.BackupDatabase(destination);
            }
            File.Move(temporaryPath, destinationPath);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static void CopyKeys(string sourceDirectory, string destinationDirectory)
    {
        if (!Directory.Exists(sourceDirectory)) return;
        Directory.CreateDirectory(destinationDirectory);
        foreach (var source in Directory.EnumerateFiles(sourceDirectory))
        {
            var destination = Path.Combine(destinationDirectory, Path.GetFileName(source));
            if (!File.Exists(destination)) File.Copy(source, destination);
            else if (!File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(destination)))
                throw new IOException($"Cannot migrate conflicting Data Protection key: {destination}");
        }
    }

    private static bool SamePath(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
