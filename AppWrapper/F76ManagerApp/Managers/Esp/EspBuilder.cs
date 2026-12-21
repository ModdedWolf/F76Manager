using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace F76ManagerApp.Managers.Esp
{
    public sealed class EspLook
    {
        public string Mode { get; set; } = "fill"; // fill | outline | rim | hologram | bright | none | original
        public float R { get; set; } = 0.1f;
        public float G { get; set; } = 1f;
        public float B { get; set; } = 0.25f;
        public float Alpha { get; set; } = 0.55f;
        public float Strength { get; set; } = 1f;
        public bool ThroughWalls { get; set; } = true;
        /// <summary>How fast a hologram moves and flickers. 1 is the speed of the game's own holograms.</summary>
        public float HologramSpeed { get; set; } = EspNifWriter.DefaultHologramSpeed;
        public string Marker { get; set; } = "none"; // none | beam | arrow | icon | letter | original
        /// <summary>Marker size scale (0.5–4). Values under 0.5 are treated as the default 1.5 (legacy gap fractions).</summary>
        public float MarkerHeight { get; set; } = 1.5f;
        /// <summary>Gap from body top to arrow tip in game units (0–512, default 32).</summary>
        public float MarkerGap { get; set; } = 32f;
        /// <summary>Text drawn for the Letter marker (A–Z, 0–9, spaces).</summary>
        public string? MarkerText { get; set; }
        /// <summary>Spin the marker node around Z (Player Vendors Rotating Marker).</summary>
        public bool MarkerSpin { get; set; } = true;
        /// <summary>Letter marker faces the player via NiBillboardNode (mutually exclusive with spin).</summary>
        public bool MarkerFaceCamera { get; set; }
        /// <summary>Center the letter on the item AABB / posed skin / assembled mid (letters only).</summary>
        public bool MarkerCenter { get; set; }
        /// <summary>Letter stroke style: block (default), rounded, or thin.</summary>
        public string? MarkerFont { get; set; }
        /// <summary>User offset from the default upright placement (actor space).</summary>
        public float MarkerOffsetX { get; set; }
        public float MarkerOffsetY { get; set; }
        public float MarkerOffsetZ { get; set; }
        /// <summary>User rotation in degrees (pitch/roll/yaw) applied in actor space.</summary>
        public float MarkerRotPitch { get; set; }
        public float MarkerRotRoll { get; set; }
        public float MarkerRotYaw { get; set; }
        public string? Icon { get; set; }
        /// <summary>Marker color. Empty uses the glow color, or the mod's own colors for an imported marker.</summary>
        public float? MarkerR { get; set; }
        public float? MarkerG { get; set; }
        public float? MarkerB { get; set; }
        /// <summary>Which saved import the "original" glow and marker come from.</summary>
        public string? MarkerSource { get; set; }
        /// <summary>What the import brought along, so the editor knows what to offer.</summary>
        public bool OriginalGlow { get; set; }
        public bool OriginalMarker { get; set; }

        [JsonIgnore]
        internal (float R, float G, float B)? MarkerColor =>
            MarkerR is { } r && MarkerG is { } g && MarkerB is { } b ? (r, g, b) : null;
    }

    public sealed class EspSelectionItem
    {
        public string EntryId { get; set; } = "";
        public List<string>? PartIds { get; set; }
        public EspLook? Look { get; set; }
    }

    public sealed class EspBuildRequest
    {
        public string Name { get; set; } = "ESP_Custom";
        public bool Install { get; set; } = true;
        public List<EspSelectionItem> Items { get; set; } = new();
        public EspLook DefaultLook { get; set; } = new();
        public Dictionary<string, EspLook>? CategoryLooks { get; set; }
    }

    public sealed class EspBuildResult
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public string? Ba2Path { get; set; }
        public string? ModKey { get; set; }
        public int MeshCount { get; set; }
        public int MaterialCount { get; set; }
        public List<string> Warnings { get; set; } = new();
        public List<string> MissingMeshes { get; set; } = new();
        public string ArchiveKind { get; set; } = EspBuilder.ImportKindMeshes;
        public string? DetectedColor { get; set; }
        /// <summary>Entries and looks found in an imported BA2.</summary>
        public List<EspImportedPick> Picks { get; set; } = new();
    }

    /// <summary>Per-mesh outcome from <see cref="EspBuilder.ProcessMesh"/> (build + audit).</summary>
    public sealed class EspMeshOutcome
    {
        public bool Ok { get; set; }
        public bool Skipped { get; set; }
        public string? SkipReason { get; set; }
        public List<string> Warnings { get; set; } = new();
        public byte[]? Bytes { get; set; }
        public bool BrightTintQueued { get; set; }
        public List<string> BrightMaterialPaths { get; set; } = new();
        public bool FellBackTextures { get; set; }
        public int KeptLightingMaterials { get; set; }
        public int ShadersConverted { get; set; }
        public bool BeamAttached { get; set; }
        public bool MarkerAttached { get; set; }
        public string Marker { get; set; } = "none";
        public string Mode { get; set; } = "";
    }

    public sealed class EspProject
    {
        public string Name { get; set; } = "";
        public EspBuildRequest Request { get; set; } = new();
        public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
    }

    public static class EspBuilder
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>Test hook. When set, mesh bytes come from here instead of the game archives.</summary>
        internal static Func<string, byte[]?>? MeshBytesForTests;

        /// <summary>Test hook. When set, material bytes come from here instead of the game archives.</summary>
        internal static Func<string, byte[]?>? MaterialBytesForTests;

        public static EspBuildResult Build(EspCatalog catalog, EspBuildRequest request, Action<string>? log = null)
        {
            var result = new EspBuildResult();
            try
            {
                if (catalog == null || catalog.Entries.Count == 0)
                    return Fail(result, "Catalog is empty. Scan the game first.");
                if (request == null || request.Items == null || request.Items.Count == 0)
                    return Fail(result, "Nothing selected.");

                string safeName = SafeArchiveName(request.Name);
                string modFileName = safeName.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase)
                    ? safeName + ".ba2"
                    : "ESP_" + safeName + ".ba2";

                string work = Path.Combine(Path.GetTempPath(), "f76esp_build_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try
                {
                    var entryMap = catalog.Entries.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
                    var meshJobs = new Dictionary<string, MeshJob>(StringComparer.OrdinalIgnoreCase);

                    foreach (var item in request.Items)
                    {
                        if (!entryMap.TryGetValue(item.EntryId, out var entry)) continue;
                        bool hasExplicitLook = item.Look != null;
                        var look = item.Look
                                   ?? (request.CategoryLooks != null && request.CategoryLooks.TryGetValue(entry.Category, out var catLook) ? catLook : null)
                                   ?? request.DefaultLook
                                   ?? new EspLook();

                        IEnumerable<EspPart> parts = entry.Parts;
                        if (item.PartIds is { Count: > 0 })
                            parts = entry.Parts.Where(p => item.PartIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase));

                        foreach (var part in parts)
                        {
                            if (string.IsNullOrWhiteSpace(part.Mesh)) continue;
                            string meshKey = EspMeshResolver.NormalizeMesh(part.Mesh);
                            if (!meshJobs.TryGetValue(meshKey, out var job))
                            {
                                job = new MeshJob { MeshPath = meshKey, Look = look, HasExplicitLook = hasExplicitLook };
                                meshJobs[meshKey] = job;
                            }
                            else if (hasExplicitLook || !job.HasExplicitLook)
                            {
                                // Explicit per-item look wins over an uncustomized entry sharing the same mesh;
                                // between two explicit looks (or two defaults), the later selection wins.
                                job.Look = look;
                                job.HasExplicitLook = hasExplicitLook;
                            }
                            job.EntryIds.Add(entry.Id);
                            if (!string.IsNullOrWhiteSpace(entry.SkeletonMesh))
                                job.SkeletonMesh = entry.SkeletonMesh;
                            foreach (var sibling in entry.Parts)
                            {
                                string sib = EspMeshResolver.NormalizeMesh(sibling.Mesh);
                                if (!string.IsNullOrWhiteSpace(sib))
                                    job.SiblingMeshes.Add(sib);
                            }
                        }
                    }

                    if (meshJobs.Count == 0)
                        return Fail(result, "Selected entries have no mesh paths.");

                    EnsureMeshUsers(catalog);

                    // Fill converts safe shaders in place. Outline keeps lighting
                    // and adds a rim copy (including skinned). Bright only tints.
                    var tintLooks = new Dictionary<string, (EspLook Look, bool ThroughWalls, bool Explicit)>(StringComparer.OrdinalIgnoreCase);
                    var writtenGlow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool anyGlow = false;
                    bool fallbackTextures = false;
                    int meshDone = 0;
                    foreach (var job in meshJobs.Values)
                    {
                        meshDone++;
                        if (meshDone % 25 == 0)
                            log?.Invoke($"Editing meshes {meshDone}/{meshJobs.Count}...");

                        if (job.MeshPath.StartsWith("meshes/markers/", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (TryRefusePlayerBodyMesh(catalog, job.MeshPath, out var playerBodyWarning))
                        {
                            result.Warnings.Add(playerBodyWarning);
                            continue;
                        }

                        if (TryDescribeWorldSharedMesh(catalog, entryMap, job, out var sharedWarning))
                        {
                            result.Warnings.Add(sharedWarning);
                            continue;
                        }

                        if (TryDescribeActorSharedMesh(catalog, entryMap, job, out var actorSharedWarning))
                            result.Warnings.Add(actorSharedWarning);

                        if (!TryReadJobMesh(job.MeshPath, out var nifBytes))
                        {
                            result.MissingMeshes.Add(job.MeshPath);
                            continue;
                        }

                        var outcome = ProcessMesh(
                            job.MeshPath, nifBytes, job.Look, work, writtenGlow,
                            skeletonMesh: job.SkeletonMesh,
                            siblingMeshes: job.SiblingMeshes);
                        foreach (var w in outcome.Warnings)
                            result.Warnings.Add(w);
                        if (outcome.FellBackTextures) fallbackTextures = true;

                        if (outcome.BrightTintQueued)
                        {
                            foreach (var mat in outcome.BrightMaterialPaths)
                                QueueTint(tintLooks, mat, job.Look, throughWalls: false, hasExplicitLook: job.HasExplicitLook);
                            continue;
                        }

                        if (!outcome.Ok || outcome.Bytes == null || outcome.Bytes.Length == 0)
                            continue;

                        string meshDisk = Path.Combine(work, job.MeshPath.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(meshDisk)!);
                        File.WriteAllBytes(meshDisk, outcome.Bytes);
                        result.MeshCount++;
                        anyGlow = true;
                    }

                    if (fallbackTextures)
                    {
                        result.Warnings.Add(
                            "Some materials were missing from the game archives. Those items use the standard glow texture.");
                    }

                    int matDone = 0;
                    foreach (var (matPath, tint) in tintLooks)
                    {
                        matDone++;
                        if (matDone % 25 == 0)
                            log?.Invoke($"Tinting materials {matDone}/{tintLooks.Count}...");

                        if (!TryReadJobMaterial(matPath, out var original))
                        {
                            result.Warnings.Add($"{matPath}: material missing from game archives.");
                            continue;
                        }

                        if (!EspMaterialWriter.TryPrepareOriginal(
                                original, tint.Look.R, tint.Look.G, tint.Look.B, tint.Look.Strength,
                                throughWalls: tint.ThroughWalls,
                                out var prepared, out var prepareError))
                        {
                            result.Warnings.Add($"{matPath}: {prepareError ?? "tint failed"}");
                            continue;
                        }

                        string matDisk = Path.Combine(work, matPath.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(matDisk)!);
                        File.WriteAllBytes(matDisk, prepared);
                        result.MaterialCount++;
                    }

                    result.MaterialCount += writtenGlow.Count;

                    if (result.MeshCount == 0 && result.MaterialCount == 0)
                    {
                        return Fail(result, "No meshes or materials could be edited. " +
                                            (result.MissingMeshes.Count > 0
                                                ? $"{result.MissingMeshes.Count} mesh path(s) missing."
                                                : string.Join(" ", result.Warnings.Take(3))));
                    }


                    // Land with other BA2 Studio creations (storage-only until Add to list).
                    string outDir = AppPaths.LiveBundlesPath;
                    Directory.CreateDirectory(outDir);
                    string ba2Path = Path.Combine(outDir, modFileName);
                    if (File.Exists(ba2Path)) File.Delete(ba2Path);

                    log?.Invoke(anyGlow
                        ? "Packing BA2 (glow meshes + materials)..."
                        : "Packing BA2 (tinted materials only)...");
                    BA2Utility.Pack(work, ba2Path, msg => log?.Invoke(msg), type: "GNRL", compression: "None");
                    result.Ba2Path = ba2Path;
                    result.Ok = true;
                    result.ModKey = "Bundles/" + modFileName;
                    return result;
                }
                finally
                {
                    try { Directory.Delete(work, true); } catch { }
                }
            }
            catch (Exception ex)
            {
                return Fail(result, ex.Message);
            }
        }

        public static EspBuildResult BuildNamedMeshes(string name, EspLook look, IReadOnlyList<string> meshPaths, Action<string>? log = null)
        {
            var result = new EspBuildResult();
            string work = "";
            try
            {
                string safeName = SafeArchiveName(string.IsNullOrWhiteSpace(name) ? "ESP" : name);
                string modFileName = safeName.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase)
                    ? safeName + ".ba2"
                    : "ESP_" + safeName + ".ba2";

                work = Path.Combine(Path.GetTempPath(), "f76esp_build_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                var writtenGlow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                look ??= new EspLook();

                foreach (var raw in meshPaths)
                {
                    string mesh = EspMeshResolver.NormalizeMesh(raw);
                    if (string.IsNullOrWhiteSpace(mesh)) continue;
                    if (!TryReadJobMesh(mesh, out var nifBytes))
                    {
                        result.MissingMeshes.Add(mesh);
                        continue;
                    }

                    var outcome = ProcessMesh(mesh, nifBytes, look, work, writtenGlow);
                    foreach (var w in outcome.Warnings) result.Warnings.Add(w);
                    if (!outcome.Ok || outcome.Bytes == null || outcome.Bytes.Length == 0) continue;

                    string meshDisk = Path.Combine(work, mesh.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(meshDisk)!);
                    File.WriteAllBytes(meshDisk, outcome.Bytes);
                    result.MeshCount++;
                }

                if (result.MeshCount == 0)
                    return Fail(result, "No player meshes could be edited.");

                string outDir = AppPaths.LiveBundlesPath;
                Directory.CreateDirectory(outDir);
                string ba2Path = Path.Combine(outDir, modFileName);
                if (File.Exists(ba2Path)) File.Delete(ba2Path);
                log?.Invoke("Packing " + modFileName + "...");
                BA2Utility.Pack(work, ba2Path, msg => log?.Invoke(msg), type: "GNRL", compression: "None");
                result.Ba2Path = ba2Path;
                result.Ok = true;
                result.ModKey = "Bundles/" + modFileName;
                return result;
            }
            catch (Exception ex)
            {
                return Fail(result, ex.Message);
            }
            finally
            {
                if (!string.IsNullOrEmpty(work))
                {
                    try { Directory.Delete(work, true); } catch { }
                }
            }
        }

        public static void SaveProject(EspProject project)
        {
            Directory.CreateDirectory(EspCatalogBuilder.ProjectsFolder);
            string name = SanitizeModName(project.Name);
            string path = Path.Combine(EspCatalogBuilder.ProjectsFolder, name + ".json");
            project.SavedUtc = DateTime.UtcNow;
            File.WriteAllText(path, JsonSerializer.Serialize(project, JsonOpts));
        }

        public static EspProject? LoadProject(string name)
        {
            string path = Path.Combine(EspCatalogBuilder.ProjectsFolder, SanitizeModName(name) + ".json");
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<EspProject>(File.ReadAllText(path), JsonOpts);
        }

        public static List<string> ListProjects()
        {
            if (!Directory.Exists(EspCatalogBuilder.ProjectsFolder)) return new List<string>();
            return Directory.GetFiles(EspCatalogBuilder.ProjectsFolder, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Cast<string>()
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public const string ImportKindMeshes = "meshes";
        public const string ImportKindUnsupported = "unsupported";

        public static string ClassifyImportArchive(IEnumerable<string> entryPaths) =>
            entryPaths.Any(p => (p ?? "").EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) ? ImportKindMeshes : ImportKindUnsupported;

        public static EspBuildResult ImportBa2Selection(string ba2Path, EspCatalog catalog)
        {
            var result = new EspBuildResult { Ok = true };
            try
            {
                var listed = BA2Utility.ListEntries(ba2Path);
                var entryPaths = listed.Entries.Select(e => e.Path).ToList();
                result.ArchiveKind = ClassifyImportArchive(entryPaths);
                if (result.ArchiveKind == ImportKindUnsupported)
                    return Fail(result, "This BA2 has no item meshes (.nif), so ESP cannot import it.");

                var meshPaths = entryPaths
                    .Select(p => p.Replace('\\', '/').ToLowerInvariant())
                    .Where(p => p.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var matched = new List<string>();
                var unmatched = new List<string>();
                foreach (var mesh in meshPaths)
                {
                    if (catalog.MeshUsers != null && catalog.MeshUsers.TryGetValue(mesh, out var users) && users.Count > 0)
                        matched.AddRange(users);
                    else
                        unmatched.Add(mesh);
                }
                result.Warnings = matched.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                result.MissingMeshes = unmatched;
                result.Picks = EspModReader.ReadArchive(ba2Path, entryPaths, catalog);
                result.DetectedColor = TryDetectBa2Color(ba2Path, entryPaths);
                return result;
            }
            catch (Exception ex)
            {
                return Fail(result, ex.Message);
            }
        }

        private static string? TryDetectBa2Color(string ba2Path, List<string> entryPaths)
        {
            var bgems = entryPaths
                .Where(p => p.EndsWith(".bgem", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.Replace('\\', '/').StartsWith("materials/f76manager/esp/", StringComparison.OrdinalIgnoreCase))
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var bgem in bgems)
            {
                try
                {
                    var bytes = BA2Utility.ReadEntryBytes(ba2Path, bgem);
                    if (bytes != null && EspMaterialWriter.TryReadBgemHexColor(bytes, out var hex))
                        return hex;
                }
                catch { }
            }
            return null;
        }

        private sealed class MeshJob
        {
            public string MeshPath = "";
            public EspLook Look = new();
            public bool HasExplicitLook;
            public HashSet<string> EntryIds { get; } = new(StringComparer.OrdinalIgnoreCase);
            public string? SkeletonMesh;
            public HashSet<string> SiblingMeshes { get; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private static void QueueTint(
            Dictionary<string, (EspLook Look, bool ThroughWalls, bool Explicit)> tintLooks,
            string materialPath,
            EspLook look,
            bool throughWalls,
            bool hasExplicitLook)
        {
            string key = GameTextureIndex.Normalize(materialPath);
            if (string.IsNullOrWhiteSpace(key)) return;
            if (!key.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase) &&
                !key.EndsWith(".bgem", StringComparison.OrdinalIgnoreCase))
                return;
            if (tintLooks.TryGetValue(key, out var existing) && existing.Explicit && !hasExplicitLook)
                return;
            tintLooks[key] = (look, throughWalls, hasExplicitLook);
        }

        /// <summary>
        /// Shared mesh edit pipeline used by <see cref="Build"/> and the audit harness.
        /// Caller supplies already-read nif bytes. Glow materials are written under <paramref name="work"/>.
        /// </summary>
        internal static EspMeshOutcome ProcessMesh(
            string meshPath,
            byte[] nifBytes,
            EspLook look,
            string work,
            HashSet<string> writtenGlow,
            string? skeletonMesh = null,
            IEnumerable<string>? siblingMeshes = null)
        {
            var outcome = new EspMeshOutcome
            {
                Mode = (look.Mode ?? "fill").Trim().ToLowerInvariant()
            };

            if (nifBytes == null || nifBytes.Length == 0)
            {
                outcome.Skipped = true;
                outcome.SkipReason = "empty nif bytes";
                return outcome;
            }

            bool bright = string.Equals(outcome.Mode, "bright", StringComparison.OrdinalIgnoreCase);
            var mats = EspNifWriter.ListMaterialPaths(nifBytes);
            if (mats.Count == 0 && outcome.Mode is not ("none" or EspModReader.Original))
            {
                outcome.Skipped = true;
                outcome.SkipReason = "no material path on a shader";
                outcome.Warnings.Add($"{meshPath}: no material path on a shader.");
                return outcome;
            }

            if (bright)
            {
                outcome.BrightTintQueued = true;
                outcome.BrightMaterialPaths.AddRange(mats);
                outcome.Ok = true;
                return outcome;
            }

            string marker = (look.Marker ?? "none").Trim().ToLowerInvariant();
            bool markerOnly = outcome.Mode is "none" or EspModReader.Original;
            bool keepGlow = outcome.Mode == EspModReader.Original;
            EspImportedMarkers? import = null;
            EspImportedMesh? imported = null;
            if (keepGlow || marker == EspModReader.Original)
            {
                import = EspImportedMarkers.Load(look.MarkerSource);
                imported = import?.ForMesh(meshPath);
                if (import == null)
                    outcome.Warnings.Add($"{meshPath}: the imported look is gone. Edit the original mod again to bring it back.");
                // This mesh was not in the mod, so there is nothing to keep.
                if (keepGlow && imported == null) keepGlow = markerOnly = false;
                if (keepGlow && imported!.Glow.Count == 0) keepGlow = false;
                if (marker == EspModReader.Original && imported is not { Groups.Count: > 0 }) marker = "none";
            }
            if (markerOnly && !keepGlow && marker == "none")
            {
                outcome.Skipped = true;
                outcome.SkipReason = "no glow or marker picked";
                return outcome;
            }
            bool outline = string.Equals(outcome.Mode, "outline", StringComparison.OrdinalIgnoreCase);
            bool rim = string.Equals(outcome.Mode, "rim", StringComparison.OrdinalIgnoreCase);
            bool hologram = outcome.Mode == "hologram";

            // Actor meshes: Outline edge strips crash Fallout 76 on skinned /
            // BSSubIndexTriShape bodies. All Enemies uses Rim-style byte copies —
            // remapping Outline → Rim for meshes/actors keeps the look safe.
            EspLook paintLook = look;
            bool actorMesh = EspCatalogBuilder.IsActorWorldMesh(meshPath);
            if (outline && actorMesh)
            {
                paintLook = CloneLook(look);
                paintLook.Mode = "rim";
                outline = false;
                rim = true;
                outcome.Warnings.Add(
                    $"{meshPath}: actor Outline uses Rim-style copies (All Enemies recipe).");
            }

            // Modular robot limbs/armor must not grow an esp_marker — only the
            // head/torso host carries the arrow.
            if (marker is not ("none" or EspModReader.Original) && actorMesh &&
                !EspCatalogBuilder.IsActorMarkerHostMesh(meshPath))
            {
                marker = "none";
            }

            var attachFrame = EspAttachFrame.Xform.Identity;
            float? assembledTopZ = null;
            float? assembledMinZ = null;
            float? assembledAnchorX = null;
            float? assembledAnchorY = null;
            if (marker is not "none")
            {
                bool MeshLoad(string path, out byte[] bytes) =>
                    EspMeshResolver.TryReadMesh(path, out bytes, out _);

                if (!EspAttachFrame.TryResolve(
                        meshPath, nifBytes, skeletonMesh, siblingMeshes, MeshLoad,
                        out attachFrame, out var frameWarn))
                {
                    // Attachable part with unresolved chain — skip marker, keep glow.
                    if (marker == EspModReader.Original)
                    {
                        // Its place is already relative to this part.
                        attachFrame = EspAttachFrame.Xform.Identity;
                    }
                    else if (!string.IsNullOrWhiteSpace(frameWarn) &&
                        EspCatalogBuilder.IsActorMarkerHostMesh(meshPath) &&
                        meshPath.Contains("/parts/", StringComparison.OrdinalIgnoreCase))
                    {
                        outcome.Warnings.Add($"{meshPath}: marker skipped — {frameWarn}");
                        marker = "none";
                    }
                    else if (!string.IsNullOrWhiteSpace(frameWarn))
                    {
                        outcome.Warnings.Add($"{meshPath}: {frameWarn}");
                        attachFrame = EspAttachFrame.Xform.Identity;
                    }
                }
                else if (!attachFrame.IsIdentity)
                {
                    // Assembled visual top / torso XY across siblings + host.
                    TryMeasureAssembledBounds(
                        meshPath, nifBytes, attachFrame, skeletonMesh, siblingMeshes,
                        out assembledTopZ, out assembledMinZ, out assembledAnchorX, out assembledAnchorY);
                }
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mat in markerOnly ? new List<string>() : mats)
            {
                if (!TryWriteGlowMaterial(work, paintLook, mat, actorMesh, writtenGlow, out var glowNifPath, out bool fellBack, out var glowError))
                {
                    outcome.Warnings.Add($"{meshPath}: {glowError ?? "glow material failed"}");
                    continue;
                }
                if (fellBack) outcome.FellBackTextures = true;
                map[mat] = glowNifPath;
            }

            if (map.Count == 0 && !markerOnly)
            {
                outcome.Skipped = true;
                outcome.SkipReason = "no glow materials written";
                return outcome;
            }

            string? markerMat = null;
            if (marker is "beam" or "arrow" or "icon" or "letter")
            {
                if (!TryWriteMarkerMaterial(work, paintLook, writtenGlow, out markerMat, out var markerError))
                {
                    outcome.Warnings.Add($"{meshPath}: {markerError ?? "marker material failed"}");
                    marker = "none";
                    markerMat = null;
                }
            }

            List<List<EspNifWriter.MarkerShape>>? importedShapes = null;
            List<EspNifWriter.MarkerShape>? importedGlow = null;
            if (import != null && imported != null)
            {
                bool? walls = look.ThroughWalls != imported.ThroughWalls ? look.ThroughWalls : null;
                if (marker == EspModReader.Original)
                    importedShapes = imported.Groups
                        .Select(g => WriteImportedMaterials(work, import, g.Shapes, writtenGlow, look.MarkerColor, walls))
                        .ToList();
                if (keepGlow)
                {
                    static bool Same(float a, float b) => Math.Abs(a - b) < 0.004f;
                    bool sameColor = Same(look.R, imported.R) && Same(look.G, imported.G) && Same(look.B, imported.B);
                    importedGlow = WriteImportedMaterials(work, import, imported.Glow, writtenGlow,
                        sameColor ? null : (look.R, look.G, look.B), walls,
                        Same(look.Alpha, imported.Alpha) ? null : look.Alpha,
                        Same(look.Strength, imported.Strength) ? null : look.Strength);
                }
            }

            var edited = EspNifWriter.ApplyItemGlow(
                nifBytes, map, marker, outline, markerMat,
                markerHeight: paintLook.MarkerHeight,
                markerText: paintLook.MarkerText,
                rimGlow: rim,
                markerSpin: paintLook.MarkerSpin,
                markerGap: paintLook.MarkerGap,
                markerFaceCamera: paintLook.MarkerFaceCamera,
                markerCenter: paintLook.MarkerCenter,
                markerFont: paintLook.MarkerFont,
                attachFrame: attachFrame,
                markerOffsetX: paintLook.MarkerOffsetX,
                markerOffsetY: paintLook.MarkerOffsetY,
                markerOffsetZ: paintLook.MarkerOffsetZ,
                markerRotPitch: paintLook.MarkerRotPitch,
                markerRotRoll: paintLook.MarkerRotRoll,
                markerRotYaw: paintLook.MarkerRotYaw,
                assembledTopZ: assembledTopZ,
                assembledMinZ: assembledMinZ,
                assembledAnchorX: assembledAnchorX,
                assembledAnchorY: assembledAnchorY,
                markerOnly: markerOnly,
                importedMarkers: imported,
                importedShapes: importedShapes,
                importedGlow: importedGlow,
                importedLook: paintLook,
                hologramScale: hologram ? HologramScale(paintLook) : null,
                hologramSpeed: paintLook.HologramSpeed);
            if (edited.Error != null)
            {
                outcome.Skipped = true;
                outcome.SkipReason = edited.Error;
                outcome.Warnings.Add($"{meshPath}: {edited.Error}");
                return outcome;
            }

            outcome.KeptLightingMaterials = edited.KeptLightingMaterials.Count;
            outcome.ShadersConverted = edited.ShadersConverted;
            outcome.BeamAttached = edited.BeamAttached;
            outcome.Marker = marker;
            if (outcome.KeptLightingMaterials > 0)
            {
                outcome.Warnings.Add(
                    $"{meshPath}: {outcome.KeptLightingMaterials} lighting material(s) left unconverted.");
            }

            if (edited.ShadersConverted <= 0 && !edited.BeamAttached)
            {
                outcome.Skipped = true;
                outcome.SkipReason = "no shaders converted";
                return outcome;
            }

            if (edited.Bytes == null || edited.Bytes.Length == 0)
            {
                outcome.Skipped = true;
                outcome.SkipReason = "shader convert produced no bytes";
                outcome.Warnings.Add($"{meshPath}: shader convert produced no bytes.");
                return outcome;
            }

            if (!EspNifWriter.TryValidate(edited.Bytes, out var nifErr))
            {
                outcome.Skipped = true;
                outcome.SkipReason = nifErr ?? "nif validation failed";
                outcome.Warnings.Add($"{meshPath}: skipped — {outcome.SkipReason}");
                return outcome;
            }

            if (!EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out var geoErr))
            {
                outcome.Skipped = true;
                outcome.SkipReason = geoErr ?? "geometry shader check failed";
                outcome.Warnings.Add($"{meshPath}: skipped — {outcome.SkipReason}");
                return outcome;
            }

            outcome.Bytes = edited.Bytes;
            outcome.MarkerAttached = edited.BeamAttached;
            outcome.Ok = true;
            return outcome;
        }

        private static bool TryReadJobMesh(string meshPath, out byte[] bytes)
        {
            if (MeshBytesForTests != null)
            {
                bytes = MeshBytesForTests(meshPath) ?? Array.Empty<byte>();
                return bytes.Length > 0;
            }
            return EspMeshResolver.TryReadMesh(meshPath, out bytes, out _);
        }

        private static bool TryReadJobMaterial(string materialPath, out byte[] bytes)
        {
            if (MaterialBytesForTests != null)
            {
                bytes = MaterialBytesForTests(materialPath) ?? Array.Empty<byte>();
                return bytes.Length > 0;
            }
            return EspMeshResolver.TryReadMaterial(materialPath, out bytes, out _);
        }

        private static float HologramScale(EspLook look) =>
            Math.Clamp(EspMaterialWriter.HologramColorScale * (look.Strength <= 0 ? 1f : look.Strength), 0.3f, 8f);

        /// <summary>
        /// Opacity an item keeps on surfaces that face the player. Without it a flat item,
        /// like a plant seen from above, has no edge left to glow and disappears up close.
        /// </summary>
        internal const float ItemFacingOpacity = 0.35f;

        private static bool TryWriteGlowMaterial(
            string work,
            EspLook look,
            string sourceMaterial,
            bool actorMesh,
            HashSet<string> writtenGlow,
            out string nifPath,
            out bool fellBack,
            out string? error)
        {
            nifPath = "";
            fellBack = false;
            error = null;
            bool outline = string.Equals(look.Mode, "outline", StringComparison.OrdinalIgnoreCase);
            bool rim = string.Equals(look.Mode, "rim", StringComparison.OrdinalIgnoreCase);
            bool hologram = string.Equals(look.Mode, "hologram", StringComparison.OrdinalIgnoreCase);
            // Creature bodies always show an edge, so their rim keeps its clear center.
            float facingOpacity = hologram || (rim && !actorMesh) ? ItemFacingOpacity : 0f;
            byte[]? source = null;
            if (TryReadJobMaterial(sourceMaterial, out var sourceBytes))
                source = sourceBytes;
            else
                fellBack = true;

            // Outline uses shared/flatwhite01_d.dds so every strip samples solid
            // white (chosen color × scale). The glass template UVs speckled yellow/red.
            // Rim keeps the source diffuse (Player Vendors / All Enemies style).
            string textureKey = sourceMaterial;
            if (outline)
            {
                textureKey = "outline-flatwhite|" + EspMaterialWriter.FlatWhiteDiffuse;
            }
            else if (hologram)
            {
                textureKey = EspMaterialWriter.HologramDiffuse;
                fellBack = false; // the item's own textures are not used
            }
            else if (source != null && EspMaterialWriter.TryReadSourceTextures(source, out var slots, out _))
            {
                textureKey = string.Join("|", slots);
            }

            string lookKey = string.Join("|",
                look.Mode ?? "fill",
                look.R.ToString("0.###"),
                look.G.ToString("0.###"),
                look.B.ToString("0.###"),
                look.Alpha.ToString("0.###"),
                look.Strength.ToString("0.###"),
                look.ThroughWalls ? "1" : "0",
                textureKey,
                outline ? "flat|diffuse-only|alpha1|normal-blend|scale1|flatwhite"
                    : rim ? "rim|diffuse-only|falloff|additive|twosided|facing" + facingOpacity.ToString("0.###")
                    : hologram ? "hologram|diffuse-only|falloff|twosided"
                    : "full");
            uint crc = Crc32.Compute(Encoding.UTF8.GetBytes(lookKey));
            // Rim uses r_ prefix so packs never collide with Solid g_ materials.
            string prefix = rim ? "r_" : hologram ? "h_" : "g_";
            string rel = "materials/f76manager/esp/" + prefix + crc.ToString("x8") + ".bgem";
            nifPath = rel.Replace('/', '\\');

            if (!writtenGlow.Add(rel))
                return true;

            float alpha = outline ? 1f
                : rim ? Math.Clamp(look.Alpha, 0.3f, 1f)
                : Math.Clamp(look.Alpha, 0.05f, 1f);
            float strength = look.Strength <= 0 ? 1f : look.Strength;
            // Outline: solid white diffuse, diffuse-only, normal blend, alpha 1.
            // Rim: source diffuse, opacity falloff, additive (reference vendor mods).
            // Solid: full texture copy into a glow BGEM (NifSkope method).
            var opt = new EspMaterialWriter.GlowOptions
            {
                R = look.R,
                G = look.G,
                B = look.B,
                Alpha = alpha,
                ColorScale = hologram ? HologramScale(look) : Math.Clamp(strength,
                    outline ? 0.5f : rim ? 1f : 0.15f,
                    outline ? 2f : rim ? 6f : 8f),
                ThroughWalls = look.ThroughWalls,
                Falloff = rim || hologram,
                FalloffColor = false,
                FalloffStartAngle = hologram ? 0.574f : 0.3f,
                FalloffStopAngle = hologram ? -1f : 0f,
                FalloffStartOpacity = facingOpacity,
                FalloffStopOpacity = 1f,
                TwoSided = outline || rim || hologram,
                FlatColor = outline || hologram,
                DiffuseOnly = outline || rim || hologram,
                Additive = rim,
                DiffusePath = outline ? EspMaterialWriter.FlatWhiteDiffuse
                    : hologram ? EspMaterialWriter.HologramDiffuse
                    : null
            };

            if (!EspMaterialWriter.TryCreateItemGlowBgem(source, opt, out var painted, out error))
            {
                writtenGlow.Remove(rel);
                return false;
            }

            if (!EspMaterialWriter.TryReadGlowPaint(painted, out _, out _, out _, out _, out _, out _, out error))
            {
                writtenGlow.Remove(rel);
                return false;
            }

            string disk = Path.Combine(work, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
            File.WriteAllBytes(disk, painted);
            return true;
        }

        /// <summary>
        /// Write the materials another mod's shapes use. Only what the user changed
        /// is touched; a null value keeps the mod's own setting.
        /// </summary>
        private static List<EspNifWriter.MarkerShape> WriteImportedMaterials(
            string work, EspImportedMarkers import, List<EspImportedShape> source, HashSet<string> written,
            (float R, float G, float B)? color, bool? throughWalls, float? alpha = null, float? strength = null)
        {
            void WriteFile(string rel, byte[] bytes)
            {
                if (!written.Add(rel)) return;
                string disk = Path.Combine(work, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
                File.WriteAllBytes(disk, bytes);
            }

            var shapes = new List<EspNifWriter.MarkerShape>();
            foreach (var shape in source)
            {
                if (shape.InlineShader != null)
                {
                    shapes.Add(new EspNifWriter.MarkerShape
                    {
                        Source = shape,
                        Inline = EspNifWriter.RetintInlineEffect(shape.InlineShader, color, throughWalls, alpha, strength)
                    });
                    continue;
                }
                if (shape.MaterialBytes == null)
                {
                    shapes.Add(new EspNifWriter.MarkerShape { Source = shape, Material = shape.Material ?? "" });
                    continue;
                }

                byte[] bytes = EspMaterialWriter.RetintImported(shape.MaterialBytes, color, throughWalls, alpha, strength);
                string ext = shape.ShaderType == "BSLightingShaderProperty" ? ".bgsm" : ".bgem";
                string rel = "materials/f76manager/esp/i_" + Crc32.Compute(bytes).ToString("x8") + ext;
                WriteFile(rel, bytes);
                if (import.Files.Count > 0 &&
                    EspMaterialWriter.TryReadSourceTextures(bytes, out var slots, out _))
                {
                    foreach (var slot in slots)
                    {
                        string texture = slot.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
                        if (!texture.StartsWith("textures/", StringComparison.Ordinal)) texture = "textures/" + texture;
                        if (import.Files.TryGetValue(texture, out var dds)) WriteFile(texture, dds);
                    }
                }
                shapes.Add(new EspNifWriter.MarkerShape { Source = shape, Material = rel });
            }
            return shapes;
        }

        private static bool TryWriteMarkerMaterial(
            string work,
            EspLook look,
            HashSet<string> writtenGlow,
            out string nifPath,
            out string? error)
        {
            nifPath = "";
            error = null;
            // PintSize blue.bgem recipe: unlit additive RGB. Strength stays on the body look.
            var (r, g, b) = look.MarkerColor ?? (look.R, look.G, look.B);
            string lookKey = string.Join("|",
                "marker-add",
                r.ToString("0.###"),
                g.ToString("0.###"),
                b.ToString("0.###"),
                look.ThroughWalls ? "1" : "0");
            uint crc = Crc32.Compute(Encoding.UTF8.GetBytes(lookKey));
            string rel = "materials/f76manager/esp/m_" + crc.ToString("x8") + ".bgem";
            nifPath = rel.Replace('/', '\\');

            if (!writtenGlow.Add(rel))
                return true;

            var opt = new EspMaterialWriter.GlowOptions
            {
                R = r,
                G = g,
                B = b,
                ThroughWalls = look.ThroughWalls
            };
            byte[] painted = EspMaterialWriter.CreateMarkerBgem(opt);
            if (!EspMaterialWriter.TryReadGlowPaint(painted, out _, out _, out _, out _, out _, out _, out error))
            {
                writtenGlow.Remove(rel);
                return false;
            }

            string disk = Path.Combine(work, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
            File.WriteAllBytes(disk, painted);
            return true;
        }

        /// <summary>
        /// MeshUsers is rebuilt on catalog load, but test catalogs and odd caches
        /// may ship empty. Rebuild from entry parts when needed.
        /// </summary>
        private static void EnsureMeshUsers(EspCatalog catalog)
        {
            if (catalog.MeshUsers != null && catalog.MeshUsers.Count > 0)
                return;
            var meshUsers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in catalog.Entries)
            {
                foreach (var part in entry.Parts)
                {
                    if (string.IsNullOrWhiteSpace(part.Mesh)) continue;
                    string mesh = EspMeshResolver.NormalizeMesh(part.Mesh);
                    if (!meshUsers.TryGetValue(mesh, out var list))
                        meshUsers[mesh] = list = new List<string>();
                    if (!list.Contains(entry.Id, StringComparer.OrdinalIgnoreCase))
                        list.Add(entry.Id);
                }
            }
            catalog.MeshUsers = meshUsers;
        }

        /// <summary>
        /// Never edit the naked player body — those meshes tint every survivor.
        /// </summary>
        private static EspLook CloneLook(EspLook look) => new()
        {
            Mode = look.Mode,
            R = look.R,
            G = look.G,
            B = look.B,
            Alpha = look.Alpha,
            Strength = look.Strength,
            ThroughWalls = look.ThroughWalls,
            HologramSpeed = look.HologramSpeed,
            Marker = look.Marker,
            MarkerHeight = look.MarkerHeight,
            MarkerGap = look.MarkerGap,
            MarkerText = look.MarkerText,
            MarkerSpin = look.MarkerSpin,
            MarkerFaceCamera = look.MarkerFaceCamera,
            MarkerCenter = look.MarkerCenter,
            MarkerFont = look.MarkerFont,
            MarkerOffsetX = look.MarkerOffsetX,
            MarkerOffsetY = look.MarkerOffsetY,
            MarkerOffsetZ = look.MarkerOffsetZ,
            MarkerRotPitch = look.MarkerRotPitch,
            MarkerRotRoll = look.MarkerRotRoll,
            MarkerRotYaw = look.MarkerRotYaw,
            Icon = look.Icon,
            MarkerR = look.MarkerR,
            MarkerG = look.MarkerG,
            MarkerB = look.MarkerB,
            MarkerSource = look.MarkerSource,
            OriginalGlow = look.OriginalGlow,
            OriginalMarker = look.OriginalMarker
        };

        /// <summary>
        /// Highest actor-space Z and torso XY across the host + sibling parts after
        /// each part is posed by its attach frame.
        /// </summary>
        private static void TryMeasureAssembledBounds(
            string hostPath,
            byte[] hostNif,
            EspAttachFrame.Xform hostFrame,
            string? skeletonMesh,
            IEnumerable<string>? siblingMeshes,
            out float? topZ,
            out float? minZOut,
            out float? anchorX,
            out float? anchorY)
        {
            float? bestTop = null;
            float? bestMin = null;
            float? bestAx = null;
            float? bestAy = null;

            bool MeshLoad(string path, out byte[] bytes) =>
                EspMeshResolver.TryReadMesh(path, out bytes, out _);

            void Consider(string path, byte[] nif, EspAttachFrame.Xform frame)
            {
                if (!EspNifWriter.TryMeasureMeshBounds(nif, out float cx, out float cy, out float minZ, out float maxZ, out float extent))
                    return;
                float localTop = maxZ;
                float localMin = minZ;
                if (EspNifWriter.TryMeasureSkinnedArrowAnchor(nif, out float lx, out float ly, out _, out float posedTop))
                {
                    cx = lx; cy = ly;
                    localTop = Math.Max(localTop, posedTop);
                }
                // Rotated part roots: local +Z is not world up — use AABB corners.
                // Bind-pose robot heads can fold under Chest, so also estimate
                // crown height as attachZ + mesh height.
                float half = Math.Max(extent * 0.5f, 1f);
                float cornerTop = EspAttachFrame.MaxCornerZ(frame,
                    cx - half, cy - half, minZ,
                    cx + half, cy + half, localTop);
                float cornerMin = EspAttachFrame.MinCornerZ(frame,
                    cx - half, cy - half, localMin,
                    cx + half, cy + half, localTop);
                float meshH = Math.Max(Math.Abs(localTop - minZ), 1f);
                float az = Math.Max(cornerTop, frame.Tz + meshH);
                float azMin = Math.Min(cornerMin, frame.Tz);
                if (bestTop == null || az > bestTop) bestTop = az;
                if (bestMin == null || azMin < bestMin) bestMin = azMin;
                // Prefer head/torso hosts for XY (actor-space part root).
                if (EspCatalogBuilder.IsActorMarkerHostMesh(path) || bestAx == null)
                {
                    bestAx = frame.Tx;
                    bestAy = frame.Ty;
                }
            }

            Consider(hostPath, hostNif, hostFrame);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { EspMeshResolver.NormalizeMesh(hostPath) };
            if (siblingMeshes != null)
            {
                foreach (var sib in siblingMeshes)
                {
                    string n = EspMeshResolver.NormalizeMesh(sib);
                    if (string.IsNullOrWhiteSpace(n) || !seen.Add(n)) continue;
                    if (!MeshLoad(n, out var bytes)) continue;
                    if (!EspAttachFrame.TryResolve(n, bytes, skeletonMesh, siblingMeshes, MeshLoad,
                            out var frame, out _))
                        continue;
                    Consider(n, bytes, frame);
                }
            }

            topZ = bestTop;
            minZOut = bestMin;
            anchorX = bestAx;
            anchorY = bestAy;
        }

        private static bool TryRefusePlayerBodyMesh(EspCatalog catalog, string meshPath, out string warning)
        {
            warning = "";
            string norm = EspMeshResolver.NormalizeMesh(meshPath);
            bool refuse = EspCatalogBuilder.IsPlayerBodyMeshPath(norm);
            if (!refuse && catalog.PlayerBodyMeshes != null && catalog.PlayerBodyMeshes.Count > 0)
                refuse = catalog.PlayerBodyMeshes.Contains(norm);
            if (refuse)
            {
                warning = $"{norm}: skipped — player body/skin mesh (would tint every player).";
                return true;
            }
            if (catalog.PlayerWearableMeshes != null &&
                catalog.PlayerWearableMeshes.Count > 0 &&
                catalog.PlayerWearableMeshes.Contains(norm))
            {
                warning = $"{norm}: skipped — player-wearable armor mesh (would outline players in that armor).";
                return true;
            }
            return false;
        }

        /// <summary>
        /// Warn when an actor body mesh is shared with NPCs outside this selection.
        /// The mesh still builds — race bodies are intentionally shared.
        /// </summary>
        private static bool TryDescribeActorSharedMesh(
            EspCatalog catalog,
            Dictionary<string, EspEntry> entryMap,
            MeshJob job,
            out string warning)
        {
            warning = "";
            if (catalog.MeshUsers == null ||
                !catalog.MeshUsers.TryGetValue(job.MeshPath, out var users) ||
                users == null ||
                users.Count <= 1)
                return false;

            var selected = job.EntryIds;
            EspEntry? outsider = null;
            int outsideActors = 0;
            foreach (var userId in users)
            {
                if (selected.Contains(userId)) continue;
                if (!entryMap.TryGetValue(userId, out var entry))
                    entry = catalog.Entries.FirstOrDefault(e =>
                        string.Equals(e.Id, userId, StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;
                if (entry.RecordType != "NPC_") continue;
                outsideActors++;
                outsider ??= entry;
            }
            if (outsider == null || outsideActors == 0) return false;

            string label = !string.IsNullOrWhiteSpace(outsider.Name) ? outsider.Name
                : (!string.IsNullOrWhiteSpace(outsider.EditorId) ? outsider.EditorId : outsider.Id);
            warning =
                $"{job.MeshPath}: shared actor body — also used by {outsideActors} other NPC(s) " +
                $"(e.g. '{label}'). Glowing it affects every actor on this mesh.";
            return true;
        }

        /// <summary>
        /// A BA2 mesh replace hits every instance in Appalachia. Skip meshes that
        /// a non-player-vendor record also uses (e.g. a world Nuka-Cola machine).
        /// </summary>
        private static bool TryDescribeWorldSharedMesh(
            EspCatalog catalog,
            Dictionary<string, EspEntry> entryMap,
            MeshJob job,
            out string warning)
        {
            warning = "";
            if (catalog.MeshUsers == null ||
                !catalog.MeshUsers.TryGetValue(job.MeshPath, out var users) ||
                users == null ||
                users.Count == 0)
                return false;

            // Only refuse when a player vendor and a world object share the mesh.
            // Two vendors sharing is fine. Two bobbleheads sharing is fine.
            EspEntry? world = null;
            bool anyVendor = false;
            foreach (var userId in users)
            {
                if (!entryMap.TryGetValue(userId, out var entry))
                    entry = catalog.Entries.FirstOrDefault(e =>
                        string.Equals(e.Id, userId, StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;
                if (EspCatalogBuilder.IsPlayerVendorEditorId(entry.EditorId))
                {
                    anyVendor = true;
                    continue;
                }
                // ATX_Workshop_* CAMP buildables share meshes with stash vendors
                // (e.g. Slocum's Joe). Editing them only hits player CAMPs.
                if (EspCatalogBuilder.IsCampBuildableEditorId(entry.EditorId))
                    continue;
                world ??= entry;
            }
            if (!anyVendor || world == null)
                return false;

            string worldLabel = !string.IsNullOrWhiteSpace(world.Name) ? world.Name
                : (!string.IsNullOrWhiteSpace(world.EditorId) ? world.EditorId : world.Id);
            var vendorLabels = job.EntryIds
                .Select(id =>
                {
                    if (!entryMap.TryGetValue(id, out var e)) return id;
                    if (!string.IsNullOrWhiteSpace(e.Name)) return e.Name;
                    if (!string.IsNullOrWhiteSpace(e.EditorId)) return e.EditorId;
                    return e.Id;
                })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            string vendors = vendorLabels.Count == 0 ? job.MeshPath : string.Join(", ", vendorLabels);
            warning = $"{vendors}: skipped — mesh also used by world object '{worldLabel}' ({job.MeshPath}).";
            return true;
        }

        /// <summary>
        /// Prefer a NoGlow albedo already listed on the material, or the common
        /// Foo_d → Foo_NoGlow_d sibling used by vendor outline packs.
        /// </summary>
        private static string? PreferNoGlowDiffuse(List<string> slots)
        {
            if (slots == null || slots.Count == 0) return null;
            foreach (var slot in slots)
            {
                if (!string.IsNullOrWhiteSpace(slot) &&
                    slot.Contains("noglow", StringComparison.OrdinalIgnoreCase))
                    return slot;
            }

            string diffuse = slots[0] ?? "";
            if (string.IsNullOrWhiteSpace(diffuse) ||
                diffuse.Contains("noglow", StringComparison.OrdinalIgnoreCase))
                return null;

            // ATX_Foo_d.dds → ATX_Foo_NoGlow_d.dds
            int d = diffuse.LastIndexOf("_d.", StringComparison.OrdinalIgnoreCase);
            if (d <= 0) return null;
            return diffuse.Substring(0, d) + "_NoGlow" + diffuse.Substring(d);
        }

        public static string SanitizeModName(string name)
        {
            var chars = (name ?? "Custom").Where(c => char.IsLetterOrDigit(c) || c is '_' or '-').ToArray();
            string s = new string(chars);
            return string.IsNullOrWhiteSpace(s) ? "Custom" : s;
        }

        private static string SafeArchiveName(string name)
        {
            string s = SanitizeModName(name);
            if (ArchiveNaming.IsSafe(s)) return s;
            return ArchiveNaming.ToSafeBaseName(s.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase) ? s : "ESP_" + s);
        }

        public static string MakeEspFileName(string name)
        {
            string safeName = SafeArchiveName(string.IsNullOrWhiteSpace(name) ? "Custom" : name);
            return safeName.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase)
                ? safeName + ".ba2"
                : "ESP_" + safeName + ".ba2";
        }

        private static EspBuildResult Fail(EspBuildResult result, string error)
        {
            result.Ok = false;
            result.Error = error;
            return result;
        }
    }
}