using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DailyOverview.McpServer;

[McpServerToolType]
public sealed class BackgroundLoadTools(BackgroundLoadManager manager)
{
    [McpServerTool(Name = "start_data_load", ReadOnly = false)]
    [Description("Starts a background cache load for one day or a date range and returns a job ID immediately. Jobs survive client disconnects but not server restarts.")]
    public LoadJobStatus StartDataLoad(
        [Description("Start date in yyyy-MM-dd format; defaults to today when both dates are omitted.")] string? startDate = null,
        [Description("End date in yyyy-MM-dd format; defaults to startDate. Maximum range: 14 days inclusive.")] string? endDate = null,
        [Description("If true, fetch again and replace cached data; otherwise keep existing cached sections.")] bool refresh = false)
    {
        if (string.IsNullOrWhiteSpace(startDate) && !string.IsNullOrWhiteSpace(endDate))
            throw new McpException("startDate is required when endDate is supplied.");
        var start = string.IsNullOrWhiteSpace(startDate) ? DateOnly.FromDateTime(DateTime.Today) : ParseDate(startDate, nameof(startDate));
        var end = string.IsNullOrWhiteSpace(endDate) ? start : ParseDate(endDate, nameof(endDate));
        try
        {
            return manager.Start(start, end, refresh);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message);
        }
    }

    [McpServerTool(Name = "get_data_load_status", ReadOnly = true)]
    [Description("Returns the progress, warnings and errors of a background load job by its ID. Jobs are held in memory until the server stops.")]
    public LoadJobStatus GetDataLoadStatus([Description("The job ID returned by start_data_load.")] string jobId)
    {
        if (!Guid.TryParse(jobId, out var id)) throw new ArgumentException("jobId must be a valid job ID.", nameof(jobId));
        return manager.GetStatus(id);
    }

    private static DateOnly ParseDate(string value, string name)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new McpException($"Invalid {name}. Expected format: yyyy-MM-dd.");
}
