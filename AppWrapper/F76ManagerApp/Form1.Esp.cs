using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;

namespace F76ManagerApp;

public partial class Form1
{
    private EspCatalog? _espCatalog;
    private readonly object _espGate = new();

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
            case "ESP_IMPORT_SHADER_BA2":
                HandleEspImportShaderBa2(root);
                break;
            case "ESP_STEALTH_GET":
                HandleEspStealthGet(root);
                break;
            case "ESP_STEALTH_LIST":
                SendEspStealthList();
                break;
            case "ESP_STEALTH_DELETE":
                HandleEspStealthDelete(root);
                break;
            case "ESP_STEALTH_PICK_SOURCE":
                HandleEspStealthPickSource(root);
                break;
            case "ESP_STEALTH_APPLY":
                HandleEspStealthApply(root);
                break;
            case "ESP_STEALTH_RESTORE":
                HandleEspStealthRestore();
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
                lock (_espGate) _espCatalog = catalog;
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
                EspCatalog catalog;
                lock (_espGate)
                {
                    catalog = _espCatalog ?? EspCatalogBuilder.LoadOrBuild(msg => SendEspStatus(msg));
                    _espCatalog = catalog;
                }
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
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "ESP_CATALOG",
            ok = true,
            categories = catalog.Categories.Select(c => new
            {
                id = c.Id,
                label = c.Label,
                count = c.Count
            }),
            entryCount = catalog.Entries.Count
        }));
    }

    private void HandleEspQuery(JsonElement root)
    {
        int token = root.TryGetProperty("token", out var tok) && tok.TryGetInt32(out var tv) ? tv : 0;
        string category = TryGetString(root, "category", out var cat) ? (cat ?? "") : "";
        string search = TryGetString(root, "search", out var q) ? (q ?? "") : "";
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

                var filtered = FilterEntries(catalog, category, search, idFilter).ToList();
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
                EspCatalog catalog;
                lock (_espGate)
                {
                    catalog = _espCatalog ?? EspCatalogBuilder.LoadOrBuild();
                    _espCatalog = catalog;
                }

                var entry = catalog.Entries.FirstOrDefault(e =>
                    string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
                if (entry == null)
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
                    .Select(sid => catalog.Entries.FirstOrDefault(e =>
                        string.Equals(e.Id, sid, StringComparison.OrdinalIgnoreCase))?.Name ?? sid)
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
                        tags = entry.Tags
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
                    e.Components.Any(c => EspSearch.Matches(c, q, nq));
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

        Task.Run(() =>
        {
            try
            {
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

                EspCatalog? catalog;
                lock (_espGate) catalog = _espCatalog;
                catalog ??= EspCatalogBuilder.LoadOrBuild();

                string? skeleton = null;
                var siblings = new List<string>();
                if (!string.IsNullOrWhiteSpace(entryId) &&
                    catalog.Entries.FirstOrDefault(e =>
                        string.Equals(e.Id, entryId, StringComparison.OrdinalIgnoreCase)) is { } entry)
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
                        markers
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

                string displayName = string.IsNullOrWhiteSpace(request.Name)
                    ? Path.GetFileNameWithoutExtension(fileName)
                    : request.Name.Trim();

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

    private void RegisterEspAsStorageCreation(string bundleKey, string fileName, string displayName, string? details = null)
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
                Details = details ?? "",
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
            if (!string.IsNullOrWhiteSpace(details))
                entry.Details = details;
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

    /// <summary>
    /// Move leftover Settings/esp/output archives into Bundles, register them as
    /// storage-only creations, and attach them to the active profile/preset the
    /// same way Create Bundle does so BA2 Studio Creations can show them.
    /// </summary>
    private void EnsureEspCreationsVisible()
    {
        if (_modManager == null) return;
        try
        {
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

            if (fileNames.Count == 0) return;

            var meta = _modManager.LoadMetadataPublic() ??
                       new Dictionary<string, ModManager.ModMetadata>(StringComparer.OrdinalIgnoreCase);
            bool metaDirty = false;

            foreach (var name in fileNames)
            {
                string bundleKey = "Bundles/" + name;
                string? ba2Path = null;
                foreach (var dir in AppPaths.CreationBundleDirectories())
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    string candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate)) { ba2Path = candidate; break; }
                }

                bool stealth = !string.IsNullOrEmpty(ba2Path) &&
                               StealthShaderPatcher.TryValidateModArchive(ba2Path!, out _, out _);

                if (meta.TryGetValue(bundleKey, out var existing) && existing != null)
                {
                    // Keep the user's display name; only ensure the stealth tag when needed.
                    existing.IsBundle = true;
                    if (stealth && !ModManager.HasStealthShaderTag(existing))
                    {
                        existing.Details = string.IsNullOrWhiteSpace(existing.Details)
                            ? StealthShaderPatcher.CreationMarker
                            : existing.Details.TrimEnd() + "\n" + StealthShaderPatcher.CreationMarker;
                    }
                    if (existing.Files == null || existing.Files.Count == 0)
                        existing.Files = new List<string> { bundleKey };
                    metaDirty = true;
                    continue;
                }

                meta[bundleKey] = new ModManager.ModMetadata
                {
                    Name = Path.GetFileNameWithoutExtension(name),
                    Details = stealth ? StealthShaderPatcher.CreationMarker : "",
                    Files = new List<string> { bundleKey },
                    IsEnabled = false,
                    IsBundle = true
                };
                metaDirty = true;
            }

            if (metaDirty)
                _modManager.SaveMetadataPublic(meta);

            AddNewBundleToActiveProfileAndPreset(fileNames.ToList());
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
        EnsureEspCreationsVisible();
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
                var result = EspBuilder.ImportBa2Selection(path!, catalog);
                if (result.Ok && result.ArchiveKind == EspBuilder.ImportKindStealthShader)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ESP_SHADER_IMPORT_CONFIRM",
                        path,
                        fileName = EspBuilder.StealthShaderArchiveName,
                        editingVanilla = true
                    }));
                    return;
                }
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_IMPORT_RESULT",
                    ok = result.Ok,
                    error = result.Error,
                    archiveKind = result.ArchiveKind,
                    matchedEntryIds = result.Warnings,
                    unmatchedMeshes = result.MissingMeshes
                }));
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
        using var dlg = new OpenFileDialog
        {
            Filter = "BA2 archives (*.ba2)|*.ba2|All files (*.*)|*.*",
            Title = "Import ESP BA2"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        HandleEspImportBa2(JsonDocument.Parse(JsonSerializer.Serialize(new { path = dlg.FileName })).RootElement);
    }

    private void SendEspShaderImportResult(bool ok, string? error = null)
    {
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "ESP_SHADER_IMPORT_RESULT",
            ok,
            error,
            fileName = EspBuilder.StealthShaderArchiveName
        }));
    }

    private static bool IsSameFile(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True for SeventySix - Shaders.ba2 sitting in any game/Playtest Data folder,
    /// or matching the configured live/staging paths.
    /// </summary>
    private static bool IsGameInstalledShaderArchive(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return false; }

        if (!string.Equals(Path.GetFileName(full), EspBuilder.StealthShaderArchiveName, StringComparison.OrdinalIgnoreCase))
            return false;

        var liveCandidates = new[]
        {
            string.IsNullOrEmpty(AppPaths.DataPath) ? "" : Path.Combine(AppPaths.DataPath, EspBuilder.StealthShaderArchiveName),
            Path.Combine(AppPaths.ManagedStagingDataPath, EspBuilder.StealthShaderArchiveName)
        };
        if (liveCandidates.Any(live => IsSameFile(full, live)))
            return true;

        string? parent = Path.GetDirectoryName(full);
        return !string.IsNullOrEmpty(parent) &&
               string.Equals(Path.GetFileName(parent), "Data", StringComparison.OrdinalIgnoreCase);
    }

    private void HandleEspImportShaderBa2(JsonElement root)
    {
        if (!TryGetString(root, "path", out var path, required: true) || string.IsNullOrWhiteSpace(path))
            return;
        string source = path!;
        if (!File.Exists(source))
        {
            SendEspShaderImportResult(false, "The selected shader BA2 no longer exists.");
            return;
        }

        string archiveName = EspBuilder.StealthShaderArchiveName;
        if (IsGameInstalledShaderArchive(source) || !StealthShaderPatcher.TryValidateModArchive(source, out _, out _))
        {
            SendEspShaderImportResult(false,
                "This is the game's shader archive, not an ESP mod. Use Actions, then Stealth Outline, and choose your Visible Stealth Field BA2.");
            return;
        }

        lock (_importDropLock)
        {
            if (_isImportRunning)
            {
                SendEspShaderImportResult(false, "Another import is still running. Try again when it finishes.");
                return;
            }
            _isImportRunning = true;
        }

        Task.Run(() =>
        {
            string? stagingDir = null;
            List<string>? imported = null;
            string? error = null;
            try
            {
                // ImportFiles keys the vanilla backup off the file name, so a renamed download must be staged under the game's name.
                string importPath = source;
                if (!string.Equals(Path.GetFileName(source), archiveName, StringComparison.OrdinalIgnoreCase))
                {
                    stagingDir = Path.Combine(Path.GetTempPath(), "F76M_Shader_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(stagingDir);
                    importPath = Path.Combine(stagingDir, archiveName);
                    File.Copy(source, importPath, true);
                }
                imported = _modManager.ImportFiles(new List<string> { importPath });
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                if (stagingDir != null)
                {
                    try { Directory.Delete(stagingDir, true); } catch { }
                }
            }

            this.Invoke(() =>
            {
                List<string> nextQueuedBatch = new();
                try
                {
                    bool installed = imported != null &&
                        imported.Any(k => string.Equals(k.Replace("\\", "/"), archiveName, StringComparison.OrdinalIgnoreCase));
                    if (installed)
                    {
                        if (activeProfile != "Default Profile")
                        {
                            var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
                            if (p != null && !p.ProfileMods.Contains(archiveName, StringComparer.OrdinalIgnoreCase))
                            {
                                p.ProfileMods.Add(archiveName);
                                SaveProfiles();
                            }
                        }
                        AddImportedKeysToActivePreset(imported!);
                        PlaceImportedModsWithSetting(imported!);
                        LogActivity($"[ESP] Installed stealth shader replacement from {source}.");
                    }
                    RefreshConflictCount(false, sendDataUpdate: false);
                    SendDataToWeb();
                    SendEspShaderImportResult(installed,
                        installed ? null : (error ?? "The shader BA2 could not be installed. Check the activity log for details."));
                }
                finally
                {
                    lock (_importDropLock)
                    {
                        _isImportRunning = false;
                        if (_queuedImportFiles.Count > 0)
                        {
                            nextQueuedBatch = NormalizeImportPaths(_queuedImportFiles);
                            _queuedImportFiles.Clear();
                        }
                    }
                }

                if (nextQueuedBatch.Count > 0)
                    HandleAddModFiles(nextQueuedBatch);
            });
        });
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

    private static StealthOutlineSettings LoadEspStealthSettings() => StealthOutlineStore.LoadGlobal();

    private static void SaveEspStealthSettings(StealthOutlineSettings settings) => StealthOutlineStore.SaveGlobal(settings);

    private static bool TryParseCssColor(string? css, out float r, out float g, out float b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(css)) return false;
        string s = css.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3)
            s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length != 6) return false;
        if (!int.TryParse(s[0..2], System.Globalization.NumberStyles.HexNumber, null, out int ri)) return false;
        if (!int.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out int gi)) return false;
        if (!int.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out int bi)) return false;
        r = ri / 255f;
        g = gi / 255f;
        b = bi / 255f;
        return true;
    }

    private void SendEspStealthState(StealthOutlineSettings? settings = null, string? error = null, bool? applied = null)
    {
        settings ??= LoadEspStealthSettings();
        bool sourceOk = !string.IsNullOrWhiteSpace(settings.SourcePath) && File.Exists(settings.SourcePath);
        bool backupExists = File.Exists(StealthShaderPatcher.VanillaBackupPath);
        bool liveIsModded = !string.IsNullOrEmpty(StealthShaderPatcher.LiveArchivePath) &&
                            !StealthShaderPatcher.IsVanillaBaseArchive(StealthShaderPatcher.LiveArchivePath!);
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "ESP_STEALTH_STATE",
            ok = error == null,
            error,
            applied,
            sourcePath = settings.SourcePath,
            sourceName = string.IsNullOrWhiteSpace(settings.SourcePath) ? null : Path.GetFileName(settings.SourcePath),
            sourceOk,
            exists = File.Exists(Path.Combine(AppPaths.LiveBundlesPath, EspBuilder.MakeEspFileName(settings.Name))),
            name = settings.Name,
            color = settings.Color,
            intensity = settings.Intensity,
            backupExists,
            liveIsModded,
            archiveName = StealthShaderPatcher.ArchiveName
        }, EspWebJson));
    }

    /// <summary>
    /// <c>{ name }</c> opens that saved outline with its own color; <c>{ isNew: true }</c> starts a
    /// fresh outline with the next free name; no arguments opens the last-used settings.
    /// </summary>
    private void HandleEspStealthGet(JsonElement root)
    {
        var global = LoadEspStealthSettings();
        if (root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(nameEl.GetString()))
        {
            string name = nameEl.GetString()!.Trim();
            string key = root.TryGetProperty("modKey", out var keyEl) && keyEl.ValueKind == JsonValueKind.String
                ? keyEl.GetString() ?? ""
                : EspBuilder.MakeEspFileName(name);
            SendEspStealthState(StealthOutlineStore.LoadForBundle(key, name));
            return;
        }

        if (root.TryGetProperty("isNew", out var newEl) && newEl.ValueKind == JsonValueKind.True)
        {
            var fresh = global.Clone();
            fresh.Name = NextStealthOutlineName();
            SendEspStealthState(fresh);
            return;
        }

        SendEspStealthState(global);
    }

    private static string NextStealthOutlineName()
    {
        for (int i = 1; i < 1000; i++)
        {
            string candidate = "StealthOutline" + i;
            if (!File.Exists(Path.Combine(AppPaths.LiveBundlesPath, EspBuilder.MakeEspFileName(candidate))) &&
                !File.Exists(StealthOutlineStore.PathForStem(StealthOutlineStore.StemForName(candidate))))
                return candidate;
        }
        return "StealthOutline";
    }

    /// <summary>Sends every built stealth outline creation with its own saved color.</summary>
    private void SendEspStealthList()
    {
        var items = new List<object>();
        try
        {
            var meta = _modManager.LoadMetadataPublic();
            if (meta != null)
            {
                foreach (var kv in meta)
                {
                    if (kv.Value == null || !_modManager.IsStealthShaderCreation(kv.Key, kv.Value)) continue;
                    string file = Path.GetFileName((kv.Key ?? "").Replace('\\', '/'));
                    if (!File.Exists(Path.Combine(AppPaths.LiveBundlesPath, file))) continue;
                    string display = string.IsNullOrWhiteSpace(kv.Value.Name)
                        ? StealthOutlineStore.StemForBundle(file)
                        : kv.Value.Name;
                    var st = StealthOutlineStore.LoadForBundle(file, display);
                    items.Add(new
                    {
                        modKey = kv.Key,
                        file,
                        name = display,
                        color = st.Color,
                        intensity = st.Intensity,
                        enabled = kv.Value.IsEnabled
                    });
                }
            }
        }
        catch (Exception ex)
        {
            LogActivity($"[ESP] Could not list stealth outlines: {ex.Message}");
        }

        SendMessageToWeb(JsonSerializer.Serialize(new { type = "ESP_STEALTH_LIST_RESULT", items }, EspWebJson));
    }

    private void HandleEspStealthDelete(JsonElement root)
    {
        string modKey = root.TryGetProperty("modKey", out var k) && k.ValueKind == JsonValueKind.String
            ? k.GetString() ?? ""
            : "";
        if (string.IsNullOrWhiteSpace(modKey))
        {
            SendEspStealthList();
            return;
        }

        try
        {
            // DeleteMod restores the vanilla shader archive when this outline is the enabled one.
            _modManager.DeleteMod(modKey);
            StealthOutlineStore.DeleteForBundle(modKey);
            LogActivity($"[ESP] Deleted stealth outline {modKey}.");
            SendDataToWeb(deferHeavyWork: true);
        }
        catch (Exception ex)
        {
            SendStatusMessage("error", $"Could not delete stealth outline: {ex.Message}", "esp_stealth_delete_failed");
        }
        SendEspStealthList();
    }

    /// <summary>Keeps whatever the dialog was editing (name/color/intensity) when the source changes.</summary>
    private static StealthOutlineSettings StealthSettingsFromDialog(JsonElement root, StealthOutlineSettings baseline)
    {
        var s = baseline.Clone();
        if (root.ValueKind != JsonValueKind.Object) return s;
        if (root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()))
            s.Name = n.GetString()!.Trim();
        if (root.TryGetProperty("color", out var c) && c.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(c.GetString()))
            s.Color = c.GetString()!;
        if (root.TryGetProperty("intensity", out var i) && i.TryGetSingle(out var iv))
            s.Intensity = Math.Clamp(iv, 0.25f, 8f);
        return s;
    }

    private void HandleEspStealthPickSource(JsonElement root)
    {
        var global = LoadEspStealthSettings();
        var editing = StealthSettingsFromDialog(root, global);

        // A path from Import .ba2 is saved directly; otherwise ask with a file dialog.
        string? givenPath = root.TryGetProperty("path", out var pathEl) && pathEl.ValueKind == JsonValueKind.String
            ? pathEl.GetString()
            : null;
        if (!string.IsNullOrWhiteSpace(givenPath))
        {
            if (IsGameInstalledShaderArchive(givenPath!) ||
                !StealthShaderPatcher.TryValidateModArchive(givenPath!, out _, out _))
            {
                SendEspStealthState(editing, "This BA2 does not contain a recognised stealth outline shader.");
                return;
            }
            global.SourcePath = givenPath;
            editing.SourcePath = givenPath;
            SaveEspStealthSettings(global);
            SendEspStealthState(editing);
            return;
        }

        PickStealthSourceWithDialog(editing);
    }

    private void PickStealthSourceWithDialog(StealthOutlineSettings settings)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "BA2 archives (*.ba2)|*.ba2|All files (*.*)|*.*",
            Title = "Select Visible Stealth Field BA2"
        };
        if (!string.IsNullOrWhiteSpace(settings.SourcePath))
        {
            try
            {
                dlg.InitialDirectory = Path.GetDirectoryName(settings.SourcePath);
                dlg.FileName = Path.GetFileName(settings.SourcePath);
            }
            catch { /* ignore */ }
        }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string path = dlg.FileName;
        var liveCandidates = new[]
        {
            string.IsNullOrEmpty(AppPaths.DataPath) ? "" : Path.Combine(AppPaths.DataPath, StealthShaderPatcher.ArchiveName),
            Path.Combine(AppPaths.ManagedStagingDataPath, StealthShaderPatcher.ArchiveName)
        };
        if (IsGameInstalledShaderArchive(path))
        {
            SendEspStealthState(settings, "Select the Visible Stealth Field BA2 you downloaded, not the game's installed archive.");
            return;
        }

        if (!StealthShaderPatcher.TryValidateModArchive(path, out _, out var error))
        {
            SendEspStealthState(settings, error ?? "This BA2 does not contain a recognised stealth outline shader.");
            return;
        }

        settings.SourcePath = path;
        var globalSettings = LoadEspStealthSettings();
        globalSettings.SourcePath = path;
        SaveEspStealthSettings(globalSettings);
        SendEspStealthState(settings);
        SendStatusMessage("success", "Stealth outline source set.", "esp_stealth_source_ok");
    }

    private static string? GetUserDownloadsFolder()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            string? val = key?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string
                ?? key?.GetValue("Downloads") as string;
            if (!string.IsNullOrWhiteSpace(val))
                return Environment.ExpandEnvironmentVariables(val);
        }
        catch { /* fall through */ }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(profile) ? null : Path.Combine(profile, "Downloads");
    }

    /// <summary>
    /// Prefer a saved outline BA2, then VisableStealths.ba2 in Downloads.
    /// If neither exists, ask once via file dialog.
    /// </summary>
    private bool TryResolveOutlineSource(StealthOutlineSettings settings, out string path, out string? error)
    {
        path = "";
        error = null;

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.SourcePath))
            candidates.Add(settings.SourcePath!);

        string downloads = GetUserDownloadsFolder() ?? "";
        if (!string.IsNullOrEmpty(downloads))
            candidates.Add(Path.Combine(downloads, "VisableStealths.ba2"));

        foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(candidate) || IsGameInstalledShaderArchive(candidate))
                continue;
            if (StealthShaderPatcher.TryValidateModArchive(candidate, out _, out _))
            {
                path = candidate;
                return true;
            }
        }

        using var dlg = new OpenFileDialog
        {
            Filter = "BA2 archives (*.ba2)|*.ba2|All files (*.*)|*.*",
            Title = "Select Visible Stealth Field BA2"
        };
        if (!string.IsNullOrEmpty(downloads) && Directory.Exists(downloads))
            dlg.InitialDirectory = downloads;
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            error = "Select your Visible Stealth Field BA2 to build the outline.";
            return false;
        }

        string picked = dlg.FileName;
        if (IsGameInstalledShaderArchive(picked))
        {
            error = "Select the Visible Stealth Field BA2 you downloaded, not the game's installed archive.";
            return false;
        }
        if (!StealthShaderPatcher.TryValidateModArchive(picked, out _, out var validateError))
        {
            error = validateError ?? "This BA2 does not contain a recognised stealth outline shader.";
            return false;
        }

        path = picked;
        return true;
    }

    private void HandleEspStealthApply(JsonElement root)
    {
        var settings = LoadEspStealthSettings();
        if (root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
        {
            string? n = nameEl.GetString();
            if (!string.IsNullOrWhiteSpace(n)) settings.Name = n.Trim();
        }
        if (root.TryGetProperty("color", out var colorEl) && colorEl.ValueKind == JsonValueKind.String)
            settings.Color = colorEl.GetString() ?? settings.Color;
        if (root.TryGetProperty("intensity", out var intensEl) && intensEl.TryGetSingle(out var intens))
            settings.Intensity = Math.Clamp(intens, 0.25f, 8f);
        if (!TryParseCssColor(settings.Color, out float r, out float g, out float b))
        {
            SendEspStealthState(settings, "Invalid color. Use a hex value like #00FF00.");
            return;
        }
        if (string.IsNullOrWhiteSpace(settings.Name)) settings.Name = "StealthOutline";

        if (!StealthShaderPatcher.TryResolveVanillaSource(out string vanillaBa2, out var vanillaError))
        {
            SendEspStealthState(settings, vanillaError ?? "Vanilla shader archive not found.");
            return;
        }
        if (!TryResolveOutlineSource(settings, out string modBa2, out var sourceError))
        {
            SendEspStealthState(settings, sourceError ?? "Stealth outline BA2 not found.");
            return;
        }

        settings.SourcePath = modBa2;
        SaveEspStealthSettings(settings);
        StealthOutlineStore.Save(settings);

        string displayName = settings.Name;
        string fileName = EspBuilder.MakeEspFileName(displayName);
        string bundleKey = "Bundles/" + fileName;
        string outDir = AppPaths.LiveBundlesPath;
        Directory.CreateDirectory(outDir);
        string ba2Path = Path.Combine(outDir, fileName);

        Task.Run(() =>
        {
            try
            {
                SendEspStatus("Building stealth shader...");
                var built = StealthShaderPatcher.Build(vanillaBa2, modBa2, r, g, b, settings.Intensity, ba2Path);
                if (!built.Ok || string.IsNullOrEmpty(built.OutputBa2) || !File.Exists(built.OutputBa2))
                {
                    string fail = built.Error ?? "Stealth shader build failed.";
                    SendEspStealthState(settings, fail);
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ESP_BUILD_RESULT",
                        ok = false,
                        error = fail
                    }));
                    return;
                }

                void FinishOnUi()
                {
                    RemoveLegacyStealthMeshEsp();
                    RegisterEspAsStorageCreation(bundleKey, fileName, displayName, StealthShaderPatcher.CreationMarker);
                    // Editing the outline that is already on: push the new color into the game now.
                    var metaNow = _modManager.LoadMetadataPublic();
                    if (metaNow != null && metaNow.TryGetValue(bundleKey, out var entryNow) && entryNow?.IsEnabled == true &&
                        !_modManager.ApplyStealthShaderFromCreation(bundleKey, out var liveErr) && !string.IsNullOrEmpty(liveErr))
                    {
                        LogActivity($"[ESP] Could not update live stealth shader: {liveErr}");
                    }
                    AddNewBundleToActiveProfileAndPreset(new List<string> { fileName });
                    EnsureEspCreationsVisible();
                    LogActivity($"[ESP] Stealth outline creation ready: {bundleKey} ({displayName}).");
                    SendDataToWeb(deferHeavyWork: true);
                    SendEspStealthState(settings, applied: true);
                    SendEspStealthList();
                    SendStatusMessage("success",
                        $"{displayName} is ready in BA2 Studio. Enable it to replace the stealth shader.",
                        "esp_build_in_ba2_studio",
                        new object[] { displayName });
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "ESP_BUILD_RESULT",
                        ok = true,
                        ba2Path = built.OutputBa2,
                        modKey = bundleKey
                    }));
                }
                if (InvokeRequired) Invoke(FinishOnUi);
                else FinishOnUi();
            }
            catch (Exception ex)
            {
                SendEspStealthState(settings, ex.Message);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "ESP_BUILD_RESULT",
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    /// <summary>
    /// Removes the body/hands mesh ESP created by the old Stealth Outline Create path.
    /// That archive paints shared character meshes and is not the stealth-boy effect.
    /// </summary>
    private void RemoveLegacyStealthMeshEsp()
    {
        try
        {
            var meta = _modManager.LoadMetadataPublic();
            if (meta == null) return;

            var keys = meta
                .Where(kv =>
                {
                    if (_modManager.IsStealthShaderCreation(kv.Key, kv.Value)) return false;
                    string key = kv.Key ?? "";
                    string name = kv.Value?.Name ?? "";
                    string file = Path.GetFileName(key.Replace('\\', '/'));
                    // Old Create path wrote body/hands meshes as ESP_StealthOutline*.ba2.
                    return file.StartsWith("ESP_StealthOutline", StringComparison.OrdinalIgnoreCase) ||
                           (name.StartsWith("StealthOutline", StringComparison.OrdinalIgnoreCase) &&
                            key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase));
                })
                .Select(kv => kv.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (string key in keys)
            {
                try { _modManager.DeleteMod(key); }
                catch (Exception ex) { LogActivity($"[ESP] Could not remove legacy stealth mesh mod {key}: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            LogActivity($"[ESP] Legacy stealth mesh cleanup failed: {ex.Message}");
        }
    }

    private void HandleEspStealthRestore()
    {
        try
        {
            var meta = _modManager.LoadMetadataPublic();
            if (meta != null)
            {
                foreach (var kv in meta.Where(kv =>
                             _modManager.IsStealthShaderCreation(kv.Key, kv.Value) && kv.Value!.IsEnabled).ToList())
                {
                    if (!_modManager.ToggleModEnabled(kv.Key, false, out var err) && !string.IsNullOrEmpty(err))
                        LogActivity($"[ESP] Could not disable stealth creation {kv.Key}: {err}");
                }
            }

            if (!_modManager.ClearStealthShaderReplacement(out var clearError) &&
                !string.IsNullOrEmpty(clearError))
            {
                SendEspStealthState(error: clearError);
                return;
            }

            SendDataToWeb(deferHeavyWork: true);
            SendEspStealthState(applied: false);
            SendStatusMessage("success", "Original shader archive restored.", "esp_stealth_restored");
        }
        catch (Exception ex)
        {
            SendEspStealthState(error: ex.Message);
        }
    }
}
