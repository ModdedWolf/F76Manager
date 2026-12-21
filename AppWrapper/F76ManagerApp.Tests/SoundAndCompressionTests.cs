using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using F76ManagerApp.Managers;
using WmaDecoder;
using Xunit;

public class SoundAndCompressionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_SoundTests_é_" + Guid.NewGuid().ToString("N"));

    public SoundAndCompressionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    // ---- Compression ----

    [Theory]
    [InlineData("0", "None")]
    [InlineData("none", "None")]
    [InlineData("Default", "Default")]
    [InlineData("", "Default")]
    [InlineData("7", "7")]
    [InlineData("12", "Default")]
    public void Compression_choice_is_normalized(string input, string expected) =>
        Assert.Equal(expected, BA2Utility.NormalizeCompression(input));

    private long PackedSize(string compression, string type)
    {
        string src = Path.Combine(_root, $"src_{type}");
        string file = Path.Combine(src, type == "DX10" ? "textures/a.dds" : "meshes/a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, type == "DX10" ? BuildDds() : Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("hello world ", 5000))));
        string ba2 = Path.Combine(_root, $"{type}_{compression}.ba2");
        BA2Utility.Pack(src, ba2, null, type, compression);
        string entry = Assert.Single(BA2Utility.ListEntries(ba2).Entries).Path;
        if (type == "GNRL") Assert.Equal(File.ReadAllBytes(file), BA2Utility.ReadEntryBytes(ba2, entry));
        return new FileInfo(ba2).Length;
    }

    private static byte[] BuildDds()
    {
        const int size = 64;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("DDS ")); w.Write(124); w.Write(0x81007);
        w.Write(size); w.Write(size); w.Write(size * size / 2); w.Write(0); w.Write(1);
        for (int i = 0; i < 11; i++) w.Write(0);
        w.Write(32); w.Write(4); w.Write(Encoding.ASCII.GetBytes("DXT1"));
        for (int i = 0; i < 5; i++) w.Write(0);
        w.Write(0x1000); for (int i = 0; i < 4; i++) w.Write(0);
        w.Write(new byte[size * size / 2]);
        return ms.ToArray();
    }

    [Theory]
    [InlineData("GNRL", 60000)]
    [InlineData("DX10", 2048)]
    public void No_compression_stores_files_as_they_are(string type, int rawSize)
    {
        Assert.True(PackedSize("0", type) > rawSize);
        Assert.True(PackedSize("Default", type) < rawSize);
        Assert.True(PackedSize("9", type) < rawSize);
        Assert.True(PackedSize("1", type) < rawSize);
    }

    // ---- Sounds ----

    private static PcmSound Tone(double hz, double seconds, int rate, int channels, double gain = 0.5)
    {
        int frames = (int)(seconds * rate);
        var samples = new short[frames * channels];
        for (int f = 0; f < frames; f++)
            for (int ch = 0; ch < channels; ch++)
                samples[f * channels + ch] = (short)(Math.Sin(2 * Math.PI * hz * f / rate) * gain * 32767);
        return new PcmSound(rate, channels, samples);
    }

    private static double Rms(short[] samples) => Math.Sqrt(samples.Average(s => (double)s * s));

    private static double Frequency(PcmSound sound)
    {
        int crossings = 0;
        int from = sound.Frames / 4, to = sound.Frames * 3 / 4;
        for (int f = from; f < to; f++)
            if (sound.Samples[f * sound.Channels] < 0 && sound.Samples[(f + 1) * sound.Channels] >= 0) crossings++;
        return crossings / ((double)(to - from) / sound.SampleRate);
    }

    private string WriteWav(string name, PcmSound sound)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllBytes(path, WavWriter.WritePcm16(sound.SampleRate, sound.Channels, sound.Samples));
        return path;
    }

    private SoundReplacer.Result Run(Dictionary<string, byte[]> originals, SoundReplacer.Options options) =>
        new SoundReplacer().Run(originals.Keys.ToList(), options, Path.Combine(_root, "out_" + Guid.NewGuid().ToString("N")),
            p => originals[p], null, CancellationToken.None);

    private byte[] MakeXwm(double seconds)
    {
        string wav = WriteWav("src_" + Guid.NewGuid().ToString("N") + ".wav", Tone(300, seconds, 44100, 1));
        var result = Run(new() { ["a.xwm"] = Array.Empty<byte>() }, new SoundReplacer.Options(wav, 44100, 1, false));
        Assert.Empty(result.Failures);
        return File.ReadAllBytes(result.Files[0].Source);
    }

    private static byte[] MakeFuz(byte[] lip, byte[] xwm)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("FUZE")); w.Write(1); w.Write(lip.Length); w.Write(lip); w.Write(xwm);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(44100, 2)]
    [InlineData(48000, 2)]
    [InlineData(22050, 1)]
    public void Sound_file_becomes_a_playable_xwm(int rate, int channels)
    {
        string wav = WriteWav("tone.wav", Tone(440, 2, 48000, 2));
        var result = Run(new() { ["sound/fx/shot.xwm"] = Array.Empty<byte>() }, new SoundReplacer.Options(wav, rate, channels, false));

        Assert.Empty(result.Failures);
        var decoded = XwmaFile.Decode(File.ReadAllBytes(result.Files[0].Source));
        Assert.True(decoded.Ok, decoded.Error);
        Assert.Equal(rate, decoded.SampleRate);
        Assert.Equal(channels, decoded.Channels);
        Assert.InRange(decoded.DurationSeconds, 1.9, 2.2);
        Assert.InRange(Frequency(new PcmSound(rate, channels, decoded.Pcm)), 435, 445);
        Assert.InRange(Rms(decoded.Pcm), 8000, 14000);
    }

    [Fact]
    public void Silence_keeps_each_length_and_shares_identical_files()
    {
        byte[] shortSound = MakeXwm(0.4), longSound = MakeXwm(3);
        var result = Run(new() { ["a.xwm"] = shortSound, ["b.xwm"] = shortSound, ["c.xwm"] = longSound },
            new SoundReplacer.Options(null, 44100, 1, false));

        Assert.Empty(result.Failures);
        var byPath = result.Files.ToDictionary(f => f.Path, f => f.Source);
        Assert.Equal(byPath["a.xwm"], byPath["b.xwm"]);
        foreach (var (path, original) in new[] { ("a.xwm", shortSound), ("c.xwm", longSound) })
        {
            byte[] silent = File.ReadAllBytes(byPath[path]);
            Assert.All(XwmaFile.Decode(silent).Pcm, s => Assert.Equal(0, s));
            Assert.InRange(PcmSound.HeaderDuration(silent) - PcmSound.HeaderDuration(original), -0.001, 0.1);
        }
    }

    [Fact]
    public void Voice_file_keeps_its_lip_sync()
    {
        byte[] lip = Enumerable.Range(0, 333).Select(i => (byte)i).ToArray();
        byte[] original = MakeFuz(lip, MakeXwm(1));
        var result = Run(new() { ["sound/voice/line.fuz"] = original }, new SoundReplacer.Options(null, 44100, 1, false));

        byte[] replaced = File.ReadAllBytes(Assert.Single(result.Files).Source);
        var info = FuzFile.Parse(replaced);
        Assert.Equal(lip, replaced.AsSpan(12, info.LipLength).ToArray());
        var decoded = FuzFile.Decode(replaced, out _);
        Assert.True(decoded.Ok, decoded.Error);
        Assert.All(decoded.Pcm, s => Assert.Equal(0, s));
    }

    [Fact]
    public void Match_length_trims_long_sounds_and_leaves_short_ones()
    {
        string wav = WriteWav("two.wav", Tone(440, 2, 44100, 1));
        byte[] one = WavWriter.WritePcm16(44100, 1, Tone(300, 1, 44100, 1).Samples);
        byte[] five = WavWriter.WritePcm16(44100, 1, Tone(300, 5, 44100, 1).Samples);
        var result = Run(new() { ["one.wav"] = one, ["five.wav"] = five }, new SoundReplacer.Options(wav, 44100, 1, true));
        var length = result.Files.ToDictionary(f => f.Path, f => PcmSound.FromWav(File.ReadAllBytes(f.Source))!.Duration);
        Assert.Equal(1, length["one.wav"], 3);
        Assert.Equal(2, length["five.wav"], 3);
    }

    [Fact]
    public void One_damaged_original_does_not_stop_the_rest()
    {
        var result = Run(new() { ["bad.fuz"] = new byte[] { 1, 2, 3 }, ["good.xwm"] = MakeXwm(0.5), ["x.mp3"] = new byte[4] },
            new SoundReplacer.Options(null, 44100, 1, false));
        Assert.Equal("good.xwm", Assert.Single(result.Files).Path);
        Assert.Equal(2, result.Failures.Count);
    }

    [Fact]
    public void Resampling_keeps_pitch_and_removes_what_no_longer_fits()
    {
        var tone = Tone(1000, 1, 48000, 1).Convert(44100, 2);
        Assert.Equal(44100, tone.Frames);
        Assert.InRange(Frequency(tone), 995, 1005);
        Assert.InRange(Rms(tone.Samples), 11000, 12000);
        Assert.True(Rms(Tone(15000, 1, 48000, 1).Convert(22050, 1).Samples) < 60);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    [InlineData(3)]
    public void Volume_scales_a_sound_that_has_room(double volume)
    {
        var quiet = Tone(440, 1, 44100, 2);
        quiet = quiet with { Samples = quiet.Samples.Select(s => (short)(s / 4)).ToArray() };
        string wav = WriteWav("quiet.wav", quiet);
        var result = Run(new() { ["a.wav"] = Array.Empty<byte>() }, new SoundReplacer.Options(wav, 44100, 2, false, volume));
        var changed = PcmSound.FromWav(File.ReadAllBytes(Assert.Single(result.Files).Source))!;
        Assert.Equal(volume, Rms(changed.Samples) / Rms(quiet.Samples), 2);
    }

    [Fact]
    public void Boosting_a_loud_sound_limits_the_peaks_without_crackle()
    {
        // Half a second quiet, half a second at full volume, then quiet again.
        var loud = Tone(440, 1.5, 44100, 1);
        double top = loud.Samples.Max(s => Math.Abs((int)s));
        double Level(int i) => i >= 22050 && i < 44100 ? 32700 : 3000;
        loud = loud with { Samples = loud.Samples.Select((s, i) => (short)(s / top * Level(i))).ToArray() };
        short[] boosted = loud.WithVolume(3).Samples;

        Assert.InRange(boosted.Max(s => Math.Abs((int)s)), 31000, 32001);
        Assert.Equal(3, Rms(boosted[..20000]) / Rms(loud.Samples[..20000]), 2);
        Assert.InRange(Rms(boosted[64000..]) / Rms(loud.Samples[64000..]), 2.9, 3.01);

        // A clean limited tone is still the same tone, only at another level. Clipping would leave a remainder.
        short[] a = boosted[30000..40000], b = loud.Samples[30000..40000];
        double scale = a.Zip(b, (x, y) => (double)x * y).Sum() / b.Sum(y => (double)y * y);
        double error = Math.Sqrt(a.Zip(b, (x, y) => Math.Pow(x - y * scale, 2)).Average());
        Assert.True(error / Rms(a) < 0.01, $"distortion {error / Rms(a):P2}");
    }

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(44100, 2)]
    [InlineData(48000, 2)]
    [InlineData(22050, 1)]
    public void Volume_only_keeps_the_sound_its_format_and_its_lip_sync(int rate, int channels)
    {
        var quiet = Tone(440, 2, rate, channels);
        quiet = quiet with { Samples = quiet.Samples.Select(s => (short)(s / 4)).ToArray() };
        string wav = WriteWav("quiet.wav", quiet);
        var made = Run(new() { ["a.xwm"] = Array.Empty<byte>() }, new SoundReplacer.Options(wav, rate, channels, false));
        byte[] xwm = File.ReadAllBytes(made.Files[0].Source), lip = { 9, 8, 7, 6, 5 };

        var result = Run(new() { ["a.xwm"] = xwm, ["b.fuz"] = MakeFuz(lip, xwm), ["c.wav"] = File.ReadAllBytes(wav) },
            new SoundReplacer.Options(null, 48000, 1, true, 2, VolumeOnly: true));

        Assert.Empty(result.Failures);
        var files = result.Files.ToDictionary(f => f.Path, f => File.ReadAllBytes(f.Source));
        var fuz = FuzFile.Parse(files["b.fuz"]);
        Assert.Equal(lip, files["b.fuz"].AsSpan(12, fuz.LipLength).ToArray());
        double before = Rms(XwmaFile.Decode(xwm).Pcm);
        foreach (byte[] changed in new[] { files["a.xwm"], FuzFile.GetAudioBytes(files["b.fuz"], fuz) })
        {
            var decoded = XwmaFile.Decode(changed);
            Assert.True(decoded.Ok, decoded.Error);
            Assert.Equal((rate, channels), (decoded.SampleRate, decoded.Channels));
            Assert.Equal(PcmSound.HeaderBitrate(xwm), PcmSound.HeaderBitrate(changed));
            Assert.InRange(Rms(decoded.Pcm) / before, 1.9, 2.1);
            Assert.InRange(Frequency(new PcmSound(rate, channels, decoded.Pcm)), 435, 445);
            Assert.InRange(PcmSound.HeaderDuration(changed) - PcmSound.HeaderDuration(xwm), -0.0001, 0.1);
        }
        var plain = PcmSound.FromWav(files["c.wav"])!;
        Assert.Equal((rate, channels, quiet.Frames), (plain.SampleRate, plain.Channels, plain.Frames));
        Assert.Equal(2, Rms(plain.Samples) / Rms(quiet.Samples), 2);
    }

    [Fact]
    public void Sounds_replaced_in_a_workspace_folder_end_up_in_the_saved_mod()
    {
        string folder = Path.Combine(_root, "SeventySix - Sounds02");
        string[] paths = { "sound/fx/a1.xwm", "sound/fx/a2.xwm", "sound/fx/c1.xwm", "sound/fx/i1.xwm" };
        byte[] original = MakeXwm(1);
        foreach (string path in paths)
        {
            string file = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, original);
        }

        // The same reader the app uses for sounds in a workspace folder.
        var read = typeof(F76ManagerApp.Form1).GetMethod("ReadPreviewFolderFile",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        SoundReplacer.Result Swap(double hz, params string[] targets)
        {
            string wav = WriteWav($"tone{hz}.wav", Tone(hz, 3, 44100, 1));
            return new SoundReplacer().Run(targets, new SoundReplacer.Options(wav, 44100, 1, true), Path.Combine(_root, $"swap{hz}"),
                p => (byte[])read.Invoke(null, new object[] { folder, p })!, null, CancellationToken.None);
        }
        var first = Swap(600, paths[0], paths[1]);
        var second = Swap(900, paths[2]);
        Assert.Empty(first.Failures.Concat(second.Failures));

        string output = Path.Combine(_root, "bundles"), log = "";
        using var done = new ManualResetEventSlim();
        var bundles = new BundleManager(_ => { }, (_, _) => { }, (_, _) => { }, (_, _) => { },
            error => { log += error; done.Set(); }, outputDirProvider: () => output);
        bundles.CreateBundle("Test", new List<string>(), new List<string> { folder }, null, null,
            first.Files.Concat(second.Files).Select(f => new Ba2Replacement { Archive = folder, Path = f.Path, Source = f.Source }).ToList(),
            "0", "Auto", _ => done.Set());
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)));
        Assert.Equal("", log);

        string ba2 = Path.Combine(output, "Test.ba2");
        Assert.Equal(paths.Length, BA2Utility.ListEntries(ba2).Entries.Count);
        foreach (var (path, hz) in paths.Zip(new[] { 600.0, 600, 900, 300 }))
        {
            var sound = XwmaFile.Decode(BA2Utility.ReadEntryBytes(ba2, path));
            Assert.True(sound.Ok, sound.Error);
            Assert.InRange(Frequency(new PcmSound(44100, 1, sound.Pcm)), hz - 5, hz + 5);
            Assert.InRange(sound.DurationSeconds, 0.9, 1.2);
        }
    }

    [Fact]
    public void Unreadable_source_gives_an_error()
    {
        string path = Path.Combine(_root, "fake.mp3");
        File.WriteAllText(path, "not a sound");
        Assert.ThrowsAny<Exception>(() => new SoundReplacer().DecodeSource(path, _root));
    }
}
