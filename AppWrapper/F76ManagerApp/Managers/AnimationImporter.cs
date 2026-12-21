using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace F76ManagerApp.Managers
{
    /// <summary>
    /// Imports external animation files (.hkx, .glb, .gltf, .bvh, .ueanim, .f76anim.json),
    /// retargets them onto a target Fallout 76 skeleton, evaluates beginner-friendly keyframe poses,
    /// and applies quick animation tweaks (speed, reverse, freeze frame, smooth loop).
    /// </summary>
    public static partial class AnimationImporter
    {
        public static readonly string[] SupportedExtensions =
            { ".hkx", ".glb", ".gltf", ".bvh", ".json", ".ueanim" };

        public sealed class ImportedClip
        {
            public bool Ok { get; init; }
            public string Error { get; init; } = "";
            public string SourceFormat { get; init; } = "";
            public float Duration { get; init; }
            public int MatchedBones { get; init; }
            public int SourceBones { get; init; }
            public List<HkxAnimationReader.QsTransform[]> BoneFrames { get; init; } = new List<HkxAnimationReader.QsTransform[]>();
        }

        public sealed class TweakOptions
        {
            public float Speed { get; set; } = 1f;
            public bool Reverse { get; set; }
            public bool Freeze { get; set; }
            public float FreezeFraction { get; set; } // 0..1
            public bool SmoothLoop { get; set; }
        }

        public sealed class BonePoseDelta
        {
            public int BoneIndex { get; set; }
            /// <summary>Local Euler delta in degrees (X=pitch, Y=roll/bank, Z=yaw).</summary>
            public float Rx { get; set; }
            public float Ry { get; set; }
            public float Rz { get; set; }
            /// <summary>Optional local translation delta in Fallout units.</summary>
            public float Tx { get; set; }
            public float Ty { get; set; }
            public float Tz { get; set; }
        }

        public sealed class KeyframePose
        {
            public float Time { get; set; }
            /// <summary>Outgoing transition curve: "smooth" (default), "linear", "easeIn", "easeOut", or "step".</summary>
            public string Easing { get; set; } = "smooth";
            public List<BonePoseDelta> Bones { get; set; } = new List<BonePoseDelta>();
        }

        public static float ApplyEasing(float raw, string easing)
        {
            float t = Math.Clamp(raw, 0f, 1f);
            return (easing ?? "smooth").ToLowerInvariant() switch
            {
                "linear" => t,
                "easein" or "ease-in" or "in" => t * t * t,
                "easeout" or "ease-out" or "out" => 1f - MathF.Pow(1f - t, 3f),
                "step" or "hold" => t >= 0.9999f ? 1f : 0f,
                _ => t * t * (3f - 2f * t) // smoothstep
            };
        }

        public sealed class BodyPartGroup
        {
            public string Id { get; init; } = "";
            public string Label { get; init; } = "";
            public string Category { get; init; } = "";
            public bool AllowMove { get; init; }
            public int PrimaryBone { get; init; } = -1;
            public int MirrorBone { get; init; } = -1;
            public List<int> Bones { get; init; } = new List<int>();
        }

        /// <summary>
        /// Imports an animation file from disk and retargets it onto the target Fallout 76 skeleton.
        /// </summary>
        public static ImportedClip ImportFile(
            string filePath,
            HkxAnimationReader.EditableClip target,
            Action<string> logger = null)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return Fail("Animation file not found.");
            if (target == null || !target.Ok || target.BoneNames.Count == 0)
                return Fail("Target animation skeleton is not loaded.");

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            try
            {
                if (ext == ".hkx")
                    return ImportHkxBytes(File.ReadAllBytes(filePath), filePath, Path.GetDirectoryName(filePath) ?? "", target, logger);
                if (ext == ".glb" || ext == ".gltf")
                    return ImportGltf(filePath, target, logger);
                if (ext == ".bvh")
                    return ImportBvh(filePath, target, logger);
                if (ext == ".json")
                    return ImportStudioProject(File.ReadAllText(filePath), target);
                if (ext == ".ueanim")
                    return ImportUeAnim(filePath, target, logger);
                return Fail($"Unsupported animation file type '{ext}'. Use HKX, GLB, GLTF, BVH, UEANIM, or F76Anim JSON.");
            }
            catch (Exception ex)
            {
                logger?.Invoke($"[ANIM] Import failed for '{filePath}': {ex.Message}");
                return Fail(ex.Message);
            }
        }

        /// <summary>
        /// Imports another HKX clip (Fallout 76 TAG0 or Fallout 4 hk_2014 packfile, from a BA2 or loose PC file)
        /// and converts/retargets it cleanly onto the target Fallout 76 skeleton.
        /// </summary>
        public static ImportedClip ImportHkxBytes(
            byte[] hkxBytes,
            string entryPath,
            string context,
            HkxAnimationReader.EditableClip target,
            Action<string> logger = null)
        {
            if (hkxBytes == null || hkxBytes.Length < 64)
                return Fail("HKX file is empty or invalid.");

            HkxAnimationReader.EditableClip src = HkxAnimationReader.ReadEditable(
                hkxBytes, entryPath, context, logger, fallbackSkeleton: target);
            if (!src.Ok || src.BoneFrames.Count == 0)
            {
                string reason = string.IsNullOrWhiteSpace(src.Message) ? src.Error.ToString() : src.Message;
                return Fail($"Could not read HKX animation: {reason}");
            }

            string format = src.IsTagfile ? "Fallout 76 HKX" : "Fallout 4 / Havok HKX";

            // Fast path: identical skeleton (or loose FO4/F76 HKX decoded directly onto target skeleton via track names/indices)
            bool identicalSkeleton = src.BoneNames.Count == target.BoneNames.Count;
            if (identicalSkeleton)
            {
                for (int i = 0; i < target.BoneNames.Count; i++)
                {
                    if (!string.Equals(src.BoneNames[i], target.BoneNames[i], StringComparison.OrdinalIgnoreCase))
                    {
                        identicalSkeleton = false;
                        break;
                    }
                }
            }

            if (identicalSkeleton)
            {
                int mappedTracks = src.TrackToBone.Count(b => b >= 0 && b < target.BoneNames.Count);
                var directFrames = new List<HkxAnimationReader.QsTransform[]>(src.BoneFrames.Count);
                for (int f = 0; f < src.BoneFrames.Count; f++)
                {
                    var arr = new HkxAnimationReader.QsTransform[target.BoneNames.Count];
                    for (int b = 0; b < target.BoneNames.Count; b++)
                        arr[b] = src.BoneFrames[f][b].Clone();
                    directFrames.Add(arr);
                }
                return new ImportedClip
                {
                    Ok = true,
                    SourceFormat = src.UsedFallbackSkeleton ? format + " (Direct Track Map)" : format,
                    Duration = src.Duration,
                    MatchedBones = mappedTracks > 0 ? mappedTracks : target.BoneNames.Count,
                    SourceBones = src.TrackCount > 0 ? src.TrackCount : src.BoneNames.Count,
                    BoneFrames = directFrames
                };
            }

            // Different skeleton (e.g. FO4 Deathclaw -> F76 DeathclawPet, or FO4 Human -> F76 Human/Creature)
            return RetargetClip(
                src.BoneNames,
                src.BoneParents,
                src.ReferencePose,
                src.BoneFrames,
                src.Duration,
                target,
                format + " (Retargeted)",
                yUpToZUp: false,
                sameEngineRig: true);
        }

        /// <summary>
        /// Applies quick tweaks (speed, reverse, freeze frame, smooth loop) to a sequence of bone frames.
        /// </summary>
        public static (List<HkxAnimationReader.QsTransform[]> Frames, float Duration) ApplyTweaks(
            IReadOnlyList<HkxAnimationReader.QsTransform[]> sourceFrames,
            float sourceDuration,
            TweakOptions options)
        {
            if (sourceFrames == null || sourceFrames.Count == 0)
                return (new List<HkxAnimationReader.QsTransform[]>(), 0f);

            int boneCount = sourceFrames[0].Length;
            float speed = Math.Clamp(options?.Speed ?? 1f, 0.1f, 8f);
            bool reverse = options?.Reverse ?? false;
            bool freeze = options?.Freeze ?? false;
            float freezeFrac = Math.Clamp(options?.FreezeFraction ?? 0f, 0f, 1f);
            bool smoothLoop = options?.SmoothLoop ?? false;

            if (freeze)
            {
                int pick = Math.Clamp((int)MathF.Round(freezeFrac * Math.Max(0, sourceFrames.Count - 1)), 0, sourceFrames.Count - 1);
                var frameA = CloneFrame(sourceFrames[pick]);
                var frameB = CloneFrame(sourceFrames[pick]);
                float dur = MathF.Max(0.5f, sourceDuration > 0.1f ? sourceDuration : 1f);
                return (new List<HkxAnimationReader.QsTransform[]> { frameA, frameB }, dur);
            }

            var list = new List<HkxAnimationReader.QsTransform[]>(sourceFrames.Count);
            for (int i = 0; i < sourceFrames.Count; i++)
            {
                int idx = reverse ? (sourceFrames.Count - 1 - i) : i;
                list.Add(CloneFrame(sourceFrames[idx]));
            }

            float newDuration = MathF.Max(0.05f, (sourceDuration > 0.01f ? sourceDuration : (list.Count - 1) / 30f) / speed);

            if (smoothLoop && list.Count >= 4)
            {
                int blendFrames = Math.Clamp(list.Count / 6, 2, Math.Min(15, list.Count / 2));
                HkxAnimationReader.QsTransform[] first = list[0];
                for (int k = 0; k < blendFrames; k++)
                {
                    int fIdx = list.Count - blendFrames + k;
                    float t = (k + 1) / (float)blendFrames;
                    float w = t * t * (3f - 2f * t);
                    list[fIdx] = BlendFrames(list[fIdx], first, w, boneCount);
                }
            }

            return (list, newDuration);
        }

        /// <summary>
        /// Evaluates keyframe poses into smooth 30 FPS local bone transforms.
        /// </summary>
        public static (List<HkxAnimationReader.QsTransform[]> Frames, float Duration) EvaluateKeyframes(
            IReadOnlyList<HkxAnimationReader.QsTransform> basePose,
            IReadOnlyList<KeyframePose> keyframes,
            float duration,
            bool smoothLoop = true,
            float fps = 30f)
        {
            int boneCount = basePose.Count;
            duration = Math.Clamp(duration, 0.2f, 30f);
            fps = Math.Clamp(fps, 10f, 60f);

            var sorted = (keyframes ?? Array.Empty<KeyframePose>())
                .OrderBy(k => k.Time)
                .ToList();

            if (sorted.Count == 0)
            {
                sorted.Add(new KeyframePose { Time = 0f });
                sorted.Add(new KeyframePose { Time = duration });
            }

            var kfMaps = new List<(float Time, string Easing, Dictionary<int, BonePoseDelta> Map)>(sorted.Count + 1);
            foreach (KeyframePose kf in sorted)
            {
                var map = new Dictionary<int, BonePoseDelta>();
                if (kf.Bones != null)
                {
                    foreach (BonePoseDelta b in kf.Bones)
                    {
                        if (b != null && b.BoneIndex >= 0 && b.BoneIndex < boneCount)
                            map[b.BoneIndex] = b;
                    }
                }
                kfMaps.Add((Math.Clamp(kf.Time, 0f, duration), string.IsNullOrWhiteSpace(kf.Easing) ? "smooth" : kf.Easing, map));
            }

            if (smoothLoop && kfMaps.Count >= 2 && kfMaps[^1].Time < duration - 0.02f)
            {
                kfMaps.Add((duration, kfMaps[^1].Easing, kfMaps[0].Map));
            }

            int frameCount = Math.Max(2, (int)MathF.Round(duration * fps) + 1);
            var frames = new List<HkxAnimationReader.QsTransform[]>(frameCount);

            for (int f = 0; f < frameCount; f++)
            {
                float time = frameCount > 1 ? (f / (float)(frameCount - 1)) * duration : 0f;

                int i0 = 0;
                int i1 = 0;
                float u = 0f;

                if (time <= kfMaps[0].Time)
                {
                    i0 = i1 = 0;
                }
                else if (time >= kfMaps[^1].Time)
                {
                    i0 = i1 = kfMaps.Count - 1;
                }
                else
                {
                    for (int k = 0; k < kfMaps.Count - 1; k++)
                    {
                        if (time >= kfMaps[k].Time && time <= kfMaps[k + 1].Time)
                        {
                            i0 = k;
                            i1 = k + 1;
                            float span = kfMaps[i1].Time - kfMaps[i0].Time;
                            float raw = span > 1e-5f ? (time - kfMaps[i0].Time) / span : 0f;
                            u = ApplyEasing(raw, kfMaps[i0].Easing);
                            break;
                        }
                    }
                }

                var m0 = kfMaps[i0].Map;
                var m1 = kfMaps[i1].Map;
                var pose = new HkxAnimationReader.QsTransform[boneCount];

                for (int b = 0; b < boneCount; b++)
                {
                    HkxAnimationReader.QsTransform rest = basePose[b].Clone();
                    m0.TryGetValue(b, out BonePoseDelta d0);
                    m1.TryGetValue(b, out BonePoseDelta d1);

                    if (d0 == null && d1 == null)
                    {
                        pose[b] = rest;
                        continue;
                    }

                    float rx0 = d0?.Rx ?? 0f, ry0 = d0?.Ry ?? 0f, rz0 = d0?.Rz ?? 0f;
                    float rx1 = d1?.Rx ?? 0f, ry1 = d1?.Ry ?? 0f, rz1 = d1?.Rz ?? 0f;
                    float tx0 = d0?.Tx ?? 0f, ty0 = d0?.Ty ?? 0f, tz0 = d0?.Tz ?? 0f;
                    float tx1 = d1?.Tx ?? 0f, ty1 = d1?.Ty ?? 0f, tz1 = d1?.Tz ?? 0f;

                    float[] q0 = EulerDegToQuat(rx0, ry0, rz0);
                    float[] q1 = EulerDegToQuat(rx1, ry1, rz1);
                    float[] qDelta = Slerp(q0, q1, u);
                    float[] qFinal = MulQuat(new[] { rest.Rx, rest.Ry, rest.Rz, rest.Rw }, qDelta);

                    rest.Tx += tx0 + (tx1 - tx0) * u;
                    rest.Ty += ty0 + (ty1 - ty0) * u;
                    rest.Tz += tz0 + (tz1 - tz0) * u;
                    rest.Rx = qFinal[0];
                    rest.Ry = qFinal[1];
                    rest.Rz = qFinal[2];
                    rest.Rw = qFinal[3];
                    pose[b] = rest;
                }

                frames.Add(pose);
            }

            return (frames, duration);
        }

        /// <summary>
        /// Automatically detects beginner-friendly body part controls for ANY Fallout 76 skeleton.
        /// </summary>
        public static List<BodyPartGroup> DetectBodyParts(IReadOnlyList<string> boneNames)
        {
            var groups = new List<BodyPartGroup>();
            if (boneNames == null || boneNames.Count == 0) return groups;

            int FindBest(params string[] patterns)
            {
                foreach (string pat in patterns)
                {
                    for (int i = 0; i < boneNames.Count; i++)
                    {
                        if (NormalizeBoneKey(boneNames[i]) == pat) return i;
                    }
                }
                foreach (string pat in patterns)
                {
                    for (int i = 0; i < boneNames.Count; i++)
                    {
                        if (NormalizeBoneKey(boneNames[i]).Contains(pat, StringComparison.Ordinal)) return i;
                    }
                }
                return -1;
            }

            List<int> FindAllContaining(string token)
            {
                var found = new List<int>();
                for (int i = 0; i < boneNames.Count; i++)
                {
                    if (NormalizeBoneKey(boneNames[i]).Contains(token, StringComparison.Ordinal)) found.Add(i);
                }
                return found;
            }

            void AddPart(string id, string label, string category, int primary, int mirror = -1, bool allowMove = false, List<int> extras = null)
            {
                if (primary < 0) return;
                var bones = new List<int> { primary };
                if (extras != null)
                {
                    foreach (int e in extras)
                        if (e >= 0 && !bones.Contains(e)) bones.Add(e);
                }
                groups.Add(new BodyPartGroup
                {
                    Id = id,
                    Label = label,
                    Category = category,
                    AllowMove = allowMove,
                    PrimaryBone = primary,
                    MirrorBone = mirror,
                    Bones = bones
                });
            }

            int com = FindBest("com", "pelvis", "hips", "root");
            int pelvis = FindBest("pelvis", "hips");
            int spine1 = FindBest("spine1", "spine01", "spine", "torso");
            int chest = FindBest("chest", "spine2", "spine02", "upperchest");
            int neck = FindBest("neck", "neck1", "neck01");
            int head = FindBest("head");

            int lClav = FindBest("larmcollarbone", "larmclavicle", "lclavicle", "leftshoulder", "lshoulder");
            int rClav = FindBest("rarmcollarbone", "rarmclavicle", "rclavicle", "rightshoulder", "rshoulder");
            int lUpper = FindBest("larmupperarm", "lupperarm", "leftarm", "larm", "upperarml");
            int rUpper = FindBest("rarmupperarm", "rupperarm", "rightarm", "rarm", "upperarmr");
            int lFore = FindBest("larmforearm1", "larmforearm", "lforearm", "leftforearm", "lelbow");
            int rFore = FindBest("rarmforearm1", "rarmforearm", "rforearm", "rightforearm", "relbow");
            int lHand = FindBest("larmhand", "lhand", "lefthand", "lwrist");
            int rHand = FindBest("rarmhand", "rhand", "righthand", "rwrist");

            int lThigh = FindBest("llegthigh", "lthigh", "leftupleg", "lhip", "thighl");
            int rThigh = FindBest("rlegthigh", "rthigh", "rightupleg", "rhip", "thighr");
            int lCalf = FindBest("llegcalf", "lcalf", "leftleg", "lknee", "calfl");
            int rCalf = FindBest("rlegcalf", "rcalf", "rightleg", "rknee", "calfr");
            int lFoot = FindBest("llegfoot", "lfoot", "leftfoot", "lankle");
            int rFoot = FindBest("rlegfoot", "rfoot", "rightfoot", "rankle");

            AddPart("body", "Whole Body", "core", com, -1, allowMove: true);
            if (pelvis >= 0 && pelvis != com) AddPart("hips", "Hips", "core", pelvis, -1, allowMove: true);
            AddPart("spine", "Waist / Spine", "core", spine1);
            if (chest >= 0 && chest != spine1) AddPart("chest", "Chest", "core", chest);
            AddPart("neck", "Neck", "head", neck);
            AddPart("head", "Head", "head", head);

            AddPart("l_shoulder", "Left Shoulder", "arms", lClav, rClav);
            AddPart("r_shoulder", "Right Shoulder", "arms", rClav, lClav);
            AddPart("l_arm", "Left Arm", "arms", lUpper, rUpper);
            AddPart("r_arm", "Right Arm", "arms", rUpper, lUpper);
            AddPart("l_forearm", "Left Elbow", "arms", lFore, rFore);
            AddPart("r_forearm", "Right Elbow", "arms", rFore, lFore);
            AddPart("l_hand", "Left Hand", "arms", lHand, rHand);
            AddPart("r_hand", "Right Hand", "arms", rHand, lHand);

            AddPart("l_thigh", "Left Leg", "legs", lThigh, rThigh);
            AddPart("r_thigh", "Right Leg", "legs", rThigh, lThigh);
            AddPart("l_calf", "Left Knee", "legs", lCalf, rCalf);
            AddPart("r_calf", "Right Knee", "legs", rCalf, lCalf);
            AddPart("l_foot", "Left Foot", "legs", lFoot, rFoot);
            AddPart("r_foot", "Right Foot", "legs", rFoot, lFoot);

            List<int> tailBones = FindAllContaining("tail");
            if (tailBones.Count > 0)
                AddPart("tail", "Tail", "extra", tailBones[0], -1, false, tailBones);

            List<int> jawBones = FindAllContaining("jaw");
            if (jawBones.Count > 0)
                AddPart("jaw", "Jaw / Mouth", "head", jawBones[0]);

            return groups;
        }

        // =========================================================================
        // Studio Project JSON Importer (.f76anim.json)
        // =========================================================================

        private static ImportedClip ImportStudioProject(string jsonText, HkxAnimationReader.EditableClip target)
        {
            using var doc = JsonDocument.Parse(jsonText);
            JsonElement root = doc.RootElement;
            float duration = root.TryGetProperty("duration", out var dEl) && dEl.TryGetSingle(out float dVal) ? dVal : 2f;
            bool smoothLoop = !root.TryGetProperty("smoothLoop", out var lEl) || lEl.ValueKind != JsonValueKind.False;

            var nameToIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < target.BoneNames.Count; i++)
            {
                if (!string.IsNullOrEmpty(target.BoneNames[i]) && !nameToIdx.ContainsKey(target.BoneNames[i]))
                    nameToIdx[target.BoneNames[i]] = i;
            }

            var keyframes = new List<KeyframePose>();
            var matched = new HashSet<int>();
            int sourceBones = 0;

            if (root.TryGetProperty("keyframes", out var kfArr) && kfArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement kfEl in kfArr.EnumerateArray())
                {
                    var kf = new KeyframePose
                    {
                        Time = kfEl.TryGetProperty("time", out var tEl) && tEl.TryGetSingle(out float tVal) ? tVal : 0f,
                        Easing = kfEl.TryGetProperty("easing", out var eEl) && eEl.ValueKind == JsonValueKind.String ? (eEl.GetString() ?? "smooth") : "smooth"
                    };
                    if (kfEl.TryGetProperty("bones", out var bArr) && bArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement bEl in bArr.EnumerateArray())
                        {
                            sourceBones++;
                            int boneIdx = -1;
                            if (bEl.TryGetProperty("boneName", out var bnEl) && bnEl.ValueKind == JsonValueKind.String)
                            {
                                string bn = bnEl.GetString() ?? "";
                                if (!nameToIdx.TryGetValue(bn, out boneIdx))
                                    boneIdx = FindSemanticBoneMatch(bn, target.BoneNames);
                            }
                            if (boneIdx < 0 && bEl.TryGetProperty("boneIndex", out var biEl) && biEl.TryGetInt32(out int idx)
                                && idx >= 0 && idx < target.BoneNames.Count)
                            {
                                boneIdx = idx;
                            }
                            if (boneIdx < 0) continue;

                            matched.Add(boneIdx);
                            kf.Bones.Add(new BonePoseDelta
                            {
                                BoneIndex = boneIdx,
                                Rx = bEl.TryGetProperty("rx", out var rx) && rx.TryGetSingle(out float vrx) ? vrx : 0f,
                                Ry = bEl.TryGetProperty("ry", out var ry) && ry.TryGetSingle(out float vry) ? vry : 0f,
                                Rz = bEl.TryGetProperty("rz", out var rz) && rz.TryGetSingle(out float vrz) ? vrz : 0f,
                                Tx = bEl.TryGetProperty("tx", out var tx) && tx.TryGetSingle(out float vtx) ? vtx : 0f,
                                Ty = bEl.TryGetProperty("ty", out var ty) && ty.TryGetSingle(out float vty) ? vty : 0f,
                                Tz = bEl.TryGetProperty("tz", out var tz) && tz.TryGetSingle(out float vtz) ? vtz : 0f
                            });
                        }
                    }
                    keyframes.Add(kf);
                }
            }

            if (keyframes.Count == 0)
                return Fail("Animation project JSON contains no keyframes.");

            var basePose = target.BoneFrames.Count > 0 ? target.BoneFrames[0] : target.ReferencePose.ToArray();
            var (frames, finalDur) = EvaluateKeyframes(basePose, keyframes, duration, smoothLoop);

            return new ImportedClip
            {
                Ok = true,
                SourceFormat = "F76 Animation Project",
                Duration = finalDur,
                MatchedBones = matched.Count,
                SourceBones = Math.Max(matched.Count, sourceBones),
                BoneFrames = frames
            };
        }

        // =========================================================================
        // glTF 2.0 / GLB Importer (Mixamo, Blender, Sketchfab, Unity)
        // =========================================================================

        private static ImportedClip ImportGltf(string filePath, HkxAnimationReader.EditableClip target, Action<string> logger)
        {
            string jsonText;
            byte[] glbBin = null;

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".glb")
            {
                byte[] raw = File.ReadAllBytes(filePath);
                if (raw.Length < 20 || BitConverter.ToUInt32(raw, 0) != 0x46546C67u)
                    return Fail("Not a valid GLB binary file.");

                int offset = 12;
                string jsonChunk = null;
                while (offset + 8 <= raw.Length)
                {
                    int chunkLen = (int)BitConverter.ToUInt32(raw, offset);
                    uint chunkType = BitConverter.ToUInt32(raw, offset + 4);
                    offset += 8;
                    if (chunkLen < 0 || offset + chunkLen > raw.Length) break;
                    if (chunkType == 0x4E4F534Au)
                        jsonChunk = Encoding.UTF8.GetString(raw, offset, chunkLen);
                    else if (chunkType == 0x004E4942u)
                    {
                        glbBin = new byte[chunkLen];
                        Buffer.BlockCopy(raw, offset, glbBin, 0, chunkLen);
                    }
                    offset += chunkLen;
                }
                if (string.IsNullOrEmpty(jsonChunk))
                    return Fail("GLB file is missing its JSON header.");
                jsonText = jsonChunk;
            }
            else
            {
                jsonText = File.ReadAllText(filePath);
            }

            using var doc = JsonDocument.Parse(jsonText);
            JsonElement root = doc.RootElement;

            if (!root.TryGetProperty("animations", out var animsEl) || animsEl.ValueKind != JsonValueKind.Array || animsEl.GetArrayLength() == 0)
                return Fail("This GLB/GLTF file does not contain any animations.");
            if (!root.TryGetProperty("nodes", out var nodesEl) || nodesEl.ValueKind != JsonValueKind.Array)
                return Fail("This GLB/GLTF file does not contain a skeleton/node hierarchy.");

            var buffers = new List<byte[]>();
            string baseDir = Path.GetDirectoryName(filePath) ?? "";
            if (root.TryGetProperty("buffers", out var bufsEl) && bufsEl.ValueKind == JsonValueKind.Array)
            {
                int bufIdx = 0;
                foreach (JsonElement buf in bufsEl.EnumerateArray())
                {
                    if (buf.TryGetProperty("uri", out var uriEl) && uriEl.ValueKind == JsonValueKind.String)
                    {
                        string uri = uriEl.GetString() ?? "";
                        if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                        {
                            int comma = uri.IndexOf(',');
                            buffers.Add(comma >= 0 ? Convert.FromBase64String(uri[(comma + 1)..]) : Array.Empty<byte>());
                        }
                        else
                        {
                            string binPath = Path.Combine(baseDir, Uri.UnescapeDataString(uri));
                            buffers.Add(File.Exists(binPath) ? File.ReadAllBytes(binPath) : Array.Empty<byte>());
                        }
                    }
                    else if (bufIdx == 0 && glbBin != null)
                    {
                        buffers.Add(glbBin);
                    }
                    else
                    {
                        buffers.Add(Array.Empty<byte>());
                    }
                    bufIdx++;
                }
            }
            else if (glbBin != null)
            {
                buffers.Add(glbBin);
            }

            var bufferViews = root.TryGetProperty("bufferViews", out var bvEl) ? bvEl.EnumerateArray().ToList() : new List<JsonElement>();
            var accessors = root.TryGetProperty("accessors", out var accEl) ? accEl.EnumerateArray().ToList() : new List<JsonElement>();

            float[] ReadAccessorFloats(int accIndex, out int comps)
            {
                comps = 1;
                if (accIndex < 0 || accIndex >= accessors.Count) return Array.Empty<float>();
                JsonElement acc = accessors[accIndex];
                int count = acc.GetProperty("count").GetInt32();
                int compType = acc.GetProperty("componentType").GetInt32();
                string typeStr = acc.GetProperty("type").GetString() ?? "SCALAR";
                comps = typeStr switch
                {
                    "VEC2" => 2,
                    "VEC3" => 3,
                    "VEC4" => 4,
                    "MAT4" => 16,
                    _ => 1
                };
                if (!acc.TryGetProperty("bufferView", out var bvIdxEl)) return new float[count * comps];
                int bvIdx = bvIdxEl.GetInt32();
                if (bvIdx < 0 || bvIdx >= bufferViews.Count) return new float[count * comps];

                JsonElement bv = bufferViews[bvIdx];
                int bufIndex = bv.GetProperty("buffer").GetInt32();
                if (bufIndex < 0 || bufIndex >= buffers.Count) return new float[count * comps];
                byte[] buf = buffers[bufIndex];

                int bvOffset = bv.TryGetProperty("byteOffset", out var bvo) ? bvo.GetInt32() : 0;
                int accOffset = acc.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
                int compSize = compType switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => 4 };
                int stride = bv.TryGetProperty("byteStride", out var st) ? st.GetInt32() : comps * compSize;
                bool normalized = acc.TryGetProperty("normalized", out var nEl) && nEl.ValueKind == JsonValueKind.True;

                var result = new float[count * comps];
                for (int i = 0; i < count; i++)
                {
                    int row = bvOffset + accOffset + i * stride;
                    for (int c = 0; c < comps; c++)
                    {
                        int p = row + c * compSize;
                        if (p + compSize > buf.Length) continue;
                        result[i * comps + c] = compType switch
                        {
                            5126 => BitConverter.ToSingle(buf, p),
                            5120 => normalized ? Math.Max(-1f, (sbyte)buf[p] / 127f) : (sbyte)buf[p],
                            5121 => normalized ? buf[p] / 255f : buf[p],
                            5122 => normalized ? Math.Max(-1f, BitConverter.ToInt16(buf, p) / 32767f) : BitConverter.ToInt16(buf, p),
                            5123 => normalized ? BitConverter.ToUInt16(buf, p) / 65535f : BitConverter.ToUInt16(buf, p),
                            _ => 0f
                        };
                    }
                }
                return result;
            }

            // Read node names, parent hierarchy, and rest TRS (supporting both TRS and 4x4 matrix!)
            int nodeCount = nodesEl.GetArrayLength();
            var nodeNames = new List<string>(nodeCount);
            var nodeParents = Enumerable.Repeat(-1, nodeCount).ToList();
            var nodeRest = new List<HkxAnimationReader.QsTransform>(nodeCount);

            int idxNode = 0;
            foreach (JsonElement node in nodesEl.EnumerateArray())
            {
                nodeNames.Add(node.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "");
                if (node.TryGetProperty("children", out var chArr) && chArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement chIdxEl in chArr.EnumerateArray())
                    {
                        int ci = chIdxEl.GetInt32();
                        if (ci >= 0 && ci < nodeCount) nodeParents[ci] = idxNode;
                    }
                }

                var qs = new HkxAnimationReader.QsTransform();
                if (node.TryGetProperty("matrix", out var matEl) && matEl.ValueKind == JsonValueKind.Array && matEl.GetArrayLength() >= 16)
                {
                    var m = new float[16];
                    for (int k = 0; k < 16; k++) m[k] = matEl[k].GetSingle();
                    DecomposeColumnMajorMat4(m, qs);
                }
                else
                {
                    if (node.TryGetProperty("translation", out var tEl) && tEl.ValueKind == JsonValueKind.Array && tEl.GetArrayLength() >= 3)
                    {
                        qs.Tx = tEl[0].GetSingle(); qs.Ty = tEl[1].GetSingle(); qs.Tz = tEl[2].GetSingle();
                    }
                    if (node.TryGetProperty("rotation", out var rEl) && rEl.ValueKind == JsonValueKind.Array && rEl.GetArrayLength() >= 4)
                    {
                        float[] q = NormalizeQuat(new[] { rEl[0].GetSingle(), rEl[1].GetSingle(), rEl[2].GetSingle(), rEl[3].GetSingle() });
                        qs.Rx = q[0]; qs.Ry = q[1]; qs.Rz = q[2]; qs.Rw = q[3];
                    }
                    if (node.TryGetProperty("scale", out var sEl) && sEl.ValueKind == JsonValueKind.Array && sEl.GetArrayLength() >= 3)
                    {
                        qs.Sx = sEl[0].GetSingle(); qs.Sy = sEl[1].GetSingle(); qs.Sz = sEl[2].GetSingle();
                    }
                }
                nodeRest.Add(qs);
                idxNode++;
            }

            JsonElement chosenAnim = animsEl[0];
            int maxChannels = 0;
            foreach (JsonElement a in animsEl.EnumerateArray())
            {
                int chCount = a.TryGetProperty("channels", out var ch) && ch.ValueKind == JsonValueKind.Array ? ch.GetArrayLength() : 0;
                if (chCount > maxChannels) { maxChannels = chCount; chosenAnim = a; }
            }

            var samplersEl = chosenAnim.GetProperty("samplers").EnumerateArray().ToList();
            var channelsEl = chosenAnim.GetProperty("channels").EnumerateArray().ToList();

            var rotChannels = new Dictionary<int, (float[] Times, float[] Values, bool Step)>();
            var posChannels = new Dictionary<int, (float[] Times, float[] Values, bool Step)>();
            float maxTime = 0f;

            foreach (JsonElement ch in channelsEl)
            {
                if (!ch.TryGetProperty("target", out var tgtEl) || !tgtEl.TryGetProperty("node", out var nIdxEl)) continue;
                int nodeIdx = nIdxEl.GetInt32();
                if (nodeIdx < 0 || nodeIdx >= nodeCount) continue;
                string path = tgtEl.TryGetProperty("path", out var pEl) ? (pEl.GetString() ?? "") : "";
                int sampIdx = ch.GetProperty("sampler").GetInt32();
                if (sampIdx < 0 || sampIdx >= samplersEl.Count) continue;

                JsonElement samp = samplersEl[sampIdx];
                string interp = samp.TryGetProperty("interpolation", out var iEl) ? (iEl.GetString() ?? "LINEAR") : "LINEAR";
                bool isStep = string.Equals(interp, "STEP", StringComparison.OrdinalIgnoreCase);

                float[] times = ReadAccessorFloats(samp.GetProperty("input").GetInt32(), out _);
                float[] values = ReadAccessorFloats(samp.GetProperty("output").GetInt32(), out int comps);
                if (times.Length == 0 || values.Length == 0) continue;

                if (string.Equals(interp, "CUBICSPLINE", StringComparison.OrdinalIgnoreCase) && values.Length >= times.Length * comps * 3)
                {
                    var compacted = new float[times.Length * comps];
                    for (int k = 0; k < times.Length; k++)
                        Array.Copy(values, (k * 3 + 1) * comps, compacted, k * comps, comps);
                    values = compacted;
                }

                float lastT = times[^1];
                if (lastT > maxTime) maxTime = lastT;

                if (path == "rotation" && comps == 4)
                    rotChannels[nodeIdx] = (times, values, isStep);
                else if (path == "translation" && comps == 3)
                    posChannels[nodeIdx] = (times, values, isStep);
            }

            if (rotChannels.Count == 0 && posChannels.Count == 0)
                return Fail("No bone rotation or translation channels found in this GLB/GLTF animation.");

            float duration = Math.Clamp(maxTime, 0.1f, 60f);
            int frameCount = Math.Max(2, (int)MathF.Round(duration * 30f) + 1);
            var srcFrames = new List<HkxAnimationReader.QsTransform[]>(frameCount);

            for (int f = 0; f < frameCount; f++)
            {
                float t = frameCount > 1 ? (f / (float)(frameCount - 1)) * duration : 0f;
                var frame = new HkxAnimationReader.QsTransform[nodeCount];
                for (int n = 0; n < nodeCount; n++)
                {
                    HkxAnimationReader.QsTransform qs = nodeRest[n].Clone();
                    if (posChannels.TryGetValue(n, out var pc))
                    {
                        float[] v = SampleTrackVec3(pc.Times, pc.Values, pc.Step, t);
                        qs.Tx = v[0]; qs.Ty = v[1]; qs.Tz = v[2];
                    }
                    if (rotChannels.TryGetValue(n, out var rc))
                    {
                        float[] q = SampleTrackQuat(rc.Times, rc.Values, rc.Step, t);
                        qs.Rx = q[0]; qs.Ry = q[1]; qs.Rz = q[2]; qs.Rw = q[3];
                    }
                    frame[n] = qs;
                }
                srcFrames.Add(frame);
            }

            return RetargetClip(nodeNames, nodeParents, nodeRest, srcFrames, duration, target, "GLB / glTF (Retargeted)", yUpToZUp: true, sameEngineRig: false);
        }

        private static void DecomposeColumnMajorMat4(float[] m, HkxAnimationReader.QsTransform qs)
        {
            qs.Tx = m[12]; qs.Ty = m[13]; qs.Tz = m[14];
            float sx = MathF.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2]);
            float sy = MathF.Sqrt(m[4] * m[4] + m[5] * m[5] + m[6] * m[6]);
            float sz = MathF.Sqrt(m[8] * m[8] + m[9] * m[9] + m[10] * m[10]);
            if (sx < 1e-6f) sx = 1f;
            if (sy < 1e-6f) sy = 1f;
            if (sz < 1e-6f) sz = 1f;
            qs.Sx = sx; qs.Sy = sy; qs.Sz = sz;

            float m00 = m[0] / sx, m10 = m[1] / sx, m20 = m[2] / sx;
            float m01 = m[4] / sy, m11 = m[5] / sy, m21 = m[6] / sy;
            float m02 = m[8] / sz, m12 = m[9] / sz, m22 = m[10] / sz;

            float trace = m00 + m11 + m22;
            float qx, qy, qz, qw;
            if (trace > 0f)
            {
                float s = MathF.Sqrt(trace + 1f) * 2f;
                qw = 0.25f * s; qx = (m21 - m12) / s; qy = (m02 - m20) / s; qz = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
                qw = (m21 - m12) / s; qx = 0.25f * s; qy = (m01 + m10) / s; qz = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
                qw = (m02 - m20) / s; qx = (m01 + m10) / s; qy = 0.25f * s; qz = (m12 + m21) / s;
            }
            else
            {
                float s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
                qw = (m10 - m01) / s; qx = (m02 + m20) / s; qy = (m12 + m21) / s; qz = 0.25f * s;
            }
            float[] q = NormalizeQuat(new[] { qx, qy, qz, qw });
            qs.Rx = q[0]; qs.Ry = q[1]; qs.Rz = q[2]; qs.Rw = q[3];
        }

        // =========================================================================
        // BVH Motion Capture Importer (.bvh)
        // =========================================================================

        private static ImportedClip ImportBvh(string filePath, HkxAnimationReader.EditableClip target, Action<string> logger)
        {
            string[] lines = File.ReadAllLines(filePath);
            var jointNames = new List<string>();
            var jointParents = new List<int>();
            var jointChannels = new List<string[]>();
            var jointRest = new List<HkxAnimationReader.QsTransform>();
            var parentStack = new Stack<int>();

            int lineIdx = 0;
            bool inEndSite = false;
            int endDepth = 0;
            int pendingJoint = -1;

            while (lineIdx < lines.Length)
            {
                string line = lines[lineIdx++].Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.Equals("MOTION", StringComparison.OrdinalIgnoreCase)) break;

                if (inEndSite)
                {
                    if (line.Contains('{')) endDepth++;
                    if (line.Contains('}')) { endDepth--; if (endDepth <= 0) inEndSite = false; }
                    continue;
                }

                if (line.StartsWith("End Site", StringComparison.OrdinalIgnoreCase))
                {
                    inEndSite = true;
                    endDepth = line.Contains('{') ? 1 : 0;
                    continue;
                }

                if (line.StartsWith("ROOT ", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("JOINT ", StringComparison.OrdinalIgnoreCase))
                {
                    string name = line.Substring(line.IndexOf(' ') + 1).Trim();
                    int parent = parentStack.Count > 0 ? parentStack.Peek() : -1;
                    pendingJoint = jointNames.Count;
                    jointNames.Add(name);
                    jointParents.Add(parent);
                    jointChannels.Add(Array.Empty<string>());
                    jointRest.Add(new HkxAnimationReader.QsTransform());
                    if (line.Contains('{')) { parentStack.Push(pendingJoint); pendingJoint = -1; }
                }
                else if (line == "{")
                {
                    if (pendingJoint >= 0) { parentStack.Push(pendingJoint); pendingJoint = -1; }
                }
                else if (line == "}")
                {
                    if (parentStack.Count > 0) parentStack.Pop();
                }
                else if (line.StartsWith("CHANNELS ", StringComparison.OrdinalIgnoreCase) && jointChannels.Count > 0)
                {
                    string[] parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int count))
                    {
                        var ch = new string[Math.Min(count, parts.Length - 2)];
                        for (int i = 0; i < ch.Length; i++) ch[i] = parts[i + 2];
                        jointChannels[^1] = ch;
                    }
                }
            }

            if (jointNames.Count == 0)
                return Fail("BVH file contains no skeleton joints.");

            int bvhFrames = 0;
            float frameTime = 1f / 30f;
            while (lineIdx < lines.Length)
            {
                string line = lines[lineIdx].Trim();
                if (line.StartsWith("Frames:", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(line.Substring(7).Trim(), out bvhFrames);
                    lineIdx++;
                }
                else if (line.StartsWith("Frame Time:", StringComparison.OrdinalIgnoreCase))
                {
                    float.TryParse(line.Substring(11).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out frameTime);
                    lineIdx++;
                    break;
                }
                else if (string.IsNullOrEmpty(line))
                {
                    lineIdx++;
                }
                else break;
            }

            if (frameTime <= 1e-5f) frameTime = 1f / 30f;
            var srcFrames = new List<HkxAnimationReader.QsTransform[]>();

            for (; lineIdx < lines.Length && (bvhFrames <= 0 || srcFrames.Count < bvhFrames); lineIdx++)
            {
                string line = lines[lineIdx].Trim();
                if (string.IsNullOrEmpty(line)) continue;
                string[] tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                int tok = 0;
                var frame = new HkxAnimationReader.QsTransform[jointNames.Count];

                for (int j = 0; j < jointNames.Count; j++)
                {
                    var qs = new HkxAnimationReader.QsTransform();
                    float[] q = { 0f, 0f, 0f, 1f };
                    foreach (string ch in jointChannels[j])
                    {
                        if (tok >= tokens.Length) break;
                        float val = float.TryParse(tokens[tok++], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : 0f;
                        string c = ch.ToLowerInvariant();
                        if (c == "xposition") qs.Tx = val;
                        else if (c == "yposition") qs.Ty = val;
                        else if (c == "zposition") qs.Tz = val;
                        else if (c == "xrotation") q = MulQuat(q, AxisAngle(1, 0, 0, val * MathF.PI / 180f));
                        else if (c == "yrotation") q = MulQuat(q, AxisAngle(0, 1, 0, val * MathF.PI / 180f));
                        else if (c == "zrotation") q = MulQuat(q, AxisAngle(0, 0, 1, val * MathF.PI / 180f));
                    }
                    qs.Rx = q[0]; qs.Ry = q[1]; qs.Rz = q[2]; qs.Rw = q[3];
                    frame[j] = qs;
                }
                srcFrames.Add(frame);
            }

            if (srcFrames.Count == 0)
                return Fail("BVH file contains no motion frames.");

            float duration = MathF.Max(0.1f, (srcFrames.Count - 1) * frameTime);
            if (srcFrames.Count > 2 && frameTime < 1f / 45f)
            {
                int targetCount = Math.Clamp((int)MathF.Round(duration * 30f) + 1, 2, 1800);
                var resampled = new List<HkxAnimationReader.QsTransform[]>(targetCount);
                for (int f = 0; f < targetCount; f++)
                {
                    int srcIdx = Math.Clamp((int)MathF.Round(f * (srcFrames.Count - 1f) / (targetCount - 1f)), 0, srcFrames.Count - 1);
                    resampled.Add(srcFrames[srcIdx]);
                }
                srcFrames = resampled;
            }

            return RetargetClip(jointNames, jointParents, jointRest, srcFrames, duration, target, "BVH Motion Capture (Retargeted)", yUpToZUp: true, sameEngineRig: false);
        }

        // =========================================================================
        // Smart Bone Retargeter (Direct Fallout Rig Copy + World-Space Retargeting)
        // =========================================================================

        private static ImportedClip RetargetClip(
            IReadOnlyList<string> srcNames,
            IReadOnlyList<int> srcParents,
            IReadOnlyList<HkxAnimationReader.QsTransform> srcRest,
            IReadOnlyList<HkxAnimationReader.QsTransform[]> srcFrames,
            float duration,
            HkxAnimationReader.EditableClip target,
            string formatLabel,
            bool yUpToZUp,
            bool sameEngineRig)
        {
            int targetCount = target.BoneNames.Count;
            int srcCount = srcNames.Count;
            var targetToSrc = new int[targetCount];
            Array.Fill(targetToSrc, -1);

            var usedSrc = new HashSet<int>();
            int matched = 0;
            int exactNameMatches = 0;

            // Pass 1: exact (case-insensitive) match
            for (int t = 0; t < targetCount; t++)
            {
                string tn = target.BoneNames[t];
                for (int s = 0; s < srcCount; s++)
                {
                    if (usedSrc.Contains(s)) continue;
                    if (string.Equals(tn, srcNames[s], StringComparison.OrdinalIgnoreCase))
                    {
                        targetToSrc[t] = s;
                        usedSrc.Add(s);
                        matched++;
                        exactNameMatches++;
                        break;
                    }
                }
            }

            // Pass 2: normalized / canonical semantic match (Mixamo, Rigify, Unity, FO4 <-> F76)
            var srcCanonical = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int s = 0; s < srcCount; s++)
            {
                if (usedSrc.Contains(s)) continue;
                string c = CanonicalBoneId(srcNames[s]);
                if (!string.IsNullOrEmpty(c) && !srcCanonical.ContainsKey(c))
                    srcCanonical[c] = s;
            }

            for (int t = 0; t < targetCount; t++)
            {
                if (targetToSrc[t] >= 0) continue;
                string c = CanonicalBoneId(target.BoneNames[t]);
                if (!string.IsNullOrEmpty(c) && srcCanonical.TryGetValue(c, out int sIdx) && !usedSrc.Contains(sIdx))
                {
                    targetToSrc[t] = sIdx;
                    usedSrc.Add(sIdx);
                    matched++;
                }
            }

            if (matched == 0)
                return Fail("None of the bones in this file matched the target Fallout 76 skeleton.");

            // Check if this is a compatible Fallout rig (e.g. FO4 Deathclaw <-> F76 Deathclaw/DeathclawPet, FO4 Human <-> F76 Human)
            int alignedRestCount = 0;
            for (int t = 0; t < targetCount; t++)
            {
                int s = targetToSrc[t];
                if (s < 0 || s >= srcRest.Count || t >= target.ReferencePose.Count) continue;
                var sr = srcRest[s];
                var tr = target.ReferencePose[t];
                float dot = MathF.Abs(sr.Rx * tr.Rx + sr.Ry * tr.Ry + sr.Rz * tr.Rz + sr.Rw * tr.Rw);
                if (dot > 0.92f) alignedRestCount++;
            }
            bool directCompatibleFalloutRig = sameEngineRig && exactNameMatches >= Math.Min(12, targetCount / 2) && alignedRestCount >= matched * 0.65f;

            // Always start from target.ReferencePose (neutral skeleton rest pose — NEVER a sitting/mid-action frame 0!)
            var dstRest = new HkxAnimationReader.QsTransform[targetCount];
            for (int t = 0; t < targetCount; t++)
                dstRest[t] = t < target.ReferencePose.Count ? target.ReferencePose[t].Clone() : new HkxAnimationReader.QsTransform();

            var outFrames = new List<HkxAnimationReader.QsTransform[]>(srcFrames.Count);

            if (directCompatibleFalloutRig)
            {
                // Exact Fallout-to-Fallout transfer: copy local bone transforms directly for every matched bone!
                for (int f = 0; f < srcFrames.Count; f++)
                {
                    var frame = new HkxAnimationReader.QsTransform[targetCount];
                    for (int t = 0; t < targetCount; t++)
                    {
                        int s = targetToSrc[t];
                        if (s >= 0 && s < srcFrames[f].Length)
                        {
                            var sf = srcFrames[f][s];
                            var dst = dstRest[t].Clone();
                            if (sf.HasT) { dst.Tx = sf.Tx; dst.Ty = sf.Ty; dst.Tz = sf.Tz; }
                            if (sf.HasR) { dst.Rx = sf.Rx; dst.Ry = sf.Ry; dst.Rz = sf.Rz; dst.Rw = sf.Rw; }
                            if (sf.HasS) { dst.Sx = sf.Sx; dst.Sy = sf.Sy; dst.Sz = sf.Sz; }
                            frame[t] = dst;
                        }
                        else
                        {
                            frame[t] = dstRest[t].Clone();
                        }
                    }
                    outFrames.Add(frame);
                }

                return new ImportedClip
                {
                    Ok = true,
                    SourceFormat = formatLabel,
                    Duration = duration,
                    MatchedBones = matched,
                    SourceBones = srcCount,
                    BoneFrames = outFrames
                };
            }

            // World-space delta retargeting (axis-convention invariant for Mixamo GLB, Blender GLTF, BVH, & cross-species HKX!)
            float[][] srcRestWorld = ComputeWorldRotations(srcRest, srcParents);
            float[][] dstRestWorld = ComputeWorldRotations(dstRest, target.BoneParents);

            // Orthogonal Y-up (+Y up, +Z fwd, +X left) -> Fallout Z-up (+Z up, +Y fwd, -X left) basis rotation:
            // 180 deg around (0, 1, 1)/sqrt(2) => q_C = (0, 0.70710678, 0.70710678, 0)
            float[] qC = { 0f, 0.70710678f, 0.70710678f, 0f };
            float[] qCInv = ConjQuat(qC);

            int rootMotionTarget = -1;
            for (int t = 0; t < targetCount; t++)
            {
                string c = CanonicalBoneId(target.BoneNames[t]);
                if (c == "com" || c == "hips") { rootMotionTarget = t; break; }
            }

            for (int f = 0; f < srcFrames.Count; f++)
            {
                float[][] srcAnimWorld = ComputeWorldRotations(srcFrames[f], srcParents);
                var dstWorld = new float[targetCount][];
                var frame = new HkxAnimationReader.QsTransform[targetCount];

                for (int t = 0; t < targetCount; t++)
                {
                    int parent = t < target.BoneParents.Count ? target.BoneParents[t] : -1;
                    float[] parentWorld = (parent >= 0 && parent < t && dstWorld[parent] != null)
                        ? dstWorld[parent]
                        : new[] { 0f, 0f, 0f, 1f };

                    HkxAnimationReader.QsTransform dst = dstRest[t].Clone();
                    int s = targetToSrc[t];
                    if (s >= 0 && s < srcAnimWorld.Length && s < srcRestWorld.Length)
                    {
                        // World-space delta in source space: dW = R_srcAnimWorld * inv(R_srcRestWorld)
                        float[] dW = MulQuat(srcAnimWorld[s], ConjQuat(srcRestWorld[s]));
                        if (yUpToZUp)
                            dW = MulQuat(MulQuat(qC, dW), qCInv);

                        float[] desiredWorld = MulQuat(dW, dstRestWorld[t]);
                        float[] localQ = MulQuat(ConjQuat(parentWorld), desiredWorld);
                        dst.Rx = localQ[0]; dst.Ry = localQ[1]; dst.Rz = localQ[2]; dst.Rw = localQ[3];
                        dstWorld[t] = desiredWorld;

                        if (t == rootMotionTarget && s < srcFrames[f].Length && s < srcRest.Count)
                        {
                            var sf = srcFrames[f][s];
                            var sr = srcRest[s];
                            float dx = sf.Tx - sr.Tx;
                            float dy = sf.Ty - sr.Ty;
                            float dz = sf.Tz - sr.Tz;
                            if (yUpToZUp)
                            {
                                float scale = (MathF.Abs(dx) + MathF.Abs(dy) + MathF.Abs(dz)) < 4f ? 60f : 1f;
                                dst.Tx += -dx * scale;
                                dst.Ty += dz * scale;
                                dst.Tz += dy * scale;
                            }
                            else
                            {
                                dst.Tx += dx; dst.Ty += dy; dst.Tz += dz;
                            }
                        }
                    }
                    else
                    {
                        // Unmatched bone keeps its rest local orientation relative to its animated parent
                        dstWorld[t] = MulQuat(parentWorld, new[] { dst.Rx, dst.Ry, dst.Rz, dst.Rw });
                    }
                    frame[t] = dst;
                }
                outFrames.Add(frame);
            }

            return new ImportedClip
            {
                Ok = true,
                SourceFormat = formatLabel,
                Duration = duration,
                MatchedBones = matched,
                SourceBones = srcCount,
                BoneFrames = outFrames
            };
        }

        private static float[][] ComputeWorldRotations(IReadOnlyList<HkxAnimationReader.QsTransform> locals, IReadOnlyList<int> parents)
        {
            int n = locals.Count;
            var world = new float[n][];
            var state = new byte[n]; // 0=unvisited, 1=visiting, 2=done

            float[] Resolve(int i)
            {
                if (state[i] == 2) return world[i];
                if (state[i] == 1) return new[] { 0f, 0f, 0f, 1f }; // cycle guard
                state[i] = 1;
                var qLocal = NormalizeQuat(new[] { locals[i].Rx, locals[i].Ry, locals[i].Rz, locals[i].Rw });
                int p = (parents != null && i < parents.Count) ? parents[i] : -1;
                world[i] = (p >= 0 && p < n && p != i) ? MulQuat(Resolve(p), qLocal) : qLocal;
                state[i] = 2;
                return world[i];
            }

            for (int i = 0; i < n; i++) Resolve(i);
            return world;
        }

        private static int FindSemanticBoneMatch(string boneName, IReadOnlyList<string> targetBones)
        {
            string targetCanon = CanonicalBoneId(boneName);
            if (string.IsNullOrEmpty(targetCanon)) return -1;
            for (int i = 0; i < targetBones.Count; i++)
            {
                if (CanonicalBoneId(targetBones[i]) == targetCanon) return i;
            }
            return -1;
        }

        private static string NormalizeBoneKey(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            string s = name.Trim().ToLowerInvariant();
            int colon = s.LastIndexOf(':');
            if (colon >= 0) s = s[(colon + 1)..];
            s = s.Replace("npc ", "").Replace("bip01 ", "").Replace("bip001 ", "");
            int bracket = s.IndexOf('[');
            if (bracket > 0) s = s[..bracket];
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            }
            return sb.ToString();
        }

        private static string CanonicalBoneId(string raw)
        {
            string s = NormalizeBoneKey(raw);
            if (string.IsNullOrEmpty(s)) return "";

            bool isLeft = s.StartsWith("left") || s.StartsWith("larm") || s.StartsWith("lleg")
                || s.StartsWith("lhand") || s.StartsWith("lfoot") || s.StartsWith("lthigh")
                || s.StartsWith("lcalf") || s.StartsWith("lclav") || s.StartsWith("lshoulder")
                || s.StartsWith("lupper") || s.StartsWith("lfore") || s.StartsWith("ltoe")
                || (s.EndsWith("l") && (s.Contains("arm") || s.Contains("leg") || s.Contains("hand") || s.Contains("foot") || s.Contains("thigh") || s.Contains("shin") || s.Contains("shoulder") || s.Contains("clavicle")));
            bool isRight = s.StartsWith("right") || s.StartsWith("rarm") || s.StartsWith("rleg")
                || s.StartsWith("rhand") || s.StartsWith("rfoot") || s.StartsWith("rthigh")
                || s.StartsWith("rcalf") || s.StartsWith("rclav") || s.StartsWith("rshoulder")
                || s.StartsWith("rupper") || s.StartsWith("rfore") || s.StartsWith("rtoe")
                || (s.EndsWith("r") && (s.Contains("arm") || s.Contains("leg") || s.Contains("hand") || s.Contains("foot") || s.Contains("thigh") || s.Contains("shin") || s.Contains("shoulder") || s.Contains("clavicle")));

            string side = isLeft ? "l_" : (isRight ? "r_" : "");

            if (s == "root") return "root";
            if (s == "com") return "com";
            if (s == "pelvis" || s == "hips" || s == "hip") return "hips";
            if (s == "spine" || s == "spine0" || s == "spine1" || s == "spine01" || s == "spineroot") return "spine1";
            if (s == "spine2" || s == "spine02" || s == "chest") return "spine2";
            if (s == "spine3" || s == "spine03" || s == "upperchest") return "spine3";
            if (s.StartsWith("neck")) return "neck";
            if (s == "head") return "head";
            if (s.Contains("jaw")) return "jaw";

            if (side.Length > 0)
            {
                if (s.Contains("clavicle") || s.Contains("collar") || s.Contains("shoulder")) return side + "clavicle";
                if (s.Contains("forearm") || s.Contains("lowerarm") || s.Contains("elbow")) return side + "forearm";
                if (s.Contains("upperarm") || (s.Contains("arm") && !s.Contains("hand") && !s.Contains("finger") && !s.Contains("thumb") && !s.Contains("wrist") && !s.Contains("weapon"))) return side + "upperarm";
                if (s.Contains("hand") || s.Contains("wrist")) return side + "hand";
                if (s.Contains("thigh") || s.Contains("upleg") || s.Contains("upperleg")) return side + "thigh";
                if (s.Contains("calf") || s.Contains("shin") || s.Contains("knee") || s.Contains("lowerleg") || s == "leftleg" || s == "rightleg") return side + "calf";
                if (s.Contains("toe")) return side + "toe";
                if (s.Contains("foot") || s.Contains("ankle")) return side + "foot";
            }

            if (s.StartsWith("tail")) return s;
            return s;
        }

        // =========================================================================
        // Math Helpers
        // =========================================================================

        private static float[] SampleTrackVec3(float[] times, float[] values, bool isStep, float t)
        {
            int count = times.Length;
            if (count == 1 || t <= times[0]) return new[] { values[0], values[1], values[2] };
            if (t >= times[count - 1])
            {
                int o = (count - 1) * 3;
                return new[] { values[o], values[o + 1], values[o + 2] };
            }
            int i0 = FindTimeIndex(times, t);
            int i1 = Math.Min(count - 1, i0 + 1);
            if (isStep || i0 == i1)
            {
                int o = i0 * 3;
                return new[] { values[o], values[o + 1], values[o + 2] };
            }
            float span = times[i1] - times[i0];
            float u = span > 1e-6f ? (t - times[i0]) / span : 0f;
            int o0 = i0 * 3, o1 = i1 * 3;
            return new[]
            {
                values[o0] + (values[o1] - values[o0]) * u,
                values[o0 + 1] + (values[o1 + 1] - values[o0 + 1]) * u,
                values[o0 + 2] + (values[o1 + 2] - values[o0 + 2]) * u
            };
        }

        private static float[] SampleTrackQuat(float[] times, float[] values, bool isStep, float t)
        {
            int count = times.Length;
            if (count == 1 || t <= times[0]) return NormalizeQuat(new[] { values[0], values[1], values[2], values[3] });
            if (t >= times[count - 1])
            {
                int o = (count - 1) * 4;
                return NormalizeQuat(new[] { values[o], values[o + 1], values[o + 2], values[o + 3] });
            }
            int i0 = FindTimeIndex(times, t);
            int i1 = Math.Min(count - 1, i0 + 1);
            int o0 = i0 * 4;
            float[] q0 = NormalizeQuat(new[] { values[o0], values[o0 + 1], values[o0 + 2], values[o0 + 3] });
            if (isStep || i0 == i1) return q0;
            int o1 = i1 * 4;
            float[] q1 = NormalizeQuat(new[] { values[o1], values[o1 + 1], values[o1 + 2], values[o1 + 3] });
            float span = times[i1] - times[i0];
            float u = span > 1e-6f ? (t - times[i0]) / span : 0f;
            return Slerp(q0, q1, u);
        }

        private static int FindTimeIndex(float[] times, float t)
        {
            int lo = 0, hi = times.Length - 1;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) >> 1;
                if (times[mid] <= t) lo = mid;
                else hi = mid;
            }
            return lo;
        }

        private static HkxAnimationReader.QsTransform[] CloneFrame(HkxAnimationReader.QsTransform[] src)
        {
            var copy = new HkxAnimationReader.QsTransform[src.Length];
            for (int i = 0; i < src.Length; i++) copy[i] = src[i].Clone();
            return copy;
        }

        private static HkxAnimationReader.QsTransform[] BlendFrames(
            HkxAnimationReader.QsTransform[] a,
            HkxAnimationReader.QsTransform[] b,
            float w,
            int boneCount)
        {
            var outArr = new HkxAnimationReader.QsTransform[boneCount];
            for (int i = 0; i < boneCount; i++)
            {
                var qa = a[i];
                var qb = b[i];
                float[] r = Slerp(new[] { qa.Rx, qa.Ry, qa.Rz, qa.Rw }, new[] { qb.Rx, qb.Ry, qb.Rz, qb.Rw }, w);
                outArr[i] = new HkxAnimationReader.QsTransform
                {
                    Tx = qa.Tx + (qb.Tx - qa.Tx) * w,
                    Ty = qa.Ty + (qb.Ty - qa.Ty) * w,
                    Tz = qa.Tz + (qb.Tz - qa.Tz) * w,
                    Rx = r[0], Ry = r[1], Rz = r[2], Rw = r[3],
                    Sx = qa.Sx + (qb.Sx - qa.Sx) * w,
                    Sy = qa.Sy + (qb.Sy - qa.Sy) * w,
                    Sz = qa.Sz + (qb.Sz - qa.Sz) * w,
                    HasT = true, HasR = true, HasS = true
                };
            }
            return outArr;
        }

        public static float[] EulerDegToQuat(float rxDeg, float ryDeg, float rzDeg)
        {
            const float d2r = MathF.PI / 180f;
            float[] qz = AxisAngle(0, 0, 1, rzDeg * d2r);
            float[] qy = AxisAngle(0, 1, 0, ryDeg * d2r);
            float[] qx = AxisAngle(1, 0, 0, rxDeg * d2r);
            return MulQuat(MulQuat(qz, qy), qx);
        }

        private static float[] AxisAngle(float ax, float ay, float az, float rad)
        {
            float h = rad * 0.5f;
            float s = MathF.Sin(h), c = MathF.Cos(h);
            return NormalizeQuat(new[] { ax * s, ay * s, az * s, c });
        }

        private static float[] ConjQuat(float[] q) => new[] { -q[0], -q[1], -q[2], q[3] };

        private static float[] MulQuat(float[] a, float[] b) => NormalizeQuat(new[]
        {
            a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
            a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
            a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3],
            a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]
        });

        private static float[] Slerp(float[] a, float[] b, float t)
        {
            float bx = b[0], by = b[1], bz = b[2], bw = b[3];
            float dot = a[0] * bx + a[1] * by + a[2] * bz + a[3] * bw;
            if (dot < 0f) { dot = -dot; bx = -bx; by = -by; bz = -bz; bw = -bw; }
            if (dot > 0.9995f)
            {
                return NormalizeQuat(new[]
                {
                    a[0] + (bx - a[0]) * t,
                    a[1] + (by - a[1]) * t,
                    a[2] + (bz - a[2]) * t,
                    a[3] + (bw - a[3]) * t
                });
            }
            float theta0 = MathF.Acos(Math.Clamp(dot, -1f, 1f));
            float theta = theta0 * t;
            float sinTheta = MathF.Sin(theta);
            float sinTheta0 = MathF.Sin(theta0);
            float s0 = MathF.Cos(theta) - dot * sinTheta / sinTheta0;
            float s1 = sinTheta / sinTheta0;
            return NormalizeQuat(new[]
            {
                s0 * a[0] + s1 * bx,
                s0 * a[1] + s1 * by,
                s0 * a[2] + s1 * bz,
                s0 * a[3] + s1 * bw
            });
        }

        private static float[] NormalizeQuat(float[] q)
        {
            float m = MathF.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            if (m < 1e-10f) return new[] { 0f, 0f, 0f, 1f };
            return new[] { q[0] / m, q[1] / m, q[2] / m, q[3] / m };
        }

        private static ImportedClip Fail(string error) =>
            new ImportedClip { Ok = false, Error = error ?? "Import failed." };
    }
}
