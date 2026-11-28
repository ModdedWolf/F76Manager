using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace F76ManagerApp.Managers.Esp
{
    public static class EspMeshResolver
    {
        private static readonly object Gate = new();
        private static string _dataPath = "";
        private static List<string> _meshArchives = new();
        private static List<string> _materialArchives = new();

        public static void Ensure(string? dataPath = null)
        {
            string path = string.IsNullOrWhiteSpace(dataPath) ? AppPaths.DataPath : dataPath!;
            lock (Gate)
            {
                if (string.Equals(_dataPath, path, StringComparison.OrdinalIgnoreCase) &&
                    _meshArchives.Count > 0)
                    return;
                _dataPath = path ?? "";
                _meshArchives = Discover(path, MeshNameHint);
                _materialArchives = Discover(path, MaterialNameHint);
            }
        }

        private static bool MeshNameHint(string name)
        {
            return name.Contains("Mesh", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("00UpdateMain", StringComparison.OrdinalIgnoreCase);
        }

        private static bool MaterialNameHint(string name)
        {
            return name.Contains("Material", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("00UpdateMain", StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> Discover(string dataPath, Func<string, bool> hint)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath)) return list;
            foreach (var file in Directory.EnumerateFiles(dataPath, "*.ba2"))
            {
                string name = Path.GetFileName(file);
                if (!hint(name)) continue;
                // Prefer update archives first
                list.Add(file);
            }
            return list
                .OrderByDescending(f => Path.GetFileName(f).Contains("00Update", StringComparison.OrdinalIgnoreCase))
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

            // Loose Data override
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

            foreach (var archive in _meshArchives)
            {
                try
                {
                    bytes = BA2Utility.ReadEntryBytes(archive, want);
                    sourceArchive = archive;
                    return true;
                }
                catch (FileNotFoundException) { }
                catch (BA2Utility.PreviewFileTooLargeException)
                {
                    // Allow large meshes for ESP builds
                    try
                    {
                        bytes = ReadEntryUnlimited(archive, want);
                        sourceArchive = archive;
                        return true;
                    }
                    catch { }
                }
                catch { }
            }
            return false;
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

        public static string NormalizeMesh(string path)
        {
            string n = (path ?? "").Replace('\\', '/').Trim().TrimStart('/').ToLowerInvariant();
            if (n.Length == 0) return "";
            if (!n.StartsWith("meshes/", StringComparison.Ordinal) && n.EndsWith(".nif", StringComparison.Ordinal))
                n = "meshes/" + n;
            return n;
        }
    }
}
