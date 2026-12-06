namespace Talt.Client;

/// <summary>One credited work: what it is, who made it, its licence and where it comes from.</summary>
internal class CreditEntry
{
    /// <summary>The work's name (a proper noun, not localized).</summary>
    public string Title { get; set; } = "";

    public string Author { get; set; } = "";

    public string Licence { get; set; } = "";

    /// <summary>The work's web page (opened from the credits screen).</summary>
    public string Source { get; set; } = "";

    /// <summary>Whether every field is filled and the source is an https address.</summary>
    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Author)
        && !string.IsNullOrWhiteSpace(Licence) && Source.StartsWith("https://", StringComparison.Ordinal);
}

/// <summary>
/// The third-party software and fonts shipped with the game (<c>data/software-credits.json</c>), shown
/// in the credits screen.
/// </summary>
internal sealed class SoftwareCredits
{
    private const string FileName = "software-credits.json";

    public CreditEntry[] Entries { get; set; } = [];

    public static SoftwareCredits Load()
    {
        var credits = DataFiles.Load<SoftwareCredits>(FileName);
        if (credits.Entries.Length == 0)
        {
            throw DataFiles.Invalid(FileName, "entries must list at least one component");
        }

        foreach (var entry in credits.Entries)
        {
            if (!entry.IsComplete)
            {
                throw DataFiles.Invalid(FileName, $"the entry '{entry.Title}' needs title, author, licence and an https source");
            }
        }

        return credits;
    }
}
