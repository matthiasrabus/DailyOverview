using Microsoft.Extensions.Logging;

namespace TeamsMessageFetcher.ViewModels;

public class SettingsViewModel
{
    private readonly IConfigStore _store;
    private readonly ILogger<SettingsViewModel> _logger;

    public SettingsViewModel(AppConfig config, IConfigStore store, ILogger<SettingsViewModel> logger)
    {
        Config  = config;
        _store  = store;
        _logger = logger;
    }

    public AppConfig Config  { get; }
    public string?   Message { get; private set; }
    public bool      IsError { get; private set; }

    public void Save()
    {
        try
        {
            if (Config.RetentionDays < 1) Config.RetentionDays = 30;
            _store.Save(Config);
            Message = "Settings saved.";
            IsError = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Saving settings failed");
            Message = ex.Message;
            IsError = true;
        }
    }
}
