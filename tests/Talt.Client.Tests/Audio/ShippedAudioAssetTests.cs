using System.Buffers.Binary;
using Talt.Client.Audio;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>
/// The sound files that ship with the game (cues and music from tools/audio/generate-audio.cs, engine and
/// ambient loops from tools/audio/import_recordings.py): every file the data references exists and has the
/// expected format, length and size, and no effect or ambient file is orphaned.
/// </summary>
public class ShippedAudioAssetTests
{
    private const int SampleRate = 44100;

    [Fact]
    public void CueSounds_AreShortStereoWavFiles()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        foreach (var (name, cue) in definition.Cues.Where(c => !c.Value.Loop))
        {
            var info = ReadWav(cue.FullPath);
            Assert.True(info.SampleRate == SampleRate && info.Channels == 2 && info.Bits == 16, $"{name}: {info}");
            Assert.True(info.Seconds is > 0.02 and <= 1.5, $"{name} lasts {info.Seconds:0.00} s");
        }

        // Interface feedback stays short and clean.
        Assert.True(ReadWav(definition.Cue(AudioCue.InterfaceClick).FullPath).Seconds < 0.1);
    }

    [Fact]
    public void Loops_AreFlacOfAReasonableLengthAndSize()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        var loops = definition.Cues.Values.Where(c => c.Loop)
            .Concat(definition.Engines.Values)
            .Select(s => (Sound: s, MinSeconds: 2.0, MaxBytes: 1024 * 1024))
            .Concat(definition.Ambient.Values.Select(s => (Sound: s, MinSeconds: 6.0, MaxBytes: 4 * 1024 * 1024)));
        foreach (var (sound, minSeconds, maxBytes) in loops)
        {
            for (var i = 0; i < sound.FullPaths.Length; i++)
            {
                var file = sound.AllFiles[i];
                var info = ReadFlac(sound.FullPaths[i]);
                Assert.True(info.SampleRate == SampleRate && info.Channels == 2 && info.Bits == 16, $"{file}: {info}");
                Assert.True(info.Seconds >= minSeconds, $"{file} loops every {info.Seconds:0.00} s");
                Assert.True(new FileInfo(sound.FullPaths[i]).Length <= maxBytes, $"{file} is larger than {maxBytes / 1024} KiB");
            }
        }
    }

    [Fact]
    public void EveryEffectAndAmbientFile_IsReferenced()
    {
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);
        var referenced = definition.Cues.Values.Concat(definition.Engines.Values).Concat(definition.Ambient.Values)
            .SelectMany(s => s.AllFiles)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var folder in new[] { "effects", "ambient" })
        {
            foreach (var path in Directory.EnumerateFiles(Path.Combine(AudioAssets.DefaultRoot, folder)))
            {
                var relative = $"{folder}/{Path.GetFileName(path)}";
                Assert.True(referenced.Contains(relative), $"{relative} ships but audio.json does not use it");
            }
        }
    }

    private static AudioInfo ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8), $"{path} is not a WAV file");
        var channels = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(22));
        var rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(24));
        var bits = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(34));
        var dataBytes = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(40));
        return new AudioInfo(rate, channels, bits, dataBytes / (double)(channels * (bits / 8) * rate));
    }

    // FLAC: "fLaC", then the STREAMINFO block (4-byte header, 10 bytes of block/frame sizes, then
    // 20 bits sample rate, 3 bits channels - 1, 5 bits bits-per-sample - 1, 36 bits total samples).
    private static AudioInfo ReadFlac(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.AsSpan(0, 4).SequenceEqual("fLaC"u8), $"{path} is not a FLAC file");
        var packed = BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(18));
        var rate = (int)(packed >> 44);
        var channels = (int)((packed >> 41) & 0x7) + 1;
        var bits = (int)((packed >> 36) & 0x1F) + 1;
        var samples = (long)(packed & 0xF_FFFF_FFFF);
        return new AudioInfo(rate, channels, bits, samples / (double)rate);
    }

    private readonly record struct AudioInfo(int SampleRate, int Channels, int Bits, double Seconds);
}
