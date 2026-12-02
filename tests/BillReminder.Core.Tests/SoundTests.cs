using BillReminder.Core;

namespace BillReminder.Core.Tests;

public class SoundTests
{
    private const int Rate = SoundSynth.SampleRate;

    private static int FirstSound(float[] samples) => Array.FindIndex(samples, s => Math.Abs(s) > 1e-4);

    [Fact]
    public void Makes_a_16_bit_mono_wav()
    {
        var samples = SoundSynth.Render([new SoundCue(0, SoundEffect.Chime)]);
        var wav = SoundSynth.ToWav(samples);

        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal("WAVE"u8.ToArray(), wav[8..12]);
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.Equal(1, BitConverter.ToInt16(wav, 20));    // PCM
        Assert.Equal(1, BitConverter.ToInt16(wav, 22));    // mono
        Assert.Equal(Rate, BitConverter.ToInt32(wav, 24));
        Assert.Equal(16, BitConverter.ToInt16(wav, 34));
        Assert.Equal(samples.Length * 2, BitConverter.ToInt32(wav, 40));
        Assert.Equal(44 + samples.Length * 2, wav.Length);
    }

    [Theory]
    [MemberData(nameof(AllEffects))]
    public void Every_effect_makes_a_sound_that_never_clips(SoundEffect effect)
    {
        var samples = SoundSynth.Render([new SoundCue(0, effect, Length: 0.6)]);

        Assert.NotEmpty(samples);
        Assert.All(samples, s => Assert.True(float.IsFinite(s)));
        float peak = samples.Max(Math.Abs);
        Assert.InRange(peak, 0.05f, (float)SoundSynth.MaxLevel + 1e-6f);
        Assert.True(samples.Length < 3 * Rate, "a sound effect should be short");
    }

    public static TheoryData<SoundEffect> AllEffects() => new(Enum.GetValues<SoundEffect>());

    [Fact]
    public void A_sound_starts_at_its_moment_and_comes_sooner_when_sped_up()
    {
        SoundCue[] cues = [new(1.0, SoundEffect.Chime)];

        Assert.InRange(FirstSound(SoundSynth.Render(cues)), Rate - 5, Rate + 5);
        Assert.InRange(FirstSound(SoundSynth.Render(cues, speed: AnimationSpeed.Faster.Factor())), Rate / 2 - 5, Rate / 2 + 5);
        Assert.InRange(FirstSound(SoundSynth.Render(cues, speed: AnimationSpeed.Fast.Factor())), Rate / 1.5 - 5, Rate / 1.5 + 5);
    }

    [Fact]
    public void Sounds_that_last_a_while_get_shorter_when_sped_up()
    {
        SoundCue[] cues = [new(0, SoundEffect.Rustle, Length: 2.0)];

        double normal = SoundSynth.Render(cues).Length / (double)Rate;
        double faster = SoundSynth.Render(cues, speed: 2).Length / (double)Rate;
        Assert.InRange(normal, 1.9, 2.1);
        Assert.InRange(faster, 0.9, 1.1);
    }

    [Fact]
    public void Many_loud_sounds_at_once_are_turned_down_instead_of_clipping()
    {
        var cues = Enumerable.Range(0, 20).Select(_ => new SoundCue(0, SoundEffect.Boom, Volume: 2));
        var samples = SoundSynth.Render(cues);

        Assert.Equal(SoundSynth.MaxLevel, samples.Max(Math.Abs), 3);
    }

    [Fact]
    public void Nonsense_cues_are_ignored()
    {
        SoundCue[] cues =
        [
            new(double.NaN, SoundEffect.Pop),
            new(-1, SoundEffect.Pop),
            new(SoundSynth.MaxSeconds + 1, SoundEffect.Pop),
            new(0, SoundEffect.Pop, Volume: 0),
            new(0, SoundEffect.Pop, Volume: double.NaN),
        ];

        Assert.Empty(SoundSynth.Render(cues));
        Assert.Equal(44, SoundSynth.RenderWav(cues).Length);
    }

    [Fact]
    public void The_same_seed_makes_the_same_sound()
    {
        SoundCue[] cues = [new(0, SoundEffect.Boom), new(0.3, SoundEffect.Crackle, Length: 0.5)];

        Assert.Equal(SoundSynth.Render(cues, seed: 3), SoundSynth.Render(cues, seed: 3));
        Assert.NotEqual(SoundSynth.Render(cues, seed: 3), SoundSynth.Render(cues, seed: 4));
    }

    [Fact]
    public void Odd_animation_settings_in_a_file_are_repaired()
    {
        var data = new AppData
        {
            Settings = new AppSettings { PaidAnimationSpeed = (AnimationSpeed)42, PaidAnimationPlace = (AnimationPlace)(-1) },
        };
        data.Normalize();

        Assert.Equal(AnimationSpeed.Normal, data.Settings.PaidAnimationSpeed);
        Assert.Equal(AnimationPlace.FullScreen, data.Settings.PaidAnimationPlace);
        Assert.False(data.Settings.PlayPaidSound);
    }

    [Fact]
    public void Faster_speeds_are_faster()
    {
        Assert.Equal(1.0, AnimationSpeed.Normal.Factor());
        Assert.True(AnimationSpeed.Fast.Factor() > 1);
        Assert.True(AnimationSpeed.Faster.Factor() > AnimationSpeed.Fast.Factor());
    }
}
