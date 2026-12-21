using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Xform = F76ManagerApp.Managers.Esp.EspAttachFrame.Xform;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>One catalog entry matched by an imported BA2, with the look found in its mesh.</summary>
    public sealed class EspImportedPick
    {
        public string EntryId { get; set; } = "";
        /// <summary>Parts the BA2 really changes. Null when it changes all of them.</summary>
        public List<string>? PartIds { get; set; }
        public EspLook? Look { get; set; }
        /// <summary>Some of what the mod did to this entry can't be kept.</summary>
        public bool LostParts { get; set; }
    }

    /// <summary>A shape a mod added to a mesh, kept as raw blocks so it can be written back unchanged.</summary>
    public sealed class EspImportedShape
    {
        public string Type { get; set; } = "BSTriShape";
        public byte[] Block { get; set; } = Array.Empty<byte>();
        /// <summary>Pose inside the group: tx ty tz, 3x3 rotation, scale.</summary>
        public float[] Pose { get; set; } = Array.Empty<float>();
        public string ShaderType { get; set; } = "BSEffectShaderProperty";
        /// <summary>Set when the colors live in the mesh itself instead of a material file.</summary>
        public byte[]? InlineShader { get; set; }
        public string? Material { get; set; }
        public byte[]? MaterialBytes { get; set; }
        public byte[]? Alpha { get; set; }
        public float R { get; set; } = 1f;
        public float G { get; set; } = 1f;
        public float B { get; set; } = 1f;
    }

    public sealed class EspImportedGroup
    {
        public float[] Pose { get; set; } = Array.Empty<float>();
        public bool Spin { get; set; }
        /// <summary>Time for one full turn. Negative turns the other way.</summary>
        public float SpinSeconds { get; set; } = EspNifWriter.MarkerSpinSeconds;
        public bool Billboard { get; set; }
        public List<EspImportedShape> Shapes { get; set; } = new();
    }

    public sealed class EspImportedMesh
    {
        /// <summary>Depth setting the look started with. Markers keep their own until the user flips it.</summary>
        public bool ThroughWalls { get; set; } = true;
        public List<EspImportedGroup> Groups { get; set; } = new();
        /// <summary>Shapes the mod laid over the item to make it glow.</summary>
        public List<EspImportedShape> Glow { get; set; } = new();
        public bool GlowFalloff { get; set; }
        public float R { get; set; }
        public float G { get; set; }
        public float B { get; set; }
        public float Alpha { get; set; }
        public float Strength { get; set; }
    }

    /// <summary>Markers taken from another mod, saved next to the ESP projects.</summary>
    public sealed class EspImportedMarkers
    {
        public Dictionary<string, EspImportedMesh> Meshes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Textures the marker materials need that only exist in the source BA2.</summary>
        public Dictionary<string, byte[]> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        private static readonly object Gate = new();
        private static string _cachedPath = "";
        private static EspImportedMarkers? _cached;

        public static string Folder => Path.Combine(AppPaths.SettingsFolder, "esp", "imports");

        /// <summary>Returns the id looks use to point at these markers.</summary>
        public string Save()
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(this);
            string id = Convert.ToHexString(SHA256.HashData(json))[..16].ToLowerInvariant();
            string path = PathFor(id);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Folder);
                string temp = path + ".tmp";
                using (var fs = File.Create(temp))
                using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                    gz.Write(json);
                File.Move(temp, path, overwrite: true);
            }
            return id;
        }

        public static EspImportedMarkers? Load(string? id)
        {
            if (string.IsNullOrWhiteSpace(id) || !id.All(Uri.IsHexDigit)) return null;
            string path = PathFor(id);
            lock (Gate)
            {
                if (_cached != null && string.Equals(_cachedPath, path, StringComparison.OrdinalIgnoreCase))
                    return _cached;
                try
                {
                    if (!File.Exists(path)) return null;
                    using var fs = File.OpenRead(path);
                    using var gz = new GZipStream(fs, CompressionMode.Decompress);
                    var loaded = JsonSerializer.Deserialize<EspImportedMarkers>(gz);
                    if (loaded == null) return null;
                    loaded.Meshes = new(loaded.Meshes, StringComparer.OrdinalIgnoreCase);
                    loaded.Files = new(loaded.Files, StringComparer.OrdinalIgnoreCase);
                    _cached = loaded;
                    _cachedPath = path;
                    return loaded;
                }
                catch { return null; }
            }
        }

        public EspImportedMesh? ForMesh(string mesh) =>
            Meshes.TryGetValue(EspMeshResolver.NormalizeMesh(mesh), out var found) ? found : null;

        private static string PathFor(string id) => Path.Combine(Folder, id + ".json.gz");
    }

    /// <summary>
    /// Works out what a mod did to a game mesh: the glow on the item itself, and
    /// any markers floating around it. The vanilla mesh tells the two apart.
    /// </summary>
    public static class EspModReader
    {
        /// <summary>Glow mode and marker kind that keep what the mod already had.</summary>
        public const string Original = "original";

        public sealed class MeshResult
        {
            public EspLook? Look { get; set; }
            public EspImportedMesh? Markers { get; set; }
            /// <summary>The mod changed more than a glow or marker, and that part can't be kept.</summary>
            public bool LostParts { get; set; }
        }

        /// <summary>Reads a material by path. Returns null when it does not exist.</summary>
        public delegate byte[]? FileReader(string path);

        private sealed class Geo
        {
            public string Name = "";
            public int Block;
            public string Type = "";
            public Xform World;
            public List<int> Path = new();
            public string ShaderType = "";
            public string Material = "";
            public int Shader = -1;
            public bool Skinned;
            public int Verts, Tris;
            public float X, Y, Z, Radius;
        }

        private sealed class ShaderInfo
        {
            public float R = 1, G = 1, B = 1, Alpha = 1, Strength = 1;
            public bool ThroughWalls, Falloff, Hologram;
            public byte[]? Inline;
            public string? Material;
            public byte[]? MaterialBytes;
        }

        public static MeshResult Read(byte[] modNif, byte[]? vanillaNif, FileReader readFile)
        {
            var result = new MeshResult();
            if (!EspNifWriter.TryOpen(modNif, out var mod)) return result;
            var modGeo = Collect(mod);
            if (modGeo.Count == 0) return result;

            var vanillaGeo = vanillaNif != null && EspNifWriter.TryOpen(vanillaNif, out var vanilla)
                ? Collect(vanilla)
                : new List<Geo>();

            var body = MatchBody(mod, modGeo, vanillaGeo, out var converted);
            var anchors = body.Concat(vanillaGeo).ToList();
            // Skinned parts need the mod's own skeleton, and a swapped model has no vanilla body left.
            bool swapped = vanillaGeo.Count > 0 && body.Count == 0;
            result.LostParts = swapped ||
                               modGeo.Any(g => g.Skinned && !body.Contains(g) && g.ShaderType != "BSEffectShaderProperty");
            if (swapped && modGeo.All(g => g.ShaderType != "BSEffectShaderProperty")) return result;

            var markers = new List<Geo>();
            var overlays = new List<Geo>();
            foreach (var g in modGeo)
            {
                if (body.Contains(g)) continue;
                bool overlay = g.Skinned || (!IsFloating(mod, g) && anchors.Any(a => Overlaps(g, a)));
                if (!overlay) markers.Add(g);
                else if (g.ShaderType == "BSEffectShaderProperty") overlays.Add(g);
            }

            var groups = BuildGroups(mod, markers, readFile);
            Geo? glow = converted.Concat(overlays).FirstOrDefault(g =>
            {
                var color = ReadShader(mod, g.Shader, readFile);
                return Math.Max(color.R, Math.Max(color.G, color.B)) > 0.02f;
            });
            if (glow == null && groups.Count == 0) return result;
            var kept = new EspImportedMesh { Groups = groups };

            var look = new EspLook { Mode = "none", Marker = "none" };
            if (glow != null)
            {
                var info = ReadShader(mod, glow.Shader, readFile);
                // Our own glow has a matching mode. Anything else is kept as the mod made it,
                // except skinned copies, which have to be rebuilt to follow the skeleton.
                if (converted.Contains(glow)) look.Mode = info.Hologram ? "hologram" : "fill";
                else if (glow.Name == "esp_outline") look.Mode = "outline";
                else if (glow.Name == "esp_rim") look.Mode = "rim";
                else if (!overlays.Any(o => o.Skinned) &&
                         overlays.All(o => TryKeepShape(mod, o, o.World, readFile, kept.Glow)))
                {
                    look.Mode = Original;
                    kept.GlowFalloff = info.Falloff;
                }
                else
                {
                    kept.Glow.Clear();
                    look.Mode = info.Falloff ? "rim" : "fill";
                }
                look.R = info.R;
                look.G = info.G;
                look.B = info.B;
                look.Alpha = Math.Clamp(info.Alpha, 0.1f, 1f);
                float strength = look.Mode == "hologram" ? info.Strength / EspMaterialWriter.HologramColorScale : info.Strength;
                look.Strength = Math.Clamp(strength, 0.3f, 6f);
                look.ThroughWalls = info.ThroughWalls;
                if (look.Mode == "hologram") look.HologramSpeed = EspNifWriter.ReadHologramSpeed(mod, glow.Shader);
            }
            if (groups.Count > 0)
            {
                var first = groups.SelectMany(g => g.Shapes)
                    .FirstOrDefault(s => s.ShaderType == "BSEffectShaderProperty") ?? groups[0].Shapes[0];
                look.Marker = Original;
                look.MarkerHeight = 1f;
                look.MarkerSpin = groups.Any(g => g.Spin);
                if (glow == null)
                {
                    look.R = first.R;
                    look.G = first.G;
                    look.B = first.B;
                }
            }
            if (groups.Count > 0 || kept.Glow.Count > 0)
            {
                kept.ThroughWalls = look.ThroughWalls;
                kept.R = look.R;
                kept.G = look.G;
                kept.B = look.B;
                kept.Alpha = look.Alpha;
                kept.Strength = look.Strength;
                result.Markers = kept;
            }
            result.Look = look;
            return result;
        }

        private static List<Geo> Collect(EspNifWriter.NifFile nif)
        {
            var found = new List<Geo>();
            var seen = new HashSet<int>();

            void Walk(int index, Xform parent, List<int> path)
            {
                if (index < 0 || index >= nif.Blocks.Count || !seen.Add(index)) return;
                string type = nif.TypeOf(index);
                byte[] block = nif.Blocks[index];
                // New markers are written under the root, so poses are relative to it.
                Xform world = index == 0 ? Xform.Identity : EspAttachFrame.Mul(parent, EspNifWriter.ReadPose(block));
                if (EspNifWriter.IsGeometry(type))
                {
                    if (!EspNifWriter.TryReadShapeHeader(block, nif.BsVersion, out var h)) return;
                    EspAttachFrame.TransformPoint(world, h.X, h.Y, h.Z, out float x, out float y, out float z);
                    found.Add(new Geo
                    {
                        Name = nif.NameOf(block),
                        Block = index,
                        Type = type,
                        World = world,
                        Path = path,
                        Shader = h.Shader,
                        ShaderType = nif.TypeOf(h.Shader),
                        Material = h.Shader >= 0 && h.Shader < nif.Blocks.Count
                            ? GameTextureIndex.Normalize(nif.NameOf(nif.Blocks[h.Shader]))
                            : "",
                        Skinned = h.Skin >= 0,
                        Verts = h.Verts,
                        Tris = h.Tris,
                        X = x, Y = y, Z = z,
                        Radius = Math.Abs(h.Radius * world.Scale)
                    });
                    return;
                }
                if (!type.EndsWith("Node", StringComparison.Ordinal)) return;
                var next = new List<int>(path) { index };
                foreach (int child in EspNifWriter.ChildrenOf(block))
                    Walk(child, world, next);
            }

            Walk(0, Xform.Identity, new List<int>());
            return found;
        }

        /// <summary>Find the game's own shapes inside the modded mesh.</summary>
        private static HashSet<Geo> MatchBody(
            EspNifWriter.NifFile nif, List<Geo> mod, List<Geo> vanilla, out List<Geo> converted)
        {
            var body = new HashSet<Geo>();
            converted = new List<Geo>();
            if (vanilla.Count == 0)
            {
                foreach (var g in mod.Where(g => g.ShaderType != "BSEffectShaderProperty")) body.Add(g);
                // Without the game's mesh, our own mods can still be told apart by what we named.
                if (mod.Any(g => g.Material.StartsWith(OwnMaterials, StringComparison.Ordinal)))
                {
                    foreach (var g in mod.Where(g => !body.Contains(g) && !IsAddedByUs(nif, g)).ToList())
                    {
                        body.Add(g);
                        if (g.Material.StartsWith(OwnMaterials, StringComparison.Ordinal)) converted.Add(g);
                    }
                }
                return body;
            }
            foreach (var v in vanilla)
            {
                var match = mod.Where(m => !body.Contains(m) && m.Verts == v.Verts && m.Tris == v.Tris)
                    .Select(m => (Geo: m, Score:
                        (string.Equals(m.Name, v.Name, StringComparison.OrdinalIgnoreCase) ? 4 : 0) +
                        (SamePlace(m, v) ? 2 : 0) +
                        (m.ShaderType == v.ShaderType ? 1 : 0)))
                    .Where(m => m.Score >= 2)
                    .OrderByDescending(m => m.Score)
                    .FirstOrDefault().Geo;
                if (match == null) continue;
                body.Add(match);
                if (v.ShaderType == "BSLightingShaderProperty" && match.ShaderType == "BSEffectShaderProperty")
                    converted.Add(match);
            }
            // The game may have changed the mesh since the mod was made. Lit shapes
            // that keep a vanilla name are still the item itself.
            foreach (var g in mod)
            {
                if (g.ShaderType != "BSEffectShaderProperty" &&
                    vanilla.Any(v => string.Equals(v.Name, g.Name, StringComparison.OrdinalIgnoreCase)))
                    body.Add(g);
            }
            return body;
        }

        private const string OwnMaterials = "materials/f76manager/esp/";

        /// <summary>
        /// A marker, outline or rim copy we put next to the item. Repainted item shapes keep
        /// their own name and get a solid (g_) or hologram (h_) material.
        /// </summary>
        private static bool IsAddedByUs(EspNifWriter.NifFile nif, Geo g)
        {
            // Some items spin or face the camera by themselves, so only our own node names count.
            if (g.Name.StartsWith("esp_", StringComparison.Ordinal) ||
                g.Path.Any(i => i != 0 && nif.NameOf(nif.Blocks[i]).StartsWith("esp_", StringComparison.Ordinal))) return true;
            return g.Material.StartsWith(OwnMaterials, StringComparison.Ordinal) &&
                   !g.Material.StartsWith(OwnMaterials + "g_", StringComparison.Ordinal) &&
                   !g.Material.StartsWith(OwnMaterials + "h_", StringComparison.Ordinal);
        }

        private static float Distance(Geo a, Geo b)
        {
            float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
            return MathF.Sqrt(x * x + y * y + z * z);
        }

        private static bool SamePlace(Geo a, Geo b) =>
            Distance(a, b) <= Math.Max(1f, b.Radius * 0.1f) &&
            a.Radius <= b.Radius * 1.2f && a.Radius >= b.Radius * 0.8f;

        private static bool Overlaps(Geo g, Geo item) =>
            Distance(g, item) <= item.Radius * 0.3f + 2f &&
            g.Radius <= item.Radius * 1.6f && g.Radius >= item.Radius * 0.6f;

        private static bool IsFloating(EspNifWriter.NifFile nif, Geo g) =>
            g.Path.Any(i => i != 0 && (nif.TypeOf(i) == "NiBillboardNode" || IsSpinning(nif, i) ||
                                       string.Equals(nif.NameOf(nif.Blocks[i]), "esp_marker", StringComparison.Ordinal)));

        private static bool IsSpinning(EspNifWriter.NifFile nif, int node) =>
            nif.TypeOf(EspNifWriter.ControllerOf(nif.Blocks[node])) == "NiTransformController";

        private static List<EspImportedGroup> BuildGroups(
            EspNifWriter.NifFile nif, List<Geo> markers, FileReader readFile)
        {
            var groups = new Dictionary<int, (EspImportedGroup Group, Xform World)>();
            foreach (var g in markers)
            {
                // Shapes turn around the node that carries the animation.
                int pivot = g.Path.LastOrDefault(i => i != 0 && IsSpinning(nif, i));
                if (pivot == 0) pivot = g.Path.LastOrDefault(i => i != 0 && nif.TypeOf(i) == "NiBillboardNode");
                if (pivot == 0) pivot = g.Path.FirstOrDefault(i => i != 0);

                // A shape sitting straight under the root has no marker node of its own.
                int key = pivot == 0 ? -1 - g.Block : pivot;
                if (!groups.TryGetValue(key, out var entry))
                {
                    Xform world = Xform.Identity;
                    if (pivot == 0)
                    {
                        world.Tx = g.World.Tx; world.Ty = g.World.Ty; world.Tz = g.World.Tz;
                    }
                    else
                    {
                        foreach (int i in g.Path.Where(i => i != 0))
                        {
                            world = EspAttachFrame.Mul(world, EspNifWriter.ReadPose(nif.Blocks[i]));
                            if (i == pivot) break;
                        }
                    }
                    entry = (new EspImportedGroup
                    {
                        Pose = ToPose(world),
                        Spin = pivot != 0 && IsSpinning(nif, pivot),
                        SpinSeconds = EspNifWriter.ReadSpinSeconds(nif, pivot),
                        Billboard = pivot != 0 && nif.TypeOf(pivot) == "NiBillboardNode"
                    }, world);
                }

                if (!EspAttachFrame.TryInvert(entry.World, out var inverse)) continue;
                if (TryKeepShape(nif, g, EspAttachFrame.Mul(inverse, g.World), readFile, entry.Group.Shapes))
                    groups[key] = entry;
            }
            return groups.Values.Select(v => v.Group).ToList();
        }

        private static bool TryKeepShape(
            EspNifWriter.NifFile nif, Geo g, in Xform pose, FileReader readFile, List<EspImportedShape> into)
        {
            var info = ReadShader(nif, g.Shader, readFile);
            if (info.Inline == null && info.Material == null) return false;
            if (!EspNifWriter.TryDetachShape(nif, g.Block, out var block, out var alpha)) return false;
            into.Add(new EspImportedShape
            {
                Type = g.Type,
                Block = block,
                Pose = ToPose(pose),
                ShaderType = g.ShaderType,
                InlineShader = info.Inline,
                Material = info.Material,
                MaterialBytes = info.MaterialBytes,
                Alpha = alpha,
                R = info.R, G = info.G, B = info.B
            });
            return true;
        }

        private static ShaderInfo ReadShader(EspNifWriter.NifFile nif, int shader, FileReader readFile)
        {
            var info = new ShaderInfo();
            if (shader < 0 || shader >= nif.Blocks.Count) return info;
            byte[] block = nif.Blocks[shader];
            string material = nif.NameOf(block);
            float r, g, b, scale, alpha;
            if (material.Length == 0)
            {
                if (nif.TypeOf(shader) != "BSEffectShaderProperty" ||
                    !EspNifWriter.TryReadInlineEffect(block, out var inline)) return info;
                info.Inline = EspNifWriter.DetachBlock(block);
                (r, g, b, alpha, scale) = (inline.R, inline.G, inline.B, inline.Alpha, inline.Scale);
                info.ThroughWalls = !inline.DepthTest;
                info.Falloff = inline.Falloff;
            }
            else
            {
                info.Material = GameTextureIndex.Normalize(material);
                info.MaterialBytes = readFile(info.Material);
                if (info.MaterialBytes == null ||
                    !EspMaterialWriter.TryReadBgemPaint(info.MaterialBytes, out var paint)) return info;
                (r, g, b, alpha, scale) = (paint.R, paint.G, paint.B, paint.Alpha, paint.Scale);
                info.ThroughWalls = !paint.DepthTest;
                info.Falloff = paint.Falloff;
                info.Hologram = EspMaterialWriter.IsHologramDiffuse(paint.Diffuse);
            }

            // Some tools write colors far above 1 for extra glow. Keep the hue, move the rest to strength.
            float peak = Math.Max(r, Math.Max(g, b));
            if (peak > 1f)
            {
                r /= peak; g /= peak; b /= peak;
                scale *= peak;
            }
            info.R = Math.Clamp(r, 0f, 1f);
            info.G = Math.Clamp(g, 0f, 1f);
            info.B = Math.Clamp(b, 0f, 1f);
            info.Alpha = alpha;
            info.Strength = scale;
            return info;
        }

        internal static float[] ToPose(in Xform x) => new[]
        {
            x.Tx, x.Ty, x.Tz, x.R0, x.R1, x.R2, x.R3, x.R4, x.R5, x.R6, x.R7, x.R8, x.Scale
        };

        internal static Xform FromPose(float[]? p)
        {
            if (p is not { Length: 13 }) return Xform.Identity;
            return new Xform
            {
                Tx = p[0], Ty = p[1], Tz = p[2],
                R0 = p[3], R1 = p[4], R2 = p[5],
                R3 = p[6], R4 = p[7], R5 = p[8],
                R6 = p[9], R7 = p[10], R8 = p[11],
                Scale = p[12]
            };
        }

        /// <summary>
        /// Where a group ends up in actor space after the user's size, height, move
        /// and rotate changes. Everything turns and scales around the first group.
        /// </summary>
        internal static Xform PoseGroup(EspImportedMesh mesh, int group, EspLook look, in Xform attachFrame)
        {
            var origin = EspAttachFrame.Mul(attachFrame, FromPose(mesh.Groups[0].Pose));
            var edit = EspAttachFrame.FromEulerDegrees(look.MarkerRotPitch, look.MarkerRotRoll, look.MarkerRotYaw);
            edit.Scale = EspMarkerFactory.NormalizeMarkerScale(look.MarkerHeight);
            edit.Tx = origin.Tx + look.MarkerOffsetX;
            edit.Ty = origin.Ty + look.MarkerOffsetY;
            edit.Tz = origin.Tz + look.MarkerOffsetZ +
                      EspMarkerFactory.NormalizeMarkerGap(look.MarkerGap) - EspMarkerFactory.DefaultMarkerGap;
            var back = Xform.Identity;
            back.Tx = -origin.Tx;
            back.Ty = -origin.Ty;
            back.Tz = -origin.Tz;
            var pose = EspAttachFrame.Mul(attachFrame, FromPose(mesh.Groups[group].Pose));
            return EspAttachFrame.Mul(edit, EspAttachFrame.Mul(back, pose));
        }

        /// <summary>A marker that never turned starts to when the user switches Spin on.</summary>
        internal static bool ShouldSpin(EspImportedMesh mesh, int group, EspLook look) =>
            look.MarkerSpin && !mesh.Groups[group].Billboard &&
            (mesh.Groups[group].Spin || !mesh.Groups.Any(g => g.Spin));

        /// <summary>Read every mesh in a BA2 and pair the results with the entries that use them.</summary>
        public static List<EspImportedPick> ReadArchive(
            string ba2Path, IReadOnlyCollection<string> entryPaths, EspCatalog catalog,
            Func<string, byte[]?>? vanillaMesh = null, FileReader? gameMaterial = null)
        {
            vanillaMesh ??= m => EspMeshResolver.TryReadMesh(m, out var b, out _) ? b : null;
            gameMaterial ??= p => EspMeshResolver.TryReadMaterial(p, out var b, out _) ? b : null;
            static string Key(string p) => (p ?? "").Replace('\\', '/').TrimStart('/').ToLowerInvariant();

            var inMod = new Dictionary<string, string>();
            foreach (var p in entryPaths) inMod[Key(p)] = p;
            byte[]? FromMod(string path) =>
                inMod.TryGetValue(Key(path), out var real) &&
                BA2Utility.TryReadEntryBytes(ba2Path, real, out var bytes, allowUnlimited: true)
                    ? bytes
                    : null;
            byte[]? ReadMaterial(string path) => FromMod(path) ?? gameMaterial(path);

            var meshes = entryPaths
                .Where(p => p.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                .Select(p => (Entry: p, Mesh: EspMeshResolver.NormalizeMesh(p)))
                .Where(p => catalog.MeshUsers.ContainsKey(p.Mesh))
                .DistinctBy(p => p.Mesh, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var found = new Dictionary<string, MeshResult>(StringComparer.OrdinalIgnoreCase);
            Parallel.ForEach(meshes, new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
            {
                MeshResult read;
                try
                {
                    byte[]? bytes = FromMod(p.Entry);
                    if (bytes == null) return;
                    read = Read(bytes, vanillaMesh(p.Mesh), ReadMaterial);
                }
                catch { return; } // one broken mesh must not stop the rest
                lock (found) found[p.Mesh] = read;
            });

            var saved = new EspImportedMarkers();
            foreach (var (mesh, read) in found.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                if (read.Markers == null) continue;
                saved.Meshes[mesh] = read.Markers;
                foreach (var shape in read.Markers.Groups.SelectMany(g => g.Shapes).Concat(read.Markers.Glow))
                {
                    if (shape.MaterialBytes == null ||
                        !EspMaterialWriter.TryReadSourceTextures(shape.MaterialBytes, out var slots, out _)) continue;
                    foreach (var slot in slots.Where(s => !string.IsNullOrWhiteSpace(s)))
                    {
                        string texture = Key(slot);
                        if (!texture.StartsWith("textures/", StringComparison.Ordinal)) texture = "textures/" + texture;
                        if (saved.Files.ContainsKey(texture)) continue;
                        if (FromMod(texture) is { Length: > 0 } dds) saved.Files[texture] = dds;
                    }
                }
            }
            if (saved.Meshes.Count > 0)
            {
                string id = saved.Save();
                foreach (var read in found.Values)
                {
                    if (read.Markers == null) continue;
                    read.Look!.MarkerSource = id;
                    read.Look.OriginalGlow = read.Markers.Glow.Count > 0;
                    read.Look.OriginalMarker = read.Markers.Groups.Count > 0;
                }
            }

            var inArchive = meshes.Select(m => m.Mesh).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var users = meshes.SelectMany(m => catalog.MeshUsers[m.Mesh]).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var picks = new List<(EspImportedPick Pick, int Looks)>();
            foreach (var entry in catalog.Entries.Where(e => users.Contains(e.Id)))
            {
                var parts = entry.Parts
                    .Where(p => inArchive.Contains(EspMeshResolver.NormalizeMesh(p.Mesh))).ToList();
                var looks = parts
                    .Select(p => found.TryGetValue(EspMeshResolver.NormalizeMesh(p.Mesh), out var r) ? r.Look : null)
                    .OfType<EspLook>().ToList();
                picks.Add((new EspImportedPick
                {
                    EntryId = entry.Id,
                    PartIds = parts.Count == entry.Parts.Count ? null : parts.Select(p => p.Id).ToList(),
                    Look = looks.FirstOrDefault(l => l.Mode != "none" && l.Marker != "none")
                           ?? looks.FirstOrDefault(l => l.Marker != "none")
                           ?? looks.FirstOrDefault(),
                    LostParts = parts.Any(p =>
                        found.TryGetValue(EspMeshResolver.NormalizeMesh(p.Mesh), out var r) && r.LostParts)
                }, looks.Select(l => (l.Mode, l.Marker, l.R, l.G, l.B)).Distinct().Count()));
            }
            // An entry has one look for all its parts, and the last entry using a mesh decides how it is
            // built. Entries that mix looks go first, so the ones that match exactly get the final say.
            return picks.OrderByDescending(p => p.Looks).Select(p => p.Pick).ToList();
        }
    }
}
