using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TeamsMessageFetcher;
using TeamsMessageFetcher.ViewModels;

namespace DailyOverview.Tests.ViewModels;

public class SettingsVmTests
{
    private readonly IConfigStore _store = Substitute.For<IConfigStore>();
    private readonly AppConfig _config = new();

    private SettingsViewModel Create() => new(_config, _store, NullLogger<SettingsViewModel>.Instance);

    [Fact]
    public void Save_persists_config_and_reports_success()
    {
        var vm = Create();

        vm.Save();

        _store.Received(1).Save(_config);
        Assert.Equal("Settings saved.", vm.Message);
        Assert.False(vm.IsError);
    }

    [Fact]
    public void Save_resets_invalid_retention()
    {
        _config.RetentionDays = 0;

        Create().Save();

        Assert.Equal(30, _config.RetentionDays);
    }

    [Fact]
    public void Save_reports_error_when_store_throws()
    {
        _store.When(s => s.Save(Arg.Any<AppConfig>())).Do(_ => throw new IOException("disk full"));
        var vm = Create();

        vm.Save();

        Assert.Equal("disk full", vm.Message);
        Assert.True(vm.IsError);
    }
}
