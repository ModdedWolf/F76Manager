using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>
    /// Hologram look: the item's own shapes drawn as flickering scan lines, copied
    /// from the game's holographic power armor helmet (Commissioner Chaos).
    /// </summary>
    public static partial class EspNifWriter
    {
        /// <summary>Texture distance per game unit on the game's hologram helmet.</summary>
        internal const float HologramUvPerUnit = 0.00572f;

        /// <summary>The helmet is about this tall. Other sizes get finer or coarser lines.</summary>
        private const float HologramReferenceSize = 30f;

        /// <summary>One frame of the game's animation.</summary>
        private const float HologramFrame = 1f / 30f;

        /// <summary>Frames until the game's animation starts over.</summary>
        private const int HologramFrames = 16;

        /// <summary>The game's own speed is too hectic on most items.</summary>
        internal const float DefaultHologramSpeed = 0.5f;

        internal static float ClampHologramSpeed(float speed) =>
            speed > 0f ? Math.Clamp(speed, 0.1f, 2f) : DefaultHologramSpeed;

        /// <summary>
        /// How dense the lines are for an item of this size. Small items get finer
        /// lines so they still show several, large ones get coarser lines.
        /// </summary>
        internal static float HologramDensity(float extent)
        {
            if (!(extent > 0f)) return HologramUvPerUnit;
            float density = HologramUvPerUnit * Math.Clamp(MathF.Sqrt(HologramReferenceSize / extent), 0.35f, 2.5f);
            // Half-float texture coordinates lose the lines above this.
            return Math.Min(density, 2f / extent);
        }

        /// <summary>
        /// Lay level scan lines over every converted shape and add the flicker.
        /// The item's own texture coordinates would scatter the lines in all directions.
        /// </summary>
        private static void ApplyHologram(
            uint bsVersion, int blockCount, Dictionary<string, string> mapped, float colorScale, float speed,
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, List<string> strings)
        {
            var glowPaths = new HashSet<string>(mapped.Values.Select(MatKey), StringComparer.OrdinalIgnoreCase);
            string TypeAt(int i)
            {
                int ti = rawList[i] & 0x7FFF;
                return ti < typeList.Count ? typeList[ti] : "";
            }

            var parents = BuildNodeParentMap(blocks, rawList, typeList);
            var cache = new Dictionary<int, WorldXform>();
            var shaders = new SortedSet<int>();
            var heights = new List<(int Shape, float[] Z)>();
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            bool skinned = false;

            for (int i = 0; i < blockCount; i++)
            {
                if (!GeometryTypes.Contains(TypeAt(i)) ||
                    !TryGetShaderRefOffset(blocks[i], bsVersion, out int shaderOff)) continue;
                int shader = BitConverter.ToInt32(blocks[i], shaderOff);
                if (shader < 0 || shader >= blockCount || TypeAt(shader) != "BSEffectShaderProperty" ||
                    blocks[shader].Length != 12) continue;
                int name = BitConverter.ToInt32(blocks[shader], 0);
                if (name < 0 || name >= strings.Count || !glowPaths.Contains(MatKey(strings[name]))) continue;
                shaders.Add(shader);

                bool hasSkin = BitConverter.ToInt32(blocks[i], shaderOff - 4) >= 0;
                skinned |= hasSkin;
                if (!TryReadShapeTriangles(blocks[i], bsVersion, out var positions, out _)) continue;
                if (!TryGetShapeTransform(blocks[i], out float tx, out float ty, out float tz, out var rot, out float scale))
                    continue;
                var world = new WorldXform
                {
                    R0 = rot[0], R1 = rot[1], R2 = rot[2], R3 = rot[3], R4 = rot[4], R5 = rot[5],
                    R6 = rot[6], R7 = rot[7], R8 = rot[8], Tx = tx, Ty = ty, Tz = tz, Scale = scale
                };
                // Skinned shapes are placed by their bones, not by the node above them.
                if (!hasSkin && parents.TryGetValue(i, out int parent) &&
                    TryGetNodeWorldXform(blocks, rawList, typeList, parents, cache, parent, out var node))
                    world = MulXform(node, world);

                var z = new float[positions.Length / 3];
                for (int v = 0; v < z.Length; v++)
                {
                    TransformPoint(world, positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2],
                        out float x, out float y, out z[v]);
                    if (!float.IsFinite(x + y + z[v])) { z[v] = 0f; continue; }
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    minZ = Math.Min(minZ, z[v]); maxZ = Math.Max(maxZ, z[v]);
                }
                heights.Add((i, z));
            }

            if (heights.Count > 0)
            {
                float density = HologramDensity(Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ)));
                foreach (var (shape, z) in heights)
                    WriteHologramUvs(blocks[shape], bsVersion, z, maxZ, density);
            }

            foreach (int shader in shaders)
                AddHologramAnimation(blocks, rawList, typeList, shader, colorScale, ClampHologramSpeed(speed));

            // The game sets this on its own holograms lying in the world, but not on worn ones.
            if (shaders.Count > 0 && !skinned)
                TryEnsureRootAnimatedFlag(blocks, rawList, typeList, strings);
        }

        /// <summary>
        /// The scan-line texture is a 4x4 sheet of animation frames. Staying in the middle
        /// of one column keeps its frame borders off the item; only the height changes.
        /// </summary>
        private static void WriteHologramUvs(byte[] shape, uint bsVersion, float[] z, float top, float density)
        {
            if (!TryReadShapeVertexLayout(shape, bsVersion, out ulong desc, out int stride, out _,
                    out int start, out ushort vertexCount, out _)) return;
            int uvOffset = (int)((desc >> 8) & 0xF) * 4;
            bool hasUv = ((desc >> 45) & 1) != 0;
            if (!hasUv || uvOffset + 4 > stride || z.Length < vertexCount) return;
            ushort u = EspMarkerFactory.FloatToHalf(0.125f);
            for (int v = 0; v < vertexCount; v++)
            {
                int at = start + v * stride + uvOffset;
                BitConverter.TryWriteBytes(shape.AsSpan(at, 2), u);
                BitConverter.TryWriteBytes(shape.AsSpan(at + 2, 2), EspMarkerFactory.FloatToHalf((top - z[v]) * density));
            }
        }

        /// <summary>
        /// The three animations on the game's hologram helmet: stepping through the texture's
        /// rows and columns, and a fast brightness flicker. Lower speeds stretch all three.
        /// </summary>
        private static void AddHologramAnimation(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, int shader, float colorScale, float speed)
        {
            const int brightness = 0, columns = 11, rows = 13;
            float frame = HologramFrame / speed;
            float loop = HologramFrames * frame;

            var rowKeys = Enumerable.Range(0, 5)
                .Select(i => (Time: i * 4 * frame, Value: i % 4 * 0.25f)).ToArray();
            var columnKeys = Enumerable.Range(0, 17)
                .Select(i => (Time: i * frame, Value: i % 4 * 0.25f)).ToArray();
            float dim = colorScale * (1.4f / 1.7f);
            var flickerKeys = new[]
            {
                (Time: 0f, Value: colorScale), (Time: 2 * frame, Value: dim),
                (Time: 4 * frame, Value: colorScale)
            };

            int first = blocks.Count;
            AddFloatAnimation(rows, loop, rowKeys, stepped: true, last: false);
            AddFloatAnimation(columns, loop, columnKeys, stepped: true, last: false);
            AddFloatAnimation(brightness, 4 * frame, flickerKeys, stepped: false, last: true);
            BitConverter.TryWriteBytes(blocks[shader].AsSpan(8, 4), first);

            void AddFloatAnimation(int variable, float stop, (float Time, float Value)[] keys, bool stepped, bool last)
            {
                int index = blocks.Count;

                // next, flags (cycle + active), frequency, phase, start, stop, target, interpolator, variable
                using (var ms = new MemoryStream(34))
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write(last ? -1 : index + 3);
                    bw.Write((ushort)0x48);
                    bw.Write(1f);
                    bw.Write(0f);
                    bw.Write(0f);
                    bw.Write(stop);
                    bw.Write(shader);
                    bw.Write(index + 1);
                    bw.Write(variable);
                    blocks.Add(ms.ToArray());
                }
                rawList.Add(TypeIndex("BSEffectShaderPropertyFloatController"));

                var interpolator = new byte[8];
                BitConverter.TryWriteBytes(interpolator.AsSpan(0, 4), -float.MaxValue);
                BitConverter.TryWriteBytes(interpolator.AsSpan(4, 4), index + 2);
                blocks.Add(interpolator);
                rawList.Add(TypeIndex("NiFloatInterpolator"));

                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write((uint)keys.Length);
                    bw.Write(stepped ? 5u : 2u); // constant or quadratic keys
                    foreach (var (time, value) in keys)
                    {
                        bw.Write(time);
                        bw.Write(value);
                        if (stepped) continue;
                        bw.Write(0f); // forward tangent
                        bw.Write(0f); // backward tangent
                    }
                    blocks.Add(ms.ToArray());
                }
                rawList.Add(TypeIndex("NiFloatData"));
            }

            ushort TypeIndex(string type)
            {
                int index = IndexOfType(typeList, type);
                if (index < 0)
                {
                    index = typeList.Count;
                    typeList.Add(type);
                }
                return (ushort)index;
            }
        }

        /// <summary>The speed a hologram shader was built with, or the game's own if that is unclear.</summary>
        internal static float ReadHologramSpeed(NifFile nif, int shader)
        {
            const int rows = 13;
            try
            {
                int at = BitConverter.ToInt32(nif.Blocks[shader], 8);
                for (int i = 0; i < 16 && nif.TypeOf(at) == "BSEffectShaderPropertyFloatController"; i++)
                {
                    byte[] controller = nif.Blocks[at];
                    if (BitConverter.ToInt32(controller, 30) == rows)
                    {
                        float frequency = BitConverter.ToSingle(controller, 6);
                        float loop = BitConverter.ToSingle(controller, 18) - BitConverter.ToSingle(controller, 14);
                        float speed = HologramFrames * HologramFrame * frequency / loop;
                        return float.IsFinite(speed) && speed > 0f ? ClampHologramSpeed(speed) : 1f;
                    }
                    at = BitConverter.ToInt32(controller, 0);
                }
            }
            catch (ArgumentException) { } // the block is shorter than expected
            return 1f;
        }
    }
}
