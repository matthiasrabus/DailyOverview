using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace TeamsMessageFetcher;

/// <summary>Stores secrets in the SQLite database, encrypted with ASP.NET Core Data Protection.</summary>
public class SqliteSecretStore : ISecretStore
{
    private const string Purpose = "DailyOverview.Secrets.v1";

    private readonly string _connectionString;
    private readonly IDataProtector _protector;

    public SqliteSecretStore(string databasePath, IDataProtectionProvider provider)
    {
        _connectionString = $"Data Source={databasePath};Pooling=False";
        _protector = provider.CreateProtector(Purpose);
        EnsureTable();
    }

    /// <summary>Creates a store whose encryption keys live in <paramref name="keyDirectory"/> (DPAPI-protected on Windows).</summary>
    public static SqliteSecretStore Create(string databasePath, string keyDirectory)
    {
        Directory.CreateDirectory(keyDirectory);
        var provider = DataProtectionProvider.Create(new DirectoryInfo(keyDirectory), builder =>
        {
            builder.SetApplicationName("DailyOverview");
            if (OperatingSystem.IsWindows())
                builder.ProtectKeysWithDpapi();
        });
        return new SqliteSecretStore(databasePath, provider);
    }

    public string? Get(string key)
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT EncryptedValue FROM Secrets WHERE Key = $key";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() is string encrypted ? _protector.Unprotect(encrypted) : null;
    }

    public void Set(string key, string? value)
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        if (string.IsNullOrEmpty(value))
        {
            cmd.CommandText = "DELETE FROM Secrets WHERE Key = $key";
        }
        else
        {
            cmd.CommandText = "INSERT INTO Secrets (Key, EncryptedValue) VALUES ($key, $value) " +
                              "ON CONFLICT(Key) DO UPDATE SET EncryptedValue = excluded.EncryptedValue";
            cmd.Parameters.AddWithValue("$value", _protector.Protect(value));
        }
        cmd.Parameters.AddWithValue("$key", key);
        cmd.ExecuteNonQuery();
    }

    private void EnsureTable()
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS Secrets (Key TEXT NOT NULL PRIMARY KEY, EncryptedValue TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
