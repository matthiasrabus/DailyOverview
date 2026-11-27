namespace TeamsMessageFetcher.Data;

public class FetchMarker
{
    public DateOnly        Date         { get; set; }
    public ActivitySection Section      { get; set; }
    public DateTime        FetchedAtUtc { get; set; }
}

public class CachedItem
{
    public int             Id          { get; set; }
    public DateOnly        Date        { get; set; }
    public ActivitySection Section     { get; set; }
    public string          PayloadJson { get; set; } = string.Empty;
}
