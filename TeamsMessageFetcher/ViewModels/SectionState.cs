namespace TeamsMessageFetcher.ViewModels;

/// <summary>Loading state of a single activity section.</summary>
public class SectionState<T>
{
    public List<T>? Items     { get; set; }
    public bool     IsLoading { get; set; }
    public string?  Error     { get; set; }

    public void Reset(bool loading)
    {
        Items     = null;
        Error     = null;
        IsLoading = loading;
    }
}
