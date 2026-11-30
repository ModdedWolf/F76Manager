using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>
    /// Builds FO76-compatible marker geometry. Vertex layout matches what the
    /// game reads: stride/offsets in the desc, half-float UVs, byte normals.
    /// Arrow / letter / icon proportions come from PintSize and vendor markers.
    /// </summary>
    public static class EspMarkerFactory
    {
        // PintSize Arrow / EspGlow: half xyz+bitangentX (8) + half UV (4) + packed normal (4) + packed tangent (4) = 20.
        public const int Fo76VertexStride = 20;
        public const int Fo76UvOffset = 8;
        public const int Fo76NormalOffset = 12;
        public const int Fo76TangentOffset = 16;
        /// <summary>NiAVObject flags used by PintSize EspGlow (selective update).</summary>
        public const uint Fo76AvObjectFlags = 0x0Eu;
        public const float DefaultMarkerScale = 1.5f;
        public const float MinMarkerScale = 0.5f;
        public const float MaxMarkerScale = 4f;
        public const float DefaultMarkerGap = 32f;
        public const float MinMarkerGap = 0f;
        public const float MaxMarkerGap = 512f;
        public const float BeamHeight = 30000f;
        /// <summary>PintSize Arrow extents at scale 1 (flat chevron, tip down along −Z / shaft +Z).</summary>
        public const float ArrowBaseLength = 127f;
        /// <summary>Shaft length from tip to tail (vertical when tip-down).</summary>
        public const float ArrowBaseHeight = 127f;
        public const float ArrowBaseWidth = 38f;
        public const float ArrowBaseThickness = 12f;

        /// <summary>
        /// Marker size scale. Legacy gap fractions under 0.5 become the default 1.5.
        /// </summary>
        public static float NormalizeMarkerScale(float value)
        {
            if (!float.IsFinite(value) || value < MinMarkerScale)
                return DefaultMarkerScale;
            return Math.Clamp(value, MinMarkerScale, MaxMarkerScale);
        }

        /// <summary>Gap from body top to marker tip. Non-finite values become the default.</summary>
        public static float NormalizeMarkerGap(float value)
        {
            if (!float.IsFinite(value))
                return DefaultMarkerGap;
            return Math.Clamp(value, MinMarkerGap, MaxMarkerGap);
        }

        public static byte[]? Create(string kind, EspMaterialWriter.GlowOptions glow)
        {
            string key = (kind ?? "").Trim().ToLowerInvariant();
            return key switch
            {
                "beam" => BuildSimpleNif("esp_beam", BuildBeamVertices(markerScale: DefaultMarkerScale), glow),
                "arrow" => BuildSimpleNif("esp_arrow", BuildArrowVertices(scale: DefaultMarkerScale), glow),
                "icon" => BuildSimpleNif("esp_icon", BuildIconVertices(scale: DefaultMarkerScale), glow),
                "letter" => BuildSimpleNif("esp_letter", BuildLetterVertices(scale: DefaultMarkerScale), glow),
                _ => null
            };
        }

        /// <summary>
        /// FO76 BSTriShape for a beam, arrow, icon, or letter. Geometry is Z-up so
        /// it stands above the cabinet when parented on the mesh node.
        /// <paramref name="meshExtent"/> drives beam pillar height. <paramref name="markerScale"/>
        /// sizes arrow / icon / letter (and beam thickness).
        /// </summary>
        public static byte[] BuildMarkerTriShape(
            string kind, int nameStringIndex, int shaderBlockIndex, uint bsVersion,
            float baseZ = 176f, float tx = 0f, float ty = 0f, float tz = 0f,
            float meshExtent = 128f, int alphaRef = -1, float markerScale = -1f)
        {
            float scale = NormalizeMarkerScale(markerScale >= 0f ? markerScale : DefaultMarkerScale);
            float extent = Math.Max(meshExtent, 32f);
            var geo = (kind ?? "").Trim().ToLowerInvariant() switch
            {
                "arrow" => BuildArrowVertices(baseZ, scale),
                "icon" => BuildIconVertices(baseZ, scale),
                "letter" => BuildLetterVertices(baseZ, scale),
                _ => BuildBeamVertices(baseZ, extent, scale)
            };
            return BuildTriShape(
                nameStringIndex, shaderBlockIndex, geo.Positions, geo.Indices, bsVersion,
                skinRef: -1, withNormalAndUv: true, tx, ty, tz, alphaRef);
        }

        /// <summary>
        /// Letter marker from typed text (A–Z, 0–9, spaces). Empty text uses a blank panel.
        /// When <paramref name="billboardPlane"/> is true, glyphs are vertically centered on the
        /// node origin for a FO76 NiBillboardNode child: flat XY card (z=0) when
        /// <paramref name="billboardXY"/> is true (vanilla layout), otherwise upright XZ (y=0).
        /// </summary>
        public static byte[] BuildLetterMarkerTriShape(
            string? text, int nameStringIndex, int shaderBlockIndex, uint bsVersion,
            float tx = 0f, float ty = 0f, float tz = 0f,
            float meshExtent = 128f, int alphaRef = -1, float markerScale = -1f,
            bool billboardPlane = false, string? font = null, bool billboardXY = false)
        {
            float scale = NormalizeMarkerScale(markerScale >= 0f ? markerScale : DefaultMarkerScale);
            var geo = BuildLetterTextGeometry(text, baseZ: 0f, scale: scale, billboardPlane: billboardPlane,
                font: font, billboardXY: billboardXY);
            return BuildTriShape(
                nameStringIndex, shaderBlockIndex, geo.Positions, geo.Indices, bsVersion,
                skinRef: -1, withNormalAndUv: true, tx, ty, tz, alphaRef);
        }

        /// <summary>Normalize letter font style: block (default), rounded, or thin.</summary>
        public static string NormalizeLetterFont(string? font)
        {
            string f = (font ?? "").Trim().ToLowerInvariant();
            return f is "rounded" or "thin" ? f : "block";
        }

        private static float LetterStrokeThickness(string font, float cell) => font switch
        {
            "thin" => Math.Max(0.8f, cell * 0.07f),
            "rounded" => Math.Max(1.6f, cell * 0.15f),
            _ => Math.Max(1.4f, cell * 0.13f)
        };

        /// <summary>
        /// Custom marker geometry (icon mesh copy, etc.) with FO76 vertex layout.
        /// Optional rotation is nine floats (row-major 3x3). Scale defaults to 1.
        /// Returns an empty array when the mesh exceeds 65,535 verts or has bad indices.
        /// </summary>
        public static byte[] BuildGeometryTriShape(
            int nameStringIndex, int shaderBlockIndex,
            float[] positions, uint[] indices, uint bsVersion,
            float tx = 0f, float ty = 0f, float tz = 0f, int alphaRef = -1,
            float[]? rotation = null, float scale = 1f, int skinRef = -1) =>
            BuildTriShape(
                nameStringIndex, shaderBlockIndex, positions, indices, bsVersion,
                skinRef, withNormalAndUv: true, tx, ty, tz, alphaRef, rotation, scale);

        /// <summary>FO76 BSTriShape vertex count is a ushort — never exceed this.</summary>
        public const int MaxTriShapeVertices = 65535;

        /// <summary>
        /// NiAlphaProperty with blending on (SrcAlpha / InvSrcAlpha). Size 15.
        /// </summary>
        public static byte[] BuildAlphaProperty()
        {
            using var ms = new MemoryStream(15);
            using var bw = new BinaryWriter(ms);
            bw.Write(-1); // name
            bw.Write(0u); // extra
            bw.Write(-1); // controller
            bw.Write((ushort)203); // alpha blend, SrcAlpha, InvSrcAlpha
            bw.Write((byte)0); // threshold
            return ms.ToArray();
        }

        /// <summary>
        /// Small nif whose one shape uses a 12-byte lighting shader, matching FO76.
        /// Used by tests and as a stand-in when a mesh cannot be read.
        /// </summary>
        public static byte[] CreateLightingFixture(
            string materialPath, string shapeType, int skinRef, int shaderController = -1)
        {
            string shape = string.IsNullOrWhiteSpace(shapeType) ? "BSTriShape" : shapeType;
            string mat = (materialPath ?? "materials\\test.bgsm").Replace('/', '\\');
            // Unit box so Outline can find hard edges. Bound: center Z=64, radius=128.
            var geo = BuildFixtureBox();
            var strings = new[] { "Item", "Shape", mat };
            var types = new[] { "NiNode", shape, "BSLightingShaderProperty" };

            byte[] node = BuildNiNode(nameIndex: 0, children: new[] { 1 });
            byte[] shader = BuildShader(nameIndex: 2, shaderController);
            // Normals required so Outline can push the shell outward.
            byte[] tri = BuildTriShape(1, 2, geo.Positions, geo.Indices, bsVersion: 155, skinRef, withNormalAndUv: true);

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.2.0.7\n"));
            bw.Write(0x14020007u);
            bw.Write((byte)1);
            bw.Write(12u);
            bw.Write(3u);
            bw.Write(155u);
            WriteExport(bw, "F76Manager");
            bw.Write(0u);
            WriteExport(bw, "ESP Fixture");
            WriteExport(bw, "");
            bw.Write((ushort)types.Length);
            foreach (var t in types) WriteSized(bw, t);
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)2);
            bw.Write((uint)node.Length);
            bw.Write((uint)tri.Length);
            bw.Write((uint)shader.Length);
            bw.Write((uint)strings.Length);
            bw.Write((uint)strings.Max(s => Encoding.Latin1.GetByteCount(s)));
            foreach (var s in strings) WriteSized(bw, s);
            bw.Write(0u);
            bw.Write(node);
            bw.Write(tri);
            bw.Write(shader);
            bw.Write(1u);
            bw.Write(0);
            return ms.ToArray();
        }

        /// <summary>
        /// Test nif with several dense lit shapes that share one material.
        /// Used to verify the icon marker soft-caps under the ushort vertex limit.
        /// </summary>
        public static byte[] CreateDenseMultiShapeFixture(
            string materialPath, int shapeCount, int vertsPerShape)
        {
            if (shapeCount < 1) shapeCount = 1;
            if (vertsPerShape < 3) vertsPerShape = 3;
            if (vertsPerShape > MaxTriShapeVertices) vertsPerShape = MaxTriShapeVertices;

            string mat = (materialPath ?? "materials\\test.bgsm").Replace('/', '\\');
            var stringList = new List<string> { "Item", mat };
            for (int i = 0; i < shapeCount; i++)
                stringList.Add("Shape" + i);
            var types = new[] { "NiNode", "BSTriShape", "BSLightingShaderProperty" };

            var children = new int[shapeCount];
            for (int i = 0; i < shapeCount; i++)
                children[i] = 1 + i; // shapes start at block 1; shader is last
            int shaderBlock = 1 + shapeCount;
            byte[] node = BuildNiNode(nameIndex: 0, children: children);
            byte[] shader = BuildShader(nameIndex: 1, controller: -1);

            var shapeBlocks = new List<byte[]>(shapeCount);
            for (int s = 0; s < shapeCount; s++)
            {
                BuildDenseGrid(vertsPerShape, s * 200f, out var pos, out var idx);
                byte[] tri = BuildTriShape(
                    nameIndex: 2 + s, shaderRef: shaderBlock, pos, idx, bsVersion: 155,
                    skinRef: -1, withNormalAndUv: true);
                if (tri.Length == 0)
                    throw new InvalidOperationException($"dense shape {s} rejected");
                shapeBlocks.Add(tri);
            }

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.2.0.7\n"));
            bw.Write(0x14020007u);
            bw.Write((byte)1);
            bw.Write(12u);
            int blockCount = 2 + shapeCount; // node + shapes + shader
            bw.Write((uint)blockCount);
            bw.Write(155u);
            WriteExport(bw, "F76Manager");
            bw.Write(0u);
            WriteExport(bw, "ESP Dense Fixture");
            WriteExport(bw, "");
            bw.Write((ushort)types.Length);
            foreach (var t in types) WriteSized(bw, t);
            bw.Write((ushort)0); // node
            for (int i = 0; i < shapeCount; i++)
                bw.Write((ushort)1); // BSTriShape
            bw.Write((ushort)2); // shader
            bw.Write((uint)node.Length);
            foreach (var tri in shapeBlocks)
                bw.Write((uint)tri.Length);
            bw.Write((uint)shader.Length);
            bw.Write((uint)stringList.Count);
            bw.Write((uint)stringList.Max(s => Encoding.Latin1.GetByteCount(s)));
            foreach (var s in stringList) WriteSized(bw, s);
            bw.Write(0u);
            bw.Write(node);
            foreach (var tri in shapeBlocks)
                bw.Write(tri);
            bw.Write(shader);
            bw.Write(1u);
            bw.Write(0);
            return ms.ToArray();
        }

        private static void BuildDenseGrid(int vertCount, float zOffset, out float[] positions, out uint[] indices)
        {
            // Fan from vertex 0 so index count stays manageable.
            positions = new float[vertCount * 3];
            for (int v = 0; v < vertCount; v++)
            {
                positions[v * 3] = (v % 256) * 0.5f;
                positions[v * 3 + 1] = (v / 256) * 0.5f;
                positions[v * 3 + 2] = zOffset;
            }
            int triCount = Math.Max(1, vertCount - 2);
            indices = new uint[triCount * 3];
            for (int t = 0; t < triCount; t++)
            {
                indices[t * 3] = 0;
                indices[t * 3 + 1] = (uint)(t + 1);
                indices[t * 3 + 2] = (uint)(t + 2);
            }
        }

        /// <summary>
        /// Read the vertex-desc ulong from a BSTriShape we authored.
        /// </summary>
        public static bool TryReadVertexDesc(byte[] shape, uint bsVersion, out ulong desc, out int descOffset)
        {
            desc = 0;
            descOffset = -1;
            if (shape == null || shape.Length < 64) return false;
            int p = 4 + 4; // name + extraCount
            uint extra = BitConverter.ToUInt32(shape, 4);
            p += (int)extra * 4;
            p += 4 + 4 + 12 + 36 + 4 + 4; // controller through collision
            p += 16; // bound
            if (bsVersion >= 155) p += 24;
            p += 4 + 4 + 4; // skin, shader, alpha
            if (p + 8 > shape.Length) return false;
            descOffset = p;
            desc = BitConverter.ToUInt64(shape, p);
            return true;
        }

        private static (float[] Positions, uint[] Indices) BuildFixtureBox()
        {
            // Box from z=-64..192 around the authored bound (0,0,64) r=128.
            // Winding is outward so Outline shell push expands the mesh.
            float s = 40f;
            float z0 = -64f, z1 = 192f;
            float[] p =
            {
                -s, -s, z0,  s, -s, z0,  s,  s, z0, -s,  s, z0,
                -s, -s, z1,  s, -s, z1,  s,  s, z1, -s,  s, z1
            };
            uint[] idx =
            {
                0, 2, 1, 0, 3, 2, // bottom (-Z)
                4, 5, 6, 4, 6, 7, // top (+Z)
                0, 1, 5, 0, 5, 4, // -Y
                1, 2, 6, 1, 6, 5, // +X
                2, 3, 7, 2, 7, 6, // +Y
                3, 0, 4, 3, 4, 7  // -X
            };
            return (p, idx);
        }

        /// <summary>
        /// Thin pillar from the item base up into the sky.
        /// Height is BeamHeight. Thickness follows markerScale.
        /// </summary>
        private static (float[] Positions, uint[] Indices) BuildBeamVertices(
            float baseZ = 0f, float meshExtent = 128f, float markerScale = DefaultMarkerScale)
        {
            float scale = NormalizeMarkerScale(markerScale);
            float s = Math.Max(2f, 4f * scale);
            float h = BeamHeight;
            float z0 = baseZ, z1 = baseZ + h;
            float[] p =
            {
                -s, -s, z0,  s, -s, z0,  s,  s, z0, -s,  s, z0,
                -s, -s, z1,  s, -s, z1,  s,  s, z1, -s,  s, z1
            };
            uint[] idx =
            {
                0,1,2, 0,2,3,
                4,6,5, 4,7,6,
                0,4,5, 0,5,1,
                1,5,6, 1,6,2,
                2,6,7, 2,7,3,
                3,7,4, 3,4,0
            };
            return (p, idx);
        }

        /// <summary>
        /// PintSize-style flat chevron, tip at local Z 0 aiming down, shaft up +Z.
        /// Scale 1 matches the reference size (~127 tall × 38 wide × 12 thick).
        /// </summary>
        private static (float[] Positions, uint[] Indices) BuildArrowVertices(
            float baseZ = 0f, float scale = DefaultMarkerScale)
        {
            float s = NormalizeMarkerScale(scale);
            // Tip at baseZ; proportions from the PintSize outline rotated tip-down.
            float tipZ = baseZ;
            float headZ = baseZ + 35f * s;
            float neckZ = baseZ + 47f * s;
            float tailZ = baseZ + ArrowBaseLength * s;
            float headHalfX = (ArrowBaseWidth * 0.5f) * s;
            float shaftHalfX = 9f * s;
            float halfY = (ArrowBaseThickness * 0.5f) * s;

            // 0 tip, 1 head+, 2 neck+, 3 tail+, 4 tail-, 5 neck-, 6 head- — then 7..13 on -Y.
            float[] p =
            {
                // +Y face
                0f, halfY, tipZ,
                headHalfX, halfY, headZ,
                shaftHalfX, halfY, neckZ,
                shaftHalfX, halfY, tailZ,
                -shaftHalfX, halfY, tailZ,
                -shaftHalfX, halfY, neckZ,
                -headHalfX, halfY, headZ,
                // -Y face
                0f, -halfY, tipZ,
                headHalfX, -halfY, headZ,
                shaftHalfX, -halfY, neckZ,
                shaftHalfX, -halfY, tailZ,
                -shaftHalfX, -halfY, tailZ,
                -shaftHalfX, -halfY, neckZ,
                -headHalfX, -halfY, headZ,
            };

            uint[] idx =
            {
                // +Y face
                0, 1, 6,
                2, 3, 4, 2, 4, 5,
                1, 2, 5, 1, 5, 6,
                // -Y face (opposite winding)
                7, 13, 8,
                9, 11, 10, 9, 12, 11,
                8, 12, 9, 8, 13, 12,
                // rim sides
                0, 7, 8, 0, 8, 1,
                1, 8, 9, 1, 9, 2,
                2, 9, 10, 2, 10, 3,
                3, 10, 11, 3, 11, 4,
                4, 11, 12, 4, 12, 5,
                5, 12, 13, 5, 13, 6,
                6, 13, 7, 6, 7, 0,
            };
            return (p, idx);
        }

        /// <summary>
        /// Bus-sign / marquee letter card (Bussignletterkit role): upright panel.
        /// Billboard: centered on the origin, XY (z=0) when <paramref name="xy"/> else XZ (y=0).
        /// </summary>
        private static (float[] Positions, uint[] Indices) BuildLetterVertices(
            float baseZ = 176f, float scale = DefaultMarkerScale, bool billboardPlane = false, bool xy = false)
        {
            float s = NormalizeMarkerScale(scale);
            float halfW = 18f * s;
            float h = 36f * s;
            float v0 = billboardPlane ? -h * 0.5f : baseZ;
            float v1 = billboardPlane ? h * 0.5f : baseZ + h;
            bool flat = billboardPlane && xy;
            var pos = new List<float>(12);
            AddVert(pos, -halfW, v0, flat);
            AddVert(pos, halfW, v0, flat);
            AddVert(pos, halfW, v1, flat);
            AddVert(pos, -halfW, v1, flat);
            uint[] idx = { 0, 1, 2, 0, 2, 3 };
            return (pos.ToArray(), idx);
        }

        /// <summary>Glyph-space (x, v) → XY (x, v, 0) when <paramref name="xy"/>, else XZ (x, 0, v).</summary>
        private static void AddVert(List<float> pos, float x, float v, bool xy)
        {
            pos.Add(x);
            if (xy) { pos.Add(v); pos.Add(0); }
            else { pos.Add(0); pos.Add(v); }
        }

        /// <summary>
        /// Row of simple upright glyphs for A–Z / 0–9 / space. Empty → blank panel.
        /// When <paramref name="billboardPlane"/> is true, glyphs are vertically centered on the
        /// origin for a FO76 NiBillboardNode child: XY (z=0) when <paramref name="billboardXY"/>,
        /// otherwise XZ (y=0).
        /// </summary>
        public static (float[] Positions, uint[] Indices) BuildLetterTextGeometry(
            string? text, float baseZ = 0f, float scale = DefaultMarkerScale, float meshExtent = -1f,
            bool billboardPlane = false, string? font = null, bool billboardXY = false)
        {
            bool xy = billboardPlane && billboardXY;
            // meshExtent kept for callers that still pass the old size argument.
            float s = meshExtent > 4f
                ? NormalizeMarkerScale(meshExtent / 64f)
                : NormalizeMarkerScale(scale >= 0f ? scale : DefaultMarkerScale);
            string style = NormalizeLetterFont(font);
            string raw = (text ?? "").ToUpperInvariant();
            var chars = new List<char>();
            foreach (char c in raw)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == ' ')
                    chars.Add(c);
                if (chars.Count >= 16) break;
            }
            if (chars.Count == 0)
                return BuildLetterVertices(baseZ, s, billboardPlane, xy);

            float cell = 20f * s;
            float gap = cell * 0.22f;
            float h = 34f * s;
            float thick = LetterStrokeThickness(style, cell);
            float totalW = chars.Count * cell + Math.Max(0, chars.Count - 1) * gap;
            float x0 = -totalW * 0.5f;
            // Billboard: center glyphs on the origin. Static: grow along +Z from baseZ.
            float v0 = billboardPlane ? -h * 0.5f : baseZ;

            var pos = new List<float>();
            var idx = new List<uint>();
            for (int i = 0; i < chars.Count; i++)
            {
                float ox = x0 + i * (cell + gap);
                AppendGlyph(chars[i], ox, v0, cell, h, thick, pos, idx, style, xy);
            }
            if (pos.Count < 9)
                return BuildLetterVertices(baseZ, s, billboardPlane, xy);
            return (pos.ToArray(), idx.ToArray());
        }

        private static void AppendGlyph(
            char c, float ox, float v0, float cell, float h, float thick,
            List<float> pos, List<uint> idx, string font = "block", bool xy = false)
        {
            if (c == ' ') return;
            foreach (var stroke in GlyphStrokes(c))
            {
                float xA = ox + stroke.x0 * cell;
                float xB = ox + stroke.x1 * cell;
                float vA = v0 + stroke.z0 * h;
                float vB = v0 + stroke.z1 * h;
                AddStrokeQuad(pos, idx, xA, vA, xB, vB, thick, font, xy);
            }
        }

        private static void AddStrokeQuad(
            List<float> pos, List<uint> idx, float x0, float v0, float x1, float v1, float thick,
            string font = "block", bool xy = false)
        {
            float dx = x1 - x0;
            float dv = v1 - v0;
            float len = MathF.Sqrt(dx * dx + dv * dv);
            if (len < 1e-4f) return;
            // Extend ends slightly so corner / curve joins close without notches.
            float cap = thick * 0.35f;
            float ux = dx / len;
            float uv = dv / len;
            float ex0 = x0 - ux * cap;
            float ev0 = v0 - uv * cap;
            float ex1 = x1 + ux * cap;
            float ev1 = v1 + uv * cap;
            float hx = (-uv) * (thick * 0.5f);
            float hv = ux * (thick * 0.5f);
            uint b = (uint)(pos.Count / 3);
            AddVert(pos, ex0 - hx, ev0 - hv, xy);
            AddVert(pos, ex0 + hx, ev0 + hv, xy);
            AddVert(pos, ex1 + hx, ev1 + hv, xy);
            AddVert(pos, ex1 - hx, ev1 - hv, xy);
            idx.Add(b); idx.Add(b + 1); idx.Add(b + 2);
            idx.Add(b); idx.Add(b + 2); idx.Add(b + 3);

            if (font == "rounded")
            {
                float r = thick * 0.5f;
                AddRoundCap(pos, idx, x0, v0, r, xy);
                AddRoundCap(pos, idx, x1, v1, r, xy);
            }
        }

        /// <summary>8-segment disc at a stroke end for the rounded font style.</summary>
        private static void AddRoundCap(
            List<float> pos, List<uint> idx, float cx, float cv, float radius, bool xy = false)
        {
            if (radius < 1e-4f) return;
            const int segments = 8;
            uint center = (uint)(pos.Count / 3);
            AddVert(pos, cx, cv, xy);
            uint first = (uint)(pos.Count / 3);
            for (int i = 0; i < segments; i++)
            {
                float a = (float)(i * Math.PI * 2.0 / segments);
                float ox = MathF.Cos(a) * radius;
                float ov = MathF.Sin(a) * radius;
                AddVert(pos, cx + ox, cv + ov, xy);
            }
            for (int i = 0; i < segments; i++)
            {
                uint a = first + (uint)i;
                uint b = first + (uint)((i + 1) % segments);
                idx.Add(center); idx.Add(a); idx.Add(b);
            }
        }

        private readonly struct GlyphStroke
        {
            public readonly float x0, z0, x1, z1;
            public GlyphStroke(float x0, float z0, float x1, float z1)
            {
                this.x0 = x0; this.z0 = z0; this.x1 = x1; this.z1 = z1;
            }
        }

        private static GlyphStroke[] GlyphStrokes(char c) => c switch
        {
            // 0: beveled oval + diagonal slash (distinct from O).
            '0' => new[]
            {
                S(0.28f, 0.9f, 0.72f, 0.9f), S(0.28f, 0.9f, 0.16f, 0.78f), S(0.72f, 0.9f, 0.84f, 0.78f),
                S(0.16f, 0.78f, 0.16f, 0.22f), S(0.84f, 0.78f, 0.84f, 0.22f),
                S(0.16f, 0.22f, 0.28f, 0.1f), S(0.84f, 0.22f, 0.72f, 0.1f), S(0.28f, 0.1f, 0.72f, 0.1f),
                S(0.32f, 0.22f, 0.68f, 0.78f)
            },
            '1' => new[] { S(0.5f, 0.1f, 0.5f, 0.9f), S(0.3f, 0.75f, 0.5f, 0.9f), S(0.3f, 0.1f, 0.7f, 0.1f) },
            '2' => new[]
            {
                S(0.2f, 0.78f, 0.32f, 0.9f), S(0.32f, 0.9f, 0.68f, 0.9f), S(0.68f, 0.9f, 0.8f, 0.78f),
                S(0.8f, 0.78f, 0.8f, 0.62f), S(0.8f, 0.62f, 0.2f, 0.1f), S(0.2f, 0.1f, 0.84f, 0.1f)
            },
            '3' => new[]
            {
                S(0.22f, 0.9f, 0.68f, 0.9f), S(0.68f, 0.9f, 0.8f, 0.78f), S(0.8f, 0.78f, 0.8f, 0.62f),
                S(0.8f, 0.62f, 0.58f, 0.5f), S(0.4f, 0.5f, 0.58f, 0.5f),
                S(0.58f, 0.5f, 0.82f, 0.38f), S(0.82f, 0.38f, 0.82f, 0.22f),
                S(0.82f, 0.22f, 0.68f, 0.1f), S(0.22f, 0.1f, 0.68f, 0.1f)
            },
            '4' => new[] { S(0.15f, 0.9f, 0.15f, 0.5f), S(0.15f, 0.5f, 0.85f, 0.5f), S(0.7f, 0.9f, 0.7f, 0.1f) },
            '5' => new[]
            {
                S(0.8f, 0.9f, 0.22f, 0.9f), S(0.22f, 0.9f, 0.22f, 0.55f), S(0.22f, 0.55f, 0.62f, 0.55f),
                S(0.62f, 0.55f, 0.82f, 0.42f), S(0.82f, 0.42f, 0.82f, 0.22f),
                S(0.82f, 0.22f, 0.68f, 0.1f), S(0.22f, 0.1f, 0.68f, 0.1f)
            },
            '6' => new[]
            {
                S(0.78f, 0.9f, 0.32f, 0.9f), S(0.32f, 0.9f, 0.18f, 0.76f), S(0.18f, 0.76f, 0.18f, 0.22f),
                S(0.18f, 0.22f, 0.3f, 0.1f), S(0.3f, 0.1f, 0.7f, 0.1f), S(0.7f, 0.1f, 0.84f, 0.24f),
                S(0.84f, 0.24f, 0.84f, 0.42f), S(0.84f, 0.42f, 0.7f, 0.52f), S(0.18f, 0.52f, 0.7f, 0.52f)
            },
            '7' => new[] { S(0.15f, 0.9f, 0.85f, 0.9f), S(0.85f, 0.9f, 0.4f, 0.1f) },
            // 8: two symmetric beveled loops, pinched on both sides at the waist.
            '8' => new[]
            {
                S(0.28f, 0.9f, 0.72f, 0.9f), S(0.28f, 0.9f, 0.16f, 0.78f), S(0.72f, 0.9f, 0.84f, 0.78f),
                S(0.16f, 0.78f, 0.16f, 0.62f), S(0.84f, 0.78f, 0.84f, 0.62f),
                S(0.16f, 0.62f, 0.32f, 0.5f), S(0.84f, 0.62f, 0.68f, 0.5f), S(0.32f, 0.5f, 0.68f, 0.5f),
                S(0.32f, 0.5f, 0.16f, 0.38f), S(0.68f, 0.5f, 0.84f, 0.38f),
                S(0.16f, 0.38f, 0.16f, 0.22f), S(0.84f, 0.38f, 0.84f, 0.22f),
                S(0.16f, 0.22f, 0.28f, 0.1f), S(0.84f, 0.22f, 0.72f, 0.1f), S(0.28f, 0.1f, 0.72f, 0.1f)
            },
            '9' => new[]
            {
                S(0.22f, 0.1f, 0.68f, 0.1f), S(0.68f, 0.1f, 0.82f, 0.24f), S(0.82f, 0.24f, 0.82f, 0.78f),
                S(0.82f, 0.78f, 0.68f, 0.9f), S(0.32f, 0.9f, 0.68f, 0.9f), S(0.32f, 0.9f, 0.18f, 0.76f),
                S(0.18f, 0.76f, 0.18f, 0.58f), S(0.18f, 0.58f, 0.32f, 0.48f), S(0.32f, 0.48f, 0.82f, 0.48f)
            },
            'A' => new[] { S(0.15f, 0.1f, 0.5f, 0.9f), S(0.85f, 0.1f, 0.5f, 0.9f), S(0.3f, 0.4f, 0.7f, 0.4f) },
            // B: straight left spine, sharp corners, pinched waist, beveled bowls (≠ 8).
            'B' => new[]
            {
                S(0.16f, 0.1f, 0.16f, 0.9f),
                S(0.16f, 0.9f, 0.62f, 0.9f), S(0.62f, 0.9f, 0.76f, 0.78f), S(0.76f, 0.78f, 0.76f, 0.62f),
                S(0.76f, 0.62f, 0.58f, 0.5f), S(0.16f, 0.5f, 0.58f, 0.5f),
                S(0.58f, 0.5f, 0.84f, 0.38f), S(0.84f, 0.38f, 0.84f, 0.22f),
                S(0.84f, 0.22f, 0.68f, 0.1f), S(0.16f, 0.1f, 0.68f, 0.1f)
            },
            'C' => new[]
            {
                S(0.82f, 0.78f, 0.68f, 0.9f), S(0.32f, 0.9f, 0.68f, 0.9f), S(0.32f, 0.9f, 0.18f, 0.76f),
                S(0.18f, 0.76f, 0.18f, 0.24f), S(0.18f, 0.24f, 0.32f, 0.1f),
                S(0.32f, 0.1f, 0.68f, 0.1f), S(0.68f, 0.1f, 0.82f, 0.22f)
            },
            'D' => new[]
            {
                S(0.16f, 0.1f, 0.16f, 0.9f), S(0.16f, 0.9f, 0.58f, 0.9f), S(0.58f, 0.9f, 0.82f, 0.72f),
                S(0.82f, 0.72f, 0.82f, 0.28f), S(0.82f, 0.28f, 0.58f, 0.1f), S(0.16f, 0.1f, 0.58f, 0.1f)
            },
            'E' => new[] { S(0.2f, 0.1f, 0.2f, 0.9f), S(0.2f, 0.9f, 0.85f, 0.9f), S(0.2f, 0.5f, 0.7f, 0.5f), S(0.2f, 0.1f, 0.85f, 0.1f) },
            'F' => new[] { S(0.2f, 0.1f, 0.2f, 0.9f), S(0.2f, 0.9f, 0.85f, 0.9f), S(0.2f, 0.5f, 0.7f, 0.5f) },
            'G' => new[]
            {
                S(0.82f, 0.78f, 0.68f, 0.9f), S(0.32f, 0.9f, 0.68f, 0.9f), S(0.32f, 0.9f, 0.18f, 0.76f),
                S(0.18f, 0.76f, 0.18f, 0.24f), S(0.18f, 0.24f, 0.32f, 0.1f),
                S(0.32f, 0.1f, 0.72f, 0.1f), S(0.72f, 0.1f, 0.84f, 0.24f),
                S(0.84f, 0.24f, 0.84f, 0.48f), S(0.55f, 0.48f, 0.84f, 0.48f)
            },
            'H' => new[] { S(0.2f, 0.1f, 0.2f, 0.9f), S(0.8f, 0.1f, 0.8f, 0.9f), S(0.2f, 0.5f, 0.8f, 0.5f) },
            'I' => new[] { S(0.5f, 0.1f, 0.5f, 0.9f), S(0.25f, 0.9f, 0.75f, 0.9f), S(0.25f, 0.1f, 0.75f, 0.1f) },
            'J' => new[]
            {
                S(0.4f, 0.9f, 0.78f, 0.9f), S(0.78f, 0.9f, 0.78f, 0.28f),
                S(0.78f, 0.28f, 0.62f, 0.1f), S(0.38f, 0.1f, 0.62f, 0.1f), S(0.38f, 0.1f, 0.22f, 0.26f)
            },
            'K' => new[] { S(0.2f, 0.1f, 0.2f, 0.9f), S(0.2f, 0.5f, 0.85f, 0.9f), S(0.2f, 0.5f, 0.85f, 0.1f) },
            'L' => new[] { S(0.2f, 0.1f, 0.2f, 0.9f), S(0.2f, 0.1f, 0.85f, 0.1f) },
            'M' => new[] { S(0.15f, 0.1f, 0.15f, 0.9f), S(0.15f, 0.9f, 0.5f, 0.5f), S(0.5f, 0.5f, 0.85f, 0.9f), S(0.85f, 0.9f, 0.85f, 0.1f) },
            'N' => new[] { S(0.2f, 0.1f, 0.2f, 0.9f), S(0.2f, 0.9f, 0.8f, 0.1f), S(0.8f, 0.1f, 0.8f, 0.9f) },
            // O: beveled oval, no slash (distinct from 0).
            'O' => new[]
            {
                S(0.28f, 0.9f, 0.72f, 0.9f), S(0.28f, 0.9f, 0.16f, 0.78f), S(0.72f, 0.9f, 0.84f, 0.78f),
                S(0.16f, 0.78f, 0.16f, 0.22f), S(0.84f, 0.78f, 0.84f, 0.22f),
                S(0.16f, 0.22f, 0.28f, 0.1f), S(0.84f, 0.22f, 0.72f, 0.1f), S(0.28f, 0.1f, 0.72f, 0.1f)
            },
            'P' => new[]
            {
                S(0.16f, 0.1f, 0.16f, 0.9f), S(0.16f, 0.9f, 0.62f, 0.9f), S(0.62f, 0.9f, 0.78f, 0.78f),
                S(0.78f, 0.78f, 0.78f, 0.6f), S(0.78f, 0.6f, 0.62f, 0.5f), S(0.16f, 0.5f, 0.62f, 0.5f)
            },
            'Q' => new[]
            {
                S(0.28f, 0.9f, 0.72f, 0.9f), S(0.28f, 0.9f, 0.16f, 0.78f), S(0.72f, 0.9f, 0.84f, 0.78f),
                S(0.16f, 0.78f, 0.16f, 0.24f), S(0.84f, 0.78f, 0.84f, 0.24f),
                S(0.16f, 0.24f, 0.28f, 0.12f), S(0.84f, 0.24f, 0.72f, 0.12f), S(0.28f, 0.12f, 0.72f, 0.12f),
                S(0.55f, 0.32f, 0.86f, 0.04f)
            },
            'R' => new[]
            {
                S(0.16f, 0.1f, 0.16f, 0.9f), S(0.16f, 0.9f, 0.62f, 0.9f), S(0.62f, 0.9f, 0.78f, 0.78f),
                S(0.78f, 0.78f, 0.78f, 0.6f), S(0.78f, 0.6f, 0.62f, 0.5f), S(0.16f, 0.5f, 0.62f, 0.5f),
                S(0.45f, 0.5f, 0.84f, 0.1f)
            },
            'S' => new[]
            {
                S(0.8f, 0.78f, 0.66f, 0.9f), S(0.34f, 0.9f, 0.66f, 0.9f), S(0.34f, 0.9f, 0.2f, 0.78f),
                S(0.2f, 0.78f, 0.2f, 0.62f), S(0.2f, 0.62f, 0.34f, 0.52f), S(0.34f, 0.52f, 0.66f, 0.52f),
                S(0.66f, 0.52f, 0.8f, 0.4f), S(0.8f, 0.4f, 0.8f, 0.22f),
                S(0.8f, 0.22f, 0.66f, 0.1f), S(0.2f, 0.1f, 0.66f, 0.1f)
            },
            'T' => new[] { S(0.15f, 0.9f, 0.85f, 0.9f), S(0.5f, 0.9f, 0.5f, 0.1f) },
            'U' => new[]
            {
                S(0.18f, 0.9f, 0.18f, 0.28f), S(0.18f, 0.28f, 0.32f, 0.1f),
                S(0.32f, 0.1f, 0.68f, 0.1f), S(0.68f, 0.1f, 0.82f, 0.28f), S(0.82f, 0.28f, 0.82f, 0.9f)
            },
            'V' => new[] { S(0.15f, 0.9f, 0.5f, 0.1f), S(0.85f, 0.9f, 0.5f, 0.1f) },
            'W' => new[] { S(0.1f, 0.9f, 0.3f, 0.1f), S(0.3f, 0.1f, 0.5f, 0.5f), S(0.5f, 0.5f, 0.7f, 0.1f), S(0.7f, 0.1f, 0.9f, 0.9f) },
            'X' => new[] { S(0.15f, 0.1f, 0.85f, 0.9f), S(0.15f, 0.9f, 0.85f, 0.1f) },
            'Y' => new[] { S(0.15f, 0.9f, 0.5f, 0.5f), S(0.85f, 0.9f, 0.5f, 0.5f), S(0.5f, 0.5f, 0.5f, 0.1f) },
            'Z' => new[] { S(0.15f, 0.9f, 0.85f, 0.9f), S(0.85f, 0.9f, 0.15f, 0.1f), S(0.15f, 0.1f, 0.85f, 0.1f) },
            _ => Array.Empty<GlyphStroke>()
        };

        private static GlyphStroke S(float x0, float z0, float x1, float z1) => new(x0, z0, x1, z1);

        /// <summary>
        /// Small upright billboard in the same family as the letter card.
        /// </summary>
        private static (float[] Positions, uint[] Indices) BuildIconVertices(
            float baseZ = 176f, float scale = DefaultMarkerScale)
        {
            float s = NormalizeMarkerScale(scale);
            float halfW = 16f * s;
            float h = 24f * s;
            float z0 = baseZ;
            float z1 = baseZ + h;
            float[] p =
            {
                -halfW, 0, z0, halfW, 0, z0, halfW, 0, z1, -halfW, 0, z1
            };
            uint[] idx = { 0, 1, 2, 0, 2, 3 };
            return (p, idx);
        }

        private static byte[] BuildSimpleNif(string rootName, (float[] Positions, uint[] Indices) geo, EspMaterialWriter.GlowOptions glow)
        {
            string matPath = $"materials\\f76manager\\esp\\marker_{EspMaterialWriter.SanitizeMaterialFileName(rootName)}.bgem";
            _ = glow;

            var strings = new[] { rootName, "MarkerShape", matPath };
            var types = new[] { "NiNode", "BSTriShape", "BSEffectShaderProperty" };

            byte[] node = BuildNiNode(nameIndex: 0, children: new[] { 1 });
            byte[] shader = BuildEffectShader(nameIndex: 2);
            byte[] shape = BuildTriShape(
                nameIndex: 1, shaderRef: 2, geo.Positions, geo.Indices, bsVersion: 155,
                skinRef: -1, withNormalAndUv: true);

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.2.0.7\n"));
            bw.Write(0x14020007u);
            bw.Write((byte)1);
            bw.Write(12u);
            bw.Write(3u);
            bw.Write(155u);
            WriteExport(bw, "F76Manager");
            bw.Write(0u);
            WriteExport(bw, "ESP Marker");
            WriteExport(bw, "");

            bw.Write((ushort)types.Length);
            foreach (var t in types) WriteSized(bw, t);
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)2);
            bw.Write((uint)node.Length);
            bw.Write((uint)shape.Length);
            bw.Write((uint)shader.Length);

            bw.Write((uint)strings.Length);
            bw.Write((uint)strings.Max(s => Encoding.Latin1.GetByteCount(s)));
            foreach (var s in strings) WriteSized(bw, s);
            bw.Write(0u);

            bw.Write(node);
            bw.Write(shape);
            bw.Write(shader);
            return ms.ToArray();
        }

        private static byte[] BuildEffectShader(int nameIndex) => BuildShader(nameIndex, -1);

        private static byte[] BuildShader(int nameIndex, int controller)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(nameIndex);
            bw.Write(0u);
            bw.Write(controller);
            return ms.ToArray();
        }

        private static byte[] BuildNiNode(int nameIndex, int[] children)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            WriteAvObject(bw, nameIndex);
            bw.Write((uint)children.Length);
            foreach (int c in children) bw.Write(c);
            return ms.ToArray();
        }

        private static byte[] BuildTriShape(
            int nameIndex, int shaderRef, float[] positions, uint[] indices, uint bsVersion, int skinRef,
            bool withNormalAndUv, float tx = 0f, float ty = 0f, float tz = 0f, int alphaRef = -1,
            float[]? rotation = null, float scale = 1f)
        {
            if (positions == null || indices == null || positions.Length < 9 || indices.Length < 3)
                return Array.Empty<byte>();
            int vertexCount = positions.Length / 3;
            int triCount = indices.Length / 3;
            // FO76 stores vertex count and indices as ushort — refuse overflow.
            if (vertexCount > MaxTriShapeVertices || triCount <= 0)
                return Array.Empty<byte>();
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] >= (uint)vertexCount)
                    return Array.Empty<byte>();
            }

            // Generated markers match PintSize Arrow: half-float xyz, no FULLPREC.
            int stride = withNormalAndUv ? Fo76VertexStride : 16;
            uint dataSize = (uint)(vertexCount * stride + triCount * 6);

            // Bound from positions so the game / our marker anchor see the real top.
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int v = 0; v < vertexCount; v++)
            {
                float x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
                minX = Math.Min(minX, x); minY = Math.Min(minY, y); minZ = Math.Min(minZ, z);
                maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); maxZ = Math.Max(maxZ, z);
            }
            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            float cz = (minZ + maxZ) * 0.5f;
            float radius = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ)) * 0.5f + 1f;

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            WriteAvObject(bw, nameIndex, tx, ty, tz, rotation, scale);
            bw.Write(cx); bw.Write(cy); bw.Write(cz); bw.Write(radius);
            if (bsVersion >= 155)
            {
                bw.Write(minX); bw.Write(minY); bw.Write(minZ);
                bw.Write(maxX); bw.Write(maxY); bw.Write(maxZ);
            }
            bw.Write(skinRef);
            bw.Write(shaderRef);
            bw.Write(alphaRef);

            ulong desc = BuildVertexDesc(withNormalAndUv);
            bw.Write(desc);
            bw.Write((uint)triCount);
            bw.Write((ushort)vertexCount);
            bw.Write(dataSize);

            float[] normals = withNormalAndUv ? BuildVertexNormals(positions, indices) : Array.Empty<float>();
            for (int v = 0; v < vertexCount; v++)
            {
                if (withNormalAndUv)
                {
                    bw.Write(FloatToHalf(positions[v * 3]));
                    bw.Write(FloatToHalf(positions[v * 3 + 1]));
                    bw.Write(FloatToHalf(positions[v * 3 + 2]));
                    bw.Write(FloatToHalf(0f)); // bitangentX
                    bw.Write(FloatToHalf(v % 2 == 0 ? 0f : 1f));
                    bw.Write(FloatToHalf(v < 2 || (v >= 4 && v % 4 < 2) ? 0f : 1f));
                    bw.Write(PackNormalByte(normals[v * 3]));
                    bw.Write(PackNormalByte(normals[v * 3 + 1]));
                    bw.Write(PackNormalByte(normals[v * 3 + 2]));
                    bw.Write((byte)0); // pad / bitangentY
                    // Packed tangent (PintSize Arrow has VF_TANGENT at offset 16).
                    bw.Write((byte)128);
                    bw.Write((byte)128);
                    bw.Write((byte)255);
                    bw.Write((byte)0);
                }
                else
                {
                    bw.Write(positions[v * 3]);
                    bw.Write(positions[v * 3 + 1]);
                    bw.Write(positions[v * 3 + 2]);
                    bw.Write(0f); // bitangentX
                }
            }
            for (int i = 0; i < indices.Length; i++)
                bw.Write((ushort)indices[i]);

            return ms.ToArray();
        }

        /// <summary>
        /// Vertex desc matching PintSize Arrow / EspGlow (half-float, no FULLPREC).
        /// </summary>
        public static ulong BuildVertexDesc(bool withNormalAndUv)
        {
            if (!withNormalAndUv)
            {
                // xyz + bitangentX only (full float)
                ulong plain = 4ul; // stride 16
                plain |= 1ul << 44;
                plain |= 1ul << 54;
                return plain;
            }

            // Matches PintSize Arrow / EspGlow: 0x0001B00000430205
            ulong desc = (ulong)(Fo76VertexStride / 4);
            desc |= ((ulong)(Fo76UvOffset / 4) & 0xF) << 8;
            desc |= ((ulong)(Fo76NormalOffset / 4) & 0xF) << 16;
            desc |= ((ulong)(Fo76TangentOffset / 4) & 0xF) << 20;
            desc |= 1ul << 44; // VF_VERTEX
            desc |= 1ul << 45; // VF_UV
            desc |= 1ul << 47; // VF_NORMAL
            desc |= 1ul << 48; // VF_TANGENT
            // No VF_FULLPREC.
            return desc;
        }

        private static float[] BuildVertexNormals(float[] positions, uint[] indices)
        {
            int vertexCount = positions.Length / 3;
            var normals = new float[vertexCount * 3];
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                int i0 = (int)indices[t], i1 = (int)indices[t + 1], i2 = (int)indices[t + 2];
                float ax = positions[i1 * 3] - positions[i0 * 3];
                float ay = positions[i1 * 3 + 1] - positions[i0 * 3 + 1];
                float az = positions[i1 * 3 + 2] - positions[i0 * 3 + 2];
                float bx = positions[i2 * 3] - positions[i0 * 3];
                float by = positions[i2 * 3 + 1] - positions[i0 * 3 + 1];
                float bz = positions[i2 * 3 + 2] - positions[i0 * 3 + 2];
                float nx = ay * bz - az * by;
                float ny = az * bx - ax * bz;
                float nz = ax * by - ay * bx;
                foreach (int i in new[] { i0, i1, i2 })
                {
                    normals[i * 3] += nx;
                    normals[i * 3 + 1] += ny;
                    normals[i * 3 + 2] += nz;
                }
            }
            for (int v = 0; v < vertexCount; v++)
            {
                float nx = normals[v * 3], ny = normals[v * 3 + 1], nz = normals[v * 3 + 2];
                float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-6f)
                {
                    normals[v * 3] = 0f;
                    normals[v * 3 + 1] = 0f;
                    normals[v * 3 + 2] = 1f;
                }
                else
                {
                    normals[v * 3] = nx / len;
                    normals[v * 3 + 1] = ny / len;
                    normals[v * 3 + 2] = nz / len;
                }
            }
            return normals;
        }

        private static void WriteAvObject(
            BinaryWriter bw, int nameIndex,
            float tx = 0f, float ty = 0f, float tz = 0f,
            float[]? rotation = null, float scale = 1f)
        {
            bw.Write(nameIndex);
            bw.Write(0u);
            bw.Write(-1);
            bw.Write(Fo76AvObjectFlags); // match PintSize EspGlow / Arrow
            bw.Write(tx); bw.Write(ty); bw.Write(tz);
            if (rotation is { Length: >= 9 })
            {
                for (int i = 0; i < 9; i++)
                    bw.Write(rotation[i]);
            }
            else
            {
                bw.Write(1f); bw.Write(0f); bw.Write(0f);
                bw.Write(0f); bw.Write(1f); bw.Write(0f);
                bw.Write(0f); bw.Write(0f); bw.Write(1f);
            }
            bw.Write(float.IsFinite(scale) && scale != 0f ? scale : 1f);
            bw.Write(-1);
        }

        private static void WriteExport(BinaryWriter bw, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text ?? "");
            bw.Write((byte)bytes.Length);
            bw.Write(bytes);
        }

        private static void WriteSized(BinaryWriter bw, string text)
        {
            byte[] bytes = Encoding.Latin1.GetBytes(text ?? "");
            bw.Write((uint)bytes.Length);
            bw.Write(bytes);
        }

        private static byte PackNormalByte(float n) =>
            (byte)Math.Clamp((int)MathF.Round((Math.Clamp(n, -1f, 1f) * 0.5f + 0.5f) * 255f), 0, 255);

        public static ushort FloatToHalf(float value)
        {
            // IEEE 754 binary16 conversion good enough for 0/1 UVs.
            int f = BitConverter.SingleToInt32Bits(value);
            int sign = (f >> 16) & 0x8000;
            int exp = ((f >> 23) & 0xFF) - 127 + 15;
            int mant = f & 0x7FFFFF;
            if (exp <= 0) return (ushort)sign;
            if (exp >= 31) return (ushort)(sign | 0x7C00);
            return (ushort)(sign | (exp << 10) | (mant >> 13));
        }

        /// <summary>IEEE 754 binary16 → float32 for half-float mesh positions.</summary>
        public static float HalfToFloat(ushort value)
        {
            int sign = (value >> 15) & 1;
            int exp = (value >> 10) & 0x1F;
            int mant = value & 0x3FF;
            if (exp == 0)
            {
                if (mant == 0) return sign == 0 ? 0f : -0f;
                // Subnormal: (-1)^s * 2^-14 * (mant/1024)
                float f = (mant / 1024f) * (1f / 16384f);
                return sign == 0 ? f : -f;
            }
            if (exp == 31)
                return sign == 0 ? float.PositiveInfinity : float.NegativeInfinity;
            int bits = (sign << 31) | ((exp - 15 + 127) << 23) | (mant << 13);
            return BitConverter.Int32BitsToSingle(bits);
        }

    }
}
