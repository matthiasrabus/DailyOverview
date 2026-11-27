using System.Text.Json;
using NSubstitute;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Services;
using DailyOverview.McpServer;

namespace DailyOverview.Tests.Mcp;

public class DailyOverviewToolsTests
{
    [Fact]
    public async Task GetDailyOverview_returns_enabled_sections_for_requested_date()
    {
        var service = Substitute.For<IDailyActivityService>();
        var user = new UserContext("user@example.test", "user-id");
        var date = new DateOnly(2026, 11, 27);
        service.AuthenticateAsync(Arg.Any<CancellationToken>()).Returns(user);
        service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<TeamMessage> { new() { Id = "message-1" } });

        var config = new AppConfig
        {
            EnableMessages = true,
            EnableEvents = false,
            EnableEmails = false,
            EnableCommits = false,
            EnableWorkItems = false,
            EnableTodo = false
        };
        var tools = new DailyOverviewTools(service, config);

        var result = await tools.GetDailyOverview("2026-11-27");
        using var document = JsonDocument.Parse(result);

        Assert.Equal(date.ToString("yyyy-MM-dd"), document.RootElement.GetProperty("date").GetString());
        Assert.Equal("user@example.test", document.RootElement.GetProperty("user").GetString());
        Assert.Equal("message-1", document.RootElement.GetProperty("sections").GetProperty("messages")[0].GetProperty("id").GetString());
        Assert.False(document.RootElement.GetProperty("sections").TryGetProperty("events", out _));
    }

    [Fact]
    public async Task Preview_mode_reduces_payload_and_full_mode_preserves_message_bodies()
    {
        var service = Substitute.For<IDailyActivityService>();
        service.AuthenticateAsync(Arg.Any<CancellationToken>()).Returns(new UserContext("user@example.test", "id"));
        var messages = Enumerable.Range(0, 100).Select(i => new TeamMessage
        {
            Id = i.ToString(), Source = "chat", SenderName = "Alice", BodyPreview = "Preview",
            FullBody = new string('x', 4000), WebLink = "https://example.test/message"
        }).ToList();
        service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(messages);
        var config = new AppConfig { EnableEvents = false, EnableEmails = false, EnableCommits = false, EnableWorkItems = false, EnableTodo = false };
        var tools = new DailyOverviewTools(service, config);

        var compact = await tools.GetDailyOverview("2025-01-02");
        var full = await tools.GetDailyOverview("2025-01-02", includeFullMessageBodies: true);
        using var compactJson = JsonDocument.Parse(compact);
        using var fullJson = JsonDocument.Parse(full);
        var compactMessages = compactJson.RootElement.GetProperty("sections").GetProperty("messages");
        var fullMessages = fullJson.RootElement.GetProperty("sections").GetProperty("messages");

        Assert.Equal("preview", compactJson.RootElement.GetProperty("messageBodyMode").GetString());
        Assert.Equal("full", fullJson.RootElement.GetProperty("messageBodyMode").GetString());
        Assert.Equal(100, compactMessages.GetArrayLength());
        Assert.Equal(100, fullMessages.GetArrayLength());
        Assert.Equal("Preview", compactMessages[0].GetProperty("bodyPreview").GetString());
        Assert.Equal("chat", compactMessages[0].GetProperty("source").GetString());
        Assert.Equal("https://example.test/message", compactMessages[0].GetProperty("webLink").GetString());
        Assert.False(compactMessages[0].TryGetProperty("fullBody", out _));
        Assert.Equal(messages[0].FullBody, fullMessages[0].GetProperty("fullBody").GetString());
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(compact) < System.Text.Encoding.UTF8.GetByteCount(full) / 10);
        Assert.Equal(4000, messages[0].FullBody.Length);
    }

    [Fact]
    public async Task GetDailyOverview_rejects_dates_not_in_expected_format()
    {
        var tools = new DailyOverviewTools(Substitute.For<IDailyActivityService>(), new AppConfig());

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => tools.GetDailyOverview("27-11-2026"));

        Assert.Contains("yyyy-MM-dd", exception.Message);
    }
}