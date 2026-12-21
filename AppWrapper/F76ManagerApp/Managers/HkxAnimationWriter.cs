using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace F76ManagerApp.Managers
{
    /// <summary>
    /// Encodes local bone/track keyframes into a native Fallout 76 Havok TAG0 (.hkx) file
    /// using hkaSplineCompressedAnimation while preserving the original container, type table,
    /// skeleton bindings, annotations, and PTCH relocation table intact.
    /// </summary>
    public static class HkxAnimationWriter
    {
        public const int MaxFramesPerBlock = 256;
        public const float DefaultFps = 30f;

        /// <summary>
        /// Rewrites a Fallout 76 TAG0 .hkx animation using new per-frame skeleton bone poses.
        /// Maps bone frames back onto the template clip's transform tracks automatically.
        /// </summary>
        public static byte[] EncodeFromBoneFrames(
            byte[] templateTagfile,
            HkxAnimationReader.EditableClip templateClip,
            IReadOnlyList<HkxAnimationReader.QsTransform[]> boneFrames,
            float duration,
            bool preserveRootMotion = false)
        {
            if (templateTagfile == null || templateTagfile.Length < 64)
                throw new InvalidDataException("Template HKX file is missing or too small.");
            if (templateClip == null || !templateClip.Ok)
                throw new InvalidDataException("Template animation clip could not be decoded.");
            if (boneFrames == null || boneFrames.Count == 0)
                throw new InvalidDataException("Animation has no frames.");

            int numTracks = templateClip.TrackCount;
            if (numTracks <= 0)
                throw new InvalidDataException("Template animation has no transform tracks.");

            int[] trackToBone = templateClip.TrackToBone;
            var trackFrames = new List<HkxAnimationReader.QsTransform[]>(Math.Max(2, boneFrames.Count));
            int frameCount = boneFrames.Count;

            for (int f = 0; f < frameCount; f++)
            {
                HkxAnimationReader.QsTransform[] bones = boneFrames[f];
                var tracks = new HkxAnimationReader.QsTransform[numTracks];
                for (int t = 0; t < numTracks; t++)
                {
                    int b = t < trackToBone.Length ? trackToBone[t] : -1;
                    if (b >= 0 && b < bones.Length && bones[b] != null)
                    {
                        tracks[t] = bones[b].Clone();
                    }
                    else if (templateClip.TrackFrames.Count > 0 && t < templateClip.TrackFrames[0].Length)
                    {
                        tracks[t] = templateClip.TrackFrames[0][t].Clone();
                    }
                    else
                    {
                        tracks[t] = new HkxAnimationReader.QsTransform();
                    }
                }
                trackFrames.Add(tracks);
            }

            // Havok spline clips need at least 2 frames for a valid non-degenerate knot span.
            float finalDuration = duration;
            if (trackFrames.Count == 1)
            {
                trackFrames.Add(CloneFrame(trackFrames[0]));
                if (finalDuration <= 0.01f) finalDuration = 1f / DefaultFps;
            }
            if (finalDuration <= 0.001f)
                finalDuration = (trackFrames.Count - 1) / DefaultFps;

            return EncodeFromTrackFrames(templateTagfile, trackFrames, finalDuration, preserveRootMotion);
        }

        /// <summary>
        /// Rewrites a Fallout 76 TAG0 .hkx animation using per-frame clip track transforms.
        /// </summary>
        public static byte[] EncodeFromTrackFrames(
            byte[] templateTagfile,
            IReadOnlyList<HkxAnimationReader.QsTransform[]> trackFrames,
            float duration,
            bool preserveRootMotion = false)
        {
            if (templateTagfile == null || templateTagfile.Length < 64)
                throw new InvalidDataException("Template HKX file is missing or too small.");
            if (trackFrames == null || trackFrames.Count < 2)
                throw new InvalidDataException("At least 2 frames are required to encode a spline animation.");

            int numFrames = trackFrames.Count;
            int numTracks = trackFrames[0].Length;
            if (numTracks <= 0)
                throw new InvalidDataException("Animation has no transform tracks.");

            duration = MathF.Max(0.01f, duration);
            float frameDuration = duration / Math.Max(1, numFrames - 1);
            float blockDuration = (MaxFramesPerBlock - 1) * frameDuration;
            float blockInvDuration = blockDuration > 1e-8f ? 1f / blockDuration : 0f;
            int maskAndQuantSize = Align(numTracks * 4, 4);

            EncodeSplineBlocks(trackFrames, numTracks, out byte[] splineData, out uint[] blockOffsets, out uint[] floatBlockOffsets);

            return PatchTagfile(
                templateTagfile,
                duration,
                numFrames,
                blockOffsets.Length,
                MaxFramesPerBlock,
                maskAndQuantSize,
                blockDuration,
                blockInvDuration,
                frameDuration,
                blockOffsets,
                floatBlockOffsets,
                splineData,
                preserveRootMotion);
        }

        private static HkxAnimationReader.QsTransform[] CloneFrame(HkxAnimationReader.QsTransform[] src)
        {
            var copy = new HkxAnimationReader.QsTransform[src.Length];
            for (int i = 0; i < src.Length; i++) copy[i] = src[i].Clone();
            return copy;
        }

        private static void EncodeSplineBlocks(
            IReadOnlyList<HkxAnimationReader.QsTransform[]> trackFrames,
            int numTracks,
            out byte[] data,
            out uint[] blockOffsets,
            out uint[] floatBlockOffsets)
        {
            int numFrames = trackFrames.Count;
            int stride = MaxFramesPerBlock - 1;
            int numBlocks = Math.Max(1, (numFrames - 1 + stride - 1) / stride);

            var allData = new MemoryStream();
            var bOffs = new uint[numBlocks];
            var fOffs = new uint[numBlocks];

            for (int b = 0; b < numBlocks; b++)
            {
                int firstFrame = b * stride;
                int framesInBlock = Math.Min(MaxFramesPerBlock, numFrames - firstFrame);
                if (framesInBlock < 2 && firstFrame > 0)
                {
                    firstFrame = Math.Max(0, numFrames - 2);
                    framesInBlock = numFrames - firstFrame;
                }

                AlignStream(allData, 16);
                bOffs[b] = (uint)allData.Position;

                byte[] blockBytes = EncodeSingleBlock(trackFrames, firstFrame, framesInBlock, numTracks);
                allData.Write(blockBytes, 0, blockBytes.Length);
                fOffs[b] = (uint)blockBytes.Length;
            }

            AlignStream(allData, 16);
            data = allData.ToArray();
            blockOffsets = bOffs;
            floatBlockOffsets = fOffs;
        }

        private static byte[] EncodeSingleBlock(
            IReadOnlyList<HkxAnimationReader.QsTransform[]> trackFrames,
            int firstFrame,
            int framesInBlock,
            int numTracks)
        {
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);

            var posTypes = new int[numTracks, 3]; // 0=identity, 1=static, 2=spline
            var rotTypes = new int[numTracks];    // 0=identity, 1=static, 2=spline
            var scaleTypes = new int[numTracks, 3];
            var posMin = new float[numTracks, 3];
            var posMax = new float[numTracks, 3];
            var scaleMin = new float[numTracks, 3];
            var scaleMax = new float[numTracks, 3];
            var quats = new float[numTracks][][];

            for (int t = 0; t < numTracks; t++)
            {
                float[] pMin = { float.MaxValue, float.MaxValue, float.MaxValue };
                float[] pMax = { float.MinValue, float.MinValue, float.MinValue };
                float[] sMin = { float.MaxValue, float.MaxValue, float.MaxValue };
                float[] sMax = { float.MinValue, float.MinValue, float.MinValue };
                var trackQuats = new float[framesInBlock][];

                for (int f = 0; f < framesInBlock; f++)
                {
                    HkxAnimationReader.QsTransform qs = trackFrames[firstFrame + f][t];
                    float[] p = { qs.Tx, qs.Ty, qs.Tz };
                    float[] s = { qs.Sx, qs.Sy, qs.Sz };
                    for (int a = 0; a < 3; a++)
                    {
                        if (p[a] < pMin[a]) pMin[a] = p[a];
                        if (p[a] > pMax[a]) pMax[a] = p[a];
                        if (s[a] < sMin[a]) sMin[a] = s[a];
                        if (s[a] > sMax[a]) sMax[a] = s[a];
                    }

                    float[] q = NormalizeQuat(new[] { qs.Rx, qs.Ry, qs.Rz, qs.Rw });
                    if (f > 0)
                    {
                        float[] prev = trackQuats[f - 1];
                        float dot = prev[0] * q[0] + prev[1] * q[1] + prev[2] * q[2] + prev[3] * q[3];
                        if (dot < 0f) { q[0] = -q[0]; q[1] = -q[1]; q[2] = -q[2]; q[3] = -q[3]; }
                    }
                    trackQuats[f] = q;
                }

                quats[t] = trackQuats;

                byte posFlags = 0;
                for (int a = 0; a < 3; a++)
                {
                    posMin[t, a] = pMin[a];
                    posMax[t, a] = pMax[a];
                    if (pMax[a] - pMin[a] > 1e-4f)
                    {
                        posTypes[t, a] = 2;
                        posFlags |= (byte)(1 << (a + 4));
                    }
                    else if (MathF.Abs(pMin[a]) > 1e-5f)
                    {
                        posTypes[t, a] = 1;
                        posFlags |= (byte)(1 << a);
                    }
                }

                float maxRotDiff = 0f;
                float[] q0 = trackQuats[0];
                for (int f = 1; f < framesInBlock; f++)
                {
                    float[] q = trackQuats[f];
                    float d = MathF.Max(
                        MathF.Max(MathF.Abs(q[0] - q0[0]), MathF.Abs(q[1] - q0[1])),
                        MathF.Max(MathF.Abs(q[2] - q0[2]), MathF.Abs(q[3] - q0[3])));
                    if (d > maxRotDiff) maxRotDiff = d;
                }

                byte rotFlags;
                if (maxRotDiff > 2e-4f)
                {
                    rotTypes[t] = 2;
                    rotFlags = 0xF0;
                }
                else if (MathF.Abs(q0[0]) > 1e-4f || MathF.Abs(q0[1]) > 1e-4f || MathF.Abs(q0[2]) > 1e-4f)
                {
                    rotTypes[t] = 1;
                    rotFlags = 0x0F;
                }
                else
                {
                    rotTypes[t] = 0;
                    rotFlags = 0x00;
                }

                byte scaleFlags = 0;
                for (int a = 0; a < 3; a++)
                {
                    scaleMin[t, a] = sMin[a];
                    scaleMax[t, a] = sMax[a];
                    if (sMax[a] - sMin[a] > 1e-4f)
                    {
                        scaleTypes[t, a] = 2;
                        scaleFlags |= (byte)(1 << (a + 4));
                    }
                    else if (MathF.Abs(sMin[a] - 1f) > 1e-4f)
                    {
                        scaleTypes[t, a] = 1;
                        scaleFlags |= (byte)(1 << a);
                    }
                }

                // PosQuant = 1 (16-bit), RotQuant = 1 (40-bit), ScaleQuant = 1 (16-bit)
                byte b0 = (byte)((1 & 0x03) | ((1 & 0x0F) << 2) | ((1 & 0x03) << 6));
                bw.Write(b0);
                bw.Write(posFlags);
                bw.Write(rotFlags);
                bw.Write(scaleFlags);
            }

            AlignWriter(bw, 4);

            for (int t = 0; t < numTracks; t++)
            {
                // --- Position ---
                bool anyPosSpline = posTypes[t, 0] == 2 || posTypes[t, 1] == 2 || posTypes[t, 2] == 2;
                if (anyPosSpline)
                {
                    WriteDegree1Knots(bw, framesInBlock);
                    AlignWriter(bw, 4);
                    for (int a = 0; a < 3; a++)
                    {
                        if (posTypes[t, a] == 2)
                        {
                            bw.Write(posMin[t, a]);
                            bw.Write(posMax[t, a]);
                        }
                        else if (posTypes[t, a] == 1)
                        {
                            bw.Write(posMin[t, a]);
                        }
                    }
                    for (int f = 0; f < framesInBlock; f++)
                    {
                        HkxAnimationReader.QsTransform qs = trackFrames[firstFrame + f][t];
                        float[] p = { qs.Tx, qs.Ty, qs.Tz };
                        for (int a = 0; a < 3; a++)
                        {
                            if (posTypes[t, a] != 2) continue;
                            float span = posMax[t, a] - posMin[t, a];
                            float norm = span > 1e-8f ? Math.Clamp((p[a] - posMin[t, a]) / span, 0f, 1f) : 0f;
                            bw.Write((ushort)MathF.Round(norm * 65535f));
                        }
                    }
                    AlignWriter(bw, 4);
                }
                else
                {
                    for (int a = 0; a < 3; a++)
                    {
                        if (posTypes[t, a] == 1) bw.Write(posMin[t, a]);
                    }
                    AlignWriter(bw, 4);
                }

                // --- Rotation (40-bit quats, alignment = 1) ---
                if (rotTypes[t] == 2)
                {
                    WriteDegree1Knots(bw, framesInBlock);
                    float[][] tq = quats[t];
                    for (int f = 0; f < framesInBlock; f++)
                        Write40Quat(bw, tq[f]);
                    AlignWriter(bw, 4);
                }
                else if (rotTypes[t] == 1)
                {
                    Write40Quat(bw, quats[t][0]);
                    AlignWriter(bw, 4);
                }
                else
                {
                    AlignWriter(bw, 4);
                }

                // --- Scale ---
                bool anyScaleSpline = scaleTypes[t, 0] == 2 || scaleTypes[t, 1] == 2 || scaleTypes[t, 2] == 2;
                if (anyScaleSpline)
                {
                    WriteDegree1Knots(bw, framesInBlock);
                    AlignWriter(bw, 4);
                    for (int a = 0; a < 3; a++)
                    {
                        if (scaleTypes[t, a] == 2)
                        {
                            bw.Write(scaleMin[t, a]);
                            bw.Write(scaleMax[t, a]);
                        }
                        else if (scaleTypes[t, a] == 1)
                        {
                            bw.Write(scaleMin[t, a]);
                        }
                    }
                    for (int f = 0; f < framesInBlock; f++)
                    {
                        HkxAnimationReader.QsTransform qs = trackFrames[firstFrame + f][t];
                        float[] s = { qs.Sx, qs.Sy, qs.Sz };
                        for (int a = 0; a < 3; a++)
                        {
                            if (scaleTypes[t, a] != 2) continue;
                            float span = scaleMax[t, a] - scaleMin[t, a];
                            float norm = span > 1e-8f ? Math.Clamp((s[a] - scaleMin[t, a]) / span, 0f, 1f) : 0f;
                            bw.Write((ushort)MathF.Round(norm * 65535f));
                        }
                    }
                    AlignWriter(bw, 4);
                }
                else
                {
                    for (int a = 0; a < 3; a++)
                    {
                        if (scaleTypes[t, a] == 1) bw.Write(scaleMin[t, a]);
                    }
                    AlignWriter(bw, 4);
                }
            }

            AlignWriter(bw, 4);
            return ms.ToArray();
        }

        private static void WriteDegree1Knots(BinaryWriter bw, int framesInBlock)
        {
            const int degree = 1;
            int numItems = framesInBlock - 1;
            bw.Write((ushort)numItems);
            bw.Write((byte)degree);
            // Clamped linear knot vector: [0, 0, 1, 2, ..., framesInBlock-2, framesInBlock-1, framesInBlock-1]
            bw.Write((byte)0);
            for (int f = 0; f < framesInBlock; f++)
                bw.Write((byte)Math.Clamp(f, 0, 255));
            bw.Write((byte)Math.Clamp(framesInBlock - 1, 0, 255));
        }

        private static void Write40Quat(BinaryWriter bw, float[] q)
        {
            q = NormalizeQuat(q);
            int shift = 0;
            float best = MathF.Abs(q[0]);
            for (int i = 1; i < 4; i++)
            {
                if (MathF.Abs(q[i]) > best) { best = MathF.Abs(q[i]); shift = i; }
            }

            float w = q[shift];
            float[] vals = new float[3];
            int vi = 0;
            for (int i = 0; i < 4; i++)
                if (i != shift) vals[vi++] = q[i];

            const float fractal = 0.000345436f;
            int a = Math.Clamp((int)MathF.Round(vals[0] / fractal + 2049f), 0, 4095);
            int b = Math.Clamp((int)MathF.Round(vals[1] / fractal + 2049f), 0, 4095);
            int c = Math.Clamp((int)MathF.Round(vals[2] / fractal + 2049f), 0, 4095);

            ulong raw = (ulong)(a & 0xFFF)
                | ((ulong)(b & 0xFFF) << 12)
                | ((ulong)(c & 0xFFF) << 24)
                | ((ulong)(shift & 3) << 36);
            if (w < 0f) raw |= 1UL << 38;

            for (int i = 0; i < 5; i++)
                bw.Write((byte)((raw >> (8 * i)) & 0xFF));
        }

        private static float[] NormalizeQuat(float[] q)
        {
            float m = MathF.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            if (m < 1e-10f) return new[] { 0f, 0f, 0f, 1f };
            return new[] { q[0] / m, q[1] / m, q[2] / m, q[3] / m };
        }

        // =========================================================================
        // TAG0 Container Patcher
        // Preserves TYPE, PTCH, and all existing DATA object offsets untouched.
        // New spline/offset arrays are appended at the end of DATA (16-byte aligned)
        // and only their ITEM entries + scalar animation header fields are updated.
        // =========================================================================

        private sealed class SimpleTagType
        {
            public string Name = "";
            public SimpleTagType Parent;
            public readonly Dictionary<string, int> MemberOffsets = new Dictionary<string, int>(StringComparer.Ordinal);

            public bool TryGetMemberOffset(string name, out int offset)
            {
                for (SimpleTagType t = this; t != null; t = t.Parent)
                {
                    if (t.MemberOffsets.TryGetValue(name, out offset)) return true;
                }
                offset = -1;
                return false;
            }
        }

        private struct SectionSlice
        {
            public int Start;
            public int Size;
            public uint Flags;
            public int PayloadStart => Start + 8;
            public int PayloadSize => Size - 8;
            public int End => Start + Size;
        }

        private static byte[] PatchTagfile(
            byte[] src,
            float duration,
            int numFrames,
            int numBlocks,
            int maxFramesPerBlock,
            int maskAndQuantSize,
            float blockDuration,
            float blockInvDuration,
            float frameDuration,
            uint[] blockOffsets,
            uint[] floatBlockOffsets,
            byte[] splineData,
            bool preserveRootMotion)
        {
            if (src.Length < 24 || src[4] != (byte)'T' || src[5] != (byte)'A' || src[6] != (byte)'G' || src[7] != (byte)'0')
                throw new InvalidDataException("Target file is not a Fallout 76 TAG0 HKX file.");

            SectionSlice rootSec = ReadSection(src, 0, "TAG0");
            int pos = rootSec.PayloadStart;
            SectionSlice sdkvSec = ReadSection(src, pos, "SDKV"); pos = sdkvSec.End;
            SectionSlice dataSec = ReadSection(src, pos, "DATA"); pos = dataSec.End;
            SectionSlice typeSec = ReadSection(src, pos, "TYPE"); pos = typeSec.End;
            SectionSlice indxSec = ReadSection(src, pos, "INDX");

            int indxPos = indxSec.PayloadStart;
            SectionSlice itemSec = ReadSection(src, indxPos, "ITEM"); indxPos = itemSec.End;
            SectionSlice ptchSec = ReadSection(src, indxPos, "PTCH");

            List<SimpleTagType> types = ParseTypeSchema(src, typeSec);

            int itemCount = itemSec.PayloadSize / 12;
            var itemFlags = new uint[itemCount];
            var itemOffsets = new uint[itemCount];
            var itemCounts = new uint[itemCount];

            for (int i = 0; i < itemCount; i++)
            {
                int o = itemSec.PayloadStart + i * 12;
                itemFlags[i] = BitConverter.ToUInt32(src, o);
                itemOffsets[i] = BitConverter.ToUInt32(src, o + 4);
                itemCounts[i] = BitConverter.ToUInt32(src, o + 8);
            }

            int animItemIdx = -1;
            SimpleTagType animType = null;
            for (int i = 1; i < itemCount; i++)
            {
                int typeIdx = (int)(itemFlags[i] & 0xFFFFFF);
                if (typeIdx > 0 && typeIdx < types.Count && types[typeIdx]?.Name == "hkaSplineCompressedAnimation")
                {
                    animItemIdx = i;
                    animType = types[typeIdx];
                    break;
                }
            }
            if (animItemIdx < 0 || animType == null)
                throw new InvalidDataException("Target HKX does not contain an hkaSplineCompressedAnimation.");

            var dataBuf = new MemoryStream();
            dataBuf.Write(src, dataSec.PayloadStart, dataSec.PayloadSize);
            byte[] initialData = dataBuf.ToArray();

            int animOff = (int)itemOffsets[animItemIdx];

            // Helper to write scalars into the mutable initialData region (in-place inside DATA)
            void WriteF32Field(SimpleTagType typ, int objOff, string field, float val)
            {
                if (!typ.TryGetMemberOffset(field, out int mOff)) return;
                int abs = objOff + mOff;
                if (abs < 0 || abs + 4 > initialData.Length) return;
                byte[] b = BitConverter.GetBytes(val);
                Buffer.BlockCopy(b, 0, initialData, abs, 4);
            }

            void WriteI32Field(SimpleTagType typ, int objOff, string field, int val)
            {
                if (!typ.TryGetMemberOffset(field, out int mOff)) return;
                int abs = objOff + mOff;
                if (abs < 0 || abs + 4 > initialData.Length) return;
                byte[] b = BitConverter.GetBytes(val);
                Buffer.BlockCopy(b, 0, initialData, abs, 4);
            }

            int ReadItemIndexField(SimpleTagType typ, int objOff, string field)
            {
                if (!typ.TryGetMemberOffset(field, out int mOff)) return 0;
                int abs = objOff + mOff;
                if (abs < 0 || abs + 4 > initialData.Length) return 0;
                return (int)BitConverter.ToUInt32(initialData, abs);
            }

            WriteF32Field(animType, animOff, "duration", duration);
            WriteI32Field(animType, animOff, "numFrames", numFrames);
            WriteI32Field(animType, animOff, "numBlocks", numBlocks);
            WriteI32Field(animType, animOff, "maxFramesPerBlock", maxFramesPerBlock);
            WriteI32Field(animType, animOff, "maskAndQuantizationSize", maskAndQuantSize);
            WriteF32Field(animType, animOff, "blockDuration", blockDuration);
            WriteF32Field(animType, animOff, "blockInverseDuration", blockInvDuration);
            WriteF32Field(animType, animOff, "frameDuration", frameDuration);

            // Rewrite initialData into a new MemoryStream, then append resized arrays at the end (16-byte aligned).
            var newData = new MemoryStream(initialData.Length + splineData.Length + 4096);
            newData.Write(initialData, 0, initialData.Length);

            uint AppendBytes(byte[] bytes)
            {
                AlignStream(newData, 16);
                uint offset = (uint)newData.Position;
                newData.Write(bytes, 0, bytes.Length);
                return offset;
            }

            // Update `data` array item
            int dataArrIdx = ReadItemIndexField(animType, animOff, "data");
            if (dataArrIdx <= 0 || dataArrIdx >= itemCount)
                throw new InvalidDataException("Animation data array item reference is missing.");
            itemOffsets[dataArrIdx] = AppendBytes(splineData);
            itemCounts[dataArrIdx] = (uint)splineData.Length;

            // Update `blockOffsets` array item
            int blockOffArrIdx = ReadItemIndexField(animType, animOff, "blockOffsets");
            if (blockOffArrIdx > 0 && blockOffArrIdx < itemCount)
            {
                byte[] bytes = new byte[blockOffsets.Length * 4];
                Buffer.BlockCopy(blockOffsets, 0, bytes, 0, bytes.Length);
                itemOffsets[blockOffArrIdx] = AppendBytes(bytes);
                itemCounts[blockOffArrIdx] = (uint)blockOffsets.Length;
            }

            // Update `floatBlockOffsets` array item
            int floatBlockOffArrIdx = ReadItemIndexField(animType, animOff, "floatBlockOffsets");
            if (floatBlockOffArrIdx > 0 && floatBlockOffArrIdx < itemCount)
            {
                byte[] bytes = new byte[floatBlockOffsets.Length * 4];
                Buffer.BlockCopy(floatBlockOffsets, 0, bytes, 0, bytes.Length);
                itemOffsets[floatBlockOffArrIdx] = AppendBytes(bytes);
                itemCounts[floatBlockOffArrIdx] = (uint)floatBlockOffsets.Length;
            }

            // Update `extractedMotion` (hkaDefaultAnimatedReferenceFrame) if present so duration & sample count match.
            int extMotionIdx = ReadItemIndexField(animType, animOff, "extractedMotion");
            if (extMotionIdx > 0 && extMotionIdx < itemCount)
            {
                int emTypeIdx = (int)(itemFlags[extMotionIdx] & 0xFFFFFF);
                SimpleTagType emType = emTypeIdx > 0 && emTypeIdx < types.Count ? types[emTypeIdx] : null;
                if (emType != null && emType.Name == "hkaDefaultAnimatedReferenceFrame")
                {
                    int emOff = (int)itemOffsets[extMotionIdx];
                    if (emType.TryGetMemberOffset("duration", out int durOff) && emOff + durOff + 4 <= initialData.Length)
                    {
                        long saved = newData.Position;
                        newData.Position = emOff + durOff;
                        newData.Write(BitConverter.GetBytes(duration), 0, 4);
                        newData.Position = saved;
                    }

                    int samplesIdx = ReadItemIndexField(emType, emOff, "referenceFrameSamples");
                    if (samplesIdx > 0 && samplesIdx < itemCount)
                    {
                        byte[] refSamples = BuildExtractedMotionSamples(
                            initialData,
                            (int)itemOffsets[samplesIdx],
                            (int)itemCounts[samplesIdx],
                            numFrames,
                            preserveRootMotion);
                        itemOffsets[samplesIdx] = AppendBytes(refSamples);
                        itemCounts[samplesIdx] = (uint)numFrames;
                    }
                }
            }

            AlignStream(newData, 16);
            byte[] finalDataPayload = newData.ToArray();

            // Rebuild ITEM section payload
            byte[] newItemPayload = new byte[itemSec.PayloadSize];
            for (int i = 0; i < itemCount; i++)
            {
                int o = i * 12;
                Buffer.BlockCopy(BitConverter.GetBytes(itemFlags[i]), 0, newItemPayload, o, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(itemOffsets[i]), 0, newItemPayload, o + 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(itemCounts[i]), 0, newItemPayload, o + 8, 4);
            }

            // Assemble final TAG0 binary
            int newDataSecSize = 8 + finalDataPayload.Length;
            int totalSize = 8 + sdkvSec.Size + newDataSecSize + typeSec.Size + indxSec.Size;

            var output = new MemoryStream(totalSize);
            WriteSectionHeader(output, rootSec.Flags, totalSize, "TAG0");
            output.Write(src, sdkvSec.Start, sdkvSec.Size);
            WriteSectionHeader(output, dataSec.Flags, newDataSecSize, "DATA");
            output.Write(finalDataPayload, 0, finalDataPayload.Length);
            output.Write(src, typeSec.Start, typeSec.Size);
            WriteSectionHeader(output, indxSec.Flags, indxSec.Size, "INDX");
            WriteSectionHeader(output, itemSec.Flags, itemSec.Size, "ITEM");
            output.Write(newItemPayload, 0, newItemPayload.Length);
            output.Write(src, ptchSec.Start, ptchSec.Size);

            return output.ToArray();
        }

        private static byte[] BuildExtractedMotionSamples(byte[] data, int oldOffset, int oldCount, int newCount, bool preserveRootMotion)
        {
            byte[] outBytes = new byte[newCount * 16];
            if (!preserveRootMotion || oldCount <= 0 || oldOffset < 0 || oldOffset + oldCount * 16 > data.Length)
                return outBytes; // zeroed stationary root motion

            for (int f = 0; f < newCount; f++)
            {
                float u = newCount > 1 ? f / (float)(newCount - 1) : 0f;
                float exact = u * Math.Max(0, oldCount - 1);
                int i0 = Math.Clamp((int)MathF.Floor(exact), 0, oldCount - 1);
                int i1 = Math.Clamp(i0 + 1, 0, oldCount - 1);
                float frac = exact - i0;

                for (int c = 0; c < 4; c++)
                {
                    float a = BitConverter.ToSingle(data, oldOffset + i0 * 16 + c * 4);
                    float b = BitConverter.ToSingle(data, oldOffset + i1 * 16 + c * 4);
                    float v = a + (b - a) * frac;
                    Buffer.BlockCopy(BitConverter.GetBytes(v), 0, outBytes, f * 16 + c * 4, 4);
                }
            }
            return outBytes;
        }

        private static List<SimpleTagType> ParseTypeSchema(byte[] data, SectionSlice typeSec)
        {
            int pos = typeSec.PayloadStart;
            SectionSlice tptr = ReadSection(data, pos, "TPTR"); pos = tptr.End;
            SectionSlice tstr = ReadSection(data, pos, "TSTR"); pos = tstr.End;
            SectionSlice tnam = ReadSection(data, pos, "TNAM", "TNA1"); pos = tnam.End;
            SectionSlice fstr = ReadSection(data, pos, "FSTR"); pos = fstr.End;
            SectionSlice tbod = ReadSection(data, pos, "TBOD", "TBDY");

            string[] typeStrings = SplitNullStrings(data, tstr.PayloadStart, tstr.PayloadSize);
            string[] fieldStrings = SplitNullStrings(data, fstr.PayloadStart, fstr.PayloadSize);

            int p = tnam.PayloadStart;
            int typeCount = ReadPacked(data, ref p);
            var types = new List<SimpleTagType>(typeCount);
            for (int i = 0; i < typeCount; i++)
                types.Add(i == 0 ? null : new SimpleTagType());

            for (int i = 1; i < typeCount; i++)
            {
                types[i].Name = typeStrings[ReadPacked(data, ref p)];
                int templateCount = ReadPacked(data, ref p);
                for (int t = 0; t < templateCount; t++)
                {
                    ReadPacked(data, ref p);
                    ReadPacked(data, ref p);
                }
            }

            p = tbod.PayloadStart;
            while (p < tbod.End)
            {
                int typeIndex = ReadPacked(data, ref p);
                if (typeIndex == 0) continue;
                SimpleTagType typ = types[typeIndex];
                int parentIdx = ReadPacked(data, ref p);
                typ.Parent = parentIdx > 0 && parentIdx < types.Count ? types[parentIdx] : null;
                int flags = ReadPacked(data, ref p);

                int subTypeFlags = 0;
                if ((flags & 0x1) != 0) subTypeFlags = ReadPacked(data, ref p);
                if ((flags & 0x2) != 0 && (subTypeFlags & 0xF) >= 6) ReadPacked(data, ref p);
                if ((flags & 0x4) != 0) ReadPacked(data, ref p);
                if ((flags & 0x8) != 0) { ReadPacked(data, ref p); ReadPacked(data, ref p); }
                if ((flags & 0x10) != 0) ReadPacked(data, ref p);
                if ((flags & 0x20) != 0)
                {
                    int memberCount = ReadPacked(data, ref p);
                    for (int m = 0; m < memberCount; m++)
                    {
                        string name = fieldStrings[ReadPacked(data, ref p)];
                        ReadPacked(data, ref p); // member flags
                        int byteOffset = ReadPacked(data, ref p);
                        ReadPacked(data, ref p); // member type
                        typ.MemberOffsets[name] = byteOffset;
                    }
                }
                if ((flags & 0x40) != 0)
                {
                    int n = ReadPacked(data, ref p);
                    for (int i = 0; i < n; i++) { ReadPacked(data, ref p); ReadPacked(data, ref p); }
                }
                if ((flags & 0x80) != 0)
                    throw new InvalidDataException("Unsupported TAG0 type flag 0x80.");
            }

            return types;
        }

        private static SectionSlice ReadSection(byte[] data, int pos, params string[] expected)
        {
            if (pos + 8 > data.Length)
                throw new InvalidDataException("Truncated TAG0 section.");
            uint sizeField = ((uint)data[pos] << 24) | ((uint)data[pos + 1] << 16) | ((uint)data[pos + 2] << 8) | data[pos + 3];
            uint flags = sizeField >> 30;
            int size = (int)(sizeField & 0x3FFFFFFFu);
            string sig = Encoding.ASCII.GetString(data, pos + 4, 4);
            bool match = false;
            foreach (string s in expected)
                if (sig == s) { match = true; break; }
            if (!match)
                throw new InvalidDataException($"Expected TAG0 section {string.Join("/", expected)}, got {sig}.");
            if (size < 8 || pos + size > data.Length)
                throw new InvalidDataException($"Invalid TAG0 section size for {sig}.");
            return new SectionSlice { Start = pos, Size = size, Flags = flags };
        }

        private static void WriteSectionHeader(Stream stream, uint flags, int size, string sig)
        {
            uint field = (flags << 30) | ((uint)size & 0x3FFFFFFFu);
            stream.WriteByte((byte)((field >> 24) & 0xFF));
            stream.WriteByte((byte)((field >> 16) & 0xFF));
            stream.WriteByte((byte)((field >> 8) & 0xFF));
            stream.WriteByte((byte)(field & 0xFF));
            byte[] ascii = Encoding.ASCII.GetBytes(sig);
            stream.Write(ascii, 0, 4);
        }

        private static string[] SplitNullStrings(byte[] data, int start, int size)
        {
            var list = new List<string>();
            int end = start + size;
            int i = start;
            while (i < end)
            {
                int s = i;
                while (i < end && data[i] != 0) i++;
                list.Add(Encoding.ASCII.GetString(data, s, i - s));
                i++;
            }
            return list.ToArray();
        }

        private static int ReadPacked(byte[] data, ref int pos)
        {
            if (pos + 5 <= data.Length
                && data[pos] == 0xE8 && data[pos + 1] == 0x7F
                && data[pos + 2] == 0xFF && data[pos + 3] == 0xFF && data[pos + 4] == 0xFF)
            {
                pos += 5;
                return unchecked((int)0xFFFFFFFFu);
            }
            int value = data[pos++];
            if ((value & 0x80) == 0) return value;
            if ((value & 0x40) == 0)
                return ((value << 8) | data[pos++]) & 0x3FFF;
            if ((value & 0x20) == 0)
            {
                int v = ((value << 16) | (data[pos] << 8) | data[pos + 1]) & 0x1FFFFF;
                pos += 2;
                return v;
            }
            {
                int v = ((value << 24) | (data[pos] << 16) | (data[pos + 1] << 8) | data[pos + 2]) & 0x1FFFFFFF;
                pos += 3;
                return v;
            }
        }

        private static int Align(int value, int alignment)
        {
            int r = value % alignment;
            return r == 0 ? value : value + (alignment - r);
        }

        private static void AlignWriter(BinaryWriter bw, int alignment)
        {
            long r = bw.BaseStream.Position % alignment;
            if (r != 0)
            {
                for (int i = 0; i < alignment - r; i++) bw.Write((byte)0);
            }
        }

        private static void AlignStream(Stream stream, int alignment)
        {
            long r = stream.Position % alignment;
            if (r != 0)
            {
                for (int i = 0; i < alignment - r; i++) stream.WriteByte(0);
            }
        }
    }
}
