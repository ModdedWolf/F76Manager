using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>
    /// Recolors the Visible Stealth Field cloak inside its full shaders012.fxp
    /// and packs a replacement BA2. The working archive's other groups stay intact.
    /// The rim literal alone is not enough: the solid body uses a different register.
    /// </summary>
    public static class StealthShaderPatcher
    {
        public const string ShaderEntryPath = "shadersfx/shaders012.fxp";
        public const string RefractionGroup = "ISRefraction";
        public const string ArchiveName = EspBuilder.StealthShaderArchiveName;
        /// <summary>Stored in mod Details so enable/disable can swap the live shader archive.</summary>
        public const string CreationMarker = "f76manager:stealth-shader";

        // In FO76's stealth outline PS this instruction carries the RGB immediate.
        // (Microsoft's public enum labels opcode 40 as movc; the compiled blob uses 55.)
        private const int OutlineOpcode = 55;
        private const int MovOpcode = 54;
        private const int NopOpcode = 58;
        private const uint Imm4Token = 0x00004002u;
        private const uint Imm1Token = 0x00004001u;
        private const uint NopToken = 0x0100003Au; // length 1, opcode nop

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

        public sealed class OutlineColorHit
        {
            public int GroupBodyOffset { get; set; }
            public int DxbcOffset { get; set; }
            public int DxbcSize { get; set; }
            public int InstrOffset { get; set; }
            public int InstrLengthDwords { get; set; }
            public int LiteralOffset { get; set; }
            public uint DestRegIndex { get; set; }
            public float R { get; set; }
            public float G { get; set; }
            public float B { get; set; }
            public float A { get; set; }
        }

        public sealed class BuildResult
        {
            public bool Ok { get; set; }
            public string? Error { get; set; }
            public string? OutputBa2 { get; set; }
            public string? VanillaSource { get; set; }
            public string? ModSource { get; set; }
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

        public static byte[] ReplaceGroup(byte[] vanillaFxp, byte[] modFxp, string groupName)
        {
            var vanillaGroups = ParseGroups(vanillaFxp);
            var modGroups = ParseGroups(modFxp);
            var mod = modGroups.Find(g => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Group '{groupName}' was not found in the mod shader archive.");
            if (!vanillaGroups.Exists(g => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Group '{groupName}' was not found in the vanilla shader archive.");

            byte[] modBody = modFxp.AsSpan(mod.BodyOffset, mod.BodySize).ToArray();
            return RebuildFxp(vanillaFxp, vanillaGroups, g =>
                string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase) ? modBody : null);
        }

        public static bool TryFindOutlineColor(byte[] groupBody, out OutlineColorHit hit, out string? error)
        {
            hit = null!;
            error = null;
            if (groupBody == null || groupBody.Length < 64)
            {
                error = "This BA2 does not contain a recognised stealth outline shader.";
                return false;
            }

            OutlineColorHit? last = null;
            int search = 0;
            while (search + 32 <= groupBody.Length)
            {
                int dxbc = IndexOfDxbc(groupBody, search);
                if (dxbc < 0) break;
                if (dxbc + 32 > groupBody.Length) break;
                uint size = BitConverter.ToUInt32(groupBody, dxbc + 24);
                if (size < 32 || dxbc + size > groupBody.Length)
                {
                    search = dxbc + 4;
                    continue;
                }

                if (TryFindOutlineInDxbc(groupBody, dxbc, (int)size, out var found))
                    last = found;

                search = dxbc + (int)size;
            }

            if (last == null)
            {
                error = "This BA2 does not contain a recognised stealth outline shader.";
                return false;
            }

            hit = last;
            return true;
        }

        private static bool TryFindOutlineInDxbc(byte[] groupBody, int dxbc, int size, out OutlineColorHit hit)
        {
            hit = null!;
            int shex = FindChunk(groupBody, dxbc, size, "SHEX");
            if (shex < 0) return false;

            int shexSize = BitConverter.ToInt32(groupBody, shex + 4);
            int codeStart = shex + 8;
            int codeEnd = codeStart + shexSize;
            if (codeEnd > dxbc + size || codeStart + 8 > codeEnd) return false;

            // Skip version + dwordCount.
            int p = codeStart + 8;
            OutlineColorHit? last = null;
            while (p + 4 <= codeEnd)
            {
                uint token = BitConverter.ToUInt32(groupBody, p);
                int opcode = (int)(token & 0x7FFu);
                int length = (int)((token >> 24) & 0x7Fu);
                if (opcode == 53) // customdata: length is the next dword
                {
                    if (p + 8 > codeEnd) break;
                    length = BitConverter.ToInt32(groupBody, p + 4);
                }
                if (length <= 0) length = 1;
                int instrEnd = p + length * 4;
                if (instrEnd > codeEnd) break;

                // Stock mod uses movc; after PatchColor it becomes mov with the same immediate.
                if (opcode == OutlineOpcode || opcode == 40 /* movc */ || opcode == MovOpcode)
                {
                    if (TryReadImm4(groupBody, p + 4, instrEnd, out int litOff, out float r, out float g, out float b, out float a) &&
                        TryReadDestReg(groupBody, p + 4, instrEnd, out uint destReg))
                    {
                        last = new OutlineColorHit
                        {
                            GroupBodyOffset = 0,
                            DxbcOffset = dxbc,
                            DxbcSize = size,
                            InstrOffset = p,
                            InstrLengthDwords = length,
                            LiteralOffset = litOff,
                            DestRegIndex = destReg,
                            R = r,
                            G = g,
                            B = b,
                            A = a
                        };
                    }
                }

                p = instrEnd;
            }

            if (last == null) return false;
            hit = last;
            return true;
        }

        private static bool TryReadImm4(byte[] data, int start, int end, out int literalOffset, out float r, out float g, out float b, out float a)
        {
            literalOffset = -1;
            r = g = b = a = 0;
            int p = start;
            while (p + 4 <= end)
            {
                uint tok = BitConverter.ToUInt32(data, p);
                if (tok == Imm4Token)
                {
                    if (p + 20 > end) return false;
                    literalOffset = p + 4;
                    r = BitConverter.ToSingle(data, p + 4);
                    g = BitConverter.ToSingle(data, p + 8);
                    b = BitConverter.ToSingle(data, p + 12);
                    a = BitConverter.ToSingle(data, p + 16);
                    return true;
                }
                if (tok == Imm1Token)
                {
                    p += 8;
                    continue;
                }
                p += 4;
            }
            return false;
        }

        private static bool TryReadDestReg(byte[] data, int start, int end, out uint regIndex)
        {
            regIndex = 0;
            if (start + 8 > end) return false;
            uint destTok = BitConverter.ToUInt32(data, start);
            int type = (int)((destTok >> 12) & 0xFFu);
            if (type != 0) return false; // temp register
            int dim = (int)((destTok >> 20) & 0x3u);
            if (dim < 1 || start + 8 > end) return false;
            regIndex = BitConverter.ToUInt32(data, start + 4);
            return true;
        }

        /// <summary>
        /// Recolors the cloak and fixes the DXBC checksum. The mod's pixel shader ends with
        /// <c>rim = movc(nearCloakEdge, l(rimColor), scene)</c> and
        /// <c>o0 = movc(isCloakPixel, scene*k + bodyTint, rim)</c>.
        /// Only the two literals change. Both selects must stay conditional: making either
        /// unconditional paints every pixel of this full-screen pass with the color.
        /// </summary>
        public static void PatchColor(byte[] groupBody, OutlineColorHit hit, float r, float g, float b, float intensity)
        {
            if (hit == null) throw new ArgumentNullException(nameof(hit));
            if (hit.InstrOffset < 0 || hit.LiteralOffset < 0)
                throw new InvalidOperationException("Outline color instruction is shorter than expected.");
            if (OpcodeAt(groupBody, hit.InstrOffset) == MovOpcode)
                throw new InvalidOperationException(
                    "This outline shader was already recolored by an older build (rim select removed). Use the original outline BA2.");

            float scale = intensity <= 0 ? 1f : intensity;

            // Rim outline: picked color at full intensity.
            WriteRgb(groupBody, hit.LiteralOffset, r * scale, g * scale, b * scale);

            // Translucent body fill: stock mod adds l(0.455,0,0) on top of 0.545*scene.
            // Keep that weight so the body stays see-through, just in the picked color.
            if (TryFindBodyTint(groupBody, hit, out int bodyLiteral))
            {
                float weight = MaxRgb(groupBody, bodyLiteral);
                float w = Math.Min(1f, weight * scale);
                WriteRgb(groupBody, bodyLiteral, r * w, g * w, b * w);
            }

            FixDxbcChecksum(groupBody, hit.DxbcOffset, hit.DxbcSize);
        }

        private static int OpcodeAt(byte[] data, int offset) => (int)(BitConverter.ToUInt32(data, offset) & 0x7FFu);

        private static void WriteRgb(byte[] data, int literalOffset, float r, float g, float b)
        {
            BitConverter.TryWriteBytes(data.AsSpan(literalOffset, 4), r);
            BitConverter.TryWriteBytes(data.AsSpan(literalOffset + 4, 4), g);
            BitConverter.TryWriteBytes(data.AsSpan(literalOffset + 8, 4), b);
            // Alpha stays as authored.
        }

        private static float MaxRgb(byte[] data, int literalOffset) =>
            Math.Max(BitConverter.ToSingle(data, literalOffset),
                Math.Max(BitConverter.ToSingle(data, literalOffset + 4), BitConverter.ToSingle(data, literalOffset + 8)));

        /// <summary>
        /// The body tint is the last <c>mov rK.xyz, l(r,g,b,a)</c> before the rim select
        /// in the same shader (the stock mod's <c>mov r2.xyz, l(0.455,0,0,0)</c>).
        /// </summary>
        public static bool TryFindBodyTint(byte[] groupBody, OutlineColorHit hit, out int literalOffset)
        {
            literalOffset = -1;
            int shex = FindChunk(groupBody, hit.DxbcOffset, hit.DxbcSize, "SHEX");
            if (shex < 0) return false;
            int shexSize = BitConverter.ToInt32(groupBody, shex + 4);
            int codeEnd = Math.Min(shex + 8 + shexSize, hit.InstrOffset);
            int p = shex + 8 + 8;
            while (p + 4 <= codeEnd)
            {
                uint token = BitConverter.ToUInt32(groupBody, p);
                int opcode = (int)(token & 0x7FFu);
                int length = (int)((token >> 24) & 0x7Fu);
                if (opcode == 53)
                {
                    if (p + 8 > codeEnd) break;
                    length = BitConverter.ToInt32(groupBody, p + 4);
                }
                if (length <= 0) length = 1;
                int instrEnd = p + length * 4;
                if (instrEnd > codeEnd) break;

                if (opcode == MovOpcode &&
                    TryReadDestReg(groupBody, p + 4, instrEnd, out _) &&
                    TryReadImm4(groupBody, p + 4, instrEnd, out int lit, out _, out _, out _, out _))
                {
                    literalOffset = lit;
                }
                p = instrEnd;
            }
            return literalOffset >= 0;
        }

        public static byte[] PatchGroupColor(byte[] groupBody, float r, float g, float b, float intensity)
        {
            if (!TryFindOutlineColor(groupBody, out var hit, out var error))
                throw new InvalidOperationException(error ?? "Outline color not found.");
            var copy = (byte[])groupBody.Clone();
            PatchColor(copy, hit, r, g, b, intensity);
            return copy;
        }

        /// <summary>
        /// Checks that the cloak color is still gated: the rim color is a conditional select
        /// (not a plain mov) and the output select still picks between two different sources.
        /// Archives built by the old patcher fail this, so they get rebuilt.
        /// </summary>
        public static bool TryVerifyCloakOnlyPatch(byte[] groupBody, out string? error)
        {
            error = null;
            if (!TryFindOutlineColor(groupBody, out var hit, out error))
                return false;

            uint token = BitConverter.ToUInt32(groupBody, hit.InstrOffset);
            int opcode = (int)(token & 0x7FFu);
            if (opcode == MovOpcode)
            {
                error = "Rim color is unconditional; the whole screen would be tinted.";
                return false;
            }

            int shex = FindChunk(groupBody, hit.DxbcOffset, hit.DxbcSize, "SHEX");
            if (shex < 0) { error = "SHEX missing."; return false; }
            int shexSize = BitConverter.ToInt32(groupBody, shex + 4);
            int codeEnd = shex + 8 + shexSize;
            int p = hit.InstrOffset + Math.Max(1, (int)((token >> 24) & 0x7Fu)) * 4;

            while (p + 4 <= codeEnd)
            {
                uint t = BitConverter.ToUInt32(groupBody, p);
                int op = (int)(t & 0x7FFu);
                int len = (int)((t >> 24) & 0x7Fu);
                if (op == 53) { if (p + 8 > codeEnd) break; len = BitConverter.ToInt32(groupBody, p + 4); }
                if (len <= 0) len = 1;
                int end = p + len * 4;
                if (end > codeEnd) break;
                if (op == OutlineOpcode || op == 40)
                {
                    uint destTok = BitConverter.ToUInt32(groupBody, p + 4);
                    if (((destTok >> 12) & 0xFFu) == 2)
                    {
                        if (len < 9) { error = "Output select is shorter than expected."; return false; }
                        ulong s1 = BitConverter.ToUInt64(groupBody, p + 20);
                        ulong s2 = BitConverter.ToUInt64(groupBody, p + 28);
                        if (s1 == s2)
                        {
                            error = "Output select has identical sources; the whole screen would be tinted.";
                            return false;
                        }
                        return true;
                    }
                }
                p = end;
            }
            error = "Output blend movc not found.";
            return false;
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
                // DXBC pads differently from RFC MD5: bit-length dword first, then leftover, then 0x80.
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

        /// <summary>
        /// Prefer the managed vanilla backup. The live Data file may already be a mod
        /// or a Playtest archive; only use live when no backup exists and it has no outline.
        /// </summary>
        public static bool TryResolveVanillaSource(out string path, out string? error)
        {
            path = "";
            error = null;

            string backup = VanillaBackupPath;
            if (File.Exists(backup) && IsVanillaBaseArchive(backup))
            {
                path = backup;
                return true;
            }

            string? live = LiveArchivePath;
            if (!string.IsNullOrEmpty(live) && IsVanillaBaseArchive(live))
            {
                path = live!;
                return true;
            }

            if (!string.IsNullOrEmpty(live) && File.Exists(live!))
            {
                error = "The installed shaders archive is already modified and no vanilla backup was found. Verify Fallout 76 files in Steam, then try again.";
                return false;
            }

            error = "Could not find a usable vanilla SeventySix - Shaders.ba2 (live Data or Backups/Vanilla).";
            return false;
        }

        public static bool IsVanillaBaseArchive(string ba2Path)
        {
            try
            {
                var fxp = ReadShaderFxp(ba2Path);
                var groups = ParseGroups(fxp);
                var g = groups.Find(x => string.Equals(x.Name, RefractionGroup, StringComparison.OrdinalIgnoreCase));
                if (g == null) return false;
                var body = fxp.AsSpan(g.BodyOffset, g.BodySize).ToArray();
                // Vanilla refraction has no outline immediate; the stealth mod does.
                return !TryFindOutlineColor(body, out _, out _);
            }
            catch
            {
                return false;
            }
        }

        public static bool TryValidateModArchive(string ba2Path, out OutlineColorHit hit, out string? error)
        {
            hit = null!;
            error = null;
            try
            {
                var fxp = ReadShaderFxp(ba2Path);
                var groups = ParseGroups(fxp);
                var g = groups.Find(x => string.Equals(x.Name, RefractionGroup, StringComparison.OrdinalIgnoreCase));
                if (g == null)
                {
                    error = "This BA2 does not contain a recognised stealth outline shader.";
                    return false;
                }
                var body = fxp.AsSpan(g.BodyOffset, g.BodySize).ToArray();
                return TryFindOutlineColor(body, out hit, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Recolors the working outline archive as a whole: every group stays as in
        /// <paramref name="modBa2"/>, only the <see cref="RefractionGroup"/> outline
        /// <c>movc</c> immediate is rewritten. Mixing that group into a newer vanilla
        /// fxp produces sparkles; the full working set must stay together.
        /// <paramref name="vanillaBa2"/> is recorded for restore only and is not spliced in.
        /// </summary>
        public static BuildResult Build(string vanillaBa2, string modBa2, float r, float g, float b, float intensity, string? outputBa2 = null)
        {
            var result = new BuildResult { VanillaSource = vanillaBa2, ModSource = modBa2 };
            string? packSrc = null;
            try
            {
                if (!File.Exists(modBa2))
                    return Fail(result, "Stealth outline BA2 not found.");

                byte[] modFxp = ReadShaderFxp(modBa2);
                var modGroups = ParseGroups(modFxp);
                var modGroup = modGroups.Find(x => string.Equals(x.Name, RefractionGroup, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("ISRefraction is missing from the outline BA2.");
                byte[] modBody = modFxp.AsSpan(modGroup.BodyOffset, modGroup.BodySize).ToArray();
                if (!TryFindOutlineColor(modBody, out var hit, out var findError))
                    return Fail(result, findError ?? "Outline color not found in the outline BA2.");

                byte[] patchedBody = (byte[])modBody.Clone();
                PatchColor(patchedBody, hit, r, g, b, intensity);

                byte[] outFxp = RebuildFxp(modFxp, modGroups, grp =>
                    string.Equals(grp.Name, RefractionGroup, StringComparison.OrdinalIgnoreCase) ? patchedBody : null);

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
                    try { Directory.Delete(packSrc, true); } catch { /* best effort */ }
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

        // Standard MD5 block transform (RFC 1321).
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
