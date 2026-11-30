using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    public sealed class StealthShaderOptions
    {
        public float R { get; set; } = 1f;
        public float G { get; set; }
        public float B { get; set; }
        public float Intensity { get; set; } = 1f;
        public bool Outline { get; set; } = true;
        public int OutlineWidth { get; set; } = 7;
        public string Pattern { get; set; } = StealthPatterns.Solid;
    }

    public static class StealthPatterns
    {
        public const string Solid = "solid";
        public const string Damascus = "damascus";

        public static string Normalize(string? value) =>
            string.Equals(value?.Trim(), Damascus, StringComparison.OrdinalIgnoreCase) ? Damascus : Solid;
    }

    // Marks cloaked actors at refraction strength 0.25 in the Utility shaders, then recolors and outlines them in ISRefraction.
    public static class StealthShaderPatcher
    {
        public const string ShaderEntryPath = "shadersfx/shaders012.fxp";
        public const string RefractionGroup = "ISRefraction";
        public const string UtilityGroup = "Utility";
        public const int VisableStealthsMarkerCount = 9;
        public const string ArchiveName = EspBuilder.StealthShaderArchiveName;
        public const string CreationMarker = "f76manager:stealth-shader";

        private const uint BlobMarker = 0x11223344u;
        private const uint CloakLowBits = 0x3E75C28Fu;
        private const uint CloakHighBits = 0x3E851EB8u;
        private const uint MarkerBits = 0x3E800000u;
        private const uint ClampBits = 0x3DCCCCCDu;

        private static readonly HashSet<uint> MarkerDescriptors = new() { 0x06C1B000u, 0x16C5B000u, 0x1EC7B000u };

        public sealed class FxpGroup
        {
            public string Name { get; init; } = "";
            public uint Hash { get; init; }
            public int HeaderOffset { get; init; }
            public int NameOffset { get; init; }
            public int NameLength { get; init; }
            public int SizeFieldOffset { get; init; }
            public int BodyOffset { get; init; }
            public int BodySize { get; init; }
            public int EndOffset => BodyOffset + BodySize;
        }

        public sealed class BuildResult
        {
            public bool Ok { get; set; }
            public string? Error { get; set; }
            public string? OutputBa2 { get; set; }
            public string? VanillaSource { get; set; }
        }

        public readonly record struct ShaderBlob(int FrameStart, int SizeFieldOffset, int DxbcOffset, int DxbcSize, bool IsPixelShader)
        {
            public uint Descriptor(byte[] groupBody) =>
                SizeFieldOffset >= 0 && SizeFieldOffset + 12 <= DxbcOffset ? BitConverter.ToUInt32(groupBody, SizeFieldOffset + 8) : 0u;

            public bool FrameHasName(byte[] groupBody, string name) =>
                IndexOf(groupBody, Encoding.ASCII.GetBytes(name), FrameStart, DxbcOffset) >= 0;
        }

        public static List<FxpGroup> ParseGroups(byte[] fxp)
        {
            var list = new List<FxpGroup>();
            if (fxp == null || fxp.Length < 12) return list;
            int pos = 0;
            while (pos + 12 <= fxp.Length)
            {
                uint hash = BitConverter.ToUInt32(fxp, pos);
                int nameLen = BitConverter.ToInt32(fxp, pos + 4);
                if (nameLen <= 0 || nameLen > 256 || pos + 12 + nameLen > fxp.Length)
                    break;
                string name = Encoding.ASCII.GetString(fxp, pos + 8, nameLen).TrimEnd('\0');
                int sizeOff = pos + 8 + nameLen;
                int bodySize = BitConverter.ToInt32(fxp, sizeOff);
                int bodyOff = sizeOff + 4;
                if (bodySize < 0 || bodyOff + bodySize > fxp.Length)
                    break;
                list.Add(new FxpGroup
                {
                    Name = name,
                    Hash = hash,
                    HeaderOffset = pos,
                    NameOffset = pos + 8,
                    NameLength = nameLen,
                    SizeFieldOffset = sizeOff,
                    BodyOffset = bodyOff,
                    BodySize = bodySize
                });
                pos = bodyOff + bodySize;
            }
            return list;
        }

        public static byte[] RebuildFxp(byte[] source, IReadOnlyList<FxpGroup> groups, Func<FxpGroup, byte[]?>? bodyOverride = null)
        {
            using var ms = new MemoryStream(source.Length + 16384);
            foreach (var g in groups)
            {
                byte[] body = bodyOverride?.Invoke(g) ?? source.AsSpan(g.BodyOffset, g.BodySize).ToArray();
                ms.Write(BitConverter.GetBytes(g.Hash));
                ms.Write(BitConverter.GetBytes(g.NameLength));
                ms.Write(source, g.NameOffset, g.NameLength);
                ms.Write(BitConverter.GetBytes(body.Length));
                ms.Write(body, 0, body.Length);
            }
            return ms.ToArray();
        }

        public static string LoadShaderSource() => LoadEmbedded("F76ManagerApp.StealthShaderSource.hlsl");

        private static string LoadEmbedded(string name)
        {
            var asm = typeof(StealthShaderPatcher).Assembly;
            using var stream = asm.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Embedded shader source {name} is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        public static byte[] CompileMarkerPixelShader(bool clamped, bool withOffset = true)
        {
            var defines = new Dictionary<string, string>
            {
                ["MARKER_CLAMP"] = clamped ? "1" : "0",
                ["MARKER_OFFSET"] = withOffset ? "1" : "0"
            };
            return StripToGameLayout(HlslCompiler.Compile(
                LoadEmbedded("F76ManagerApp.StealthMarkerSource.hlsl"), "main", "ps_5_0", defines));
        }

        public static byte[] CompileMarkerFor(byte[] utilityBody, ShaderBlob stock, bool clamped)
        {
            byte[] stockIsgn = ChunkBytes(utilityBody, stock.DxbcOffset, stock.DxbcSize, "ISGN");
            foreach (bool withOffset in new[] { true, false })
            {
                if (clamped && !withOffset) continue;
                byte[] candidate = CompileMarkerPixelShader(clamped, withOffset);
                if (ChunkBytes(candidate, 0, candidate.Length, "ISGN").AsSpan().SequenceEqual(stockIsgn))
                    return candidate;
            }
            throw new InvalidOperationException("A refraction pixel shader in the game's shaders has an unexpected layout.");
        }

        private static byte[] ChunkBytes(byte[] data, int dxbc, int size, string fourcc)
        {
            int at = FindChunk(data, dxbc, size, fourcc);
            if (at < 0) return Array.Empty<byte>();
            return data.AsSpan(at + 8, BitConverter.ToInt32(data, at + 4)).ToArray();
        }

        public static byte[] CompilePixelShader(StealthShaderOptions options)
        {
            float intensity = options.Intensity <= 0 ? 1f : options.Intensity;
            int width = Math.Clamp(options.OutlineWidth, 1, 7);
            static string F(float v) => Math.Clamp(v, 0f, 64f).ToString("0.0#####", System.Globalization.CultureInfo.InvariantCulture);

            var defines = new Dictionary<string, string>
            {
                ["STEALTH_R"] = F(options.R),
                ["STEALTH_G"] = F(options.G),
                ["STEALTH_B"] = F(options.B),
                ["STEALTH_RIM"] = F(intensity),
                ["STEALTH_OUTLINE"] = options.Outline ? "1" : "0",
                ["STEALTH_OUTLINE_PX"] = width.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["STEALTH_DAMASCUS"] = StealthPatterns.Normalize(options.Pattern) == StealthPatterns.Damascus ? "1" : "0"
            };
            return StripToGameLayout(HlslCompiler.Compile(LoadShaderSource(), "main", "ps_5_0", defines));
        }

        public static byte[] StripToGameLayout(byte[] dxbc)
        {
            string[] keep = { "ISGN", "OSGN", "SHEX" };
            var chunks = new List<byte[]>();
            foreach (var fourcc in keep)
            {
                int at = FindChunk(dxbc, 0, dxbc.Length, fourcc);
                if (at < 0) throw new InvalidOperationException($"Compiled shader is missing {fourcc}.");
                int len = BitConverter.ToInt32(dxbc, at + 4);
                chunks.Add(dxbc.AsSpan(at, 8 + len).ToArray());
            }

            int headerSize = 32 + 4 * chunks.Count;
            int total = headerSize;
            foreach (var c in chunks) total += c.Length;
            var output = new byte[total];
            Encoding.ASCII.GetBytes("DXBC").CopyTo(output, 0);
            BitConverter.TryWriteBytes(output.AsSpan(20, 4), BitConverter.ToUInt32(dxbc, 20));
            BitConverter.TryWriteBytes(output.AsSpan(24, 4), total);
            BitConverter.TryWriteBytes(output.AsSpan(28, 4), chunks.Count);
            int pos = headerSize;
            for (int i = 0; i < chunks.Count; i++)
            {
                BitConverter.TryWriteBytes(output.AsSpan(32 + 4 * i, 4), pos);
                Buffer.BlockCopy(chunks[i], 0, output, pos, chunks[i].Length);
                pos += chunks[i].Length;
            }
            FixDxbcChecksum(output, 0, total);
            return output;
        }

        public static List<ShaderBlob> FindShaderBlobs(byte[] groupBody)
        {
            var list = new List<ShaderBlob>();
            int search = 0;
            while (search + 32 <= groupBody.Length)
            {
                int dxbc = IndexOfDxbc(groupBody, search);
                if (dxbc < 0 || dxbc + 32 > groupBody.Length) break;
                int size = BitConverter.ToInt32(groupBody, dxbc + 24);
                if (size < 32 || dxbc + size > groupBody.Length)
                {
                    search = dxbc + 4;
                    continue;
                }

                int sizeField = -1;
                int frameStart = list.Count > 0 ? list[^1].DxbcOffset + list[^1].DxbcSize : 0;
                int floor = Math.Max(frameStart, dxbc - 256);
                for (int p = dxbc - 8; p >= floor; p--)
                {
                    if (BitConverter.ToUInt32(groupBody, p) == BlobMarker &&
                        BitConverter.ToInt32(groupBody, p + 4) == size)
                    {
                        sizeField = p + 4;
                        break;
                    }
                }

                list.Add(new ShaderBlob(frameStart, sizeField, dxbc, size, IsPixelShader(groupBody, dxbc, size)));
                search = dxbc + size;
            }
            return list;
        }

        private static bool IsPixelShader(byte[] data, int dxbc, int size)
        {
            int shex = FindChunk(data, dxbc, size, "SHEX");
            if (shex < 0) shex = FindChunk(data, dxbc, size, "SHDR");
            if (shex < 0) return false;
            uint version = BitConverter.ToUInt32(data, shex + 8);
            return (version >> 16) == 0;
        }

        public static ShaderBlob FindPixelShader(byte[] groupBody)
        {
            var blobs = FindShaderBlobs(groupBody);
            var ps = blobs.FindAll(b => b.IsPixelShader);
            if (ps.Count != 1)
                throw new InvalidOperationException($"Expected one pixel shader in {RefractionGroup}, found {ps.Count}.");
            if (ps[0].SizeFieldOffset < 0)
                throw new InvalidOperationException($"Could not find the size field for the {RefractionGroup} pixel shader.");
            return ps[0];
        }

        public static byte[] ReplacePixelShader(byte[] groupBody, byte[] newPixelShader) =>
            ReplaceBlobs(groupBody, new Dictionary<int, byte[]> { [FindPixelShader(groupBody).DxbcOffset] = newPixelShader });

        public static byte[] ReplaceBlobs(byte[] groupBody, IReadOnlyDictionary<int, byte[]> byOffset)
        {
            var blobs = FindShaderBlobs(groupBody);
            byte[] output = groupBody;
            foreach (var blob in blobs.OrderByDescending(b => b.DxbcOffset))
            {
                if (!byOffset.TryGetValue(blob.DxbcOffset, out var replacement)) continue;
                if (blob.SizeFieldOffset < 0)
                    throw new InvalidOperationException("Could not find the size field for a shader being replaced.");
                var next = new byte[output.Length - blob.DxbcSize + replacement.Length];
                Buffer.BlockCopy(output, 0, next, 0, blob.DxbcOffset);
                Buffer.BlockCopy(replacement, 0, next, blob.DxbcOffset, replacement.Length);
                int tail = blob.DxbcOffset + blob.DxbcSize;
                Buffer.BlockCopy(output, tail, next, blob.DxbcOffset + replacement.Length, output.Length - tail);
                BitConverter.TryWriteBytes(next.AsSpan(blob.SizeFieldOffset, 4), replacement.Length);
                output = next;
            }
            return output;
        }

        public static int FindO2WMov(byte[] data, ShaderBlob blob)
        {
            int shex = FindChunk(data, blob.DxbcOffset, blob.DxbcSize, "SHEX");
            if (shex < 0) return -1;
            int codeEnd = shex + 8 + BitConverter.ToInt32(data, shex + 4);
            int p = shex + 8 + 8;
            int found = -1;
            while (p + 4 <= codeEnd)
            {
                uint token = BitConverter.ToUInt32(data, p);
                int opcode = (int)(token & 0x7FFu);
                int length = (int)((token >> 24) & 0x7Fu);
                if (opcode == 53)
                {
                    if (p + 8 > codeEnd) break;
                    length = BitConverter.ToInt32(data, p + 4);
                }
                if (length <= 0) length = 1;
                if (p + length * 4 > codeEnd) break;

                if (token == 0x05000036u &&
                    BitConverter.ToUInt32(data, p + 4) == 0x00102082u &&
                    BitConverter.ToUInt32(data, p + 8) == 2u)
                {
                    uint src = BitConverter.ToUInt32(data, p + 12);
                    int srcType = (int)((src >> 12) & 0xFFu);
                    if (src == Imm1Token || srcType == 1)
                    {
                        if (found >= 0) return -1;
                        found = p;
                    }
                }
                p += length * 4;
            }
            return found;
        }

        private const uint Imm1Token = 0x00004001u;

        public static List<ShaderBlob> FindMarkerVertexShaders(byte[] utilityBody)
        {
            var list = new List<ShaderBlob>();
            foreach (var blob in FindShaderBlobs(utilityBody))
            {
                if (blob.IsPixelShader) continue;
                if (!MarkerDescriptors.Contains(blob.Descriptor(utilityBody)) || !blob.FrameHasName(utilityBody, "EyePos")) continue;
                if (FindO2WMov(utilityBody, blob) < 0) continue;
                list.Add(blob);
            }
            return list;
        }

        public static List<(ShaderBlob Blob, bool Clamped)> FindRefractionWriterShaders(byte[] utilityBody)
        {
            var list = new List<(ShaderBlob, bool)>();
            foreach (var blob in FindShaderBlobs(utilityBody))
            {
                if (!blob.IsPixelShader || !blob.FrameHasName(utilityBody, "RefractionPower")) continue;
                list.Add((blob, ShexHasDword(utilityBody, blob, ClampBits)));
            }
            return list;
        }

        public static byte[] PatchUtility(byte[] utilityBody)
        {
            var body = (byte[])utilityBody.Clone();

            var markerVs = FindMarkerVertexShaders(body);
            if (markerVs.Count != VisableStealthsMarkerCount)
                throw new InvalidOperationException(
                    $"Expected {VisableStealthsMarkerCount} actor refraction shaders in the game's shaders, found {markerVs.Count}. The game may have changed its shaders.");
            foreach (var vs in markerVs)
            {
                int at = FindO2WMov(body, vs);
                BitConverter.TryWriteBytes(body.AsSpan(at + 12, 4), Imm1Token);
                BitConverter.TryWriteBytes(body.AsSpan(at + 16, 4), MarkerBits);
                FixDxbcChecksum(body, vs.DxbcOffset, vs.DxbcSize);
            }

            var writers = FindRefractionWriterShaders(body);
            if (!writers.Exists(w => w.Clamped))
                throw new InvalidOperationException("Could not find the actor refraction pixel shader in the game's shaders.");
            var replacements = new Dictionary<int, byte[]>();
            foreach (var (blob, clamped) in writers)
            {
                if (!clamped) continue;
                replacements[blob.DxbcOffset] = CompileMarkerFor(body, blob, clamped);
            }
            return ReplaceBlobs(body, replacements);
        }

        public static bool HasMarker(byte[] utilityBody)
        {
            foreach (var blob in FindShaderBlobs(utilityBody))
            {
                if (blob.IsPixelShader) continue;
                int at = FindO2WMov(utilityBody, blob);
                if (at >= 0 && BitConverter.ToUInt32(utilityBody, at + 12) == Imm1Token &&
                    BitConverter.ToUInt32(utilityBody, at + 16) == MarkerBits)
                    return true;
            }
            return false;
        }

        private static bool ShexHasDword(byte[] data, ShaderBlob blob, uint value)
        {
            int shex = FindChunk(data, blob.DxbcOffset, blob.DxbcSize, "SHEX");
            if (shex < 0) return false;
            int end = shex + 8 + BitConverter.ToInt32(data, shex + 4);
            for (int p = shex + 8; p + 4 <= end; p += 4)
                if (BitConverter.ToUInt32(data, p) == value) return true;
            return false;
        }

        private static int IndexOf(byte[] data, byte[] needle, int start, int end)
        {
            for (int i = Math.Max(0, start); i + needle.Length <= end; i++)
            {
                int k = 0;
                while (k < needle.Length && data[i + k] == needle[k]) k++;
                if (k == needle.Length) return i;
            }
            return -1;
        }

        public static bool HasCloakBand(byte[] groupBody)
        {
            foreach (var blob in FindShaderBlobs(groupBody))
            {
                if (!blob.IsPixelShader) continue;
                int shex = FindChunk(groupBody, blob.DxbcOffset, blob.DxbcSize, "SHEX");
                if (shex < 0) continue;
                int end = shex + 8 + BitConverter.ToInt32(groupBody, shex + 4);
                bool low = false, high = false;
                for (int p = shex + 8; p + 4 <= end; p += 4)
                {
                    uint v = BitConverter.ToUInt32(groupBody, p);
                    if (v == CloakLowBits) low = true;
                    else if (v == CloakHighBits) high = true;
                }
                if (low && high) return true;
            }
            return false;
        }

        private static byte[]? ReadRefractionGroup(string ba2Path) => ReadGroup(ReadShaderFxp(ba2Path), RefractionGroup);

        private static byte[]? ReadGroup(byte[] fxp, string name)
        {
            var g = ParseGroups(fxp).Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            return g == null ? null : fxp.AsSpan(g.BodyOffset, g.BodySize).ToArray();
        }

        public static Dictionary<string, byte[]> BuildPatchedGroups(byte[] vanillaFxp, StealthShaderOptions options)
        {
            byte[] refr = ReadGroup(vanillaFxp, RefractionGroup)
                ?? throw new InvalidOperationException($"{RefractionGroup} is missing from the game's shaders.");
            byte[] util = ReadGroup(vanillaFxp, UtilityGroup)
                ?? throw new InvalidOperationException($"{UtilityGroup} is missing from the game's shaders.");
            if (HasCloakBand(refr) || HasMarker(util))
                throw new InvalidOperationException("That shaders archive is already modified. Use the game's original SeventySix - Shaders.ba2.");

            return new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [RefractionGroup] = ReplacePixelShader(refr, CompilePixelShader(options)),
                [UtilityGroup] = PatchUtility(util)
            };
        }

        public static bool IsCurrentBuild(string bundleBa2, string vanillaBa2, StealthShaderOptions options)
        {
            try
            {
                var expected = BuildPatchedGroups(ReadShaderFxp(vanillaBa2), options);
                var bundleFxp = ReadShaderFxp(bundleBa2);
                foreach (var kv in expected)
                {
                    var actual = ReadGroup(bundleFxp, kv.Key);
                    if (actual == null || !actual.AsSpan().SequenceEqual(kv.Value)) return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static uint[] ComputeDxbcChecksum(byte[] dxbc, int start, int size)
        {
            if (size < 20 || start < 0 || start + size > dxbc.Length)
                throw new ArgumentOutOfRangeException(nameof(size));

            int payloadOff = start + 20;
            int length = size - 20;
            uint numBits = (uint)(length * 8);
            uint numBits2 = (numBits >> 2) | 1u;

            uint[] state = { 0x67452301u, 0xefcdab89u, 0x98badcfeu, 0x10325476u };
            int leftover = length % 64;
            int full = length - leftover;
            for (int i = 0; i < full; i += 64)
                Md5Transform(state, dxbc, payloadOff + i);

            var block = new byte[64];
            if (leftover >= 56)
            {
                Buffer.BlockCopy(dxbc, payloadOff + full, block, 0, leftover);
                block[leftover] = 0x80;
                Md5Transform(state, block, 0);
                Array.Clear(block, 0, 64);
                BitConverter.TryWriteBytes(block.AsSpan(0, 4), numBits);
                BitConverter.TryWriteBytes(block.AsSpan(60, 4), numBits2);
                Md5Transform(state, block, 0);
            }
            else
            {
                int paddingBytes = 64 - leftover - 4;
                var buf = new byte[4 + leftover + paddingBytes];
                BitConverter.TryWriteBytes(buf.AsSpan(0, 4), numBits);
                if (leftover > 0)
                    Buffer.BlockCopy(dxbc, payloadOff + full, buf, 4, leftover);
                buf[4 + leftover] = 0x80;
                BitConverter.TryWriteBytes(buf.AsSpan(buf.Length - 4, 4), numBits2);
                Md5Transform(state, buf, 0);
            }

            return state;
        }

        public static void FixDxbcChecksum(byte[] data, int dxbcOffset, int dxbcSize)
        {
            var hash = ComputeDxbcChecksum(data, dxbcOffset, dxbcSize);
            for (int i = 0; i < 4; i++)
                BitConverter.TryWriteBytes(data.AsSpan(dxbcOffset + 4 + i * 4, 4), hash[i]);
        }

        public static bool VerifyDxbcChecksum(byte[] data, int dxbcOffset, int dxbcSize)
        {
            var computed = ComputeDxbcChecksum(data, dxbcOffset, dxbcSize);
            for (int i = 0; i < 4; i++)
            {
                if (BitConverter.ToUInt32(data, dxbcOffset + 4 + i * 4) != computed[i])
                    return false;
            }
            return true;
        }

        public static byte[] ReadShaderFxp(string ba2Path)
        {
            return BA2Utility.ReadEntryBytes(ba2Path, ShaderEntryPath);
        }

        public static string VanillaBackupPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups", "Vanilla", AppPaths.PlatformFolderName, ArchiveName);

        public static string? LiveArchivePath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(AppPaths.DataPath)) return null;
                string p = Path.Combine(AppPaths.DataPath, ArchiveName);
                return File.Exists(p) ? p : null;
            }
        }


        public static bool TryResolveVanillaSource(out string path, out string? error)
        {
            path = "";
            error = null;

            string? live = LiveArchivePath;
            if (!string.IsNullOrEmpty(live) && IsVanillaBaseArchive(live))
            {
                path = live!;
                return true;
            }

            string backup = VanillaBackupPath;
            if (File.Exists(backup) && IsVanillaBaseArchive(backup))
            {
                path = backup;
                return true;
            }

            error = !string.IsNullOrEmpty(live)
                ? "The installed SeventySix - Shaders.ba2 is already modified and no original backup was found. Verify Fallout 76 files in Steam, then try again."
                : "Could not find SeventySix - Shaders.ba2 in the game's Data folder.";
            return false;
        }

        public static bool IsVanillaBaseArchive(string ba2Path)
        {
            try
            {
                var fxp = ReadShaderFxp(ba2Path);
                var refr = ReadGroup(fxp, RefractionGroup);
                var util = ReadGroup(fxp, UtilityGroup);
                return refr != null && util != null && !HasCloakBand(refr) && !HasMarker(util);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsStealthShaderArchive(string ba2Path)
        {
            try
            {
                var body = ReadRefractionGroup(ba2Path);
                return body != null && HasCloakBand(body);
            }
            catch
            {
                return false;
            }
        }

        public static BuildResult Build(string vanillaBa2, StealthShaderOptions options, string? outputBa2 = null)
        {
            var result = new BuildResult { VanillaSource = vanillaBa2 };
            string? packSrc = null;
            try
            {
                if (!File.Exists(vanillaBa2))
                    return Fail(result, "SeventySix - Shaders.ba2 was not found.");

                byte[] fxp = ReadShaderFxp(vanillaBa2);
                var groups = ParseGroups(fxp);
                var patched = BuildPatchedGroups(fxp, options);
                byte[] outFxp = RebuildFxp(fxp, groups, g => patched.TryGetValue(g.Name, out var body) ? body : null);

                string id = Guid.NewGuid().ToString("N").Substring(0, 8);
                packSrc = Path.Combine(Path.GetTempPath(), "F76M_StealthSrc_" + id);
                string entryDir = Path.Combine(packSrc, "shadersfx");
                Directory.CreateDirectory(entryDir);
                File.WriteAllBytes(Path.Combine(entryDir, "shaders012.fxp"), outFxp);

                string outPath = outputBa2 ?? Path.Combine(Path.GetTempPath(), "F76M_StealthOut_" + id, ArchiveName);
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                if (File.Exists(outPath)) File.Delete(outPath);
                BA2Utility.Pack(packSrc, outPath, type: "GNRL", compression: "None");

                result.Ok = true;
                result.OutputBa2 = outPath;
                return result;
            }
            catch (Exception ex)
            {
                return Fail(result, ex.Message);
            }
            finally
            {
                if (packSrc != null)
                {
                    try { Directory.Delete(packSrc, true); } catch { }
                }
            }
        }

        private static BuildResult Fail(BuildResult result, string error)
        {
            result.Ok = false;
            result.Error = error;
            return result;
        }

        private static int IndexOfDxbc(byte[] data, int start)
        {
            for (int i = start; i + 4 <= data.Length; i++)
            {
                if (data[i] == (byte)'D' && data[i + 1] == (byte)'X' && data[i + 2] == (byte)'B' && data[i + 3] == (byte)'C')
                    return i;
            }
            return -1;
        }

        private static int FindChunk(byte[] data, int dxbc, int size, string fourcc)
        {
            if (dxbc + 32 > data.Length) return -1;
            int chunkCount = BitConverter.ToInt32(data, dxbc + 28);
            if (chunkCount <= 0 || chunkCount > 64) return -1;
            byte c0 = (byte)fourcc[0], c1 = (byte)fourcc[1], c2 = (byte)fourcc[2], c3 = (byte)fourcc[3];
            for (int i = 0; i < chunkCount; i++)
            {
                int off = dxbc + 32 + i * 4;
                if (off + 4 > dxbc + size) break;
                int chunkRel = BitConverter.ToInt32(data, off);
                int chunkAbs = dxbc + chunkRel;
                if (chunkAbs + 8 > dxbc + size) continue;
                if (data[chunkAbs] == c0 && data[chunkAbs + 1] == c1 && data[chunkAbs + 2] == c2 && data[chunkAbs + 3] == c3)
                    return chunkAbs;
            }
            return -1;
        }

        private static readonly uint[] Md5T = CreateMd5T();

        private static uint[] CreateMd5T()
        {
            var t = new uint[64];
            for (int i = 0; i < 64; i++)
                t[i] = (uint)(ulong)(Math.Floor(Math.Abs(Math.Sin(i + 1)) * 4294967296.0));
            return t;
        }

        private static uint RotL(uint x, int n) => (x << n) | (x >> (32 - n));

        private static void Md5Transform(uint[] state, byte[] block, int offset)
        {
            uint[] x = new uint[16];
            for (int i = 0; i < 16; i++)
                x[i] = BitConverter.ToUInt32(block, offset + i * 4);

            uint a = state[0], b = state[1], c = state[2], d = state[3];
            int[] r1 = { 7, 12, 17, 22 };
            int[] r2 = { 5, 9, 14, 20 };
            int[] r3 = { 4, 11, 16, 23 };
            int[] r4 = { 6, 10, 15, 21 };

            for (int i = 0; i < 64; i++)
            {
                uint f;
                int g;
                int[] rs;
                if (i < 16)
                {
                    f = (b & c) | ((~b) & d);
                    g = i;
                    rs = r1;
                }
                else if (i < 32)
                {
                    f = (d & b) | ((~d) & c);
                    g = (5 * i + 1) % 16;
                    rs = r2;
                }
                else if (i < 48)
                {
                    f = b ^ c ^ d;
                    g = (3 * i + 5) % 16;
                    rs = r3;
                }
                else
                {
                    f = c ^ (b | (~d));
                    g = (7 * i) % 16;
                    rs = r4;
                }

                uint temp = d;
                d = c;
                c = b;
                b = unchecked(b + RotL(unchecked(a + f + Md5T[i] + x[g]), rs[i % 4]));
                a = temp;
            }

            unchecked
            {
                state[0] += a;
                state[1] += b;
                state[2] += c;
                state[3] += d;
            }
        }
    }
}
