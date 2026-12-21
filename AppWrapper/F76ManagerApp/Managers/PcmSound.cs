using System.Buffers.Binary;

namespace F76ManagerApp.Managers
{
    /// <summary>Interleaved 16-bit sound data plus the conversions the sound replacer needs.</summary>
    internal sealed record PcmSound(int SampleRate, int Channels, short[] Samples)
    {
        private const int HalfTaps = 32;
        private const double PeakLimit = 32000;

        public int Frames => Channels > 0 ? Samples.Length / Channels : 0;
        public double Duration => SampleRate > 0 ? (double)Frames / SampleRate : 0;

        public static PcmSound Silence(int sampleRate, int channels, int frames) =>
            new(sampleRate, channels, new short[(long)frames * channels]);

        public PcmSound Convert(int sampleRate, int channels) => Remix(channels).Resample(sampleRate);

        /// <summary>Cuts the sound to a length, with a 5 ms fade so the cut does not click.</summary>
        public PcmSound Trim(int frames)
        {
            if (frames >= Frames) return this;
            frames = Math.Max(1, frames);
            var cut = new short[frames * Channels];
            Array.Copy(Samples, cut, cut.Length);
            int fade = Math.Min(frames, SampleRate / 200);
            for (int i = 0; i < fade; i++)
                for (int ch = 0; ch < Channels; ch++)
                {
                    int at = (frames - 1 - i) * Channels + ch;
                    cut[at] = (short)(cut[at] * i / fade);
                }
            return this with { Samples = cut };
        }

        /// <summary>Adds silence at the end until the sound has this many frames.</summary>
        public PcmSound PadTo(int frames)
        {
            if (frames <= Frames) return this;
            var padded = new short[(long)frames * Channels];
            Samples.CopyTo(padded, 0);
            return this with { Samples = padded };
        }

        /// <summary>
        /// Makes the sound louder or quieter. When a boost would overload the peaks, only the moments
        /// around them are turned down, so loud sounds do not crackle.
        /// </summary>
        public PcmSound WithVolume(double volume)
        {
            int frames = Frames;
            if (volume == 1 || frames == 0) return this;

            var gain = new float[frames];
            bool limited = false;
            for (int f = 0; f < frames; f++)
            {
                int peak = 0;
                for (int ch = 0; ch < Channels; ch++) peak = Math.Max(peak, Math.Abs((int)Samples[f * Channels + ch]));
                double loudest = peak * volume;
                gain[f] = loudest > PeakLimit ? (float)(PeakLimit / loudest) : 1f;
                limited |= gain[f] < 1f;
            }
            if (limited) SmoothLimiter(gain, Math.Max(1, SampleRate / 400), SampleRate * 0.08);

            var output = new short[Samples.Length];
            for (int i = 0; i < output.Length; i++)
                output[i] = ToPcm((float)(Samples[i] * volume * gain[i / Channels]));
            return this with { Samples = output };
        }

        // Turns the per-frame limits into a smooth curve that never rises above any of them:
        // the lowest limit within reach, then a slow recovery, then an average over the same reach.
        private static void SmoothLimiter(float[] gain, int reach, double releaseFrames)
        {
            int n = gain.Length;
            var lowest = new float[n];
            var window = new LinkedList<int>();
            for (int f = 0, next = 0; f < n; f++)
            {
                for (; next < n && next <= f + reach; next++)
                {
                    while (window.Count > 0 && gain[window.Last!.Value] >= gain[next]) window.RemoveLast();
                    window.AddLast(next);
                }
                while (window.First!.Value < f - reach) window.RemoveFirst();
                lowest[f] = gain[window.First.Value];
            }

            float recovery = (float)(1 - Math.Exp(-1 / releaseFrames));
            for (int f = 1; f < n; f++)
                lowest[f] = Math.Min(lowest[f], lowest[f - 1] + (1 - lowest[f - 1]) * recovery);

            double sum = 0;
            int from = 0, to = 0;
            for (int f = 0; f < n; f++)
            {
                while (to < n && to <= f + reach) sum += lowest[to++];
                while (from < f - reach) sum -= lowest[from++];
                gain[f] = (float)(sum / (to - from));
            }
        }

        private PcmSound Remix(int channels)
        {
            if (channels == Channels) return this;
            int frames = Frames;
            var mixed = new short[frames * channels];
            for (int f = 0; f < frames; f++)
            {
                float left, right;
                int at = f * Channels;
                if (Channels == 1)
                {
                    left = right = Samples[at];
                }
                else
                {
                    left = Samples[at];
                    right = Samples[at + 1];
                    float weight = 1f;
                    // Surround order is front left/right, centre, bass, then left/right pairs.
                    for (int ch = 2; ch < Channels; ch++)
                    {
                        float s = Samples[at + ch] * 0.707f;
                        if (ch == 2) { left += s; right += s; weight += 0.707f; }
                        else if (ch == 3 && Channels >= 6) continue;
                        else if (ch % 2 == 0) { left += s; weight += 0.707f; }
                        else right += s;
                    }
                    left /= weight;
                    right /= weight;
                }

                if (channels == 1) mixed[f] = ToPcm((left + right) * 0.5f);
                else
                {
                    mixed[f * 2] = ToPcm(left);
                    mixed[f * 2 + 1] = ToPcm(right);
                }
            }
            return new PcmSound(SampleRate, channels, mixed);
        }

        private PcmSound Resample(int sampleRate)
        {
            int frames = Frames;
            if (sampleRate == SampleRate || frames == 0) return this with { SampleRate = sampleRate };

            int gcd = (int)System.Numerics.BigInteger.GreatestCommonDivisor(sampleRate, SampleRate);
            int phases = sampleRate / gcd, step = SampleRate / gcd;
            double cutoff = Math.Min(1.0, (double)sampleRate / SampleRate) * 0.96;
            int half = (int)Math.Ceiling(HalfTaps / cutoff), taps = half * 2;
            var filters = new float[phases][];

            int outFrames = (int)Math.Max(1, (long)frames * phases / step);
            var output = new short[outFrames * Channels];
            for (int o = 0; o < outFrames; o++)
            {
                long position = (long)o * step;
                int centre = (int)(position / phases), phase = (int)(position % phases);
                float[] filter = filters[phase] ??= BuildFilter((double)phase / phases, half, cutoff);
                int first = centre - half + 1;
                for (int ch = 0; ch < Channels; ch++)
                {
                    float sum = 0;
                    for (int t = 0; t < taps; t++)
                    {
                        int at = first + t;
                        if ((uint)at < (uint)frames) sum += Samples[at * Channels + ch] * filter[t];
                    }
                    output[o * Channels + ch] = ToPcm(sum);
                }
            }
            return new PcmSound(sampleRate, Channels, output);
        }

        private static float[] BuildFilter(double fraction, int half, double cutoff)
        {
            var filter = new float[half * 2];
            double total = 0;
            for (int t = 0; t < filter.Length; t++)
            {
                double x = t - half + 1 - fraction;
                double sinc = x == 0 ? 1 : Math.Sin(Math.PI * x * cutoff) / (Math.PI * x * cutoff);
                double w = x / half;
                double window = Math.Abs(w) >= 1 ? 0 : 0.42 + 0.5 * Math.Cos(Math.PI * w) + 0.08 * Math.Cos(2 * Math.PI * w);
                filter[t] = (float)(sinc * window);
                total += filter[t];
            }
            for (int t = 0; t < filter.Length; t++) filter[t] = (float)(filter[t] / total);
            return filter;
        }

        private static short ToPcm(float value) => (short)Math.Clamp(MathF.Round(value), short.MinValue, short.MaxValue);

        /// <summary>Reads plain PCM and float WAV files. Returns null for any other WAV codec.</summary>
        public static PcmSound? FromWav(byte[] data)
        {
            if (!TryReadWavHeader(data, out var wav)) return null;
            int width = wav.Bits / 8;
            bool isFloat = wav.Tag == 3;
            if (wav.Tag is not (1 or 3) || (isFloat ? width is not (4 or 8) : width is not (1 or 2 or 3 or 4))) return null;

            int count = wav.DataLength / width / wav.Channels * wav.Channels;
            var samples = new short[count];
            for (int i = 0; i < count; i++)
            {
                var s = data.AsSpan(wav.DataOffset + i * width, width);
                samples[i] = isFloat
                    ? ToPcm((float)(width == 4 ? BinaryPrimitives.ReadSingleLittleEndian(s) : BinaryPrimitives.ReadDoubleLittleEndian(s)) * 32767f)
                    : width switch
                    {
                        1 => (short)((s[0] - 128) << 8),
                        _ => BinaryPrimitives.ReadInt16LittleEndian(s[(width - 2)..])
                    };
            }
            return new PcmSound(wav.SampleRate, wav.Channels, samples);
        }

        /// <summary>Length of a WAV or XWM file in seconds, read from its header. Returns 0 when unknown.</summary>
        public static double HeaderDuration(byte[] data)
        {
            if (!TryReadWavHeader(data, out var wav)) return 0;
            if (wav.DecodedBytes > 0) return (double)wav.DecodedBytes / (wav.SampleRate * wav.Channels * 2);
            return wav.ByteRate > 0 ? (double)wav.DataLength / wav.ByteRate : 0;
        }

        /// <summary>Bits per second of a WAV or XWM file, read from its header. Returns 0 when unknown.</summary>
        public static int HeaderBitrate(byte[] data) => TryReadWavHeader(data, out var wav) ? wav.ByteRate * 8 : 0;

        private record struct WavHeader(int Tag, int Channels, int SampleRate, int ByteRate, int Bits, long DecodedBytes, int DataOffset, int DataLength);

        private static bool TryReadWavHeader(byte[] data, out WavHeader header)
        {
            header = default;
            if (data.Length < 20 || !data.AsSpan(0, 4).SequenceEqual("RIFF"u8)) return false;
            long pos = 12;
            while (pos + 8 <= data.Length)
            {
                var id = data.AsSpan((int)pos, 4);
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)pos + 4));
                int body = (int)pos + 8;
                int available = (int)Math.Min(size, data.Length - body);
                if (id.SequenceEqual("fmt "u8) && available >= 16)
                {
                    var f = data.AsSpan(body, available);
                    int tag = BinaryPrimitives.ReadUInt16LittleEndian(f);
                    if (tag == 0xFFFE && available >= 26) tag = BinaryPrimitives.ReadUInt16LittleEndian(f[24..]);
                    header.Tag = tag;
                    header.Channels = BinaryPrimitives.ReadUInt16LittleEndian(f[2..]);
                    header.SampleRate = BinaryPrimitives.ReadInt32LittleEndian(f[4..]);
                    header.ByteRate = BinaryPrimitives.ReadInt32LittleEndian(f[8..]);
                    header.Bits = BinaryPrimitives.ReadUInt16LittleEndian(f[14..]);
                }
                else if (id.SequenceEqual("dpds"u8) && available >= 4)
                {
                    header.DecodedBytes = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(body + available / 4 * 4 - 4));
                }
                else if (id.SequenceEqual("data"u8))
                {
                    header.DataOffset = body;
                    header.DataLength = available;
                    break;
                }
                pos = (long)body + size + (size & 1);
            }
            return header.DataOffset > 0 && header.Channels > 0 && header.SampleRate > 0;
        }
    }
}
