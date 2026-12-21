using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace F76ManagerApp.Managers
{
    public static partial class HkxAnimationReader
    {
        public sealed class ActorModel
        {
            public string Status { get; set; } = "not_found";
            public string Path { get; set; } = "";
            public List<NifMeshReader.Shape> Shapes { get; } = new List<NifMeshReader.Shape>();
            public List<byte[]> TexturePngs { get; } = new List<byte[]>();
            public float[] Bounds { get; set; }
            public int VertexCount { get; set; }
            public int TriangleCount { get; set; }
            public int Skipped { get; set; }
        }

        private static readonly Regex DismemberCapName = new Regex(@"cap(s)?(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly string[] CompanionSkipWords =
        {
            "replace", "gib", "gore", "blood", "withered", "child", "facebones", "helmet", "hat", "band",
            "rear", "statue", "glow", "fx", "armor", "armour", "mask", "ao"
        };

        /// <summary>
        /// Loads the creature model for an animation preview: the body plus its separate head and hands,
        /// without gore caps, effect shells or dirt overlays the game only shows on demand.
        /// </summary>
        public static ActorModel LoadActorModel(string entryPath, string context, Result anim, Action<string> logger = null, bool vanillaOnly = false)
        {
            var model = new ActorModel();
            if (anim?.Bones == null) return model;
            var parts = new List<(byte[] Bytes, string Context, int Slot)>();
            string[] robotParts = RobotAssembly(entryPath);
            if (robotParts.Length > 0)
            {
                // Robots are put together from shared part files; there is no single body mesh.
                var available = new List<(string Path, string Context, int Rank)>();
                foreach (string root in robotParts.Select(p => p.Substring(0, p.IndexOf('/', "meshes/actors/".Length) + 1)).Distinct())
                    CollectBodyCandidates(root, context, available, vanillaOnly);
                foreach (string spec in robotParts)
                {
                    // "part.nif@2" mounts a part on the third arm slot: its "|0" bones become "|2".
                    int at = spec.IndexOf('@');
                    string part = at < 0 ? spec : spec.Substring(0, at);
                    int slot = at < 0 ? 0 : int.Parse(spec.Substring(at + 1));
                    var hit = available.FirstOrDefault(c => string.Equals(c.Path, part, StringComparison.OrdinalIgnoreCase));
                    if (hit.Path == null) continue;
                    byte[] bytes = TryReadAssetBytes(hit.Path, hit.Context, logger, vanillaOnly);
                    if (bytes == null || bytes.Length == 0) continue;
                    parts.Add((bytes, hit.Context, slot));
                    if (model.Path.Length == 0) model.Path = part;
                }
                model.Status = parts.Count > 0 ? "ok" : "not_found";
            }
            if (parts.Count == 0)
            {
                BodyHit body = ResolveActorBody(entryPath, context, anim.Bones, logger, vanillaOnly);
                model.Status = body.Status ?? "not_found";
                model.Path = body.Path ?? "";
                if (!body.Ok || body.Bytes == null) return model;

                string bodyContext = !string.IsNullOrWhiteSpace(body.Context) ? body.Context : context;
                parts.Add((body.Bytes, bodyContext, 0));
                parts.AddRange(ResolveCompanionParts(entryPath, context, body.Path, anim.Bones, logger, vanillaOnly).Select(p => (p.Bytes, p.Context, 0)));
            }

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            foreach (var (bytes, ctx, slot) in parts)
            {
                NifMeshReader.Result mesh = NifMeshReader.ReadSkinned(bytes, ctx, logger, vanillaOnly);
                if (!mesh.Ok || mesh.Shapes.Count == 0) continue;
                if (slot > 0)
                {
                    foreach (NifMeshReader.Shape shape in mesh.Shapes)
                    {
                        if (shape.SkinBones == null) continue;
                        for (int i = 0; i < shape.SkinBones.Count; i++)
                        {
                            string bone = shape.SkinBones[i] ?? "";
                            if (bone.EndsWith("|0", StringComparison.Ordinal))
                                shape.SkinBones[i] = bone.Substring(0, bone.Length - 1) + slot;
                        }
                    }
                }
                RemapSkinToSkeleton(mesh, anim.Bones, anim.InverseBind);
                int textureOffset = model.TexturePngs.Count;
                model.TexturePngs.AddRange(mesh.TexturePngs);
                model.Skipped += mesh.Skipped;
                foreach (NifMeshReader.Shape shape in mesh.Shapes)
                {
                    if (!IsPreviewShape(shape)) { model.Skipped++; continue; }
                    if (shape.Texture >= 0) shape.Texture += textureOffset;
                    model.Shapes.Add(shape);
                    float[] p = shape.Positions;
                    model.VertexCount += p.Length / 3;
                    model.TriangleCount += (shape.Indices?.Length ?? 0) / 3;
                    for (int i = 0; i + 2 < p.Length; i += 3)
                    {
                        if (p[i] < minX) minX = p[i];
                        if (p[i + 1] < minY) minY = p[i + 1];
                        if (p[i + 2] < minZ) minZ = p[i + 2];
                        if (p[i] > maxX) maxX = p[i];
                        if (p[i + 1] > maxY) maxY = p[i + 1];
                        if (p[i + 2] > maxZ) maxZ = p[i + 2];
                    }
                }
            }

            if (model.Shapes.Count == 0)
            {
                if (model.Status == "ok") model.Status = "no_match";
                return model;
            }
            model.Status = "ok";
            if (minX <= maxX)
            {
                model.Bounds = new[] { minX, minY, minZ, maxX, maxY, maxZ };
                // Hovering robots and lunging creatures leave their bind-pose box: frame the moving skeleton too,
                // unless far-off helper bones would shrink the creature to a speck.
                if (anim.MaxX >= anim.MinX)
                {
                    float[] u =
                    {
                        Math.Min(minX, anim.MinX), Math.Min(minY, anim.MinY), Math.Min(minZ, anim.MinZ),
                        Math.Max(maxX, anim.MaxX), Math.Max(maxY, anim.MaxY), Math.Max(maxZ, anim.MaxZ)
                    };
                    static float Diag(float[] b) => MathF.Sqrt((b[3] - b[0]) * (b[3] - b[0]) + (b[4] - b[1]) * (b[4] - b[1]) + (b[5] - b[2]) * (b[5] - b[2]));
                    if (Diag(u) <= Diag(model.Bounds) * 1.6f) model.Bounds = u;
                }
            }
            return model;
        }

        private const string RobotParts = "meshes/actors/robot/parts/";

        // Stock loadouts for each robot rig, picked from the folder its animation lives in.
        private static string[] RobotAssembly(string entryPath)
        {
            string lower = (entryPath ?? "").Replace('\\', '/').ToLowerInvariant();
            string[] names;
            if (lower.Contains("actors/robot/animations/") || lower.Contains("/handycreateabot/animations/"))
                names = new[]
                {
                    "torsohandy", "legshandythruster",
                    "modtorsohandyeye@0", "modtorsohandyeye@1", "modtorsohandyeye@2",
                    "armstypea1@0", "armstypea1@1", "armstypea1@2",
                    "sawhand@0", "flamethrowerhand@1", "pincherhand@2"
                };
            else if (lower.Contains("/createabot/animations/protectron/"))
                names = new[] { "torsoprotectron", "headprotectron", "legsprotectron", "armleftprotectron", "armrightprotectron", "handleftprotectronclaw", "handrightprotectronclaw" };
            else if (lower.Contains("/createabot/animations/assaultron/"))
                names = new[] { "torsoassaultron", "headassaultron", "legsassaultron", "armleftassaultron", "armrightassaultron", "handleftassaultronclaw", "handrightassaultronclaw" };
            else if (lower.Contains("/createabot/animations/sentrybot/"))
                names = new[] { "torsosentrybot", "headsentrytype1", "legssentrybot", "armleftsentrybot", "armrightsentrybot", "handleftmachinegun", "handrightmachinegun" };
            else if (lower.Contains("/createabot/animations/robobrain/"))
                return new[] { "torsorobobrain", "headrobobrain", "legsrobobrain", "armleftrobobrain", "armrightrobobrain", "handleftrobobrainclaw", "handrightrobobrainclaw" }
                    .Select(n => "meshes/actors/dlc01/robot/parts/robobrain/" + n + ".nif").ToArray();
            else if (lower.Contains("/createabot/animations/guardianbot/"))
                return new[] { "meshes/actors/createabot/guardianbot/guardianbotbase.nif", "meshes/actors/createabot/guardianbot/torsoguardianbot.nif" };
            else
                return Array.Empty<string>();
            return names.Select(n => n.Contains('@') ? RobotParts + n.Replace("@", ".nif@") : RobotParts + n + ".nif").ToArray();
        }

        public static bool IsPreviewShape(NifMeshReader.Shape shape)
        {
            if (shape == null) return false;
            string name = (shape.Name ?? "").Trim();
            string lower = name.ToLowerInvariant();
            if (lower == "esp_outline" || lower == "esp_rim") return false;
            if (shape.Hidden) return false;
            // Glow shells, blur planes and blood splats without a texture of their own.
            if (shape.IsEffect && shape.TextureStatus != "ok") return false;
            // Dismemberment caps, cripple wounds and dirt overlays.
            if (DismemberCapName.IsMatch(name)) return false;
            if (lower.Contains("stump") || lower.Contains("cripple") || lower.Contains("gore") || lower.Contains("dirt")) return false;
            string material = System.IO.Path.GetFileName((shape.Material ?? "").Replace('\\', '/')).ToLowerInvariant();
            if (material.Contains("explodedmeat") || material.Contains("crippleblood") || material.StartsWith("gore", StringComparison.Ordinal)) return false;
            return true;
        }

        // Heads and hands that ship as their own NIF next to the body (humans, ghouls, scorched, super mutants).
        private static List<(byte[] Bytes, string Context)> ResolveCompanionParts(
            string entryPath, string context, string bodyPath, IReadOnlyList<Bone> skeletonBones, Action<string> logger, bool vanillaOnly)
        {
            var result = new List<(byte[] Bytes, string Context)>();
            string bodyNorm = (bodyPath ?? "").Replace('\\', '/').Trim().TrimStart('/');
            string actorRoot = ActorRoots((entryPath ?? "").Replace('\\', '/').Trim().TrimStart('/'))
                .FirstOrDefault(r => bodyNorm.StartsWith(r, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(actorRoot) || string.IsNullOrEmpty(bodyNorm)) return result;
            string bodyDir = bodyNorm.Contains('/') ? bodyNorm.Substring(0, bodyNorm.LastIndexOf('/') + 1).ToLowerInvariant() : "";
            string bodyName = System.IO.Path.GetFileNameWithoutExtension(bodyNorm).ToLowerInvariant();
            if (bodyName.Contains("head")) return result;
            bool female = bodyName.Contains("female");
            bool firstPerson = bodyName.StartsWith("1stperson", StringComparison.Ordinal);

            var skeletonNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Bone bone in skeletonBones)
                if (!string.IsNullOrEmpty(bone?.Name)) skeletonNames.Add(bone.Name);

            var candidates = new List<(string Path, string Context, int Rank)>();
            CollectBodyCandidates(actorRoot, context, candidates, vanillaOnly);

            foreach (string kind in new[] { "head", "hands" })
            {
                var picks = candidates
                    .Where(c =>
                    {
                        string lower = c.Path.ToLowerInvariant();
                        if (!lower.StartsWith(bodyDir, StringComparison.Ordinal) || lower.IndexOf('/', bodyDir.Length) >= 0) return false;
                        string name = System.IO.Path.GetFileNameWithoutExtension(lower);
                        if (!name.Contains(kind)) return false;
                        if (kind == "head" && name.Contains("hands")) return false;
                        if (name.Contains("female") != female) return false;
                        if (name.StartsWith("1stperson", StringComparison.Ordinal) != firstPerson) return false;
                        if (firstPerson) name = name.Substring(9);
                        return !CompanionSkipWords.Any(w => name.Contains(w));
                    })
                    .OrderBy(c => System.IO.Path.GetFileName(c.Path).Length)
                    .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
                    .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .Take(3);
                foreach (var (path, ctx, _) in picks)
                {
                    byte[] bytes = TryReadAssetBytes(path, ctx, logger, vanillaOnly);
                    if (bytes == null || bytes.Length == 0) continue;
                    List<string> skinBones = NifMeshReader.PeekSkinBoneNames(bytes, logger);
                    if (skinBones.Count == 0) continue;
                    int matched = CountSkeletonMatches(skinBones, skeletonNames);
                    if (matched == 0 || matched < skinBones.Count * 0.6f) continue;
                    result.Add((bytes, ctx));
                    break;
                }
            }
            return result;
        }
    }
}
