namespace BillReminder.Core;

/// <summary>The building blocks of the paid-animation sounds. They are all made in code, so there are no audio files.</summary>
public enum SoundEffect
{
    /// <summary>A confetti cannon going off.</summary>
    Pop,
    /// <summary>A party blower.</summary>
    PartyHorn,
    /// <summary>Paper fluttering down (lasts <see cref="SoundCue.Length"/>).</summary>
    Rustle,
    /// <summary>A rocket climbing (lasts <see cref="SoundCue.Length"/>).</summary>
    Whistle,
    /// <summary>A firework bursting.</summary>
    Boom,
    /// <summary>Sparks crackling after a burst (lasts <see cref="SoundCue.Length"/>).</summary>
    Crackle,
    /// <summary>A cash register: "ka-ching".</summary>
    Register,
    /// <summary>A coin landing.</summary>
    Clink,
    /// <summary>Air rushing past (lasts <see cref="SoundCue.Length"/>).</summary>
    Whoosh,
    /// <summary>A rubber stamp landing.</summary>
    Thud,
    /// <summary>A bell note. <see cref="SoundCue.Pitch"/> 1 is C6; use <see cref="SoundCue.Semitones"/> for other notes.</summary>
    Chime,
    /// <summary>Tiny high twinkles (lasts <see cref="SoundCue.Length"/>).</summary>
    Sparkle,
}

/// <summary>
/// One sound at one moment of an animation. <paramref name="At"/> and <paramref name="Length"/> are in animation
/// seconds, before the animation is sped up. <paramref name="Pitch"/> multiplies the sound's frequencies.
/// </summary>
public readonly record struct SoundCue(double At, SoundEffect Effect, double Volume = 1, double Pitch = 1, double Length = 0)
{
    /// <summary>The pitch multiplier for a note this many semitones above (or below) the sound's own.</summary>
    public static double Semitones(double n) => Math.Pow(2, n / 12);
}

/// <summary>Mixes <see cref="SoundCue"/>s into a short mono sound and saves it as a WAV file in memory.</summary>
public static class SoundSynth
{
    public const int SampleRate = 44100;

    /// <summary>The loudest any sample may be, so the mix never clips and isn't startlingly loud.</summary>
    public const double MaxLevel = 0.8;

    /// <summary>Cues later than this are ignored, so a bad value can't make an enormous sound.</summary>
    public const double MaxSeconds = 30;

    /// <summary>Mixes the cues into samples between -1 and 1. A faster speed moves the cues closer together.</summary>
    public static float[] Render(IEnumerable<SoundCue> cues, double speed = 1, int seed = 0)
    {
        speed = double.IsFinite(speed) ? Math.Clamp(speed, 0.25, 4) : 1;
        var random = new Random(seed);
        var parts = new List<(int Offset, float[] Samples)>();
        foreach (var cue in cues)
        {
            if (!double.IsFinite(cue.At) || cue.At is < 0 or > MaxSeconds || !(cue.Volume > 0) || !double.IsFinite(cue.Volume)) continue;
            double pitch = double.IsFinite(cue.Pitch) && cue.Pitch > 0 ? Math.Clamp(cue.Pitch, 0.25, 4) : 1;
            double length = double.IsFinite(cue.Length) && cue.Length > 0 ? Math.Min(cue.Length / speed, 10) : 0;
            var samples = Effect(cue.Effect, pitch, length, random);
            float volume = (float)Math.Min(cue.Volume, 2);
            for (int i = 0; i < samples.Length; i++) samples[i] *= volume;
            parts.Add(((int)Math.Round(cue.At / speed * SampleRate), samples));
        }
        if (parts.Count == 0) return [];

        var mix = new float[parts.Max(p => p.Offset + p.Samples.Length)];
        foreach (var (offset, samples) in parts)
        {
            for (int i = 0; i < samples.Length; i++) mix[offset + i] += samples[i];
        }

        float peak = 0;
        foreach (var s in mix) peak = Math.Max(peak, Math.Abs(s));
        if (peak > MaxLevel)
        {
            float k = (float)(MaxLevel / peak);
            for (int i = 0; i < mix.Length; i++) mix[i] *= k;
        }

        // A few milliseconds of fade at the very end, so it never stops with a click.
        int fade = Math.Min(mix.Length, SampleRate / 200);
        for (int i = 0; i < fade; i++) mix[mix.Length - 1 - i] *= (float)i / fade;
        return mix;
    }

    public static byte[] RenderWav(IEnumerable<SoundCue> cues, double speed = 1, int seed = 0) => ToWav(Render(cues, speed, seed));

    /// <summary>16-bit mono PCM WAV.</summary>
    public static byte[] ToWav(float[] samples)
    {
        int dataBytes = samples.Length * 2;
        var wav = new byte[44 + dataBytes];
        using var writer = new BinaryWriter(new MemoryStream(wav));
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);                 // size of this chunk
        writer.Write((short)1);           // PCM
        writer.Write((short)1);           // mono
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);     // bytes per second
        writer.Write((short)2);           // bytes per sample
        writer.Write((short)16);          // bits per sample
        writer.Write("data"u8);
        writer.Write(dataBytes);
        foreach (var s in samples) writer.Write((short)Math.Round(Math.Clamp(s, -1f, 1f) * short.MaxValue));
        return wav;
    }

    // ----- The effects. Each is made at a natural loudness, then scaled by the cue's volume. -----

    private static float[] Effect(SoundEffect effect, double pitch, double length, Random random) => effect switch
    {
        SoundEffect.Pop => Pop(pitch, random),
        SoundEffect.PartyHorn => PartyHorn(pitch),
        SoundEffect.Rustle => Rustle(length > 0 ? length : 2.5, random),
        SoundEffect.Whistle => Whistle(pitch, length > 0 ? length : 0.8, random),
        SoundEffect.Boom => Boom(pitch, random),
        SoundEffect.Crackle => Crackle(length > 0 ? length : 0.9, random),
        SoundEffect.Register => Register(pitch, random),
        SoundEffect.Clink => Clink(pitch, random),
        SoundEffect.Whoosh => Whoosh(length > 0 ? length : 0.4, random),
        SoundEffect.Thud => Thud(pitch, random),
        SoundEffect.Chime => Chime(pitch),
        SoundEffect.Sparkle => Sparkle(length > 0 ? length : 0.8, random),
        _ => [],
    };

    private static float[] Buffer(double seconds) => new float[Math.Max(1, (int)(seconds * SampleRate))];

    private static double Noise(Random random) => random.NextDouble() * 2 - 1;

    /// <summary>The smoothing factor of a one-pole low-pass filter at <paramref name="hz"/>.</summary>
    private static double LowPass(double hz) => 1 - Math.Exp(-2 * Math.PI * hz / SampleRate);

    /// <summary>What to multiply by each sample so something fades to a third (1/e) in <paramref name="seconds"/>.</summary>
    private static double Fade(double seconds) => Math.Exp(-1.0 / (seconds * SampleRate));

    /// <summary>Scales the buffer so its loudest sample is <paramref name="level"/>.</summary>
    private static float[] Level(float[] buffer, double level)
    {
        float peak = 0;
        foreach (var s in buffer) peak = Math.Max(peak, Math.Abs(s));
        if (peak > 0)
        {
            float k = (float)(level / peak);
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= k;
        }
        return buffer;
    }

    /// <summary>Adds a sine that fades away (a struck bell or metal partial), starting at sample <paramref name="start"/>.</summary>
    private static void Ring(float[] buffer, int start, double hz, double amplitude, double decay, double attack = 0.002)
    {
        if (hz <= 0 || hz >= SampleRate / 2.0) return;
        double step = 2 * Math.PI * hz / SampleRate;
        double cos = Math.Cos(step), sin = Math.Sin(step);
        double fall = Math.Exp(-1.0 / (decay * SampleRate));
        double re = 0, im = amplitude; // rotating phasor: cheaper than calling Math.Sin per sample
        int attackSamples = Math.Max(1, (int)(attack * SampleRate));
        for (int i = start, n = 0; i < buffer.Length; i++, n++)
        {
            double gain = n < attackSamples ? (double)n / attackSamples : 1;
            buffer[i] += (float)(im * gain);
            double r = re * cos - im * sin;
            im = (re * sin + im * cos) * fall;
            re = r * fall;
            if (n > attackSamples && Math.Abs(im) + Math.Abs(re) < amplitude * 1e-4) break;
        }
    }

    private static float[] Pop(double pitch, Random random)
    {
        var b = Buffer(0.18);
        double lp = 0, phase = 0, a = LowPass(5000);
        double burst = 1, body = 1, sweep = 1, kBurst = Fade(0.009), kBody = Fade(0.035), kSweep = Fade(0.018);
        for (int i = 0; i < b.Length; i++)
        {
            lp += a * (Noise(random) - lp);
            phase += 2 * Math.PI * (55 + 130 * sweep) * pitch / SampleRate;
            b[i] = (float)(lp * 2.2 * burst + Math.Sin(phase) * body);
            burst *= kBurst;
            body *= kBody;
            sweep *= kSweep;
        }
        return Level(b, 0.85);
    }

    private static float[] PartyHorn(double pitch)
    {
        const double length = 0.55;
        var b = Buffer(length);
        double phase = 0, lp = 0, a = LowPass(3200);
        for (int i = 0; i < b.Length; i++)
        {
            double t = (double)i / SampleRate;
            double hz = 470 * pitch * (0.9 + 0.1 * Math.Min(1, t / 0.06)) * (1 + 0.012 * Math.Sin(2 * Math.PI * 7 * t));
            phase += 2 * Math.PI * hz / SampleRate;
            double reed = 0;
            for (int k = 1; k <= 10; k++) reed += Math.Sin(k * phase) / k;
            double buzz = 0.85 + 0.15 * Math.Sin(2 * Math.PI * 31 * t);
            double envelope = Math.Min(1, t / 0.015) * Math.Min(1, (length - t) / 0.08);
            lp += a * (reed * buzz * envelope - lp);
            b[i] = (float)lp;
        }
        return Level(b, 0.3);
    }

    private static float[] Rustle(double length, Random random)
    {
        var b = Buffer(length);
        double low = 0, smooth = 0, crinkle = 0, aLow = LowPass(2500), aSmooth = LowPass(7000);
        double crinkleFall = Math.Exp(-1.0 / (0.004 * SampleRate));
        for (int i = 0; i < b.Length; i++)
        {
            double t = (double)i / SampleRate;
            double x = Noise(random);
            low += aLow * (x - low);
            smooth += aSmooth * ((x - low) - smooth);
            double density = 0.0016 * (1 - t / length);
            if (random.NextDouble() < density) crinkle = 0.5 + random.NextDouble();
            crinkle *= crinkleFall;
            double left = Math.Max(0, 1 - t / length);
            double envelope = Math.Min(1, t / 0.05) * left * Math.Sqrt(left);
            b[i] = (float)(smooth * (0.3 + crinkle) * envelope);
        }
        return Level(b, 0.16);
    }

    private static float[] Whistle(double pitch, double length, Random random)
    {
        var b = Buffer(length + 0.05);
        double phase = 0, low = 0, a = LowPass(3000);
        for (int i = 0; i < b.Length; i++)
        {
            double t = (double)i / SampleRate;
            double p = Math.Min(1, t / length);
            double hz = (900 + 1300 * p * (1.25 - 0.25 * p)) * pitch; // rises quickly, then levels off
            phase += 2 * Math.PI * hz / SampleRate;
            double x = Noise(random);
            low += a * (x - low);
            double envelope = Math.Min(1, t / 0.05) * Math.Clamp((length + 0.05 - t) / 0.08, 0, 1) * (0.4 + 0.6 * p);
            b[i] = (float)((Math.Sin(phase) + 0.2 * Math.Sin(2 * phase)) * 0.85 + (x - low) * 0.25) * (float)envelope;
        }
        return Level(b, 0.16);
    }

    private static float[] Boom(double pitch, Random random)
    {
        var b = Buffer(1.6);
        double l1 = 0, l2 = 0, a = LowPass(240 * pitch), phase = 0;
        double crack = 0.35, rumble = 9, sweep = 1, thump = 0.7;
        double kCrack = Fade(0.006), kRumble = Fade(0.33), kSweep = Fade(0.05), kThump = Fade(0.28);
        for (int i = 0; i < b.Length; i++)
        {
            double t = (double)i / SampleRate;
            double x = Noise(random);
            l1 += a * (x - l1);
            l2 += a * (l1 - l2);
            phase += 2 * Math.PI * (46 + 34 * sweep) * pitch / SampleRate;
            b[i] = (float)(x * crack + l2 * rumble * Math.Min(1, t / 0.004) + Math.Sin(phase) * thump);
            crack *= kCrack;
            rumble *= kRumble;
            sweep *= kSweep;
            thump *= kThump;
        }
        return Level(b, 0.9);
    }

    private static float[] Crackle(double length, Random random)
    {
        var b = Buffer(length + 0.05);
        int count = (int)(75 * length);
        double clickFade = Fade(0.0012);
        for (int c = 0; c < count; c++)
        {
            double at = length * Math.Sqrt(random.NextDouble());
            double amplitude = (0.3 + 0.7 * random.NextDouble()) * (1 - at / length * 0.7);
            int start = (int)(at * SampleRate);
            double low = 0, a = LowPass(1500);
            for (int n = 0; n < SampleRate * 0.006 && start + n < b.Length; n++)
            {
                double x = Noise(random);
                low += a * (x - low);
                b[start + n] += (float)((x - low) * amplitude);
                amplitude *= clickFade;
            }
        }
        return Level(b, 0.28);
    }

    private static float[] Register(double pitch, Random random)
    {
        var b = Buffer(1.5);
        // "Ka": the drawer's two mechanical clicks.
        foreach (double at in new[] { 0.0, 0.05 })
        {
            int start = (int)(at * SampleRate);
            double low = 0, a = LowPass(1800), phase = 0, click = 0.6, clunk = 0.3, kClick = Fade(0.004), kClunk = Fade(0.02);
            for (int n = 0; n < SampleRate * 0.05; n++)
            {
                double x = Noise(random);
                low += a * (x - low);
                phase += 2 * Math.PI * 140 / SampleRate;
                b[start + n] += (float)((x - low) * click + Math.Sin(phase) * clunk);
                click *= kClick;
                clunk *= kClunk;
            }
        }
        // "Ching": two bright bells.
        double[] ratios = [1, 2.0, 2.76, 3.9, 5.4];
        double[] amps = [1, 0.5, 0.35, 0.2, 0.12];
        double[] decays = [0.55, 0.35, 0.25, 0.18, 0.12];
        foreach (var (at, root, gain) in new[] { (0.09, 1975.5, 1.0), (0.13, 2637.0, 0.6) })
        {
            for (int k = 0; k < ratios.Length; k++)
                Ring(b, (int)(at * SampleRate), root * pitch * ratios[k], amps[k] * gain * 0.5, decays[k]);
        }
        return Level(b, 0.5);
    }

    private static float[] Clink(double pitch, Random random)
    {
        var b = Buffer(0.3);
        double root = (3200 + 900 * random.NextDouble()) * pitch;
        double[] ratios = [1, 1.47, 2.09, 2.56, 3.2];
        double[] amps = [1, 0.7, 0.5, 0.3, 0.2];
        double[] decays = [0.11, 0.08, 0.06, 0.045, 0.035];
        for (int k = 0; k < ratios.Length; k++) Ring(b, 0, root * ratios[k], amps[k], decays[k], attack: 0.0005);
        for (int n = 0; n < SampleRate * 0.004; n++) b[n] += (float)(Noise(random) * 0.4 * Math.Exp(-n / (0.001 * SampleRate)));
        return Level(b, 0.26);
    }

    private static float[] Whoosh(double length, Random random)
    {
        var b = Buffer(length + 0.04);
        double low = 0, band = 0;
        for (int i = 0; i < b.Length; i++)
        {
            double t = (double)i / SampleRate;
            double p = Math.Min(1, t / length);
            // A band-pass that sweeps up as the air rushes faster.
            double f = 2 * Math.PI * (300 + 1700 * p * p) / SampleRate; // ~2·sin(π·fc/rate) at these low frequencies
            double high = Noise(random) - low - 0.8 * band;
            band += f * high;
            low += f * band;
            double envelope = p * Math.Sqrt(p) * Math.Clamp((length + 0.04 - t) / 0.04, 0, 1);
            b[i] = (float)(band * envelope);
        }
        return Level(b, 0.3);
    }

    private static float[] Thud(double pitch, Random random)
    {
        var b = Buffer(0.6);
        double phase = 0, knock = 0, low = 0, a = LowPass(1800);
        double sweep = 1, body = 1, knockLevel = 0.45, slap = 3;
        double kSweep = Fade(0.03), kBody = Fade(0.11), kKnock = Fade(0.04), kSlap = Fade(0.012);
        for (int i = 0; i < b.Length; i++)
        {
            phase += 2 * Math.PI * (58 + 72 * sweep) * pitch / SampleRate;
            knock += 2 * Math.PI * 190 * pitch / SampleRate;
            low += a * (Noise(random) - low);
            b[i] = (float)(Math.Sin(phase) * body + Math.Sin(knock) * knockLevel + low * slap);
            sweep *= kSweep;
            body *= kBody;
            knockLevel *= kKnock;
            slap *= kSlap;
        }
        return Level(b, 0.9);
    }

    private static float[] Chime(double pitch)
    {
        var b = Buffer(1.6);
        double root = 1046.5 * pitch; // C6
        Ring(b, 0, root, 1, 0.7, attack: 0.003);
        Ring(b, 0, root * 2, 0.35, 0.35, attack: 0.003);
        Ring(b, 0, root * 3, 0.12, 0.2, attack: 0.003);
        Ring(b, 0, root * 4.16, 0.06, 0.12, attack: 0.003);
        return Level(b, 0.38);
    }

    private static float[] Sparkle(double length, Random random)
    {
        var b = Buffer(length + 0.15);
        int count = Math.Max(3, (int)(14 * length));
        for (int c = 0; c < count; c++)
        {
            int start = (int)(length * random.NextDouble() * SampleRate);
            Ring(b, start, 4000 + 3500 * random.NextDouble(), 0.4 + 0.6 * random.NextDouble(), 0.04, attack: 0.001);
        }
        return Level(b, 0.14);
    }
}
