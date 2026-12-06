using MiniAudioEx.Core.AdvancedAPI;
using MiniAudioEx.Native;
using Talt.Client.Audio;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>The shipped music playlist: enough credited tracks that the bundled miniaudio can decode.</summary>
public class MusicCatalogueTests
{
    /// <summary>Licences that allow use in a closed commercial game without sharing its code.</summary>
    private static readonly string[] AllowedLicences = ["CC0 1.0", "CC BY 3.0", "CC BY 4.0"];

    [Fact]
    public void ShippedPlaylist_HasSeveralDistinctTracks()
    {
        // The real files are copied next to the test assembly, so loading also checks that every track ships.
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);

        Assert.True(definition.Music.FullTracks.Length >= 6, $"only {definition.Music.FullTracks.Length} music tracks");
        Assert.Equal(definition.Music.Tracks.Length, definition.Music.Tracks.Distinct(StringComparer.Ordinal).Count());
        Assert.All(definition.Music.Tracks, t => Assert.StartsWith("music/", t, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryTrack_IsCreditedUnderAnAllowedLicence()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);

        var credits = MusicCredits.Load(definition.Music);

        Assert.All(definition.Music.Tracks, track => Assert.Contains(credits.For(track).Licence, AllowedLicences));
        Assert.All(credits.Tracks, c => Assert.StartsWith("https://", c.Source, StringComparison.Ordinal));
    }

    [Fact]
    public void Credits_RejectAnUncreditedOrUnknownTrack()
    {
        var music = new MusicDefinition { Tracks = ["music/a.mp3", "music/b.mp3"] };
        var credit = new MusicCredit { Track = "music/a.mp3", Title = "A", Author = "Someone", Licence = "CC0 1.0", Source = "https://example.org/a" };

        var missing = new MusicCredits { Tracks = [credit] };
        var unknown = new MusicCredits { Tracks = [credit, Copy(credit, "music/b.mp3"), Copy(credit, "music/c.mp3")] };
        var incomplete = new MusicCredits { Tracks = [credit, Copy(credit, "music/b.mp3", author: "")] };

        Assert.Contains("music/b.mp3", Assert.Throws<InvalidDataException>(() => missing.Validate(music)).Message, StringComparison.Ordinal);
        Assert.Contains("music/c.mp3", Assert.Throws<InvalidDataException>(() => unknown.Validate(music)).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => incomplete.Validate(music));
        new MusicCredits { Tracks = [credit, Copy(credit, "music/b.mp3")] }.Validate(music);
    }

    [Fact]
    public void ShippedTracks_DecodeWithTheBundledMiniaudio()
    {
        // The game streams music through miniaudio, so every file (MP3 or FLAC) must decode with the
        // native library that ships with it, and the playlist must last long enough not to repeat quickly.
        const uint rate = 44100;
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        var total = TimeSpan.Zero;
        foreach (var path in definition.Music.FullTracks)
        {
            using var decoder = new MaDecoder();
            var config = decoder.GetConfig(ma_format.f32, 2, rate);
            Assert.Equal(ma_result.success, decoder.InitializeFromFile(path, config));
            Assert.Equal(ma_result.success, decoder.GetLengthInPCMFrames(out var frames));

            var duration = TimeSpan.FromSeconds(frames / (double)rate);
            Assert.InRange(duration.TotalMinutes, 1.5, 6.0);
            total += duration;
        }

        Assert.True(total.TotalMinutes >= 20, $"the playlist lasts only {total.TotalMinutes:F1} minutes");
    }

    private static MusicCredit Copy(MusicCredit credit, string track, string? author = null) => new()
    {
        Track = track,
        Title = credit.Title,
        Author = author ?? credit.Author,
        Licence = credit.Licence,
        Source = credit.Source,
    };
}
