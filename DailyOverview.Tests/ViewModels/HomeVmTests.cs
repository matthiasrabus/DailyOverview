using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Services;
using TeamsMessageFetcher.ViewModels;

namespace DailyOverview.Tests.ViewModels;

public class HomeVmTests
{
    private static readonly UserContext User = new("me@x.test", "uid");

    private readonly IDailyActivityService _service = Substitute.For<IDailyActivityService>();
    private readonly AppConfig _config = new();

    private HomeViewModel Create()
    {
        _service.AuthenticateAsync(Arg.Any<CancellationToken>()).Returns(User);
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<TeamMessage> { new() { Id = "m" } });
        _service.FetchEventsAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<CalendarEvent>());
        _service.FetchEmailsAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<MailMessage>());
        _service.FetchCommitsAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<DevOpsCommit>());
        _service.FetchWorkItemsAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<DevOpsWorkItem>());
        _service.FetchTodoTasksAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<TodoTask>());
        return new HomeViewModel(_service, _config, NullLogger<HomeViewModel>.Instance);
    }

    [Fact]
    public async Task Fetch_populates_all_enabled_sections()
    {
        var vm = Create();

        await vm.FetchAsync();

        Assert.True(vm.HasFetched);
        Assert.False(vm.IsFetching);
        Assert.Equal("m", Assert.Single(vm.Messages.Items!).Id);
        Assert.NotNull(vm.Events.Items);
        Assert.NotNull(vm.Todo.Items);
        Assert.False(vm.Messages.IsLoading);
        Assert.Null(vm.AuthError);
    }

    [Fact]
    public async Task Disabled_sections_are_not_fetched()
    {
        var vm = Create();
        _config.EnableCommits = false;

        await vm.FetchAsync();

        await _service.DidNotReceiveWithAnyArgs().FetchCommitsAsync(default!, default, default, default, default);
        Assert.Null(vm.Commits.Items);
        Assert.False(vm.Commits.IsLoading);
    }

    [Fact]
    public async Task Section_failure_is_isolated()
    {
        var vm = Create();
        _service.FetchEmailsAsync(default!, default, default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));

        await vm.FetchAsync();

        Assert.Equal("boom", vm.Emails.Error);
        Assert.NotNull(vm.Messages.Items);
        Assert.Null(vm.AuthError);
    }

    [Fact]
    public async Task Authentication_failure_sets_AuthError()
    {
        var vm = Create();
        _service.AuthenticateAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("no login"));

        await vm.FetchAsync();

        Assert.Equal("no login", vm.AuthError);
        Assert.False(vm.Messages.IsLoading);
        Assert.False(vm.IsFetching);
    }

    [Fact]
    public async Task Cancellation_resets_to_start()
    {
        var vm = Create();
        _service.AuthenticateAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException());

        await vm.FetchAsync();

        Assert.False(vm.HasFetched);
        Assert.Null(vm.FetchedDate);
    }

    [Fact]
    public async Task Changed_event_is_raised()
    {
        var vm = Create();
        var count = 0;
        vm.Changed += () => Interlocked.Increment(ref count);

        await vm.FetchAsync();

        Assert.True(count > 0);
    }

    [Fact]
    public void CanForceRefresh_only_for_past_dates()
    {
        var vm = Create();

        vm.SelectedDate = DateTime.Today;
        Assert.False(vm.CanForceRefresh);

        vm.SelectedDate = DateTime.Today.AddDays(-1);
        Assert.True(vm.CanForceRefresh);
    }
}
