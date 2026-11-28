using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>
    /// Resolves a modular robot part's root transform in actor/skeleton space by
    /// chaining BSConnectPoint Parents/Children across the skeleton and sibling parts.
    /// Full-body creatures have no connect points → identity frame.
    /// </summary>
    public static class EspAttachFrame
    {
        public struct Xform
        {
            public float R0, R1, R2, R3, R4, R5, R6, R7, R8;
            public float Tx, Ty, Tz;
            public float Scale;

            public static Xform Identity => new()
            {
                R0 = 1, R4 = 1, R8 = 1, Scale = 1
            };

            public bool IsIdentity =>
                Math.Abs(R0 - 1) < 1e-5f && Math.Abs(R4 - 1) < 1e-5f && Math.Abs(R8 - 1) < 1e-5f &&
                Math.Abs(R1) < 1e-5f && Math.Abs(R2) < 1e-5f && Math.Abs(R3) < 1e-5f &&
                Math.Abs(R5) < 1e-5f && Math.Abs(R6) < 1e-5f && Math.Abs(R7) < 1e-5f &&
                Math.Abs(Tx) < 1e-5f && Math.Abs(Ty) < 1e-5f && Math.Abs(Tz) < 1e-5f &&
                Math.Abs(Scale - 1) < 1e-5f;
        }

        public delegate bool MeshLoader(string path, out byte[] bytes);

        /// <summary>
        /// Structural Assaultron parts needed to bridge head → torso → skeleton even
        /// when those meshes are not ESP'd.
        /// </summary>
        private static readonly string[] AssaultronBridgeParts =
        {
            "meshes/actors/robot/parts/torsoassaultron.nif",
            "meshes/actors/robot/parts/legsassaultron.nif"
        };

        /// <summary>
        /// Try to resolve <paramref name="partPath"/>'s root into actor space.
        /// Returns identity (and true) when the part has no child connect point.
        /// Returns false when it has a C-* point that cannot be chained.
        /// </summary>
        public static bool TryResolve(
            string partPath,
            byte[] partNif,
            string? skeletonPath,
            IEnumerable<string>? siblingPaths,
            MeshLoader loadMesh,
            out Xform rootInActor,
            out string? warning)
        {
            rootInActor = Xform.Identity;
            warning = null;
            if (partNif == null || partNif.Length < 64 || loadMesh == null)
            {
                warning = "missing part nif";
                return false;
            }

            if (!TryLoadParsed(partNif, out var partParsed))
            {
                warning = "failed to parse part nif";
                return false;
            }

            // Only modular actor part trees (robots under meshes/actors/.../parts/)
            // attach via C-* as the part root. Outfit armor C-/P- points are for
            // accessories and must not reorient the whole mesh.
            string normPath = Normalize(partPath);
            bool modularPart =
                normPath.StartsWith("meshes/actors/", StringComparison.OrdinalIgnoreCase) &&
                normPath.Contains("/parts/", StringComparison.OrdinalIgnoreCase);
            if (!modularPart ||
                !TryReadChildConnectNames(partParsed, out var childNames) ||
                childNames.Count == 0)
            {
                rootInActor = Xform.Identity;
                return true;
            }

            // Prefer the primary body attach (C-Head, C-BotCore, C-BotLegs, C-Arm*).
            string childName = PickPrimaryChild(childNames);
            string parentName = "P-" + childName.Substring(2); // C-Head → P-Head

            var cache = new Dictionary<string, Xform>(StringComparer.OrdinalIgnoreCase);
            var loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nifCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [Normalize(partPath)] = partNif
            };

            var searchPaths = new List<string>();
            string skel = Normalize(skeletonPath ?? "");
            if (string.IsNullOrWhiteSpace(skel) &&
                Normalize(partPath).Contains("/actors/robot/", StringComparison.OrdinalIgnoreCase))
                skel = "meshes/actors/robot/characterassets/skeleton.nif";
            if (!string.IsNullOrWhiteSpace(skel))
                searchPaths.Add(skel);
            if (siblingPaths != null)
            {
                foreach (var s in siblingPaths)
                {
                    string n = Normalize(s);
                    if (!string.IsNullOrWhiteSpace(n) &&
                        !string.Equals(n, Normalize(partPath), StringComparison.OrdinalIgnoreCase))
                        searchPaths.Add(n);
                }
            }
            foreach (var bridge in AssaultronBridgeParts)
            {
                if (!searchPaths.Contains(bridge, StringComparer.OrdinalIgnoreCase))
                    searchPaths.Add(bridge);
            }

            if (!TryResolveChildAttach(
                    childName, parentName, searchPaths, nifCache, cache, loading, loadMesh,
                    out rootInActor, out warning))
                return false;

            return true;
        }

        /// <summary>Transform a point by an Xform.</summary>
        public static void TransformPoint(in Xform m, float x, float y, float z,
            out float ox, out float oy, out float oz)
        {
            float sx = x * m.Scale, sy = y * m.Scale, sz = z * m.Scale;
            ox = m.R0 * sx + m.R1 * sy + m.R2 * sz + m.Tx;
            oy = m.R3 * sx + m.R4 * sy + m.R5 * sz + m.Ty;
            oz = m.R6 * sx + m.R7 * sy + m.R8 * sz + m.Tz;
        }

        public static Xform Mul(in Xform a, in Xform b)
        {
            float s = a.Scale * b.Scale;
            float r0 = a.R0 * b.R0 + a.R1 * b.R3 + a.R2 * b.R6;
            float r1 = a.R0 * b.R1 + a.R1 * b.R4 + a.R2 * b.R7;
            float r2 = a.R0 * b.R2 + a.R1 * b.R5 + a.R2 * b.R8;
            float r3 = a.R3 * b.R0 + a.R4 * b.R3 + a.R5 * b.R6;
            float r4 = a.R3 * b.R1 + a.R4 * b.R4 + a.R5 * b.R7;
            float r5 = a.R3 * b.R2 + a.R4 * b.R5 + a.R5 * b.R8;
            float r6 = a.R6 * b.R0 + a.R7 * b.R3 + a.R8 * b.R6;
            float r7 = a.R6 * b.R1 + a.R7 * b.R4 + a.R8 * b.R7;
            float r8 = a.R6 * b.R2 + a.R7 * b.R5 + a.R8 * b.R8;
            TransformPoint(a, b.Tx, b.Ty, b.Tz, out float tx, out float ty, out float tz);
            return new Xform
            {
                R0 = r0, R1 = r1, R2 = r2, R3 = r3, R4 = r4, R5 = r5, R6 = r6, R7 = r7, R8 = r8,
                Tx = tx, Ty = ty, Tz = tz, Scale = s
            };
        }

        public static bool TryInvert(in Xform m, out Xform inv)
        {
            inv = default;
            if (!float.IsFinite(m.Scale) || Math.Abs(m.Scale) < 1e-8f) return false;
            float sInv = 1f / m.Scale;
            inv.R0 = m.R0; inv.R1 = m.R3; inv.R2 = m.R6;
            inv.R3 = m.R1; inv.R4 = m.R4; inv.R5 = m.R7;
            inv.R6 = m.R2; inv.R7 = m.R5; inv.R8 = m.R8;
            inv.Scale = sInv;
            float nx = -m.Tx, ny = -m.Ty, nz = -m.Tz;
            inv.Tx = (inv.R0 * nx + inv.R1 * ny + inv.R2 * nz) * sInv;
            inv.Ty = (inv.R3 * nx + inv.R4 * ny + inv.R5 * nz) * sInv;
            inv.Tz = (inv.R6 * nx + inv.R7 * ny + inv.R8 * nz) * sInv;
            return true;
        }

        public static Xform FromQuatTransScale(float qw, float qx, float qy, float qz,
            float tx, float ty, float tz, float scale)
        {
            // Normalize quaternion.
            float len = MathF.Sqrt(qw * qw + qx * qx + qy * qy + qz * qz);
            if (len < 1e-8f) { qw = 1; qx = qy = qz = 0; }
            else { qw /= len; qx /= len; qy /= len; qz /= len; }

            float xx = qx * qx, yy = qy * qy, zz = qz * qz;
            float xy = qx * qy, xz = qx * qz, yz = qy * qz;
            float wx = qw * qx, wy = qw * qy, wz = qw * qz;
            return new Xform
            {
                R0 = 1 - 2 * (yy + zz),
                R1 = 2 * (xy - wz),
                R2 = 2 * (xz + wy),
                R3 = 2 * (xy + wz),
                R4 = 1 - 2 * (xx + zz),
                R5 = 2 * (yz - wx),
                R6 = 2 * (xz - wy),
                R7 = 2 * (yz + wx),
                R8 = 1 - 2 * (xx + yy),
                Tx = tx, Ty = ty, Tz = tz,
                Scale = float.IsFinite(scale) && Math.Abs(scale) > 1e-8f ? scale : 1f
            };
        }

        public static Xform FromEulerDegrees(float pitch, float roll, float yaw)
        {
            float px = pitch * MathF.PI / 180f;
            float ry = roll * MathF.PI / 180f;
            float yz = yaw * MathF.PI / 180f;
            // Intrinsic ZYX (yaw, pitch, roll) matching common editor order.
            float cy = MathF.Cos(yz), sy = MathF.Sin(yz);
            float cp = MathF.Cos(px), sp = MathF.Sin(px);
            float cr = MathF.Cos(ry), sr = MathF.Sin(ry);
            return new Xform
            {
                R0 = cy * cp,
                R1 = cy * sp * sr - sy * cr,
                R2 = cy * sp * cr + sy * sr,
                R3 = sy * cp,
                R4 = sy * sp * sr + cy * cr,
                R5 = sy * sp * cr - cy * sr,
                R6 = -sp,
                R7 = cp * sr,
                R8 = cp * cr,
                Scale = 1f
            };
        }

        /// <summary>
        /// Dot of the Xform's local +Z with world +Z. 1 = upright.
        /// </summary>
        public static float UpDotWorldZ(in Xform m)
        {
            // Column 2 (local Z axis in world): (R2, R5, R8) for row-major R * v
            // Our layout stores rows: R0 R1 R2 / R3 R4 R5 / R6 R7 R8
            // local +Z maps to (R2, R5, R8).
            float x = m.R2, y = m.R5, z = m.R8;
            float len = MathF.Sqrt(x * x + y * y + z * z);
            if (len < 1e-8f) return 0;
            return z / len;
        }

        /// <summary>
        /// Highest actor-space Z of an axis-aligned local box after applying <paramref name="frame"/>.
        /// Needed because modular part roots are rotated — local +Z is not world up.
        /// </summary>
        public static float MaxCornerZ(in Xform frame,
            float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            float best = float.MinValue;
            for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
            for (int iz = 0; iz < 2; iz++)
            {
                float lx = ix == 0 ? minX : maxX;
                float ly = iy == 0 ? minY : maxY;
                float lz = iz == 0 ? minZ : maxZ;
                TransformPoint(frame, lx, ly, lz, out _, out _, out float az);
                if (az > best) best = az;
            }
            return best;
        }

        /// <summary>
        /// Lowest actor-space Z of an axis-aligned local box after applying <paramref name="frame"/>.
        /// </summary>
        public static float MinCornerZ(in Xform frame,
            float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            float best = float.MaxValue;
            for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
            for (int iz = 0; iz < 2; iz++)
            {
                float lx = ix == 0 ? minX : maxX;
                float ly = iy == 0 ? minY : maxY;
                float lz = iz == 0 ? minZ : maxZ;
                TransformPoint(frame, lx, ly, lz, out _, out _, out float az);
                if (az < best) best = az;
            }
            return best;
        }

        private static bool TryResolveChildAttach(
            string childName,
            string parentName,
            List<string> searchPaths,
            Dictionary<string, byte[]> nifCache,
            Dictionary<string, Xform> partRootCache,
            HashSet<string> loading,
            MeshLoader loadMesh,
            out Xform childRootInActor,
            out string? warning)
        {
            childRootInActor = Xform.Identity;
            warning = null;

            foreach (var hostPath in searchPaths)
            {
                if (!TryGetNif(hostPath, nifCache, loadMesh, out var hostBytes))
                    continue;
                if (!TryLoadParsed(hostBytes, out var hostParsed))
                    continue;
                if (!TryFindParentConnect(hostParsed, parentName, out var boneName, out var localCp))
                    continue;

                // Host root in actor space (skeleton = identity root; other parts recurse).
                if (!TryGetPartRootInActor(hostPath, hostBytes, searchPaths, nifCache, partRootCache, loading, loadMesh,
                        out var hostRoot, out warning))
                    return false;

                if (!TryGetBoneLocal(hostParsed, boneName, out var boneLocal))
                {
                    warning = $"{hostPath}: bone '{boneName}' for {parentName} not found";
                    return false;
                }

                // Child root aligns so its C-point (identity on root) matches the P-point.
                childRootInActor = Mul(Mul(hostRoot, boneLocal), localCp);
                return true;
            }

            warning = $"no parent connect point {parentName} for {childName}";
            return false;
        }

        private static bool TryGetPartRootInActor(
            string partPath,
            byte[] partNif,
            List<string> searchPaths,
            Dictionary<string, byte[]> nifCache,
            Dictionary<string, Xform> partRootCache,
            HashSet<string> loading,
            MeshLoader loadMesh,
            out Xform root,
            out string? warning)
        {
            warning = null;
            string key = Normalize(partPath);
            if (partRootCache.TryGetValue(key, out root))
                return true;

            // Skeleton (or any mesh with Parents but no Children body attach) sits at identity.
            if (key.Contains("/characterassets/skeleton", StringComparison.OrdinalIgnoreCase) ||
                key.EndsWith("/skeleton.nif", StringComparison.OrdinalIgnoreCase) ||
                key.EndsWith("/skeletonref.nif", StringComparison.OrdinalIgnoreCase))
            {
                root = Xform.Identity;
                partRootCache[key] = root;
                return true;
            }

            if (!loading.Add(key))
            {
                warning = $"connect-point cycle at {partPath}";
                root = Xform.Identity;
                return false;
            }

            try
            {
                if (!TryLoadParsed(partNif, out var parsed))
                {
                    warning = $"failed to parse {partPath}";
                    root = Xform.Identity;
                    return false;
                }

                if (!TryReadChildConnectNames(parsed, out var childNames) || childNames.Count == 0)
                {
                    root = Xform.Identity;
                    partRootCache[key] = root;
                    return true;
                }

                string childName = PickPrimaryChild(childNames);
                string parentName = "P-" + childName.Substring(2);
                var others = searchPaths
                    .Where(p => !string.Equals(Normalize(p), key, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (!TryResolveChildAttach(childName, parentName, others, nifCache, partRootCache, loading, loadMesh,
                        out root, out warning))
                    return false;

                partRootCache[key] = root;
                return true;
            }
            finally
            {
                loading.Remove(key);
            }
        }

        private static string PickPrimaryChild(List<string> names)
        {
            foreach (var prefer in new[] { "C-Head", "C-BotCore", "C-BotLegs", "C-ArmLeft", "C-ArmRight" })
            {
                var hit = names.FirstOrDefault(n => string.Equals(n, prefer, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
            return names[0];
        }

        private static bool TryGetNif(string path, Dictionary<string, byte[]> cache, MeshLoader load,
            out byte[] bytes)
        {
            string key = Normalize(path);
            if (cache.TryGetValue(key, out bytes!))
                return bytes != null && bytes.Length > 0;
            if (!load(key, out bytes) || bytes == null || bytes.Length == 0)
            {
                bytes = Array.Empty<byte>();
                return false;
            }
            cache[key] = bytes;
            return true;
        }

        private sealed class ParsedNif
        {
            public List<byte[]> Blocks = new();
            public List<ushort> Raw = new();
            public List<string> Types = new();
            public List<string> Strings = new();
        }

        private static bool TryLoadParsed(byte[] nif, out ParsedNif parsed)
        {
            parsed = new ParsedNif();
            if (!EspNifWriter.TryParse(nif, out _, out int count, out var types, out var raw,
                    out var sizes, out var offsets, out var strings, out _, out _, out _, out _))
                return false;
            parsed.Types = types.ToList();
            parsed.Raw = raw.ToList();
            parsed.Strings = strings.ToList();
            for (int i = 0; i < count; i++)
            {
                var b = new byte[sizes[i]];
                Buffer.BlockCopy(nif, offsets[i], b, 0, sizes[i]);
                parsed.Blocks.Add(b);
            }
            return true;
        }

        private static bool TryReadChildConnectNames(ParsedNif nif, out List<string> names)
        {
            names = new List<string>();
            for (int i = 0; i < nif.Blocks.Count; i++)
            {
                if (!IsType(nif, i, "BSConnectPoint::Children")) continue;
                byte[] block = nif.Blocks[i];
                // FO76 Children: name i32 + u8 flag + num u32 + SizedString[num]
                // (Parents omit the flag). Also try name+num and name+next+num.
                if (TryReadChildNamesAt(block, 5, names)) continue;
                if (TryReadChildNamesAt(block, 4, names)) continue;
                if (TryReadChildNamesAt(block, 8, names)) continue;
            }
            return names.Count > 0;
        }

        private static bool TryReadChildNamesAt(byte[] block, int numOffset, List<string> names)
        {
            if (block == null || numOffset + 4 > block.Length) return false;
            uint num = BitConverter.ToUInt32(block, numOffset);
            if (num == 0 || num > 64) return false;
            int p = numOffset + 4;
            int before = names.Count;
            for (uint n = 0; n < num; n++)
            {
                if (!TryReadSized(block, ref p, out string name))
                {
                    names.RemoveRange(before, names.Count - before);
                    return false;
                }
                if (name.StartsWith("C-", StringComparison.OrdinalIgnoreCase))
                    names.Add(name);
            }
            return names.Count > before;
        }

        private static bool TryFindParentConnect(ParsedNif nif, string parentName,
            out string boneName, out Xform local)
        {
            boneName = "";
            local = Xform.Identity;
            for (int i = 0; i < nif.Blocks.Count; i++)
            {
                if (!IsType(nif, i, "BSConnectPoint::Parents")) continue;
                byte[] block = nif.Blocks[i];
                if (block.Length < 12) continue;
                // Try name+num and name+next+num layouts.
                if (TryFindParentAt(block, 4, parentName, out boneName, out local))
                    return true;
                if (TryFindParentAt(block, 8, parentName, out boneName, out local))
                    return true;
            }
            return false;
        }

        private static bool TryFindParentAt(byte[] block, int numOffset, string parentName,
            out string boneName, out Xform local)
        {
            boneName = "";
            local = Xform.Identity;
            if (numOffset + 4 > block.Length) return false;
            uint num = BitConverter.ToUInt32(block, numOffset);
            if (num == 0 || num > 128) return false;
            int p = numOffset + 4;
            for (uint n = 0; n < num; n++)
            {
                if (!TryReadSized(block, ref p, out string bone)) return false;
                if (!TryReadSized(block, ref p, out string name)) return false;
                if (p + 32 > block.Length) return false;
                float qw = BitConverter.ToSingle(block, p);
                float qx = BitConverter.ToSingle(block, p + 4);
                float qy = BitConverter.ToSingle(block, p + 8);
                float qz = BitConverter.ToSingle(block, p + 12);
                float tx = BitConverter.ToSingle(block, p + 16);
                float ty = BitConverter.ToSingle(block, p + 20);
                float tz = BitConverter.ToSingle(block, p + 24);
                float sc = BitConverter.ToSingle(block, p + 28);
                p += 32;
                if (!string.Equals(name, parentName, StringComparison.OrdinalIgnoreCase))
                    continue;
                boneName = bone;
                local = FromQuatTransScale(qw, qx, qy, qz, tx, ty, tz, sc);
                return true;
            }
            return false;
        }

        private static bool TryGetBoneLocal(ParsedNif nif, string boneName, out Xform local)
        {
            local = Xform.Identity;
            if (string.IsNullOrWhiteSpace(boneName)) return true;

            int boneIndex = -1;
            for (int i = 0; i < nif.Blocks.Count; i++)
            {
                if (!IsNodeType(nif, i)) continue;
                byte[] block = nif.Blocks[i];
                if (block.Length < 4) continue;
                int nameIdx = BitConverter.ToInt32(block, 0);
                if (nameIdx < 0 || nameIdx >= nif.Strings.Count) continue;
                if (string.Equals(nif.Strings[nameIdx], boneName, StringComparison.OrdinalIgnoreCase))
                {
                    boneIndex = i;
                    break;
                }
            }
            if (boneIndex < 0) return false;

            var parents = BuildParentMap(nif);
            var cache = new Dictionary<int, Xform>();
            return TryNodeWorld(nif, parents, cache, boneIndex, out local);
        }

        private static Dictionary<int, int> BuildParentMap(ParsedNif nif)
        {
            var parents = new Dictionary<int, int>();
            for (int i = 0; i < nif.Blocks.Count; i++)
            {
                if (!IsNodeType(nif, i)) continue;
                if (!TryGetNodeChildren(nif.Blocks[i], out int start, out uint count)) continue;
                for (int c = 0; c < count; c++)
                {
                    int child = BitConverter.ToInt32(nif.Blocks[i], start + c * 4);
                    if (child >= 0 && child < nif.Blocks.Count && !parents.ContainsKey(child))
                        parents[child] = i;
                }
            }
            return parents;
        }

        private static bool TryNodeWorld(ParsedNif nif, Dictionary<int, int> parents,
            Dictionary<int, Xform> cache, int index, out Xform world)
        {
            if (cache.TryGetValue(index, out world)) return true;
            if (index < 0 || index >= nif.Blocks.Count) { world = Xform.Identity; return false; }
            if (!IsNodeType(nif, index)) { world = Xform.Identity; return false; }

            var chain = new List<int>();
            int walk = index;
            var seen = new HashSet<int>();
            while (true)
            {
                if (!seen.Add(walk)) break;
                chain.Add(walk);
                if (!parents.TryGetValue(walk, out walk) || walk < 0) break;
            }
            chain.Reverse();

            world = Xform.Identity;
            foreach (int node in chain)
            {
                if (!TryReadNodeLocal(nif.Blocks[node], out var local))
                    return false;
                world = Mul(world, local);
                cache[node] = world;
            }
            return true;
        }

        private static bool TryReadNodeLocal(byte[] node, out Xform local)
        {
            local = Xform.Identity;
            if (node == null || node.Length < 16) return false;
            int p = 4;
            uint extraCount = BitConverter.ToUInt32(node, p);
            p += 4;
            if (extraCount > 10000) return false;
            long need = (long)p + extraCount * 4L + 4 + 4 + 12 + 36 + 4;
            if (need > node.Length) return false;
            p += (int)extraCount * 4;
            p += 4; // controller
            p += 4; // flags
            float tx = BitConverter.ToSingle(node, p);
            float ty = BitConverter.ToSingle(node, p + 4);
            float tz = BitConverter.ToSingle(node, p + 8);
            p += 12;
            float r0 = BitConverter.ToSingle(node, p);
            float r1 = BitConverter.ToSingle(node, p + 4);
            float r2 = BitConverter.ToSingle(node, p + 8);
            float r3 = BitConverter.ToSingle(node, p + 12);
            float r4 = BitConverter.ToSingle(node, p + 16);
            float r5 = BitConverter.ToSingle(node, p + 20);
            float r6 = BitConverter.ToSingle(node, p + 24);
            float r7 = BitConverter.ToSingle(node, p + 28);
            float r8 = BitConverter.ToSingle(node, p + 32);
            p += 36;
            float scale = BitConverter.ToSingle(node, p);
            if (!float.IsFinite(scale) || Math.Abs(scale) < 1e-8f) scale = 1f;
            local = new Xform
            {
                R0 = r0, R1 = r1, R2 = r2, R3 = r3, R4 = r4, R5 = r5, R6 = r6, R7 = r7, R8 = r8,
                Tx = tx, Ty = ty, Tz = tz, Scale = scale
            };
            return true;
        }

        private static bool TryGetNodeChildren(byte[] nodeBlock, out int childrenStart, out uint childCount)
        {
            childrenStart = -1;
            childCount = 0;
            if (nodeBlock == null || nodeBlock.Length < 16) return false;
            int p = 4;
            uint extraCount = BitConverter.ToUInt32(nodeBlock, p);
            p += 4;
            if (extraCount > 10000) return false;
            long need = (long)p + extraCount * 4L + 4 + 4 + 12 + 36 + 4 + 4 + 4;
            if (need > nodeBlock.Length) return false;
            p += (int)extraCount * 4;
            p += 4 + 4 + 12 + 36 + 4 + 4; // controller, flags, t, r, s, collision
            if (p + 4 > nodeBlock.Length) return false;
            childCount = BitConverter.ToUInt32(nodeBlock, p);
            childrenStart = p + 4;
            if (childCount > 100000) return false;
            if ((long)childrenStart + childCount * 4L > nodeBlock.Length) return false;
            return true;
        }

        private static bool IsType(ParsedNif nif, int index, string typeName)
        {
            if (index < 0 || index >= nif.Raw.Count) return false;
            int ti = nif.Raw[index] & 0x7FFF;
            return ti >= 0 && ti < nif.Types.Count &&
                   string.Equals(nif.Types[ti], typeName, StringComparison.Ordinal);
        }

        private static bool IsNodeType(ParsedNif nif, int index)
        {
            if (index < 0 || index >= nif.Raw.Count) return false;
            int ti = nif.Raw[index] & 0x7FFF;
            if (ti < 0 || ti >= nif.Types.Count) return false;
            string t = nif.Types[ti];
            return t is "NiNode" or "BSFadeNode" or "BSLeafAnimNode" or "BSOrderedNode"
                or "BSMultiBoundNode" or "NiBillboardNode" or "NiSwitchNode" or "BSValueNode"
                or "BSBoneLODExtra" or "NiBone";
        }

        private static bool TryReadSized(byte[] data, ref int p, out string value)
        {
            value = "";
            if (p + 4 > data.Length) return false;
            int len = BitConverter.ToInt32(data, p);
            p += 4;
            if (len < 0 || len > 1024 || p + len > data.Length) return false;
            value = Encoding.Latin1.GetString(data, p, len).TrimEnd('\0');
            p += len;
            return true;
        }

        private static string Normalize(string path) =>
            (path ?? "").Replace('\\', '/').Trim().TrimStart('/').ToLowerInvariant();
    }
}
