using System.IO;
using System.Runtime.InteropServices;

namespace F76ManagerApp.Managers
{
    /// <summary>
    /// Decodes a sound file to PCM16 with the codecs that ship with Windows (MP3, M4A/AAC, WMA,
    /// FLAC, OGG and the less common WAV types), so no ffmpeg has to be bundled.
    /// </summary>
    internal static class MediaFoundationDecoder
    {
        private const int MfVersion = 0x00020070;
        private const int FirstAudioStream = unchecked((int)0xFFFFFFFD);
        private const int EndOfStream = 0x2;
        private const int StreamError = 0x1;

        private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid BitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid NumChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid SamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid AudioMajor = new("73647561-0000-0010-8000-00aa00389b71");
        private static readonly Guid PcmSubtype = new("00000001-0000-0010-8000-00aa00389b71");

        public static PcmSound Decode(string path, long maxSamples)
        {
            Check(MFStartup(MfVersion, 0));
            IMFSourceReader? reader = null;
            IMFMediaType? wanted = null, actual = null;
            try
            {
                Check(MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader));
                Check(MFCreateMediaType(out wanted));
                Guid key = MajorType, value = AudioMajor;
                Check(wanted.SetGUID(ref key, ref value));
                key = SubType; value = PcmSubtype;
                Check(wanted.SetGUID(ref key, ref value));
                key = BitsPerSample;
                Check(wanted.SetUINT32(ref key, 16));
                Check(reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, wanted));
                Check(reader.GetCurrentMediaType(FirstAudioStream, out actual));
                key = NumChannels;
                Check(actual.GetUINT32(ref key, out int channels));
                key = SamplesPerSecond;
                Check(actual.GetUINT32(ref key, out int sampleRate));
                key = BitsPerSample;
                Check(actual.GetUINT32(ref key, out int bits));
                if (channels <= 0 || sampleRate <= 0 || bits != 16)
                    throw new InvalidDataException("Unexpected decoded audio format.");

                using var pcm = new MemoryStream();
                while (true)
                {
                    Check(reader.ReadSample(FirstAudioStream, 0, out _, out int flags, out _, out IMFSample? sample));
                    if (sample != null)
                    {
                        try { AppendSample(sample, pcm); }
                        finally { Marshal.ReleaseComObject(sample); }
                    }
                    if (pcm.Length / 2 > maxSamples)
                        throw new InvalidDataException("The sound file is too long.");
                    if ((flags & StreamError) != 0)
                        throw new InvalidDataException("The sound file is damaged.");
                    if ((flags & EndOfStream) != 0) break;
                }

                var samples = new short[pcm.Length / 2];
                Buffer.BlockCopy(pcm.GetBuffer(), 0, samples, 0, samples.Length * 2);
                return new PcmSound(sampleRate, channels, samples);
            }
            finally
            {
                if (actual != null) Marshal.ReleaseComObject(actual);
                if (wanted != null) Marshal.ReleaseComObject(wanted);
                if (reader != null) Marshal.ReleaseComObject(reader);
                MFShutdown();
            }
        }

        private static void AppendSample(IMFSample sample, MemoryStream target)
        {
            Check(sample.ConvertToContiguousBuffer(out IMFMediaBuffer buffer));
            try
            {
                Check(buffer.Lock(out IntPtr data, out _, out int length));
                try
                {
                    var bytes = new byte[length];
                    Marshal.Copy(data, bytes, 0, length);
                    target.Write(bytes, 0, length);
                }
                finally { buffer.Unlock(); }
            }
            finally { Marshal.ReleaseComObject(buffer); }
        }

        private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(int version, int flags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType type);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

        // Only the methods used here are declared properly. The placeholders keep the COM slot order.
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32(ref Guid key, out int value);
            void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
            void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
            void SetItem(); void DeleteItem(); void DeleteAllItems();
            [PreserveSig] int SetUINT32(ref Guid key, int value);
            void SetUINT64(); void SetDouble();
            [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32();
            void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
            void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
            void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64();
            void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown();
            void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime();
            void GetSampleDuration(); void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
        }

        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr data, out int maxLength, out int currentLength);
            [PreserveSig] int Unlock();
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            void GetStreamSelection(); void SetStreamSelection(); void GetNativeMediaType();
            [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType type);
            [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
            void SetCurrentPosition();
            [PreserveSig] int ReadSample(int stream, int controlFlags, out int actualStream, out int flags, out long timestamp, out IMFSample? sample);
        }
    }
}
