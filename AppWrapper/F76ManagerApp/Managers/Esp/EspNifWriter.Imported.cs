using System;
using System.Collections.Generic;
using System.Linq;
using Xform = F76ManagerApp.Managers.Esp.EspAttachFrame.Xform;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>Reading other tools' meshes, and writing their markers into ours.</summary>
    public static partial class EspNifWriter
    {
        // FO76 stores shader options as CRC32 hashes of their names.
        private const uint ZBufferTestFlag = 1740048692;
        private const uint ZBufferWriteFlag = 3166356979;
        private const uint UseFalloffFlag = 3980660124;

        internal const float MarkerSpinSeconds = 4f;

        internal sealed class NifFile
        {
            public uint BsVersion;
            public string[] Types = Array.Empty<string>();
            public ushort[] Raw = Array.Empty<ushort>();
            public string[] Strings = Array.Empty<string>();
            public List<byte[]> Blocks = new();

            public string TypeOf(int block)
            {
                if (block < 0 || block >= Raw.Length) return "";
                int ti = Raw[block] & 0x7FFF;
                return ti < Types.Length ? Types[ti] : "";
            }

            public string NameOf(byte[] block) =>
                block.Length < 4 ? "" : NameAt(Strings, BitConverter.ToInt32(block, 0));
        }

        internal struct ShapeHeader
        {
            public int Skin, Shader, Alpha, Verts, Tris;
            public float X, Y, Z, Radius;
        }

        internal struct InlineEffect
        {
            public int ColorOffset;
            public float R, G, B, Alpha, Scale;
            public bool DepthTest, Falloff;
        }

        /// <summary>An imported shape with the shader it should be written with.</summary>
        public sealed class MarkerShape
        {
            public EspImportedShape Source { get; init; } = new();
            /// <summary>Material the shape points at. Ignored when <see cref="Inline"/> is set.</summary>
            public string Material { get; init; } = "";
            public byte[]? Inline { get; init; }
        }

        internal static bool TryOpen(byte[] nif, out NifFile file)
        {
            file = new NifFile();
            if (!TryParse(nif, out file.BsVersion, out int count, out file.Types, out file.Raw,
                    out var sizes, out var offsets, out file.Strings, out _, out _, out _, out _))
                return false;
            for (int i = 0; i < count; i++)
                file.Blocks.Add(nif.AsSpan(offsets[i], sizes[i]).ToArray());
            return true;
        }

        internal static bool IsGeometry(string type) => GeometryTypes.Contains(type);

        internal static Xform ReadPose(byte[] block)
        {
            var x = Xform.Identity;
            if (!TryGetShapeTransform(block, out x.Tx, out x.Ty, out x.Tz, out var r, out x.Scale))
                return Xform.Identity;
            x.R0 = r[0]; x.R1 = r[1]; x.R2 = r[2];
            x.R3 = r[3]; x.R4 = r[4]; x.R5 = r[5];
            x.R6 = r[6]; x.R7 = r[7]; x.R8 = r[8];
            return x;
        }

        private static void WritePose(byte[] block, in Xform x)
        {
            if (!TrySkipObjectNetPrefixToController(block, out int p)) return;
            p += 8; // controller + flags
            float[] values = EspModReader.ToPose(x);
            for (int i = 0; i < values.Length; i++)
                BitConverter.TryWriteBytes(block.AsSpan(p + i * 4, 4), values[i]);
        }

        internal static int ControllerOf(byte[] block) =>
            TrySkipObjectNetPrefixToController(block, out int p) ? BitConverter.ToInt32(block, p) : -1;

        /// <summary>How long a spinning node takes for one turn around Z, or our own speed if that is unclear.</summary>
        internal static float ReadSpinSeconds(NifFile nif, int node)
        {
            try
            {
                int controller = ControllerOf(nif.Blocks[node]);
                if (nif.TypeOf(controller) != "NiTransformController") return MarkerSpinSeconds;
                // next i32, flags u16, frequency/phase/start/stop f32, target i32, interpolator i32
                float frequency = BitConverter.ToSingle(nif.Blocks[controller], 6);
                int interpolator = BitConverter.ToInt32(nif.Blocks[controller], 26);
                if (nif.TypeOf(interpolator) != "NiTransformInterpolator") return MarkerSpinSeconds;
                int dataIndex = BitConverter.ToInt32(nif.Blocks[interpolator], 32);
                if (nif.TypeOf(dataIndex) != "NiTransformData") return MarkerSpinSeconds;

                const int xyzRotation = 4;
                byte[] data = nif.Blocks[dataIndex];
                if (BitConverter.ToInt32(data, 0) == 0 || BitConverter.ToInt32(data, 4) != xyzRotation)
                    return MarkerSpinSeconds;
                int p = 8;
                for (int axis = 0; axis < 3; axis++)
                {
                    int keys = BitConverter.ToInt32(data, p);
                    p += 4;
                    if (keys == 0) continue;
                    int size = BitConverter.ToInt32(data, p) switch { 2 => 16, 3 => 20, _ => 8 };
                    p += 4;
                    int last = p + (keys - 1) * size;
                    if (axis == 2 && keys > 1)
                    {
                        float time = BitConverter.ToSingle(data, last) - BitConverter.ToSingle(data, p);
                        float turn = BitConverter.ToSingle(data, last + 4) - BitConverter.ToSingle(data, p + 4);
                        float seconds = time / (turn / (MathF.PI * 2f)) / frequency;
                        if (Math.Abs(seconds) is >= 0.1f and <= 600f) return seconds;
                    }
                    p += keys * size;
                }
            }
            catch (ArgumentException) { } // the block is shorter than expected
            return MarkerSpinSeconds;
        }

        internal static List<int> ChildrenOf(byte[] node)
        {
            var kids = new List<int>();
            if (!TryGetNodeChildren(node, out int start, out uint count)) return kids;
            for (int i = 0; i < count && start + i * 4 + 4 <= node.Length; i++)
                kids.Add(BitConverter.ToInt32(node, start + i * 4));
            return kids;
        }

        internal static bool TryReadShapeHeader(byte[] shape, uint bsVersion, out ShapeHeader h)
        {
            h = default;
            if (!TryGetShaderRefOffset(shape, bsVersion, out int p) || p + 22 > shape.Length ||
                !TryGetShapeBound(shape, out h.X, out h.Y, out h.Z, out h.Radius)) return false;
            h.Skin = BitConverter.ToInt32(shape, p - 4);
            h.Shader = BitConverter.ToInt32(shape, p);
            h.Alpha = BitConverter.ToInt32(shape, p + 4);
            h.Tris = BitConverter.ToInt32(shape, p + 16);
            h.Verts = BitConverter.ToUInt16(shape, p + 20);
            return true;
        }

        /// <summary>Copy a block without its name, extra data and controller.</summary>
        internal static byte[] DetachBlock(byte[] block)
        {
            if (!TrySkipObjectNetPrefixToController(block, out int controller)) return block;
            var copy = new byte[block.Length - (controller - 8)];
            Buffer.BlockCopy(block, controller, copy, 8, block.Length - controller);
            BitConverter.TryWriteBytes(copy.AsSpan(0, 4), -1);
            BitConverter.TryWriteBytes(copy.AsSpan(8, 4), -1);
            return copy;
        }

        /// <summary>Copy a shape so it no longer points at anything in its old file.</summary>
        internal static bool TryDetachShape(NifFile nif, int index, out byte[] shape, out byte[]? alpha)
        {
            shape = Array.Empty<byte>();
            alpha = null;
            byte[] block = nif.Blocks[index];
            if (nif.BsVersion != 155 || !TryReadShapeHeader(block, nif.BsVersion, out var h) || h.Skin >= 0 ||
                !TryReadShapeTriangles(block, nif.BsVersion, out _, out _)) return false;
            shape = DetachBlock(block);
            TryGetShaderRefOffset(shape, nif.BsVersion, out int shader);
            const int collision = 8 + 4 + 4 + 12 + 36 + 4;
            BitConverter.TryWriteBytes(shape.AsSpan(collision, 4), -1);
            BitConverter.TryWriteBytes(shape.AsSpan(shader, 4), -1);
            BitConverter.TryWriteBytes(shape.AsSpan(shader + 4, 4), -1);
            if (nif.TypeOf(h.Alpha) == "NiAlphaProperty")
                alpha = DetachBlock(nif.Blocks[h.Alpha]);
            return true;
        }

        /// <summary>Color and depth of an effect shader that carries its settings in the mesh.</summary>
        internal static bool TryReadInlineEffect(byte[] block, out InlineEffect effect)
        {
            effect = default;
            if (!TrySkipObjectNetPrefixToController(block, out int p)) return false;
            p += 4;
            if (p + 8 > block.Length) return false;
            uint flags = BitConverter.ToUInt32(block, p);
            uint moreFlags = BitConverter.ToUInt32(block, p + 4);
            p += 8;
            if (flags > 64 || moreFlags > 64 || p + (flags + moreFlags) * 4 + 20 > block.Length) return false;
            for (uint i = 0; i < flags + moreFlags; i++, p += 4)
            {
                uint flag = BitConverter.ToUInt32(block, p);
                if (flag == ZBufferTestFlag) effect.DepthTest = true;
                if (flag == UseFalloffFlag) effect.Falloff = true;
            }
            p += 16; // UV offset + scale
            int texture = BitConverter.ToInt32(block, p);
            if (texture is < 0 or > 1024) return false;
            p += 4 + texture + 4 + 16 + 4; // path, clamp bytes, falloff, refraction power
            if (p + 20 > block.Length) return false;
            effect.ColorOffset = p;
            effect.R = BitConverter.ToSingle(block, p);
            effect.G = BitConverter.ToSingle(block, p + 4);
            effect.B = BitConverter.ToSingle(block, p + 8);
            effect.Alpha = BitConverter.ToSingle(block, p + 12);
            effect.Scale = BitConverter.ToSingle(block, p + 16);
            return float.IsFinite(effect.R + effect.G + effect.B + effect.Alpha + effect.Scale);
        }

        /// <summary>Recolor an in-mesh effect shader, keeping how bright it was.</summary>
        internal static byte[] RetintInlineEffect(
            byte[] block, (float R, float G, float B)? color, bool? throughWalls,
            float? alpha = null, float? strength = null)
        {
            if (!TryReadInlineEffect(block, out var effect)) return block;
            var data = (byte[])block.Clone();
            if (color is { } c)
            {
                float peak = Math.Max(effect.R, Math.Max(effect.G, effect.B));
                if (peak <= 0f) peak = 1f;
                BitConverter.TryWriteBytes(data.AsSpan(effect.ColorOffset, 4), c.R * peak);
                BitConverter.TryWriteBytes(data.AsSpan(effect.ColorOffset + 4, 4), c.G * peak);
                BitConverter.TryWriteBytes(data.AsSpan(effect.ColorOffset + 8, 4), c.B * peak);
            }
            if (alpha is { } a) BitConverter.TryWriteBytes(data.AsSpan(effect.ColorOffset + 12, 4), a);
            if (strength is { } s)
            {
                float peak = Math.Max(1f, Math.Max(effect.R, Math.Max(effect.G, effect.B)));
                BitConverter.TryWriteBytes(data.AsSpan(effect.ColorOffset + 16, 4), s / peak);
            }
            if (throughWalls is not { } through || through != effect.DepthTest) return data;

            TrySkipObjectNetPrefixToController(data, out int p);
            p += 4;
            int count = BitConverter.ToInt32(data, p);
            var flags = new List<uint>();
            for (int i = 0; i < count; i++)
            {
                uint flag = BitConverter.ToUInt32(data, p + 8 + i * 4);
                if (flag is not (ZBufferTestFlag or ZBufferWriteFlag)) flags.Add(flag);
            }
            if (!through) flags.Add(ZBufferTestFlag);
            var rebuilt = new List<byte>(data.Length + 4);
            rebuilt.AddRange(data.AsSpan(0, p).ToArray());
            rebuilt.AddRange(BitConverter.GetBytes(flags.Count));
            rebuilt.AddRange(data.AsSpan(p + 4, 4).ToArray());
            foreach (uint flag in flags) rebuilt.AddRange(BitConverter.GetBytes(flag));
            rebuilt.AddRange(data.AsSpan(p + 8 + count * 4).ToArray());
            return rebuilt.ToArray();
        }

        /// <summary>Preview geometry of an imported marker shape.</summary>
        internal static bool TryReadImportedTriangles(EspImportedShape shape, out float[] positions, out uint[] indices) =>
            TryReadShapeTriangles(shape.Block, 155, out positions, out indices);

        /// <summary>Put another mod's glow and markers back under the root, one node per marker.</summary>
        private static bool TryAppendImportedMarkers(
            List<byte[]> blocks, List<ushort> raw, List<string> types, List<string> strings,
            EspImportedMesh mesh, IReadOnlyList<List<MarkerShape>> groups, IReadOnlyList<MarkerShape> glow,
            EspLook look, in Xform attachFrame)
        {
            if (blocks.Count == 0) return false;
            string rootType = types[raw[0] & 0x7FFF];
            if (rootType is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSOrderedNode" or "BSMultiBoundNode"))
                return false;
            if (!EspAttachFrame.TryInvert(attachFrame, out var toPart)) toPart = Xform.Identity;

            int StringIndex(string name)
            {
                int i = IndexOfString(strings, name);
                if (i >= 0) return i;
                strings.Add(name);
                return strings.Count - 1;
            }
            int Add(byte[] block, string type)
            {
                int i = IndexOfType(types, type);
                if (i < 0)
                {
                    i = types.Count;
                    types.Add(type);
                }
                blocks.Add(block);
                raw.Add((ushort)i);
                return blocks.Count - 1;
            }
            bool AddChild(int node, int child)
            {
                if (!TryExtendNodeChildren(blocks[node], child, out var grown)) return false;
                blocks[node] = grown;
                return true;
            }

            List<int> AddShapes(IReadOnlyList<MarkerShape> list)
            {
                var shapes = new List<int>();
                foreach (var shape in list)
                {
                    var block = (byte[])shape.Source.Block.Clone();
                    if (!TryGetShaderRefOffset(block, 155, out int shaderOffset)) continue;
                    byte[]? shader = shape.Inline;
                    if (shader == null)
                    {
                        shader = new byte[12];
                        BitConverter.TryWriteBytes(shader.AsSpan(0, 4), StringIndex(NormalizeMat(shape.Material)));
                        BitConverter.TryWriteBytes(shader.AsSpan(8, 4), -1);
                    }
                    int shaderBlock = Add(shader, shape.Source.ShaderType);
                    int alphaBlock = shape.Source.Alpha == null ? -1 : Add(shape.Source.Alpha, "NiAlphaProperty");

                    BitConverter.TryWriteBytes(block.AsSpan(0, 4), StringIndex("esp_original"));
                    WritePose(block, EspModReader.FromPose(shape.Source.Pose));
                    BitConverter.TryWriteBytes(block.AsSpan(shaderOffset, 4), shaderBlock);
                    BitConverter.TryWriteBytes(block.AsSpan(shaderOffset + 4, 4), alphaBlock);
                    shapes.Add(Add(block, shape.Source.Type));
                }
                return shapes;
            }

            bool added = false, animated = false;
            foreach (int shape in AddShapes(glow)) added |= AddChild(0, shape);
            for (int g = 0; g < groups.Count; g++)
            {
                var shapes = AddShapes(groups[g]);
                if (shapes.Count == 0) continue;

                bool billboard = mesh.Groups[g].Billboard;
                bool spin = EspModReader.ShouldSpin(mesh, g, look);
                int firstChild = shapes[0];
                int holder = -1;
                if (spin)
                {
                    holder = Add(BuildMarkerNiNode(StringIndex("esp_spin"), 0, 0, 0, null, firstChild, -1), "NiNode");
                    firstChild = holder;
                }
                int name = StringIndex("esp_marker");
                byte[] node = billboard
                    ? BuildMarkerBillboardNode(name, 0, 0, 0, null, firstChild, -1)
                    : BuildMarkerNiNode(name, 0, 0, 0, null, firstChild, -1);
                WritePose(node, EspAttachFrame.Mul(toPart, EspModReader.PoseGroup(mesh, g, look, attachFrame)));
                int marker = Add(node, billboard ? "NiBillboardNode" : "NiNode");
                foreach (int shape in shapes.Skip(1)) AddChild(spin ? holder : marker, shape);

                if (!AddChild(0, marker)) return added;
                if (spin) TryAttachMarkerSpin(blocks, raw, types, holder, mesh.Groups[g].SpinSeconds);
                animated |= spin || billboard;
                added = true;
            }
            if (animated) TryEnsureRootAnimatedFlag(blocks, raw, types, strings);
            return added;
        }

        /// <summary>
        /// Some tools leave the old size on shaders they shrank to a material name.
        /// The game reads those fine, so correct the sizes instead of giving up.
        /// </summary>
        private static bool TryFixShaderSizes(
            byte[] file, int start, string[] types, ushort[] raw, string[] strings, int[] sizes, int[] offsets)
        {
            int cursor = start;
            for (int i = 0; i < sizes.Length; i++)
            {
                if (cursor > file.Length) return false;
                int ti = raw[i] & 0x7FFF;
                string type = ti < types.Length ? types[ti] : "";
                if (type is "BSLightingShaderProperty" or "BSEffectShaderProperty" && sizes[i] > 12 &&
                    cursor + 12 <= file.Length &&
                    IsMaterialPath(NameAt(strings, BitConverter.ToInt32(file, cursor))))
                    sizes[i] = 12;
                offsets[i] = cursor;
                cursor += sizes[i];
            }
            return cursor <= file.Length;
        }
    }
}
