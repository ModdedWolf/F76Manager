using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using F76ManagerApp.Managers;
using Xunit;

namespace F76ManagerApp.Tests
{
    public sealed class AnimationStudioTests
    {
        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "_tmp_hkx"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? "";
            }
            return "";
        }

        private static bool TryLoadSampleCharAnim(out byte[] animBytes, out string fakeEntry, out string tempDir)
        {
            animBytes = Array.Empty<byte>();
            fakeEntry = "meshes/actors/character/animations/sample_anim.hkx";
            tempDir = "";
            string root = RepoRoot();
            if (string.IsNullOrEmpty(root)) return false;

            string animPath = Path.Combine(root, "_tmp_hkx", "char_anim.hkx");
            string skelPath = Path.Combine(root, "_tmp_hkx", "char_skeleton.hkx");
            if (!File.Exists(animPath) || !File.Exists(skelPath)) return false;

            tempDir = Path.Combine(Path.GetTempPath(), "f76_anim_test_" + Guid.NewGuid().ToString("N")[..8]);
            string skelDest = Path.Combine(tempDir, "meshes", "actors", "character", "characterassets", "skeleton.hkx");
            Directory.CreateDirectory(Path.GetDirectoryName(skelDest)!);
            File.Copy(skelPath, skelDest, true);
            animBytes = File.ReadAllBytes(animPath);
            return true;
        }

        [Fact]
        public void EncodeAndDecode_SingleBlock_And_MultiBlock_RoundTripsCleanly()
        {
            if (!TryLoadSampleCharAnim(out byte[] animBytes, out string entry, out string tempDir))
                return;
            try
            {
                var editable = HkxAnimationReader.ReadEditable(animBytes, entry, tempDir);
                Assert.True(editable.Ok, editable.Message);
                Assert.True(editable.IsTagfile);
                Assert.True(editable.BoneNames.Count > 20);
                Assert.True(editable.BoneFrames.Count > 10);

                // 1) Custom short keyframe animation (single block, 61 frames, 2.0s)
                var parts = AnimationImporter.DetectBodyParts(editable.BoneNames);
                Assert.Contains(parts, p => p.Id == "head");
                Assert.Contains(parts, p => p.Id == "l_arm" || p.Id == "r_arm");

                int headIdx = parts.First(p => p.Id == "head").PrimaryBone;
                int bodyIdx = parts.First(p => p.Id == "body").PrimaryBone;

                var keyframes = new List<AnimationImporter.KeyframePose>
                {
                    new()
                    {
                        Time = 0f,
                        Bones = new List<AnimationImporter.BonePoseDelta>
                        {
                            new() { BoneIndex = headIdx, Rx = -25f },
                            new() { BoneIndex = bodyIdx, Tz = 0f }
                        }
                    },
                    new()
                    {
                        Time = 1.0f,
                        Bones = new List<AnimationImporter.BonePoseDelta>
                        {
                            new() { BoneIndex = headIdx, Rx = 35f },
                            new() { BoneIndex = bodyIdx, Tz = 14f }
                        }
                    }
                };

                var (frames, dur) = AnimationImporter.EvaluateKeyframes(editable.BoneFrames[0], keyframes, 2.0f, smoothLoop: true);
                Assert.Equal(61, frames.Count);

                byte[] encoded = HkxAnimationWriter.EncodeFromBoneFrames(animBytes, editable, frames, dur);
                Assert.True(encoded.Length > 1024);

                var decoded = HkxAnimationReader.Read(encoded, entry, tempDir, logger: null, withMatrices: true);
                Assert.True(decoded.Ok, decoded.Message);
                Assert.Equal(61, decoded.FrameCount);
                Assert.InRange(decoded.Duration, 1.98f, 2.02f);

                // Verify the hop actually lifted the body bone Z at the midpoint frame!
                int bones = decoded.Bones.Count;
                float z0 = decoded.WorldPositions[(0 * bones + bodyIdx) * 3 + 2];
                float zMid = decoded.WorldPositions[(30 * bones + bodyIdx) * 3 + 2];
                Assert.True(MathF.Abs(zMid - z0) > 6f, $"Expected noticeable body hop, got delta {zMid - z0:0.00}");

                // 2) Long multi-block animation (320 frames -> 2 Havok spline blocks!)
                var (longFrames, longDur) = AnimationImporter.EvaluateKeyframes(editable.BoneFrames[0], keyframes, 10.6f, smoothLoop: true);
                Assert.True(longFrames.Count > 260);
                byte[] encodedLong = HkxAnimationWriter.EncodeFromBoneFrames(animBytes, editable, longFrames, longDur);
                var decodedLong = HkxAnimationReader.Read(encodedLong, entry, tempDir);
                Assert.True(decodedLong.Ok, decodedLong.Message);
                Assert.Equal(longFrames.Count, decodedLong.FrameCount);
                Assert.InRange(decodedLong.Duration, 10.5f, 10.7f);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void QuickTweaks_SpeedReverseFreeze_ProducesValidTagfile()
        {
            if (!TryLoadSampleCharAnim(out byte[] animBytes, out string entry, out string tempDir))
                return;
            try
            {
                var editable = HkxAnimationReader.ReadEditable(animBytes, entry, tempDir);
                Assert.True(editable.Ok);

                var (fastFrames, fastDur) = AnimationImporter.ApplyTweaks(
                    editable.BoneFrames, editable.Duration,
                    new AnimationImporter.TweakOptions { Speed = 2f, Reverse = true, SmoothLoop = true });
                Assert.InRange(fastDur, editable.Duration / 2f - 0.1f, editable.Duration / 2f + 0.1f);

                byte[] encodedFast = HkxAnimationWriter.EncodeFromBoneFrames(animBytes, editable, fastFrames, fastDur);
                var checkFast = HkxAnimationReader.Read(encodedFast, entry, tempDir);
                Assert.True(checkFast.Ok, checkFast.Message);

                var (freezeFrames, freezeDur) = AnimationImporter.ApplyTweaks(
                    editable.BoneFrames, editable.Duration,
                    new AnimationImporter.TweakOptions { Freeze = true, FreezeFraction = 0.5f });
                Assert.Equal(2, freezeFrames.Count);
                byte[] encodedFreeze = HkxAnimationWriter.EncodeFromBoneFrames(animBytes, editable, freezeFrames, freezeDur);
                var checkFreeze = HkxAnimationReader.Read(encodedFreeze, entry, tempDir);
                Assert.True(checkFreeze.Ok, checkFreeze.Message);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void ImportBvh_And_BuildStandaloneBa2_WorksEndToEnd()
        {
            if (!TryLoadSampleCharAnim(out byte[] animBytes, out string entry, out string tempDir))
                return;
            try
            {
                var editable = HkxAnimationReader.ReadEditable(animBytes, entry, tempDir);
                Assert.True(editable.Ok);

                string bvhPath = Path.Combine(tempDir, "wave_test.bvh");
                File.WriteAllText(bvhPath, """
                    HIERARCHY
                    ROOT Hips
                    {
                        OFFSET 0 0 0
                        CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
                        JOINT Spine
                        {
                            OFFSET 0 10 0
                            CHANNELS 3 Zrotation Xrotation Yrotation
                            JOINT Head
                            {
                                OFFSET 0 10 0
                                CHANNELS 3 Zrotation Xrotation Yrotation
                                End Site { OFFSET 0 5 0 }
                            }
                            JOINT RightArm
                            {
                                OFFSET -5 8 0
                                CHANNELS 3 Zrotation Xrotation Yrotation
                                End Site { OFFSET -10 0 0 }
                            }
                        }
                    }
                    MOTION
                    Frames: 4
                    Frame Time: 0.0333333
                    0 0 0 0 0 0  0 0 0  0 0 0   0 0 0
                    0 5 0 0 0 0  5 0 0  0 15 0  0 -45 20
                    0 0 0 0 0 0  0 0 0  0 -15 0 0 -65 30
                    0 0 0 0 0 0  0 0 0  0 0 0   0 0 0
                    """);

                var imported = AnimationImporter.ImportFile(bvhPath, editable);
                Assert.True(imported.Ok, imported.Error);
                Assert.True(imported.MatchedBones >= 3, $"Expected >=3 matched bones, got {imported.MatchedBones}");
                Assert.Equal(4, imported.BoneFrames.Count);

                byte[] encoded = HkxAnimationWriter.EncodeFromBoneFrames(animBytes, editable, imported.BoneFrames, imported.Duration);
                var check = HkxAnimationReader.Read(encoded, entry, tempDir);
                Assert.True(check.Ok, check.Message);

                // Pack standalone BA2 mod and verify the entry exists inside the archive!
                string outDir = Path.Combine(tempDir, "out_ba2");
                string ba2Path = AnimationStudioService.BuildStandaloneBa2(encoded, entry, "Test Custom Wave", outDir);
                Assert.True(File.Exists(ba2Path));

                byte[] extracted = BA2Utility.ReadEntryBytes(ba2Path, entry);
                Assert.Equal(encoded.Length, extracted.Length);
                var checkExtracted = HkxAnimationReader.Read(extracted, entry, tempDir);
                Assert.True(checkExtracted.Ok, checkExtracted.Message);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void ImportGlb_RetargetsMixamoBonesCleanly()
        {
            if (!TryLoadSampleCharAnim(out byte[] animBytes, out string entry, out string tempDir))
                return;
            try
            {
                var editable = HkxAnimationReader.ReadEditable(animBytes, entry, tempDir);
                Assert.True(editable.Ok);

                // Build a minimal valid binary GLB containing Mixamo bone names + a 3-keyframe rotation animation
                float[] times = { 0f, 0.5f, 1.0f };
                float[] rots =
                {
                    0f, 0f, 0f, 1f,
                    0f, 0f, 0.3826834f, 0.9238795f,
                    0f, 0f, 0f, 1f
                };
                var bin = new MemoryStream();
                foreach (float t in times) bin.Write(BitConverter.GetBytes(t));
                int rotOffset = (int)bin.Position;
                foreach (float r in rots) bin.Write(BitConverter.GetBytes(r));
                while (bin.Length % 4 != 0) bin.WriteByte(0);
                byte[] binBytes = bin.ToArray();

                string gltfJson = JsonSerializer.Serialize(new
                {
                    asset = new { version = "2.0" },
                    buffers = new[] { new { byteLength = binBytes.Length } },
                    bufferViews = new object[]
                    {
                        new { buffer = 0, byteOffset = 0, byteLength = times.Length * 4 },
                        new { buffer = 0, byteOffset = rotOffset, byteLength = rots.Length * 4 }
                    },
                    accessors = new object[]
                    {
                        new { bufferView = 0, componentType = 5126, count = 3, type = "SCALAR" },
                        new { bufferView = 1, componentType = 5126, count = 3, type = "VEC4" }
                    },
                    nodes = new object[]
                    {
                        new { name = "mixamorig:Hips" },
                        new { name = "mixamorig:Head" },
                        new { name = "mixamorig:RightArm" }
                    },
                    animations = new object[]
                    {
                        new
                        {
                            name = "MixamoWave",
                            samplers = new[] { new { input = 0, output = 1, interpolation = "LINEAR" } },
                            channels = new object[]
                            {
                                new { sampler = 0, target = new { node = 1, path = "rotation" } },
                                new { sampler = 0, target = new { node = 2, path = "rotation" } }
                            }
                        }
                    }
                });

                byte[] jsonBytes = Encoding.UTF8.GetBytes(gltfJson);
                int jsonPad = (4 - (jsonBytes.Length % 4)) % 4;
                var glb = new MemoryStream();
                using (var bw = new BinaryWriter(glb, Encoding.UTF8, leaveOpen: true))
                {
                    int totalLen = 12 + 8 + jsonBytes.Length + jsonPad + 8 + binBytes.Length;
                    bw.Write(0x46546C67u); // "glTF"
                    bw.Write(2u);
                    bw.Write((uint)totalLen);
                    bw.Write((uint)(jsonBytes.Length + jsonPad));
                    bw.Write(0x4E4F534Au); // "JSON"
                    bw.Write(jsonBytes);
                    for (int i = 0; i < jsonPad; i++) bw.Write((byte)0x20);
                    bw.Write((uint)binBytes.Length);
                    bw.Write(0x004E4942u); // "BIN"
                    bw.Write(binBytes);
                }

                string glbPath = Path.Combine(tempDir, "mixamo_wave.glb");
                File.WriteAllBytes(glbPath, glb.ToArray());

                var imported = AnimationImporter.ImportFile(glbPath, editable);
                Assert.True(imported.Ok, imported.Error);
                Assert.True(imported.MatchedBones >= 2);
                Assert.True(imported.BoneFrames.Count >= 20);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void Audit_RealFallout4Packfile_And_DeathclawConversion_IsSmooth()
        {
            string f76AnimBa2 = @"D:\Steam\steamapps\common\Fallout76\Data\SeventySix - Animations.ba2";
            string fo4Dir = @"C:\Users\modded\.gemini\antigravity\brain\6a6c7f57-56c7-42f0-8fab-02448303881a\scratch\fo4_audit";
            if (!File.Exists(f76AnimBa2) || !Directory.Exists(fo4Dir))
                return;

            // 1) Real Fallout 4 hk_2014.1.0-r1 packfile (loose, NO skeleton next to it!) -> Fallout 76 Character TAG0
            string fo4Turn = Path.Combine(fo4Dir, "RifleIdleAltTurnAroundFull_01.hkx");
            string fo4Death = Path.Combine(fo4Dir, "Death1.hkx");
            string looseDir = Path.Combine(Path.GetTempPath(), "f76_fo4_loose_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(looseDir);
            try
            {
                string looseFo4 = Path.Combine(looseDir, "RifleIdleAltTurnAroundFull_01.hkx");
                File.Copy(fo4Turn, looseFo4, true);

                string f76CharEntry = "meshes/actors/character/animations/mt/neutral/idle.hkx";
                var entries = BA2Utility.ListEntries(f76AnimBa2).Entries;
                var charHit = entries.FirstOrDefault(e => e.Path.Replace('\\', '/').Contains("meshes/actors/character/animations/", StringComparison.OrdinalIgnoreCase)
                    && e.Path.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase) && !e.Path.Contains("behavior", StringComparison.OrdinalIgnoreCase));
                if (charHit != null) f76CharEntry = charHit.Path.Replace('\\', '/');

                byte[] f76CharBytes = BA2Utility.ReadEntryBytes(f76AnimBa2, f76CharEntry);
                var f76CharTarget = HkxAnimationReader.ReadEditable(f76CharBytes, f76CharEntry, f76AnimBa2);
                Assert.True(f76CharTarget.Ok, f76CharTarget.Message);

                // Import loose FO4 HKX (no sibling skeleton!) -> must succeed cleanly!
                var impLoose = AnimationImporter.ImportFile(looseFo4, f76CharTarget);
                Assert.True(impLoose.Ok, impLoose.Error);
                Assert.True(impLoose.MatchedBones >= 40, $"Expected >=40 matched bones from loose FO4 HKX, got {impLoose.MatchedBones}");

                byte[] encodedFo4ToF76 = HkxAnimationWriter.EncodeFromBoneFrames(f76CharBytes, f76CharTarget, impLoose.BoneFrames, impLoose.Duration);
                var decFo4Full = HkxAnimationReader.Read(encodedFo4ToF76, f76CharEntry, f76AnimBa2);
                Assert.True(decFo4Full.Ok, decFo4Full.Message);
                Assert.Equal(impLoose.BoneFrames.Count, decFo4Full.FrameCount);
                var decFo4ToF76 = HkxAnimationReader.Read(encodedFo4ToF76, f76CharEntry, f76AnimBa2, _ => { }, withMatrices: true);
                Assert.True(decFo4ToF76.Ok, decFo4ToF76.Message);

                // 2) Real Fallout 4 packfile (Death1.hkx) -> Fallout 76 Deathclaw (cross-species retargeting!)
                string dcIdleEntry = "meshes/actors/deathclaw/animations/deathclaw_idle.hkx";
                byte[] dcIdleBytes = BA2Utility.ReadEntryBytes(f76AnimBa2, dcIdleEntry);
                var dcIdleTarget = HkxAnimationReader.ReadEditable(dcIdleBytes, dcIdleEntry, f76AnimBa2);
                Assert.True(dcIdleTarget.Ok, dcIdleTarget.Message);

                var impFo4OnDc = AnimationImporter.ImportFile(fo4Death, dcIdleTarget);
                Assert.True(impFo4OnDc.Ok, impFo4OnDc.Error);
                Assert.True(impFo4OnDc.MatchedBones >= 15, $"Expected >=15 matched bones retargeting FO4 Human -> F76 Deathclaw, got {impFo4OnDc.MatchedBones}");

                byte[] encodedFo4OnDc = HkxAnimationWriter.EncodeFromBoneFrames(dcIdleBytes, dcIdleTarget, impFo4OnDc.BoneFrames, impFo4OnDc.Duration);
                var decFo4OnDc = HkxAnimationReader.Read(encodedFo4OnDc, dcIdleEntry, f76AnimBa2, _ => { }, withMatrices: true);
                Assert.True(decFo4OnDc.Ok, decFo4OnDc.Message);

                // 3) Real Wild Deathclaw Attack/Taunt -> Camp Pet Deathclaw emote_sitting.hkx (cross-actor Deathclaw -> DeathclawPet!)
                string dcAttackEntry = "meshes/actors/deathclaw/animations/deathclaw_idletaunttwist.hkx";
                string dcPetSitEntry = "meshes/actors/deathclawpet/animations/emote/emote_sitting.hkx";
                byte[] dcAttackBytes = BA2Utility.ReadEntryBytes(f76AnimBa2, dcAttackEntry);
                byte[] dcPetSitBytes = BA2Utility.ReadEntryBytes(f76AnimBa2, dcPetSitEntry);
                var dcPetTarget = HkxAnimationReader.ReadEditable(dcPetSitBytes, dcPetSitEntry, f76AnimBa2);
                Assert.True(dcPetTarget.Ok, dcPetTarget.Message);

                var impDcToPet = AnimationImporter.ImportHkxBytes(dcAttackBytes, dcAttackEntry, f76AnimBa2, dcPetTarget);
                Assert.True(impDcToPet.Ok, impDcToPet.Error);
                Assert.True(impDcToPet.MatchedBones >= 70, $"Expected >=70 matched bones Deathclaw -> DeathclawPet, got {impDcToPet.MatchedBones}");

                byte[] encodedDcToPet = HkxAnimationWriter.EncodeFromBoneFrames(dcPetSitBytes, dcPetTarget, impDcToPet.BoneFrames, impDcToPet.Duration);
                var decDcToPet = HkxAnimationReader.Read(encodedDcToPet, dcPetSitEntry, f76AnimBa2, _ => { }, withMatrices: true);
                Assert.True(decDcToPet.Ok, decDcToPet.Message);
                Assert.Equal(impDcToPet.BoneFrames.Count, decDcToPet.FrameCount);

                // Compare source wild Deathclaw world positions vs converted DeathclawPet world positions!
                var srcDcRead = HkxAnimationReader.Read(dcAttackBytes, dcAttackEntry, f76AnimBa2);
                Assert.True(srcDcRead.Ok);
                int sharedChecked = 0;
                float maxErr = 0f;
                var srcByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < srcDcRead.Bones.Count; i++)
                    if (!string.IsNullOrEmpty(srcDcRead.Bones[i].Name) && !srcByName.ContainsKey(srcDcRead.Bones[i].Name))
                        srcByName[srcDcRead.Bones[i].Name] = i;

                int midFrame = Math.Min(srcDcRead.FrameCount / 2, decDcToPet.FrameCount / 2);
                foreach (string keyBone in new[] { "COM", "Pelvis", "Spine01", "Spine02", "Head", "LArmHand", "RArmHand", "LFoot", "RFoot" })
                {
                    if (!srcByName.TryGetValue(keyBone, out int sb)) continue;
                    int tb = decDcToPet.Bones.FindIndex(b => string.Equals(b.Name, keyBone, StringComparison.OrdinalIgnoreCase));
                    if (tb < 0) continue;
                    int sa = (midFrame * srcDcRead.Bones.Count + sb) * 3;
                    int ta = (midFrame * decDcToPet.Bones.Count + tb) * 3;
                    float dx = srcDcRead.WorldPositions[sa] - decDcToPet.WorldPositions[ta];
                    float dy = srcDcRead.WorldPositions[sa + 1] - decDcToPet.WorldPositions[ta + 1];
                    float dz = srcDcRead.WorldPositions[sa + 2] - decDcToPet.WorldPositions[ta + 2];
                    float err = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (err > maxErr) maxErr = err;
                    sharedChecked++;
                }
                Assert.True(sharedChecked >= 7, $"Expected >=7 key Deathclaw bones compared, got {sharedChecked}");
                Assert.True(maxErr < 2.5f, $"Expected smooth Deathclaw -> DeathclawPet transfer (<2.5u error), got {maxErr:0.00}u");

                // Save visual audit JSON data for rendering side-by-side contact sheets!
                string auditOutDir = Path.Combine(fo4Dir, "results");
                Directory.CreateDirectory(auditOutDir);
                File.WriteAllBytes(Path.Combine(auditOutDir, "fo4_rifle_converted_f76.hkx"), encodedFo4ToF76);
                File.WriteAllBytes(Path.Combine(auditOutDir, "fo4_death1_on_f76_deathclaw.hkx"), encodedFo4OnDc);
                File.WriteAllBytes(Path.Combine(auditOutDir, "deathclaw_taunt_on_pet.hkx"), encodedDcToPet);

                // Dump skeleton frames for visual verification PNGs & interactive viewer
                void DumpFrames(string name, HkxAnimationReader.Result res, string? sourcePath = null)
                {
                    int samples = 13;
                    var framesOut = new List<float[]>();
                    int bc = res.Bones.Count;
                    for (int s = 0; s < samples; s++)
                    {
                        int pf = samples <= 1 ? 0 : (int)Math.Round(s * (double)Math.Max(0, res.FrameCount - 1) / (samples - 1));
                        var arr = new float[bc * 3];
                        Array.Copy(res.WorldPositions, pf * bc * 3, arr, 0, bc * 3);
                        framesOut.Add(arr);
                    }
                    File.WriteAllText(Path.Combine(auditOutDir, name + ".json"), JsonSerializer.Serialize(new
                    {
                        name,
                        sourcePath = sourcePath ?? name,
                        duration = res.Duration,
                        frameCount = res.FrameCount,
                        parents = res.Bones.Select(b => b.Parent).ToArray(),
                        names = res.Bones.Select(b => b.Name).ToArray(),
                        frames = framesOut
                    }));
                }

                var beforeCharRead = HkxAnimationReader.Read(f76CharBytes, f76CharEntry, f76AnimBa2);
                if (beforeCharRead.Ok) DumpFrames("f76_before_char", beforeCharRead, f76CharEntry);
                var srcFo4Read = HkxAnimationReader.Read(File.ReadAllBytes(fo4Turn), fo4Turn, fo4Dir);
                if (srcFo4Read.Ok) DumpFrames("fo4_orig_turn", srcFo4Read, "RifleIdleAltTurnAroundFull_01.hkx");
                DumpFrames("f76_conv_turn", decFo4ToF76, f76CharEntry);

                var beforeDcIdleRead = HkxAnimationReader.Read(dcIdleBytes, dcIdleEntry, f76AnimBa2);
                if (beforeDcIdleRead.Ok) DumpFrames("f76_before_dc_idle", beforeDcIdleRead, dcIdleEntry);
                var srcFo4DeathRead = HkxAnimationReader.Read(File.ReadAllBytes(fo4Death), fo4Death, fo4Dir);
                if (srcFo4DeathRead.Ok) DumpFrames("fo4_orig_death1", srcFo4DeathRead, "Death1.hkx");
                DumpFrames("f76_conv_death1_on_dc", decFo4OnDc, dcIdleEntry);

                var beforePetRead = HkxAnimationReader.Read(dcPetSitBytes, dcPetSitEntry, f76AnimBa2);
                if (beforePetRead.Ok) DumpFrames("f76_before_pet_sit", beforePetRead, dcPetSitEntry);
                DumpFrames("f76_orig_dc_taunt", srcDcRead, dcAttackEntry);
                DumpFrames("f76_conv_dc_taunt_on_pet", decDcToPet, dcPetSitEntry);
            }
            finally
            {
                try { Directory.Delete(looseDir, true); } catch { }
            }
        }

        [Fact]
        public void EvaluateKeyframes_SupportsPerKeyframeEasingCurves()
        {
            var basePose = new List<HkxAnimationReader.QsTransform>
            {
                new() { Tx = 0, Ty = 0, Tz = 0, Rx = 0, Ry = 0, Rz = 0, Rw = 1, Sx = 1, Sy = 1, Sz = 1 }
            };

            // Step easing holds the first pose until the next keyframe.
            var stepKfs = new List<AnimationImporter.KeyframePose>
            {
                new() { Time = 0f, Easing = "step", Bones = new() { new() { BoneIndex = 0, Tz = 0f } } },
                new() { Time = 1f, Easing = "linear", Bones = new() { new() { BoneIndex = 0, Tz = 20f } } }
            };
            var (stepFrames, _) = AnimationImporter.EvaluateKeyframes(basePose, stepKfs, 1f, smoothLoop: false, fps: 30f);
            Assert.Equal(31, stepFrames.Count);
            Assert.InRange(stepFrames[15][0].Tz, -0.001f, 0.001f);
            Assert.InRange(stepFrames[30][0].Tz, 19.99f, 20.01f);

            // Linear easing hits exact midpoint at t = 0.5, while easeIn is lower and easeOut is higher.
            Assert.InRange(AnimationImporter.ApplyEasing(0.5f, "linear"), 0.499f, 0.501f);
            Assert.True(AnimationImporter.ApplyEasing(0.5f, "easeIn") < 0.2f);
            Assert.True(AnimationImporter.ApplyEasing(0.5f, "easeOut") > 0.8f);
            Assert.InRange(AnimationImporter.ApplyEasing(0.5f, "smooth"), 0.499f, 0.501f);
        }

        [Theory]
        [InlineData("meshes/actors/dlc03/angler/animations/idle.hkx", "meshes/actors/dlc03/angler/", "meshes/actors/angler/")]
        [InlineData("meshes/actors/character/_1stperson/animations/idle.hkx", "meshes/actors/character/_1stperson/", "meshes/actors/character/")]
        [InlineData("meshes/actors/turret/rigbqturret/animations/idle.hkx", "meshes/actors/turret/rigbqturret/", "meshes/actors/turret/")]
        [InlineData("meshes/actors/supermutantshield/animations/idle.hkx", "meshes/actors/supermutantshield/", "meshes/actors/supermutant/")]
        [InlineData("meshes/actors/supermutant_rustking/animations/furniture/idle.hkx", "meshes/actors/supermutant_rustking/", "meshes/actors/supermutant/")]
        public void ActorRoots_FindRigFolderThenBaseCreature(string clip, string first, string fallback)
        {
            var roots = HkxAnimationReader.ActorRoots(clip);
            Assert.Equal(first, roots[0]);
            Assert.Contains(fallback, roots);
        }

        [Theory]
        [InlineData("meshes/actors/dlc03/angler/animations/idle.hkx", "angler")]
        [InlineData("meshes/actors/atx/robotdog/animations/idle.hkx", "robotdog")]
        [InlineData("meshes/actors/deathclaw/animations/idle.hkx", "deathclaw")]
        public void ExtractActorId_ListsDlcCreaturesByName(string clip, string id)
        {
            Assert.Equal(id, AnimationStudioService.ExtractActorId(clip));
        }

        [Theory]
        [InlineData("DeathclawCrippleCaps:0", "materials/actors/deathclaw/DeathclawCrippleBlood.BGSM", false)]
        [InlineData("HeadCap01:0", "materials/gore/ExplodedMeatTile.BGSM", false)]
        [InlineData("TeenBloodBugBodyCaps003:1", "x.bgsm", false)]
        [InlineData("RadscorpionNewDirt:0", "RadScorpionDirt.BGSM", false)]
        [InlineData("esp_rim", "", false)]
        [InlineData("Lo-Poly01:0", "materials/gore/ExplodedMeatTileInsect.BGSM", false)]
        [InlineData("DeathclawFX:0", "materials/actors/deathclaw/Deathclaw.BGSM", true)]
        [InlineData("Fur:0", "MegaSloth_fur.BGSM", true)]
        public void IsPreviewShape_DropsGoreCapsAndOverlays(string name, string material, bool keep)
        {
            var shape = new NifMeshReader.Shape { Name = name, Material = material, TextureStatus = "ok" };
            Assert.Equal(keep, HkxAnimationReader.IsPreviewShape(shape));
        }

        [Fact]
        public void IsPreviewShape_DropsUntexturedEffectShells()
        {
            Assert.False(HkxAnimationReader.IsPreviewShape(new NifMeshReader.Shape { Name = "WingFx:0", IsEffect = true, TextureStatus = "no_material" }));
            Assert.True(HkxAnimationReader.IsPreviewShape(new NifMeshReader.Shape { Name = "BloatflySkinny:1", IsEffect = true, TextureStatus = "ok" }));
        }

        [Fact]
        public void ImportUeAnim_GzipMannequin_RetargetsOntoFalloutHuman()
        {
            if (!TryLoadSampleCharAnim(out byte[] animBytes, out string entry, out string tempDir))
                return;
            try
            {
                var editable = HkxAnimationReader.ReadEditable(animBytes, entry, tempDir);
                Assert.True(editable.Ok, editable.Message);

                // Unreal mannequin standing, facing +Y, left side at +X (raw left-handed Unreal space).
                var bones = new List<(string Name, float[] T)>
                {
                    ("root", new[] { 0f, 0f, 0f }), ("pelvis", new[] { 0f, 0f, 92f }),
                    ("spine_01", new[] { 0f, 0f, 8f }), ("spine_02", new[] { 0f, 0f, 8f }), ("spine_03", new[] { 0f, 0f, 8f }),
                    ("spine_04", new[] { 0f, 0f, 8f }), ("spine_05", new[] { 0f, 0f, 8f }), ("neck_01", new[] { 0f, 0f, 10f }),
                    ("neck_02", new[] { 0f, 0f, 4f }), ("head", new[] { 0f, 0f, 6f })
                };
                foreach (var (side, sx) in new[] { ("l", 1f), ("r", -1f) })
                {
                    bones.Add(($"clavicle_{side}", new[] { 4f * sx, 0f, 6f }));
                    bones.Add(($"upperarm_{side}", new[] { 14f * sx, 0f, 0f }));
                    bones.Add(($"lowerarm_{side}", new[] { 0f, 0f, -28f }));
                    bones.Add(($"hand_{side}", new[] { 0f, 0f, -25f }));
                    bones.Add(($"thigh_{side}", new[] { 10f * sx, 0f, -4f }));
                    bones.Add(($"calf_{side}", new[] { 0f, 0f, -42f }));
                    bones.Add(($"foot_{side}", new[] { 0f, 0f, -40f }));
                    bones.Add(($"ball_{side}", new[] { 0f, 12f, -5f }));
                }

                const int frames = 31;
                var tracks = new MemoryStream();
                var tw = new BinaryWriter(tracks);
                void Str(BinaryWriter w, string v) { byte[] b = Encoding.ASCII.GetBytes(v); w.Write(b.Length); w.Write(b); }
                tw.Write(bones.Count);
                foreach (var (name, t) in bones)
                {
                    Str(tw, name);
                    tw.Write(1); tw.Write(0); tw.Write(t[0]); tw.Write(t[1]); tw.Write(t[2]);
                    if (name == "upperarm_l")
                    {
                        // Raise the left arm out to the side over the clip.
                        tw.Write(2);
                        tw.Write(0); tw.Write(0f); tw.Write(0f); tw.Write(0f); tw.Write(1f);
                        tw.Write(frames - 1); tw.Write(0f); tw.Write(-0.70710678f); tw.Write(0f); tw.Write(0.70710678f);
                    }
                    else
                    {
                        tw.Write(1); tw.Write(0); tw.Write(0f); tw.Write(0f); tw.Write(0f); tw.Write(1f);
                    }
                    tw.Write(0);
                }

                var payload = new MemoryStream();
                var pw = new BinaryWriter(payload);
                pw.Write(2);
                Str(pw, "METADATA"); pw.Write(18); pw.Write(frames); pw.Write(30f); pw.Write(new byte[10]);
                Str(pw, "TRACKS"); pw.Write((int)tracks.Length); pw.Write(tracks.ToArray());
                byte[] raw = payload.ToArray();

                var packed = new MemoryStream();
                using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                    gz.Write(raw);
                var file = new MemoryStream();
                var fw = new BinaryWriter(file);
                fw.Write(Encoding.ASCII.GetBytes("UEFORMAT"));
                Str(fw, "UEANIM"); fw.Write((byte)10); Str(fw, "Test_Emote"); Str(fw, "Game/Test_Emote.Test_Emote");
                fw.Write((byte)1); Str(fw, "GZIP"); fw.Write(raw.Length); fw.Write((int)packed.Length); fw.Write(packed.ToArray());

                string path = Path.Combine(tempDir, "Test_Emote.ueanim");
                File.WriteAllBytes(path, file.ToArray());

                var imported = AnimationImporter.ImportFile(path, editable);
                Assert.True(imported.Ok, imported.Error);
                Assert.True(imported.MatchedBones >= 24, $"matched {imported.MatchedBones}");
                Assert.Equal(frames, imported.BoneFrames.Count);

                byte[] encoded = HkxAnimationWriter.EncodeFromBoneFrames(animBytes, editable, imported.BoneFrames, imported.Duration);
                var decoded = HkxAnimationReader.Read(encoded, entry, tempDir);
                Assert.True(decoded.Ok, decoded.Message);
                int nb = decoded.Bones.Count;
                float[] At(int f, string bone)
                {
                    int i = decoded.Bones.FindIndex(b => b.Name == bone);
                    return new[] { decoded.WorldPositions[(f * nb + i) * 3], decoded.WorldPositions[(f * nb + i) * 3 + 1], decoded.WorldPositions[(f * nb + i) * 3 + 2] };
                }
                int last = decoded.FrameCount - 1;
                Assert.InRange(At(0, "LLeg_Foot")[2], -5f, 25f);
                Assert.True(At(0, "LArm_Hand")[0] < 0f, "left hand should be on Fallout's left (-X)");
                Assert.True(At(last, "LArm_Hand")[2] > At(0, "LArm_Hand")[2] + 20f, "left arm should rise");
                Assert.True(At(last, "LArm_Hand")[0] < At(0, "LArm_Hand")[0] - 15f, "left arm should swing outward");
                Assert.InRange(At(last, "RArm_Hand")[2] - At(0, "RArm_Hand")[2], -3f, 3f);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
