namespace Talt.Client.Audio;

/// <summary>Who made one music track, under which licence and where it came from.</summary>
internal sealed class MusicCredit : CreditEntry
{
    /// <summary>The track path as listed in <c>audio.json</c> (<c>music.tracks</c>).</summary>
    public string Track { get; set; } = "";
}

/// <summary>
/// The credits of the shipped music (<c>data/music-credits.json</c>), shown in the credits screen.
/// Every track in the playlist must have exactly one entry.
/// </summary>
internal sealed class MusicCredits
{
    private const string FileName = "music-credits.json";

    public MusicCredit[] Tracks { get; set; } = [];

    /// <summary>Loads the credits and checks that they cover exactly the tracks of <paramref name="music"/>.</summary>
    public static MusicCredits Load(MusicDefinition music)
    {
        var credits = DataFiles.Load<MusicCredits>(FileName);
        credits.Validate(music);
        return credits;
    }

    /// <summary>
    /// Loads the credits checked against the playlist in <c>audio.json</c>, without touching the audio
    /// files (the credits screen works even when audio is unavailable).
    /// </summary>
    public static MusicCredits LoadShipped() => Load(DataFiles.Load<AudioDefinition>("audio.json").Music);

    /// <summary>The credit of one playlist track.</summary>
    public MusicCredit For(string track) =>
        Array.Find(Tracks, c => string.Equals(c.Track, track, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"no music credit for {track}");

    internal void Validate(MusicDefinition music)
    {
        foreach (var credit in Tracks)
        {
            if (string.IsNullOrWhiteSpace(credit.Track) || !credit.IsComplete)
            {
                throw DataFiles.Invalid(FileName, $"the entry for '{credit.Track}' needs track, title, author, licence and an https source");
            }

            if (Array.IndexOf(music.Tracks, credit.Track) < 0)
            {
                throw DataFiles.Invalid(FileName, $"'{credit.Track}' is not in audio.json music.tracks");
            }
        }

        foreach (var track in music.Tracks)
        {
            var count = Tracks.Count(c => string.Equals(c.Track, track, StringComparison.Ordinal));
            if (count != 1)
            {
                throw DataFiles.Invalid(FileName, $"music track '{track}' needs exactly one credit, found {count}");
            }
        }
    }
}
