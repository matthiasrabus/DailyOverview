namespace TeamsMessageFetcher;

/// <summary>Stores secrets (e.g. tokens) encrypted at rest.</summary>
public interface ISecretStore
{
    string? Get(string key);
    void Set(string key, string? value);
}
