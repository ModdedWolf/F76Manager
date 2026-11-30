using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace F76ManagerApp.Managers.Esp
{
    public static class EspMeshResolver
    {
        private static readonly object Gate = new();
        private static readonly object IndexGate = new();
        private static string _dataPath = "";
        private static List<string> _meshArchives = new();
        private static List<string> _materialArchives = new();
        private static string _archiveSignature = "";
        private static long _lastSignatureCheckTick;
        private static Dictionary<string, string>? _meshToArchive;
        private static string _meshIndexSignature = "";
        private static int _warmingUp;

        private const int MaxCachedMeshes = 128;
        private static readonly ConcurrentDictionary<string, (byte[] Bytes, string Source)> MeshByteCache =
            new(StringComparer.OrdinalIgnoreCase);

        public static void Ensure(string? dataPath = null)
        {
            string path = string.IsNullOrWhiteSpace(dataPath) ? AppPaths.DataPath : dataPath!;
            long now = Environment.TickCount64;
            lock (Gate)
            {
                if (string.Equals(_dataPath, path, StringComparison.OrdinalIgnoreCase) &&
                    _meshArchives.Count > 0 &&
                    (now - _lastSignatureCheckTick) < 10_000)
                {
                    return;
                }
            }

            string signature = ArchiveSignature(path);
            lock (Gate)
            {
                _lastSignatureCheckTick = Environment.TickCount64;
                if (string.Equals(_dataPath, path, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_archiveSignature, signature, StringComparison.OrdinalIgnoreCase) &&
                    _meshArchives.Count > 0)
                    return;
                _dataPath = path ?? "";
                _archiveSignature = signature;
                _meshArchives = Discover(path, MeshNameHint);
                _materialArchives = Discover(path, MaterialNameHint);
                _meshToArchive = null;
                _meshIndexSignature = "";
                MeshByteCache.Clear();
            }
        }

        /// <summary>
        /// Pre-builds the mesh -> archive lookup map on a background thread so the first
        /// ESP item click resolves its NIFs in O(1) without scanning every BA2.
        /// </summary>
        public static void WarmUpAsync(string? dataPath = null)
        {
            if (Interlocked.CompareExchange(ref _warmingUp, 1, 0) != 0)
                return;
            Task.Run(() =>
            {
                try
                {
                    Ensure(dataPath);
                    EnsureMeshIndex();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _warmingUp, 0);
                }
            });
        }

        private static Dictionary<string, string> EnsureMeshIndex()
        {
            List<string> archives;
            string sig;
            lock (Gate)
            {
                if (_meshToArchive != null && string.Equals(_meshIndexSignature, _archiveSignature, StringComparison.Ordinal))
                    return _meshToArchive;
                archives = new List<string>(_meshArchives);
                sig = _archiveSignature;
            }

            lock (IndexGate)
            {
                if (_meshToArchive != null && string.Equals(_meshIndexSignature, sig, StringComparison.Ordinal))
                    return _meshToArchive;

                // Index all BA2 archives in parallel, then merge in priority order so higher-priority
                // archives (newer Update Main / MeshesExtra) always win.
                var perArchive = new IReadOnlyCollection<string>?[archives.Count];
                Parallel.For(0, archives.Count, i =>
                {
                    try
                    {
                        perArchive[i] = BA2Utility.GetCachedEntryNames(archives[i]);
                    }
                    catch
                    {
                        perArchive[i] = Array.Empty<string>();
                    }
                });

                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < archives.Count; i++)
                {
                    var names = perArchive[i];
                    if (names == null) continue;
                    string archive = archives[i];
                    foreach (var name in names)
                    {
                        if (!name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
                        string norm = NormalizeMesh(name);
                        if (norm.Length > 0)
                            map.TryAdd(norm, archive);
                    }
                }

                lock (Gate)
                {
                    if (string.Equals(_archiveSignature, sig, StringComparison.Ordinal))
                    {
                        _meshToArchive = map;
                        _meshIndexSignature = sig;
                    }
                }
                return map;
            }
        }

        private static string ArchiveSignature(string? dataPath)
        {
            if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath)) return "";
            try
            {
                return string.Join("|", Directory.EnumerateFiles(dataPath, "*.ba2")
                    .Select(Path.GetFileName)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            }
            catch
            {
                return "";
            }
        }

        public static List<string> MeshArchivesFor(string dataPath) => Discover(dataPath, MeshNameHint);

        private static bool IsUpdateMain(string name) => GameTextureIndex.UpdateArchiveNumber(name, "Main") >= 0;

        private static bool MeshNameHint(string name)
        {
            return name.Contains("Mesh", StringComparison.OrdinalIgnoreCase) || IsUpdateMain(name);
        }

        private static bool MaterialNameHint(string name)
        {
            return name.Contains("Material", StringComparison.OrdinalIgnoreCase) || IsUpdateMain(name);
        }

        private static List<string> Discover(string dataPath, Func<string, bool> hint)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath)) return list;
            foreach (var file in Directory.EnumerateFiles(dataPath, "*.ba2"))
            {
                if (hint(Path.GetFileName(file))) list.Add(file);
            }
            return list
                .OrderByDescending(f => GameTextureIndex.UpdateArchiveNumber(f, "Main"))
                .ThenByDescending(f => Path.GetFileName(f).Contains("MeshesExtra", StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool TryReadMesh(string meshPath, out byte[] bytes, out string sourceArchive)
        {
            bytes = Array.Empty<byte>();
            sourceArchive = "";
            Ensure();
            string want = NormalizeMesh(meshPath);
            if (want.Length == 0) return false;

            // Loose Data override (check disk before cache so user edits take effect)
            if (!string.IsNullOrWhiteSpace(_dataPath))
            {
                string loose = Path.Combine(_dataPath, want.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(loose))
                {
                    bytes = File.ReadAllBytes(loose);
                    sourceArchive = loose;
                    return true;
                }
            }

            if (MeshByteCache.TryGetValue(want, out var cached))
            {
                bytes = cached.Bytes;
                sourceArchive = cached.Source;
                return true;
            }

            var meshIndex = EnsureMeshIndex();
            if (meshIndex.TryGetValue(want, out var ownerArchive))
            {
                if (BA2Utility.TryReadEntryBytes(ownerArchive, want, out bytes, allowUnlimited: true))
                {
                    sourceArchive = ownerArchive;
                    CacheMeshBytes(want, bytes, sourceArchive);
                    return true;
                }
            }

            // Fallback scan if an archive wasn't in the prebuilt map
            foreach (var archive in _meshArchives)
            {
                if (BA2Utility.TryReadEntryBytes(archive, want, out bytes, allowUnlimited: true))
                {
                    sourceArchive = archive;
                    CacheMeshBytes(want, bytes, sourceArchive);
                    return true;
                }
            }
            return false;
        }

        private static void CacheMeshBytes(string key, byte[] bytes, string source)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > 8 * 1024 * 1024)
                return;
            if (MeshByteCache.Count >= MaxCachedMeshes)
                MeshByteCache.Clear();
            MeshByteCache[key] = (bytes, source);
        }

        public static bool TryReadMaterial(string materialPath, out byte[] bytes, out string sourceArchive)
        {
            bytes = Array.Empty<byte>();
            sourceArchive = "";
            Ensure();
            string want = GameTextureIndex.Normalize(materialPath);
            if (want.Length == 0) return false;

            if (!string.IsNullOrWhiteSpace(_dataPath))
            {
                string loose = Path.Combine(_dataPath, want.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(loose))
                {
                    bytes = File.ReadAllBytes(loose);
                    sourceArchive = loose;
                    return true;
                }
            }

            if (GameTextureIndex.TryResolve(want, _dataPath, out var src))
            {
                try
                {
                    bytes = GameTextureIndex.ReadBytes(src, 1024, logger: null);
                    sourceArchive = src.ArchivePath ?? src.LoosePath ?? "";
                    return bytes is { Length: > 0 };
                }
                catch { }
            }

            foreach (var archive in _materialArchives)
            {
                try
                {
                    bytes = BA2Utility.ReadEntryBytes(archive, want);
                    sourceArchive = archive;
                    return true;
                }
                catch { }
            }
            return false;
        }

        public static byte[] ReadEntryUnlimited(string ba2Path, string entryPath)
        {
            // Temporary raise: read via extract-to-temp when preview limit blocks.
            string temp = Path.Combine(Path.GetTempPath(), "f76esp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string outFile = Path.Combine(temp, "mesh.nif");
                BA2Utility.ExtractEntry(ba2Path, entryPath, outFile);
                return File.ReadAllBytes(outFile);
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
        }

        public static HashSet<string> MeshNamesFor(string dataPath)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var archive in Discover(dataPath, MeshNameHint))
            {
                try
                {
                    foreach (var entry in BA2Utility.ListEntries(archive).Entries)
                        names.Add(NormalizeMesh(entry.Path));
                }
                catch
                {
                }
            }
            return names;
        }

        public static string NormalizeMesh(string path)
        {
            string n = (path ?? "").Replace('\\', '/').Trim().TrimStart('/').ToLowerInvariant();
            if (n.Length == 0) return "";
            int buildRoot = n.LastIndexOf("data/meshes/", StringComparison.Ordinal);
            if (buildRoot >= 0) n = n.Substring(buildRoot + "data/".Length);
            if (!n.StartsWith("meshes/", StringComparison.Ordinal) && n.EndsWith(".nif", StringComparison.Ordinal))
                n = "meshes/" + n;
            return n;
        }
    }
}
