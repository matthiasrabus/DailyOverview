namespace TeamsMessageFetcher;

/// <summary>Persists and loads <see cref="AppConfig"/>.</summary>
public interface IConfigStore
{
    AppConfig Load();
    void Save(AppConfig config);
}
