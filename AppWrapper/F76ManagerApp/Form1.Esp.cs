using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;

namespace F76ManagerApp;

public partial class Form1
{
    private EspCatalog? _espCatalog;
    private Dictionary<string, EspEntry>? _espCatalogById;
    private readonly object _espGate = new();
    private int _latestEspEntryPreviewRequestId;

    private static Dictionary<string, EspEntry> BuildEspCatalogIndex(EspCatalog catalog)
    {
        var map = new Dictionary<string, EspEntry>(catalog.Entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var e in catalog.Entries)
        {
            if (!string.IsNullOrWhiteSpace(e.Id))
                map.TryAdd(e.Id, e);
        }
        return map;
    }

    private EspCatalog GetOrLoadEspCatalog(out Dictionary<string, EspEntry> byId, Action<string>? onProgress = null)
    {
        lock (_espGate)
        {
            if (_espCatalog == null)
            {
                _espCatalog = EspCatalogBuilder.LoadOrBuild(onProgress);
                _espCatalogById = BuildEspCatalogIndex(_espCatalog);
            }
            else if (_espCatalogById == null)
            {
                _espCatalogById = BuildEspCatalogIndex(_espCatalog);
            }
            byId = _espCatalogById;
            return _espCatalog;
        }
    }

    private void ResetEspCatalog()
    {
        lock (_espGate)
        {
            _espCatalog = null;
            _espCatalogById = null;
        }
        SendMessageToWeb(JsonSerializer.Serialize(new { type = "ESP_CATALOG_RESET" }));
    }

    private void HandleEspMessages(string type, JsonElement root)
    {
        switch (type)
        {
            case "ESP_SCAN_CATALOG":
                HandleEspScanCatalog(root);
                break;
            case "ESP_GET_CATALOG":
                HandleEspGetCatalog();
                break;
            case "ESP_QUERY":
                HandleEspQuery(root);
                break;
            case "ESP_ENTRY":
                HandleEspEntry(root);
                break;
            case "ESP_MATCH_IDS":
                HandleEspMatchIds(root);
                break;
            case "ESP_PREVIEW_MESH":
                HandleEspPreviewMesh(root);
                break;
            case "ESP_BUILD":
                HandleEspBuild(root);
                break;
            case "ESP_LIST_INSTALLED":
                HandleEspListInstalled();
                break;
            case "ESP_UNINSTALL":
                HandleEspUninstall(root);
                break;
            case "ESP_IMPORT_BA2":
                HandleEspImportBa2(root);
                break;
            case "ESP_SAVE_PROJECT":
                HandleEspSaveProject(root);
                break;
            case "ESP_LOAD_PROJECT":
                HandleEspLoadProject(root);
                break;
            case "ESP_LIST_PROJECTS":
                HandleEspListProjects();
                break;
            case "ESP_PICK_IMPORT_BA2":
                HandleEspPickImportBa2();
                break;
        }
    }

    private void HandleEspScanCatalog(JsonElement root)
    {
        bool force = root.TryGetProperty("force", out var f) && f.ValueKind == JsonValueKind.True;
        Task.Run(() =>
        {
            try
            {
                SendEspStatus("Scanning game data for ESP catalog...");
                var catalog = EspCatalogBuilder.LoadOrBuild(msg => SendEspStatus(msg), force);
                var byId = BuildEspCatalogIndex(catalog);
                lock (_espGate)
                {
                    _espCatalog = catalog;
                    _espCatalogById = byId;
                }
                EspMeshResolver.WarmUpAsync();
                SendEspCatalogSummary(catalog);
                SendEspStatus($"Catalog ready: {catalog.Entries.Count} entries.");
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_CATALOG",
                    ok = false,
                    error = ex.Message
                }));
                SendStatusMessage("error", "ESP catalog scan failed: " + ex.Message, "esp_scan_failed");
            }
        });
    }

    private void HandleEspGetCatalog()
    {
        Task.Run(() =>
        {
            try
            {
                var catalog = GetOrLoadEspCatalog(out _, msg => SendEspStatus(msg));
                EspMeshResolver.WarmUpAsync();
                SendEspCatalogSummary(catalog);
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_CATALOG",
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void SendEspCatalogSummary(EspCatalog catalog)
    {
        var byCategory = catalog.Entries
            .GroupBy(e => e.Category ?? "", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => EspSubsections.Summarize(g)
                    .Select(s => new { id = s.Id, label = s.Label, count = s.Count })
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "ESP_CATALOG",
            ok = true,
            categories = catalog.Categories.Select(c => new
            {
                id = c.Id,
                label = c.Label,
                count = c.Count,
                subcategories = byCategory.TryGetValue(c.Id ?? "", out var subs) ? subs : null
            }),
            entryCount = catalog.Entries.Count
        }));
    }

    private void HandleEspQuery(JsonElement root)
    {
        int token = root.TryGetProperty("token", out var tok) && tok.TryGetInt32(out var tv) ? tv : 0;
        string category = TryGetString(root, "category", out var cat) ? (cat ?? "") : "";
        string subcategory = TryGetString(root, "subcategory", out var sub) ? (sub ?? "").Trim() : "";
        string search = TryGetString(root, "search", out var q) ? (q ?? "") : "";
        string nameFilter = TryGetString(root, "nameFilter", out var nf) ? (nf ?? "") : "";
        int offset = root.TryGetProperty("offset", out var offEl) && offEl.TryGetInt32(out var ov) ? Math.Max(0, ov) : 0;
        int limit = root.TryGetProperty("limit", out var limEl) && limEl.TryGetInt32(out var lv) ? Math.Clamp(lv, 1, 500) : 200;
        bool append = root.TryGetProperty("append", out var ap) && ap.ValueKind == JsonValueKind.True;
        HashSet<string>? idFilter = null;
        if (root.TryGetProperty("ids", out var idsEl) && idsEl.ValueKind == JsonValueKind.Array)
        {
            idFilter = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var idEl in idsEl.EnumerateArray())
            {
                if (idEl.ValueKind == JsonValueKind.String)
                {
                    string? s = idEl.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) idFilter.Add(s);
                }
            }
        }

        Task.Run(() =>
        {
            try
            {
                EspCatalog catalog;
                lock (_espGate)
                {
                    catalog = _espCatalog ?? EspCatalogBuilder.LoadOrBuild();
                    _espCatalog = catalog;
                }

                var baseMatches = FilterEntries(catalog, category, search, idFilter).ToList();
                var subcategories = (!append && !string.IsNullOrEmpty(category) &&
                    !category.StartsWith("component:", StringComparison.OrdinalIgnoreCase) && idFilter == null)
                    ? EspSubsections.Summarize(baseMatches)
                        .Select(s => new { id = s.Id, label = s.Label, count = s.Count })
                        .ToList()
                    : null;

                IEnumerable<EspEntry> scoped = string.IsNullOrEmpty(subcategory)
                    ? baseMatches
                    : baseMatches.Where(e => string.Equals(EspSubsections.Classify(e).Id, subcategory, StringComparison.OrdinalIgnoreCase));

                var results = new EspSearchResults(scoped, search);
                var filtered = results.For(nameFilter);
                var page = filtered.Skip(offset).Take(limit).Select(e => new
                {
                    id = e.Id,
                    editorId = e.EditorId,
                    name = e.Name,
                    recordType = e.RecordType,
                    category = e.Category,
                    components = e.Components,
                    shared = e.Parts.Any(p => p.Shared) || e.SharesMeshWith.Count > 0
                }).ToList();

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_QUERY_RESULT",
                    ok = true,
                    token,
                    append,
                    offset,
                    total = filtered.Count,
                    subcategories,
                    filterCounts = new
                    {
                        all = results.All.Count,
                        named = results.Named.Count,
                        name = results.NameMatches.Count,
                        exact = results.Exact.Count
                    },
                    hasMore = offset + page.Count < filtered.Count,
                    entries = page
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_QUERY_RESULT",
                    ok = false,
                    token,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleEspEntry(JsonElement root)
    {
        if (!TryGetString(root, "id", out var id, required: true) || string.IsNullOrWhiteSpace(id))
            return;

        Task.Run(() =>
        {
            try
            {
                GetOrLoadEspCatalog(out var byId);

                if (!byId.TryGetValue(id!, out var entry))
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ESP_ENTRY_RESULT",
                        ok = false,
                        error = "Entry not found"
                    }));
                    return;
                }

                var shareNames = entry.SharesMeshWith
                    .Select(sid => byId.TryGetValue(sid, out var sharedEntry) ? (sharedEntry.Name ?? sid) : sid)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Take(12)
                    .ToList();

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_ENTRY_RESULT",
                    ok = true,
                    entry = new
                    {
                        id = entry.Id,
                        formId = entry.FormId,
                        editorId = entry.EditorId,
                        name = entry.Name,
                        recordType = entry.RecordType,
                        category = entry.Category,
                        parts = entry.Parts.Select(p => new { id = p.Id, label = p.Label, mesh = p.Mesh, shared = p.Shared }),
                        components = entry.Components,
                        sharesMeshWith = entry.SharesMeshWith.Take(12),
                        shareNames,
                        tags = entry.Tags,
                        recipe = entry.Recipe?.Select(r => new
                        {
                            name = r.Name,
                            count = r.Count,
                            entryId = r.EntryId,
                            category = r.Category,
                            recordType = r.RecordType,
                            component = r.Component
                        })
                    }
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_ENTRY_RESULT",
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleEspMatchIds(JsonElement root)
    {
        var categories = new List<string>();
        if (root.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in cats.EnumerateArray())
            {
                if (c.ValueKind == JsonValueKind.String)
                {
                    string? s = c.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) categories.Add(s);
                }
            }
        }
        string nameHint = TryGetString(root, "nameHint", out var hint) ? (hint ?? "") : "";
        string subcategory = TryGetString(root, "subcategory", out var sub) ? (sub ?? "").Trim() : "";
        object? look = null;
        if (root.TryGetProperty("look", out var lookEl) && lookEl.ValueKind == JsonValueKind.Object)
            look = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(lookEl.GetRawText());

        Task.Run(() =>
        {
            try
            {
                EspCatalog catalog;
                lock (_espGate)
                {
                    catalog = _espCatalog ?? EspCatalogBuilder.LoadOrBuild();
                    _espCatalog = catalog;
                }

                Regex? rx = null;
                if (!string.IsNullOrWhiteSpace(nameHint))
                {
                    try { rx = new Regex(nameHint, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
                    catch { rx = null; }
                }

                var catSet = new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase);
                var matches = catalog.Entries
                    .Where(e => catSet.Count == 0 || catSet.Contains(e.Category))
                    .Where(e => string.IsNullOrEmpty(subcategory) || string.Equals(EspSubsections.Classify(e).Id, subcategory, StringComparison.OrdinalIgnoreCase))
                    .Where(e => rx == null || rx.IsMatch(e.Name ?? "") || rx.IsMatch(e.EditorId ?? ""))
                    .Select(e => new { id = e.Id, category = e.Category })
                    .Take(50000)
                    .ToList();

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_MATCH_IDS",
                    ok = true,
                    entryIds = matches.Select(m => m.id).ToList(),
                    matches,
                    look
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_MATCH_IDS",
                    ok = false,
                    error = ex.Message,
                    entryIds = Array.Empty<string>(),
                    matches = Array.Empty<object>()
                }));
            }
        });
    }

    private static IEnumerable<EspEntry> FilterEntries(
        EspCatalog catalog,
        string category,
        string search,
        HashSet<string>? idFilter = null)
    {
        string q = (search ?? "").Trim();
        string nq = EspSearch.Normalize(q);
        string[] words = EspSearch.Words(q);
        bool hasQ = q.Length > 0;
        string componentFilter = "";
        string cat = category ?? "";
        if (cat.StartsWith("component:", StringComparison.OrdinalIgnoreCase))
        {
            componentFilter = cat.Substring("component:".Length);
            cat = "";
        }

        foreach (var e in catalog.Entries)
        {
            if (idFilter != null && !idFilter.Contains(e.Id))
                continue;

            if (!string.IsNullOrEmpty(componentFilter))
            {
                if (!e.Components.Any(c => string.Equals(c, componentFilter, StringComparison.OrdinalIgnoreCase)))
                    continue;
            }
            else if (!string.IsNullOrEmpty(cat) &&
                     !string.Equals(e.Category, cat, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (hasQ)
            {
                bool hit =
                    EspSearch.Matches(e.Name, q, nq) ||
                    EspSearch.Matches(e.EditorId, q, nq) ||
                    e.Components.Any(c => EspSearch.Matches(c, q, nq)) ||
                    EspSearch.MatchesWords(words, e.Name, e.EditorId) ||
                    e.Components.Any(c => EspSearch.MatchesWords(words, c));
                if (!hit) continue;
            }

            yield return e;
        }
    }

    private void SendEspStatus(string text)
    {
        SendMessageToWeb(JsonSerializer.Serialize(new { type = "ESP_STATUS", text }));
    }

    private void HandleEspPreviewMesh(JsonElement root)
    {
        if (!TryGetString(root, "mesh", out var mesh, required: true) || string.IsNullOrWhiteSpace(mesh))
            return;
        int requestId = 0;
        if (root.TryGetProperty("requestId", out var rid) && rid.TryGetInt32(out var idVal))
            requestId = idVal;
        TryGetString(root, "entryId", out var entryId, required: false);
        EspLook look = new();
        if (root.TryGetProperty("look", out var lookEl) && lookEl.ValueKind == JsonValueKind.Object)
        {
            try
            {
                look = JsonSerializer.Deserialize<EspLook>(lookEl.GetRawText(), EspWebJson) ?? new EspLook();
            }
            catch { look = new EspLook(); }
        }

        bool isEntryPreview = !string.IsNullOrWhiteSpace(entryId);
        if (isEntryPreview && requestId > 0)
            System.Threading.Interlocked.Exchange(ref _latestEspEntryPreviewRequestId, requestId);

        Task.Run(() =>
        {
            try
            {
                if (isEntryPreview && requestId > 0 &&
                    System.Threading.Volatile.Read(ref _latestEspEntryPreviewRequestId) != requestId)
                    return;

                if (!EspMeshResolver.TryReadMesh(mesh!, out var bytes, out var source))
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ESP_PREVIEW_MESH_RESULT",
                        ok = false,
                        requestId,
                        error = "Mesh not found: " + mesh
                    }));
                    return;
                }

                if (isEntryPreview && requestId > 0 &&
                    System.Threading.Volatile.Read(ref _latestEspEntryPreviewRequestId) != requestId)
                    return;

                GetOrLoadEspCatalog(out var byId);

                string? skeleton = null;
                var siblings = new List<string>();
                if (isEntryPreview && byId.TryGetValue(entryId!, out var entry))
                {
                    skeleton = entry.SkeletonMesh;
                    foreach (var p in entry.Parts)
                    {
                        string n = EspMeshResolver.NormalizeMesh(p.Mesh);
                        if (!string.IsNullOrWhiteSpace(n)) siblings.Add(n);
                    }
                }

                bool MeshLoad(string path, out byte[] b) => EspMeshResolver.TryReadMesh(path, out b, out _);
                EspAttachFrame.TryResolve(mesh!, bytes, skeleton, siblings, MeshLoad, out var frame, out _);

                float? assembledTop = null;
                float? assembledMin = null;
                float? anchorX = null;
                float? anchorY = null;
                var previewShapes = new List<object>();
                int shapeBudget = 48;
                float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
                float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
                int vertexCount = 0, triangleCount = 0;

                void AddPosed(string path, byte[] nif, in EspAttachFrame.Xform xf, string src)
                {
                    var parsed = NifMeshReader.Read(nif, src, null);
                    if (!parsed.Ok) return;
                    foreach (var s in parsed.Shapes)
                    {
                        if (previewShapes.Count >= shapeBudget) break;
                        float[] pos = (float[])s.Positions.Clone();
                        float[]? nrm = s.Normals is { Length: > 0 } ? (float[])s.Normals.Clone() : null;
                        for (int i = 0; i + 2 < pos.Length; i += 3)
                        {
                            EspAttachFrame.TransformPoint(xf, pos[i], pos[i + 1], pos[i + 2],
                                out pos[i], out pos[i + 1], out pos[i + 2]);
                            minX = Math.Min(minX, pos[i]); maxX = Math.Max(maxX, pos[i]);
                            minY = Math.Min(minY, pos[i + 1]); maxY = Math.Max(maxY, pos[i + 1]);
                            minZ = Math.Min(minZ, pos[i + 2]); maxZ = Math.Max(maxZ, pos[i + 2]);
                            if (nrm != null && i + 2 < nrm.Length)
                            {
                                float nx = xf.R0 * nrm[i] + xf.R1 * nrm[i + 1] + xf.R2 * nrm[i + 2];
                                float ny = xf.R3 * nrm[i] + xf.R4 * nrm[i + 1] + xf.R5 * nrm[i + 2];
                                float nz = xf.R6 * nrm[i] + xf.R7 * nrm[i + 1] + xf.R8 * nrm[i + 2];
                                nrm[i] = nx; nrm[i + 1] = ny; nrm[i + 2] = nz;
                            }
                        }
                        previewShapes.Add(new
                        {
                            name = s.Name,
                            material = s.Material,
                            positions = Convert.ToBase64String(FloatBytes(pos)),
                            normals = nrm == null ? null : Convert.ToBase64String(FloatBytes(nrm)),
                            uvs = s.Uvs == null ? null : Convert.ToBase64String(FloatBytes(s.Uvs)),
                            indices = Convert.ToBase64String(UIntBytes(s.Indices))
                        });
                    }
                    vertexCount += parsed.VertexCount;
                    triangleCount += parsed.TriangleCount;

                    if (EspNifWriter.TryMeasureMeshBounds(nif, out float cx, out float cy, out float bminZ, out float bmaxZ, out float extent))
                    {
                        float localTop = bmaxZ;
                        if (EspNifWriter.TryMeasureSkinnedArrowAnchor(nif, out float lx, out float ly, out _, out float posed))
                        {
                            cx = lx; cy = ly;
                            localTop = Math.Max(localTop, posed);
                        }
                        float half = Math.Max(extent * 0.5f, 1f);
                        float cornerTop = EspAttachFrame.MaxCornerZ(xf,
                            cx - half, cy - half, bminZ, cx + half, cy + half, localTop);
                        float cornerMin = EspAttachFrame.MinCornerZ(xf,
                            cx - half, cy - half, bminZ, cx + half, cy + half, localTop);
                        float meshH = Math.Max(Math.Abs(localTop - bminZ), 1f);
                        float az = Math.Max(cornerTop, xf.Tz + meshH);
                        float azMin = Math.Min(cornerMin, xf.Tz);
                        if (assembledTop == null || az > assembledTop) assembledTop = az;
                        if (assembledMin == null || azMin < assembledMin) assembledMin = azMin;
                        if (EspCatalogBuilder.IsActorMarkerHostMesh(path) || anchorX == null)
                        {
                            anchorX = xf.Tx;
                            anchorY = xf.Ty;
                        }
                    }
                }

                AddPosed(mesh!, bytes, frame, source);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    EspMeshResolver.NormalizeMesh(mesh!)
                };
                foreach (var sib in siblings)
                {
                    string n = EspMeshResolver.NormalizeMesh(sib);
                    if (!seen.Add(n)) continue;
                    if (!EspMeshResolver.TryReadMesh(n, out var sibBytes, out var sibSrc)) continue;
                    if (!EspAttachFrame.TryResolve(n, sibBytes, skeleton, siblings, MeshLoad, out var sibFrame, out _))
                        continue;
                    AddPosed(n, sibBytes, sibFrame, sibSrc);
                }

                if (minX > maxX)
                {
                    minX = minY = minZ = 0;
                    maxX = maxY = maxZ = 1;
                }

                // Zero-offset base placements per kind so the viewer can switch markers,
                // apply gap/offset/rotation, and stay in sync with the build without a reload.
                var markers = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                if (EspCatalogBuilder.IsActorMarkerHostMesh(mesh))
                {
                    // Preview placements measure from letter bottom (face/center off).
                    // letterCenter is a second placement used when Center on Item is pressed.
                    var baseLook = new EspLook
                    {
                        Mode = look.Mode,
                        Marker = look.Marker,
                        MarkerHeight = look.MarkerHeight,
                        MarkerGap = EspMarkerFactory.DefaultMarkerGap,
                        MarkerText = look.MarkerText,
                        MarkerSpin = look.MarkerSpin,
                        MarkerFaceCamera = false,
                        MarkerCenter = false,
                        MarkerFont = look.MarkerFont,
                        MarkerOffsetX = 0f,
                        MarkerOffsetY = 0f,
                        MarkerOffsetZ = 0f,
                        MarkerRotPitch = 0f,
                        MarkerRotRoll = 0f,
                        MarkerRotYaw = 0f,
                        R = look.R, G = look.G, B = look.B,
                        Alpha = look.Alpha, Strength = look.Strength,
                        ThroughWalls = look.ThroughWalls
                    };
                    foreach (string kind in new[] { "beam", "arrow", "icon", "letter" })
                    {
                        if (!EspNifWriter.TryComputeMarkerPlacement(
                                bytes, kind, baseLook, frame,
                                assembledTop, assembledMin, anchorX, anchorY,
                                out _, out _, out _, out _,
                                out float actorTx, out float actorTy, out float actorTz,
                                out float actorTopZ))
                            continue;
                        markers[kind] = new
                        {
                            kind,
                            tx = actorTx,
                            ty = actorTy,
                            tz = actorTz,
                            topZ = actorTopZ,
                            gap = EspMarkerFactory.DefaultMarkerGap
                        };
                    }
                    var centerLook = new EspLook
                    {
                        Mode = look.Mode,
                        Marker = "letter",
                        MarkerHeight = look.MarkerHeight,
                        MarkerGap = EspMarkerFactory.DefaultMarkerGap,
                        MarkerText = look.MarkerText,
                        MarkerSpin = look.MarkerSpin,
                        MarkerFaceCamera = false,
                        MarkerCenter = true,
                        MarkerFont = look.MarkerFont,
                        MarkerOffsetX = 0f,
                        MarkerOffsetY = 0f,
                        MarkerOffsetZ = 0f,
                        MarkerRotPitch = 0f,
                        MarkerRotRoll = 0f,
                        MarkerRotYaw = 0f,
                        R = look.R, G = look.G, B = look.B,
                        Alpha = look.Alpha, Strength = look.Strength,
                        ThroughWalls = look.ThroughWalls
                    };
                    if (EspNifWriter.TryComputeMarkerPlacement(
                            bytes, "letter", centerLook, frame,
                            assembledTop, assembledMin, anchorX, anchorY,
                            out _, out _, out _, out _,
                            out float cTx, out float cTy, out float cTz,
                            out float cTopZ))
                    {
                        markers["letterCenter"] = new
                        {
                            kind = "letter",
                            tx = cTx,
                            ty = cTy,
                            tz = cTz,
                            topZ = cTopZ,
                            gap = EspMarkerFactory.DefaultMarkerGap
                        };
                    }
                }

                var importedMesh = EspImportedMarkers.Load(look.MarkerSource)?.ForMesh(mesh!);
                if (importedMesh is { Groups.Count: > 0 })
                    markers[EspModReader.Original] = ImportedMarkerPreview(importedMesh, frame);

                // Keep a single "marker" for the current kind so older preview clients still work.
                string markerKind = (look.Marker ?? "none").Trim().ToLowerInvariant();
                object? markerBlock = markers.TryGetValue(markerKind, out var curMarker) ? curMarker : null;

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_PREVIEW_MESH_RESULT",
                    ok = previewShapes.Count > 0,
                    requestId,
                    error = previewShapes.Count == 0 ? "No preview geometry" : null,
                    mesh = previewShapes.Count > 0 ? new
                    {
                        vertexCount,
                        triangleCount,
                        bounds = new
                        {
                            min = new[] { minX, minY, minZ },
                            max = new[] { maxX, maxY, maxZ }
                        },
                        shapes = previewShapes,
                        marker = markerBlock,
                        markers,
                        glow = importedMesh is { Glow.Count: > 0 } ? ImportedGlowPreview(importedMesh, frame) : null
                    } : null
                }));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_PREVIEW_MESH_RESULT",
                    ok = false,
                    requestId,
                    error = ex.Message
                }));
            }
        });
    }

    /// <summary>Marker shapes from another mod, measured from their shared pivot in actor space.</summary>
    internal static object ImportedMarkerPreview(EspImportedMesh mesh, in EspAttachFrame.Xform frame)
    {
        var untouched = new EspLook { MarkerHeight = 1f };
        var origin = EspModReader.PoseGroup(mesh, 0, untouched, frame);
        var all = mesh.Groups.SelectMany(g => g.Shapes).ToList();
        var main = all.FirstOrDefault(s => s.ShaderType == "BSEffectShaderProperty") ?? all[0];
        var shapes = new List<object>();
        for (int g = 0; g < mesh.Groups.Count; g++)
        {
            var group = mesh.Groups[g];
            var pose = EspModReader.PoseGroup(mesh, g, untouched, frame);
            foreach (var shape in group.Shapes)
            {
                if (!EspNifWriter.TryReadImportedTriangles(shape, out var pos, out var indices)) continue;
                var place = EspAttachFrame.Mul(pose, EspModReader.FromPose(shape.Pose));
                for (int i = 0; i + 2 < pos.Length; i += 3)
                {
                    EspAttachFrame.TransformPoint(place, pos[i], pos[i + 1], pos[i + 2], out float x, out float y, out float z);
                    pos[i] = x - origin.Tx;
                    pos[i + 1] = y - origin.Ty;
                    pos[i + 2] = z - origin.Tz;
                }
                shapes.Add(new
                {
                    positions = Convert.ToBase64String(FloatBytes(pos)),
                    indices = Convert.ToBase64String(UIntBytes(indices)),
                    color = new[] { shape.R, shape.G, shape.B },
                    pivot = new[] { pose.Tx - origin.Tx, pose.Ty - origin.Ty, pose.Tz - origin.Tz },
                    axis = new[] { pose.R2, pose.R5, pose.R8 },
                    spin = EspModReader.ShouldSpin(mesh, g, untouched),
                    spinSeconds = group.SpinSeconds
                });
            }
        }
        return new
        {
            kind = EspModReader.Original,
            tx = origin.Tx,
            ty = origin.Ty,
            tz = origin.Tz,
            gap = EspMarkerFactory.DefaultMarkerGap,
            color = new[] { main.R, main.G, main.B },
            shapes
        };
    }

    /// <summary>The glow another mod laid over the item, in actor space.</summary>
    internal static object ImportedGlowPreview(EspImportedMesh mesh, in EspAttachFrame.Xform frame)
    {
        var shapes = new List<object>();
        foreach (var shape in mesh.Glow)
        {
            if (!EspNifWriter.TryReadImportedTriangles(shape, out var pos, out var indices)) continue;
            var place = EspAttachFrame.Mul(frame, EspModReader.FromPose(shape.Pose));
            for (int i = 0; i + 2 < pos.Length; i += 3)
                EspAttachFrame.TransformPoint(place, pos[i], pos[i + 1], pos[i + 2], out pos[i], out pos[i + 1], out pos[i + 2]);
            shapes.Add(new
            {
                positions = Convert.ToBase64String(FloatBytes(pos)),
                indices = Convert.ToBase64String(UIntBytes(indices))
            });
        }
        return new { falloff = mesh.GlowFalloff, shapes };
    }

    private static byte[] FloatBytes(float[]? values)
    {
        if (values == null || values.Length == 0) return Array.Empty<byte>();
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static byte[] UIntBytes(uint[]? values)
    {
        if (values == null || values.Length == 0) return Array.Empty<byte>();
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private void HandleEspBuild(JsonElement root)
    {
        // Copy request JSON before Task.Run — the caller's JsonDocument is disposed
        // when OnWebMessageReceived returns.
        string requestJson;
        if (root.TryGetProperty("request", out var reqEl) && reqEl.ValueKind == JsonValueKind.Object)
            requestJson = reqEl.GetRawText();
        else
            requestJson = root.GetRawText();

        var request = JsonSerializer.Deserialize<EspBuildRequest>(requestJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new EspBuildRequest();

        Task.Run(() =>
        {
            try
            {
                EspCatalog catalog;
                lock (_espGate)
                {
                    catalog = _espCatalog ?? EspCatalogBuilder.LoadOrBuild();
                    _espCatalog = catalog;
                }

                SendEspStatus("Building ESP mod...");
                var result = EspBuilder.Build(catalog, request, msg => SendEspStatus(msg));
                if (!result.Ok)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ESP_BUILD_RESULT",
                        ok = false,
                        error = result.Error,
                        missingMeshes = result.MissingMeshes,
                        warnings = result.Warnings
                    }));
                    SendStatusMessage("error", result.Error ?? "ESP build failed.", "esp_build_failed");
                    return;
                }

                string fileName = Path.GetFileName(result.Ba2Path ?? result.ModKey ?? "ESP.ba2");
                string bundleKey = result.ModKey ?? ("Bundles/" + fileName);
                if (!bundleKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
                    bundleKey = "Bundles/" + fileName;

                string typedName = (request.Name ?? "").Trim();
                string displayName = typedName.Length == 0
                    ? Path.GetFileNameWithoutExtension(fileName)
                    : typedName.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase)
                        ? typedName
                        : "ESP_" + typedName;

                void FinishOnUi()
                {
                    RegisterEspAsStorageCreation(bundleKey, fileName, displayName);
                    // Same path as Create Bundle: profile + preset, left Storage Only.
                    AddNewBundleToActiveProfileAndPreset(new List<string> { fileName });
                    EnsureEspCreationsVisible();
                    SendDataToWeb(deferHeavyWork: true);
                }
                if (InvokeRequired) Invoke(FinishOnUi);
                else FinishOnUi();

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_BUILD_RESULT",
                    ok = true,
                    ba2Path = result.Ba2Path,
                    modKey = bundleKey,
                    meshCount = result.MeshCount,
                    materialCount = result.MaterialCount,
                    missingMeshes = result.MissingMeshes,
                    warnings = result.Warnings
                }));

                SendStatusMessage("success",
                    $"{displayName} is ready in BA2 Studio. Enable it to add it to your mod list.",
                    "esp_build_in_ba2_studio",
                    new object[] { displayName });
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_BUILD_RESULT",
                    ok = false,
                    error = ex.Message
                }));
                SendStatusMessage("error", "ESP build failed: " + ex.Message, "esp_build_failed");
            }
        });
    }

    private void RegisterEspAsStorageCreation(string bundleKey, string fileName, string displayName)
    {
        var meta = _modManager.LoadMetadataPublic();
        if (meta == null) return;

        // Prefer Bundles/ key; drop any legacy Data-root ESP key for the same file.
        if (meta.ContainsKey(fileName))
            meta.Remove(fileName);

        string filesEntry = bundleKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)
            ? bundleKey
            : "Bundles/" + fileName;

        if (!meta.TryGetValue(bundleKey, out var entry) || entry == null)
        {
            meta[bundleKey] = new ModManager.ModMetadata
            {
                Name = string.IsNullOrWhiteSpace(displayName)
                    ? Path.GetFileNameWithoutExtension(fileName)
                    : displayName.Trim(),
                Details = "",
                Files = new List<string> { filesEntry },
                IsEnabled = false,
                IsBundle = true
            };
        }
        else
        {
            // Keep IsEnabled: Add to list may have turned this creation on.
            entry.IsBundle = true;
            if (!string.IsNullOrWhiteSpace(displayName))
                entry.Name = displayName.Trim();
            if (entry.Files == null || entry.Files.Count == 0)
                entry.Files = new List<string> { filesEntry };
        }

        _modManager.SaveMetadataPublic(meta);
    }

    private void MoveEspModToEnd(string modKey)
    {
        var meta = _modManager.LoadMetadataPublic();
        if (meta == null || !meta.ContainsKey(modKey)) return;
        int max = meta.Values.Where(m => m != null).Select(m => m!.LoadOrder).DefaultIfEmpty(0).Max();
        meta[modKey].LoadOrder = max + 1;
        _modManager.SaveMetadataPublic(meta);
    }

    private string? _lastEspSweepStamp;

    private string ComputeEspSweepStamp()
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append(activeProfile).Append('|').Append(activeModPreset)
          .Append('|').Append(AppPaths.IsXbox).Append('|').Append(AppPaths.IsPts);

        string legacyOut = Path.Combine(AppPaths.SettingsFolder, "esp", "output");
        AppendDirStamp(sb, legacyOut);
        foreach (var dir in AppPaths.CreationBundleDirectories())
            AppendDirStamp(sb, dir);
        return sb.ToString();

        static void AppendDirStamp(System.Text.StringBuilder b, string? dir)
        {
            b.Append('|');
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                b.Append('0');
                return;
            }
            try { b.Append(Directory.GetLastWriteTimeUtc(dir).Ticks); }
            catch { b.Append('1'); }
        }
    }

    /// <summary>
    /// Move leftover Settings/esp/output archives into Bundles, register them as
    /// storage-only creations, and attach them to the active profile/preset the
    /// same way Create Bundle does so BA2 Studio Creations can show them.
    /// </summary>
    private void EnsureEspCreationsVisible(bool force = true)
    {
        if (_modManager == null) return;
        try
        {
            string stamp = ComputeEspSweepStamp();
            if (!force && string.Equals(_lastEspSweepStamp, stamp, StringComparison.Ordinal))
                return;

            var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string legacyOut = Path.Combine(AppPaths.SettingsFolder, "esp", "output");
            if (Directory.Exists(legacyOut))
            {
                Directory.CreateDirectory(AppPaths.LiveBundlesPath);
                foreach (var src in Directory.GetFiles(legacyOut, "ESP_*.ba2"))
                {
                    string name = Path.GetFileName(src);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    string dest = Path.Combine(AppPaths.LiveBundlesPath, name);
                    try
                    {
                        if (!File.Exists(dest))
                            File.Copy(src, dest, overwrite: false);
                        fileNames.Add(name);
                    }
                    catch (Exception ex)
                    {
                        LogError($"[ESP] Could not move leftover '{name}' into Bundles: {ex.Message}");
                    }
                }
            }

            foreach (var dir in AppPaths.CreationBundleDirectories())
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, "ESP_*.ba2"))
                {
                    string name = Path.GetFileName(path);
                    if (!string.IsNullOrWhiteSpace(name))
                        fileNames.Add(name);
                }
            }

            if (fileNames.Count == 0)
            {
                _lastEspSweepStamp = stamp;
                return;
            }

            var meta = _modManager.LoadMetadataPublic() ??
                       new Dictionary<string, ModManager.ModMetadata>(StringComparer.OrdinalIgnoreCase);
            var otherBranchMeta = _modManager.LoadOtherSteamBranchMetadata();
            bool metaDirty = false;
            var visibleNames = new List<string>();

            foreach (var name in fileNames)
            {
                string bundleKey = "Bundles/" + name;
                bool hasEntry = meta.TryGetValue(bundleKey, out var current) && current != null;
                if (!hasEntry)
                {
                    if (ModManager.MetadataReferencesCreationFile(meta, bundleKey))
                    {
                        visibleNames.Add(name);
                        continue;
                    }
                    if (ModManager.MetadataReferencesCreationFile(otherBranchMeta, bundleKey))
                        continue;
                }
                visibleNames.Add(name);

                if (meta.TryGetValue(bundleKey, out var existing) && existing != null)
                {
                    bool entryChanged = false;
                    if (!existing.IsBundle)
                    {
                        existing.IsBundle = true;
                        entryChanged = true;
                    }
                    if (existing.Files == null || existing.Files.Count == 0)
                    {
                        existing.Files = new List<string> { bundleKey };
                        entryChanged = true;
                    }
                    if (entryChanged) metaDirty = true;
                    continue;
                }

                meta[bundleKey] = new ModManager.ModMetadata
                {
                    Name = Path.GetFileNameWithoutExtension(name),
                    Files = new List<string> { bundleKey },
                    IsEnabled = false,
                    IsBundle = true
                };
                metaDirty = true;
            }

            if (metaDirty)
                _modManager.SaveMetadataPublic(meta);

            if (visibleNames.Count > 0)
                AddNewBundleToActiveProfileAndPreset(visibleNames);

            _lastEspSweepStamp = ComputeEspSweepStamp();
        }
        catch (Exception ex)
        {
            LogError($"[ESP] EnsureEspCreationsVisible failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Keep ESP creations visible in BA2 Studio Creations (profile + preset, Storage Only).
    /// </summary>
    private void TrySweepOrphanEspModsIntoActivePreset()
    {
        EnsureEspCreationsVisible(force: false);
    }

    private void HandleEspListInstalled()
    {
        try
        {
            var meta = _modManager.LoadMetadataPublic();
            var list = meta
                .Where(kvp => Path.GetFileName(kvp.Key).StartsWith("ESP_", StringComparison.OrdinalIgnoreCase))
                .Select(kvp => new
                {
                    key = kvp.Key,
                    name = kvp.Value?.Name ?? Path.GetFileNameWithoutExtension(kvp.Key),
                    enabled = kvp.Value?.IsEnabled ?? false
                })
                .OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            SendMessageToWeb(JsonSerializer.Serialize(new { type = "ESP_INSTALLED", mods = list }));
        }
        catch (Exception ex)
        {
            SendMessageToWeb(JsonSerializer.Serialize(new { type = "ESP_INSTALLED", mods = Array.Empty<object>(), error = ex.Message }));
        }
    }

    private void HandleEspUninstall(JsonElement root)
    {
        if (!TryGetArray(root, "names", out var namesArr))
        {
            SendStatusMessage("error", "No ESP mods selected to uninstall.", "esp_uninstall_none");
            return;
        }
        var names = new List<string>();
        foreach (var n in namesArr.EnumerateArray())
        {
            if (n.ValueKind == JsonValueKind.String)
            {
                string? s = n.GetString();
                if (!string.IsNullOrWhiteSpace(s)) names.Add(s);
            }
        }
        foreach (var name in names)
            _modManager.DeleteMod(name);
        SendDataToWeb();
        HandleEspListInstalled();
        SendStatusMessage("success", $"Removed {names.Count} ESP mod(s).", "esp_uninstall_ok");
    }

    private void HandleEspImportBa2(JsonElement root)
    {
        if (!TryGetString(root, "path", out var path, required: true) || string.IsNullOrWhiteSpace(path))
            return;
        SyncAppPaths();
        string resolvedPath = path!;
        if (!File.Exists(resolvedPath) && _modManager != null)
        {
            try { resolvedPath = _modManager.ResolveArchiveOnDisk(resolvedPath); }
            catch { /* fall through so ImportBa2Selection reports a clean error */ }
        }
        Task.Run(() =>
        {
            try
            {
                EspCatalog catalog;
                lock (_espGate)
                {
                    catalog = _espCatalog ?? EspCatalogBuilder.LoadOrBuild();
                    _espCatalog = catalog;
                }
                var result = EspBuilder.ImportBa2Selection(resolvedPath, catalog);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_IMPORT_RESULT",
                    ok = result.Ok,
                    error = result.Error,
                    archiveKind = result.ArchiveKind,
                    matchedEntryIds = result.Warnings,
                    unmatchedMeshes = result.MissingMeshes,
                    detectedColor = result.DetectedColor,
                    picks = result.Picks
                }, EspWebJson));
            }
            catch (Exception ex)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_IMPORT_RESULT",
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleEspPickImportBa2()
    {
        SyncAppPaths();
        using var dlg = new OpenFileDialog
        {
            Filter = "BA2 archives (*.ba2)|*.ba2|All files (*.*)|*.*",
            Title = "Import ESP BA2"
        };
        if (Directory.Exists(AppPaths.DataPath))
            dlg.InitialDirectory = AppPaths.DataPath;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        HandleEspImportBa2(JsonDocument.Parse(JsonSerializer.Serialize(new { path = dlg.FileName })).RootElement);
    }

    private void HandleEspSaveProject(JsonElement root)
    {
        try
        {
            var project = JsonSerializer.Deserialize<EspProject>(root.TryGetProperty("project", out var p)
                ? p.GetRawText()
                : root.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (project == null || string.IsNullOrWhiteSpace(project.Name))
            {
                SendStatusMessage("error", "Project name required.", "esp_project_name");
                return;
            }
            EspBuilder.SaveProject(project);
            HandleEspListProjects();
            SendStatusMessage("success", "ESP project saved.", "esp_project_saved");
        }
        catch (Exception ex)
        {
            SendStatusMessage("error", "Save failed: " + ex.Message, "esp_project_save_failed");
        }
    }

    private static readonly JsonSerializerOptions EspWebJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private void HandleEspLoadProject(JsonElement root)
    {
        if (!TryGetString(root, "name", out var name, required: true)) return;
        var project = EspBuilder.LoadProject(name!);
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "ESP_PROJECT",
            ok = project != null,
            project
        }, EspWebJson));
    }

    private void HandleEspListProjects()
    {
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "ESP_PROJECTS",
            projects = EspBuilder.ListProjects()
        }, EspWebJson));
    }
}
