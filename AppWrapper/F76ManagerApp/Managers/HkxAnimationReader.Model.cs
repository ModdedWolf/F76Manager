using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace F76ManagerApp.Managers
{
    public static partial class HkxAnimationReader
    {
        public sealed class BodyHit
        {
            public bool Ok { get; init; }
            public string Status { get; init; } = "not_found";
            public string Path { get; init; } = "";
            public string Context { get; init; } = "";
            public byte[] Bytes { get; init; }
        }

        private static readonly object BodyListCacheGate = new object();
        private static readonly Dictionary<string, List<string>> BodyListCache =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] BodyNameHints = { "body", "skin", "naked", "base" };

        public static BodyHit ResolveActorBody(string entryPath, string context, IReadOnlyList<Bone> skeletonBones, Action<string> logger = null, bool vanillaOnly = false)
        {
            string normalizedEntry = (entryPath ?? "").Replace('\\', '/').Trim().TrimStart('/');
            List<string> roots = ActorRoots(normalizedEntry);
            if (roots.Count == 0)
                return new BodyHit { Status = "not_found" };
            string lowerEntry = normalizedEntry.ToLowerInvariant();
            bool firstPerson = lowerEntry.Contains("/_1stperson/") || lowerEntry.Contains("/1stperson/");
            // Clips in animations/military/ belong to turretmilitary.nif, and so on.
            string subRig = ClipSubRig(normalizedEntry);

            var skeletonNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (skeletonBones != null)
            {
                foreach (Bone bone in skeletonBones)
                {
                    if (!string.IsNullOrEmpty(bone?.Name))
                        skeletonNames.Add(bone.Name);
                }
            }

            BodyHit bestNoMatch = null;
            foreach (string actorRoot in roots)
            {
            var candidates = new List<(string Path, string Context, int Rank)>();
            CollectBodyCandidates(actorRoot, context, candidates, vanillaOnly);
            if (candidates.Count == 0) continue;

            candidates = candidates
                .Select(c =>
                {
                    string file = System.IO.Path.GetFileNameWithoutExtension(c.Path).ToLowerInvariant();
                    int rank = c.Rank;
                    // First-person clips animate the arms-only rig.
                    if (firstPerson) rank += file.StartsWith("1stperson", StringComparison.Ordinal) ? 150 : -150;
                    if (subRig.Length > 2 && file.Contains(subRig)) rank += 150;
                    return (Path: c.Path, Context: c.Context, Rank: rank);
                })
                .OrderByDescending(c => c.Rank)
                .ThenBy(c => c.Path.Length)
                .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
                .Take(16)
                .ToList();

            foreach (var (path, ctx, _) in candidates)
            {
                byte[] bytes = TryReadAssetBytes(path, ctx, logger, vanillaOnly);
                if (bytes == null || bytes.Length == 0) continue;

                List<string> skinBones = NifMeshReader.PeekSkinBoneNames(bytes, logger);
                if (skinBones.Count == 0) continue;

                int matched = CountSkeletonMatches(skinBones, skeletonNames);
                float ratio = skinBones.Count == 0 ? 0f : matched / (float)skinBones.Count;
                // Small rigs (turrets, drones) only have a handful of bones to match.
                int needed = Math.Min(8, Math.Max(2, (skeletonNames.Count + 1) / 2));
                if (matched >= needed && ratio >= 0.4f)
                {
                    return new BodyHit
                    {
                        Ok = true,
                        Status = "ok",
                        Path = path,
                        Context = ctx,
                        Bytes = bytes
                    };
                }

                if (bestNoMatch == null || matched > 0)
                {
                    bestNoMatch = new BodyHit
                    {
                        Status = "no_match",
                        Path = path,
                        Context = ctx
                    };
                }
            }
            }

            return bestNoMatch ?? new BodyHit { Status = "not_found" };
        }

        // Skinned meshes often bind to "Bone_skin" helpers that sit exactly on "Bone".
        private static int CountSkeletonMatches(List<string> skinBones, HashSet<string> skeletonNames)
        {
            int matched = 0;
            foreach (string bone in skinBones)
            {
                if (string.IsNullOrEmpty(bone)) continue;
                if (skeletonNames.Contains(bone) ||
                    (bone.EndsWith("_skin", StringComparison.OrdinalIgnoreCase) && skeletonNames.Contains(bone.Substring(0, bone.Length - 5))))
                    matched++;
            }
            return matched;
        }

        private static void CollectBodyCandidates(string actorRoot, string context, List<(string Path, string Context, int Rank)> candidates, bool vanillaOnly = false)
        {
            void AddList(IEnumerable<string> paths, string ctx)
            {
                if (paths == null) return;
                foreach (string path in paths)
                {
                    string norm = (path ?? "").Replace('\\', '/').Trim().TrimStart('/');
                    if (!IsBodyCandidate(norm, actorRoot)) continue;
                    candidates.Add((norm, ctx, RankBodyPath(norm)));
                }
            }

            if (!vanillaOnly)
            {
                if (!string.IsNullOrWhiteSpace(context) && Directory.Exists(context))
                    AddList(ListActorNifsInFolder(context, actorRoot), context);

                if (!string.IsNullOrWhiteSpace(context) && File.Exists(context) &&
                    string.Equals(Path.GetExtension(context), ".ba2", StringComparison.OrdinalIgnoreCase))
                {
                    AddList(ListActorNifsInArchive(context, actorRoot), context);
                    string dir = Path.GetDirectoryName(context);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        foreach (string sibling in Directory.GetFiles(dir, "*.ba2", SearchOption.TopDirectoryOnly))
                        {
                            if (string.Equals(sibling, context, StringComparison.OrdinalIgnoreCase)) continue;
                            AddList(ListActorNifsInArchive(sibling, actorRoot), sibling);
                        }
                    }
                }
            }

            string dataPath = AppPaths.DataPath;
            if (!string.IsNullOrWhiteSpace(dataPath) && Directory.Exists(dataPath))
            {
                if (!vanillaOnly)
                {
                    string looseRoot = Path.Combine(dataPath, actorRoot.Replace('/', Path.DirectorySeparatorChar));
                    if (Directory.Exists(looseRoot))
                        AddList(ListActorNifsInFolder(dataPath, actorRoot), dataPath);
                }

                string[] patterns = vanillaOnly
                    ? new[] { "SeventySix - *UpdateMeshes*.ba2", "SeventySix - Meshes*.ba2", "Fallout76 - Meshes*.ba2" }
                    : new[] { "SeventySix - Meshes*.ba2", "Fallout76 - Meshes*.ba2", "*Meshes*.ba2" };
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string pattern in patterns)
                {
                    var matches = Directory.GetFiles(dataPath, pattern, SearchOption.TopDirectoryOnly);
                    Array.Sort(matches, (a, b) =>
                    {
                        int na = GameTextureIndex.UpdateArchiveNumber(a, "Meshes");
                        int nb = GameTextureIndex.UpdateArchiveNumber(b, "Meshes");
                        if (na != nb) return nb.CompareTo(na);
                        return StringComparer.OrdinalIgnoreCase.Compare(a, b);
                    });
                    foreach (string archive in matches)
                    {
                        if (!seen.Add(archive)) continue;
                        AddList(ListActorNifsInArchive(archive, actorRoot), archive);
                    }
                }
            }
        }

        private static bool IsBodyCandidate(string path, string actorRoot)
        {
            string lower = path.ToLowerInvariant();
            string root = (actorRoot ?? "").ToLowerInvariant();
            if (root.Length == 0 || !lower.StartsWith(root, StringComparison.Ordinal)) return false;
            if (!lower.EndsWith(".nif", StringComparison.Ordinal)) return false;
            if (lower.Contains("/animations/", StringComparison.Ordinal)) return false;
            if (lower.EndsWith("skeleton.nif", StringComparison.Ordinal)) return false;
            if (lower.Contains("skeleton_female", StringComparison.Ordinal)) return false;
            return true;
        }

        private static int RankBodyPath(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant();
            string lower = (path ?? "").Replace('\\', '/').ToLowerInvariant();
            int rank = 0;
            foreach (string hint in BodyNameHints)
            {
                if (name.Contains(hint, StringComparison.Ordinal)) rank += 100;
            }
            string actor = ActorNameFromRoot(lower);
            if (!string.IsNullOrEmpty(actor) && name.Equals(actor, StringComparison.Ordinal))
                rank += 80;
            else if (!string.IsNullOrEmpty(actor) && name.StartsWith(actor, StringComparison.Ordinal) && name.Length - actor.Length <= 4)
                rank += 40;
            if (lower.Contains("/characterassets/", StringComparison.Ordinal)) rank += 20;
            if (name.Contains("replace", StringComparison.Ordinal)) rank -= 40;
            if (name.Contains("armour", StringComparison.Ordinal) || name.Contains("armor", StringComparison.Ordinal)) rank -= 30;
            if (name.Contains("helmet", StringComparison.Ordinal) || name.Contains("hair", StringComparison.Ordinal)) rank -= 30;
            if (name.Contains("head", StringComparison.Ordinal) && !name.Contains("body", StringComparison.Ordinal)) rank -= 20;
            if (name.Contains("fx", StringComparison.Ordinal) || name.Contains("particle", StringComparison.Ordinal)) rank -= 50;
            if (name.StartsWith("1stperson", StringComparison.Ordinal)) rank -= 10;
            // Power armor: the bare frame is the body; armor pieces live under mods/.
            if (name == "frame") rank += 100;
            if (lower.Contains("/mods/", StringComparison.Ordinal)) rank -= 40;
            // Saddle packs, named characters, gore pieces and overlays are not the creature itself.
            if (name.Contains("pack", StringComparison.Ordinal)) rank -= 120;
            if (name.Contains("virgil", StringComparison.Ordinal)) rank -= 60;
            if (name.Contains("gore", StringComparison.Ordinal) || name.Contains("gib", StringComparison.Ordinal)) rank -= 60;
            if (name.Contains("bloody", StringComparison.Ordinal) || name.Contains("bubble", StringComparison.Ordinal)) rank -= 30;
            // Destroyed-state skins replace the intact mesh only after death.
            if (name.Contains("dest", StringComparison.Ordinal)) rank -= 120;
            return rank;
        }

        private static string ActorNameFromRoot(string lowerPath)
        {
            const string marker = "meshes/actors/";
            int at = lowerPath.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return "";
            string[] seg = lowerPath.Substring(at + marker.Length).Split('/');
            if (seg.Length < 2) return "";
            return IsActorGroupFolder(seg[0]) && seg.Length > 2 ? seg[1] : seg[0];
        }

        private static List<string> ListActorNifsInFolder(string folder, string actorRoot)
        {
            string key = "folder|" + folder + "|" + actorRoot;
            lock (BodyListCacheGate)
            {
                if (BodyListCache.TryGetValue(key, out List<string> cached))
                    return cached;
            }

            var list = new List<string>();
            try
            {
                string root = Path.Combine(folder, actorRoot.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(root))
                {
                    foreach (string file in Directory.GetFiles(root, "*.nif", SearchOption.AllDirectories))
                    {
                        string rel = Path.GetRelativePath(folder, file).Replace('\\', '/');
                        list.Add(rel);
                    }
                }
            }
            catch { }

            lock (BodyListCacheGate) { BodyListCache[key] = list; }
            return list;
        }

        private static List<string> ListActorNifsInArchive(string archive, string actorRoot)
        {
            string key = "ba2|" + archive + "|" + actorRoot;
            lock (BodyListCacheGate)
            {
                if (BodyListCache.TryGetValue(key, out List<string> cached))
                    return cached;
            }

            var list = new List<string>();
            try
            {
                string prefix = actorRoot.ToLowerInvariant();
                foreach (var entry in BA2Utility.ListEntries(archive).Entries)
                {
                    string path = (entry.Path ?? "").Replace('\\', '/');
                    if (path.ToLowerInvariant().StartsWith(prefix, StringComparison.Ordinal) &&
                        path.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                        list.Add(path);
                }
            }
            catch { }

            lock (BodyListCacheGate) { BodyListCache[key] = list; }
            return list;
        }

        private static byte[] TryReadAssetBytes(string relativePath, string context, Action<string> logger, bool vanillaOnly = false)
        {
            try
            {
                if (!vanillaOnly && Directory.Exists(context))
                {
                    string loose = Path.Combine(context, relativePath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(loose))
                        return File.ReadAllBytes(loose);
                }

                if (File.Exists(context) &&
                    string.Equals(Path.GetExtension(context), ".ba2", StringComparison.OrdinalIgnoreCase))
                {
                    try { return BA2Utility.ReadEntryBytes(context, relativePath, logger); }
                    catch { }
                }

                string dataPath = AppPaths.DataPath;
                if (!vanillaOnly && !string.IsNullOrWhiteSpace(dataPath))
                {
                    string loose = Path.Combine(dataPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(loose))
                        return File.ReadAllBytes(loose);
                }
            }
            catch (Exception ex)
            {
                logger?.Invoke($"[BUNDLE] Body read failed for {relativePath}: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// Points each shape's skin weights at skeleton bones. When the NIF carries bind data and the
        /// skeleton's inverse bind is known, vertices are moved from shape space into skeleton space so
        /// meshes stored in their own local space (aliens, many creatures) line up with the bones.
        /// "Foo_skin" helper bones fall back to "Foo". Returns the new bounds, or null when nothing moved.
        /// </summary>
        public static float[] RemapSkinToSkeleton(NifMeshReader.Result mesh, IReadOnlyList<Bone> skeletonBones, float[] inverseBind = null)
        {
            if (mesh?.Shapes == null || skeletonBones == null) return null;
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < skeletonBones.Count; i++)
            {
                string name = skeletonBones[i]?.Name;
                if (!string.IsNullOrEmpty(name) && !byName.ContainsKey(name))
                    byName[name] = i;
            }

            int boneCount = skeletonBones.Count;
            bool canBake = inverseBind != null && inverseBind.Length >= boneCount * 12;
            float[] bindWorld = canBake ? new float[boneCount * 12] : null;
            if (canBake)
            {
                for (int b = 0; b < boneCount; b++)
                    InvertAffine3x4(inverseBind, b * 12, bindWorld, b * 12);
            }

            float[] bounds = null;
            foreach (NifMeshReader.Shape shape in mesh.Shapes)
            {
                if (shape.Joints == null || shape.Weights == null || shape.SkinBones == null) continue;
                int verts = shape.Joints.Length / 4;
                var map = new int[shape.SkinBones.Count];
                for (int i = 0; i < map.Length; i++)
                    map[i] = MapSkinBone(shape.SkinBones[i], byName);

                bool bake = canBake && shape.SkinToBone != null && shape.SkinToBone.Count == map.Length && map.Any(m => m >= 0);
                float[][] shapeToWorld = null;
                float[] fallback = null;
                if (bake)
                {
                    shapeToWorld = new float[map.Length][];
                    for (int i = 0; i < map.Length; i++)
                    {
                        if (map[i] < 0) continue;
                        var m = new float[12];
                        MulAffine3x4(bindWorld, map[i] * 12, shape.SkinToBone[i], 0, m, 0);
                        shapeToWorld[i] = m;
                        fallback ??= m;
                    }
                }

                for (int v = 0; v < verts; v++)
                {
                    int baseIndex = v * 4;
                    float x = shape.Positions[v * 3], y = shape.Positions[v * 3 + 1], z = shape.Positions[v * 3 + 2];
                    float nx = 0, ny = 0, nz = 0;
                    bool hasNormal = shape.Normals != null && shape.Normals.Length >= (v + 1) * 3;
                    if (hasNormal) { nx = shape.Normals[v * 3]; ny = shape.Normals[v * 3 + 1]; nz = shape.Normals[v * 3 + 2]; }

                    float wsum = 0, px = 0, py = 0, pz = 0, qx = 0, qy = 0, qz = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int local = shape.Joints[baseIndex + k];
                        float w = shape.Weights[baseIndex + k];
                        int mapped = local >= 0 && local < map.Length ? map[local] : -1;
                        if (mapped < 0 || mapped > ushort.MaxValue || w <= 0f)
                        {
                            shape.Joints[baseIndex + k] = 0;
                            shape.Weights[baseIndex + k] = 0f;
                            continue;
                        }
                        shape.Joints[baseIndex + k] = (ushort)mapped;
                        wsum += w;
                        if (bake)
                        {
                            float[] m = shapeToWorld[local];
                            px += w * (m[0] * x + m[1] * y + m[2] * z + m[3]);
                            py += w * (m[4] * x + m[5] * y + m[6] * z + m[7]);
                            pz += w * (m[8] * x + m[9] * y + m[10] * z + m[11]);
                            if (hasNormal)
                            {
                                qx += w * (m[0] * nx + m[1] * ny + m[2] * nz);
                                qy += w * (m[4] * nx + m[5] * ny + m[6] * nz);
                                qz += w * (m[8] * nx + m[9] * ny + m[10] * nz);
                            }
                        }
                    }

                    if (bake)
                    {
                        if (wsum > 1e-6f)
                        {
                            x = px / wsum; y = py / wsum; z = pz / wsum;
                            if (hasNormal) { nx = qx; ny = qy; nz = qz; }
                        }
                        else
                        {
                            float[] m = fallback;
                            float tx = m[0] * x + m[1] * y + m[2] * z + m[3];
                            float ty = m[4] * x + m[5] * y + m[6] * z + m[7];
                            float tz = m[8] * x + m[9] * y + m[10] * z + m[11];
                            x = tx; y = ty; z = tz;
                            if (hasNormal)
                            {
                                float ax = m[0] * nx + m[1] * ny + m[2] * nz;
                                float ay = m[4] * nx + m[5] * ny + m[6] * nz;
                                float az = m[8] * nx + m[9] * ny + m[10] * nz;
                                nx = ax; ny = ay; nz = az;
                            }
                        }
                        shape.Positions[v * 3] = x; shape.Positions[v * 3 + 1] = y; shape.Positions[v * 3 + 2] = z;
                        if (hasNormal)
                        {
                            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                            if (len > 1e-8f) { nx /= len; ny /= len; nz /= len; }
                            shape.Normals[v * 3] = nx; shape.Normals[v * 3 + 1] = ny; shape.Normals[v * 3 + 2] = nz;
                        }
                    }

                    if (wsum > 1e-6f)
                    {
                        // Keep the remaining weights summing to one so dropped bones don't shrink the vertex.
                        if (MathF.Abs(wsum - 1f) > 1e-4f)
                            for (int k = 0; k < 4; k++) shape.Weights[baseIndex + k] /= wsum;
                    }
                    else if (canBake)
                    {
                        // Nothing left: ride the nearest bone so the vertex doesn't stay frozen in place.
                        shape.Joints[baseIndex] = (ushort)NearestBone(bindWorld, boneCount, x, y, z);
                        shape.Weights[baseIndex] = 1f;
                    }

                    if (bake)
                    {
                        if (bounds == null) bounds = new[] { x, y, z, x, y, z };
                        else
                        {
                            if (x < bounds[0]) bounds[0] = x; if (y < bounds[1]) bounds[1] = y; if (z < bounds[2]) bounds[2] = z;
                            if (x > bounds[3]) bounds[3] = x; if (y > bounds[4]) bounds[4] = y; if (z > bounds[5]) bounds[5] = z;
                        }
                    }
                }
            }
            return bounds;
        }

        private static int MapSkinBone(string name, Dictionary<string, int> byName)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (byName.TryGetValue(name, out int bone)) return bone;
            if (name.EndsWith("_skin", StringComparison.OrdinalIgnoreCase) &&
                byName.TryGetValue(name.Substring(0, name.Length - 5), out bone))
                return bone;
            return -1;
        }

        private static int NearestBone(float[] bindWorld, int boneCount, float x, float y, float z)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int b = 0; b < boneCount; b++)
            {
                float dx = bindWorld[b * 12 + 3] - x, dy = bindWorld[b * 12 + 7] - y, dz = bindWorld[b * 12 + 11] - z;
                float d = dx * dx + dy * dy + dz * dz;
                if (d < bestD) { bestD = d; best = b; }
            }
            return best;
        }

        private static void MulAffine3x4(float[] a, int ao, float[] b, int bo, float[] dst, int o)
        {
            for (int r = 0; r < 3; r++)
            {
                float a0 = a[ao + r * 4], a1 = a[ao + r * 4 + 1], a2 = a[ao + r * 4 + 2], a3 = a[ao + r * 4 + 3];
                dst[o + r * 4] = a0 * b[bo] + a1 * b[bo + 4] + a2 * b[bo + 8];
                dst[o + r * 4 + 1] = a0 * b[bo + 1] + a1 * b[bo + 5] + a2 * b[bo + 9];
                dst[o + r * 4 + 2] = a0 * b[bo + 2] + a1 * b[bo + 6] + a2 * b[bo + 10];
                dst[o + r * 4 + 3] = a0 * b[bo + 3] + a1 * b[bo + 7] + a2 * b[bo + 11] + a3;
            }
        }

        private static void InvertAffine3x4(float[] m, int o, float[] dst, int d)
        {
            double a = m[o], b = m[o + 1], c = m[o + 2], e = m[o + 4], f = m[o + 5], g = m[o + 6], h = m[o + 8], i = m[o + 9], j = m[o + 10];
            double det = a * (f * j - g * i) - b * (e * j - g * h) + c * (e * i - f * h);
            if (Math.Abs(det) < 1e-12)
            {
                for (int k = 0; k < 12; k++) dst[d + k] = (k == 0 || k == 5 || k == 10) ? 1f : 0f;
                return;
            }
            double id = 1.0 / det;
            double r0 = (f * j - g * i) * id, r1 = (c * i - b * j) * id, r2 = (b * g - c * f) * id;
            double r3 = (g * h - e * j) * id, r4 = (a * j - c * h) * id, r5 = (c * e - a * g) * id;
            double r6 = (e * i - f * h) * id, r7 = (b * h - a * i) * id, r8 = (a * f - b * e) * id;
            double tx = m[o + 3], ty = m[o + 7], tz = m[o + 11];
            dst[d] = (float)r0; dst[d + 1] = (float)r1; dst[d + 2] = (float)r2; dst[d + 3] = (float)-(r0 * tx + r1 * ty + r2 * tz);
            dst[d + 4] = (float)r3; dst[d + 5] = (float)r4; dst[d + 6] = (float)r5; dst[d + 7] = (float)-(r3 * tx + r4 * ty + r5 * tz);
            dst[d + 8] = (float)r6; dst[d + 9] = (float)r7; dst[d + 10] = (float)r8; dst[d + 11] = (float)-(r6 * tx + r7 * ty + r8 * tz);
        }
    }
}
