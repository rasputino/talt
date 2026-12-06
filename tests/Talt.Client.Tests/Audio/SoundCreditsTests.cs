using Talt.Client.Audio;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>The recorded engine and ambient loops are credited, one entry per shipped file.</summary>
public class SoundCreditsTests
{
    [Fact]
    public void ShippedCredits_CoverEveryRecordedLoopOnce()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        var credits = SoundCredits.Load(definition);
        Assert.Equal(
            SoundCredits.RecordedFiles(definition).Order(StringComparer.Ordinal),
            credits.Sounds.Select(c => c.File).Order(StringComparer.Ordinal));
        Assert.All(credits.Sounds, c =>
        {
            Assert.Equal("CC0 1.0", c.Licence);
            Assert.StartsWith("https://freesound.org/s/", c.Source, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void MissingCredit_IsRejected()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        var credits = SoundCredits.Load(definition);
        var missing = credits.Sounds[0].File;
        credits.Sounds = credits.Sounds[1..];
        var exception = Assert.Throws<InvalidDataException>(() => credits.Validate(definition));
        Assert.Contains($"'{missing}' needs exactly one credit, found 0", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CreditForAnUnknownFile_IsRejected()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        var credits = SoundCredits.Load(definition);
        credits.Sounds[0].File = "effects/engine-unknown.flac";
        var exception = Assert.Throws<InvalidDataException>(() => credits.Validate(definition));
        Assert.Contains("is not a looped sound", exception.Message, StringComparison.Ordinal);
    }
}
