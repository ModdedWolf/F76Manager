using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>
    /// Fallout 76 shader blocks are 12 bytes. The look lives in the BGSM/BGEM
    /// named by the block. Solid converts lighting shaders in place to effect
    /// shaders (NifSkope method). Outline keeps lighting and adds hard-edge lines.
    /// </summary>
    public static partial class EspNifWriter
    {
        private static readonly HashSet<string> GeometryTypes = new(StringComparer.Ordinal)
        {
            "BSTriShape", "BSSubIndexTriShape", "BSMeshLODTriShape", "BSDynamicTriShape"
        };

        public sealed class EditResult
        {
            public byte[] Bytes { get; init; } = Array.Empty<byte>();
            public List<string> OriginalMaterials { get; init; } = new();
            /// <summary>
            /// Materials whose lighting shaders were left alone. Bright tints these;
            /// Solid and Outline no longer queue tint through this list.
            /// </summary>
            public List<string> KeptLightingMaterials { get; init; } = new();
            public bool UsedFillFallback { get; init; }
            public bool BeamAttached { get; init; }
            public int ShadersConverted { get; init; }
            public string? Error { get; init; }
        }

        public sealed class ShaderLink
        {
            public int ShapeBlock { get; init; }
            public string ShapeType { get; init; } = "";
            public int SkinRef { get; init; } = -1;
            public int ShaderBlock { get; init; } = -1;
            public string ShaderType { get; init; } = "";
            public int ShaderBlockSize { get; init; }
            public int ShaderController { get; init; } = -1;
            public string Material { get; init; } = "";
            public string? Error { get; init; }
        }

        /// <summary>
        /// Solid: retarget each mapped shape's shader to BSEffectShaderProperty and
        /// a glow BGEM (including skinned shapes). Outline: keep lighting shaders
        /// and append a through-wall effect copy of each lit mesh.
        /// Hologram: Solid plus scan lines and a flicker (<paramref name="hologramScale"/> is its brightness,
        /// <paramref name="hologramSpeed"/> its speed compared to the game's).
        /// Optional beam / arrow / icon / letter sits above the mesh center.
        /// </summary>
        public static EditResult ApplyItemGlow(
            byte[] nif,
            IReadOnlyDictionary<string, string> materialMap,
            string? markerKind,
            bool outlineRim = false,
            string? markerMaterial = null,
            float markerHeight = 1.5f,
            string? markerText = null,
            bool rimGlow = false,
            bool markerSpin = true,
            float markerGap = 32f,
            bool markerFaceCamera = false,
            bool markerCenter = false,
            string? markerFont = null,
            EspAttachFrame.Xform? attachFrame = null,
            float markerOffsetX = 0f,
            float markerOffsetY = 0f,
            float markerOffsetZ = 0f,
            float markerRotPitch = 0f,
            float markerRotRoll = 0f,
            float markerRotYaw = 0f,
            float? assembledTopZ = null,
            float? assembledMinZ = null,
            float? assembledAnchorX = null,
            float? assembledAnchorY = null,
            bool markerOnly = false,
            EspImportedMesh? importedMarkers = null,
            IReadOnlyList<List<MarkerShape>>? importedShapes = null,
            IReadOnlyList<MarkerShape>? importedGlow = null,
            EspLook? importedLook = null,
            float? hologramScale = null,
            float hologramSpeed = 1f)
        {
            if (nif == null || nif.Length < 64)
                return new EditResult { Error = "NIF too small." };
            materialMap ??= new Dictionary<string, string>();
            if (materialMap.Count == 0 && !markerOnly)
                return new EditResult { Error = "No glow materials for this mesh." };
            if (!TryParse(nif, out uint bsVersion, out int blockCount, out var types, out var rawTypeIndex,
                    out var sizes, out var offsets, out var strings, out var groups,
                    out byte[] headerPrefix, out _, out byte[] footer))
                return new EditResult { Error = "Failed to parse NIF." };

            var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in materialMap)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)) continue;
                mapped[MatKey(pair.Key)] = NormalizeMat(pair.Value);
            }

            var originals = new List<string>();
            var keptLighting = new List<string>();
            var newStrings = strings.ToList();
            var typeList = types.ToList();
            int effectTypeIndex = IndexOfType(typeList, "BSEffectShaderProperty");
            if (effectTypeIndex < 0)
            {
                effectTypeIndex = typeList.Count;
                typeList.Add("BSEffectShaderProperty");
            }

            var blockBytes = new List<byte[]>(blockCount);
            var rawList = new List<ushort>(blockCount);
            for (int i = 0; i < blockCount; i++)
            {
                var slice = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], slice, 0, sizes[i]);
                blockBytes.Add(slice);
                rawList.Add(rawTypeIndex[i]);

                int ti = rawTypeIndex[i] & 0x7FFF;
                string t = ti >= 0 && ti < types.Length ? types[ti] : "";
                if (t is not ("BSLightingShaderProperty" or "BSEffectShaderProperty") || sizes[i] < 4)
                    continue;

                string old = NameAt(strings, BitConverter.ToInt32(slice, 0));
                if (!string.IsNullOrWhiteSpace(old))
                    originals.Add(old.Replace('\\', '/'));
            }

            int converted = markerOnly
                ? 0
                : rimGlow
                ? TryAddRimCopies(
                    nif, bsVersion, blockCount, types, rawTypeIndex, sizes, offsets, strings,
                    mapped, effectTypeIndex,
                    blockBytes, rawList, typeList, newStrings, keptLighting)
                : outlineRim
                    ? TryAddOutlineEdgeLines(
                        nif, bsVersion, blockCount, types, rawTypeIndex, sizes, offsets, strings,
                        mapped, effectTypeIndex,
                        blockBytes, rawList, typeList, newStrings, keptLighting)
                    : TryConvertShadersInPlace(
                        nif, bsVersion, blockCount, types, rawTypeIndex, sizes, offsets, strings,
                        mapped, effectTypeIndex,
                        blockBytes, rawList, typeList, newStrings, keptLighting);
            if (hologramScale is { } holoScale && converted > 0)
                ApplyHologram(bsVersion, blockCount, mapped, holoScale, hologramSpeed, blockBytes, rawList, typeList, newStrings);

            string kind = (markerKind ?? "").Trim().ToLowerInvariant();
            bool markerAttached = false;
            if (importedMarkers != null && importedLook != null)
            {
                markerAttached = TryAppendImportedMarkers(
                    blockBytes, rawList, typeList, newStrings, importedMarkers,
                    importedShapes ?? Array.Empty<List<MarkerShape>>(),
                    importedGlow ?? Array.Empty<MarkerShape>(),
                    importedLook, attachFrame ?? EspAttachFrame.Xform.Identity);
            }
            if (kind is "beam" or "arrow" or "icon" or "letter")
            {
                string markerMat = string.IsNullOrWhiteSpace(markerMaterial)
                    ? (mapped.Values.FirstOrDefault() ?? "")
                    : NormalizeMat(markerMaterial);
                int markerShader = -1;
                if (!string.IsNullOrWhiteSpace(markerMat))
                    TryAddNamedEffectShader(markerMat, effectTypeIndex, blockBytes, rawList, newStrings, out markerShader);
                if (markerShader < 0)
                {
                    markerShader = FindFirstConvertedGlowShader(rawList, typeList, blockBytes, newStrings, mapped);
                    if (markerShader < 0)
                        TryAddGlowEffectShader(mapped, effectTypeIndex, blockBytes, rawList, newStrings, out markerShader);
                }
                if (markerShader >= 0 &&
                    TryAppendMarkerShape(blockBytes, rawList, typeList, newStrings, markerShader, bsVersion, kind,
                        originalCount: blockCount,
                        markerHeight: markerHeight,
                        markerText: markerText,
                        markerSpin: markerSpin,
                        markerGap: markerGap,
                        markerFaceCamera: markerFaceCamera,
                        markerCenter: markerCenter,
                        markerFont: markerFont,
                        attachFrame: attachFrame ?? EspAttachFrame.Xform.Identity,
                        markerOffsetX: markerOffsetX,
                        markerOffsetY: markerOffsetY,
                        markerOffsetZ: markerOffsetZ,
                        markerRotPitch: markerRotPitch,
                        markerRotRoll: markerRotRoll,
                        markerRotYaw: markerRotYaw,
                        assembledTopZ: assembledTopZ,
                        assembledMinZ: assembledMinZ,
                        assembledAnchorX: assembledAnchorX,
                        assembledAnchorY: assembledAnchorY,
                        out var newTypes, out var markerRaw, out var newBlocks))
                {
                    typeList = newTypes;
                    rawList = markerRaw.ToList();
                    blockBytes = newBlocks;
                    markerAttached = true;
                }
            }

            var keptDistinct = keptLighting.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var originalsDistinct = originals.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            if (converted == 0 && !markerAttached)
            {
                return new EditResult
                {
                    Bytes = nif,
                    OriginalMaterials = originalsDistinct,
                    KeptLightingMaterials = keptDistinct.Count > 0 ? keptDistinct : originalsDistinct,
                    ShadersConverted = 0
                };
            }

            PatchBlockCount(headerPrefix, blockBytes.Count);
            byte[] rebuilt = RebuildNif(headerPrefix, typeList.ToArray(), rawList.ToArray(), blockBytes, newStrings, groups, footer);
            return new EditResult
            {
                Bytes = rebuilt,
                OriginalMaterials = originalsDistinct,
                KeptLightingMaterials = keptDistinct,
                BeamAttached = markerAttached,
                ShadersConverted = converted
            };
        }

        /// <summary>
        /// Effect shader we created or converted for a glow BGEM (controller -1).
        /// </summary>
        private static int FindFirstConvertedGlowShader(
            List<ushort> rawList, List<string> typeList, List<byte[]> blockBytes,
            List<string> strings, Dictionary<string, string> mapped)
        {
            for (int i = 0; i < rawList.Count; i++)
            {
                int ti = rawList[i] & 0x7FFF;
                string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                if (t != "BSEffectShaderProperty") continue;
                var block = blockBytes[i];
                if (block.Length < 12) continue;
                if (BitConverter.ToInt32(block, 8) != -1) continue;
                string mat = NameAt(strings.ToArray(), BitConverter.ToInt32(block, 0));
                if (mapped.Values.Any(g => string.Equals(MatKey(g), MatKey(mat), StringComparison.OrdinalIgnoreCase)))
                    return i;
            }
            return -1;
        }

        private static bool TryAddGlowEffectShader(
            Dictionary<string, string> mapped, int effectTypeIndex,
            List<byte[]> blockBytes, List<ushort> rawList, List<string> newStrings, out int shaderIndex)
        {
            shaderIndex = -1;
            string? glow = mapped.Values.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(glow)) return false;
            return TryAddNamedEffectShader(glow, effectTypeIndex, blockBytes, rawList, newStrings, out shaderIndex);
        }

        private static bool TryAddNamedEffectShader(
            string materialPath, int effectTypeIndex,
            List<byte[]> blockBytes, List<ushort> rawList, List<string> newStrings, out int shaderIndex)
        {
            shaderIndex = -1;
            if (string.IsNullOrWhiteSpace(materialPath)) return false;
            string glow = NormalizeMat(materialPath);
            int matIndex = IndexOfString(newStrings, glow);
            if (matIndex < 0)
            {
                matIndex = newStrings.Count;
                newStrings.Add(glow);
            }
            byte[] effect = new byte[12];
            BitConverter.TryWriteBytes(effect.AsSpan(0, 4), matIndex);
            BitConverter.TryWriteBytes(effect.AsSpan(8, 4), -1);
            shaderIndex = blockBytes.Count;
            blockBytes.Add(effect);
            rawList.Add((ushort)effectTypeIndex);
            return true;
        }

        /// <summary>
        /// Solid (NifSkope method): retype each mapped shape's 12-byte lighting
        /// shader to BSEffectShaderProperty and point its name at the glow BGEM.
        /// Skin refs stay untouched so skinned meshes keep bone weights.
        /// </summary>
        private static int TryConvertShadersInPlace(
            byte[] nif, uint bsVersion, int blockCount, string[] types, ushort[] rawTypeIndex,
            int[] sizes, int[] offsets, string[] strings,
            Dictionary<string, string> mapped, int effectTypeIndex,
            List<byte[]> blockBytes, List<ushort> rawList, List<string> typeList, List<string> newStrings,
            List<string> keptLighting)
        {
            if (blockBytes.Count == 0)
                return 0;

            // Collect every geometry that should convert, keyed by shader block.
            var convertShaders = new Dictionary<int, string>(); // shaderBlock -> glow path
            var stringUsage = new Dictionary<int, List<(int ShaderBlock, string Glow)>>();

            for (int shapeIndex = 0; shapeIndex < blockCount; shapeIndex++)
            {
                int ti = rawTypeIndex[shapeIndex] & 0x7FFF;
                string shapeType = ti >= 0 && ti < types.Length ? types[ti] : "";
                if (!GeometryTypes.Contains(shapeType)) continue;

                var shape = blockBytes[shapeIndex];
                if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                    continue;

                int shaderRef = BitConverter.ToInt32(shape, shaderOff);
                if (shaderRef < 0 || shaderRef >= blockCount)
                    continue;

                if (sizes[shaderRef] < 4)
                    continue;

                string old = NameAt(strings, BitConverter.ToInt32(nif, offsets[shaderRef])).Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(old) || !mapped.TryGetValue(MatKey(old), out var glow))
                    continue;

                if (sizes[shaderRef] != 12)
                {
                    // Non-standard shader block — skip; do not tint-fallback.
                    keptLighting.Add(old);
                    continue;
                }

                convertShaders[shaderRef] = glow;
                int nameIdx = BitConverter.ToInt32(blockBytes[shaderRef], 0);
                if (!stringUsage.TryGetValue(nameIdx, out var list))
                    stringUsage[nameIdx] = list = new List<(int, string)>();
                list.Add((shaderRef, glow));
            }

            if (convertShaders.Count == 0)
                return 0;

            // Replace a string-table entry when every shader that names it converts
            // to the same glow path. Otherwise append a new string per shader.
            var stringRewrites = new Dictionary<int, string>();
            var appendGlow = new Dictionary<int, int>(); // shaderBlock -> new string index
            foreach (var (nameIdx, users) in stringUsage)
            {
                if (nameIdx < 0 || nameIdx >= newStrings.Count)
                    continue;

                bool allSame = users.Count > 0 &&
                    users.All(u => string.Equals(MatKey(u.Glow), MatKey(users[0].Glow), StringComparison.OrdinalIgnoreCase));

                int totalUsers = 0;
                for (int i = 0; i < blockCount; i++)
                {
                    int ti = rawList[i] & 0x7FFF;
                    string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                    if (t is not ("BSLightingShaderProperty" or "BSEffectShaderProperty")) continue;
                    if (blockBytes[i].Length < 4) continue;
                    if (BitConverter.ToInt32(blockBytes[i], 0) == nameIdx)
                        totalUsers++;
                }

                var distinctShaders = users.Select(u => u.ShaderBlock).Distinct().Count();
                bool everyUserConverts = totalUsers > 0 && distinctShaders >= totalUsers;

                if (allSame && everyUserConverts)
                {
                    stringRewrites[nameIdx] = users[0].Glow;
                }
                else
                {
                    foreach (var (shaderBlock, glow) in users)
                    {
                        int matIndex = IndexOfString(newStrings, glow);
                        if (matIndex < 0)
                        {
                            matIndex = newStrings.Count;
                            newStrings.Add(glow);
                        }
                        appendGlow[shaderBlock] = matIndex;
                    }
                }
            }

            foreach (var (nameIdx, glow) in stringRewrites)
                newStrings[nameIdx] = glow;

            int converted = 0;
            foreach (var (shaderRef, glow) in convertShaders)
            {
                var block = blockBytes[shaderRef];
                if (block.Length != 12) continue;

                if (appendGlow.TryGetValue(shaderRef, out int matIndex))
                {
                    BitConverter.TryWriteBytes(block.AsSpan(0, 4), matIndex);
                }
                else
                {
                    // String was rewritten in place; keep the existing name index
                    // unless it somehow does not match the glow path.
                    int nameIdx = BitConverter.ToInt32(block, 0);
                    if (nameIdx < 0 || nameIdx >= newStrings.Count ||
                        !string.Equals(MatKey(newStrings[nameIdx]), MatKey(glow), StringComparison.OrdinalIgnoreCase))
                    {
                        matIndex = IndexOfString(newStrings, glow);
                        if (matIndex < 0)
                        {
                            matIndex = newStrings.Count;
                            newStrings.Add(glow);
                        }
                        BitConverter.TryWriteBytes(block.AsSpan(0, 4), matIndex);
                    }
                }

                BitConverter.TryWriteBytes(block.AsSpan(8, 4), -1); // clear lighting controller
                rawList[shaderRef] = (ushort)((rawList[shaderRef] & 0x8000) | (ushort)effectTypeIndex);
                converted++;
            }

            if (converted > 0)
            {
                DetachConvertedLightingControllers(
                    bsVersion, blockCount, convertShaders.Keys, blockBytes, rawList, typeList, newStrings);
            }

            return converted;
        }

        /// <summary>
        /// When a BSLightingShaderProperty is retyped in place to BSEffectShaderProperty,
        /// any BSLightingShaderProperty*Controller targeting it — and any NiControllerSequence
        /// ControlledBlock referencing it — must be detached, or Fallout 76 crashes writing
        /// into a null lighting shader constant buffer when loading the mesh.
        /// </summary>
        private static void DetachConvertedLightingControllers(
            uint bsVersion,
            int blockCount,
            IEnumerable<int> convertedShaderIndices,
            List<byte[]> blockBytes,
            List<ushort> rawList,
            List<string> typeList,
            List<string> strings)
        {
            var convertedSet = new HashSet<int>(convertedShaderIndices);
            if (convertedSet.Count == 0)
                return;

            string TypeAt(int idx)
            {
                int ti = rawList[idx] & 0x7FFF;
                return ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
            }

            var convertedShapeNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < blockCount; i++)
            {
                if (!GeometryTypes.Contains(TypeAt(i)) ||
                    !TryGetShaderRefOffset(blockBytes[i], bsVersion, out int shaderOff))
                    continue;
                int sref = BitConverter.ToInt32(blockBytes[i], shaderOff);
                if (!convertedSet.Contains(sref))
                    continue;
                int nameIdx = BitConverter.ToInt32(blockBytes[i], 0);
                if (nameIdx >= 0 && nameIdx < strings.Count && !string.IsNullOrEmpty(strings[nameIdx]))
                    convertedShapeNames.Add(strings[nameIdx]);
            }

            var deadControllers = new HashSet<int>();
            for (int i = 0; i < blockCount; i++)
            {
                string t = TypeAt(i);
                if (!t.StartsWith("BSLightingShaderProperty", StringComparison.Ordinal) ||
                    !t.EndsWith("Controller", StringComparison.Ordinal))
                    continue;
                var blk = blockBytes[i];
                if (blk.Length < 26)
                    continue;
                int target = BitConverter.ToInt32(blk, 22);
                if (!convertedSet.Contains(target))
                    continue;

                deadControllers.Add(i);
                BitConverter.TryWriteBytes(blk.AsSpan(0, 4), -1);
                ushort flags = BitConverter.ToUInt16(blk, 4);
                BitConverter.TryWriteBytes(blk.AsSpan(4, 2), (ushort)(flags & ~0x0008));
                BitConverter.TryWriteBytes(blk.AsSpan(22, 4), -1);
            }

            if (deadControllers.Count == 0 && convertedShapeNames.Count == 0)
                return;

            for (int i = 0; i < blockCount; i++)
            {
                if (deadControllers.Contains(i))
                    continue;
                string t = TypeAt(i);
                if (!t.EndsWith("Controller", StringComparison.Ordinal))
                    continue;
                var blk = blockBytes[i];
                if (blk.Length < 4)
                    continue;
                int next = BitConverter.ToInt32(blk, 0);
                if (deadControllers.Contains(next))
                    BitConverter.TryWriteBytes(blk.AsSpan(0, 4), -1);
            }

            const int ControlledBlockSize = 29;
            for (int i = 0; i < blockCount; i++)
            {
                if (TypeAt(i) != "NiControllerSequence")
                    continue;
                var blk = blockBytes[i];
                if (blk.Length < 12 + 34)
                    continue;

                uint numCb = BitConverter.ToUInt32(blk, 4);
                long cbEndLong = 12L + (long)numCb * ControlledBlockSize;
                if (cbEndLong > blk.Length - 30)
                    continue;
                int cbEnd = (int)cbEndLong;

                int keptCount = 0;
                var kept = new List<int>((int)numCb);
                for (int c = 0; c < numCb; c++)
                {
                    int off = 12 + c * ControlledBlockSize;
                    int ctrlRef = BitConverter.ToInt32(blk, off + 4);
                    int nodeNameIdx = BitConverter.ToInt32(blk, off + 9);
                    int propTypeIdx = BitConverter.ToInt32(blk, off + 13);
                    int ctrlTypeIdx = BitConverter.ToInt32(blk, off + 17);

                    string nodeName = nodeNameIdx >= 0 && nodeNameIdx < strings.Count ? strings[nodeNameIdx] : "";
                    string propType = propTypeIdx >= 0 && propTypeIdx < strings.Count ? strings[propTypeIdx] : "";
                    string ctrlType = ctrlTypeIdx >= 0 && ctrlTypeIdx < strings.Count ? strings[ctrlTypeIdx] : "";

                    bool isDead = deadControllers.Contains(ctrlRef)
                        || (convertedShapeNames.Contains(nodeName)
                            && (propType == "BSLightingShaderProperty"
                                || ctrlType.StartsWith("BSLightingShaderProperty", StringComparison.Ordinal)));
                    if (!isDead)
                    {
                        kept.Add(off);
                        keptCount++;
                    }
                }

                if (keptCount == numCb)
                    continue;

                int tailLen = blk.Length - cbEnd;
                var rebuilt = new byte[12 + keptCount * ControlledBlockSize + tailLen];
                Buffer.BlockCopy(blk, 0, rebuilt, 0, 12);
                BitConverter.TryWriteBytes(rebuilt.AsSpan(4, 4), (uint)keptCount);
                for (int k = 0; k < keptCount; k++)
                    Buffer.BlockCopy(blk, kept[k], rebuilt, 12 + k * ControlledBlockSize, ControlledBlockSize);
                Buffer.BlockCopy(blk, cbEnd, rebuilt, 12 + keptCount * ControlledBlockSize, tailLen);
                blockBytes[i] = rebuilt;
            }
        }

        internal static bool TryParseForTests(byte[] nif, out string[] blockTypes, out byte[][] blocks, out string[] strings)
        {
            blockTypes = Array.Empty<string>();
            blocks = Array.Empty<byte[]>();
            strings = Array.Empty<string>();
            if (!TryParse(nif, out _, out int blockCount, out var types, out var rawTypeIndex,
                    out var sizes, out var offsets, out strings, out _, out _, out _, out _))
                return false;
            blockTypes = new string[blockCount];
            blocks = new byte[blockCount][];
            for (int i = 0; i < blockCount; i++)
            {
                int ti = rawTypeIndex[i] & 0x7FFF;
                blockTypes[i] = ti >= 0 && ti < types.Length ? types[ti] : "";
                var slice = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], slice, 0, sizes[i]);
                blocks[i] = slice;
            }
            return true;
        }

        /// <summary>
        /// Outline: keep the body lighting and add thin hard-edge strips on each
        /// lit shape (open edges + creases steeper than ~35°). Strips stay in the
        /// source vertex format so skinned vendors keep bone weights; each copy
        /// gets its own skin instance + bone data.
        /// </summary>
        private static int TryAddOutlineEdgeLines(
            byte[] nif, uint bsVersion, int blockCount, string[] types, ushort[] rawTypeIndex,
            int[] sizes, int[] offsets, string[] strings,
            Dictionary<string, string> mapped, int effectTypeIndex,
            List<byte[]> blockBytes, List<ushort> rawList, List<string> typeList, List<string> newStrings,
            List<string> keptLighting)
        {
            if (blockBytes.Count == 0)
                return 0;

            int added = 0;

            int nameIndex = IndexOfString(newStrings, "esp_outline");
            if (nameIndex < 0)
            {
                nameIndex = newStrings.Count;
                newStrings.Add("esp_outline");
            }

            // Largest lit body extent — tiny detail shapes (buttons, screws) skip strips.
            float maxLitExtent = 0f;
            for (int shapeIndex = 0; shapeIndex < blockCount; shapeIndex++)
            {
                if (!TryGetOutlineLitShape(blockBytes, rawTypeIndex, types, sizes, offsets, strings, nif,
                        mapped, shapeIndex, bsVersion, out _, out _, out _, out float ext))
                    continue;
                if (ext > maxLitExtent) maxLitExtent = ext;
            }
            float minShapeExtent = maxLitExtent > 0f ? maxLitExtent * 0.15f : 0f;

            for (int shapeIndex = 0; shapeIndex < blockCount; shapeIndex++)
            {
                if (!TryGetOutlineLitShape(blockBytes, rawTypeIndex, types, sizes, offsets, strings, nif,
                        mapped, shapeIndex, bsVersion, out string shapeType, out string old, out string glow,
                        out float shapeExtent))
                    continue;

                if (minShapeExtent > 0f && shapeExtent < minShapeExtent)
                {
                    keptLighting.Add(old);
                    continue;
                }

                var shape = blockBytes[shapeIndex];
                if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                    continue;

                if (!TryFindParentNodeIndex(blockBytes, rawList, typeList, shapeIndex, out int parentIndex))
                {
                    keptLighting.Add(old);
                    continue;
                }

                int skinRef = BitConverter.ToInt32(shape, shaderOff - 4);

                if (!TryBuildHardEdgeStripShape(shape, bsVersion, nameIndex, -1, skinRef,
                        maxLitExtent, out var stripShape, out _))
                {
                    keptLighting.Add(old);
                    continue;
                }

                int matIndex = IndexOfString(newStrings, glow);
                if (matIndex < 0)
                {
                    matIndex = newStrings.Count;
                    newStrings.Add(glow);
                }

                int shaderBlockIndex = blockBytes.Count;
                byte[] effect = new byte[12];
                BitConverter.TryWriteBytes(effect.AsSpan(0, 4), matIndex);
                BitConverter.TryWriteBytes(effect.AsSpan(8, 4), -1);
                blockBytes.Add(effect);
                rawList.Add((ushort)effectTypeIndex);

                if (!TryGetShaderRefOffset(stripShape, bsVersion, out int stripShaderOff))
                {
                    blockBytes.RemoveAt(blockBytes.Count - 1);
                    rawList.RemoveAt(rawList.Count - 1);
                    keptLighting.Add(old);
                    continue;
                }
                BitConverter.TryWriteBytes(stripShape.AsSpan(stripShaderOff, 4), shaderBlockIndex);

                int stripBlockIndex = blockBytes.Count;
                if (!TryExtendNodeChildren(blockBytes[parentIndex], stripBlockIndex, out var extendedParent))
                {
                    blockBytes.RemoveAt(blockBytes.Count - 1);
                    rawList.RemoveAt(rawList.Count - 1);
                    keptLighting.Add(old);
                    continue;
                }

                int shapeTypeIndex = IndexOfType(typeList, shapeType);
                if (shapeTypeIndex < 0)
                {
                    shapeTypeIndex = typeList.Count;
                    typeList.Add(shapeType);
                }

                blockBytes[parentIndex] = extendedParent;
                blockBytes.Add(stripShape);
                rawList.Add((ushort)shapeTypeIndex);

                // Real skins need a private Instance + BoneData; sharing stretches the mesh.
                if (TryCloneSkinPair(blockBytes, rawList, typeList, skinRef,
                        out _, out byte[] skinInst, out ushort skinInstType,
                        out byte[] boneData, out ushort boneDataType))
                {
                    int skinInstIndex = blockBytes.Count;
                    blockBytes.Add(skinInst);
                    rawList.Add(skinInstType);
                    int boneDataIndex = blockBytes.Count;
                    blockBytes.Add(boneData);
                    rawList.Add(boneDataType);
                    BitConverter.TryWriteBytes(blockBytes[skinInstIndex].AsSpan(4, 4), boneDataIndex);
                    if (TryGetShaderRefOffset(blockBytes[stripBlockIndex], bsVersion, out int copyShaderOff))
                        BitConverter.TryWriteBytes(blockBytes[stripBlockIndex].AsSpan(copyShaderOff - 4, 4), skinInstIndex);
                }

                added++;
            }

            return added;
        }

        /// <summary>
        /// Rim (Player Vendors / All Enemies style): keep lighting, append a
        /// byte-for-byte copy of each mapped lit shape with a falloff effect
        /// material. Skinned copies get a private skin pair. BSSubIndexTriShape
        /// segment tails stay intact.
        /// </summary>
        private static int TryAddRimCopies(
            byte[] nif, uint bsVersion, int blockCount, string[] types, ushort[] rawTypeIndex,
            int[] sizes, int[] offsets, string[] strings,
            Dictionary<string, string> mapped, int effectTypeIndex,
            List<byte[]> blockBytes, List<ushort> rawList, List<string> typeList, List<string> newStrings,
            List<string> keptLighting)
        {
            if (blockBytes.Count == 0)
                return 0;

            int added = 0;
            int nameIndex = IndexOfString(newStrings, "esp_rim");
            if (nameIndex < 0)
            {
                nameIndex = newStrings.Count;
                newStrings.Add("esp_rim");
            }

            for (int shapeIndex = 0; shapeIndex < blockCount; shapeIndex++)
            {
                if (!TryGetOutlineLitShape(blockBytes, rawTypeIndex, types, sizes, offsets, strings, nif,
                        mapped, shapeIndex, bsVersion, out string shapeType, out string old, out string glow,
                        out _))
                    continue;

                var shape = blockBytes[shapeIndex];
                if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                    continue;
                if (!TryFindParentNodeIndex(blockBytes, rawList, typeList, shapeIndex, out int parentIndex))
                {
                    keptLighting.Add(old);
                    continue;
                }

                int skinRef = BitConverter.ToInt32(shape, shaderOff - 4);
                byte[] copy = (byte[])shape.Clone();
                BitConverter.TryWriteBytes(copy.AsSpan(0, 4), nameIndex);

                int matIndex = IndexOfString(newStrings, glow);
                if (matIndex < 0)
                {
                    matIndex = newStrings.Count;
                    newStrings.Add(glow);
                }

                int shaderBlockIndex = blockBytes.Count;
                byte[] effect = new byte[12];
                BitConverter.TryWriteBytes(effect.AsSpan(0, 4), matIndex);
                BitConverter.TryWriteBytes(effect.AsSpan(8, 4), -1);
                blockBytes.Add(effect);
                rawList.Add((ushort)effectTypeIndex);

                if (!TryGetShaderRefOffset(copy, bsVersion, out int copyShaderOff))
                {
                    blockBytes.RemoveAt(blockBytes.Count - 1);
                    rawList.RemoveAt(rawList.Count - 1);
                    keptLighting.Add(old);
                    continue;
                }
                BitConverter.TryWriteBytes(copy.AsSpan(copyShaderOff, 4), shaderBlockIndex);
                // Keep source alpha and skin until the clone below rewrites skin.

                int copyBlockIndex = blockBytes.Count;
                if (!TryExtendNodeChildren(blockBytes[parentIndex], copyBlockIndex, out var extendedParent))
                {
                    blockBytes.RemoveAt(blockBytes.Count - 1);
                    rawList.RemoveAt(rawList.Count - 1);
                    keptLighting.Add(old);
                    continue;
                }

                int shapeTypeIndex = IndexOfType(typeList, shapeType);
                if (shapeTypeIndex < 0)
                {
                    shapeTypeIndex = typeList.Count;
                    typeList.Add(shapeType);
                }

                blockBytes[parentIndex] = extendedParent;
                blockBytes.Add(copy);
                rawList.Add((ushort)shapeTypeIndex);

                if (TryCloneSkinPair(blockBytes, rawList, typeList, skinRef,
                        out _, out byte[] skinInst, out ushort skinInstType,
                        out byte[] boneData, out ushort boneDataType))
                {
                    int skinInstIndex = blockBytes.Count;
                    blockBytes.Add(skinInst);
                    rawList.Add(skinInstType);
                    int boneDataIndex = blockBytes.Count;
                    blockBytes.Add(boneData);
                    rawList.Add(boneDataType);
                    BitConverter.TryWriteBytes(blockBytes[skinInstIndex].AsSpan(4, 4), boneDataIndex);
                    if (TryGetShaderRefOffset(blockBytes[copyBlockIndex], bsVersion, out int skinShaderOff))
                        BitConverter.TryWriteBytes(blockBytes[copyBlockIndex].AsSpan(skinShaderOff - 4, 4), skinInstIndex);
                }

                added++;
            }

            return added;
        }

        /// <summary>
        /// Lit shape that maps to an outline glow material, with its mesh extent.
        /// </summary>
        private static bool TryGetOutlineLitShape(
            List<byte[]> blockBytes, ushort[] rawTypeIndex, string[] types,
            int[] sizes, int[] offsets, string[] strings, byte[] nif,
            Dictionary<string, string> mapped, int shapeIndex, uint bsVersion,
            out string shapeType, out string material, out string glow, out float extent)
        {
            shapeType = material = glow = "";
            extent = 0f;
            if (shapeIndex < 0 || shapeIndex >= blockBytes.Count) return false;
            int ti = rawTypeIndex[shapeIndex] & 0x7FFF;
            shapeType = ti >= 0 && ti < types.Length ? types[ti] : "";
            if (!GeometryTypes.Contains(shapeType)) return false;

            var shape = blockBytes[shapeIndex];
            if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                return false;
            int shaderRef = BitConverter.ToInt32(shape, shaderOff);
            if (shaderRef < 0 || shaderRef >= blockBytes.Count) return false;

            int sti = rawTypeIndex[shaderRef] & 0x7FFF;
            string shaderType = sti >= 0 && sti < types.Length ? types[sti] : "";
            if (!string.Equals(shaderType, "BSLightingShaderProperty", StringComparison.Ordinal))
                return false;

            if (sizes[shaderRef] >= 4)
                material = NameAt(strings, BitConverter.ToInt32(nif, offsets[shaderRef])).Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(material) || !mapped.TryGetValue(MatKey(material), out glow!))
                return false;

            if (!TryReadShapeTriangles(shape, bsVersion, out var positions, out _))
                return false;
            extent = ExtentOfPositions(positions);
            return extent > 0f;
        }

        private static float ExtentOfPositions(float[] positions)
        {
            if (positions == null || positions.Length < 3) return 0f;
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int v = 0; v < positions.Length / 3; v++)
            {
                float x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
                ExpandBound(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ, x, y, z);
            }
            float ex = maxX - minX, ey = maxY - minY, ez = maxZ - minZ;
            float extent = MathF.Max(ex, MathF.Max(ey, ez));
            return extent < 1e-6f ? 0f : extent;
        }

        /// <summary>
        /// Build an esp_outline shape of thin hard-edge strips in the source
        /// vertex format (open edges + creases). Caps at 65k verts / 20k tris.
        /// </summary>
        private static bool TryBuildHardEdgeStripShape(
            byte[] source, uint bsVersion, int nameIndex, int shaderBlockIndex, int skinRef,
            float vendorExtent, out byte[] shape, out int triCount)
        {
            shape = Array.Empty<byte>();
            triCount = 0;
            if (!TryReadShapeVertexLayout(source, bsVersion,
                    out ulong desc, out int stride, out bool fullPrec,
                    out int vertDataStart, out ushort srcVertCount, out uint srcTriCount))
                return false;
            if (!TryReadShapeTriangles(source, bsVersion, out var positions, out var indices))
                return false;
            if (srcVertCount == 0 || srcTriCount == 0) return false;

            if (!TryCollectHardEdges(positions, indices, vendorExtent,
                    out var edges, out var faceNormals, out float extent))
                return false;
            if (edges.Count == 0) return false;

            float halfWidth = Math.Clamp(extent * 0.002f, 0.25f, 0.6f);
            float outward = halfWidth * 0.25f;

            int stripCount = 0;
            for (int e = 0; e < edges.Count; e++)
            {
                if (edges[e].Face0 >= 0) stripCount++;
                if (edges[e].Face1 >= 0) stripCount++;
            }
            if (stripCount == 0) return false;

            int outVerts = stripCount * 4;
            int outTris = stripCount * 2;
            if (outVerts > 65535 || outTris > 20000) return false;

            byte[] vertBytes = new byte[outVerts * stride];
            ushort[] outIndices = new ushort[outTris * 3];
            int vertWrite = 0;
            int triWrite = 0;
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

            for (int e = 0; e < edges.Count; e++)
            {
                var edge = edges[e];
                for (int side = 0; side < 2; side++)
                {
                    int face = side == 0 ? edge.Face0 : edge.Face1;
                    if (face < 0) continue;

                    float nx = faceNormals[face * 3];
                    float ny = faceNormals[face * 3 + 1];
                    float nz = faceNormals[face * 3 + 2];
                    float ax = positions[edge.OrigA * 3];
                    float ay = positions[edge.OrigA * 3 + 1];
                    float az = positions[edge.OrigA * 3 + 2];
                    float bx = positions[edge.OrigB * 3];
                    float by = positions[edge.OrigB * 3 + 1];
                    float bz = positions[edge.OrigB * 3 + 2];
                    float dx = bx - ax, dy = by - ay, dz = bz - az;
                    float dLen = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dLen < 1e-8f) continue;
                    dx /= dLen; dy /= dLen; dz /= dLen;

                    // Sideways in the face plane, perpendicular to the edge.
                    float sx = ny * dz - nz * dy;
                    float sy = nz * dx - nx * dz;
                    float sz = nx * dy - ny * dx;
                    float sLen = MathF.Sqrt(sx * sx + sy * sy + sz * sz);
                    if (sLen < 1e-8f) continue;
                    sx = sx / sLen * halfWidth;
                    sy = sy / sLen * halfWidth;
                    sz = sz / sLen * halfWidth;
                    float ox = nx * outward, oy = ny * outward, oz = nz * outward;

                    int baseVert = vertWrite;
                    WriteStripCorner(vertBytes, stride, fullPrec, source, vertDataStart,
                        edge.OrigA, vertWrite++, ax - sx + ox, ay - sy + oy, az - sz + oz);
                    WriteStripCorner(vertBytes, stride, fullPrec, source, vertDataStart,
                        edge.OrigA, vertWrite++, ax + sx + ox, ay + sy + oy, az + sz + oz);
                    WriteStripCorner(vertBytes, stride, fullPrec, source, vertDataStart,
                        edge.OrigB, vertWrite++, bx + sx + ox, by + sy + oy, bz + sz + oz);
                    WriteStripCorner(vertBytes, stride, fullPrec, source, vertDataStart,
                        edge.OrigB, vertWrite++, bx - sx + ox, by - sy + oy, bz - sz + oz);

                    outIndices[triWrite++] = (ushort)baseVert;
                    outIndices[triWrite++] = (ushort)(baseVert + 1);
                    outIndices[triWrite++] = (ushort)(baseVert + 2);
                    outIndices[triWrite++] = (ushort)baseVert;
                    outIndices[triWrite++] = (ushort)(baseVert + 2);
                    outIndices[triWrite++] = (ushort)(baseVert + 3);

                    ExpandBound(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ,
                        ax - sx + ox, ay - sy + oy, az - sz + oz);
                    ExpandBound(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ,
                        ax + sx + ox, ay + sy + oy, az + sz + oz);
                    ExpandBound(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ,
                        bx + sx + ox, by + sy + oy, bz + sz + oz);
                    ExpandBound(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ,
                        bx - sx + ox, by - sy + oy, bz - sz + oz);
                }
            }

            if (vertWrite < 4 || triWrite < 6) return false;
            outVerts = vertWrite;
            outTris = triWrite / 3;
            if (outVerts > 65535 || outTris > 20000) return false;

            // Trim buffers if some edges were skipped after the strip count estimate.
            if (outVerts * stride < vertBytes.Length)
                Array.Resize(ref vertBytes, outVerts * stride);
            if (triWrite < outIndices.Length)
                Array.Resize(ref outIndices, triWrite);

            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            float cz = (minZ + maxZ) * 0.5f;
            float rx = maxX - cx, ry = maxY - cy, rz = maxZ - cz;
            float radius = MathF.Sqrt(rx * rx + ry * ry + rz * rz);

            return TryAssembleOutlineStripShape(
                source, bsVersion, nameIndex, shaderBlockIndex, skinRef,
                desc, stride, vertBytes, outIndices, outVerts, outTris,
                cx, cy, cz, radius, out shape, out triCount);
        }

        private static void ExpandBound(
            ref float minX, ref float minY, ref float minZ,
            ref float maxX, ref float maxY, ref float maxZ,
            float x, float y, float z)
        {
            if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
            if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
        }

        private static void WriteStripCorner(
            byte[] dest, int stride, bool fullPrec,
            byte[] source, int vertDataStart, int srcVert, int destVert,
            float x, float y, float z)
        {
            int srcOff = vertDataStart + srcVert * stride;
            int dstOff = destVert * stride;
            Buffer.BlockCopy(source, srcOff, dest, dstOff, stride);
            if (fullPrec)
            {
                BitConverter.TryWriteBytes(dest.AsSpan(dstOff, 4), x);
                BitConverter.TryWriteBytes(dest.AsSpan(dstOff + 4, 4), y);
                BitConverter.TryWriteBytes(dest.AsSpan(dstOff + 8, 4), z);
            }
            else
            {
                BitConverter.TryWriteBytes(dest.AsSpan(dstOff, 2), EspMarkerFactory.FloatToHalf(x));
                BitConverter.TryWriteBytes(dest.AsSpan(dstOff + 2, 2), EspMarkerFactory.FloatToHalf(y));
                BitConverter.TryWriteBytes(dest.AsSpan(dstOff + 4, 2), EspMarkerFactory.FloatToHalf(z));
            }
        }

        private readonly struct HardEdge
        {
            public readonly int OrigA, OrigB;
            public readonly int Face0, Face1;
            public HardEdge(int origA, int origB, int face0, int face1)
            {
                OrigA = origA; OrigB = origB; Face0 = face0; Face1 = face1;
            }
        }

        // Tunable stroke filters (picture-check may adjust these).
        private const float StrokeJoinDot = 0.8192f;      // cos(35°) — gentle curves stay one stroke
        private const float StrokeMinPartFrac = 0.12f;     // ≥ 12% of this part's extent
        private const float StrokeMinVendorFrac = 0.05f;   // or ≥ 5% of the vendor's largest part
        private const float StrokeOuterFrac = 0.08f;       // tip/mid near AABB face = outer form
        private const float StrokeAlwaysKeepFrac = 0.35f;  // very long strokes keep even if inset

        /// <summary>
        /// Count outline hard edges for tests (after stroke filter).
        /// </summary>
        internal static bool TryCountOutlineHardEdges(
            float[] positions, uint[] indices, out int edgeCount)
        {
            return TryCountOutlineHardEdges(positions, indices, vendorExtent: 0f, out edgeCount);
        }

        internal static bool TryCountOutlineHardEdges(
            float[] positions, uint[] indices, float vendorExtent, out int edgeCount)
        {
            edgeCount = 0;
            if (!TryCollectHardEdges(positions, indices, vendorExtent, out var edges, out _, out _))
                return false;
            edgeCount = edges.Count;
            return edgeCount > 0;
        }

        /// <summary>
        /// Kept outline segments for tests — each is a real mesh edge.
        /// </summary>
        internal static bool TryGetOutlineHardEdges(
            float[] positions, uint[] indices, float vendorExtent,
            out List<(int A, int B)> segments)
        {
            segments = new List<(int A, int B)>();
            if (!TryCollectHardEdges(positions, indices, vendorExtent, out var edges, out _, out _))
                return false;
            for (int i = 0; i < edges.Count; i++)
                segments.Add((edges[i].OrigA, edges[i].OrigB));
            return segments.Count > 0;
        }

        /// <summary>
        /// Real mesh creases joined into strokes; short detail dropped.
        /// Box → 12, pyramid → 8, cylinder rims kept.
        /// </summary>
        private static bool TryCollectHardEdges(
            float[] positions, uint[] indices, float vendorExtent,
            out List<HardEdge> edges, out float[] faceNormals, out float extent)
        {
            edges = new List<HardEdge>();
            faceNormals = Array.Empty<float>();
            extent = ExtentOfPositions(positions);
            if (extent < 1e-6f) extent = 1f;
            float vendorRef = vendorExtent > 1e-3f ? vendorExtent : extent;

            if (!TryCollectCreaseHardEdges(positions, indices, out var raw, out faceNormals, out int[] weld))
                return false;
            if (raw.Count == 0) return false;

            edges = FilterMainLineEdges(positions, raw, weld, extent, vendorRef);
            return edges.Count > 0;
        }

        /// <summary>
        /// Open edges + creases where abs(dot(n0,n1)) &lt; 0.6 (~53°).
        /// </summary>
        private static bool TryCollectCreaseHardEdges(
            float[] positions, uint[] indices,
            out List<HardEdge> edges, out float[] faceNormals, out int[] weld)
        {
            edges = new List<HardEdge>();
            faceNormals = Array.Empty<float>();
            weld = Array.Empty<int>();
            int vertCount = positions.Length / 3;
            int triCount = indices.Length / 3;
            if (vertCount == 0 || triCount == 0) return false;

            float extent = ExtentOfPositions(positions);
            if (extent < 1e-6f) extent = 1f;
            float weldEps = Math.Max(extent * 1e-5f, 1e-4f);
            weld = WeldPositions(positions, weldEps);

            faceNormals = new float[triCount * 3];
            var edgeMap = new Dictionary<(int, int), (int Face0, int Face1, int OrigA, int OrigB)>();
            for (int t = 0; t < triCount; t++)
            {
                int i0 = (int)indices[t * 3];
                int i1 = (int)indices[t * 3 + 1];
                int i2 = (int)indices[t * 3 + 2];
                if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= vertCount || i1 >= vertCount || i2 >= vertCount)
                    continue;

                float ax = positions[i0 * 3], ay = positions[i0 * 3 + 1], az = positions[i0 * 3 + 2];
                float bx = positions[i1 * 3], by = positions[i1 * 3 + 1], bz = positions[i1 * 3 + 2];
                float cx = positions[i2 * 3], cy = positions[i2 * 3 + 1], cz = positions[i2 * 3 + 2];
                float e1x = bx - ax, e1y = by - ay, e1z = bz - az;
                float e2x = cx - ax, e2y = cy - ay, e2z = cz - az;
                float nx = e1y * e2z - e1z * e2y;
                float ny = e1z * e2x - e1x * e2z;
                float nz = e1x * e2y - e1y * e2x;
                float nLen = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nLen > 1e-12f) { nx /= nLen; ny /= nLen; nz /= nLen; }
                faceNormals[t * 3] = nx;
                faceNormals[t * 3 + 1] = ny;
                faceNormals[t * 3 + 2] = nz;

                AddEdgeFace(edgeMap, weld[i0], weld[i1], t, i0, i1);
                AddEdgeFace(edgeMap, weld[i1], weld[i2], t, i1, i2);
                AddEdgeFace(edgeMap, weld[i2], weld[i0], t, i2, i0);
            }

            const float creaseDot = 0.5f; // ~60° — drop soft bevels, keep real corners
            foreach (var kv in edgeMap)
            {
                var (face0, face1, origA, origB) = kv.Value;
                if (face0 < 0) continue;
                if (face1 < 0)
                {
                    edges.Add(new HardEdge(origA, origB, face0, -1));
                    continue;
                }
                float d =
                    faceNormals[face0 * 3] * faceNormals[face1 * 3] +
                    faceNormals[face0 * 3 + 1] * faceNormals[face1 * 3 + 1] +
                    faceNormals[face0 * 3 + 2] * faceNormals[face1 * 3 + 2];
                if (MathF.Abs(d) < creaseDot)
                    edges.Add(new HardEdge(origA, origB, face0, face1));
            }
            return edges.Count > 0;
        }

        private sealed class EdgeChain
        {
            public List<int> SegIndices = new();
            public float Length;
        }

        /// <summary>
        /// Join crease segments into strokes (bend under ~35°). Keep loops.
        /// Drop short detail. Emit every original segment (no tip-to-tip chords).
        /// </summary>
        private static List<HardEdge> FilterMainLineEdges(
            float[] positions, List<HardEdge> raw, int[] weld, float partExtent, float vendorExtent)
        {
            int n = raw.Count;
            if (n == 0) return raw;

            var wa = new int[n];
            var wb = new int[n];
            var len = new float[n];
            var dx = new float[n];
            var dy = new float[n];
            var dz = new float[n];
            for (int i = 0; i < n; i++)
            {
                int oa = raw[i].OrigA, ob = raw[i].OrigB;
                wa[i] = weld[oa];
                wb[i] = weld[ob];
                float ax = positions[oa * 3], ay = positions[oa * 3 + 1], az = positions[oa * 3 + 2];
                float bx = positions[ob * 3], by = positions[ob * 3 + 1], bz = positions[ob * 3 + 2];
                float ex = bx - ax, ey = by - ay, ez = bz - az;
                float el = MathF.Sqrt(ex * ex + ey * ey + ez * ez);
                len[i] = el;
                if (el > 1e-8f) { dx[i] = ex / el; dy[i] = ey / el; dz[i] = ez / el; }
            }

            var adj = new Dictionary<int, List<int>>();
            void Link(int v, int ei)
            {
                if (!adj.TryGetValue(v, out var list))
                {
                    list = new List<int>();
                    adj[v] = list;
                }
                list.Add(ei);
            }
            for (int i = 0; i < n; i++)
            {
                Link(wa[i], i);
                Link(wb[i], i);
            }

            var used = new bool[n];
            var chains = new List<EdgeChain>();

            for (int start = 0; start < n; start++)
            {
                if (used[start]) continue;
                var chain = new EdgeChain();
                GrowChain(start, wb[start], wa, wb, dx, dy, dz, adj, used, chain.SegIndices);
                chain.SegIndices.Reverse();
                GrowChainFrom(start, wa[start], wa, wb, dx, dy, dz, adj, used, chain.SegIndices);

                float total = 0f;
                for (int s = 0; s < chain.SegIndices.Count; s++)
                    total += len[chain.SegIndices[s]];
                chain.Length = total;
                chains.Add(chain);
            }

            float minLen = Math.Max(
                Math.Max(partExtent * StrokeMinPartFrac, vendorExtent * StrokeMinVendorFrac),
                1.5f);
            float alwaysKeep = Math.Max(partExtent * StrokeAlwaysKeepFrac, minLen);
            float tol = Math.Max(partExtent * StrokeOuterFrac, 1f);

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int v = 0; v < positions.Length / 3; v++)
                ExpandBound(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ,
                    positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2]);

            bool NearOuter(int tip)
            {
                float x = positions[tip * 3], y = positions[tip * 3 + 1], z = positions[tip * 3 + 2];
                return x <= minX + tol || x >= maxX - tol
                    || y <= minY + tol || y >= maxY - tol
                    || z <= minZ + tol || z >= maxZ - tol;
            }

            var result = new List<HardEdge>();
            foreach (var c in chains)
            {
                if (c.Length < minLen) continue;
                // Drop interior clutter (grates / panel seams) unless the stroke
                // is a major length or touches the outer AABB surface.
                if (c.Length < alwaysKeep)
                {
                    int first = c.SegIndices[0];
                    int last = c.SegIndices[^1];
                    int[] tips =
                    {
                        raw[first].OrigA, raw[first].OrigB, raw[last].OrigA, raw[last].OrigB
                    };
                    bool outer = false;
                    for (int t = 0; t < tips.Length && !outer; t++)
                        outer = NearOuter(tips[t]);
                    if (!outer) continue;
                }
                // Every original segment — never a tip-to-tip shortcut.
                for (int s = 0; s < c.SegIndices.Count; s++)
                    result.Add(raw[c.SegIndices[s]]);
            }
            return result;
        }

        private static void GrowChain(
            int startEi, int growFromVert,
            int[] wa, int[] wb,
            float[] dx, float[] dy, float[] dz,
            Dictionary<int, List<int>> adj, bool[] used, List<int> outSegs)
        {
            used[startEi] = true;
            outSegs.Add(startEi);
            GrowChainFrom(startEi, growFromVert, wa, wb, dx, dy, dz, adj, used, outSegs);
        }

        private static void GrowChainFrom(
            int prevEi, int atVert,
            int[] wa, int[] wb,
            float[] dx, float[] dy, float[] dz,
            Dictionary<int, List<int>> adj, bool[] used, List<int> outSegs)
        {
            int curEi = prevEi;
            int curVert = atVert;
            float idx, idy, idz;
            if (wa[curEi] == curVert)
            {
                idx = -dx[curEi]; idy = -dy[curEi]; idz = -dz[curEi];
            }
            else
            {
                idx = dx[curEi]; idy = dy[curEi]; idz = dz[curEi];
            }

            while (true)
            {
                if (!adj.TryGetValue(curVert, out var neighbors)) break;
                int best = -1;
                float bestDot = StrokeJoinDot;
                for (int n = 0; n < neighbors.Count; n++)
                {
                    int ei = neighbors[n];
                    if (used[ei] || ei == curEi) continue;
                    float odx, ody, odz;
                    if (wa[ei] == curVert) { odx = dx[ei]; ody = dy[ei]; odz = dz[ei]; }
                    else if (wb[ei] == curVert) { odx = -dx[ei]; ody = -dy[ei]; odz = -dz[ei]; }
                    else continue;
                    float dot = idx * odx + idy * ody + idz * odz;
                    if (dot >= bestDot) { bestDot = dot; best = ei; }
                }
                if (best < 0) break;
                used[best] = true;
                outSegs.Add(best);
                int nextVert = wa[best] == curVert ? wb[best] : wa[best];
                if (wa[best] == curVert) { idx = dx[best]; idy = dy[best]; idz = dz[best]; }
                else { idx = -dx[best]; idy = -dy[best]; idz = -dz[best]; }
                curEi = best;
                curVert = nextVert;
            }
        }

        private static int[] WeldPositions(float[] positions, float weldEps)
        {
            int vertCount = positions.Length / 3;
            int[] weld = new int[vertCount];
            var buckets = new Dictionary<(int, int, int), List<int>>();
            float epsSq = weldEps * weldEps;
            for (int v = 0; v < vertCount; v++)
            {
                float x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
                int bx = (int)MathF.Floor(x / weldEps);
                int by = (int)MathF.Floor(y / weldEps);
                int bz = (int)MathF.Floor(z / weldEps);
                int found = -1;
                for (int ox = -1; ox <= 1 && found < 0; ox++)
                for (int oy = -1; oy <= 1 && found < 0; oy++)
                for (int oz = -1; oz <= 1 && found < 0; oz++)
                {
                    if (!buckets.TryGetValue((bx + ox, by + oy, bz + oz), out var list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int o = list[i];
                        float ddx = positions[o * 3] - x;
                        float ddy = positions[o * 3 + 1] - y;
                        float ddz = positions[o * 3 + 2] - z;
                        if (ddx * ddx + ddy * ddy + ddz * ddz <= epsSq)
                        {
                            found = o;
                            break;
                        }
                    }
                }
                if (found < 0)
                {
                    found = v;
                    var key = (bx, by, bz);
                    if (!buckets.TryGetValue(key, out var list))
                    {
                        list = new List<int>();
                        buckets[key] = list;
                    }
                    list.Add(v);
                }
                weld[v] = found;
            }
            return weld;
        }

        private static void AddEdgeFace(
            Dictionary<(int, int), (int Face0, int Face1, int OrigA, int OrigB)> map,
            int wa, int wb, int face, int origA, int origB)
        {
            if (wa == wb) return;
            int a = wa < wb ? wa : wb;
            int b = wa < wb ? wb : wa;
            // Keep original endpoint order matching the smaller weld index side.
            int oa = wa < wb ? origA : origB;
            int ob = wa < wb ? origB : origA;
            var key = (a, b);
            if (!map.TryGetValue(key, out var cur))
            {
                map[key] = (face, -1, oa, ob);
                return;
            }
            if (cur.Face1 < 0)
                map[key] = (cur.Face0, face, cur.OrigA, cur.OrigB);
        }

        private static bool TryReadShapeVertexLayout(
            byte[] shape, uint bsVersion,
            out ulong desc, out int stride, out bool fullPrec,
            out int vertDataStart, out ushort vertexCount, out uint triCount)
        {
            desc = 0; stride = 0; fullPrec = false; vertDataStart = 0;
            vertexCount = 0; triCount = 0;
            if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                return false;
            int p = shaderOff + 4 + 4;
            if (p + 8 + 4 + 2 + 4 > shape.Length) return false;
            desc = BitConverter.ToUInt64(shape, p);
            stride = (int)((desc & 0xF) * 4);
            fullPrec = ((desc >> 54) & 1) != 0;
            if (stride < 6) return false;
            p += 8;
            triCount = BitConverter.ToUInt32(shape, p); p += 4;
            vertexCount = BitConverter.ToUInt16(shape, p); p += 2;
            uint dataSize = BitConverter.ToUInt32(shape, p); p += 4;
            long need = (long)vertexCount * stride + (long)triCount * 6;
            if (need > dataSize || p + need > shape.Length) return false;
            vertDataStart = p;
            return vertexCount > 0 && triCount > 0;
        }

        /// <summary>
        /// Assemble an outline strip shape: source header (name/transform/desc),
        /// new verts/tris, cleared controller/collision/alpha/extras.
        /// </summary>
        private static bool TryAssembleOutlineStripShape(
            byte[] source, uint bsVersion, int nameIndex, int shaderBlockIndex, int skinRef,
            ulong desc, int stride, byte[] vertBytes, ushort[] indices,
            int vertCount, int triCount,
            float cx, float cy, float cz, float radius,
            out byte[] shape, out int writtenTris)
        {
            shape = Array.Empty<byte>();
            writtenTris = 0;
            if (!TrySkipObjectNetPrefixToController(source, out int controllerOffset))
                return false;
            if (!TryGetShaderRefOffset(source, bsVersion, out int srcShaderOff))
                return false;

            // Header through alpha property (skin + shader + alpha).
            int headerEnd = srcShaderOff + 8;
            if (headerEnd > source.Length) return false;

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(nameIndex);
            bw.Write(0u); // drop extras
            bw.Write(source, controllerOffset, headerEnd - controllerOffset);

            shape = ms.ToArray();
            if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                return false;

            BitConverter.TryWriteBytes(shape.AsSpan(8, 4), -1); // controller
            int collisionOff = 8 + 4 + 4 + 12 + 36 + 4;
            if (collisionOff + 20 > shape.Length) return false;
            BitConverter.TryWriteBytes(shape.AsSpan(collisionOff, 4), -1);
            BitConverter.TryWriteBytes(shape.AsSpan(collisionOff + 4, 4), cx);
            BitConverter.TryWriteBytes(shape.AsSpan(collisionOff + 8, 4), cy);
            BitConverter.TryWriteBytes(shape.AsSpan(collisionOff + 12, 4), cz);
            BitConverter.TryWriteBytes(shape.AsSpan(collisionOff + 16, 4), radius);

            BitConverter.TryWriteBytes(shape.AsSpan(shaderOff - 4, 4), skinRef);
            BitConverter.TryWriteBytes(shape.AsSpan(shaderOff, 4), shaderBlockIndex);
            BitConverter.TryWriteBytes(shape.AsSpan(shaderOff + 4, 4), -1); // alpha

            uint dataSize = (uint)(vertCount * stride + triCount * 6);
            using var body = new MemoryStream();
            using var bb = new BinaryWriter(body);
            bb.Write(shape);
            bb.Write(desc);
            bb.Write((uint)triCount);
            bb.Write((ushort)vertCount);
            bb.Write(dataSize);
            bb.Write(vertBytes, 0, vertCount * stride);
            for (int i = 0; i < indices.Length; i++)
                bb.Write(indices[i]);
            shape = body.ToArray();
            writtenTris = triCount;
            return true;
        }

        /// <summary>
        /// Copy a BSSkin::Instance and its BoneData. Fails when the skin ref is
        /// not a real skin instance (fixture tests use a fake index).
        /// </summary>
        private static bool TryCloneSkinPair(
            List<byte[]> blockBytes, List<ushort> rawList, List<string> typeList,
            int skinRef,
            out int newSkinRef,
            out byte[] skinInst, out ushort skinInstType,
            out byte[] boneData, out ushort boneDataType)
        {
            newSkinRef = -1;
            skinInst = Array.Empty<byte>();
            boneData = Array.Empty<byte>();
            skinInstType = 0;
            boneDataType = 0;
            if (skinRef < 0 || skinRef >= blockBytes.Count) return false;

            int sti = rawList[skinRef] & 0x7FFF;
            if (sti < 0 || sti >= typeList.Count) return false;
            if (!string.Equals(typeList[sti], "BSSkin::Instance", StringComparison.Ordinal))
                return false;

            byte[] srcInst = blockBytes[skinRef];
            if (srcInst.Length < 12) return false;
            int boneDataRef = BitConverter.ToInt32(srcInst, 4);
            if (boneDataRef < 0 || boneDataRef >= blockBytes.Count) return false;

            int bti = rawList[boneDataRef] & 0x7FFF;
            if (bti < 0 || bti >= typeList.Count) return false;
            if (!string.Equals(typeList[bti], "BSSkin::BoneData", StringComparison.Ordinal))
                return false;

            int instTypeIndex = IndexOfType(typeList, "BSSkin::Instance");
            if (instTypeIndex < 0)
            {
                instTypeIndex = typeList.Count;
                typeList.Add("BSSkin::Instance");
            }
            int boneTypeIndex = IndexOfType(typeList, "BSSkin::BoneData");
            if (boneTypeIndex < 0)
            {
                boneTypeIndex = typeList.Count;
                typeList.Add("BSSkin::BoneData");
            }

            skinInst = (byte[])srcInst.Clone();
            boneData = (byte[])blockBytes[boneDataRef].Clone();
            skinInstType = (ushort)instTypeIndex;
            boneDataType = (ushort)boneTypeIndex;
            newSkinRef = -1; // caller assigns after append
            return true;
        }

        private static bool TryGetShapeBound(byte[] shape, out float cx, out float cy, out float cz, out float radius)
        {
            cx = cy = cz = radius = 0;
            if (!TrySkipObjectNetPrefixToController(shape, out int controllerOffset))
                return false;
            int p = controllerOffset + 4;
            p += 4 + 12 + 36 + 4 + 4;
            if (p + 16 > shape.Length) return false;
            cx = BitConverter.ToSingle(shape, p);
            cy = BitConverter.ToSingle(shape, p + 4);
            cz = BitConverter.ToSingle(shape, p + 8);
            radius = BitConverter.ToSingle(shape, p + 12);
            return true;
        }

        private static bool TryGetShapeTranslation(byte[] shape, out float tx, out float ty, out float tz)
        {
            return TryGetShapeTransform(shape, out tx, out ty, out tz, out _, out _);
        }

        /// <summary>
        /// NiAVObject translation, row-major 3x3 rotation, and scale.
        /// </summary>
        private static bool TryGetShapeTransform(
            byte[] shape,
            out float tx, out float ty, out float tz,
            out float[] rotation, out float scale)
        {
            tx = ty = tz = 0;
            rotation = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            scale = 1f;
            if (!TrySkipObjectNetPrefixToController(shape, out int controllerOffset))
                return false;
            int p = controllerOffset + 4 + 4; // past controller + flags
            if (p + 12 + 36 + 4 > shape.Length) return false;
            tx = BitConverter.ToSingle(shape, p);
            ty = BitConverter.ToSingle(shape, p + 4);
            tz = BitConverter.ToSingle(shape, p + 8);
            p += 12;
            for (int i = 0; i < 9; i++)
                rotation[i] = BitConverter.ToSingle(shape, p + i * 4);
            p += 36;
            scale = BitConverter.ToSingle(shape, p);
            if (!float.IsFinite(scale) || Math.Abs(scale) < 1e-8f)
                scale = 1f;
            return true;
        }

        /// <summary>Patch scale on a shape block (tests / fixtures).</summary>
        public static bool TrySetShapeScale(byte[] shape, float scale)
        {
            if (!TrySkipObjectNetPrefixToController(shape, out int controllerOffset))
                return false;
            int p = controllerOffset + 4 + 4 + 12 + 36;
            if (p + 4 > shape.Length) return false;
            BitConverter.TryWriteBytes(shape.AsSpan(p, 4), scale);
            return true;
        }

        /// <summary>Read the NiAVObject scale from a shape block.</summary>
        public static bool TryReadShapeScale(byte[] shape, out float scale)
        {
            scale = 1f;
            if (!TryGetShapeTransform(shape, out _, out _, out _, out _, out scale))
                return false;
            return true;
        }

        /// <summary>
        /// Node whose child list already contains <paramref name="childIndex"/>.
        /// </summary>
        private static bool TryFindParentNodeIndex(
            List<byte[]> blockBytes, List<ushort> rawList, List<string> typeList, int childIndex, out int parentIndex)
        {
            parentIndex = -1;
            for (int i = 0; i < blockBytes.Count; i++)
            {
                int ti = rawList[i] & 0x7FFF;
                string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                if (t is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode"))
                    continue;
                if (!TryNodeContainsChild(blockBytes[i], childIndex))
                    continue;
                parentIndex = i;
                return true;
            }
            return false;
        }

        private static bool TryNodeContainsChild(byte[] nodeBlock, int childIndex)
        {
            if (!TryGetNodeChildren(nodeBlock, out int childrenStart, out uint childCount))
                return false;
            for (int i = 0; i < childCount; i++)
            {
                if (BitConverter.ToInt32(nodeBlock, childrenStart + i * 4) == childIndex)
                    return true;
            }
            return false;
        }

        private static bool TryGetNodeChildren(byte[] nodeBlock, out int childrenStart, out uint childCount)
        {
            childrenStart = -1;
            childCount = 0;
            if (nodeBlock == null || nodeBlock.Length < 16) return false;

            int p = 4; // name
            uint extraCount = BitConverter.ToUInt32(nodeBlock, p);
            p += 4;
            if (extraCount > 10000) return false;
            long need = (long)p + extraCount * 4L + 4 + 4 + 12 + 36 + 4 + 4 + 4;
            if (need > nodeBlock.Length) return false;
            p += (int)extraCount * 4; // extras
            p += 4; // controller
            p += 4; // flags
            p += 12; // translation
            p += 36; // rotation
            p += 4; // scale
            p += 4; // collision
            if (p + 4 > nodeBlock.Length) return false;

            childCount = BitConverter.ToUInt32(nodeBlock, p);
            childrenStart = p + 4;
            if (childCount > 100000 || childrenStart + childCount * 4 > nodeBlock.Length)
                return false;
            return true;
        }

        public static List<ShaderLink> ListShaderLinks(byte[] nif)
        {
            var links = new List<ShaderLink>();
            if (!TryParse(nif, out uint bsVersion, out int blockCount, out var types, out var rawTypeIndex,
                    out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return links;

            for (int i = 0; i < blockCount; i++)
            {
                int ti = rawTypeIndex[i] & 0x7FFF;
                string t = ti >= 0 && ti < types.Length ? types[ti] : "";
                if (!GeometryTypes.Contains(t)) continue;

                var slice = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], slice, 0, sizes[i]);
                if (!TryGetShaderRefOffset(slice, bsVersion, out int shaderOff))
                {
                    links.Add(new ShaderLink { ShapeBlock = i, ShapeType = t, Error = "shader ref not found" });
                    continue;
                }

                int shaderRef = BitConverter.ToInt32(slice, shaderOff);
                int skinRef = BitConverter.ToInt32(slice, shaderOff - 4);
                string shaderType = "";
                int shaderSize = 0;
                int shaderController = -1;
                string material = "";
                string? error = null;
                if (shaderRef >= 0)
                {
                    if (shaderRef >= blockCount)
                    {
                        error = "shader ref out of range";
                    }
                    else
                    {
                        int sti = rawTypeIndex[shaderRef] & 0x7FFF;
                        shaderType = sti >= 0 && sti < types.Length ? types[sti] : "";
                        shaderSize = sizes[shaderRef];
                        if (shaderSize >= 4)
                            material = NameAt(strings, BitConverter.ToInt32(nif, offsets[shaderRef])).Replace('\\', '/');
                        if (shaderSize >= 12)
                            shaderController = BitConverter.ToInt32(nif, offsets[shaderRef] + 8);
                    }
                }

                links.Add(new ShaderLink
                {
                    ShapeBlock = i,
                    ShapeType = t,
                    SkinRef = skinRef,
                    ShaderBlock = shaderRef,
                    ShaderType = shaderType,
                    ShaderBlockSize = shaderSize,
                    ShaderController = shaderController,
                    Material = material,
                    Error = error
                });
            }

            return links;
        }

        /// <summary>
        /// Re-parse an edited nif and confirm block sizes meet the footer and
        /// footer root refs are valid block indexes.
        /// </summary>
        public static bool TryValidate(byte[] nif, out string? error)
        {
            error = null;
            if (nif == null || nif.Length < 64)
            {
                error = "NIF too small.";
                return false;
            }

            if (!TryParse(nif, out _, out int blockCount, out _, out _, out var sizes, out var offsets,
                    out _, out _, out _, out int blocksStart, out byte[] footer))
            {
                error = "Failed to re-parse edited NIF.";
                return false;
            }

            long end = blocksStart;
            for (int i = 0; i < blockCount; i++)
            {
                if (offsets[i] != end)
                {
                    error = $"Block {i} offset mismatch.";
                    return false;
                }
                end += sizes[i];
            }

            if (end + footer.Length != nif.Length)
            {
                error = $"Footer length mismatch (blocks end {end}, file {nif.Length}, footer {footer.Length}).";
                return false;
            }

            if (footer.Length < 4)
            {
                error = "Missing nif footer root count.";
                return false;
            }

            uint rootCount = BitConverter.ToUInt32(footer, 0);
            if (rootCount > 10000 || footer.Length < 4 + (int)rootCount * 4)
            {
                error = "Invalid nif footer root list.";
                return false;
            }

            for (int i = 0; i < rootCount; i++)
            {
                int root = BitConverter.ToInt32(footer, 4 + i * 4);
                if (root < -1 || root >= blockCount)
                {
                    error = $"Footer root {i} out of range ({root}).";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Geometry with a shader must point at a valid shader block (lighting or
        /// effect). Solid converts in place; Outline keeps lighting on the body
        /// and adds an effect shell. A shape with no shader (ref -1) is left alone.
        /// </summary>
        public static bool TryValidateGeometryShaderRefs(byte[] nif, out string? error)
        {
            error = null;
            if (!TryParse(nif, out uint bsVersion, out int blockCount, out var types, out var rawTypeIndex,
                    out var sizes, out var offsets, out _, out _, out _, out _, out _))
            {
                error = "Failed to parse nif for geometry shader check.";
                return false;
            }

            int linked = 0;
            for (int i = 0; i < blockCount; i++)
            {
                int ti = rawTypeIndex[i] & 0x7FFF;
                string t = ti >= 0 && ti < types.Length ? types[ti] : "";
                if (!GeometryTypes.Contains(t)) continue;

                var slice = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], slice, 0, sizes[i]);
                if (!TryGetShaderRefOffset(slice, bsVersion, out int shaderOff))
                {
                    error = $"Geometry block {i} ({t}): cannot locate shader ref.";
                    return false;
                }

                int shaderRef = BitConverter.ToInt32(slice, shaderOff);
                if (shaderRef < 0) continue;
                linked++;
                if (shaderRef >= blockCount)
                {
                    error = $"Geometry block {i} ({t}): shader ref {shaderRef} out of range.";
                    return false;
                }

                int shaderTi = rawTypeIndex[shaderRef] & 0x7FFF;
                string shaderType = shaderTi >= 0 && shaderTi < types.Length ? types[shaderTi] : "";
                // Vanilla water / sky shaders are valid; only a non-shader block is a broken link.
                if (!shaderType.EndsWith("ShaderProperty", StringComparison.Ordinal))
                {
                    error = $"Geometry block {i} ({t}): shader ref {shaderRef} is {shaderType}.";
                    return false;
                }
            }

            if (linked == 0)
            {
                error = "No geometry blocks found.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Child block indexes of a NiNode / BSFadeNode / BSLeafAnimNode.
        /// </summary>
        public static List<int> ListNodeChildren(byte[] nif, int nodeBlock)
        {
            var result = new List<int>();
            if (!TryParse(nif, out _, out int blockCount, out var types, out var rawTypeIndex,
                    out var sizes, out var offsets, out _, out _, out _, out _, out _))
                return result;
            if (nodeBlock < 0 || nodeBlock >= blockCount) return result;
            int ti = rawTypeIndex[nodeBlock] & 0x7FFF;
            string t = ti >= 0 && ti < types.Length ? types[ti] : "";
            if (t is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "NiBillboardNode"))
                return result;
            var slice = new byte[sizes[nodeBlock]];
            Buffer.BlockCopy(nif, offsets[nodeBlock], slice, 0, sizes[nodeBlock]);
            if (!TryGetNodeChildren(slice, out int childrenStart, out uint childCount))
                return result;
            for (int i = 0; i < childCount; i++)
                result.Add(BitConverter.ToInt32(slice, childrenStart + i * 4));
            return result;
        }

        public static List<string> ListMaterialPaths(byte[] nif)
        {
            var result = new List<string>();
            if (!TryParse(nif, out _, out int blockCount, out var types, out var rawTypeIndex, out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < blockCount; i++)
            {
                int ti = rawTypeIndex[i] & 0x7FFF;
                string t = ti >= 0 && ti < types.Length ? types[ti] : "";
                if (t is not ("BSLightingShaderProperty" or "BSEffectShaderProperty")) continue;
                if (sizes[i] < 4) continue;
                int nameIdx = BitConverter.ToInt32(nif, offsets[i]);
                string name = NameAt(strings, nameIdx);
                if (!IsMaterialPath(name)) continue;
                if (seen.Add(name)) result.Add(name.Replace('\\', '/'));
            }
            return result;
        }

        /// <summary>
        /// Shader ref sits after AV object + bound (+ FO76 min/max) + skin ref.
        /// </summary>
        private static bool TryGetShaderRefOffset(byte[] shape, uint bsVersion, out int shaderOffset)
        {
            shaderOffset = -1;
            if (!TrySkipObjectNetPrefixToController(shape, out int controllerOffset))
                return false;
            int p = controllerOffset + 4; // past controller
            // flags(4) + translation(12) + rotation(36) + scale(4) + collision(4)
            p += 4 + 12 + 36 + 4 + 4;
            p += 16; // bounding sphere
            if (bsVersion >= 155)
                p += 24; // FO76 min/max
            p += 4; // skin ref
            if (p + 4 > shape.Length) return false;
            shaderOffset = p;
            return true;
        }

        private static bool TrySkipObjectNetPrefixToController(byte[] block, out int controllerOffset)
        {
            controllerOffset = -1;
            if (block == null || block.Length < 12) return false;
            int p = 4; // name
            uint extraCount = BitConverter.ToUInt32(block, p);
            p += 4;
            if (extraCount > 10000) return false;
            long need = (long)p + extraCount * 4L + 4L;
            if (need > block.Length) return false;
            p += (int)extraCount * 4;
            controllerOffset = p;
            return true;
        }

        /// <summary>
        /// Parent a beam, arrow, icon, or letter on the same node as a mesh,
        /// tip at visual top + gap. MarkerHeight is a size scale (0.5–4).
        /// When <paramref name="attachFrame"/> is non-identity (modular robot part),
        /// the node transform is written in part-local space so the glyph is upright
        /// in actor space after the game attaches the part.
        /// </summary>
        private static bool TryAppendMarkerShape(
            List<byte[]> blocks,
            List<ushort> rawTypeIndex,
            List<string> typeList,
            List<string> strings,
            int glowShaderIndex,
            uint bsVersion,
            string kind,
            int originalCount,
            float markerHeight,
            string? markerText,
            bool markerSpin,
            float markerGap,
            bool markerFaceCamera,
            bool markerCenter,
            string? markerFont,
            EspAttachFrame.Xform attachFrame,
            float markerOffsetX,
            float markerOffsetY,
            float markerOffsetZ,
            float markerRotPitch,
            float markerRotRoll,
            float markerRotYaw,
            float? assembledTopZ,
            float? assembledMinZ,
            float? assembledAnchorX,
            float? assembledAnchorY,
            out List<string> newTypes,
            out ushort[] newRaw,
            out List<byte[]> newBlocks)
        {
            newTypes = typeList;
            newRaw = rawTypeIndex.ToArray();
            newBlocks = blocks;

            if (blocks.Count == 0) return false;

            // Markers hang under the root like PintSize Arrow / Rotating Marker.
            int rootIndex = 0;
            int rootTi = rawTypeIndex[rootIndex] & 0x7FFF;
            string rootType = rootTi >= 0 && rootTi < typeList.Count ? typeList[rootTi] : "";
            if (rootType is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSOrderedNode" or "BSMultiBoundNode"))
                return false;

            // Face-camera only applies to letter markers (NiBillboardNode).
            bool useBillboard = markerFaceCamera
                && string.Equals(kind, "letter", StringComparison.OrdinalIgnoreCase);
            bool useCenter = markerCenter
                && string.Equals(kind, "letter", StringComparison.OrdinalIgnoreCase);

            if (!TryComputeMarkerPlacement(
                    blocks, rawTypeIndex, typeList, strings, bsVersion, originalCount, kind,
                    markerHeight, markerGap, attachFrame,
                    markerOffsetX, markerOffsetY, markerOffsetZ,
                    markerRotPitch, markerRotRoll, markerRotYaw,
                    assembledTopZ, assembledMinZ, assembledAnchorX, assembledAnchorY,
                    out float nodeTx, out float nodeTy, out float nodeTz,
                    out float[] nodeRot, out float meshExtent, out float meshH,
                    billboardLetter: useBillboard,
                    markerCenter: useCenter))
                return false;

            // PintSize Arrow / EspGlow use alpha ref -1; the BGEM blends.
            const int alphaRef = -1;

            int billboardType = IndexOfType(typeList, "NiBillboardNode");
            if (useBillboard && billboardType < 0)
            {
                billboardType = typeList.Count;
                typeList.Add("NiBillboardNode");
            }
            int niNodeType = IndexOfType(typeList, "NiNode");
            if (niNodeType < 0)
            {
                niNodeType = typeList.Count;
                typeList.Add("NiNode");
            }
            int triType = IndexOfType(typeList, "BSTriShape");
            if (triType < 0)
            {
                triType = typeList.Count;
                typeList.Add("BSTriShape");
            }

            float markerScale = EspMarkerFactory.NormalizeMarkerScale(markerHeight);
            float scale = Math.Max(meshExtent, 32f);
            float markerExtent = kind == "beam" ? Math.Max(scale, meshH) : scale;

            string markerNodeTypeName = useBillboard ? "NiBillboardNode" : "NiNode";
            int nodeType = useBillboard ? billboardType : niNodeType;
            if (nodeType < 0)
            {
                nodeType = typeList.Count;
                typeList.Add(markerNodeTypeName);
            }

            int nodeNameIndexSingle = IndexOfString(strings, "esp_marker");
            if (nodeNameIndexSingle < 0)
            {
                nodeNameIndexSingle = strings.Count;
                strings.Add("esp_marker");
            }
            string markerName = "esp_" + kind;
            int shapeNameIndexSingle = IndexOfString(strings, markerName);
            if (shapeNameIndexSingle < 0)
            {
                shapeNameIndexSingle = strings.Count;
                strings.Add(markerName);
            }

            byte[] singleShape = kind == "letter"
                ? EspMarkerFactory.BuildLetterMarkerTriShape(
                    markerText, shapeNameIndexSingle, glowShaderIndex, bsVersion,
                    tx: 0f, ty: 0f, tz: 0f, meshExtent: scale, alphaRef: alphaRef,
                    markerScale: markerScale, billboardPlane: useBillboard, font: markerFont,
                    billboardXY: useBillboard)
                : EspMarkerFactory.BuildMarkerTriShape(
                    kind, shapeNameIndexSingle, glowShaderIndex, bsVersion, baseZ: 0f,
                    tx: 0f, ty: 0f, tz: 0f,
                    meshExtent: markerExtent, alphaRef: alphaRef, markerScale: markerScale);

            if (singleShape == null || singleShape.Length == 0)
                return false;

            // Billboard and spin are mutually exclusive. PintSize arrows never spin.
            bool allowSpin = !useBillboard
                && markerSpin
                && !string.Equals(kind, "arrow", StringComparison.OrdinalIgnoreCase);

            int markerNodeIndex = blocks.Count;
            if (!TryExtendNodeChildren(blocks[rootIndex], markerNodeIndex, out var extendedRootSingle))
                return false;

            // Spin lives on an identity esp_spin child so XYZ rotation keys cannot
            // overwrite esp_marker's placement / attach-frame rotation.
            if (allowSpin)
            {
                int spinNameIndex = IndexOfString(strings, "esp_spin");
                if (spinNameIndex < 0)
                {
                    spinNameIndex = strings.Count;
                    strings.Add("esp_spin");
                }

                int spinNodeIndex = markerNodeIndex + 1;
                int shapeBlockIndex = markerNodeIndex + 2;
                byte[] markerNode = BuildMarkerNiNode(
                    nodeNameIndexSingle, nodeTx, nodeTy, nodeTz, nodeRot, spinNodeIndex, controller: -1);
                byte[] spinNode = BuildMarkerNiNode(
                    spinNameIndex, 0f, 0f, 0f, rotation: null, shapeBlockIndex, controller: -1);

                blocks[rootIndex] = extendedRootSingle;
                blocks.Add(markerNode);
                rawTypeIndex.Add((ushort)nodeType);
                blocks.Add(spinNode);
                rawTypeIndex.Add((ushort)niNodeType);
                blocks.Add(singleShape);
                rawTypeIndex.Add((ushort)triType);

                if (TryAttachMarkerSpin(blocks, rawTypeIndex, typeList, spinNodeIndex))
                    TryEnsureRootAnimatedFlag(blocks, rawTypeIndex, typeList, strings);
            }
            else
            {
                int shapeBlockIndex = markerNodeIndex + 1;
                byte[] markerNode = useBillboard
                    ? BuildMarkerBillboardNode(
                        nodeNameIndexSingle, nodeTx, nodeTy, nodeTz, nodeRot, shapeBlockIndex, controller: -1)
                    : BuildMarkerNiNode(
                        nodeNameIndexSingle, nodeTx, nodeTy, nodeTz, nodeRot, shapeBlockIndex, controller: -1);

                blocks[rootIndex] = extendedRootSingle;
                blocks.Add(markerNode);
                rawTypeIndex.Add((ushort)nodeType);
                blocks.Add(singleShape);
                rawTypeIndex.Add((ushort)triType);

                if (useBillboard)
                    TryEnsureRootAnimatedFlag(blocks, rawTypeIndex, typeList, strings);
            }

            newTypes = typeList;
            newRaw = rawTypeIndex.ToArray();
            newBlocks = blocks;
            return true;
        }

        /// <summary>
        /// Compute the <c>esp_marker</c> node transform in part-local space so the
        /// glyph is upright in actor space after attach-frame composition.
        /// </summary>
        internal static bool TryComputeMarkerPlacement(
            byte[] nif,
            string kind,
            EspLook look,
            EspAttachFrame.Xform attachFrame,
            float? assembledTopZ,
            float? assembledAnchorX,
            float? assembledAnchorY,
            out float nodeTx, out float nodeTy, out float nodeTz,
            out float[] nodeRot,
            out float actorTx, out float actorTy, out float actorTz,
            out float actorTopZ)
        {
            return TryComputeMarkerPlacement(
                nif, kind, look, attachFrame,
                assembledTopZ, null, assembledAnchorX, assembledAnchorY,
                out nodeTx, out nodeTy, out nodeTz, out nodeRot,
                out actorTx, out actorTy, out actorTz, out actorTopZ);
        }

        internal static bool TryComputeMarkerPlacement(
            byte[] nif,
            string kind,
            EspLook look,
            EspAttachFrame.Xform attachFrame,
            float? assembledTopZ,
            float? assembledMinZ,
            float? assembledAnchorX,
            float? assembledAnchorY,
            out float nodeTx, out float nodeTy, out float nodeTz,
            out float[] nodeRot,
            out float actorTx, out float actorTy, out float actorTz,
            out float actorTopZ)
        {
            nodeTx = nodeTy = nodeTz = 0;
            actorTx = actorTy = actorTz = actorTopZ = 0;
            nodeRot = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            if (nif == null || nif.Length < 64) return false;
            if (!TryParse(nif, out uint bsVersion, out int blockCount, out var types, out var raw,
                    out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return false;
            var blocks = new List<byte[]>(blockCount);
            for (int i = 0; i < blockCount; i++)
            {
                var b = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], b, 0, sizes[i]);
                blocks.Add(b);
            }
            bool billboardLetter = look?.MarkerFaceCamera == true
                && string.Equals(kind, "letter", StringComparison.OrdinalIgnoreCase);
            bool centerLetter = look?.MarkerCenter == true
                && string.Equals(kind, "letter", StringComparison.OrdinalIgnoreCase);
            if (!TryComputeMarkerPlacement(
                    blocks, raw.ToList(), types.ToList(), strings.ToList(), bsVersion, blockCount,
                    kind ?? "arrow",
                    look?.MarkerHeight ?? 1.5f,
                    look?.MarkerGap ?? EspMarkerFactory.DefaultMarkerGap,
                    attachFrame,
                    look?.MarkerOffsetX ?? 0f,
                    look?.MarkerOffsetY ?? 0f,
                    look?.MarkerOffsetZ ?? 0f,
                    look?.MarkerRotPitch ?? 0f,
                    look?.MarkerRotRoll ?? 0f,
                    look?.MarkerRotYaw ?? 0f,
                    assembledTopZ, assembledMinZ, assembledAnchorX, assembledAnchorY,
                    out nodeTx, out nodeTy, out nodeTz, out nodeRot, out _, out _,
                    billboardLetter: billboardLetter,
                    markerCenter: centerLetter))
                return false;

            // Actor-space tip = frame * nodeLocal (identity rotation for default arrow).
            var nodeLocal = new EspAttachFrame.Xform
            {
                R0 = nodeRot[0], R1 = nodeRot[1], R2 = nodeRot[2],
                R3 = nodeRot[3], R4 = nodeRot[4], R5 = nodeRot[5],
                R6 = nodeRot[6], R7 = nodeRot[7], R8 = nodeRot[8],
                Tx = nodeTx, Ty = nodeTy, Tz = nodeTz, Scale = 1f
            };
            var actor = EspAttachFrame.Mul(attachFrame, nodeLocal);
            actorTx = actor.Tx; actorTy = actor.Ty; actorTz = actor.Tz;
            actorTopZ = assembledTopZ ?? actorTz - EspMarkerFactory.NormalizeMarkerGap(look?.MarkerGap ?? 32f);
            return true;
        }

        private static bool TryComputeMarkerPlacement(
            List<byte[]> blocks,
            List<ushort> rawTypeIndex,
            List<string> typeList,
            List<string> strings,
            uint bsVersion,
            int originalCount,
            string kind,
            float markerHeight,
            float markerGap,
            EspAttachFrame.Xform attachFrame,
            float markerOffsetX,
            float markerOffsetY,
            float markerOffsetZ,
            float markerRotPitch,
            float markerRotRoll,
            float markerRotYaw,
            float? assembledTopZ,
            float? assembledMinZ,
            float? assembledAnchorX,
            float? assembledAnchorY,
            out float nodeTx, out float nodeTy, out float nodeTz,
            out float[] nodeRot,
            out float meshExtent,
            out float meshH,
            bool billboardLetter = false,
            bool markerCenter = false)
        {
            nodeTx = nodeTy = nodeTz = 0;
            nodeRot = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            meshExtent = 128f;
            meshH = 176f;

            if (!TryGetCombinedMeshBounds(blocks, rawTypeIndex, typeList, bsVersion, originalCount,
                    out _, out float cx, out float cy, out float minZ, out float maxZ, out meshExtent))
            {
                cx = cy = 0f;
                minZ = 0f;
                maxZ = 176f;
                meshExtent = 128f;
            }

            float tipClearance = EspMarkerFactory.NormalizeMarkerGap(markerGap);
            bool skinnedAnchor = TryGetHighestSkinBoneWorld(
                blocks, rawTypeIndex, typeList, strings, bsVersion, originalCount,
                out float boneX, out float boneY, out float boneZ);
            float posedSkinTop = boneZ;
            float posedSkinMin = minZ;
            if (skinnedAnchor &&
                TryGetPosedSkinZRange(blocks, rawTypeIndex, typeList, bsVersion, originalCount,
                    out float skinMinZ, out float skinMaxZ))
            {
                posedSkinTop = Math.Max(posedSkinTop, skinMaxZ);
                posedSkinMin = Math.Min(posedSkinMin, skinMinZ);
            }

            float markerScale = EspMarkerFactory.NormalizeMarkerScale(markerHeight);
            meshH = Math.Max(maxZ - minZ, 1f);
            float visualTop = skinnedAnchor ? Math.Max(maxZ, posedSkinTop) : maxZ;

            // Part-local default placement (pre-frame).
            float localTx = cx, localTy = cy, localTz;
            if (kind == "beam")
            {
                localTz = skinnedAnchor ? Math.Min(minZ, boneZ) : minZ;
                if (skinnedAnchor) { localTx = boneX; localTy = boneY; }
            }
            else if (kind == "letter")
            {
                float letterH = 34f * markerScale;
                if (skinnedAnchor)
                {
                    localTx = boneX;
                    localTy = boneY;
                    localTz = visualTop - letterH * 0.5f;
                }
                else
                    localTz = (minZ + maxZ) * 0.5f - letterH * 0.5f;
            }
            else if (skinnedAnchor)
            {
                localTx = boneX;
                localTy = boneY;
                localTz = visualTop + tipClearance;
            }
            else
            {
                localTz = visualTop + tipClearance;
            }

            // Lift into actor space via attach frame; override with assembled bounds when known.
            EspAttachFrame.TransformPoint(attachFrame, localTx, localTy, localTz,
                out float actorTx, out float actorTy, out float actorTz);
            EspAttachFrame.TransformPoint(attachFrame, cx, cy, visualTop,
                out float actorCx, out float actorCy, out float actorTop);
            float topZ = assembledTopZ ?? actorTop;
            float anchorX = assembledAnchorX ?? (skinnedAnchor
                ? EspAttachFrameTransformX(attachFrame, boneX, boneY, boneZ)
                : actorCx);
            float anchorY = assembledAnchorY ?? (skinnedAnchor
                ? EspAttachFrameTransformY(attachFrame, boneX, boneY, boneZ)
                : actorCy);

            if (kind == "beam")
            {
                // Keep beam base; only XY from assembled anchors.
                actorTx = anchorX;
                actorTy = anchorY;
            }
            else if (kind == "letter")
            {
                float letterH = 34f * markerScale;
                if (markerCenter)
                {
                    // Center on each item's middle. Height (gapOffset) and Move offsets still apply.
                    float midZActor;
                    if (assembledTopZ.HasValue && assembledMinZ.HasValue)
                    {
                        actorTx = anchorX;
                        actorTy = anchorY;
                        midZActor = (assembledMinZ.Value + assembledTopZ.Value) * 0.5f;
                    }
                    else
                    {
                        float localX = skinnedAnchor ? boneX : cx;
                        float localY = skinnedAnchor ? boneY : cy;
                        float localMidZ = skinnedAnchor
                            ? (posedSkinMin + posedSkinTop) * 0.5f
                            : (minZ + maxZ) * 0.5f;
                        EspAttachFrame.TransformPoint(attachFrame, localX, localY, localMidZ,
                            out actorTx, out actorTy, out midZActor);
                    }
                    // Upright letters sit on their bottom; billboard nodes sit at text center.
                    float gapOffset = tipClearance - EspMarkerFactory.DefaultMarkerGap;
                    actorTz = (billboardLetter ? midZActor : midZActor - letterH * 0.5f) + gapOffset;
                }
                else
                {
                    // Skinned: near visual top. Static: AABB mid. Then lift through the frame.
                    // Height slider (markerGap) shifts from the default center via gapOffset so
                    // DefaultMarkerGap keeps the existing mid placement for saved projects.
                    float gapOffset = tipClearance - EspMarkerFactory.DefaultMarkerGap;
                    float localLetterZ = skinnedAnchor
                        ? visualTop - letterH * 0.5f
                        : (minZ + maxZ) * 0.5f - letterH * 0.5f;
                    float localLetterX = skinnedAnchor ? boneX : cx;
                    float localLetterY = skinnedAnchor ? boneY : cy;
                    EspAttachFrame.TransformPoint(attachFrame, localLetterX, localLetterY, localLetterZ,
                        out actorTx, out actorTy, out actorTz);
                    actorTz += gapOffset;
                    // Billboard glyphs are centered on Z; lift the node so the pivot is the text center.
                    if (billboardLetter)
                        actorTz += letterH * 0.5f;
                }
            }
            else
            {
                // Arrow / icon tip above assembled top.
                actorTx = anchorX;
                actorTy = anchorY;
                actorTz = topZ + tipClearance;
            }

            actorTx += markerOffsetX;
            actorTy += markerOffsetY;
            actorTz += markerOffsetZ;

            // Billboard nodes keep the same rotation as static letters — FO76 ignores
            // extra Rx on NiBillboardNode (prior +90/-90 attempts left letters flat or stuck).
            var actorRot = EspAttachFrame.FromEulerDegrees(markerRotPitch, markerRotRoll, markerRotYaw);
            var actorPlacement = new EspAttachFrame.Xform
            {
                R0 = actorRot.R0, R1 = actorRot.R1, R2 = actorRot.R2,
                R3 = actorRot.R3, R4 = actorRot.R4, R5 = actorRot.R5,
                R6 = actorRot.R6, R7 = actorRot.R7, R8 = actorRot.R8,
                Tx = actorTx, Ty = actorTy, Tz = actorTz, Scale = 1f
            };

            if (!EspAttachFrame.TryInvert(attachFrame, out var invFrame))
                invFrame = EspAttachFrame.Xform.Identity;
            var nodeLocal = EspAttachFrame.Mul(invFrame, actorPlacement);
            nodeTx = nodeLocal.Tx;
            nodeTy = nodeLocal.Ty;
            nodeTz = nodeLocal.Tz;
            nodeRot = new[]
            {
                nodeLocal.R0, nodeLocal.R1, nodeLocal.R2,
                nodeLocal.R3, nodeLocal.R4, nodeLocal.R5,
                nodeLocal.R6, nodeLocal.R7, nodeLocal.R8
            };
            return true;
        }

        private static float EspAttachFrameTransformX(in EspAttachFrame.Xform f, float x, float y, float z)
        {
            EspAttachFrame.TransformPoint(f, x, y, z, out float ox, out _, out _);
            return ox;
        }

        private static float EspAttachFrameTransformY(in EspAttachFrame.Xform f, float x, float y, float z)
        {
            EspAttachFrame.TransformPoint(f, x, y, z, out _, out float oy, out _);
            return oy;
        }

        /// <summary>
        /// Build a NiNode with one child (PintSize Arrow style: 80 bytes).
        /// Optional row-major 3x3 rotation; identity when null.
        /// </summary>
        private static byte[] BuildMarkerNiNode(
            int nameIndex, float tx, float ty, float tz, float[]? rotation, int childIndex, int controller)
        {
            float[] rot = rotation is { Length: 9 }
                ? rotation
                : new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            using var ms = new MemoryStream(80);
            using var bw = new BinaryWriter(ms);
            bw.Write(nameIndex);
            bw.Write(0u); // extras
            bw.Write(controller);
            bw.Write(EspMarkerFactory.Fo76AvObjectFlags);
            bw.Write(tx);
            bw.Write(ty);
            bw.Write(tz);
            for (int i = 0; i < 9; i++)
                bw.Write(rot[i]);
            bw.Write(1f); // scale
            bw.Write(-1); // collision
            bw.Write(1u); // children
            bw.Write(childIndex);
            return ms.ToArray();
        }

        /// <summary>
        /// FO76 NiBillboardNode = NiNode + ushort BillboardMode.
        /// Mode 4 (RIGID_FACE_CENTER) is the default face-player mode.
        /// Size 82 for one child.
        /// </summary>
        private const ushort Fo76BillboardModeRigidFaceCenter = 4;

        private static byte[] BuildMarkerBillboardNode(
            int nameIndex, float tx, float ty, float tz, float[]? rotation, int childIndex, int controller,
            ushort billboardMode = Fo76BillboardModeRigidFaceCenter)
        {
            float[] rot = rotation is { Length: 9 }
                ? rotation
                : new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            using var ms = new MemoryStream(82);
            using var bw = new BinaryWriter(ms);
            bw.Write(nameIndex);
            bw.Write(0u); // extras
            bw.Write(controller);
            bw.Write(EspMarkerFactory.Fo76AvObjectFlags);
            bw.Write(tx);
            bw.Write(ty);
            bw.Write(tz);
            for (int i = 0; i < 9; i++)
                bw.Write(rot[i]);
            bw.Write(1f); // scale
            bw.Write(-1); // collision
            bw.Write(1u); // children
            bw.Write(childIndex);
            bw.Write(billboardMode);
            return ms.ToArray();
        }

        /// <summary>
        /// Attach a Z-axis spin to <paramref name="spinNodeIndex"/> (the identity
        /// <c>esp_spin</c> child under <c>esp_marker</c>). A negative time turns the other way.
        /// </summary>
        private static bool TryAttachMarkerSpin(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, int spinNodeIndex,
            float seconds = MarkerSpinSeconds)
        {
            if (spinNodeIndex < 0 || spinNodeIndex >= blocks.Count) return false;

            int ctrlType = IndexOfType(typeList, "NiTransformController");
            if (ctrlType < 0) { ctrlType = typeList.Count; typeList.Add("NiTransformController"); }
            int interpType = IndexOfType(typeList, "NiTransformInterpolator");
            if (interpType < 0) { interpType = typeList.Count; typeList.Add("NiTransformInterpolator"); }
            int dataType = IndexOfType(typeList, "NiTransformData");
            if (dataType < 0) { dataType = typeList.Count; typeList.Add("NiTransformData"); }

            float period = Math.Abs(seconds);
            float fullTurn = MathF.CopySign(MathF.PI * 2f, seconds);

            int ctrlIndex = blocks.Count;
            int interpIndex = ctrlIndex + 1;
            int dataIndex = ctrlIndex + 2;

            // NiTransformController (30): next i32, flags u16, freq/phase/start/stop f32, target i32, interpolator i32
            using (var cms = new MemoryStream(30))
            using (var cbw = new BinaryWriter(cms))
            {
                cbw.Write(-1);
                cbw.Write((ushort)0x48); // cycle + active
                cbw.Write(1f);
                cbw.Write(0f);
                cbw.Write(0f);
                cbw.Write(period);
                cbw.Write(spinNodeIndex);
                cbw.Write(interpIndex);
                blocks.Add(cms.ToArray());
            }
            rawList.Add((ushort)ctrlType);

            // NiTransformInterpolator (36): vanilla uses -FLT_MAX for unset
            // translation/rotation and scale=1 (deskfanoffice01 / flaregun).
            // +FLT_MAX is treated as a real value and teleports the node to infinity.
            var interp = new byte[36];
            for (int i = 0; i < 7; i++)
                BitConverter.TryWriteBytes(interp.AsSpan(i * 4, 4), -float.MaxValue);
            BitConverter.TryWriteBytes(interp.AsSpan(28, 4), 1f); // scale
            BitConverter.TryWriteBytes(interp.AsSpan(32, 4), dataIndex);
            blocks.Add(interp);
            rawList.Add((ushort)interpType);

            // NiTransformData: XYZ rotation, Z spins 0→2π over period
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(1u); // numRotationKeys (present)
            bw.Write(4u); // XYZ_ROTATION_KEY
            WriteQuadraticAxis(bw, period, 0f, 0f); // X
            WriteQuadraticAxis(bw, period, 0f, 0f); // Y
            WriteQuadraticAxis(bw, period, 0f, fullTurn); // Z
            bw.Write(0u); // translations
            bw.Write(0u); // scales
            blocks.Add(ms.ToArray());
            rawList.Add((ushort)dataType);

            // Patch esp_spin controller ref (offset 8 after name+extras).
            var node = blocks[spinNodeIndex];
            if (node.Length < 12) return false;
            BitConverter.TryWriteBytes(node.AsSpan(8, 4), ctrlIndex);
            return true;
        }

        private static void WriteQuadraticAxis(BinaryWriter bw, float period, float start, float end)
        {
            bw.Write(2u); // numKeys
            bw.Write(2u); // QUADRATIC_KEY
            bw.Write(0f); bw.Write(start); bw.Write(0f); bw.Write(0f);
            bw.Write(period); bw.Write(end); bw.Write(0f); bw.Write(0f);
        }

        /// <summary>
        /// World-space AABB of every original geometry shape (local AABB + translation).
        /// Skinned shapes often store a bind-pose sphere near the origin; expand those
        /// with the world positions of the skin's bone nodes so markers sit above the posed mesh.
        /// </summary>
        private static bool TryGetCombinedMeshBounds(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, uint bsVersion, int originalCount,
            out int meshIndex, out float cx, out float cy, out float minZ, out float maxZ, out float extent)
        {
            meshIndex = -1;
            cx = cy = 0f;
            minZ = float.MaxValue;
            maxZ = float.MinValue;
            extent = 64f;
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            bool any = false;
            float bestTop = float.MinValue;
            Dictionary<int, int>? parents = null;
            Dictionary<int, (float X, float Y, float Z)>? boneWorld = null;
            int limit = Math.Min(originalCount, blocks.Count);
            for (int i = 0; i < limit; i++)
            {
                int ti = rawList[i] & 0x7FFF;
                string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                if (!GeometryTypes.Contains(t)) continue;
                if (!TryGetShapeLocalAabb(blocks[i], bsVersion, out float lminX, out float lminY, out float lminZ,
                        out float lmaxX, out float lmaxY, out float lmaxZ))
                    continue;
                TryGetShapeTranslation(blocks[i], out float tx, out float ty, out float tz);
                float wminX = lminX + tx, wminY = lminY + ty, wminZ = lminZ + tz;
                float wmaxX = lmaxX + tx, wmaxY = lmaxY + ty, wmaxZ = lmaxZ + tz;

                if (TryGetShapeSkinRef(blocks[i], bsVersion, out int skinRef) &&
                    TryGetSkinBoneWorldAabb(blocks, rawList, typeList, skinRef,
                        ref parents, ref boneWorld,
                        out float bminX, out float bminY, out float bminZ,
                        out float bmaxX, out float bmaxY, out float bmaxZ))
                {
                    float localExtent = Math.Max(wmaxX - wminX, Math.Max(wmaxY - wminY, wmaxZ - wminZ));
                    // Bind-pose spheres on skinned vendors are often empty; prefer bone AABB then.
                    if (localExtent < 1f)
                    {
                        wminX = bminX; wminY = bminY; wminZ = bminZ;
                        wmaxX = bmaxX; wmaxY = bmaxY; wmaxZ = bmaxZ;
                    }
                    else
                    {
                        wminX = Math.Min(wminX, bminX); wminY = Math.Min(wminY, bminY); wminZ = Math.Min(wminZ, bminZ);
                        wmaxX = Math.Max(wmaxX, bmaxX); wmaxY = Math.Max(wmaxY, bmaxY); wmaxZ = Math.Max(wmaxZ, bmaxZ);
                    }
                }

                minX = Math.Min(minX, wminX); minY = Math.Min(minY, wminY); minZ = Math.Min(minZ, wminZ);
                maxX = Math.Max(maxX, wmaxX); maxY = Math.Max(maxY, wmaxY); maxZ = Math.Max(maxZ, wmaxZ);
                if (!any || wmaxZ > bestTop)
                {
                    bestTop = wmaxZ;
                    meshIndex = i;
                }
                any = true;
            }
            if (!any) return false;
            cx = (minX + maxX) * 0.5f;
            cy = (minY + maxY) * 0.5f;
            extent = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
            extent = Math.Max(extent, 16f);
            return true;
        }

        private static bool TryGetShapeSkinRef(byte[] shape, uint bsVersion, out int skinRef)
        {
            skinRef = -1;
            if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                return false;
            if (shaderOff < 4) return false;
            skinRef = BitConverter.ToInt32(shape, shaderOff - 4);
            return skinRef >= 0;
        }

        /// <summary>
        /// World position of the highest torso bone on any skinned shape.
        /// Always uses bones when a skin exists — bind-pose AABBs bury markers inside robots.
        /// </summary>
        private static bool TryGetHighestSkinBoneWorld(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, List<string> strings,
            uint bsVersion, int originalCount,
            out float x, out float y, out float z)
        {
            x = y = z = 0;
            Dictionary<int, int>? parents = null;
            Dictionary<int, (float X, float Y, float Z)>? boneWorld = null;
            bool any = false;
            float bestZ = float.MinValue;
            int bestRank = -1;
            int limit = Math.Min(originalCount, blocks.Count);
            for (int i = 0; i < limit; i++)
            {
                int ti = rawList[i] & 0x7FFF;
                string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                if (!GeometryTypes.Contains(t)) continue;
                if (!TryGetShapeSkinRef(blocks[i], bsVersion, out int skinRef))
                    continue;

                if (!TryGetSkinBoneWorldAabb(blocks, rawList, typeList, skinRef,
                        ref parents, ref boneWorld,
                        out float bminX, out float bminY, out _,
                        out float bmaxX, out float bmaxY, out float bmaxZ))
                    continue;

                float bx, by, bz;
                int rank;
                if (!TryGetHighestBoneInSkin(blocks, rawList, typeList, strings, skinRef,
                        parents!, boneWorld!,
                        out bx, out by, out bz, out rank))
                {
                    bx = (bminX + bmaxX) * 0.5f;
                    by = (bminY + bmaxY) * 0.5f;
                    bz = bmaxZ;
                    rank = 0;
                }

                if (!any || rank > bestRank || (rank == bestRank && bz > bestZ))
                {
                    bestRank = rank;
                    bestZ = bz;
                    x = bx; y = by; z = bz;
                    any = true;
                }
            }
            return any;
        }

        private static bool TryGetHighestBoneInSkin(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, List<string> strings,
            int skinRef,
            Dictionary<int, int> parents,
            Dictionary<int, (float X, float Y, float Z)> boneWorld,
            out float x, out float y, out float z, out int rank)
        {
            x = y = z = 0;
            rank = 0;
            if (skinRef < 0 || skinRef >= blocks.Count) return false;
            int sti = rawList[skinRef] & 0x7FFF;
            if (sti < 0 || sti >= typeList.Count) return false;
            if (!string.Equals(typeList[sti], "BSSkin::Instance", StringComparison.Ordinal))
                return false;
            byte[] inst = blocks[skinRef];
            if (inst.Length < 12) return false;
            uint numBones = BitConverter.ToUInt32(inst, 8);
            if (numBones == 0 || numBones > 512) return false;
            if (12L + numBones * 4L > inst.Length) return false;

            var bones = new List<(float X, float Y, float Z, int Rank)>();
            float sumX = 0, sumY = 0;
            float maxBoneZ = float.MinValue;
            for (int i = 0; i < (int)numBones; i++)
            {
                int bone = BitConverter.ToInt32(inst, 12 + i * 4);
                if (bone < 0 || bone >= blocks.Count) continue;
                if (!TryGetNodeWorldTranslation(blocks, rawList, typeList, parents, boneWorld, bone,
                        out float bx, out float by, out float bz))
                    continue;
                int r = TorsoBoneRank(strings, blocks[bone]);
                bones.Add((bx, by, bz, r));
                sumX += bx; sumY += by;
                if (bz > maxBoneZ) maxBoneZ = bz;
            }
            if (bones.Count == 0) return false;

            // Z is the absolute highest bone so the tip clears antennae / heads.
            // XY stays on the torso so hands do not drag the marker sideways.
            var torso = bones.Where(b => b.Rank > 0).ToList();
            if (torso.Count > 0)
            {
                var best = torso.OrderByDescending(b => b.Rank).ThenByDescending(b => b.Z).First();
                x = best.X; y = best.Y; z = maxBoneZ; rank = best.Rank;
                return true;
            }

            float cx = sumX / bones.Count;
            float cy = sumY / bones.Count;
            float xySpan = 0f;
            foreach (var b in bones)
            {
                float dx = b.X - cx, dy = b.Y - cy;
                xySpan = Math.Max(xySpan, MathF.Sqrt(dx * dx + dy * dy));
            }
            float radius = Math.Max(20f, xySpan * 0.35f);
            var central = bones
                .Where(b =>
                {
                    float dx = b.X - cx, dy = b.Y - cy;
                    return dx * dx + dy * dy <= radius * radius;
                })
                .ToList();
            var pick = (central.Count > 0 ? central : bones).OrderByDescending(b => b.Z).First();
            x = pick.X; y = pick.Y; z = maxBoneZ; rank = 0;
            return true;
        }

        /// <summary>Higher = better torso anchor for markers (chest/head over hands).</summary>
        private static int TorsoBoneRank(List<string> strings, byte[] nodeBlock)
        {
            if (nodeBlock == null || nodeBlock.Length < 4 || strings == null) return 0;
            int nameIdx = BitConverter.ToInt32(nodeBlock, 0);
            if (nameIdx < 0 || nameIdx >= strings.Count) return 0;
            string name = strings[nameIdx];
            if (string.IsNullOrEmpty(name)) return 0;
            if (name.Contains("Head", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Neck", StringComparison.OrdinalIgnoreCase))
                return 40;
            if (name.Contains("Chest", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Spine", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Torso", StringComparison.OrdinalIgnoreCase))
                return 30;
            if (name.Contains("Pelvis", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Hip", StringComparison.OrdinalIgnoreCase))
                return 10;
            return 0;
        }

        /// <summary>
        /// Highest world Z of skinned vertices after applying the NIF pose.
        /// Bind-pose vertex AABBs collapse near the feet on vendor bots.
        /// </summary>
        private static bool TryGetPosedSkinMaxZ(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList,
            uint bsVersion, int originalCount, out float maxZ)
        {
            return TryGetPosedSkinZRange(blocks, rawList, typeList, bsVersion, originalCount,
                out _, out maxZ);
        }

        private static bool TryGetPosedSkinZRange(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList,
            uint bsVersion, int originalCount, out float minZ, out float maxZ)
        {
            minZ = float.MaxValue;
            maxZ = float.MinValue;
            Dictionary<int, int>? parents = null;
            Dictionary<int, WorldXform>? boneWorld = null;
            bool any = false;
            int limit = Math.Min(originalCount, blocks.Count);
            for (int i = 0; i < limit; i++)
            {
                int ti = rawList[i] & 0x7FFF;
                string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                if (!GeometryTypes.Contains(t)) continue;
                if (!TryGetShapeSkinRef(blocks[i], bsVersion, out int skinRef))
                    continue;
                if (!TryGetPosedShapeZRange(blocks, rawList, typeList, blocks[i], skinRef, bsVersion,
                        ref parents, ref boneWorld, out float shapeMin, out float shapeMax))
                    continue;
                if (!any || shapeMax > maxZ) maxZ = shapeMax;
                if (!any || shapeMin < minZ) minZ = shapeMin;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Test hook: torso XY, highest joint Z, and posed skin top for a skinned mesh.
        /// </summary>
        internal static bool TryMeasureSkinnedArrowAnchor(
            byte[] nif, out float torsoX, out float torsoY, out float boneZ, out float posedTop)
        {
            torsoX = torsoY = boneZ = posedTop = 0;
            if (nif == null || nif.Length < 64) return false;
            if (!TryParse(nif, out uint bsVersion, out _, out var types, out var raw,
                    out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return false;
            var blocks = new List<byte[]>(sizes.Length);
            for (int i = 0; i < sizes.Length; i++)
            {
                var b = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], b, 0, sizes[i]);
                blocks.Add(b);
            }
            var typeList = types.ToList();
            var rawList = raw.ToList();
            if (!TryGetHighestSkinBoneWorld(blocks, rawList, typeList, strings.ToList(), bsVersion, blocks.Count,
                    out torsoX, out torsoY, out boneZ))
                return false;
            posedTop = boneZ;
            if (TryGetPosedSkinMaxZ(blocks, rawList, typeList, bsVersion, blocks.Count, out float skinMax))
                posedTop = Math.Max(posedTop, skinMax);
            return true;
        }

        /// <summary>Test/audit hook: combined world AABB of geometry in a NIF.</summary>
        internal static bool TryMeasureMeshBounds(
            byte[] nif, out float cx, out float cy, out float minZ, out float maxZ, out float extent)
        {
            cx = cy = minZ = maxZ = extent = 0;
            if (nif == null || nif.Length < 64) return false;
            if (!TryParse(nif, out uint bsVersion, out _, out var types, out var raw,
                    out var sizes, out var offsets, out _, out _, out _, out _, out _))
                return false;
            var blocks = new List<byte[]>(sizes.Length);
            for (int i = 0; i < sizes.Length; i++)
            {
                var b = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], b, 0, sizes[i]);
                blocks.Add(b);
            }
            return TryGetCombinedMeshBounds(
                blocks, raw.ToList(), types.ToList(), bsVersion, blocks.Count,
                out _, out cx, out cy, out minZ, out maxZ, out extent);
        }

        /// <summary>
        /// Test/audit hook: find the root <c>esp_marker</c> NiNode translation and whether it spins.
        /// </summary>
        internal static bool TryReadEspMarkerNode(
            byte[] nif, out float tx, out float ty, out float tz, out int markerNode, out bool hasSpin)
        {
            return TryReadEspMarkerNode(nif, out tx, out ty, out tz, out _, out markerNode, out hasSpin);
        }

        /// <summary>
        /// Test/audit hook: marker node translation + row-major 3x3 rotation.
        /// </summary>
        internal static bool TryReadEspMarkerNode(
            byte[] nif, out float tx, out float ty, out float tz, out float[] rotation,
            out int markerNode, out bool hasSpin)
        {
            tx = ty = tz = 0;
            rotation = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            markerNode = -1;
            hasSpin = false;
            if (nif == null || nif.Length < 64) return false;
            if (!TryParse(nif, out _, out _, out var types, out var raw,
                    out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return false;

            int nameIndex = -1;
            for (int i = 0; i < strings.Length; i++)
            {
                if (string.Equals(strings[i], "esp_marker", StringComparison.Ordinal))
                {
                    nameIndex = i;
                    break;
                }
            }
            if (nameIndex < 0) return false;

            var rootKids = ListNodeChildren(nif, 0);
            foreach (int child in rootKids)
            {
                if (child < 0 || child >= sizes.Length) continue;
                int ti = raw[child] & 0x7FFF;
                if (ti < 0 || ti >= types.Length) continue;
                string t = types[ti];
                if (t is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSMultiBoundNode" or "NiBillboardNode"))
                    continue;
                var block = new byte[sizes[child]];
                Buffer.BlockCopy(nif, offsets[child], block, 0, sizes[child]);
                if (block.Length < 64) continue;
                int blockName = BitConverter.ToInt32(block, 0);
                if (blockName != nameIndex) continue;
                markerNode = child;
                // FO76 NiAVObject: name@0, extra@4, controller@8, flags@12, translation@16, rotation@28.
                int controller = BitConverter.ToInt32(block, 8);
                hasSpin = controller >= 0;
                // Spin may live on an identity esp_spin child (keeps placement on esp_marker).
                if (!hasSpin)
                {
                    var kids = ListNodeChildren(nif, child);
                    if (kids.Count == 1)
                    {
                        int spin = kids[0];
                        if (spin >= 0 && spin < sizes.Length)
                        {
                            int sti = raw[spin] & 0x7FFF;
                            if (sti >= 0 && sti < types.Length && types[sti] is "NiNode")
                            {
                                var spinBlk = new byte[sizes[spin]];
                                Buffer.BlockCopy(nif, offsets[spin], spinBlk, 0, sizes[spin]);
                                if (spinBlk.Length >= 12)
                                {
                                    int spinName = BitConverter.ToInt32(spinBlk, 0);
                                    if (spinName >= 0 && spinName < strings.Length
                                        && string.Equals(strings[spinName], "esp_spin", StringComparison.Ordinal)
                                        && BitConverter.ToInt32(spinBlk, 8) >= 0)
                                        hasSpin = true;
                                }
                            }
                        }
                    }
                }
                tx = BitConverter.ToSingle(block, 16);
                ty = BitConverter.ToSingle(block, 20);
                tz = BitConverter.ToSingle(block, 24);
                for (int i = 0; i < 9; i++)
                    rotation[i] = BitConverter.ToSingle(block, 28 + i * 4);
                return true;
            }
            return false;
        }

        /// <summary>Count geometry blocks whose name starts with <paramref name="prefix"/> (e.g. esp_rim).</summary>
        internal static int CountNamedGeometry(byte[] nif, string prefix)
        {
            if (nif == null || nif.Length < 64 || string.IsNullOrEmpty(prefix)) return 0;
            if (!TryParse(nif, out _, out _, out var types, out var raw,
                    out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return 0;
            int count = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                int ti = raw[i] & 0x7FFF;
                if (ti < 0 || ti >= types.Length) continue;
                if (!GeometryTypes.Contains(types[ti])) continue;
                if (sizes[i] < 4) continue;
                int nameIdx = BitConverter.ToInt32(nif, offsets[i]);
                if (nameIdx < 0 || nameIdx >= strings.Length) continue;
                if (strings[nameIdx].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }

        private static bool TryGetPosedShapeMaxZ(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList,
            byte[] shape, int skinRef, uint bsVersion,
            ref Dictionary<int, int>? parents,
            ref Dictionary<int, WorldXform>? boneWorld,
            out float maxZ)
        {
            return TryGetPosedShapeZRange(blocks, rawList, typeList, shape, skinRef, bsVersion,
                ref parents, ref boneWorld, out _, out maxZ);
        }

        private static bool TryGetPosedShapeZRange(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList,
            byte[] shape, int skinRef, uint bsVersion,
            ref Dictionary<int, int>? parents,
            ref Dictionary<int, WorldXform>? boneWorld,
            out float minZ, out float maxZ)
        {
            minZ = float.MaxValue;
            maxZ = float.MinValue;
            if (skinRef < 0 || skinRef >= blocks.Count) return false;
            int sti = rawList[skinRef] & 0x7FFF;
            if (sti < 0 || sti >= typeList.Count) return false;
            if (!string.Equals(typeList[sti], "BSSkin::Instance", StringComparison.Ordinal))
                return false;

            byte[] inst = blocks[skinRef];
            if (inst.Length < 12) return false;
            int boneDataRef = BitConverter.ToInt32(inst, 4);
            uint numBones = BitConverter.ToUInt32(inst, 8);
            if (numBones == 0 || numBones > 512) return false;
            if (12L + numBones * 4L > inst.Length) return false;
            if (boneDataRef < 0 || boneDataRef >= blocks.Count) return false;
            int bti = rawList[boneDataRef] & 0x7FFF;
            if (bti < 0 || bti >= typeList.Count) return false;
            if (!string.Equals(typeList[bti], "BSSkin::BoneData", StringComparison.Ordinal))
                return false;

            byte[] boneData = blocks[boneDataRef];
            // numBones(u32) + 68 bytes per bone (bound 16 + NiTransform 52).
            if (boneData.Length < 4 + (int)numBones * 68) return false;
            uint declared = BitConverter.ToUInt32(boneData, 0);
            if (declared != numBones) return false;

            if (!TryReadShapeVertexLayout(shape, bsVersion,
                    out ulong desc, out int stride, out bool fullPrec,
                    out int vertDataStart, out ushort vertexCount, out _))
                return false;
            if (vertexCount == 0) return false;

            int skinOff = (int)(((desc >> 28) & 0xF) * 4);
            ulong flags = desc >> 44;
            bool hasSkin = (flags & 0x40) != 0 && skinOff + 12 <= stride;
            if (!hasSkin) return false;

            parents ??= BuildNodeParentMap(blocks, rawList, typeList);
            boneWorld ??= new Dictionary<int, WorldXform>();

            var skinMatsA = new WorldXform[numBones];
            var skinMatsB = new WorldXform[numBones];
            float boneMaxZ = float.MinValue;
            bool anyBone = false;
            for (int i = 0; i < (int)numBones; i++)
            {
                int bone = BitConverter.ToInt32(inst, 12 + i * 4);
                if (bone < 0 || bone >= blocks.Count) return false;
                if (!TryGetNodeWorldXform(blocks, rawList, typeList, parents, boneWorld, bone,
                        out WorldXform world))
                    return false;
                if (!TryReadBoneDataBind(boneData, i, out WorldXform bind))
                    return false;
                if (!TryInvertXform(bind, out WorldXform invBind))
                    return false;
                skinMatsA[i] = MulXform(world, invBind); // boneWorld * inverse(bind)
                skinMatsB[i] = MulXform(world, bind);    // boneWorld * bind (alt convention)
                if (!anyBone || world.Tz > boneMaxZ)
                {
                    boneMaxZ = world.Tz;
                    anyBone = true;
                }
            }

            if (!TryGetShapeTransform(shape, out float stx, out float sty, out float stz,
                    out float[] sRot, out float sScale))
            {
                stx = sty = stz = 0;
                sRot = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
                sScale = 1f;
            }
            var shapeXform = new WorldXform
            {
                R0 = sRot[0], R1 = sRot[1], R2 = sRot[2],
                R3 = sRot[3], R4 = sRot[4], R5 = sRot[5],
                R6 = sRot[6], R7 = sRot[7], R8 = sRot[8],
                Tx = stx, Ty = sty, Tz = stz, Scale = sScale
            };

            float maxA = float.MinValue, maxB = float.MinValue;
            float minA = float.MaxValue, minB = float.MaxValue;
            float bindMax = float.MinValue;
            for (int v = 0; v < vertexCount; v++)
            {
                int o = vertDataStart + v * stride;
                float px, py, pz;
                if (fullPrec)
                {
                    if (o + 12 > shape.Length) return false;
                    px = BitConverter.ToSingle(shape, o);
                    py = BitConverter.ToSingle(shape, o + 4);
                    pz = BitConverter.ToSingle(shape, o + 8);
                }
                else
                {
                    if (o + 6 > shape.Length) return false;
                    px = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o));
                    py = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o + 2));
                    pz = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o + 4));
                }
                if (pz > bindMax) bindMax = pz;

                int so = o + skinOff;
                if (so + 12 > shape.Length) return false;
                float w0 = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, so));
                float w1 = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, so + 2));
                float w2 = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, so + 4));
                float w3 = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, so + 6));
                int j0 = shape[so + 8], j1 = shape[so + 9], j2 = shape[so + 10], j3 = shape[so + 11];

                SkinPoint(skinMatsA, numBones, px, py, pz, w0, w1, w2, w3, j0, j1, j2, j3,
                    out float ax, out float ay, out float az);
                SkinPoint(skinMatsB, numBones, px, py, pz, w0, w1, w2, w3, j0, j1, j2, j3,
                    out float bx, out float by, out float bz);
                TransformPoint(shapeXform, ax, ay, az, out _, out _, out float sza);
                TransformPoint(shapeXform, bx, by, bz, out _, out _, out float szb);

                if (sza > maxA) maxA = sza;
                if (szb > maxB) maxB = szb;
                if (sza < minA) minA = sza;
                if (szb < minB) minB = szb;
            }

            // Prefer the convention that lifts the shell up to the skeleton.
            float liftA = maxA - Math.Max(bindMax, 0f);
            float liftB = maxB - Math.Max(bindMax, 0f);
            bool preferA = liftA >= liftB;
            float pick = preferA ? maxA : maxB;
            float pickMin = preferA ? minA : minB;
            if (!float.IsFinite(pick) || !float.IsFinite(pickMin)) return false;
            // Must clear the collapsed bind AABB and sit near/above the joint cloud.
            if (pick < bindMax + 8f && anyBone && pick + 4f < boneMaxZ)
                return false;
            maxZ = pick;
            minZ = pickMin;
            return true;
        }

        private static void SkinPoint(WorldXform[] mats, uint numBones,
            float px, float py, float pz,
            float w0, float w1, float w2, float w3, int j0, int j1, int j2, int j3,
            out float x, out float y, out float z)
        {
            x = y = z = 0;
            AccumulateSkin(mats, numBones, px, py, pz, w0, j0, ref x, ref y, ref z);
            AccumulateSkin(mats, numBones, px, py, pz, w1, j1, ref x, ref y, ref z);
            AccumulateSkin(mats, numBones, px, py, pz, w2, j2, ref x, ref y, ref z);
            AccumulateSkin(mats, numBones, px, py, pz, w3, j3, ref x, ref y, ref z);
        }

        private static void AccumulateSkin(WorldXform[] mats, uint numBones,
            float px, float py, float pz, float w, int joint,
            ref float x, ref float y, ref float z)
        {
            if (w <= 0f || joint < 0 || joint >= (int)numBones) return;
            TransformPoint(mats[joint], px, py, pz, out float sx, out float sy, out float sz);
            x += sx * w;
            y += sy * w;
            z += sz * w;
        }

        private struct WorldXform
        {
            public float R0, R1, R2, R3, R4, R5, R6, R7, R8;
            public float Tx, Ty, Tz;
            public float Scale;
        }

        private static bool TryReadBoneDataBind(byte[] boneData, int boneIndex, out WorldXform bind)
        {
            bind = default;
            int off = 4 + boneIndex * 68 + 16; // skip numBones + bound
            if (off + 52 > boneData.Length) return false;
            bind.R0 = BitConverter.ToSingle(boneData, off);
            bind.R1 = BitConverter.ToSingle(boneData, off + 4);
            bind.R2 = BitConverter.ToSingle(boneData, off + 8);
            bind.R3 = BitConverter.ToSingle(boneData, off + 12);
            bind.R4 = BitConverter.ToSingle(boneData, off + 16);
            bind.R5 = BitConverter.ToSingle(boneData, off + 20);
            bind.R6 = BitConverter.ToSingle(boneData, off + 24);
            bind.R7 = BitConverter.ToSingle(boneData, off + 28);
            bind.R8 = BitConverter.ToSingle(boneData, off + 32);
            bind.Tx = BitConverter.ToSingle(boneData, off + 36);
            bind.Ty = BitConverter.ToSingle(boneData, off + 40);
            bind.Tz = BitConverter.ToSingle(boneData, off + 44);
            bind.Scale = BitConverter.ToSingle(boneData, off + 48);
            if (!float.IsFinite(bind.Scale) || Math.Abs(bind.Scale) < 1e-8f)
                bind.Scale = 1f;
            return true;
        }

        private static void TransformPoint(in WorldXform m, float x, float y, float z,
            out float ox, out float oy, out float oz)
        {
            float sx = x * m.Scale, sy = y * m.Scale, sz = z * m.Scale;
            ox = m.R0 * sx + m.R1 * sy + m.R2 * sz + m.Tx;
            oy = m.R3 * sx + m.R4 * sy + m.R5 * sz + m.Ty;
            oz = m.R6 * sx + m.R7 * sy + m.R8 * sz + m.Tz;
        }

        private static WorldXform MulXform(in WorldXform a, in WorldXform b)
        {
            // Apply b first, then a: out = a * b
            float s = a.Scale * b.Scale;
            float r0 = a.R0 * b.R0 + a.R1 * b.R3 + a.R2 * b.R6;
            float r1 = a.R0 * b.R1 + a.R1 * b.R4 + a.R2 * b.R7;
            float r2 = a.R0 * b.R2 + a.R1 * b.R5 + a.R2 * b.R8;
            float r3 = a.R3 * b.R0 + a.R4 * b.R3 + a.R5 * b.R6;
            float r4 = a.R3 * b.R1 + a.R4 * b.R4 + a.R5 * b.R7;
            float r5 = a.R3 * b.R2 + a.R4 * b.R5 + a.R5 * b.R8;
            float r6 = a.R6 * b.R0 + a.R7 * b.R3 + a.R8 * b.R6;
            float r7 = a.R6 * b.R1 + a.R7 * b.R4 + a.R8 * b.R7;
            float r8 = a.R6 * b.R2 + a.R7 * b.R5 + a.R8 * b.R8;
            TransformPoint(a, b.Tx, b.Ty, b.Tz, out float tx, out float ty, out float tz);
            return new WorldXform
            {
                R0 = r0, R1 = r1, R2 = r2, R3 = r3, R4 = r4, R5 = r5, R6 = r6, R7 = r7, R8 = r8,
                Tx = tx, Ty = ty, Tz = tz, Scale = s
            };
        }

        private static bool TryInvertXform(in WorldXform m, out WorldXform inv)
        {
            inv = default;
            if (!float.IsFinite(m.Scale) || Math.Abs(m.Scale) < 1e-8f) return false;
            float sInv = 1f / m.Scale;
            // Assume rotation is orthonormal (Bethesda bone/node mats).
            inv.R0 = m.R0; inv.R1 = m.R3; inv.R2 = m.R6;
            inv.R3 = m.R1; inv.R4 = m.R4; inv.R5 = m.R7;
            inv.R6 = m.R2; inv.R7 = m.R5; inv.R8 = m.R8;
            inv.Scale = sInv;
            // p = R^T * (out - T) / s  → translation of inverse applied to 0
            float nx = -m.Tx, ny = -m.Ty, nz = -m.Tz;
            inv.Tx = (inv.R0 * nx + inv.R1 * ny + inv.R2 * nz) * sInv;
            inv.Ty = (inv.R3 * nx + inv.R4 * ny + inv.R5 * nz) * sInv;
            inv.Tz = (inv.R6 * nx + inv.R7 * ny + inv.R8 * nz) * sInv;
            return true;
        }

        private static bool TryGetNodeWorldXform(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList,
            Dictionary<int, int> parents,
            Dictionary<int, WorldXform> cache,
            int index,
            out WorldXform world)
        {
            world = default;
            if (cache.TryGetValue(index, out world))
                return true;
            if (index < 0 || index >= blocks.Count) return false;
            int ti = rawList[index] & 0x7FFF;
            string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
            if (t is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSOrderedNode" or "BSMultiBoundNode"
                or "NiBillboardNode" or "NiSwitchNode" or "BSValueNode"))
                return false;

            var chain = new List<int>();
            int walk = index;
            var seen = new HashSet<int>();
            while (true)
            {
                if (!seen.Add(walk)) break;
                chain.Add(walk);
                if (!parents.TryGetValue(walk, out walk) || walk < 0) break;
            }
            chain.Reverse();

            world = new WorldXform { R0 = 1, R4 = 1, R8 = 1, Scale = 1f };
            foreach (int node in chain)
            {
                if (!TryGetShapeTransform(blocks[node], out float nx, out float ny, out float nz,
                        out float[] nRot, out float nScale))
                    return false;
                var local = new WorldXform
                {
                    R0 = nRot[0], R1 = nRot[1], R2 = nRot[2],
                    R3 = nRot[3], R4 = nRot[4], R5 = nRot[5],
                    R6 = nRot[6], R7 = nRot[7], R8 = nRot[8],
                    Tx = nx, Ty = ny, Tz = nz, Scale = nScale
                };
                world = MulXform(world, local);
                cache[node] = world;
            }
            return true;
        }

        /// <summary>
        /// World AABB of bone NiNodes referenced by a BSSkin::Instance.
        /// </summary>
        private static bool TryGetSkinBoneWorldAabb(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList, int skinRef,
            ref Dictionary<int, int>? parents,
            ref Dictionary<int, (float X, float Y, float Z)>? boneWorld,
            out float minX, out float minY, out float minZ,
            out float maxX, out float maxY, out float maxZ)
        {
            minX = minY = minZ = 0;
            maxX = maxY = maxZ = 0;
            if (skinRef < 0 || skinRef >= blocks.Count) return false;
            int sti = rawList[skinRef] & 0x7FFF;
            if (sti < 0 || sti >= typeList.Count) return false;
            if (!string.Equals(typeList[sti], "BSSkin::Instance", StringComparison.Ordinal))
                return false;

            byte[] inst = blocks[skinRef];
            // skeleton(i32) + boneData(i32) + numBones(u32) + bone refs
            if (inst.Length < 12) return false;
            uint numBones = BitConverter.ToUInt32(inst, 8);
            if (numBones == 0 || numBones > 512) return false;
            if (12L + numBones * 4L > inst.Length) return false;

            parents ??= BuildNodeParentMap(blocks, rawList, typeList);
            boneWorld ??= new Dictionary<int, (float X, float Y, float Z)>();

            bool any = false;
            for (int i = 0; i < (int)numBones; i++)
            {
                int bone = BitConverter.ToInt32(inst, 12 + i * 4);
                if (bone < 0 || bone >= blocks.Count) continue;
                if (!TryGetNodeWorldTranslation(blocks, rawList, typeList, parents, boneWorld, bone,
                        out float bx, out float by, out float bz))
                    continue;
                if (!any)
                {
                    minX = maxX = bx; minY = maxY = by; minZ = maxZ = bz;
                    any = true;
                }
                else
                {
                    minX = Math.Min(minX, bx); minY = Math.Min(minY, by); minZ = Math.Min(minZ, bz);
                    maxX = Math.Max(maxX, bx); maxY = Math.Max(maxY, by); maxZ = Math.Max(maxZ, bz);
                }
            }
            return any;
        }

        private static Dictionary<int, int> BuildNodeParentMap(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList)
        {
            var parents = new Dictionary<int, int>();
            for (int i = 0; i < blocks.Count; i++)
            {
                int ti = rawList[i] & 0x7FFF;
                string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
                if (t is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSOrderedNode" or "BSMultiBoundNode"
                    or "NiBillboardNode" or "NiSwitchNode" or "BSValueNode"))
                    continue;
                if (!TryGetNodeChildren(blocks[i], out int childrenStart, out uint childCount))
                    continue;
                for (int c = 0; c < childCount; c++)
                {
                    int child = BitConverter.ToInt32(blocks[i], childrenStart + c * 4);
                    if (child >= 0 && child < blocks.Count && !parents.ContainsKey(child))
                        parents[child] = i;
                }
            }
            return parents;
        }

        private static bool TryGetNodeWorldTranslation(
            List<byte[]> blocks, List<ushort> rawList, List<string> typeList,
            Dictionary<int, int> parents,
            Dictionary<int, (float X, float Y, float Z)> cache,
            int index,
            out float x, out float y, out float z)
        {
            x = y = z = 0;
            if (cache.TryGetValue(index, out var hit))
            {
                x = hit.X; y = hit.Y; z = hit.Z;
                return true;
            }
            if (index < 0 || index >= blocks.Count) return false;
            int ti = rawList[index] & 0x7FFF;
            string t = ti >= 0 && ti < typeList.Count ? typeList[ti] : "";
            if (t is not ("NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSOrderedNode" or "BSMultiBoundNode"
                or "NiBillboardNode" or "NiSwitchNode" or "BSValueNode"))
                return false;

            // Walk ancestors root→leaf, then multiply local transforms into world space.
            var chain = new List<int>();
            int walk = index;
            var seen = new HashSet<int>();
            while (true)
            {
                if (!seen.Add(walk)) break;
                chain.Add(walk);
                if (!parents.TryGetValue(walk, out walk) || walk < 0) break;
            }
            chain.Reverse();

            float wx = 0, wy = 0, wz = 0;
            float r0 = 1, r1 = 0, r2 = 0, r3 = 0, r4 = 1, r5 = 0, r6 = 0, r7 = 0, r8 = 1;
            float wScale = 1f;
            foreach (int node in chain)
            {
                if (!TryGetShapeTransform(blocks[node], out float nx, out float ny, out float nz,
                        out float[] nRot, out float nScale))
                    return false;
                float tx = (r0 * nx + r1 * ny + r2 * nz) * wScale + wx;
                float ty = (r3 * nx + r4 * ny + r5 * nz) * wScale + wy;
                float tz = (r6 * nx + r7 * ny + r8 * nz) * wScale + wz;
                float nr0 = r0 * nRot[0] + r1 * nRot[3] + r2 * nRot[6];
                float nr1 = r0 * nRot[1] + r1 * nRot[4] + r2 * nRot[7];
                float nr2 = r0 * nRot[2] + r1 * nRot[5] + r2 * nRot[8];
                float nr3 = r3 * nRot[0] + r4 * nRot[3] + r5 * nRot[6];
                float nr4 = r3 * nRot[1] + r4 * nRot[4] + r5 * nRot[7];
                float nr5 = r3 * nRot[2] + r4 * nRot[5] + r5 * nRot[8];
                float nr6 = r6 * nRot[0] + r7 * nRot[3] + r8 * nRot[6];
                float nr7 = r6 * nRot[1] + r7 * nRot[4] + r8 * nRot[7];
                float nr8 = r6 * nRot[2] + r7 * nRot[5] + r8 * nRot[8];
                r0 = nr0; r1 = nr1; r2 = nr2; r3 = nr3; r4 = nr4; r5 = nr5; r6 = nr6; r7 = nr7; r8 = nr8;
                wx = tx; wy = ty; wz = tz;
                wScale *= nScale;
                cache[node] = (wx, wy, wz);
            }
            x = wx; y = wy; z = wz;
            return true;
        }

        private static bool TryGetShapeLocalAabb(
            byte[] shape, uint bsVersion,
            out float minX, out float minY, out float minZ,
            out float maxX, out float maxY, out float maxZ)
        {
            minX = minY = minZ = 0;
            maxX = maxY = maxZ = 0;
            if (!TryGetShapeBound(shape, out float cx, out float cy, out float cz, out float radius))
                return false;
            float r = Math.Abs(radius);
            minX = cx - r; minY = cy - r; minZ = cz - r;
            maxX = cx + r; maxY = cy + r; maxZ = cz + r;
            if (bsVersion < 155) return true;
            if (!TrySkipObjectNetPrefixToController(shape, out int controllerOffset))
                return true;
            int p = controllerOffset + 4 + 4 + 12 + 36 + 4 + 4 + 16;
            if (p + 24 > shape.Length) return true;
            float ax = BitConverter.ToSingle(shape, p);
            float ay = BitConverter.ToSingle(shape, p + 4);
            float az = BitConverter.ToSingle(shape, p + 8);
            float bx = BitConverter.ToSingle(shape, p + 12);
            float by = BitConverter.ToSingle(shape, p + 16);
            float bz = BitConverter.ToSingle(shape, p + 20);
            if (bz > az && bz - az < r * 8f + 1f && bx >= ax && by >= ay)
            {
                minX = ax; minY = ay; minZ = az;
                maxX = bx; maxY = by; maxZ = bz;
            }
            return true;
        }

        /// <summary>
        /// Read full-precision or half-float position triangles from a BSTriShape.
        /// Unreadable shapes are skipped by the caller.
        /// </summary>
        private static bool TryReadShapeTriangles(
            byte[] shape, uint bsVersion, out float[] positions, out uint[] indices)
        {
            positions = Array.Empty<float>();
            indices = Array.Empty<uint>();
            if (!TryGetShaderRefOffset(shape, bsVersion, out int shaderOff))
                return false;
            int p = shaderOff + 4 + 4;
            if (p + 8 + 4 + 2 + 4 > shape.Length) return false;
            ulong desc = BitConverter.ToUInt64(shape, p);
            int stride = (int)((desc & 0xF) * 4);
            bool fullPrec = ((desc >> 54) & 1) != 0;
            if (stride < 6) return false;
            p += 8;
            uint triCount = BitConverter.ToUInt32(shape, p); p += 4;
            ushort vertexCount = BitConverter.ToUInt16(shape, p); p += 2;
            uint dataSize = BitConverter.ToUInt32(shape, p); p += 4;
            if (vertexCount == 0 || triCount == 0) return false;
            long need = (long)vertexCount * stride + (long)triCount * 6;
            if (need > dataSize || p + need > shape.Length) return false;

            positions = new float[vertexCount * 3];
            for (int v = 0; v < vertexCount; v++)
            {
                int o = p + v * stride;
                if (fullPrec)
                {
                    if (o + 12 > shape.Length) return false;
                    positions[v * 3] = BitConverter.ToSingle(shape, o);
                    positions[v * 3 + 1] = BitConverter.ToSingle(shape, o + 4);
                    positions[v * 3 + 2] = BitConverter.ToSingle(shape, o + 8);
                }
                else
                {
                    if (o + 6 > shape.Length) return false;
                    positions[v * 3] = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o));
                    positions[v * 3 + 1] = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o + 2));
                    positions[v * 3 + 2] = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o + 4));
                }
            }

            indices = new uint[triCount * 3];
            int idxStart = p + vertexCount * stride;
            for (int t = 0; t < triCount; t++)
            {
                indices[t * 3] = BitConverter.ToUInt16(shape, idxStart + t * 6);
                indices[t * 3 + 1] = BitConverter.ToUInt16(shape, idxStart + t * 6 + 2);
                indices[t * 3 + 2] = BitConverter.ToUInt16(shape, idxStart + t * 6 + 4);
            }
            return true;
        }

        private static bool TryExtendNodeChildren(byte[] nodeBlock, int newChildIndex, out byte[] extended)
        {
            extended = nodeBlock;
            if (!TryGetNodeChildren(nodeBlock, out int childrenStart, out uint childCount))
                return false;

            int p = childrenStart - 4; // child-count field
            int afterChildren = childrenStart + (int)childCount * 4;
            int trailing = nodeBlock.Length - afterChildren;
            if (trailing < 0) return false;

            using var ms = new MemoryStream(nodeBlock.Length + 4);
            using var bw = new BinaryWriter(ms);
            bw.Write(nodeBlock, 0, p);
            bw.Write(childCount + 1);
            for (int i = 0; i < childCount; i++)
                bw.Write(BitConverter.ToInt32(nodeBlock, childrenStart + i * 4));
            bw.Write(newChildIndex);
            if (trailing > 0)
                bw.Write(nodeBlock, afterChildren, trailing);
            extended = ms.ToArray();
            return true;
        }

        /// <summary>
        /// FO76 only updates NiBillboardNode / controllers when the root BSXFlags has
        /// the Animated bit (0x1). Vanilla billboard meshes set it; bobbleheads (0xC2) do not.
        /// Patches an existing BSXFlags or appends one to the root extra-data list.
        /// </summary>
        private static bool TryEnsureRootAnimatedFlag(
            List<byte[]> blocks, List<ushort> rawTypeIndex, List<string> typeList, List<string> strings)
        {
            const uint Animated = 0x1;
            if (blocks.Count == 0) return false;
            byte[] root = blocks[0];
            if (root.Length < 8) return false;
            uint extraCount = BitConverter.ToUInt32(root, 4);
            if (extraCount > 10000 || 8 + extraCount * 4 > root.Length) return false;

            for (int i = 0; i < extraCount; i++)
            {
                int extra = BitConverter.ToInt32(root, 8 + i * 4);
                if (extra < 0 || extra >= blocks.Count) continue;
                int ti = rawTypeIndex[extra] & 0x7FFF;
                if (ti < 0 || ti >= typeList.Count || typeList[ti] != "BSXFlags") continue;
                byte[] bsx = blocks[extra];
                if (bsx.Length < 8) return false;
                uint flags = BitConverter.ToUInt32(bsx, 4);
                if ((flags & Animated) == 0)
                {
                    var patched = (byte[])bsx.Clone();
                    BitConverter.TryWriteBytes(patched.AsSpan(4, 4), flags | Animated);
                    blocks[extra] = patched;
                }
                return true;
            }

            int bsxType = IndexOfType(typeList, "BSXFlags");
            if (bsxType < 0)
            {
                bsxType = typeList.Count;
                typeList.Add("BSXFlags");
            }
            int nameIndex = IndexOfString(strings, "BSX");
            if (nameIndex < 0)
            {
                nameIndex = strings.Count;
                strings.Add("BSX");
            }
            int bsxIndex = blocks.Count;
            var block = new byte[8];
            BitConverter.TryWriteBytes(block.AsSpan(0, 4), nameIndex);
            BitConverter.TryWriteBytes(block.AsSpan(4, 4), Animated);

            int afterExtras = 8 + (int)extraCount * 4;
            using var ms = new MemoryStream(root.Length + 4);
            using var bw = new BinaryWriter(ms);
            bw.Write(root, 0, 4);
            bw.Write(extraCount + 1);
            bw.Write(root, 8, (int)extraCount * 4);
            bw.Write(bsxIndex);
            bw.Write(root, afterExtras, root.Length - afterExtras);
            blocks[0] = ms.ToArray();
            blocks.Add(block);
            rawTypeIndex.Add((ushort)bsxType);
            return true;
        }

        private static byte[] RebuildNif(
            byte[] headerPrefix,
            string[] types,
            ushort[] rawTypeIndex,
            List<byte[]> blocks,
            List<string> strings,
            uint[] groups,
            byte[] footer)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(headerPrefix);
            bw.Write((ushort)types.Length);
            foreach (var t in types) WriteSizedString(bw, t);
            foreach (ushort ti in rawTypeIndex) bw.Write(ti);
            foreach (var b in blocks) bw.Write((uint)b.Length);

            bw.Write((uint)strings.Count);
            int maxLen = strings.Count == 0 ? 0 : strings.Max(s => Encoding.Latin1.GetByteCount(s ?? ""));
            bw.Write((uint)maxLen);
            foreach (var s in strings) WriteSizedString(bw, s ?? "");

            bw.Write((uint)groups.Length);
            foreach (uint g in groups) bw.Write(g);

            foreach (var b in blocks) bw.Write(b);
            if (footer is { Length: > 0 })
                bw.Write(footer);
            return ms.ToArray();
        }

        internal static bool TryParse(
            byte[] file,
            out uint bsVersion,
            out int blockCount,
            out string[] types,
            out ushort[] rawTypeIndex,
            out int[] blockSizes,
            out int[] blockOffset,
            out string[] strings,
            out uint[] groups,
            out byte[] headerPrefix,
            out int blocksStart,
            out byte[] footer)
        {
            bsVersion = 0;
            blockCount = 0;
            types = Array.Empty<string>();
            rawTypeIndex = Array.Empty<ushort>();
            blockSizes = Array.Empty<int>();
            blockOffset = Array.Empty<int>();
            strings = Array.Empty<string>();
            groups = Array.Empty<uint>();
            headerPrefix = Array.Empty<byte>();
            blocksStart = 0;
            footer = Array.Empty<byte>();
            if (file == null || file.Length < 64) return false;

            try
            {
                int pos = 0;
                while (pos < file.Length && file[pos] != 10) pos++;
                if (pos < file.Length) pos++;

                uint ReadU32() { uint v = BitConverter.ToUInt32(file, pos); pos += 4; return v; }
                ushort ReadU16() { ushort v = (ushort)(file[pos] | (file[pos + 1] << 8)); pos += 2; return v; }
                byte ReadU8() => file[pos++];
                string ReadSized()
                {
                    int len = (int)ReadU32();
                    if (len < 0 || pos + len > file.Length) throw new InvalidDataException("bad string");
                    string s = Encoding.Latin1.GetString(file, pos, len).TrimEnd('\0');
                    pos += len;
                    return s;
                }
                void ReadExport()
                {
                    int len = ReadU8();
                    pos += len;
                }

                string header = Encoding.ASCII.GetString(file, 0, Math.Min(pos, file.Length));
                if (!header.StartsWith("Gamebryo File Format", StringComparison.Ordinal)) return false;

                ReadU32();
                if (ReadU8() != 1) return false;
                ReadU32();
                blockCount = (int)ReadU32();
                bsVersion = ReadU32();
                if (blockCount <= 0 || blockCount > 200000) return false;

                ReadExport();
                if (bsVersion > 130) ReadU32();
                if (bsVersion < 131) ReadExport();
                ReadExport();
                if (bsVersion >= 103) ReadExport();

                headerPrefix = new byte[pos];
                Buffer.BlockCopy(file, 0, headerPrefix, 0, pos);
                PatchBlockCount(headerPrefix, blockCount);

                ushort typeCount = ReadU16();
                types = new string[typeCount];
                for (int i = 0; i < typeCount; i++) types[i] = ReadSized();

                rawTypeIndex = new ushort[blockCount];
                for (int i = 0; i < blockCount; i++)
                    rawTypeIndex[i] = ReadU16();

                blockSizes = new int[blockCount];
                for (int i = 0; i < blockCount; i++) blockSizes[i] = (int)ReadU32();

                uint stringCount = ReadU32();
                ReadU32();
                strings = new string[stringCount];
                for (int i = 0; i < stringCount; i++) strings[i] = ReadSized();

                uint groupCount = ReadU32();
                groups = new uint[groupCount];
                for (int i = 0; i < groupCount; i++)
                    groups[i] = ReadU32();

                blocksStart = pos;
                blockOffset = new int[blockCount];
                int cursor = pos;
                for (int i = 0; i < blockCount; i++)
                {
                    blockOffset[i] = cursor;
                    cursor += blockSizes[i];
                }
                if (cursor > file.Length)
                {
                    if (!TryFixShaderSizes(file, pos, types, rawTypeIndex, strings, blockSizes, blockOffset))
                        return false;
                    cursor = blockOffset[blockCount - 1] + blockSizes[blockCount - 1];
                }

                // Everything after the last block is the footer (root count + roots).
                int footerLen = file.Length - cursor;
                if (footerLen < 0) return false;
                footer = new byte[footerLen];
                if (footerLen > 0)
                    Buffer.BlockCopy(file, cursor, footer, 0, footerLen);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void PatchBlockCount(byte[] headerPrefix, int blockCount)
        {
            int pos = 0;
            while (pos < headerPrefix.Length && headerPrefix[pos] != 10) pos++;
            if (pos < headerPrefix.Length) pos++;
            if (pos + 13 > headerPrefix.Length) return;
            pos += 4; // version
            pos += 1; // endian
            pos += 4; // user
            if (pos + 4 > headerPrefix.Length) return;
            BitConverter.TryWriteBytes(headerPrefix.AsSpan(pos, 4), (uint)blockCount);
        }

        private static void WriteSizedString(BinaryWriter bw, string text)
        {
            // Vanilla / reference NIFs store length-prefixed strings with no trailing NUL.
            byte[] bytes = Encoding.Latin1.GetBytes(text ?? "");
            bw.Write((uint)bytes.Length);
            bw.Write(bytes);
        }

        private static int IndexOfType(List<string> types, string name)
        {
            for (int i = 0; i < types.Count; i++)
                if (string.Equals(types[i], name, StringComparison.Ordinal)) return i;
            return -1;
        }

        private static int IndexOfString(List<string> strings, string value)
        {
            for (int i = 0; i < strings.Count; i++)
                if (string.Equals(strings[i], value, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static string NameAt(string[] strings, int index)
        {
            if (strings == null || index < 0 || index >= strings.Length) return "";
            return strings[index] ?? "";
        }

        private static string MatKey(string path)
        {
            return (path ?? "").Replace('/', '\\').Trim().ToLowerInvariant();
        }

        private static string NormalizeMat(string path)
        {
            string n = (path ?? "").Replace('/', '\\').Trim();
            if (!n.StartsWith("materials\\", StringComparison.OrdinalIgnoreCase))
            {
                if (n.EndsWith(".bgem", StringComparison.OrdinalIgnoreCase) ||
                    n.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase))
                    n = "materials\\" + n.TrimStart('\\');
            }
            return n;
        }

        private static bool IsMaterialPath(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            return name.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith(".bgem", StringComparison.OrdinalIgnoreCase);
        }
    }
}
