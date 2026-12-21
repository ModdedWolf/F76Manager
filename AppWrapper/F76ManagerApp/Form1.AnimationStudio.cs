using System.Text.Json;
using F76ManagerApp.Managers;

namespace F76ManagerApp;

public partial class Form1
{
    private sealed class AnimationStudioSession
    {
        public string EntryPath { get; init; } = "";
        public string ArchiveRef { get; init; } = "";
        public string SourceContext { get; init; } = "";
        public bool IsFolder { get; init; }
        public byte[] TargetBytes { get; init; } = Array.Empty<byte>();
        public HkxAnimationReader.EditableClip TargetClip { get; init; } = null!;
        public List<HkxAnimationReader.QsTransform[]>? LoadedSourceFrames { get; set; }
        public float LoadedSourceDuration { get; set; }
        public string LoadedSourceLabel { get; set; } = "";
    }

    private readonly object _animStudioGate = new();
    private AnimationStudioSession? _animSession;
    private volatile bool _animStudioOpen;

    private static int GetAnimRequestId(JsonElement root) =>
        root.TryGetProperty("requestId", out var id) && id.TryGetInt32(out int value) ? value : 0;

    private void HandleAnimationStudioMessage(string type, JsonElement root)
    {
        switch (type)
        {
            case "ANIM_STUDIO_SET_OPEN":
                _animStudioOpen = root.TryGetProperty("open", out var oEl) && oEl.ValueKind == JsonValueKind.True;
                break;
            case "ANIM_STUDIO_CATALOG":
                HandleAnimStudioCatalog(root);
                break;
            case "ANIM_STUDIO_LOAD_TARGET":
                HandleAnimStudioLoadTarget(root);
                break;
            case "ANIM_STUDIO_PICK_TARGET_FILE":
                HandleAnimStudioPickTargetFile(root);
                break;
            case "ANIM_STUDIO_PICK_SOURCE":
                HandleAnimStudioPickSource(root);
                break;
            case "ANIM_STUDIO_LOAD_FILE_SOURCE":
                HandleAnimStudioLoadFileSource(root);
                break;
            case "ANIM_STUDIO_LOAD_GAME_SOURCE":
                HandleAnimStudioLoadGameSource(root);
                break;
            case "ANIM_STUDIO_PREVIEW_TWEAK":
                HandleAnimStudioPreviewTweak(root);
                break;
            case "ANIM_STUDIO_APPLY":
                HandleAnimStudioApply(root);
                break;
            case "ANIM_STUDIO_SAVE_PROJECT":
                HandleAnimStudioSaveProject(root);
                break;
            case "ANIM_STUDIO_LOAD_PROJECT":
                HandleAnimStudioLoadProject(root);
                break;
            case "ANIM_STUDIO_RELOAD_MODEL":
                HandleAnimStudioReloadModel(root);
                break;
        }
    }

    private void HandleAnimStudioCatalog(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        string actor = TryGetString(root, "actor", out var a) ? (a ?? "").Trim() : "";
        string category = TryGetString(root, "category", out var c) ? (c ?? "").Trim().ToLowerInvariant() : "";
        string search = TryGetString(root, "search", out var s) ? (s ?? "").Trim() : "";
        int limit = root.TryGetProperty("limit", out var lim) && lim.TryGetInt32(out int lv) ? Math.Clamp(lv, 20, 400) : 200;
        bool includeActors = !root.TryGetProperty("includeActors", out var ia) || ia.ValueKind != JsonValueKind.False;

        Task.Run(() =>
        {
            try
            {
                var catalog = AnimationStudioService.GetCatalog(LogActivity);
                IEnumerable<AnimationStudioService.AnimationEntry> query = catalog.Entries;

                if (!string.IsNullOrEmpty(actor) && !actor.Equals("all", StringComparison.OrdinalIgnoreCase))
                    query = query.Where(e => e.ActorId.Equals(actor, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrEmpty(category) && !category.Equals("all", StringComparison.OrdinalIgnoreCase))
                    query = query.Where(e => e.Category.Equals(category, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrEmpty(search))
                {
                    string[] terms = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    query = query.Where(e =>
                    {
                        foreach (string term in terms)
                        {
                            if (!e.FriendlyName.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                                !e.Path.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                                !e.ActorLabel.Contains(term, StringComparison.OrdinalIgnoreCase))
                                return false;
                        }
                        return true;
                    });
                }

                var matched = query.ToList();
                var page = matched.Take(limit).Select(e => new
                {
                    archive = e.Archive,
                    path = e.Path,
                    actorId = e.ActorId,
                    actorLabel = e.ActorLabel,
                    name = e.Name,
                    friendlyName = e.FriendlyName,
                    category = e.Category
                }).ToList();

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_CATALOG_RESULT",
                    requestId,
                    ok = true,
                    hasGameData = catalog.Entries.Count > 0,
                    total = matched.Count,
                    actors = includeActors
                        ? catalog.Actors.Select(ac => new { id = ac.Id, label = ac.Label, count = ac.Count }).ToList()
                        : null,
                    entries = page
                }));
            }
            catch (Exception ex)
            {
                LogError($"[ANIM] Catalog query failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_CATALOG_RESULT",
                    requestId,
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleAnimStudioPickTargetFile(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        this.Invoke(() =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Choose a Fallout 76 animation (.hkx)",
                Filter = "Havok Animation (*.hkx)|*.hkx|All files (*.*)|*.*",
                InitialDirectory = GetBundleExtractStartDir(),
                CheckFileExists = true
            };
            if (ofd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName))
                return;
            string picked = ofd.FileName;
            _lastBundleExtractDir = Path.GetDirectoryName(picked);
            LoadAnimStudioTargetAsync(requestId, archiveRef: "", entryPath: picked, isFolder: false, overrideFilePath: picked);
        });
    }

    private void HandleAnimStudioLoadTarget(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        string archiveRef = TryGetString(root, "archive", out var a) ? (a ?? "") : "";
        string entryPath = TryGetString(root, "entryPath", out var p) ? (p ?? "") : "";
        string overrideSource = TryGetString(root, "sourceFile", out var sf) ? (sf ?? "") : "";
        bool isFolder = root.TryGetProperty("isFolder", out var fEl) && fEl.ValueKind == JsonValueKind.True;
        bool vanillaOnly = root.TryGetProperty("vanillaOnly", out var voEl) && voEl.ValueKind == JsonValueKind.True;

        LoadAnimStudioTargetAsync(requestId, archiveRef, entryPath, isFolder, overrideSource, vanillaOnly);
    }

    private void LoadAnimStudioTargetAsync(int requestId, string archiveRef, string entryPath, bool isFolder, string overrideFilePath, bool vanillaOnly = false)
    {
        Task.Run(() =>
        {
            try
            {
                byte[] bytes;
                string resolveContext;
                string cleanEntry = (entryPath ?? "").Replace('\\', '/').TrimStart('/');

                if (!string.IsNullOrWhiteSpace(overrideFilePath) && File.Exists(overrideFilePath))
                {
                    bytes = File.ReadAllBytes(overrideFilePath);
                    resolveContext = Path.GetDirectoryName(overrideFilePath) ?? "";
                    if (string.IsNullOrWhiteSpace(cleanEntry) || Path.IsPathRooted(cleanEntry))
                    {
                        string lower = overrideFilePath.Replace('\\', '/');
                        int m = lower.IndexOf("meshes/", StringComparison.OrdinalIgnoreCase);
                        cleanEntry = m >= 0 ? lower[m..] : Path.GetFileName(overrideFilePath);
                    }
                }
                else if (isFolder)
                {
                    resolveContext = archiveRef;
                    bytes = ReadPreviewFolderFile(archiveRef, cleanEntry);
                }
                else
                {
                    resolveContext = File.Exists(archiveRef) ? archiveRef : ResolveBundleBa2Path(archiveRef);
                    bytes = BA2Utility.ReadEntryBytes(resolveContext, cleanEntry, LogActivity);
                }

                HkxAnimationReader.EditableClip editable = HkxAnimationReader.ReadEditable(bytes, cleanEntry, resolveContext, LogActivity);
                if (!editable.Ok)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ANIM_STUDIO_TARGET_LOADED",
                        requestId,
                        ok = false,
                        error = string.IsNullOrWhiteSpace(editable.Message) ? "This HKX file is not a playable animation." : editable.Message
                    }));
                    return;
                }

                HkxAnimationReader.Result preview = HkxAnimationReader.BuildPreviewFromBoneFrames(
                    editable.BoneNames,
                    editable.BoneParents,
                    editable.ReferencePose,
                    editable.BoneFrames,
                    editable.Duration,
                    withMatrices: true);

                var meshPayload = BuildAnimStudioMeshPayload(cleanEntry, resolveContext, preview, wantModel: true, vanillaOnly: vanillaOnly);
                var bodyParts = AnimationImporter.DetectBodyParts(editable.BoneNames);

                // Base local pose (frame 0 of original clip) + rest pose so JS can evaluate FK in real time at 60 FPS!
                var baseLocal = editable.BoneFrames.Count > 0 ? editable.BoneFrames[0] : editable.ReferencePose.ToArray();
                float[] baseTrs = PackQsArray(baseLocal);
                float[] refTrs = PackQsArray(editable.ReferencePose);

                var session = new AnimationStudioSession
                {
                    EntryPath = cleanEntry,
                    ArchiveRef = archiveRef,
                    SourceContext = resolveContext,
                    IsFolder = isFolder,
                    TargetBytes = bytes,
                    TargetClip = editable
                };
                lock (_animStudioGate)
                {
                    _animSession = session;
                }

                string actorId = AnimationStudioService.ExtractActorId(cleanEntry);
                string fileName = Path.GetFileName(cleanEntry);

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_TARGET_LOADED",
                    requestId,
                    ok = true,
                    entryPath = cleanEntry,
                    fileName,
                    friendlyName = AnimationStudioService.FormatFriendlyName(fileName),
                    actorId,
                    actorLabel = AnimationStudioService.FormatActorLabel(actorId),
                    duration = editable.Duration,
                    frameCount = editable.FrameCount,
                    trackCount = editable.TrackCount,
                    isTagfile = editable.IsTagfile,
                    skeleton = new
                    {
                        names = editable.BoneNames,
                        parents = editable.BoneParents,
                        baseTrs = ToBase64(baseTrs),
                        refTrs = ToBase64(refTrs),
                        inverseBind = preview.InverseBind != null ? ToBase64(preview.InverseBind) : null
                    },
                    bodyParts = bodyParts.Select(bp => new
                    {
                        id = bp.Id,
                        label = bp.Label,
                        category = bp.Category,
                        allowMove = bp.AllowMove,
                        primaryBone = bp.PrimaryBone,
                        mirrorBone = bp.MirrorBone,
                        bones = bp.Bones
                    }),
                    mesh = meshPayload
                }));
            }
            catch (Exception ex)
            {
                LogError($"[ANIM] Could not load target animation '{entryPath}': {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_TARGET_LOADED",
                    requestId,
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleAnimStudioPickSource(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        this.Invoke(() =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Choose an animation file to import",
                Filter = "Animation files (*.hkx;*.glb;*.gltf;*.bvh;*.ueanim;*.json)|*.hkx;*.glb;*.gltf;*.bvh;*.ueanim;*.json|Havok Animation (*.hkx)|*.hkx|3D Model Animation (*.glb;*.gltf)|*.glb;*.gltf|Motion Capture (*.bvh)|*.bvh|Unreal Engine / FModel (*.ueanim)|*.ueanim|F76 Animation Project (*.json)|*.json|All files (*.*)|*.*",
                InitialDirectory = GetBundleExtractStartDir(),
                CheckFileExists = true
            };
            if (ofd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName))
                return;
            string picked = ofd.FileName;
            _lastBundleExtractDir = Path.GetDirectoryName(picked);
            ImportExternalSourceAsync(requestId, picked);
        });
    }

    private void HandleAnimStudioLoadFileSource(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        if (!TryGetString(root, "filePath", out var filePath) || string.IsNullOrWhiteSpace(filePath)) return;
        ImportExternalSourceAsync(requestId, filePath);
    }

    private void ImportExternalSourceAsync(int requestId, string filePath)
    {
        Task.Run(() =>
        {
            AnimationStudioSession? session;
            lock (_animStudioGate) session = _animSession;
            if (session == null)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_SOURCE_LOADED", requestId, ok = false, error = "Pick a target animation first." }));
                return;
            }

            try
            {
                var imported = AnimationImporter.ImportFile(filePath, session.TargetClip, LogActivity);
                if (!imported.Ok)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_SOURCE_LOADED", requestId, ok = false, error = imported.Error }));
                    return;
                }

                lock (_animStudioGate)
                {
                    if (_animSession == session)
                    {
                        session.LoadedSourceFrames = imported.BoneFrames;
                        session.LoadedSourceDuration = imported.Duration;
                        session.LoadedSourceLabel = Path.GetFileName(filePath);
                    }
                }

                var preview = HkxAnimationReader.BuildPreviewFromBoneFrames(
                    session.TargetClip.BoneNames,
                    session.TargetClip.BoneParents,
                    session.TargetClip.ReferencePose,
                    imported.BoneFrames,
                    imported.Duration,
                    withMatrices: true);

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_SOURCE_LOADED",
                    requestId,
                    ok = true,
                    sourceKind = "file",
                    sourceName = Path.GetFileName(filePath),
                    sourceFormat = imported.SourceFormat,
                    duration = imported.Duration,
                    frameCount = imported.BoneFrames.Count,
                    matchedBones = imported.MatchedBones,
                    sourceBones = imported.SourceBones,
                    animation = PackAnimationPreview(preview)
                }));
            }
            catch (Exception ex)
            {
                LogError($"[ANIM] Source import failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_SOURCE_LOADED", requestId, ok = false, error = ex.Message }));
            }
        });
    }

    private void HandleAnimStudioLoadGameSource(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        string archive = TryGetString(root, "archive", out var a) ? (a ?? "") : "";
        string entryPath = TryGetString(root, "path", out var p) ? (p ?? "") : "";

        Task.Run(() =>
        {
            AnimationStudioSession? session;
            lock (_animStudioGate) session = _animSession;
            if (session == null)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_SOURCE_LOADED", requestId, ok = false, error = "Pick a target animation first." }));
                return;
            }

            try
            {
                string resolveCtx = File.Exists(archive) ? archive : ResolveBundleBa2Path(archive);
                byte[] bytes = BA2Utility.ReadEntryBytes(resolveCtx, entryPath, LogActivity);
                var imported = AnimationImporter.ImportHkxBytes(bytes, entryPath, resolveCtx, session.TargetClip, LogActivity);
                if (!imported.Ok)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_SOURCE_LOADED", requestId, ok = false, error = imported.Error }));
                    return;
                }

                string friendly = AnimationStudioService.FormatFriendlyName(Path.GetFileName(entryPath));
                lock (_animStudioGate)
                {
                    if (_animSession == session)
                    {
                        session.LoadedSourceFrames = imported.BoneFrames;
                        session.LoadedSourceDuration = imported.Duration;
                        session.LoadedSourceLabel = friendly;
                    }
                }

                var preview = HkxAnimationReader.BuildPreviewFromBoneFrames(
                    session.TargetClip.BoneNames,
                    session.TargetClip.BoneParents,
                    session.TargetClip.ReferencePose,
                    imported.BoneFrames,
                    imported.Duration,
                    withMatrices: true);

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_SOURCE_LOADED",
                    requestId,
                    ok = true,
                    sourceKind = "game",
                    sourceName = friendly,
                    sourcePath = entryPath,
                    sourceFormat = imported.SourceFormat,
                    duration = imported.Duration,
                    frameCount = imported.BoneFrames.Count,
                    matchedBones = imported.MatchedBones,
                    sourceBones = imported.SourceBones,
                    animation = PackAnimationPreview(preview)
                }));
            }
            catch (Exception ex)
            {
                LogError($"[ANIM] Game source load failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_SOURCE_LOADED", requestId, ok = false, error = ex.Message }));
            }
        });
    }

    private void HandleAnimStudioPreviewTweak(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        bool useLoadedSource = root.TryGetProperty("useLoadedSource", out var uls) && uls.ValueKind == JsonValueKind.True;
        var tweak = ParseTweakOptions(root);

        Task.Run(() =>
        {
            AnimationStudioSession? session;
            lock (_animStudioGate) session = _animSession;
            if (session == null) return;

            try
            {
                var baseFrames = useLoadedSource && session.LoadedSourceFrames != null
                    ? session.LoadedSourceFrames
                    : session.TargetClip.BoneFrames;
                float baseDur = useLoadedSource && session.LoadedSourceFrames != null
                    ? session.LoadedSourceDuration
                    : session.TargetClip.Duration;

                var (frames, dur) = AnimationImporter.ApplyTweaks(baseFrames, baseDur, tweak);
                var preview = HkxAnimationReader.BuildPreviewFromBoneFrames(
                    session.TargetClip.BoneNames,
                    session.TargetClip.BoneParents,
                    session.TargetClip.ReferencePose,
                    frames,
                    dur,
                    withMatrices: true);

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_TWEAK_PREVIEW",
                    requestId,
                    ok = true,
                    duration = dur,
                    frameCount = frames.Count,
                    animation = PackAnimationPreview(preview)
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_TWEAK_PREVIEW", requestId, ok = false, error = ex.Message }));
            }
        });
    }

    private void HandleAnimStudioApply(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        string mode = TryGetString(root, "mode", out var m) ? (m ?? "replace") : "replace";
        string outputMode = TryGetString(root, "outputMode", out var om) ? (om ?? "stage") : "stage";
        string modName = TryGetString(root, "modName", out var mn) ? (mn ?? "") : "";
        bool useLoadedSource = root.TryGetProperty("useLoadedSource", out var uls) && uls.ValueKind == JsonValueKind.True;
        bool useRestPoseBase = root.TryGetProperty("useRestPoseBase", out var urp) && urp.ValueKind == JsonValueKind.True;
        float makeDuration = root.TryGetProperty("duration", out var dEl) && dEl.TryGetSingle(out float dv) ? dv : 2f;
        bool makeSmoothLoop = !root.TryGetProperty("smoothLoop", out var slEl) || slEl.ValueKind != JsonValueKind.False;
        var tweak = ParseTweakOptions(root);
        var keyframes = mode == "make" ? ParseKeyframes(root) : null;

        // If exporting raw .hkx, pick the save destination on the UI thread first.
        string? exportHkxPath = null;
        if (outputMode == "export_hkx")
        {
            AnimationStudioSession? current;
            lock (_animStudioGate) current = _animSession;
            string defaultName = current != null ? Path.GetFileName(current.EntryPath) : "custom_animation.hkx";
            this.Invoke(() =>
            {
                using var sfd = new SaveFileDialog
                {
                    Title = "Save Fallout 76 Animation (.hkx)",
                    Filter = "Havok Animation (*.hkx)|*.hkx",
                    FileName = defaultName,
                    InitialDirectory = GetBundleExtractStartDir()
                };
                if (sfd.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(sfd.FileName))
                {
                    exportHkxPath = sfd.FileName;
                    _lastBundleExtractDir = Path.GetDirectoryName(exportHkxPath);
                }
            });
            if (string.IsNullOrWhiteSpace(exportHkxPath))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_APPLY_RESULT", requestId, ok = false, cancelled = true }));
                return;
            }
        }

        Task.Run(() =>
        {
            AnimationStudioSession? session;
            lock (_animStudioGate) session = _animSession;
            if (session == null)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "ANIM_STUDIO_APPLY_RESULT", requestId, ok = false, error = "No target animation is loaded." }));
                return;
            }

            try
            {
                if (!session.TargetClip.IsTagfile)
                    throw new InvalidDataException("The target animation is not a Fallout 76 TAG0 .hkx file.");

                List<HkxAnimationReader.QsTransform[]> finalFrames;
                float finalDuration;

                if (mode == "make")
                {
                    var basePose = useRestPoseBase || session.TargetClip.BoneFrames.Count == 0
                        ? session.TargetClip.ReferencePose.ToArray()
                        : session.TargetClip.BoneFrames[0];
                    (finalFrames, finalDuration) = AnimationImporter.EvaluateKeyframes(
                        basePose, keyframes ?? new List<AnimationImporter.KeyframePose>(), makeDuration, makeSmoothLoop);
                }
                else if (mode == "tweak")
                {
                    (finalFrames, finalDuration) = AnimationImporter.ApplyTweaks(
                        session.TargetClip.BoneFrames, session.TargetClip.Duration, tweak);
                }
                else
                {
                    if (!useLoadedSource || session.LoadedSourceFrames == null || session.LoadedSourceFrames.Count == 0)
                        throw new InvalidDataException("Choose a replacement animation first.");
                    (finalFrames, finalDuration) = AnimationImporter.ApplyTweaks(
                        session.LoadedSourceFrames, session.LoadedSourceDuration, tweak);
                }

                byte[] encoded = HkxAnimationWriter.EncodeFromBoneFrames(
                    session.TargetBytes,
                    session.TargetClip,
                    finalFrames,
                    finalDuration,
                    preserveRootMotion: false);

                // Quick sanity verify with our own reader before saving!
                var verify = HkxAnimationReader.Read(encoded, session.EntryPath, session.SourceContext, LogActivity);
                if (!verify.Ok)
                    throw new InvalidDataException($"Encoded animation failed verification: {verify.Message}");

                if (outputMode == "export_hkx" && !string.IsNullOrWhiteSpace(exportHkxPath))
                {
                    File.WriteAllBytes(exportHkxPath, encoded);
                    LogActivity($"[ANIM] Saved custom HKX to '{exportHkxPath}' ({encoded.Length:N0} bytes).");
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ANIM_STUDIO_APPLY_RESULT",
                        requestId,
                        ok = true,
                        outputMode,
                        savedPath = exportHkxPath,
                        size = encoded.Length
                    }));
                    return;
                }

                if (outputMode == "install_ba2")
                {
                    string stem = string.IsNullOrWhiteSpace(modName)
                        ? AnimationStudioService.MakeSafeModStem(
                            $"{AnimationStudioService.ExtractActorId(session.EntryPath)}_{Path.GetFileNameWithoutExtension(session.EntryPath)}_Custom")
                        : modName;

                    string ba2Path = AnimationStudioService.BuildStandaloneBa2(
                        encoded,
                        session.EntryPath,
                        stem,
                        AppPaths.LiveBundlesPath,
                        LogActivity);
                    string ba2Name = Path.GetFileName(ba2Path);

                    void FinishInstall()
                    {
                        AddNewBundleToActiveProfileAndPreset(new List<string> { ba2Name });
                        SendDataToWeb(deferHeavyWork: true);
                    }
                    if (InvokeRequired) Invoke(FinishInstall);
                    else FinishInstall();

                    LogActivity($"[ANIM] Built and added animation mod '{ba2Name}' ({session.EntryPath}).");
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ANIM_STUDIO_APPLY_RESULT",
                        requestId,
                        ok = true,
                        outputMode,
                        ba2Name,
                        ba2Path,
                        entryPath = session.EntryPath
                    }));
                    return;
                }

                // Default: "stage" into BA2 Studio as a replacement file (just like Sound Replacer!)
                string stagingDir = Path.Combine(AppPaths.BundleIsolatePath, "_anims", Guid.NewGuid().ToString("N")[..12]);
                Directory.CreateDirectory(stagingDir);
                string stagedFile = Path.Combine(stagingDir, Path.GetFileName(session.EntryPath));
                File.WriteAllBytes(stagedFile, encoded);
                LogActivity($"[ANIM] Staged animation replacement for '{session.EntryPath}' ({encoded.Length:N0} bytes).");

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_APPLY_RESULT",
                    requestId,
                    ok = true,
                    outputMode = "stage",
                    entryPath = session.EntryPath,
                    source = stagedFile,
                    size = encoded.LongLength
                }));
            }
            catch (Exception ex)
            {
                LogError($"[ANIM] Apply failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_APPLY_RESULT",
                    requestId,
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleAnimStudioSaveProject(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        string json = TryGetString(root, "projectJson", out var pj) ? (pj ?? "") : "";
        string suggested = TryGetString(root, "suggestedName", out var sn) ? (sn ?? "MyAnimation.f76anim.json") : "MyAnimation.f76anim.json";
        if (string.IsNullOrWhiteSpace(json)) return;

        this.Invoke(() =>
        {
            using var sfd = new SaveFileDialog
            {
                Title = "Save Animation Studio Project",
                Filter = "F76 Animation Project (*.f76anim.json)|*.f76anim.json|JSON (*.json)|*.json",
                FileName = suggested,
                InitialDirectory = GetBundleExtractStartDir()
            };
            if (sfd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(sfd.FileName)) return;
            try
            {
                File.WriteAllText(sfd.FileName, json);
                _lastBundleExtractDir = Path.GetDirectoryName(sfd.FileName);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_PROJECT_SAVED",
                    requestId,
                    ok = true,
                    path = sfd.FileName,
                    name = Path.GetFileName(sfd.FileName)
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_PROJECT_SAVED",
                    requestId,
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleAnimStudioLoadProject(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        this.Invoke(() =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Load Animation Studio Project",
                Filter = "F76 Animation Project (*.f76anim.json;*.json)|*.f76anim.json;*.json",
                InitialDirectory = GetBundleExtractStartDir(),
                CheckFileExists = true
            };
            if (ofd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName)) return;
            try
            {
                string json = File.ReadAllText(ofd.FileName);
                _lastBundleExtractDir = Path.GetDirectoryName(ofd.FileName);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_PROJECT_LOADED",
                    requestId,
                    ok = true,
                    name = Path.GetFileName(ofd.FileName),
                    projectJson = json
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_PROJECT_LOADED",
                    requestId,
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleAnimStudioReloadModel(JsonElement root)
    {
        int requestId = GetAnimRequestId(root);
        bool vanillaOnly = root.TryGetProperty("vanillaOnly", out var voEl) && voEl.ValueKind == JsonValueKind.True;

        Task.Run(() =>
        {
            AnimationStudioSession? session;
            lock (_animStudioGate) session = _animSession;
            if (session == null) return;

            try
            {
                var preview = HkxAnimationReader.BuildPreviewFromBoneFrames(
                    session.TargetClip.BoneNames,
                    session.TargetClip.BoneParents,
                    session.TargetClip.ReferencePose,
                    session.TargetClip.BoneFrames,
                    session.TargetClip.Duration,
                    withMatrices: true);

                var meshPayload = BuildAnimStudioMeshPayload(
                    session.EntryPath, session.SourceContext, preview, wantModel: true, vanillaOnly: vanillaOnly);

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_MODEL_RELOADED",
                    requestId,
                    ok = true,
                    vanillaOnly,
                    mesh = meshPayload
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ANIM_STUDIO_MODEL_RELOADED",
                    requestId,
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private object BuildAnimStudioMeshPayload(string entryPath, string resolveContext, HkxAnimationReader.Result anim, bool wantModel, bool vanillaOnly = false)
    {
        var bonePositions = new float[anim.Bones.Count * 3];
        var boneParents = new int[anim.Bones.Count];
        var boneNames = new List<string>(anim.Bones.Count);
        for (int i = 0; i < anim.Bones.Count; i++)
        {
            bonePositions[i * 3] = anim.Bones[i].X;
            bonePositions[i * 3 + 1] = anim.Bones[i].Y;
            bonePositions[i * 3 + 2] = anim.Bones[i].Z;
            boneParents[i] = anim.Bones[i].Parent;
            boneNames.Add(anim.Bones[i].Name ?? "");
        }

        var shapes = new List<object>();
        var textures = new List<string>();
        string modelPath = "";
        string modelStatus = "";
        float minX = anim.MinX, minY = anim.MinY, minZ = anim.MinZ;
        float maxX = anim.MaxX, maxY = anim.MaxY, maxZ = anim.MaxZ;

        if (wantModel)
        {
            HkxAnimationReader.ActorModel model = HkxAnimationReader.LoadActorModel(entryPath, resolveContext, anim, LogActivity, vanillaOnly);
            modelStatus = model.Status ?? "not_found";
            modelPath = model.Path ?? "";
            if (model.Status == "ok")
            {
                foreach (NifMeshReader.Shape shape in model.Shapes)
                    shapes.Add(PackPreviewShape(shape));
                foreach (byte[] png in model.TexturePngs)
                    textures.Add("data:image/png;base64," + Convert.ToBase64String(png));
                if (model.Bounds != null)
                {
                    minX = model.Bounds[0]; minY = model.Bounds[1]; minZ = model.Bounds[2];
                    maxX = model.Bounds[3]; maxY = model.Bounds[4]; maxZ = model.Bounds[5];
                }
            }
        }

        return new
        {
            shapes,
            textures,
            modelPath,
            modelStatus,
            bones = new
            {
                positions = ToBase64(bonePositions),
                parents = ToBase64(boneParents),
                names = boneNames
            },
            animation = PackAnimationPreview(anim),
            bounds = new
            {
                min = new[] { minX, minY, minZ },
                max = new[] { maxX, maxY, maxZ }
            }
        };
    }

    private static object PackPreviewShape(NifMeshReader.Shape shape) => new
    {
        name = shape.Name,
        material = shape.Material,
        positions = ToBase64(shape.Positions),
        normals = shape.Normals == null ? null : ToBase64(shape.Normals),
        uvs = shape.Uvs == null ? null : ToBase64(shape.Uvs),
        indices = ToBase64(shape.Indices),
        joints = shape.Joints == null ? null : ToBase64(shape.Joints),
        weights = shape.Weights == null ? null : ToBase64(shape.Weights),
        texture = shape.Texture,
        textureStatus = shape.TextureStatus,
        texturePath = shape.TexturePath,
        textureFormat = shape.TextureFormat,
        alphaTest = shape.AlphaTest ? Math.Clamp(shape.AlphaThreshold, 0.02f, 0.9f) : 0f,
        alphaBlend = shape.AlphaBlend || shape.IsEffect
    };

    private static object PackAnimationPreview(HkxAnimationReader.Result anim) => new
    {
        duration = anim.Duration,
        frameCount = anim.FrameCount,
        trimmed = anim.Trimmed,
        positions = anim.WorldPositions != null ? ToBase64(anim.WorldPositions) : null,
        matrices = anim.WorldMatrices != null ? ToBase64(anim.WorldMatrices) : null,
        inverseBind = anim.InverseBind != null ? ToBase64(anim.InverseBind) : null
    };

    private static float[] PackQsArray(IReadOnlyList<HkxAnimationReader.QsTransform> list)
    {
        var arr = new float[list.Count * 10];
        for (int i = 0; i < list.Count; i++)
        {
            var q = list[i];
            int o = i * 10;
            arr[o] = q.Tx; arr[o + 1] = q.Ty; arr[o + 2] = q.Tz;
            arr[o + 3] = q.Rx; arr[o + 4] = q.Ry; arr[o + 5] = q.Rz; arr[o + 6] = q.Rw;
            arr[o + 7] = q.Sx; arr[o + 8] = q.Sy; arr[o + 9] = q.Sz;
        }
        return arr;
    }

    private static AnimationImporter.TweakOptions ParseTweakOptions(JsonElement root)
    {
        var opt = new AnimationImporter.TweakOptions();
        if (root.TryGetProperty("speed", out var sp) && sp.TryGetSingle(out float spv))
            opt.Speed = Math.Clamp(spv, 0.1f, 8f);
        if (root.TryGetProperty("reverse", out var rev) && rev.ValueKind == JsonValueKind.True)
            opt.Reverse = true;
        if (root.TryGetProperty("freeze", out var fr) && fr.ValueKind == JsonValueKind.True)
            opt.Freeze = true;
        if (root.TryGetProperty("freezeFraction", out var ff) && ff.TryGetSingle(out float ffv))
            opt.FreezeFraction = Math.Clamp(ffv, 0f, 1f);
        if (root.TryGetProperty("smoothLoop", out var sl) && sl.ValueKind == JsonValueKind.True)
            opt.SmoothLoop = true;
        return opt;
    }

    private static List<AnimationImporter.KeyframePose> ParseKeyframes(JsonElement root)
    {
        var list = new List<AnimationImporter.KeyframePose>();
        if (!root.TryGetProperty("keyframes", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return list;
        foreach (JsonElement el in arr.EnumerateArray())
        {
            var kf = new AnimationImporter.KeyframePose
            {
                Time = el.TryGetProperty("time", out var tEl) && tEl.TryGetSingle(out float tv) ? tv : 0f,
                Easing = el.TryGetProperty("easing", out var eEl) && eEl.ValueKind == JsonValueKind.String ? (eEl.GetString() ?? "smooth") : "smooth"
            };
            if (el.TryGetProperty("bones", out var bArr) && bArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement bEl in bArr.EnumerateArray())
                {
                    if (!bEl.TryGetProperty("boneIndex", out var bi) || !bi.TryGetInt32(out int idx)) continue;
                    kf.Bones.Add(new AnimationImporter.BonePoseDelta
                    {
                        BoneIndex = idx,
                        Rx = bEl.TryGetProperty("rx", out var rx) && rx.TryGetSingle(out float vrx) ? vrx : 0f,
                        Ry = bEl.TryGetProperty("ry", out var ry) && ry.TryGetSingle(out float vry) ? vry : 0f,
                        Rz = bEl.TryGetProperty("rz", out var rz) && rz.TryGetSingle(out float vrz) ? vrz : 0f,
                        Tx = bEl.TryGetProperty("tx", out var tx) && tx.TryGetSingle(out float vtx) ? vtx : 0f,
                        Ty = bEl.TryGetProperty("ty", out var ty) && ty.TryGetSingle(out float vty) ? vty : 0f,
                        Tz = bEl.TryGetProperty("tz", out var tz) && tz.TryGetSingle(out float vtz) ? vtz : 0f
                    });
                }
            }
            list.Add(kf);
        }
        return list;
    }
}
