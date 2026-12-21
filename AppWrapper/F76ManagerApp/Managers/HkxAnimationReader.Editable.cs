using System;
using System.Collections.Generic;
using System.IO;

namespace F76ManagerApp.Managers
{
    public static partial class HkxAnimationReader
    {
        public sealed class QsTransform
        {
            public float Tx, Ty, Tz;
            public float Rx, Ry, Rz, Rw = 1f;
            public float Sx = 1f, Sy = 1f, Sz = 1f;
            public bool HasT = true, HasR = true, HasS = true;

            public QsTransform Clone() => new QsTransform
            {
                Tx = Tx, Ty = Ty, Tz = Tz,
                Rx = Rx, Ry = Ry, Rz = Rz, Rw = Rw,
                Sx = Sx, Sy = Sy, Sz = Sz,
                HasT = HasT, HasR = HasR, HasS = HasS
            };
        }

        public sealed class EditableClip
        {
            public bool Ok { get; init; }
            public Failure Error { get; init; }
            public string Message { get; init; } = "";
            public bool IsTagfile { get; init; }
            public bool UsedFallbackSkeleton { get; init; }
            public float Duration { get; init; }
            public float FrameDuration { get; init; }
            public int FrameCount { get; init; }
            public int TrackCount { get; init; }
            public List<string> BoneNames { get; init; } = new List<string>();
            public List<int> BoneParents { get; init; } = new List<int>();
            public List<QsTransform> ReferencePose { get; init; } = new List<QsTransform>();
            public List<string> TrackNames { get; init; } = new List<string>();
            public int[] TrackToBone { get; init; } = Array.Empty<int>();
            /// <summary>Per-frame local transforms in skeleton bone order [frame][bone].</summary>
            public List<QsTransform[]> BoneFrames { get; init; } = new List<QsTransform[]>();
            /// <summary>Per-frame local transforms in clip track order [frame][track].</summary>
            public List<QsTransform[]> TrackFrames { get; init; } = new List<QsTransform[]>();
        }

        public static EditableClip ReadEditable(
            byte[] file,
            string entryPath,
            string contextArchiveOrFolder,
            Action<string> logger = null,
            EditableClip fallbackSkeleton = null)
        {
            try
            {
                if (file == null || file.Length < 0x40)
                    return FailEditable(Failure.NotHkx, "Not an HKX file.");

                ClipData clip;
                SkeletonData skeleton;
                bool isTag = IsTagfile(file);

                if (isTag)
                {
                    if (!TryParseTagfile(file, out TagDoc doc, out string parseError))
                        return FailEditable(Failure.UnsupportedVersion, parseError);

                    skeleton = TryExtractTagfileSkeleton(doc);
                    if (!TryExtractTagfileClip(doc, out clip))
                    {
                        if (doc.HasBehavior) return FailEditable(Failure.BehaviorGraph, "Behavior graph.");
                        return FailEditable(Failure.NotClip, "Not a playable animation.");
                    }
                    if (skeleton == null || skeleton.Names.Count == 0)
                        skeleton = ResolveExternalSkeleton(entryPath, contextArchiveOrFolder, logger);
                }
                else
                {
                    if (!StartsWith(file, Magic))
                        return FailEditable(Failure.NotHkx, "Not an HKX file.");

                    uint fileVersion = U32(file, 0x0C);
                    string contentsVersion = ReadAscii(file, 0x28, 16);
                    if (fileVersion != 11 || !contentsVersion.StartsWith("hk_2014.1.0", StringComparison.Ordinal))
                        return FailEditable(Failure.UnsupportedVersion, $"Unsupported Havok version ({contentsVersion}). Expected Fallout 4 (hk_2014.1.0) or Fallout 76 (TAG0).");

                    if (!TryParsePackfile(file, out Packfile pack))
                        return FailEditable(Failure.DecodeFailed, "Invalid Havok packfile.");

                    if (!TryReadClip(pack, out clip))
                        return FailEditable(Failure.NoClip, "No animation clip found inside this HKX file.");

                    skeleton = FindSkeletonInPack(pack);
                    if (skeleton == null || skeleton.Names.Count == 0)
                        skeleton = ResolveExternalSkeleton(entryPath, contextArchiveOrFolder, logger);
                }

                // Also check sibling / parent folder for a local skeleton.hkx or skeleton.nif (e.g. extracted FO4 mod folder)
                if ((skeleton == null || skeleton.Names.Count == 0) && !string.IsNullOrWhiteSpace(contextArchiveOrFolder) && Directory.Exists(contextArchiveOrFolder))
                {
                    skeleton = TryFindNearbySkeleton(contextArchiveOrFolder, logger);
                }

                bool usedFallback = false;
                if ((skeleton == null || skeleton.Names.Count == 0) && fallbackSkeleton != null && fallbackSkeleton.BoneNames.Count > 0)
                {
                    skeleton = BuildSkeletonFromEditable(fallbackSkeleton);
                    usedFallback = true;
                }

                if (skeleton == null || skeleton.Names.Count == 0)
                    return FailEditable(Failure.NoSkeleton, "No skeleton found for this animation.");

                List<Qs[]> sampled = SampleClip(clip);
                if (sampled.Count == 0)
                    return FailEditable(Failure.DecodeFailed, "Empty clip.");

                int[] map = BuildTrackMapForEditable(clip, skeleton, usedFallback, isTag);
                int boneCount = skeleton.Names.Count;

                var boneFrames = new List<QsTransform[]>(sampled.Count);
                var trackFrames = new List<QsTransform[]>(sampled.Count);

                for (int f = 0; f < sampled.Count; f++)
                {
                    Qs[] rawTracks = sampled[f];
                    var tf = new QsTransform[rawTracks.Length];
                    for (int t = 0; t < rawTracks.Length; t++)
                        tf[t] = ToPublicQs(rawTracks[t]);
                    trackFrames.Add(tf);

                    Qs[] locals = BuildLocalPose(skeleton, rawTracks, map);
                    var bf = new QsTransform[boneCount];
                    for (int b = 0; b < boneCount; b++)
                        bf[b] = ToPublicQs(locals[b]);
                    boneFrames.Add(bf);
                }

                var refPose = new List<QsTransform>(boneCount);
                for (int b = 0; b < boneCount; b++)
                {
                    Qs r = b < skeleton.Reference.Count ? skeleton.Reference[b] : new Qs { HasT = true, HasR = true, HasS = true };
                    refPose.Add(ToPublicQs(r));
                }

                float frameDur = clip.FrameDuration > 1e-6f
                    ? clip.FrameDuration
                    : (sampled.Count > 1 && clip.Duration > 0 ? clip.Duration / (sampled.Count - 1) : 1f / 30f);

                return new EditableClip
                {
                    Ok = true,
                    IsTagfile = isTag,
                    UsedFallbackSkeleton = usedFallback,
                    Duration = clip.Duration,
                    FrameDuration = frameDur,
                    FrameCount = sampled.Count,
                    TrackCount = clip.NumTracks,
                    BoneNames = new List<string>(skeleton.Names),
                    BoneParents = new List<int>(skeleton.Parents),
                    ReferencePose = refPose,
                    TrackNames = new List<string>(clip.TrackNames),
                    TrackToBone = map,
                    BoneFrames = boneFrames,
                    TrackFrames = trackFrames
                };
            }
            catch (Exception ex)
            {
                logger?.Invoke($"[ANIM] Editable HKX read failed: {ex.Message}");
                return FailEditable(Failure.DecodeFailed, ex.Message);
            }
        }

        private static SkeletonData TryFindNearbySkeleton(string folder, Action<string> logger)
        {
            string[] rels =
            {
                "skeleton.hkx",
                "skeleton.nif",
                Path.Combine("characterassets", "skeleton.hkx"),
                Path.Combine("..", "skeleton.hkx"),
                Path.Combine("..", "characterassets", "skeleton.hkx"),
                Path.Combine("..", "characterassets", "skeleton.nif")
            };
            foreach (string rel in rels)
            {
                try
                {
                    string candidate = Path.GetFullPath(Path.Combine(folder, rel));
                    if (!File.Exists(candidate)) continue;
                    SkeletonData skel = LoadSkeletonBytes(File.ReadAllBytes(candidate), candidate, logger);
                    if (skel != null && skel.Names.Count > 0) return skel;
                }
                catch { }
            }
            return null;
        }

        private static SkeletonData BuildSkeletonFromEditable(EditableClip src)
        {
            var skel = new SkeletonData { Name = "fallback" };
            for (int i = 0; i < src.BoneNames.Count; i++)
            {
                skel.Names.Add(src.BoneNames[i] ?? "");
                skel.Parents.Add(i < src.BoneParents.Count ? src.BoneParents[i] : -1);
                skel.Reference.Add(i < src.ReferencePose.Count ? FromPublicQs(src.ReferencePose[i]) : new Qs { HasT = true, HasR = true, HasS = true });
            }
            return skel;
        }

        private static int[] BuildTrackMapForEditable(ClipData clip, SkeletonData skeleton, bool preferTrackNames, bool isTagfile)
        {
            // When importing a loose FO4/F76 HKX onto a fallback skeleton, annotationTracks track names
            // (when present) are safer than raw bone indices if bone counts differ slightly!
            if (preferTrackNames && clip.TrackNames.Count > 0)
            {
                var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < skeleton.Names.Count; i++)
                {
                    string name = skeleton.Names[i];
                    if (!string.IsNullOrEmpty(name) && !byName.ContainsKey(name))
                        byName[name] = i;
                }
                var byTrackName = new int[clip.NumTracks];
                Array.Fill(byTrackName, -1);
                int nameHits = 0;
                for (int i = 0; i < clip.NumTracks && i < clip.TrackNames.Count; i++)
                {
                    string name = clip.TrackNames[i];
                    if (!string.IsNullOrEmpty(name) && byName.TryGetValue(name, out int bone))
                    {
                        byTrackName[i] = bone;
                        nameHits++;
                    }
                }
                if (nameHits >= Math.Min(8, clip.NumTracks / 3))
                    return byTrackName;
            }

            int[] map = BuildTrackMap(clip, skeleton);

            // Fallout 76's Character skeleton (97 bones) inserted 'AimSource' at 12, moved the 4 WeaponIKTarget
            // bones from 82..85 to 30..33, and appended 'Jaw' at 96 compared to Fallout 4's 95-bone skeleton.
            // When decoding a loose Fallout 4 Character packfile without a sibling FO4 skeleton.hkx, remap exact indices!
            if (preferTrackNames && !isTagfile && skeleton.Names.Count == 97
                && string.Equals(skeleton.Names[12], "AimSource", StringComparison.OrdinalIgnoreCase)
                && string.Equals(skeleton.Names[30], "WeaponIKTargetL", StringComparison.OrdinalIgnoreCase)
                && string.Equals(skeleton.Names[96], "Jaw", StringComparison.OrdinalIgnoreCase))
            {
                int maxIdx = -1;
                for (int i = 0; i < map.Length; i++)
                    if (map[i] > maxIdx) maxIdx = map[i];

                if (maxIdx <= 94)
                {
                    for (int i = 0; i < map.Length; i++)
                    {
                        int b = map[i];
                        if (b >= 0 && b < Fo4ToF76CharacterBoneMap.Length)
                            map[i] = Fo4ToF76CharacterBoneMap[b];
                    }
                }
            }

            return map;
        }

        private static readonly int[] Fo4ToF76CharacterBoneMap =
        {
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29,
            34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59,
            60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85,
            86, 30, 31, 32, 33, 87, 88, 89, 90, 91, 92, 93, 94, 95
        };

        /// <summary>
        /// Evaluates world positions, matrices, and inverse bind pose directly from per-frame local bone transforms.
        /// Used for live preview of newly imported, tweaked, or created animations before/after encoding.
        /// </summary>
        public static Result BuildPreviewFromBoneFrames(
            IReadOnlyList<string> boneNames,
            IReadOnlyList<int> boneParents,
            IReadOnlyList<QsTransform> referencePose,
            IReadOnlyList<QsTransform[]> boneFrames,
            float duration,
            bool withMatrices = true)
        {
            if (boneNames == null || boneNames.Count == 0 || boneFrames == null || boneFrames.Count == 0)
                return Fail(Failure.DecodeFailed, "No animation frames.");

            int boneCount = boneNames.Count;
            var skeleton = new SkeletonData { Name = "custom" };
            for (int i = 0; i < boneCount; i++)
            {
                skeleton.Names.Add(boneNames[i] ?? "");
                skeleton.Parents.Add(i < boneParents.Count ? boneParents[i] : -1);
                skeleton.Reference.Add(i < referencePose.Count ? FromPublicQs(referencePose[i]) : new Qs { HasT = true, HasR = true, HasS = true });
            }

            var frames = new List<Qs[]>(boneFrames.Count);
            for (int f = 0; f < boneFrames.Count; f++)
            {
                QsTransform[] src = boneFrames[f];
                var arr = new Qs[boneCount];
                for (int b = 0; b < boneCount; b++)
                    arr[b] = b < src.Length ? FromPublicQs(src[b]) : CloneQs(skeleton.Reference[b]);
                frames.Add(arr);
            }

            bool trimmed = false;
            if (withMatrices && frames.Count > MaxModelFrames)
            {
                frames = SubsampleFrames(frames, MaxModelFrames);
                trimmed = true;
            }

            float[] world = new float[frames.Count * boneCount * 3];
            float[] matrices = withMatrices ? new float[frames.Count * boneCount * 12] : null;
            float minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
            bool hasBounds = false;
            var restBones = new List<Bone>(boneCount);

            for (int f = 0; f < frames.Count; f++)
            {
                var worldQs = new Qs[boneCount];
                float[] worldFrame = new float[boneCount * 3];
                ConcatenateWorldQs(skeleton, frames[f], worldQs, worldFrame,
                    ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ, ref hasBounds);
                Buffer.BlockCopy(worldFrame, 0, world, f * worldFrame.Length * sizeof(float), worldFrame.Length * sizeof(float));
                if (matrices != null)
                {
                    int baseMat = f * boneCount * 12;
                    for (int b = 0; b < boneCount; b++)
                        WriteMatrix3x4(matrices, baseMat + b * 12, worldQs[b]);
                }
                if (f == 0)
                {
                    for (int b = 0; b < boneCount; b++)
                    {
                        restBones.Add(new Bone
                        {
                            Name = skeleton.Names[b],
                            Parent = skeleton.Parents[b],
                            X = worldFrame[b * 3],
                            Y = worldFrame[b * 3 + 1],
                            Z = worldFrame[b * 3 + 2]
                        });
                    }
                }
            }

            if (!hasBounds)
            {
                minX = maxX = 0; minY = maxY = 0; minZ = maxZ = 0;
            }

            float[] inverseBind = withMatrices ? BuildInverseBind(skeleton) : null;

            return new Result
            {
                Ok = true,
                Duration = MathF.Max(0f, duration),
                FrameCount = frames.Count,
                TrackCount = boneCount,
                Trimmed = trimmed,
                Bones = restBones,
                WorldPositions = world,
                WorldMatrices = matrices,
                InverseBind = inverseBind,
                MinX = minX, MinY = minY, MinZ = minZ,
                MaxX = maxX, MaxY = maxY, MaxZ = maxZ
            };
        }

        public static string ExtractActorRoot(string entryPath)
        {
            string normalized = (entryPath ?? "").Replace('\\', '/').Trim().TrimStart('/');
            return ActorRoot(normalized);
        }

        private static EditableClip FailEditable(Failure error, string message) =>
            new EditableClip { Ok = false, Error = error, Message = message ?? "" };

        private static QsTransform ToPublicQs(Qs src) => new QsTransform
        {
            Tx = src.Tx, Ty = src.Ty, Tz = src.Tz,
            Rx = src.Rx, Ry = src.Ry, Rz = src.Rz, Rw = src.Rw,
            Sx = src.Sx, Sy = src.Sy, Sz = src.Sz,
            HasT = src.HasT, HasR = src.HasR, HasS = src.HasS
        };

        private static Qs FromPublicQs(QsTransform src) => new Qs
        {
            Tx = src.Tx, Ty = src.Ty, Tz = src.Tz,
            Rx = src.Rx, Ry = src.Ry, Rz = src.Rz, Rw = src.Rw,
            Sx = src.Sx, Sy = src.Sy, Sz = src.Sz,
            HasT = src.HasT, HasR = src.HasR, HasS = src.HasS
        };
    }
}
