using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    public static class EspMaterialWriter
    {
        public const uint GlowBgemVersion = 20;

        public const int ZBufferWriteOffset = 43;
        public const int ZBufferTestOffset = 44;

        public const string FlatWhiteDiffuse = "shared/flatwhite01_d.dds";

        public const string HologramDiffuse = "effects/energy/scanlines_4x4.dds";

        public const float HologramColorScale = 1.7f;

        public static bool IsHologramDiffuse(string? path) =>
            string.Equals(NormalizeMaterialTexture(path ?? ""), HologramDiffuse, StringComparison.OrdinalIgnoreCase);

        public const string JsonMaterialError = "Material is Material Editor JSON, not a compiled BGSM/BGEM; left untinted.";

        public static bool IsJsonMaterial(byte[] source)
        {
            int i = 0;
            if (source.Length >= 3 && source[0] == 0xEF && source[1] == 0xBB && source[2] == 0xBF)
                i = 3;
            while (i < source.Length && source[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                i++;
            return i < source.Length && source[i] == (byte)'{';
        }

        public sealed class GlowOptions
        {
            public float R { get; set; } = 0f;
            public float G { get; set; } = 1f;
            public float B { get; set; } = 0.2f;
            public float Alpha { get; set; } = 0.55f;
            public float ColorScale { get; set; } = 1.2f;
            public bool ThroughWalls { get; set; } = true;
            public bool Falloff { get; set; } = false;
            public bool FalloffColor { get; set; } = false;
            public float FalloffStartAngle { get; set; } = 0.1f;
            public float FalloffStopAngle { get; set; } = 0.7f;
            public float FalloffStartOpacity { get; set; } = 1f;
            public float FalloffStopOpacity { get; set; } = 0f;
            public string? DiffusePath { get; set; }
            public bool TwoSided { get; set; } = true;
            public bool FlatColor { get; set; } = false;
            public bool DiffuseOnly { get; set; } = false;
            public bool Additive { get; set; } = false;
            public float UvScale { get; set; } = 1f;
            public bool ZBufferWrite { get; set; } = false;
        }

        public static bool TryPrepareOriginal(
            byte[] source,
            float r, float g, float b, float strength,
            bool throughWalls,
            out byte[] prepared,
            out string? error)
        {
            prepared = Array.Empty<byte>();
            error = null;
            if (source == null || source.Length < 16)
            {
                error = "Material too small.";
                return false;
            }

            string sig = Encoding.ASCII.GetString(source, 0, 4);
            if (sig is not ("BGSM" or "BGEM"))
            {
                error = IsJsonMaterial(source)
                    ? JsonMaterialError
                    : "Not a BGSM/BGEM file.";
                return false;
            }

            var data = (byte[])source.Clone();
            bool depthOk = throughWalls && TryClearDepthBuffers(data);
            bool colorOk = TryTintColors(ref data, sig, r, g, b, strength, out var colorError);

            if (!depthOk && !colorOk)
            {
                error = colorError ?? "No material changes applied.";
                return false;
            }

            prepared = data;
            return true;
        }

        public static bool TryClearDepthBuffers(byte[] data)
        {
            if (data == null || data.Length <= ZBufferTestOffset) return false;
            string sig = Encoding.ASCII.GetString(data, 0, 4);
            if (sig is not ("BGSM" or "BGEM")) return false;

            byte zWrite = data[ZBufferWriteOffset];
            byte zTest = data[ZBufferTestOffset];
            if (zWrite > 1 || zTest > 1) return false;

            data[ZBufferWriteOffset] = 0;
            data[ZBufferTestOffset] = 0;
            return true;
        }

        private static bool TryTintColors(
            ref byte[] data, string sig,
            float r, float g, float b, float strength,
            out string? error)
        {
            error = null;
            uint version = BitConverter.ToUInt32(data, 4);
            int p = 8;

            if (!TryWalkSharedHeader(data, version, ref p, out error))
                return false;

            float cr = Clamp01(r);
            float cg = Clamp01(g);
            float cb = Clamp01(b);
            float boost = Math.Clamp(strength, 0.25f, 4f);
            cr = Clamp01(cr * Math.Min(boost, 1.5f));
            cg = Clamp01(cg * Math.Min(boost, 1.5f));
            cb = Clamp01(cb * Math.Min(boost, 1.5f));

            if (sig == "BGEM")
            {
                if (!TryWalkBgemAndTint(data, version, ref p, cr, cg, cb, out error))
                    return false;
            }
            else
            {
                if (!TryWalkBgsmAndTint(ref data, version, ref p, cr, cg, cb, boost, out error))
                    return false;
            }

            if (p != data.Length)
            {
                error = $"Material layout mismatch (parsed {p} of {data.Length} bytes).";
                return false;
            }

            return true;
        }

        private static bool TryWalkSharedHeader(byte[] data, uint version, ref int p, out string? error)
        {
            error = null;
            if (!Need(data, ref p, 4 + 16 + 4, out error)) return false;
            if (!Need(data, ref p, 1 + 4 + 4, out error)) return false;
            if (!Need(data, ref p, 4, out error)) return false;
            if (!Need(data, ref p, 2, out error)) return false;
            if (!Need(data, ref p, 4, out error)) return false;
            if (!Need(data, ref p, 2 + 4, out error)) return false;
            if (!Need(data, ref p, 1, out error)) return false;
            if (version < 10)
            {
                if (!Need(data, ref p, 4, out error)) return false;
            }
            if (!Need(data, ref p, 1, out error)) return false;
            if (version >= 6)
            {
                if (!Need(data, ref p, 1, out error)) return false;
            }
            return true;
        }

        private static bool TryWalkBgemAndTint(
            byte[] data, uint version, ref int p,
            float r, float g, float b, out string? error)
        {
            error = null;
            int texCount = version >= 10 ? 8 : 5;
            for (int i = 0; i < texCount; i++)
            {
                if (!SkipString(data, ref p, out error)) return false;
            }

            if (version >= 21)
            {
                if (!SkipString(data, ref p, out error)) return false;
                if (!SkipString(data, ref p, out error)) return false;
                if (!Need(data, ref p, 1, out error)) return false;
                byte glassEnabled = data[p - 1];
                if (glassEnabled != 0)
                {
                    if (!Need(data, ref p, 12, out error)) return false;
                    if (!Need(data, ref p, 4, out error)) return false;
                    if (version >= 22)
                    {
                        if (!Need(data, ref p, 4, out error)) return false;
                    }
                    if (!Need(data, ref p, 4, out error)) return false;
                }
            }

            if (version >= 10)
            {
                if (!Need(data, ref p, 1 + 4, out error)) return false;
            }

            if (!Need(data, ref p, 6, out error)) return false;

            if (!Need(data, ref p, 12, out error)) return false;
            WriteFloat(data, p - 12, r);
            WriteFloat(data, p - 8, g);
            WriteFloat(data, p - 4, b);

            if (!Need(data, ref p, 4 + 16 + 4 + 1 + 4, out error)) return false;

            if (version >= 11)
            {
                if (!Need(data, ref p, 12, out error)) return false;
                WriteFloat(data, p - 12, r);
                WriteFloat(data, p - 8, g);
                WriteFloat(data, p - 4, b);
            }
            if (version >= 15)
            {
                if (!Need(data, ref p, 12, out error)) return false;
            }
            if (version >= 16)
            {
                if (!Need(data, ref p, 1, out error)) return false;
            }
            if (version >= 20)
            {
                if (!Need(data, ref p, 1, out error)) return false;
            }
            return true;
        }

        private static bool TryWalkBgsmAndTint(
            ref byte[] data, uint version, ref int p,
            float r, float g, float b, float strength,
            out string? error)
        {
            error = null;
            int texCount = version >= 17 ? 10 : 9;
            for (int i = 0; i < texCount; i++)
            {
                if (!SkipString(data, ref p, out error)) return false;
            }

            if (!Need(data, ref p, 1, out error)) return false;

            if (version >= 8)
            {
                if (!Need(data, ref p, 3 + 12 + 8, out error)) return false;
            }
            else
            {
                if (!Need(data, ref p, 1 + 4 + 4 + 1 + 4, out error)) return false;
            }

            if (!Need(data, ref p, 1 + 12 + 4 + 4 + 4, out error)) return false;
            if (!Need(data, ref p, 12, out error)) return false;
            if (version < 10)
            {
                if (!Need(data, ref p, 4, out error)) return false;
            }
            if (!Need(data, ref p, 8, out error)) return false;

            if (version > 2)
            {
                if (!Need(data, ref p, 1, out error)) return false;
            }
            if (version >= 9)
            {
                if (!Need(data, ref p, 1 + 4, out error)) return false;
            }

            if (!SkipString(data, ref p, out error)) return false;

            if (!Need(data, ref p, 2, out error)) return false;
            bool emitEnabled = data[p - 1] != 0;
            if (emitEnabled)
            {
                if (!Need(data, ref p, 12, out error)) return false;
                WriteFloat(data, p - 12, r);
                WriteFloat(data, p - 8, g);
                WriteFloat(data, p - 4, b);
            }
            else
            {
                data[p - 1] = 1;
                data = InsertBytes(data, p, 12);
                WriteFloat(data, p, r);
                WriteFloat(data, p + 4, g);
                WriteFloat(data, p + 8, b);
                p += 12;
            }

            if (!Need(data, ref p, 4 + 1 + 1, out error)) return false;
            WriteFloat(data, p - 6, Math.Clamp(strength, 0.25f, 4f));
            if (version >= 12)
            {
                if (!Need(data, ref p, 4, out error)) return false;
            }
            if (version >= 13)
            {
                if (!Need(data, ref p, 1 + 12, out error)) return false;
            }
            if (version < 8)
            {
                if (!Need(data, ref p, 1, out error)) return false;
            }

            if (!Need(data, ref p, 6, out error)) return false;
            if (version < 7)
            {
                if (!Need(data, ref p, 2, out error)) return false;
            }
            if (!Need(data, ref p, 1 + 12, out error)) return false;
            if (!Need(data, ref p, 4, out error)) return false;

            if (version == 1)
            {
                if (!Need(data, ref p, 20, out error)) return false;
            }

            if (!Need(data, ref p, 4, out error)) return false;
            if (version >= 1)
            {
                if (!Need(data, ref p, 1, out error)) return false;
            }

            if (version >= 3)
            {
                if (!Need(data, ref p, 1, out error)) return false;
                bool terrain = data[p - 1] != 0;
                if (terrain)
                {
                    if (version == 3)
                    {
                        if (!Need(data, ref p, 4, out error)) return false;
                    }
                    if (!Need(data, ref p, 12, out error)) return false;
                }
            }

            return true;
        }

        private static bool Need(byte[] data, ref int p, int bytes, out string? error)
        {
            error = null;
            if (bytes < 0 || p + bytes > data.Length)
            {
                error = "Material truncated while walking layout.";
                return false;
            }
            p += bytes;
            return true;
        }

        private static bool SkipString(byte[] data, ref int p, out string? error)
        {
            error = null;
            if (p + 4 > data.Length)
            {
                error = "Material truncated at string length.";
                return false;
            }
            int len = BitConverter.ToInt32(data, p);
            if (len < 1 || len > 1024 || p + 4 + len > data.Length)
            {
                error = "Invalid material string length.";
                return false;
            }
            if (data[p + 4 + len - 1] != 0)
            {
                error = "Material string missing NUL.";
                return false;
            }
            p += 4 + len;
            return true;
        }

        private static void WriteFloat(byte[] data, int offset, float value)
            => BitConverter.TryWriteBytes(data.AsSpan(offset, 4), value);

        private static byte[] InsertBytes(byte[] source, int offset, int count)
        {
            if (count <= 0) return source;
            var result = new byte[source.Length + count];
            Buffer.BlockCopy(source, 0, result, 0, offset);
            Buffer.BlockCopy(source, offset, result, offset + count, source.Length - offset);
            return result;
        }

        private static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);

        public static bool TryReadBgemHexColor(byte[] data, out string hex)
        {
            hex = "";
            if (data == null || data.Length < 64) return false;
            if (Encoding.ASCII.GetString(data, 0, 4) != "BGEM") return false;

            uint version = BitConverter.ToUInt32(data, 4);
            int p = 8;
            if (!TryWalkSharedHeader(data, version, ref p, out _)) return false;

            int texCount = version >= 10 ? 8 : 5;
            for (int i = 0; i < texCount; i++)
            {
                if (!SkipString(data, ref p, out _)) return false;
            }

            if (version >= 21)
            {
                if (!SkipString(data, ref p, out _)) return false;
                if (!SkipString(data, ref p, out _)) return false;
                if (!Need(data, ref p, 1, out _)) return false;
                if (data[p - 1] != 0)
                {
                    if (!Need(data, ref p, 12 + 4, out _)) return false;
                    if (version >= 22 && !Need(data, ref p, 4, out _)) return false;
                    if (!Need(data, ref p, 4, out _)) return false;
                }
            }

            if (version >= 10 && !Need(data, ref p, 1 + 4, out _)) return false;
            if (!Need(data, ref p, 6, out _)) return false;
            if (!Need(data, ref p, 12, out _)) return false;

            float r = BitConverter.ToSingle(data, p - 12);
            float g = BitConverter.ToSingle(data, p - 8);
            float b = BitConverter.ToSingle(data, p - 4);
            if (!float.IsFinite(r) || !float.IsFinite(g) || !float.IsFinite(b))
                return false;

            float peak = Math.Max(1f, Math.Max(r, Math.Max(g, b)));
            r /= peak; g /= peak; b /= peak;
            int rb = (int)MathF.Round(Clamp01(r) * 255f);
            int gb = (int)MathF.Round(Clamp01(g) * 255f);
            int bb = (int)MathF.Round(Clamp01(b) * 255f);
            hex = $"#{rb:x2}{gb:x2}{bb:x2}";
            return true;
        }

        public static bool TryValidateGlowBgem(byte[] data, out string? error)
        {
            error = null;
            if (data == null || data.Length < 16)
            {
                error = "Glow BGEM too small.";
                return false;
            }

            string sig = Encoding.ASCII.GetString(data, 0, 4);
            if (sig != "BGEM")
            {
                error = "Glow file is not a BGEM.";
                return false;
            }

            uint version = BitConverter.ToUInt32(data, 4);
            if (version != GlowBgemVersion)
            {
                error = $"Glow BGEM version {version} (expected {GlowBgemVersion}).";
                return false;
            }

            var clone = (byte[])data.Clone();
            int p = 8;
            if (!TryWalkSharedHeader(clone, version, ref p, out error))
                return false;
            if (!TryWalkBgemAndTint(clone, version, ref p, 1f, 0f, 0f, out error))
                return false;
            if (p != clone.Length)
            {
                error = $"Glow BGEM layout mismatch (parsed {p} of {clone.Length} bytes).";
                return false;
            }
            return true;
        }

        public static byte[] CreateGlowBgem(GlowOptions opt)
        {
            if (opt == null) throw new ArgumentNullException(nameof(opt));
            using var ms = new MemoryStream(512);
            using var bw = new BinaryWriter(ms);

            bw.Write(Encoding.ASCII.GetBytes("BGEM"));
            bw.Write(GlowBgemVersion);
            bw.Write((uint)3);
            bw.Write(0f);
            bw.Write(0f);
            float uvScale = opt.UvScale > 0f ? Math.Clamp(opt.UvScale, 0.1f, 32f) : 1f;
            bw.Write(uvScale);
            bw.Write(uvScale);
            bw.Write(Clamp01(opt.Alpha));
            bw.Write((byte)1);
            bw.Write(6u);
            bw.Write(opt.Additive ? 0u : 7u);
            bw.Write((byte)128);
            bw.Write((byte)0);
            bw.Write((byte)(opt.ZBufferWrite && !opt.ThroughWalls ? 1 : 0));
            bw.Write((byte)(opt.ThroughWalls ? 0 : 1));
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((byte)(opt.TwoSided ? 1 : 0));
            bw.Write((byte)0);
            bw.Write((byte)1);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write(0f);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((byte)63);

            string diffuse = string.IsNullOrWhiteSpace(opt.DiffusePath)
                ? ""
                : NormalizeMaterialTexture(opt.DiffusePath);
            WriteBgsmString(bw, diffuse);
            for (int i = 1; i < 8; i++)
                WriteBgsmString(bw, "");

            bw.Write((byte)0);
            bw.Write(1f);

            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((byte)(opt.Falloff ? 1 : 0));
            bw.Write((byte)(opt.FalloffColor ? 1 : 0));
            bw.Write((byte)0);
            bw.Write((byte)0);

            bw.Write(Clamp01(opt.R));
            bw.Write(Clamp01(opt.G));
            bw.Write(Clamp01(opt.B));
            bw.Write(Math.Clamp(opt.ColorScale, 0.1f, 8f));

            bw.Write(opt.FalloffStartAngle);
            bw.Write(opt.FalloffStopAngle);
            bw.Write(opt.FalloffStartOpacity);
            bw.Write(opt.FalloffStopOpacity);
            bw.Write(0f);
            bw.Write((byte)0);
            bw.Write(100f);

            bw.Write(Clamp01(opt.R));
            bw.Write(Clamp01(opt.G));
            bw.Write(Clamp01(opt.B));

            bw.Write(13.5f);
            bw.Write(2f);
            bw.Write(3f);

            bw.Write((byte)0);

            bw.Write((byte)0);

            return ms.ToArray();
        }

        public static byte[] CreateMarkerBgem(GlowOptions opt)
        {
            if (opt == null) throw new ArgumentNullException(nameof(opt));
            var marker = new GlowOptions
            {
                R = opt.R,
                G = opt.G,
                B = opt.B,
                Alpha = 1f,
                ColorScale = 1f,
                ThroughWalls = opt.ThroughWalls,
                Falloff = false,
                FalloffColor = false,
                TwoSided = true,
                FlatColor = true,
                DiffuseOnly = true,
                Additive = true,
                DiffusePath = null
            };
            return CreateGlowBgem(marker);
        }

        private static void WriteBgsmString(BinaryWriter bw, string value)
        {
            string text = value ?? "";
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            bw.Write((uint)(bytes.Length + 1));
            bw.Write(bytes);
            bw.Write((byte)0);
        }

        private static string NormalizeMaterialTexture(string path)
        {
            string n = (path ?? "").Replace('\\', '/').Trim().TrimStart('/');
            if (n.StartsWith("textures/", StringComparison.OrdinalIgnoreCase))
                n = n.Substring("textures/".Length);
            return n;
        }

        public static bool TryCreateItemGlowBgem(byte[]? source, GlowOptions opt, out byte[] painted, out string? error)
        {
            painted = Array.Empty<byte>();
            error = null;
            if (opt == null)
            {
                error = "Glow options missing.";
                return false;
            }

            if (!TryLoadGlassTemplate(out var template, out error))
                return false;

            if (!TryReadTextureSlots(template, 8, out var slots, out error))
                return false;

            if (opt.FlatColor)
            {
                if (!string.IsNullOrWhiteSpace(opt.DiffusePath))
                    slots[0] = NormalizeMaterialTexture(opt.DiffusePath);
            }
            else if (source != null && source.Length > 16 &&
                TryReadSourceTextures(source, out var fromSource, out _))
            {
                for (int i = 0; i < slots.Count && i < fromSource.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(fromSource[i]))
                        slots[i] = fromSource[i];
                }
                if (!string.IsNullOrWhiteSpace(opt.DiffusePath))
                    slots[0] = NormalizeMaterialTexture(opt.DiffusePath);
            }

            if (opt.DiffuseOnly)
            {
                for (int i = 1; i < slots.Count; i++)
                    slots[i] = "";
            }

            if (!TrySpliceTextureSlots(template, slots, out var spliced, out error))
                return false;

            return TryPaintGlowFields(spliced, opt, out painted, out error);
        }

        public static bool TryReadGlowPaint(
            byte[] data,
            out float r, out float g, out float b,
            out float alpha, out bool depthTest, out string diffuse,
            out string? error)
        {
            r = g = b = alpha = 0;
            depthTest = true;
            diffuse = "";
            error = null;
            if (!TryWalkGlow(data, paint: false, opt: null, out var info, out error))
                return false;
            r = info.R;
            g = info.G;
            b = info.B;
            alpha = info.Alpha;
            depthTest = info.DepthTest;
            diffuse = info.Diffuse;
            return true;
        }

        public static bool TryReadSourceTextures(byte[] material, out List<string> bgemSlots, out string? error)
        {
            bgemSlots = new List<string>();
            error = null;
            if (material == null || material.Length < 16)
            {
                error = "Source material too small.";
                return false;
            }

            string sig = Encoding.ASCII.GetString(material, 0, 4);
            uint version = BitConverter.ToUInt32(material, 4);
            if (sig == "BGEM")
            {
                int count = version >= 10 ? 8 : 5;
                if (!TryReadTextureSlots(material, count, out var slots, out error))
                    return false;
                while (slots.Count < 8) slots.Add("");
                bgemSlots = slots;
                return true;
            }

            if (sig != "BGSM")
            {
                error = "Source material is not BGSM or BGEM.";
                return false;
            }

            int texCount = version >= 17 ? 10 : 9;
            if (!TryReadTextureSlots(material, texCount, out var bgsm, out error))
                return false;

            string At(int i) => i >= 0 && i < bgsm.Count ? bgsm[i] : "";
            string lighting = At(3);
            if (string.IsNullOrWhiteSpace(lighting)) lighting = At(5);
            bgemSlots = new List<string> { At(0), "", "", At(1), "", At(2), lighting, "" };
            return true;
        }

        private static bool TryPaintGlowFields(byte[] spliced, GlowOptions opt, out byte[] painted, out string? error)
        {
            painted = (byte[])spliced.Clone();
            if (!TryWalkGlow(painted, paint: true, opt, out _, out error))
                return false;
            return true;
        }

        private sealed class GlowPaintInfo
        {
            public float R, G, B, Alpha, Scale;
            public bool DepthTest, Falloff;
            public int ScaleOffset;
            public string Diffuse = "";
        }

        internal struct BgemPaint
        {
            public float R, G, B, Alpha, Scale;
            public bool DepthTest, Falloff;
            public string Diffuse;
        }

        internal static bool TryReadBgemPaint(byte[] data, out BgemPaint paint)
        {
            paint = default;
            if (!TryWalkGlow(data, paint: false, opt: null, out var info, out _)) return false;
            paint = new BgemPaint
            {
                R = info.R, G = info.G, B = info.B,
                Alpha = info.Alpha, Scale = info.Scale,
                DepthTest = info.DepthTest, Falloff = info.Falloff,
                Diffuse = info.Diffuse
            };
            return float.IsFinite(paint.R + paint.G + paint.B + paint.Alpha + paint.Scale);
        }

        internal static byte[] RetintImported(
            byte[] source, (float R, float G, float B)? color, bool? throughWalls,
            float? alpha = null, float? strength = null)
        {
            var data = (byte[])source.Clone();
            if (data.Length <= ZBufferTestOffset) return data;
            string sig = Encoding.ASCII.GetString(data, 0, 4);
            if (sig is not ("BGSM" or "BGEM")) return data;
            if (color is { } c)
            {
                float peak = 1f;
                if (TryReadBgemPaint(data, out var paint))
                    peak = Math.Max(paint.R, Math.Max(paint.G, paint.B));
                if (peak <= 0f) peak = 1f;
                var tinted = (byte[])data.Clone();
                int p = 8;
                uint version = BitConverter.ToUInt32(tinted, 4);
                if (sig == "BGSM"
                        ? TryTintColors(ref tinted, sig, c.R, c.G, c.B, 1f, out _)
                        : TryWalkSharedHeader(tinted, version, ref p, out _) &&
                          TryWalkBgemAndTint(tinted, version, ref p, c.R * peak, c.G * peak, c.B * peak, out _))
                    data = tinted;
            }
            if (alpha is { } a) WriteFloat(data, 28, a);
            if (strength is { } s && TryWalkGlow(source, paint: false, opt: null, out var info, out _))
                WriteFloat(data, info.ScaleOffset, s / Math.Max(1f, Math.Max(info.R, Math.Max(info.G, info.B))));
            if (throughWalls is { } through && through == (data[ZBufferTestOffset] != 0))
            {
                data[ZBufferTestOffset] = (byte)(through ? 0 : 1);
                if (through) data[ZBufferWriteOffset] = 0;
            }
            return data;
        }

        private static bool TryWalkGlow(byte[] data, bool paint, GlowOptions? opt, out GlowPaintInfo info, out string? error)
        {
            info = new GlowPaintInfo();
            error = null;
            if (data == null || data.Length < 64)
            {
                error = "Glow BGEM too small.";
                return false;
            }

            if (Encoding.ASCII.GetString(data, 0, 4) != "BGEM")
            {
                error = "Glow file is not a BGEM.";
                return false;
            }

            uint version = BitConverter.ToUInt32(data, 4);
            if (version < 20)
            {
                error = $"Glow BGEM version {version} is older than the game template.";
                return false;
            }

            if (data.Length > 48)
            {
                info.DepthTest = data[ZBufferTestOffset] != 0;
                info.Alpha = BitConverter.ToSingle(data, 28);
                if (paint && opt != null)
                {
                    if (opt.UvScale > 0f && Math.Abs(opt.UvScale - 1f) > 0.001f)
                    {
                        float uvScale = Math.Clamp(opt.UvScale, 0.1f, 32f);
                        WriteFloat(data, 20, uvScale);
                        WriteFloat(data, 24, uvScale);
                    }
                    WriteFloat(data, 28, Clamp01(opt.Alpha));
                    data[ZBufferWriteOffset] = (byte)(opt.ZBufferWrite && !opt.ThroughWalls ? 1 : 0);
                    data[ZBufferTestOffset] = (byte)(opt.ThroughWalls ? 0 : 1);
                    data[48] = (byte)(opt.TwoSided ? 1 : 0);
                    if (opt.Additive && data.Length >= 41)
                        BitConverter.TryWriteBytes(data.AsSpan(37, 4), 0u);
                    info.Alpha = Clamp01(opt.Alpha);
                    info.DepthTest = data[ZBufferTestOffset] != 0;
                }
            }

            int p = 8;
            if (!TryWalkSharedHeader(data, version, ref p, out error))
                return false;

            int texCount = version >= 10 ? 8 : 5;
            for (int i = 0; i < texCount; i++)
            {
                if (!TryReadString(data, ref p, out var slot, out error))
                    return false;
                if (i == 0) info.Diffuse = slot;
            }

            if (version >= 21)
            {
                if (!SkipString(data, ref p, out error)) return false;
                if (!SkipString(data, ref p, out error)) return false;
                if (!Need(data, ref p, 1, out error)) return false;
                byte glassEnabled = data[p - 1];
                if (glassEnabled != 0)
                {
                    if (!Need(data, ref p, 12, out error)) return false;
                    if (!Need(data, ref p, 4, out error)) return false;
                    if (version >= 22 && !Need(data, ref p, 4, out error)) return false;
                    if (!Need(data, ref p, 4, out error)) return false;
                }
            }

            if (version >= 10 && !Need(data, ref p, 1 + 4, out error))
                return false;

            if (!Need(data, ref p, 6, out error)) return false;
            info.Falloff = data[p - 4] != 0;
            if (paint && opt != null)
            {
                data[p - 5] = 0;
                data[p - 4] = (byte)(opt.Falloff ? 1 : 0);
                data[p - 3] = (byte)(opt.FalloffColor ? 1 : 0);
            }

            if (!Need(data, ref p, 12, out error)) return false;
            info.R = BitConverter.ToSingle(data, p - 12);
            info.G = BitConverter.ToSingle(data, p - 8);
            info.B = BitConverter.ToSingle(data, p - 4);
            if (paint && opt != null)
            {
                float cr = Clamp01(opt.R);
                float cg = Clamp01(opt.G);
                float cb = Clamp01(opt.B);
                WriteFloat(data, p - 12, cr);
                WriteFloat(data, p - 8, cg);
                WriteFloat(data, p - 4, cb);
                info.R = cr;
                info.G = cg;
                info.B = cb;
            }

            if (!Need(data, ref p, 4, out error)) return false;
            info.Scale = BitConverter.ToSingle(data, p - 4);
            info.ScaleOffset = p - 4;
            if (paint && opt != null)
                WriteFloat(data, p - 4, Math.Clamp(opt.ColorScale, 0.15f, 8f));

            if (!Need(data, ref p, 16, out error)) return false;
            if (paint && opt != null && opt.Falloff)
            {
                WriteFloat(data, p - 16, opt.FalloffStartAngle);
                WriteFloat(data, p - 12, opt.FalloffStopAngle);
                WriteFloat(data, p - 8, opt.FalloffStartOpacity);
                WriteFloat(data, p - 4, opt.FalloffStopOpacity);
            }

            if (!Need(data, ref p, 4, out error)) return false;
            if (paint)
                WriteFloat(data, p - 4, 0f);

            if (!Need(data, ref p, 1 + 4, out error)) return false;

            if (version >= 11)
            {
                if (!Need(data, ref p, 12, out error)) return false;
                if (paint && opt != null)
                {
                    WriteFloat(data, p - 12, Clamp01(opt.R));
                    WriteFloat(data, p - 8, Clamp01(opt.G));
                    WriteFloat(data, p - 4, Clamp01(opt.B));
                }
            }

            if (version >= 15 && !Need(data, ref p, 12, out error)) return false;
            if (version >= 16 && !Need(data, ref p, 1, out error)) return false;
            if (version >= 20 && !Need(data, ref p, 1, out error)) return false;

            if (p != data.Length)
            {
                error = $"Glow BGEM layout mismatch (parsed {p} of {data.Length} bytes).";
                return false;
            }

            return true;
        }

        private static bool TryReadTextureSlots(byte[] data, int count, out List<string> slots, out string? error)
        {
            slots = new List<string>();
            error = null;
            if (data == null || data.Length < 16)
            {
                error = "Material too small.";
                return false;
            }

            uint version = BitConverter.ToUInt32(data, 4);
            int p = 8;
            if (!TryWalkSharedHeader(data, version, ref p, out error))
                return false;

            for (int i = 0; i < count; i++)
            {
                if (!TryReadString(data, ref p, out var text, out error))
                    return false;
                slots.Add(text);
            }

            return true;
        }

        private static bool TrySpliceTextureSlots(byte[] data, List<string> slots, out byte[] spliced, out string? error)
        {
            spliced = Array.Empty<byte>();
            error = null;
            uint version = BitConverter.ToUInt32(data, 4);
            int p = 8;
            if (!TryWalkSharedHeader(data, version, ref p, out error))
                return false;

            int start = p;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!SkipString(data, ref p, out error))
                    return false;
            }

            using var ms = new MemoryStream(data.Length + 256);
            using var bw = new BinaryWriter(ms);
            bw.Write(data, 0, start);
            foreach (var slot in slots)
                WriteBgsmString(bw, NormalizeMaterialTexture(slot));
            bw.Write(data, p, data.Length - p);
            spliced = ms.ToArray();
            return true;
        }

        private static bool TryReadString(byte[] data, ref int p, out string text, out string? error)
        {
            text = "";
            error = null;
            int start = p;
            if (!SkipString(data, ref p, out error))
                return false;
            int len = BitConverter.ToInt32(data, start);
            text = Encoding.ASCII.GetString(data, start + 4, Math.Max(0, len - 1));
            return true;
        }

        private static bool TryLoadGlassTemplate(out byte[] template, out string? error)
        {
            template = Array.Empty<byte>();
            error = null;
            var asm = typeof(EspMaterialWriter).Assembly;
            string? name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("weaponsrack_glass_white.bgem", StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                error = "Weapons-rack glow template is not embedded.";
                return false;
            }

            using var stream = asm.GetManifestResourceStream(name);
            if (stream == null)
            {
                error = "Weapons-rack glow template could not be opened.";
                return false;
            }

            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            template = ms.ToArray();
            if (template.Length < 64 || Encoding.ASCII.GetString(template, 0, 4) != "BGEM")
            {
                error = "Weapons-rack glow template is not a BGEM.";
                return false;
            }

            return true;
        }

        public static string SanitizeMaterialFileName(string seed)
        {
            var sb = new StringBuilder();
            foreach (char c in (seed ?? "glow").ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c) || c is '_' or '-')
                    sb.Append(c);
                else if (c is '/' or '\\' or ' ' or '.')
                    sb.Append('_');
            }
            if (sb.Length == 0) sb.Append("glow");
            if (sb.Length > 48) sb.Length = 48;
            return sb.ToString();
        }
    }
}
