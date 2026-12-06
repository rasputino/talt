#:package EggEncoder@4.114.5
#:property ManagePackageVersionsCentrally=false

// Generates the synthesized interface cues and music shipped with TALT (feature 019). Engine loops and
// ambient beds are field recordings instead: see tools/audio/import_recordings.py and recordings.json.
// Run from the repository root: dotnet run tools/audio/generate-audio.cs
// The output is deterministic; the WAV/FLAC files are committed so the game does not need this tool.

using EggEncoder.Codecs.Flac;

const int SampleRate = 44100;
var root = Path.Combine(Directory.GetCurrentDirectory(), "src", "Talt.Client", "Assets", "Audio");
Directory.CreateDirectory(Path.Combine(root, "effects"));
Directory.CreateDirectory(Path.Combine(root, "music"));

WriteWav(Path.Combine(root, "effects", "interface-click.wav"), Click());
WriteWav(Path.Combine(root, "effects", "command-applied.wav"), Applied());
WriteWav(Path.Combine(root, "effects", "command-rejected.wav"), Rejected());
WriteWav(Path.Combine(root, "effects", "construction.wav"), Construction());
WriteFlac(Path.Combine(root, "music", "open-road.flac"), OpenRoad());
WriteFlac(Path.Combine(root, "music", "daybreak.flac"), Daybreak());
Console.WriteLine($"Audio assets written to {root}");

static float[][] Stereo(int samples)
{
    return [new float[samples], new float[samples]];
}

static int Samples(double seconds) => (int)(seconds * SampleRate);

static float Frequency(int midi) => 440f * MathF.Pow(2f, (midi - 69) / 12f);

static void Add(float[][] buffer, int index, float value, float pan)
{
    if ((uint)index >= (uint)buffer[0].Length)
    {
        return;
    }

    var left = MathF.Sqrt(0.5f * (1f - pan));
    var right = MathF.Sqrt(0.5f * (1f + pan));
    buffer[0][index] += value * left;
    buffer[1][index] += value * right;
}

static void Note(float[][] buffer, double start, double duration, int midi, float amplitude, Wave wave, float pan,
    double attack = 0.01, double release = 0.15)
{
    var first = Samples(start);
    var length = Math.Max(1, Samples(duration));
    var attackSamples = Math.Max(1, Samples(attack));
    var releaseSamples = Math.Max(1, Samples(Math.Min(release, duration)));
    var phase = 0f;
    var frequency = Frequency(midi);
    for (var i = 0; i < length; i++)
    {
        var envelope = i < attackSamples ? i / (float)attackSamples : 1f;
        var left = length - i;
        if (left < releaseSamples)
        {
            envelope *= left / (float)releaseSamples;
        }

        var t = i / (float)SampleRate;
        var sample = wave(t, phase) * envelope * amplitude;
        phase += frequency / SampleRate;
        if (phase > 1f)
        {
            phase -= 1f;
        }

        Add(buffer, first + i, sample, pan);
    }
}

static void NoiseNote(float[][] buffer, double start, double duration, float amplitude, float pan, int seed,
    float lowpass = 0.15f)
{
    var first = Samples(start);
    var length = Math.Max(1, Samples(duration));
    var state = (uint)seed * 1664525u + 1013904223u;
    var filtered = 0f;
    for (var i = 0; i < length; i++)
    {
        state = (state * 1664525u) + 1013904223u;
        var white = ((state >> 8) & 0xFFFF) / 32768f - 1f;
        filtered += (white - filtered) * lowpass;
        var envelope = MathF.Min(1f, i / (SampleRate * 0.005f)) * MathF.Min(1f, (length - i) / (SampleRate * 0.02f));
        Add(buffer, first + i, filtered * amplitude * envelope, pan);
    }
}

static void Kick(float[][] buffer, double start, float amplitude)
{
    var first = Samples(start);
    var length = Samples(0.18);
    var phase = 0f;
    for (var i = 0; i < length; i++)
    {
        var t = i / (float)length;
        var frequency = 90f - (45f * t);
        phase += frequency / SampleRate;
        var value = MathF.Sin(phase * MathF.Tau) * (1f - t) * (1f - t) * amplitude;
        Add(buffer, first + i, value, 0f);
    }
}

static void Hat(float[][] buffer, double start, float amplitude)
{
    var first = Samples(start);
    var length = Samples(0.035);
    var state = (uint)(start * 1000) * 747796405u + 2891336453u;
    for (var i = 0; i < length; i++)
    {
        state = (state * 1664525u) + 1013904223u;
        var noise = ((state >> 8) & 0xFFFF) / 32768f - 1f;
        Add(buffer, first + i, noise * amplitude * (1f - (i / (float)length)), 0.15f);
    }
}

// ---- Interface and construction cues ----------------------------------------------------------
// Each cue is built from short physical layers (transients, damped resonances, filtered noise),
// faded at the tail and peak-normalized.

static float[][] Click()
{
    // A short, clean mechanical tick: a bright contact transient over a tiny damped resonance.
    var rng = new Rand(0xC11C0001u);
    var clip = Clip(0.045);
    var contact = Clip(0.045);
    Burst(contact, 0, 1f, 0.1, 1.0, rng);
    Filter(contact, false, Biquad.BandPass(3600f, 1.4f));
    Normalize([contact], 0.6f);
    Mix(clip, contact, 1f);
    Ping(clip, 0, 1850f, 0.35f, 8);
    Ping(clip, 0, 4400f, 0.12f, 3);
    var buffer = Stereo(clip.Length);
    PlaceStereo(buffer, clip, 0, 1f, 0f, wrap: false);
    return Cue(buffer, 0.7f, "interface-click");
}

static float[][] Applied()
{
    // Two soft wooden-mallet notes rising a fourth: a short, warm "done".
    var buffer = Stereo(Samples(0.5));
    PlaceStereo(buffer, Mallet(79, 1f), 0, 1f, -0.15f, wrap: false);
    PlaceStereo(buffer, Mallet(84, 0.9f), Samples(0.085), 1f, 0.15f, wrap: false);
    return Cue(buffer, 0.65f, "command-applied");
}

static float[][] Rejected()
{
    // Two muted, slightly sagging low knocks falling a fourth: "no".
    var buffer = Stereo(Samples(0.4));
    PlaceStereo(buffer, MutedKnock(55, 1f), 0, 1f, -0.1f, wrap: false);
    PlaceStereo(buffer, MutedKnock(50, 0.95f), Samples(0.12), 1f, 0.1f, wrap: false);
    NoiseNote(buffer, 0.0, 0.05, 0.04f, 0f, 23, 0.15f);
    return Cue(buffer, 0.6f, "command-rejected");
}

static float[][] Construction()
{
    // A load set down on earth, gravel settling and two hammer blows on steel, with a short
    // outdoor slap-back.
    var rng = new Rand(0xB01D0001u);
    var buffer = Stereo(Samples(1.2));

    var thud = Clip(0.6);
    Thump(thud, 0, 120f, 42f, 1f, 110);
    var earth = Clip(0.6);
    Burst(earth, 0, 0.9f, 2, 60, rng);
    Filter(earth, false, Biquad.LowPass(420f, 0.8f));
    Normalize([earth], 0.7f);
    Mix(thud, earth, 1f);
    PlaceStereo(buffer, thud, 0, 1f, -0.05f, wrap: false);

    for (var grain = 0; grain < 55; grain++)
    {
        var at = 0.015 + (0.62 * Math.Pow(rng.Next01(), 1.8));
        var clip = Clip(0.04);
        Burst(clip, 0, 1f, 0.2, rng.Range(1.5f, 6f), rng);
        Filter(clip, false, Biquad.BandPass(rng.Range(1800f, 4500f), 1.0f));
        Normalize([clip], rng.Range(0.3f, 1f) * (float)(1.0 - (at / 0.75)));
        PlaceStereo(buffer, clip, Samples(at), 0.4f, rng.Range(-0.6f, 0.6f), wrap: false);
    }

    (double At, float Gain, float Pitch)[] blows = [(0.30, 0.55f, 1f), (0.58, 0.42f, 0.985f)];
    foreach (var (at, gain, pitch) in blows)
    {
        var hit = Clip(0.6);
        Strike(hit, 0, 1180f * pitch, gain, [(1f, 1f, 190f), (2.76f, 0.55f, 110f), (5.40f, 0.3f, 60f), (8.93f, 0.18f, 30f)]);
        var contact = Clip(0.01);
        Burst(contact, 0, gain * 0.8f, 0.05, 0.8, rng);
        Mix(hit, contact, 1f);
        PlaceStereo(buffer, hit, Samples(at), 1f, 0.2f, wrap: false);
    }

    AddReverb(buffer, 0.12f, 0.3f, 0.4f, loop: false);
    return Cue(buffer, 0.8f, "construction");
}

static float[] Mallet(int midi, float amplitude)
{
    var clip = Clip(0.42);
    var frequency = Frequency(midi);
    Ping(clip, 0, frequency, amplitude, 140, attackMs: 1.5);
    Ping(clip, 0, frequency * 3.93f, amplitude * 0.3f, 35, attackMs: 1.5);
    Ping(clip, 0, frequency * 9.2f, amplitude * 0.1f, 12, attackMs: 1.5);
    return clip;
}

// A muted low knock whose pitch sags a little as it dies away.
static float[] MutedKnock(int midi, float amplitude)
{
    var clip = Clip(0.28);
    var frequency = Frequency(midi);
    var attack = Samples(0.002);
    var tau = 0.07f * SampleRate;
    var phase = 0f;
    for (var i = 0; i < clip.Length; i++)
    {
        phase += frequency * (1f - (0.05f * i / clip.Length)) / SampleRate;
        var envelope = MathF.Min(1f, i / (float)attack) * MathF.Exp(-i / tau);
        var wave = MathF.Sin(MathF.Tau * phase) + (0.3f * MathF.Sin(MathF.Tau * 3f * phase)) + (0.12f * MathF.Sin(MathF.Tau * 5f * phase));
        clip[i] = wave * envelope * amplitude;
    }

    Filter(clip, false, Biquad.LowPass(1800f, 0.7f));
    return clip;
}

static float[] Clip(double seconds) => new float[Math.Max(1, Samples(seconds))];

static int WrapIndex(int index, int length)
{
    index %= length;
    return index < 0 ? index + length : index;
}

static void Mix(float[] target, float[] source, float gain)
{
    var length = Math.Min(target.Length, source.Length);
    for (var i = 0; i < length; i++)
    {
        target[i] += source[i] * gain;
    }
}

// Adds a mono clip into a stereo buffer with an equal-power pan, wrapping past the end for loops.
static void PlaceStereo(float[][] target, float[] clip, int start, float gain, float pan, bool wrap = true)
{
    var length = target[0].Length;
    var left = MathF.Sqrt(0.5f * (1f - pan)) * gain;
    var right = MathF.Sqrt(0.5f * (1f + pan)) * gain;
    for (var i = 0; i < clip.Length; i++)
    {
        var index = start + i;
        if (wrap)
        {
            index = WrapIndex(index, length);
        }
        else if ((uint)index >= (uint)length)
        {
            continue;
        }

        target[0][index] += clip[i] * left;
        target[1][index] += clip[i] * right;
    }
}

// Runs a filter chain over the data; for a loop it runs twice so the state at the seam matches.
static void Filter(float[] data, bool loop, params Biquad[] chain)
{
    if (loop)
    {
        foreach (var sample in data)
        {
            var value = sample;
            foreach (var filter in chain)
            {
                value = filter.Process(value);
            }
        }
    }

    for (var i = 0; i < data.Length; i++)
    {
        var value = data[i];
        foreach (var filter in chain)
        {
            value = filter.Process(value);
        }

        data[i] = value;
    }
}

// White noise with a short linear attack and an exponential decay.
static void Burst(float[] clip, int offset, float amplitude, double attackMs, double decayMs, Rand rng)
{
    var attack = Math.Max(1, Samples(attackMs / 1000.0));
    var tau = (float)Math.Max(1.0, decayMs / 1000.0 * SampleRate);
    var length = Math.Min(clip.Length - offset, attack + (int)(tau * 7f));
    for (var i = 0; i < length; i++)
    {
        var envelope = i < attack ? i / (float)attack : MathF.Exp(-(i - attack) / tau);
        clip[offset + i] += rng.Bipolar() * envelope * amplitude;
    }
}

// A damped sine: the basic resonance of anything struck.
static void Ping(float[] clip, int offset, float frequency, float amplitude, double decayMs, double attackMs = 0.5)
{
    var attack = Math.Max(1, Samples(attackMs / 1000.0));
    var tau = (float)(decayMs / 1000.0 * SampleRate);
    var length = Math.Min(clip.Length - offset, (int)(tau * 7f));
    for (var i = 0; i < length; i++)
    {
        var envelope = MathF.Min(1f, i / (float)attack) * MathF.Exp(-i / tau);
        clip[offset + i] += MathF.Sin(MathF.Tau * frequency * i / SampleRate) * envelope * amplitude;
    }
}

// A struck metal object: inharmonic partials, each with its own decay.
static void Strike(float[] clip, int offset, float frequency, float amplitude, (float Ratio, float Gain, float DecayMs)[] partials)
{
    foreach (var (ratio, gain, decay) in partials)
    {
        Ping(clip, offset, frequency * ratio, amplitude * gain, decay);
    }
}

// A low impact whose pitch falls: a heavy load landing, a wheel hitting a rail joint.
static void Thump(float[] clip, int offset, float fromHz, float toHz, float amplitude, double decayMs)
{
    var tau = (float)(decayMs / 1000.0 * SampleRate);
    var attack = Samples(0.001);
    var length = Math.Min(clip.Length - offset, (int)(tau * 6f));
    var phase = 0f;
    for (var i = 0; i < length; i++)
    {
        phase += (toHz + ((fromHz - toHz) * MathF.Exp(-i / (tau * 0.5f)))) / SampleRate;
        var envelope = MathF.Min(1f, i / (float)attack) * MathF.Exp(-i / tau);
        clip[offset + i] += MathF.Sin(MathF.Tau * phase) * envelope * amplitude;
    }
}

// A simple outdoor/street reverb added to a stereo buffer; loops are processed twice so the tail
// at the end flows into the start.
static void AddReverb(float[][] buffer, float wet, float size, float damping, bool loop)
{
    for (var channel = 0; channel < buffer.Length; channel++)
    {
        var reverb = new Reverb(size, damping, channel * 23);
        var dry = buffer[channel];
        if (loop)
        {
            foreach (var sample in dry)
            {
                reverb.Process(sample);
            }
        }

        var output = new float[dry.Length];
        for (var i = 0; i < dry.Length; i++)
        {
            output[i] = reverb.Process(dry[i]);
        }

        Mix(dry, output, wet);
    }
}

// One-shot cues: a short fade at the end so nothing is cut off with a click, then peak-normalized.
static float[][] Cue(float[][] buffer, float peak, string name)
{
    var length = buffer[0].Length;
    var fade = Math.Min(length / 3, Samples(0.15));
    foreach (var channel in buffer)
    {
        for (var i = 0; i < fade; i++)
        {
            channel[length - 1 - i] *= i / (float)fade;
        }
    }

    Normalize(buffer, peak);
    Report(name, buffer, loop: false);
    return buffer;
}

// Prints level and seam figures so a change can be checked without listening first.
static void Report(string name, float[][] buffer, bool loop)
{
    var peak = 0f;
    var sum = 0.0;
    var step = 0f;
    var seam = 0f;
    foreach (var channel in buffer)
    {
        for (var i = 0; i < channel.Length; i++)
        {
            peak = MathF.Max(peak, MathF.Abs(channel[i]));
            sum += channel[i] * (double)channel[i];
            if (i > 0)
            {
                step += MathF.Abs(channel[i] - channel[i - 1]);
            }
        }

        seam = MathF.Max(seam, MathF.Abs(channel[0] - channel[^1]));
    }

    var samples = buffer[0].Length * buffer.Length;
    var rmsDb = 10.0 * Math.Log10(Math.Max(1e-12, sum / samples));
    var typical = step / samples;
    var seamText = loop ? $", seam step {seam:0.0000} (typical {typical:0.0000})" : string.Empty;
    Console.WriteLine($"{name,-24} {buffer[0].Length / (double)SampleRate,5:0.00} s, peak {peak:0.000}, RMS {rmsDb,6:0.0} dBFS{seamText}");
}

static float[][] OpenRoad()
{
    var buffer = Stereo(Samples(63.0));
    var barSeconds = 60.0 / 92.0 * 4.0;
    int[][] chords =
    [
        [60, 64, 67, 72],
        [55, 59, 62, 67],
        [57, 60, 64, 69],
        [53, 57, 60, 65],
    ];
    var arpeggio = new[] { 0, 1, 2, 3, 2, 1, 2, 3 };
    for (var bar = 0; bar < 24; bar++)
    {
        var start = bar * barSeconds;
        var chord = chords[bar % chords.Length];
        Note(buffer, start, barSeconds * 0.98, chord[0] - 24, 0.15f, Triangle, 0f, attack: 0.02, release: 0.3);
        for (var voice = 0; voice < chord.Length; voice++)
        {
            var pan = (voice - 1.5f) * 0.18f;
            Note(buffer, start, barSeconds * 0.98, chord[voice], 0.055f, Sine, pan, attack: 0.25, release: 0.5);
        }

        for (var step = 0; step < 8; step++)
        {
            var note = chord[arpeggio[step]] + 12;
            var pan = step % 2 == 0 ? -0.25f : 0.25f;
            Note(buffer, start + (step * barSeconds / 8.0), barSeconds / 8.0 * 0.8, note, 0.045f, Triangle, pan, attack: 0.005, release: 0.08);
        }

        if (bar >= 2)
        {
            Kick(buffer, start, 0.16f);
            Kick(buffer, start + (barSeconds / 2.0), 0.12f);
        }

        for (var hat = 0; hat < 8; hat++)
        {
            Hat(buffer, start + (hat * barSeconds / 8.0), hat % 2 == 0 ? 0.035f : 0.018f);
        }
    }

    Fade(buffer, 2.0, 3.0);
    Normalize(buffer, 0.75f);
    return buffer;
}

static float[][] Daybreak()
{
    var buffer = Stereo(Samples(63.0));
    var barSeconds = 60.0 / 76.0 * 4.0;
    int[][] chords =
    [
        [57, 60, 64, 69],
        [53, 57, 60, 65],
        [48, 52, 55, 60],
        [55, 59, 62, 67],
    ];
    for (var bar = 0; bar < 20; bar++)
    {
        var start = bar * barSeconds;
        var chord = chords[bar % chords.Length];
        Note(buffer, start, barSeconds * 0.99, chord[0] - 12, 0.10f, Sine, 0f, attack: 0.02, release: 0.4);
        for (var voice = 0; voice < chord.Length; voice++)
        {
            Note(buffer, start, barSeconds * 0.99, chord[voice] + 12, 0.035f, Sine, (voice - 1.5f) * 0.2f, attack: 0.35, release: 0.6);
        }

        for (var step = 0; step < 4; step++)
        {
            var note = chord[step % chord.Length] + 12;
            Note(buffer, start + (step * barSeconds / 4.0), 0.8, note, 0.05f, Triangle, step % 2 == 0 ? -0.2f : 0.2f, attack: 0.01, release: 0.6);
        }
    }

    Fade(buffer, 3.0, 4.0);
    Normalize(buffer, 0.7f);
    return buffer;
}

static void Fade(float[][] buffer, double fadeIn, double fadeOut)
{
    var inSamples = Samples(fadeIn);
    var outSamples = Samples(fadeOut);
    var length = buffer[0].Length;
    for (var channel = 0; channel < buffer.Length; channel++)
    {
        for (var i = 0; i < inSamples && i < length; i++)
        {
            buffer[channel][i] *= i / (float)inSamples;
        }

        for (var i = 0; i < outSamples && i < length; i++)
        {
            buffer[channel][length - 1 - i] *= i / (float)outSamples;
        }
    }
}

static void Normalize(float[][] buffer, float peak)
{
    var maximum = 0f;
    foreach (var channel in buffer)
    {
        foreach (var sample in channel)
        {
            maximum = MathF.Max(maximum, MathF.Abs(sample));
        }
    }

    if (maximum <= 0.0001f)
    {
        return;
    }

    var scale = peak / maximum;
    foreach (var channel in buffer)
    {
        for (var i = 0; i < channel.Length; i++)
        {
            channel[i] *= scale;
        }
    }
}

static float Sine(float t, float phase) => MathF.Sin(phase * MathF.Tau);
static float Triangle(float t, float phase)
{
    var p = phase % 1f;
    return 1f - (4f * MathF.Abs(p - 0.5f));
}

static void WriteWav(string path, float[][] channels)
{
    var samples = channels[0].Length;
    using var stream = File.Create(path);
    using var writer = new BinaryWriter(stream);
    writer.Write("RIFF"u8);
    writer.Write(36 + (samples * channels.Length * 2));
    writer.Write("WAVE"u8);
    writer.Write("fmt "u8);
    writer.Write(16);
    writer.Write((short)1);
    writer.Write((short)channels.Length);
    writer.Write(SampleRate);
    writer.Write(SampleRate * channels.Length * 2);
    writer.Write((short)(channels.Length * 2));
    writer.Write((short)16);
    writer.Write("data"u8);
    writer.Write(samples * channels.Length * 2);
    for (var i = 0; i < samples; i++)
    {
        for (var channel = 0; channel < channels.Length; channel++)
        {
            writer.Write((short)(Math.Clamp(channels[channel][i], -1f, 1f) * short.MaxValue));
        }
    }
}

static void WriteFlac(string path, float[][] channels)
{
    var temporary = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
    try
    {
        WriteWav(temporary, channels);
        FlacEncoder.Encode(temporary, path);
    }
    finally
    {
        File.Delete(temporary);
    }
}

// Deterministic xorshift random numbers for the effect generators.
sealed class Rand(uint seed)
{
    private uint _state = seed == 0 ? 0x9E3779B9u : seed;

    public uint Next()
    {
        var x = _state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _state = x;
        return x;
    }

    public float Next01() => (Next() >> 8) / 16777216f;

    public float Bipolar() => (Next01() * 2f) - 1f;

    public float Range(float min, float max) => min + ((max - min) * Next01());

    public int Int(int count) => (int)(Next() % (uint)count);
}

// A second-order filter (RBJ cookbook), 44.1 kHz.
sealed class Biquad
{
    private const float Rate = 44100f;
    private readonly float _b0;
    private readonly float _b1;
    private readonly float _b2;
    private readonly float _a1;
    private readonly float _a2;
    private float _z1;
    private float _z2;

    private Biquad(float b0, float b1, float b2, float a0, float a1, float a2)
    {
        _b0 = b0 / a0;
        _b1 = b1 / a0;
        _b2 = b2 / a0;
        _a1 = a1 / a0;
        _a2 = a2 / a0;
    }

    public static Biquad LowPass(float hz, float q)
    {
        var (cos, alpha) = Coefficients(hz, q);
        return new Biquad((1f - cos) / 2f, 1f - cos, (1f - cos) / 2f, 1f + alpha, -2f * cos, 1f - alpha);
    }

    public static Biquad HighPass(float hz, float q)
    {
        var (cos, alpha) = Coefficients(hz, q);
        return new Biquad((1f + cos) / 2f, -(1f + cos), (1f + cos) / 2f, 1f + alpha, -2f * cos, 1f - alpha);
    }

    // Band-pass with 0 dB gain at the centre.
    public static Biquad BandPass(float hz, float q)
    {
        var (cos, alpha) = Coefficients(hz, q);
        return new Biquad(alpha, 0f, -alpha, 1f + alpha, -2f * cos, 1f - alpha);
    }

    public float Process(float x)
    {
        var y = (_b0 * x) + _z1;
        _z1 = (_b1 * x) - (_a1 * y) + _z2;
        _z2 = (_b2 * x) - (_a2 * y);
        return y;
    }

    private static (float Cos, float Alpha) Coefficients(float hz, float q)
    {
        var w = MathF.Tau * MathF.Min(hz, Rate * 0.45f) / Rate;
        return (MathF.Cos(w), MathF.Sin(w) / (2f * q));
    }
}

// A small Schroeder/Moorer reverb: damped feedback combs in parallel, then all-passes in series.
sealed class Reverb
{
    private static readonly int[] CombLengths = [1116, 1188, 1277, 1356, 1422, 1491];
    private static readonly int[] AllpassLengths = [556, 441, 341];
    private readonly float[][] _combs;
    private readonly int[] _combIndex;
    private readonly float[] _combState;
    private readonly float[][] _allpasses;
    private readonly int[] _allpassIndex;
    private readonly float _feedback;
    private readonly float _damping;

    public Reverb(float size, float damping, int spread)
    {
        _combs = new float[CombLengths.Length][];
        for (var c = 0; c < CombLengths.Length; c++)
        {
            _combs[c] = new float[CombLengths[c] + spread];
        }

        _allpasses = new float[AllpassLengths.Length][];
        for (var a = 0; a < AllpassLengths.Length; a++)
        {
            _allpasses[a] = new float[AllpassLengths[a] + spread];
        }

        _combIndex = new int[_combs.Length];
        _combState = new float[_combs.Length];
        _allpassIndex = new int[_allpasses.Length];
        _feedback = 0.7f + (0.28f * size);
        _damping = damping;
    }

    public float Process(float x)
    {
        var input = x * 0.015f;
        var output = 0f;
        for (var c = 0; c < _combs.Length; c++)
        {
            var line = _combs[c];
            var index = _combIndex[c];
            var delayed = line[index];
            _combState[c] = (delayed * (1f - _damping)) + (_combState[c] * _damping);
            line[index] = input + (_combState[c] * _feedback);
            _combIndex[c] = (index + 1) % line.Length;
            output += delayed;
        }

        for (var a = 0; a < _allpasses.Length; a++)
        {
            var line = _allpasses[a];
            var index = _allpassIndex[a];
            var delayed = line[index];
            line[index] = output + (delayed * 0.5f);
            _allpassIndex[a] = (index + 1) % line.Length;
            output = delayed - output;
        }

        return output * 3f;
    }
}

delegate float Wave(float t, float phase);
