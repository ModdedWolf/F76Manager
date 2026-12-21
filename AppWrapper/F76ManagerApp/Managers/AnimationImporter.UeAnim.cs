using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace F76ManagerApp.Managers
{
    /// <summary>
    /// Unreal Engine animations exported by FModel / UEFormat (.ueanim).
    /// The file holds local bone tracks only (no skeleton), so the Unreal mannequin hierarchy is
    /// rebuilt from bone names and the first frame stands in for the missing rest pose.
    /// </summary>
    public static partial class AnimationImporter
    {
        private sealed class UeTrack
        {
            public string Name = "";
            public int[] PosFrames = Array.Empty<int>();
            public float[] Pos = Array.Empty<float>();
            public int[] RotFrames = Array.Empty<int>();
            public float[] Rot = Array.Empty<float>();
        }

        private static ImportedClip ImportUeAnim(string filePath, HkxAnimationReader.EditableClip target, Action<string> logger)
        {
            byte[] payload = ReadUeFormatPayload(File.ReadAllBytes(filePath), out string error);
            if (payload == null) return Fail(error);
            if (!TryParseUeAnim(payload, out int frameCount, out float fps, out List<UeTrack> tracks, out error))
                return Fail(error);
            if (frameCount < 1) frameCount = tracks.Max(t => Math.Max(t.PosFrames.DefaultIfEmpty(0).Max(), t.RotFrames.DefaultIfEmpty(0).Max())) + 1;
            if (!(fps > 1f && fps < 1000f)) fps = 30f;

            var byName = new Dictionary<string, UeTrack>(StringComparer.OrdinalIgnoreCase);
            foreach (UeTrack t in tracks) byName.TryAdd(t.Name, t);

            // Build the source skeleton from known mannequin bones that exist in the file.
            var names = new List<string>();
            var parents = new List<int>();
            var trackOf = new List<UeTrack>();
            var indexOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int AddBone(string ue)
            {
                if (indexOf.TryGetValue(ue, out int existing)) return existing;
                if (!byName.TryGetValue(ue, out UeTrack track)) return -1;
                string parentName = UeParent(ue);
                int parent = parentName != null ? AddBone(parentName) : -1;
                int idx = names.Count;
                names.Add(ue);
                parents.Add(parent);
                trackOf.Add(track);
                indexOf[ue] = idx;
                return idx;
            }
            foreach (UeTrack t in tracks)
                if (UeParent(t.Name) != null || t.Name.Equals("root", StringComparison.OrdinalIgnoreCase) || t.Name.Equals("pelvis", StringComparison.OrdinalIgnoreCase))
                    AddBone(t.Name);
            if (!indexOf.ContainsKey("pelvis"))
                return Fail("This Unreal animation doesn't use a humanoid (mannequin) skeleton, so it can't be mapped yet.");

            // Sample every frame. Unreal is left-handed: mirror X (and the matching quaternion parts)
            // to land in Fallout's right-handed, Z-up, +Y-forward space.
            int n = names.Count;
            var srcFrames = new List<HkxAnimationReader.QsTransform[]>(frameCount);
            for (int f = 0; f < frameCount; f++)
            {
                var frame = new HkxAnimationReader.QsTransform[n];
                for (int b = 0; b < n; b++)
                {
                    UeTrack tr = trackOf[b];
                    float[] p = SampleUeVec(tr.PosFrames, tr.Pos, f);
                    float[] q = SampleUeQuat(tr.RotFrames, tr.Rot, f);
                    frame[b] = new HkxAnimationReader.QsTransform
                    {
                        Tx = -p[0], Ty = p[1], Tz = p[2],
                        Rx = q[0], Ry = -q[1], Rz = -q[2], Rw = q[3]
                    };
                }
                srcFrames.Add(frame);
            }

            float duration = MathF.Max(0.1f, (frameCount - 1) / fps);
            if (srcFrames.Count > 2 && fps > 45f)
            {
                int count = Math.Clamp((int)MathF.Round(duration * 30f) + 1, 2, 1800);
                var resampled = new List<HkxAnimationReader.QsTransform[]>(count);
                for (int f = 0; f < count; f++)
                    resampled.Add(srcFrames[Math.Clamp((int)MathF.Round(f * (srcFrames.Count - 1f) / (count - 1f)), 0, srcFrames.Count - 1)]);
                srcFrames = resampled;
            }

            // Name the bones the way the target skeleton does so matching is exact.
            bool falloutHuman = target.BoneNames.Contains("LArm_UpperArm") && target.BoneNames.Contains("COM");
            var srcNames = names.Select(ue => falloutHuman ? (UeToFalloutHuman(ue) ?? ue) : ue).ToList();
            if (falloutHuman && indexOf.TryGetValue("pelvis", out int pelvisIdx))
            {
                // Fallout splits the hips: COM carries the spine, Pelvis carries the legs. Both follow Unreal's pelvis.
                srcNames[pelvisIdx] = "COM";
                srcNames.Add("Pelvis");
                parents.Add(pelvisIdx);
                for (int i = 0; i < srcFrames.Count; i++)
                {
                    var grown = new HkxAnimationReader.QsTransform[srcFrames[i].Length + 1];
                    Array.Copy(srcFrames[i], grown, srcFrames[i].Length);
                    grown[^1] = new HkxAnimationReader.QsTransform();
                    srcFrames[i] = grown;
                }
            }

            // Scale Unreal centimetres to the target's size using hip height.
            var src0 = FkWorld(srcFrames[0], parents);
            var dstRestLocals = target.ReferencePose.Select(q => q.Clone()).ToList();
            var dst0 = FkWorld(dstRestLocals, target.BoneParents);
            int srcHip = srcNames.FindIndex(x => CanonicalBoneId(x) is "com" or "hips");
            int dstHip = target.BoneNames.FindIndex(x => CanonicalBoneId(x) is "com" or "hips");
            float scale = 1f;
            if (srcHip >= 0 && dstHip >= 0 && src0.Pos[srcHip][2] > 1f && dst0.Pos[dstHip][2] > 1f)
                scale = dst0.Pos[dstHip][2] / src0.Pos[srcHip][2];
            foreach (var frame in srcFrames)
                foreach (var qs in frame) { qs.Tx *= scale; qs.Ty *= scale; qs.Tz *= scale; }
            src0 = FkWorld(srcFrames[0], parents);

            var srcRest = BuildAimedRest(srcNames, parents, src0, target, dst0);
            // Root motion is measured from the first frame.
            for (int b = 0; b < srcRest.Count; b++)
            {
                srcRest[b].Tx = srcFrames[0][b].Tx; srcRest[b].Ty = srcFrames[0][b].Ty; srcRest[b].Tz = srcFrames[0][b].Tz;
            }
            logger?.Invoke($"[ANIM] UEANIM '{Path.GetFileName(filePath)}': {tracks.Count} tracks, {frameCount} frames @ {fps:0.##} fps, scale {scale:0.###}.");
            return RetargetClip(srcNames, parents, srcRest, srcFrames, duration, target, "Unreal Engine (UEFormat)", yUpToZUp: false, sameEngineRig: false);
        }

        // ---------------------------------------------------------------------
        // Rest pose synthesis: start from the first frame and swing each bone so it points
        // where the matching target bone points in the target's rest pose.
        // ---------------------------------------------------------------------
        private static List<HkxAnimationReader.QsTransform> BuildAimedRest(
            List<string> srcNames, List<int> srcParents, (float[][] Pos, float[][] Rot) src0,
            HkxAnimationReader.EditableClip target, (float[][] Pos, float[][] Rot) dst0)
        {
            int n = srcNames.Count;
            int tc = target.BoneNames.Count;
            var srcByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < n; i++) srcByName.TryAdd(srcNames[i], i);
            var tgtToSrc = new int[tc];
            for (int t = 0; t < tc; t++) tgtToSrc[t] = srcByName.TryGetValue(target.BoneNames[t], out int s) ? s : -1;
            var srcToTgt = new int[n];
            Array.Fill(srcToTgt, -1);
            for (int t = 0; t < tc; t++) if (tgtToSrc[t] >= 0 && srcToTgt[tgtToSrc[t]] < 0) srcToTgt[tgtToSrc[t]] = t;

            bool IsDescendant(int s, int ancestor)
            {
                for (int i = srcParents[s], guard = 0; i >= 0 && guard < 256; i = srcParents[i], guard++)
                    if (i == ancestor) return true;
                return false;
            }
            var descendants = new int[tc];
            for (int t = 0; t < tc; t++)
                for (int p = t < target.BoneParents.Count ? target.BoneParents[t] : -1, guard = 0; p >= 0 && guard < 256; p = target.BoneParents[p], guard++)
                    descendants[p]++;

            var swing = new float[n][];
            var restWorld = new float[n][];
            for (int s = 0; s < n; s++)
            {
                int parent = srcParents[s];
                float[] sw = parent >= 0 && swing[parent] != null ? swing[parent] : new[] { 0f, 0f, 0f, 1f };
                int t = srcToTgt[s];
                if (t >= 0)
                {
                    // Pick the child to aim at: unsided first, then the busiest branch, then closest to the average.
                    var kids = new List<int>();
                    for (int c = 0; c < tc; c++)
                        if (c < target.BoneParents.Count && target.BoneParents[c] == t && tgtToSrc[c] >= 0 && IsDescendant(tgtToSrc[c], s))
                            kids.Add(c);
                    if (kids.Count > 0)
                    {
                        float[] mean = new float[3];
                        foreach (int c in kids) { var d = Dir(dst0.Pos[t], dst0.Pos[c]); mean[0] += d[0]; mean[1] += d[1]; mean[2] += d[2]; }
                        int best = kids
                            .OrderBy(c => IsSided(target.BoneNames[c]) ? 1 : 0)
                            .ThenByDescending(c => descendants[c])
                            .ThenByDescending(c => { var d = Dir(dst0.Pos[t], dst0.Pos[c]); return d[0] * mean[0] + d[1] * mean[1] + d[2] * mean[2]; })
                            .First();
                        float[] want = Dir(dst0.Pos[t], dst0.Pos[best]);
                        float[] have = Dir(src0.Pos[s], src0.Pos[tgtToSrc[best]]);
                        if (Len3(want) > 0.5f && Len3(have) > 0.5f)
                            sw = ArcQuat(have, want);
                    }
                }
                swing[s] = sw;
                restWorld[s] = NormalizeQuat(MulQuat(sw, src0.Rot[s]));
            }

            var rest = new List<HkxAnimationReader.QsTransform>(n);
            for (int s = 0; s < n; s++)
            {
                int parent = srcParents[s];
                float[] local = parent >= 0 ? MulQuat(ConjQuat(restWorld[parent]), restWorld[s]) : restWorld[s];
                rest.Add(new HkxAnimationReader.QsTransform
                {
                    Rx = local[0], Ry = local[1], Rz = local[2], Rw = local[3]
                });
            }
            return rest;
        }

        private static bool IsSided(string name)
        {
            string c = CanonicalBoneId(name);
            if (c.StartsWith("l_") || c.StartsWith("r_")) return true;
            string s = NormalizeBoneKey(name);
            return s.StartsWith("larm") || s.StartsWith("rarm") || s.StartsWith("lleg") || s.StartsWith("rleg");
        }

        private static (float[][] Pos, float[][] Rot) FkWorld(IReadOnlyList<HkxAnimationReader.QsTransform> locals, IReadOnlyList<int> parents)
        {
            int n = locals.Count;
            var pos = new float[n][];
            var rot = new float[n][];
            for (int i = 0; i < n; i++)
            {
                var l = locals[i];
                float[] q = NormalizeQuat(new[] { l.Rx, l.Ry, l.Rz, l.Rw });
                int p = i < parents.Count ? parents[i] : -1;
                if (p >= 0 && p < i && pos[p] != null)
                {
                    float[] t = RotateVec(rot[p], new[] { l.Tx, l.Ty, l.Tz });
                    pos[i] = new[] { pos[p][0] + t[0], pos[p][1] + t[1], pos[p][2] + t[2] };
                    rot[i] = NormalizeQuat(MulQuat(rot[p], q));
                }
                else
                {
                    pos[i] = new[] { l.Tx, l.Ty, l.Tz };
                    rot[i] = q;
                }
            }
            return (pos, rot);
        }

        private static float[] RotateVec(float[] q, float[] v)
        {
            float x = q[0], y = q[1], z = q[2], w = q[3];
            float tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
            return new[] { v[0] + w * tx + y * tz - z * ty, v[1] + w * ty + z * tx - x * tz, v[2] + w * tz + x * ty - y * tx };
        }

        private static float[] Dir(float[] a, float[] b)
        {
            float[] d = { b[0] - a[0], b[1] - a[1], b[2] - a[2] };
            float l = Len3(d);
            return l > 1e-5f ? new[] { d[0] / l, d[1] / l, d[2] / l } : new float[3];
        }

        private static float Len3(float[] v) => MathF.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);

        // Shortest rotation taking unit vector a onto unit vector b.
        private static float[] ArcQuat(float[] a, float[] b)
        {
            float dot = a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            if (dot < -0.99999f)
            {
                float[] axis = MathF.Abs(a[0]) < 0.9f ? new[] { 0f, -a[2], a[1] } : new[] { a[2], 0f, -a[0] };
                float l = Len3(axis);
                return new[] { axis[0] / l, axis[1] / l, axis[2] / l, 0f };
            }
            float cx = a[1] * b[2] - a[2] * b[1], cy = a[2] * b[0] - a[0] * b[2], cz = a[0] * b[1] - a[1] * b[0];
            return NormalizeQuat(new[] { cx, cy, cz, 1f + dot });
        }

        // ---------------------------------------------------------------------
        // Unreal mannequin hierarchy and Fallout 76 human bone names
        // ---------------------------------------------------------------------
        private static string UeParent(string bone)
        {
            string b = bone.ToLowerInvariant();
            switch (b)
            {
                case "root": return null;
                case "pelvis": return "root";
                case "spine_01": return "pelvis";
                case "spine_02": return "spine_01";
                case "spine_03": return "spine_02";
                case "spine_04": return "spine_03";
                case "spine_05": return "spine_04";
                case "neck_01": return "spine_05";
                case "neck_02": return "neck_01";
                case "head": return "neck_02";
            }
            if (b.Length < 3 || (b[^2..] != "_l" && b[^2..] != "_r")) return null;
            string side = b[^2..];
            string core = b[..^2];
            switch (core)
            {
                case "clavicle": return "spine_05";
                case "upperarm": return "clavicle" + side;
                case "lowerarm": return "upperarm" + side;
                case "hand": return "lowerarm" + side;
                case "upperarm_twist_01":
                case "upperarm_twist_02": return "upperarm" + side;
                case "lowerarm_twist_01":
                case "lowerarm_twist_02": return "lowerarm" + side;
                case "thigh": return "pelvis";
                case "calf": return "thigh" + side;
                case "foot": return "calf" + side;
                case "ball": return "foot" + side;
                case "thigh_twist_01": return "thigh" + side;
                case "calf_twist_01":
                case "calf_twist_02": return "calf" + side;
                case "thumb_01": return "hand" + side;
                case "thumb_02": return "thumb_01" + side;
                case "thumb_03": return "thumb_02" + side;
            }
            foreach (string finger in new[] { "index", "middle", "ring", "pinky" })
            {
                if (core == finger + "_metacarpal") return "hand" + side;
                if (core == finger + "_01") return finger + "_metacarpal" + side;
                if (core == finger + "_02") return finger + "_01" + side;
                if (core == finger + "_03") return finger + "_02" + side;
            }
            return null;
        }

        private static string UeToFalloutHuman(string bone)
        {
            string b = bone.ToLowerInvariant();
            switch (b)
            {
                case "spine_02": return "Spine1";
                case "spine_04": return "Spine2";
                case "spine_05": return "Chest";
                case "neck_01": return "Neck";
                case "head": return "Head";
            }
            if (b.Length < 3 || (b[^2..] != "_l" && b[^2..] != "_r")) return null;
            string arm = b.EndsWith("_l") ? "LArm_" : "RArm_";
            string leg = b.EndsWith("_l") ? "LLeg_" : "RLeg_";
            switch (b[..^2])
            {
                case "clavicle": return arm + "Collarbone";
                case "upperarm": return arm + "UpperArm";
                case "upperarm_twist_01": return arm + "UpperTwist1";
                case "upperarm_twist_02": return arm + "UpperTwist2";
                case "lowerarm": return arm + "ForeArm1";
                case "lowerarm_twist_02": return arm + "ForeArm2";
                case "lowerarm_twist_01": return arm + "ForeArm3";
                case "hand": return arm + "Hand";
                case "thumb_01": return arm + "Finger11";
                case "thumb_02": return arm + "Finger12";
                case "thumb_03": return arm + "Finger13";
                case "index_01": return arm + "Finger21";
                case "index_02": return arm + "Finger22";
                case "index_03": return arm + "Finger23";
                case "middle_01": return arm + "Finger31";
                case "middle_02": return arm + "Finger32";
                case "middle_03": return arm + "Finger33";
                case "ring_01": return arm + "Finger41";
                case "ring_02": return arm + "Finger42";
                case "ring_03": return arm + "Finger43";
                case "pinky_01": return arm + "Finger51";
                case "pinky_02": return arm + "Finger52";
                case "pinky_03": return arm + "Finger53";
                case "thigh": return leg + "Thigh";
                case "calf": return leg + "Calf";
                case "foot": return leg + "Foot";
                case "ball": return leg + "Toe1";
            }
            return null;
        }

        // ---------------------------------------------------------------------
        // UEFormat container
        // ---------------------------------------------------------------------
        private static byte[] ReadUeFormatPayload(byte[] file, out string error)
        {
            error = "";
            if (file.Length < 16 || Encoding.ASCII.GetString(file, 0, 8) != "UEFORMAT")
            {
                error = "This isn't a UEFormat file. Export the animation from FModel as UEFormat (.ueanim).";
                return null;
            }
            int o = 8;
            string identifier = ReadUeString(file, ref o);
            if (!string.Equals(identifier, "UEANIM", StringComparison.OrdinalIgnoreCase))
            {
                error = identifier == "UEMODEL"
                    ? "This is a model (.uemodel), not an animation. Pick the .ueanim file."
                    : $"This UEFormat file holds '{identifier}', not an animation.";
                return null;
            }
            o++; // version
            ReadUeString(file, ref o); // object name

            // Newer files store the object path next; older ones go straight to the compression flag.
            int save = o;
            if (o + 4 <= file.Length)
            {
                int len = BitConverter.ToInt32(file, o);
                bool looksLikePath = len > 0 && len < 4096 && o + 4 + len < file.Length &&
                    file.Skip(o + 4).Take(len).All(c => c >= 0x20 && c < 0x7F) &&
                    (file[o + 4 + len] == 0 || file[o + 4 + len] == 1);
                if (looksLikePath) o += 4 + len; else o = save;
            }

            bool compressed = file[o++] != 0;
            if (!compressed) return file[o..];
            string method = ReadUeString(file, ref o);
            int uncompressed = BitConverter.ToInt32(file, o); o += 4;
            int compressedSize = BitConverter.ToInt32(file, o); o += 4;
            if (compressedSize <= 0 || o + compressedSize > file.Length) compressedSize = file.Length - o;
            byte[] data = file[o..(o + compressedSize)];
            try
            {
                if (method.Equals("ZSTD", StringComparison.OrdinalIgnoreCase))
                {
                    using var dec = new ZstdSharp.Decompressor();
                    return dec.Unwrap(data).ToArray();
                }
                if (method.Equals("GZIP", StringComparison.OrdinalIgnoreCase))
                {
                    using var input = new MemoryStream(data);
                    using var gz = new GZipStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream(Math.Max(uncompressed, 0));
                    gz.CopyTo(output);
                    return output.ToArray();
                }
            }
            catch (Exception ex)
            {
                error = $"Couldn't unpack the animation ({method}): {ex.Message}";
                return null;
            }
            error = $"Unknown UEFormat compression '{method}'.";
            return null;
        }

        private static bool TryParseUeAnim(byte[] d, out int frameCount, out float fps, out List<UeTrack> tracks, out string error)
        {
            frameCount = 0; fps = 30f; tracks = new List<UeTrack>(); error = "";
            int o = 0;
            bool IsSection(int at)
            {
                if (at + 4 > d.Length) return false;
                int len = BitConverter.ToInt32(d, at);
                if (len < 4 || len > 16 || at + 4 + len > d.Length) return false;
                string name = Encoding.ASCII.GetString(d, at + 4, len);
                return name is "METADATA" or "TRACKS" or "CURVES";
            }

            bool sized; // newer files: section name, byte size, then contents (with their own counts)
            if (IsSection(0)) sized = true;
            else if (IsSection(4)) { o = 4; sized = true; }
            else
            {
                // Oldest layout: frame count and fps up front, then "name, count, byte size" sections.
                frameCount = BitConverter.ToInt32(d, 0);
                fps = BitConverter.ToSingle(d, 4);
                o = 8;
                sized = false;
            }

            while (o + 8 <= d.Length)
            {
                string name = ReadUeString(d, ref o);
                int count = -1, end;
                if (sized)
                {
                    int size = BitConverter.ToInt32(d, o); o += 4;
                    end = Math.Min(d.Length, o + size);
                }
                else
                {
                    count = BitConverter.ToInt32(d, o); o += 4;
                    int size = BitConverter.ToInt32(d, o); o += 4;
                    end = Math.Min(d.Length, o + size);
                }

                if (name == "METADATA")
                {
                    frameCount = BitConverter.ToInt32(d, o);
                    fps = BitConverter.ToSingle(d, o + 4);
                }
                else if (name == "TRACKS")
                {
                    int p = o;
                    if (count < 0) { count = BitConverter.ToInt32(d, p); p += 4; }
                    if (count < 0 || count > 10000) { error = "Animation track table is damaged."; return false; }
                    for (int i = 0; i < count && p < end; i++)
                    {
                        var t = new UeTrack { Name = ReadUeString(d, ref p) };
                        int pk = BitConverter.ToInt32(d, p); p += 4;
                        t.PosFrames = new int[pk]; t.Pos = new float[pk * 3];
                        for (int k = 0; k < pk; k++)
                        {
                            t.PosFrames[k] = BitConverter.ToInt32(d, p);
                            for (int c = 0; c < 3; c++) t.Pos[k * 3 + c] = BitConverter.ToSingle(d, p + 4 + c * 4);
                            p += 16;
                        }
                        int rk = BitConverter.ToInt32(d, p); p += 4;
                        t.RotFrames = new int[rk]; t.Rot = new float[rk * 4];
                        for (int k = 0; k < rk; k++)
                        {
                            t.RotFrames[k] = BitConverter.ToInt32(d, p);
                            for (int c = 0; c < 4; c++) t.Rot[k * 4 + c] = BitConverter.ToSingle(d, p + 4 + c * 4);
                            p += 20;
                        }
                        int sk = BitConverter.ToInt32(d, p); p += 4;
                        p += sk * 16;
                        tracks.Add(t);
                    }
                }
                o = end;
            }

            if (tracks.Count == 0) { error = "This Unreal animation has no bone tracks."; return false; }
            return true;
        }

        private static string ReadUeString(byte[] d, ref int o)
        {
            int len = BitConverter.ToInt32(d, o); o += 4;
            if (len <= 0) return "";
            if (len > 65536 || o + len > d.Length) throw new InvalidDataException("Bad string in UEFormat file.");
            string s = Encoding.UTF8.GetString(d, o, len).TrimEnd('\0');
            o += len;
            return s;
        }

        private static float[] SampleUeVec(int[] frames, float[] values, int f)
        {
            if (frames.Length == 0) return new float[3];
            int i = UeKeyIndex(frames, f);
            if (i < 0) return new[] { values[0], values[1], values[2] };
            if (i >= frames.Length - 1) { int l = frames.Length - 1; return new[] { values[l * 3], values[l * 3 + 1], values[l * 3 + 2] }; }
            float u = frames[i + 1] == frames[i] ? 0f : (f - frames[i]) / (float)(frames[i + 1] - frames[i]);
            return new[]
            {
                values[i * 3] + (values[i * 3 + 3] - values[i * 3]) * u,
                values[i * 3 + 1] + (values[i * 3 + 4] - values[i * 3 + 1]) * u,
                values[i * 3 + 2] + (values[i * 3 + 5] - values[i * 3 + 2]) * u
            };
        }

        private static float[] SampleUeQuat(int[] frames, float[] values, int f)
        {
            if (frames.Length == 0) return new[] { 0f, 0f, 0f, 1f };
            float[] Key(int k) => NormalizeQuat(new[] { values[k * 4], values[k * 4 + 1], values[k * 4 + 2], values[k * 4 + 3] });
            int i = UeKeyIndex(frames, f);
            if (i < 0) return Key(0);
            if (i >= frames.Length - 1) return Key(frames.Length - 1);
            float u = frames[i + 1] == frames[i] ? 0f : (f - frames[i]) / (float)(frames[i + 1] - frames[i]);
            return Slerp(Key(i), Key(i + 1), u);
        }

        // Last key at or before frame f; -1 when f is before the first key.
        private static int UeKeyIndex(int[] frames, int f)
        {
            if (f < frames[0]) return -1;
            int lo = 0, hi = frames.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (frames[mid] <= f) lo = mid; else hi = mid - 1;
            }
            return lo;
        }
    }
}
