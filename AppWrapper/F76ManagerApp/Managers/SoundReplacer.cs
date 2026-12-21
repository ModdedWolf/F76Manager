using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using WmaDecoder;

namespace F76ManagerApp.Managers
{
    /// <summary>
    /// Converts one sound (or silence) into the format each chosen BA2 sound needs, or changes the volume
    /// of the sounds themselves. The results are written to a staging folder and packed later as normal
    /// replacement files.
    /// </summary>
    internal sealed class SoundReplacer
    {
        public const int MaxSourceMinutes = 30;
        public const double MinVolume = 0.1, MaxVolume = 3;
        private const int EncodeTimeoutMs = 120_000;
        private const double DefaultSilenceSeconds = 10;

        public static readonly string[] SourceExtensions =
            { ".wav", ".mp3", ".ogg", ".flac", ".m4a", ".aac", ".wma", ".xwm", ".fuz" };

        public sealed record Options(string? SourcePath, int SampleRate, int Channels, bool MatchLength, double Volume = 1, bool VolumeOnly = false)
        {
            public bool Silent => SourcePath == null && !VolumeOnly;
        }

        public sealed record Output(string Path, string Source);
        public sealed record Failure(string Path, string Error);
        public sealed record Result(IReadOnlyList<Output> Files, IReadOnlyList<Failure> Failures);

        private readonly Action<string>? _log;
        private readonly string _encoder;

        public SoundReplacer(Action<string>? log = null, string? encoderPath = null)
        {
            _log = log;
            _encoder = encoderPath ?? System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tools", "xWMAEncode", "xWMAEncode.exe");
        }

        public static bool CanReplace(string path) =>
            System.IO.Path.GetExtension(path).ToLowerInvariant() is ".xwm" or ".fuz" or ".wav";

        /// <param name="readOriginal">Returns the bytes of the sound being replaced.</param>
        public Result Run(IReadOnlyList<string> paths, Options options, string stagingDir,
            Func<string, byte[]> readOriginal, Action<int>? progress, CancellationToken cancel)
        {
            Directory.CreateDirectory(stagingDir);
            double volume = Math.Clamp(options.Volume, MinVolume, MaxVolume);
            PcmSound? source = options.SourcePath == null
                ? null
                : DecodeSource(options.SourcePath!, stagingDir).Convert(options.SampleRate, options.Channels)
                    .WithVolume(volume);

            // Targets that need identical audio share one converted file.
            var converted = new ConcurrentDictionary<(bool Wav, int Frames), Lazy<string>>();
            var outputs = new Output?[paths.Count];
            var failures = new ConcurrentBag<Failure>();
            int done = 0;

            var parallel = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
                CancellationToken = cancel
            };
            Parallel.For(0, paths.Count, parallel, i =>
            {
                string path = paths[i];
                try
                {
                    outputs[i] = new Output(path, options.VolumeOnly
                        ? ChangeVolume(path, i, volume, stagingDir, readOriginal)
                        : ConvertTarget(path, i, source, options, stagingDir, readOriginal, converted));
                }
                catch (Exception ex)
                {
                    _log?.Invoke($"[SOUND] Could not replace {path}: {ex.Message}");
                    failures.Add(new Failure(path, ex.Message));
                }
                progress?.Invoke(Interlocked.Increment(ref done));
            });
            return new Result(outputs.OfType<Output>().ToList(), failures.ToList());
        }

        private string ConvertTarget(string path, int index, PcmSound? source, Options options, string stagingDir,
            Func<string, byte[]> readOriginal, ConcurrentDictionary<(bool, int), Lazy<string>> converted)
        {
            if (!CanReplace(path)) throw new NotSupportedException("This sound type cannot be replaced.");
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            bool isFuz = ext == ".fuz", isWav = ext == ".wav";
            bool matchLength = options.Silent || options.MatchLength;

            byte[]? original = isFuz || matchLength ? readOriginal(path) : null;
            FuzInfo? fuz = isFuz ? FuzFile.Parse(original!) : null;

            int frames = source?.Frames ?? 0;
            if (matchLength)
            {
                double seconds = PcmSound.HeaderDuration(fuz == null ? original! : FuzFile.GetAudioBytes(original!, fuz));
                if (source == null)
                    frames = (int)Math.Round(Math.Clamp(seconds > 0 ? seconds : DefaultSilenceSeconds, 0.05, MaxSourceMinutes * 60) * options.SampleRate);
                else if (seconds > 0)
                    frames = Math.Min(frames, Math.Max(1, (int)Math.Round(seconds * options.SampleRate)));
            }

            string audio = converted.GetOrAdd((isWav, frames), key => new Lazy<string>(() =>
            {
                PcmSound pcm = source?.Trim(key.Item2) ?? PcmSound.Silence(options.SampleRate, options.Channels, key.Item2);
                return WriteAudio(pcm, key.Item1, stagingDir);
            })).Value;
            return fuz == null ? audio : WriteFuz(original!, fuz, audio, index, stagingDir);
        }

        /// <summary>Makes a sound louder or quieter and keeps its own format and quality.</summary>
        private string ChangeVolume(string path, int index, double volume, string stagingDir, Func<string, byte[]> readOriginal)
        {
            if (!CanReplace(path)) throw new NotSupportedException("This sound type cannot be replaced.");
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            byte[] original = readOriginal(path);
            FuzInfo? fuz = ext == ".fuz" ? FuzFile.Parse(original) : null;
            byte[] audio = fuz == null ? original : FuzFile.GetAudioBytes(original, fuz);

            bool isWav = ext == ".wav";
            PcmSound sound = CheckDecoded(isWav ? DecodeWav(audio, stagingDir) : DecodeXwm(audio, stagingDir));
            if (!isWav && sound.Channels > 2)
                throw new NotSupportedException("The volume of surround sounds cannot be changed.");

            // The decoder can round off the last few milliseconds. Put them back so the length stays the same.
            int frames = (int)Math.Round(PcmSound.HeaderDuration(audio) * sound.SampleRate);
            string changed = WriteAudio(sound.WithVolume(volume).PadTo(frames), isWav, stagingDir, PcmSound.HeaderBitrate(audio));
            return fuz == null ? changed : WriteFuz(original, fuz, changed, index, stagingDir);
        }

        private static string WriteFuz(byte[] original, FuzInfo fuz, string xwmPath, int index, string stagingDir)
        {
            string fuzPath = System.IO.Path.Combine(stagingDir, $"voice_{index}.fuz");
            File.WriteAllBytes(fuzPath, BuildFuz(original, fuz, File.ReadAllBytes(xwmPath)));
            return fuzPath;
        }

        /// <summary>Keeps the header and lip-sync data of the original voice file and swaps the audio.</summary>
        internal static byte[] BuildFuz(byte[] original, FuzInfo info, byte[] xwm)
        {
            var result = new byte[info.AudioOffset + xwm.Length];
            Buffer.BlockCopy(original, 0, result, 0, info.AudioOffset);
            Buffer.BlockCopy(xwm, 0, result, info.AudioOffset, xwm.Length);
            return result;
        }

        private string WriteAudio(PcmSound pcm, bool asWav, string stagingDir, int originalBitrate = 0)
        {
            string name = "sound_" + Guid.NewGuid().ToString("N");
            string wavPath = System.IO.Path.Combine(stagingDir, name + ".wav");
            File.WriteAllBytes(wavPath, WavWriter.WritePcm16(pcm.SampleRate, pcm.Channels, pcm.Samples));
            if (asWav) return wavPath;

            string xwmPath = System.IO.Path.Combine(stagingDir, name + ".xwm");
            RunEncoder(stagingDir, $"-b {BitrateFor(pcm, originalBitrate)} {name}.wav {name}.xwm", xwmPath);
            File.Delete(wavPath);
            return xwmPath;
        }

        // Bitrates the encoder supports natively. Anything else makes it resample the sound.
        private static int[] BitratesFor(PcmSound pcm) => (pcm.SampleRate, pcm.Channels) switch
        {
            (22050 or 32000, 1) => new[] { 20000 },
            (22050, _) => new[] { 32000 },
            (32000, _) => new[] { 32000, 48000 },
            (_, 1) => new[] { 32000, 48000 },
            (44100, _) => new[] { 32000, 48000, 96000, 192000 },
            _ => new[] { 48000, 64000, 96000, 160000, 192000 }
        };

        /// <summary>The lowest bitrate that is no worse than the original, or a good default without one.</summary>
        private static int BitrateFor(PcmSound pcm, int originalBitrate)
        {
            int[] rates = BitratesFor(pcm);
            int wanted = originalBitrate > 0 ? originalBitrate : 96000;
            // Headers round the bitrate to whole bytes, so allow for a small difference.
            int match = rates.FirstOrDefault(rate => rate >= wanted - 500);
            return match > 0 ? match : rates[^1];
        }

        private void RunEncoder(string workDir, string args, string expectedFile)
        {
            if (!File.Exists(_encoder))
                throw new FileNotFoundException("xWMAEncode.exe is missing from the Tools folder.");
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _encoder,
                    Arguments = args,
                    WorkingDirectory = workDir, // plain file names avoid the tool's trouble with non-English paths
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            proc.Start();
            Task<string> stdout = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(EncodeTimeoutMs))
            {
                try { proc.Kill(); } catch { }
                throw new TimeoutException("xWMAEncode took too long.");
            }
            string output = (stdout.Result + " " + stderr.Result).Trim();
            if (proc.ExitCode != 0 || !File.Exists(expectedFile) || new FileInfo(expectedFile).Length == 0)
                throw new InvalidDataException($"xWMAEncode failed ({proc.ExitCode}): {output.Split('\n').Last().Trim()}");
        }

        public PcmSound DecodeSource(string path, string workDir)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".xwm" or ".fuz")
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (ext == ".fuz") bytes = FuzFile.GetAudioBytes(bytes, FuzFile.Parse(bytes));
                return CheckDecoded(DecodeXwm(bytes, workDir));
            }
            PcmSound? sound = ext == ".wav" && new FileInfo(path).Length < 1L << 30
                ? PcmSound.FromWav(File.ReadAllBytes(path))
                : null;
            return CheckDecoded(sound ?? DecodeWithWindows(path));
        }

        private static PcmSound CheckDecoded(PcmSound? sound)
        {
            if (sound == null || sound.Frames == 0) throw new InvalidDataException("The file has no sound in it.");
            if (sound.Duration > MaxSourceMinutes * 60) throw new InvalidDataException("The sound file is too long.");
            return sound;
        }

        private static PcmSound? DecodeWithWindows(string path) =>
            MediaFoundationDecoder.Decode(path, MaxSourceMinutes * 60L * 48000 * 2);

        private static PcmSound? DecodeWav(byte[] wav, string workDir)
        {
            if (PcmSound.FromWav(wav) is { } sound) return sound;
            string path = System.IO.Path.Combine(workDir, "original_" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                File.WriteAllBytes(path, wav);
                return DecodeWithWindows(path);
            }
            finally
            {
                try { File.Delete(path); } catch { }
            }
        }

        private PcmSound? DecodeXwm(byte[] xwm, string workDir)
        {
            if (PcmSound.HeaderDuration(xwm) > MaxSourceMinutes * 60)
                throw new InvalidDataException("The sound file is too long.");
            AudioDecodeResult decoded = XwmaFile.Decode(xwm);
            return decoded.Ok
                ? new PcmSound(decoded.SampleRate, decoded.Channels, decoded.Pcm)
                : DecodeWithEncoder(xwm, workDir);
        }

        // The encoder also unpacks XWM types the built-in decoder cannot read, such as WMA Pro.
        private PcmSound? DecodeWithEncoder(byte[] xwm, string workDir)
        {
            Directory.CreateDirectory(workDir);
            string name = "source_" + Guid.NewGuid().ToString("N");
            string input = System.IO.Path.Combine(workDir, name + ".xwm"), output = System.IO.Path.Combine(workDir, name + ".wav");
            try
            {
                File.WriteAllBytes(input, xwm);
                RunEncoder(workDir, $"{name}.xwm {name}.wav", output);
                return PcmSound.FromWav(File.ReadAllBytes(output));
            }
            finally
            {
                try { File.Delete(input); File.Delete(output); } catch { }
            }
        }
    }
}
