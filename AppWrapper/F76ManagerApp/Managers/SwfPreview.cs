using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace F76ManagerApp.Managers
{
    public static partial class SwfPreview
    {
        public const int MaxEdge = 1024;
        public const int MaxScriptChars = 2 * 1024 * 1024;
        public const int MaxStageFrames = 48;
        public const int MaxStagePayloadChars = 4 * 1024 * 1024;

        public sealed class ImageInfo
        {
            public int Id { get; init; }
            public string Name { get; init; } = "";
            public int Width { get; init; }
            public int Height { get; init; }
            public string Format { get; init; } = "";
            public string? DataUrl { get; init; }
        }

        public sealed class ScriptInfo
        {
            public string Name { get; init; } = "";
            public string Text { get; init; } = "";
        }

        public sealed class Result
        {
            public bool Ok { get; init; }
            public string Error { get; init; } = "";
            public int Version { get; init; }
            public int FrameCount { get; init; }
            public float Fps { get; init; }
            public int StageWidth { get; init; }
            public int StageHeight { get; init; }
            public string? StageDataUrl { get; init; }
            public List<string> StageFrames { get; init; } = new();
            public List<ImageInfo> Images { get; init; } = new();
            public List<ScriptInfo> Scripts { get; init; } = new();
            public List<string> Texts { get; init; } = new();
            public List<string> Symbols { get; init; } = new();
            public bool Truncated { get; init; }
        }

        private sealed class ParsedMovie
        {
            public int Version;
            public int FrameCount;
            public float Fps = 12f;
            public int StageTwipsW;
            public int StageTwipsH;
            public byte[]? JpegTables;
            public readonly Dictionary<int, byte[]> Bitmaps = new();
            public readonly Dictionary<int, string> BitmapFormats = new();
            public readonly Dictionary<int, (int W, int H)> BitmapSizes = new();
            public readonly Dictionary<int, string> SymbolNames = new();
            public readonly List<byte[]> AbcBlocks = new();
            public readonly List<byte[]> As2Blocks = new();
            public readonly List<string> Texts = new();
            public readonly List<ShapeRecord> Shapes = new();
            public readonly List<PlaceRecord> Places = new();
            public readonly List<List<PlaceRecord>> RootFrames = new();
            public readonly Dictionary<int, List<List<PlaceRecord>>> Sprites = new();
            public byte[]? BgColor;
        }

        private sealed class ShapeRecord
        {
            public int Id;
            public int Kind;
            public byte[] Data = Array.Empty<byte>();
        }

        private sealed class PlaceRecord
        {
            public int Depth;
            public int CharacterId;
            public bool HasMatrix;
            public float A = 1, B, C, D = 1, Tx, Ty;
            public bool Removed;
        }

        public static Result Read(byte[] file, Action<string>? log = null)
        {
            try
            {
                if (file == null || file.Length < 8)
                    return Fail("not_swf");

                string sig = Encoding.ASCII.GetString(file, 0, 3);
                bool compressedZlib = sig is "CWS" or "CFX";
                bool compressedLzma = sig is "ZWS";
                bool uncompressed = sig is "FWS" or "GFX";
                if (!compressedZlib && !compressedLzma && !uncompressed)
                    return Fail("not_swf");

                byte version = file[3];
                uint fileLength = ReadU32(file, 4);
                byte[] body;
                try
                {
                    body = DecompressBody(file, compressedZlib, compressedLzma, fileLength);
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[SWF] Decompress failed: {ex.Message}");
                    return Fail("swf_decompress");
                }

                var movie = new ParsedMovie { Version = version };
                ParseHeaderAndTags(body, movie, log);
                return BuildResult(movie, log);
            }
            catch (Exception ex)
            {
                log?.Invoke($"[SWF] Preview failed: {ex.Message}");
                return Fail("swf_parse");
            }
        }

        private static Result Fail(string error) => new() { Ok = false, Error = error };

        private static byte[] DecompressBody(byte[] file, bool zlib, bool lzma, uint fileLength)
        {
            if (!zlib && !lzma)
            {
                var raw = new byte[file.Length - 8];
                Buffer.BlockCopy(file, 8, raw, 0, raw.Length);
                return raw;
            }

            if (zlib)
            {
                using var input = new MemoryStream(file, 8, file.Length - 8);
                using var z = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream(fileLength > 8 && fileLength < int.MaxValue ? (int)(fileLength - 8) : 0);
                z.CopyTo(output);
                return output.ToArray();
            }

            // ZWS: UI32 compressed length, 5-byte LZMA props, then payload.
            if (file.Length < 17)
                throw new InvalidDataException("ZWS header too short.");
            int propsOffset = 12;
            byte[] props = new byte[5];
            Buffer.BlockCopy(file, propsOffset, props, 0, 5);
            long uncompressedSize = fileLength > 8 ? fileLength - 8 : -1;
            using var lzmaIn = new MemoryStream(file, 17, file.Length - 17);
            return LzmaDecode(props, lzmaIn, uncompressedSize);
        }

        private static void ParseHeaderAndTags(byte[] body, ParsedMovie movie, Action<string>? log)
        {
            var br = new BitReader(body, 0);
            ReadRect(br, out int xMin, out int xMax, out int yMin, out int yMax);
            movie.StageTwipsW = Math.Max(0, xMax - xMin);
            movie.StageTwipsH = Math.Max(0, yMax - yMin);
            br.Align();
            int rateFixed = br.ReadUI16(); // 8.8 fixed: low byte fraction, high byte integer
            movie.Fps = Math.Clamp((rateFixed & 0xFF) / 256f + (rateFixed >> 8), 1f, 60f);
            movie.FrameCount = br.ReadUI16();

            while (br.RemainingBytes() >= 2)
            {
                int codeAndLength = br.ReadUI16();
                int kind = codeAndLength >> 6;
                int length = codeAndLength & 0x3F;
                if (length == 0x3F)
                {
                    if (br.RemainingBytes() < 4) break;
                    length = br.ReadSI32();
                    if (length < 0) break;
                }
                if (length > br.RemainingBytes()) break;
                byte[] data = br.ReadBytes(length);

                try
                {
                    HandleTag(kind, data, movie);
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[SWF] Tag {kind} skipped: {ex.Message}");
                }

                if (kind == 0) break; // End
            }

            if (movie.RootFrames.Count == 0 && movie.Places.Count > 0)
                movie.RootFrames.Add(SnapshotPlaces(movie.Places));
        }

        private static void HandleTag(int kind, byte[] data, ParsedMovie movie)
        {
            switch (kind)
            {
                case 1: // ShowFrame — snapshot the current display list
                    if (movie.RootFrames.Count < MaxStageFrames)
                        movie.RootFrames.Add(SnapshotPlaces(movie.Places));
                    break;
                case 2:
                case 22:
                case 32:
                case 83: // DefineShape*
                    ReadShape(kind, data, movie);
                    break;
                case 4: // PlaceObject
                    ReadPlaceObject1(data, movie.Places);
                    break;
                case 5: // RemoveObject
                    ReadRemoveObject1(data, movie.Places);
                    break;
                case 6: // DefineBits
                    ReadDefineBits(data, movie);
                    break;
                case 8: // JPEGTables
                    movie.JpegTables = data;
                    break;
                case 9: // SetBackgroundColor
                    if (data.Length >= 3) movie.BgColor = new[] { data[0], data[1], data[2] };
                    break;
                case 11:
                case 33: // DefineText / DefineText2
                    ReadDefineText(data, movie, kind == 33);
                    break;
                case 12: // DoAction
                    movie.As2Blocks.Add(data);
                    break;
                case 20: // DefineBitsLossless
                    ReadLossless(data, movie, withAlpha: false);
                    break;
                case 21: // DefineBitsJPEG2
                    ReadJpeg2(data, movie);
                    break;
                case 26: // PlaceObject2
                    ReadPlaceObject2(data, movie.Places);
                    break;
                case 28: // RemoveObject2
                    ReadRemoveObject2(data, movie.Places);
                    break;
                case 35: // DefineBitsJPEG3
                    ReadJpeg3(data, movie, jpeg4: false);
                    break;
                case 36: // DefineBitsLossless2
                    ReadLossless(data, movie, withAlpha: true);
                    break;
                case 37: // DefineEditText
                    ReadEditText(data, movie);
                    break;
                case 39: // DefineSprite
                    ReadDefineSprite(data, movie);
                    break;
                case 56: // ExportAssets
                    ReadExportAssets(data, movie);
                    break;
                case 59: // DoInitAction
                    if (data.Length > 2)
                    {
                        var action = new byte[data.Length - 2];
                        Buffer.BlockCopy(data, 2, action, 0, action.Length);
                        movie.As2Blocks.Add(action);
                    }
                    break;
                case 70: // PlaceObject3
                    ReadPlaceObject3(data, movie.Places);
                    break;
                case 76: // SymbolClass
                    ReadSymbolClass(data, movie);
                    break;
                case 72: // DoABC (Flash 9 — raw ABC blob)
                    if (data.Length > 0) movie.AbcBlocks.Add(data);
                    break;
                case 82: // DoABC2
                    ReadDoAbc(data, movie);
                    break;
                case 90: // DefineBitsJPEG4
                    ReadJpeg3(data, movie, jpeg4: true);
                    break;
            }
        }

        private static void ReadShape(int kind, byte[] data, ParsedMovie movie)
        {
            if (data.Length < 2) return;
            int id = data[0] | (data[1] << 8);
            movie.Shapes.Add(new ShapeRecord { Id = id, Kind = kind, Data = data });
        }

        private static void ReadDefineSprite(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 4) return;
            int spriteId = data[0] | (data[1] << 8);
            var places = new List<PlaceRecord>();
            var frames = new List<List<PlaceRecord>>();
            var br = new BitReader(data, 4); // skip SpriteID + FrameCount
            while (br.RemainingBytes() >= 2)
            {
                int codeAndLength = br.ReadUI16();
                int kind = codeAndLength >> 6;
                int length = codeAndLength & 0x3F;
                if (length == 0x3F)
                {
                    if (br.RemainingBytes() < 4) break;
                    length = br.ReadSI32();
                    if (length < 0) break;
                }
                if (length > br.RemainingBytes()) break;
                byte[] tagData = br.ReadBytes(length);
                try
                {
                    switch (kind)
                    {
                        case 0: // End
                            goto spriteDone;
                        case 1: // ShowFrame
                            if (frames.Count < MaxStageFrames)
                                frames.Add(SnapshotPlaces(places));
                            break;
                        case 4:
                            ReadPlaceObject1(tagData, places);
                            break;
                        case 5:
                            ReadRemoveObject1(tagData, places);
                            break;
                        case 26:
                            ReadPlaceObject2(tagData, places);
                            break;
                        case 28:
                            ReadRemoveObject2(tagData, places);
                            break;
                        case 70:
                            ReadPlaceObject3(tagData, places);
                            break;
                    }
                }
                catch
                {
                    // keep reading remaining sprite tags
                }
            }
        spriteDone:
            if (frames.Count == 0 && places.Count > 0)
                frames.Add(SnapshotPlaces(places));
            if (frames.Count > 0)
                movie.Sprites[spriteId] = frames;
        }

        private static PlaceRecord ClonePlace(PlaceRecord src) => new()
        {
            Depth = src.Depth,
            CharacterId = src.CharacterId,
            HasMatrix = src.HasMatrix,
            A = src.A,
            B = src.B,
            C = src.C,
            D = src.D,
            Tx = src.Tx,
            Ty = src.Ty,
            Removed = src.Removed
        };

        private static List<PlaceRecord> SnapshotPlaces(List<PlaceRecord> working)
        {
            var active = new SortedDictionary<int, PlaceRecord>();
            foreach (PlaceRecord place in working)
            {
                if (place.Removed)
                {
                    active.Remove(place.Depth);
                    continue;
                }
                active[place.Depth] = ClonePlace(place);
            }
            return new List<PlaceRecord>(active.Values);
        }

        private static void ReadPlaceObject1(byte[] data, List<PlaceRecord> places)
        {
            if (data.Length < 4) return;
            int charId = data[0] | (data[1] << 8);
            int depth = data[2] | (data[3] << 8);
            var place = new PlaceRecord { CharacterId = charId, Depth = depth };
            if (data.Length > 4)
            {
                var br = new BitReader(data, 4);
                ReadMatrix(br, place);
            }
            UpsertPlace(places, place);
        }

        private static void ReadRemoveObject1(byte[] data, List<PlaceRecord> places)
        {
            if (data.Length < 4) return;
            int depth = data[2] | (data[3] << 8);
            places.Add(new PlaceRecord { Depth = depth, Removed = true });
        }

        private static void ReadRemoveObject2(byte[] data, List<PlaceRecord> places)
        {
            if (data.Length < 2) return;
            int depth = data[0] | (data[1] << 8);
            places.Add(new PlaceRecord { Depth = depth, Removed = true });
        }

        private static void ReadPlaceObject2(byte[] data, List<PlaceRecord> places)
        {
            if (data.Length < 3) return;
            var br = new BitReader(data, 0);
            bool placeFlagHasClipActions = br.ReadBit();
            bool placeFlagHasClipDepth = br.ReadBit();
            bool placeFlagHasName = br.ReadBit();
            bool placeFlagHasRatio = br.ReadBit();
            bool placeFlagHasColorTransform = br.ReadBit();
            bool placeFlagHasMatrix = br.ReadBit();
            bool placeFlagHasCharacter = br.ReadBit();
            bool placeFlagMove = br.ReadBit();
            br.Align();
            int depth = br.ReadUI16();
            var place = new PlaceRecord { Depth = depth };
            if (placeFlagHasCharacter) place.CharacterId = br.ReadUI16();
            if (placeFlagHasMatrix) ReadMatrix(br, place);
            // Remaining fields ignored for stage preview.
            _ = placeFlagHasClipActions;
            _ = placeFlagHasClipDepth;
            _ = placeFlagHasName;
            _ = placeFlagHasRatio;
            _ = placeFlagHasColorTransform;
            _ = placeFlagMove;
            UpsertPlace(places, place);
        }

        private static void ReadPlaceObject3(byte[] data, List<PlaceRecord> places)
        {
            if (data.Length < 3) return;
            var br = new BitReader(data, 0);
            bool placeFlagHasClipActions = br.ReadBit();
            bool placeFlagHasClipDepth = br.ReadBit();
            bool placeFlagHasName = br.ReadBit();
            bool placeFlagHasRatio = br.ReadBit();
            bool placeFlagHasColorTransform = br.ReadBit();
            bool placeFlagHasMatrix = br.ReadBit();
            bool placeFlagHasCharacter = br.ReadBit();
            bool placeFlagMove = br.ReadBit();
            br.ReadBit(); // reserved
            bool placeFlagOpaqueBackground = br.ReadBit();
            bool placeFlagHasVisible = br.ReadBit();
            bool placeFlagHasImage = br.ReadBit();
            bool placeFlagHasClassName = br.ReadBit();
            bool placeFlagHasCacheAsBitmap = br.ReadBit();
            bool placeFlagHasBlendMode = br.ReadBit();
            bool placeFlagHasFilterList = br.ReadBit();
            br.Align();
            int depth = br.ReadUI16();
            var place = new PlaceRecord { Depth = depth };
            if (placeFlagHasClassName || (placeFlagHasImage && placeFlagHasCharacter))
                SkipString(br);
            if (placeFlagHasCharacter) place.CharacterId = br.ReadUI16();
            if (placeFlagHasMatrix) ReadMatrix(br, place);
            _ = placeFlagHasClipActions;
            _ = placeFlagHasClipDepth;
            _ = placeFlagHasName;
            _ = placeFlagHasRatio;
            _ = placeFlagHasColorTransform;
            _ = placeFlagMove;
            _ = placeFlagOpaqueBackground;
            _ = placeFlagHasVisible;
            _ = placeFlagHasImage;
            _ = placeFlagHasCacheAsBitmap;
            _ = placeFlagHasBlendMode;
            _ = placeFlagHasFilterList;
            UpsertPlace(places, place);
        }

        private static void UpsertPlace(List<PlaceRecord> places, PlaceRecord place)
        {
            for (int i = places.Count - 1; i >= 0; i--)
            {
                if (places[i].Depth == place.Depth && !places[i].Removed)
                {
                    if (place.CharacterId == 0) place.CharacterId = places[i].CharacterId;
                    if (!place.HasMatrix && places[i].HasMatrix)
                    {
                        place.HasMatrix = true;
                        place.A = places[i].A;
                        place.B = places[i].B;
                        place.C = places[i].C;
                        place.D = places[i].D;
                        place.Tx = places[i].Tx;
                        place.Ty = places[i].Ty;
                    }
                    places[i] = place;
                    return;
                }
            }
            places.Add(place);
        }

        private static void ReadMatrix(BitReader br, PlaceRecord place)
        {
            place.HasMatrix = true;
            br.Align();
            bool hasScale = br.ReadBit();
            if (hasScale)
            {
                int nBits = br.ReadUB(5);
                place.A = br.ReadFB(nBits);
                place.D = br.ReadFB(nBits);
            }
            bool hasRotate = br.ReadBit();
            if (hasRotate)
            {
                int nBits = br.ReadUB(5);
                place.B = br.ReadFB(nBits);
                place.C = br.ReadFB(nBits);
            }
            int nTranslate = br.ReadUB(5);
            place.Tx = br.ReadSB(nTranslate);
            place.Ty = br.ReadSB(nTranslate);
            br.Align();
        }

        private static void ReadExportAssets(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 2) return;
            var br = new BitReader(data, 0);
            int count = br.ReadUI16();
            for (int i = 0; i < count && br.RemainingBytes() > 0; i++)
            {
                int id = br.ReadUI16();
                string name = ReadString(br);
                if (!string.IsNullOrWhiteSpace(name))
                    movie.SymbolNames[id] = name;
            }
        }

        private static void ReadSymbolClass(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 2) return;
            var br = new BitReader(data, 0);
            int count = br.ReadUI16();
            for (int i = 0; i < count && br.RemainingBytes() > 0; i++)
            {
                int id = br.ReadUI16();
                string name = ReadString(br);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    movie.SymbolNames[id] = name;
                }
            }
        }

        private static void ReadDoAbc(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 4) return;
            // flags UI32 + name STRING + ABCData
            int offset = 4;
            while (offset < data.Length && data[offset] != 0) offset++;
            if (offset < data.Length) offset++; // skip NUL
            if (offset >= data.Length) return;
            var abc = new byte[data.Length - offset];
            Buffer.BlockCopy(data, offset, abc, 0, abc.Length);
            movie.AbcBlocks.Add(abc);
        }

        private static void ReadDefineText(byte[] data, ParsedMovie movie, bool text2)
        {
            if (data.Length < 2) return;
            var br = new BitReader(data, 2);
            ReadRect(br, out _, out _, out _, out _);
            br.Align();
            // Matrix
            var dummy = new PlaceRecord();
            ReadMatrix(br, dummy);
            int glyphBits = br.ReadUI8();
            int advBits = br.ReadUI8();
            _ = text2;
            while (br.RemainingBits() >= 8)
            {
                byte first = (byte)br.PeekUB(8);
                if (first == 0)
                {
                    br.ReadUI8();
                    break;
                }
                bool styleFlagsHasFont = (first & 0x08) != 0;
                bool styleFlagsHasColor = (first & 0x04) != 0;
                bool styleFlagsHasYOffset = (first & 0x02) != 0;
                bool styleFlagsHasXOffset = (first & 0x01) != 0;
                br.ReadUI8();
                if (styleFlagsHasFont) br.ReadUI16();
                if (styleFlagsHasColor)
                {
                    br.ReadUI8(); br.ReadUI8(); br.ReadUI8();
                    if (text2) br.ReadUI8();
                }
                if (styleFlagsHasXOffset) br.ReadSI16();
                if (styleFlagsHasYOffset) br.ReadSI16();
                if (styleFlagsHasFont) br.ReadUI16();
                int glyphCount = br.ReadUI8();
                for (int i = 0; i < glyphCount; i++)
                {
                    br.ReadUB(glyphBits);
                    br.ReadSB(advBits);
                }
                br.Align();
            }
        }

        private static void ReadEditText(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 2) return;
            var br = new BitReader(data, 2);
            ReadRect(br, out _, out _, out _, out _);
            br.Align();
            bool hasText = br.ReadBit();
            br.ReadBit(); // wordWrap
            br.ReadBit(); // multiline
            br.ReadBit(); // password
            br.ReadBit(); // readOnly
            bool hasColor = br.ReadBit();
            bool hasMaxLength = br.ReadBit();
            bool hasFont = br.ReadBit();
            br.ReadBit(); // fontClass
            br.ReadBit(); // autoSize
            bool hasLayout = br.ReadBit();
            br.ReadBit(); // noSelect
            br.ReadBit(); // border
            br.ReadBit(); // wasStatic
            br.ReadBit(); // html
            br.ReadBit(); // useOutlines
            br.Align();
            if (hasFont)
            {
                br.ReadUI16();
                br.ReadUI16();
            }
            if (hasColor)
            {
                br.ReadUI8(); br.ReadUI8(); br.ReadUI8(); br.ReadUI8();
            }
            if (hasMaxLength) br.ReadUI16();
            if (hasLayout)
            {
                br.ReadUI8();
                br.ReadUI16();
                br.ReadUI16();
                br.ReadUI16();
            }
            string varName = ReadString(br);
            if (!string.IsNullOrWhiteSpace(varName))
                movie.Texts.Add(varName);
            if (hasText)
            {
                string initial = ReadString(br);
                if (!string.IsNullOrWhiteSpace(initial))
                    movie.Texts.Add(StripHtml(initial));
            }
        }

        private static string StripHtml(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('<') < 0) return s;
            var sb = new StringBuilder(s.Length);
            bool inTag = false;
            foreach (char c in s)
            {
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (!inTag) sb.Append(c);
            }
            return sb.ToString();
        }

        private static void SkipString(BitReader br)
        {
            while (br.RemainingBytes() > 0)
            {
                if (br.ReadUI8() == 0) break;
            }
        }

        private static string ReadString(BitReader br)
        {
            var sb = new StringBuilder();
            while (br.RemainingBytes() > 0)
            {
                byte b = (byte)br.ReadUI8();
                if (b == 0) break;
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        private static void ReadRect(BitReader br, out int xMin, out int xMax, out int yMin, out int yMax)
        {
            br.Align();
            int nBits = br.ReadUB(5);
            xMin = br.ReadSB(nBits);
            xMax = br.ReadSB(nBits);
            yMin = br.ReadSB(nBits);
            yMax = br.ReadSB(nBits);
        }

        private static uint ReadU32(byte[] file, int offset)
        {
            return (uint)(file[offset] | (file[offset + 1] << 8) | (file[offset + 2] << 16) | (file[offset + 3] << 24));
        }

        private sealed class BitReader
        {
            private readonly byte[] _data;
            private int _bytePos;
            private int _bitPos;

            public BitReader(byte[] data, int offset)
            {
                _data = data;
                _bytePos = offset;
                _bitPos = 0;
            }

            public int RemainingBytes() => Math.Max(0, _data.Length - _bytePos - (_bitPos > 0 ? 1 : 0));
            public int RemainingBits() => Math.Max(0, (_data.Length - _bytePos) * 8 - _bitPos);

            public void Align()
            {
                if (_bitPos != 0)
                {
                    _bitPos = 0;
                    _bytePos++;
                }
            }

            public bool ReadBit()
            {
                if (_bytePos >= _data.Length) return false;
                bool bit = ((_data[_bytePos] >> (7 - _bitPos)) & 1) != 0;
                _bitPos++;
                if (_bitPos == 8) { _bitPos = 0; _bytePos++; }
                return bit;
            }

            public int ReadUB(int nBits)
            {
                int v = 0;
                for (int i = 0; i < nBits; i++)
                    v = (v << 1) | (ReadBit() ? 1 : 0);
                return v;
            }

            public int PeekUB(int nBits)
            {
                int saveByte = _bytePos, saveBit = _bitPos;
                int v = ReadUB(nBits);
                _bytePos = saveByte;
                _bitPos = saveBit;
                return v;
            }

            public int ReadSB(int nBits)
            {
                if (nBits == 0) return 0;
                int v = ReadUB(nBits);
                int shift = 32 - nBits;
                return (v << shift) >> shift;
            }

            public float ReadFB(int nBits)
            {
                return ReadSB(nBits) / 65536f;
            }

            public int ReadUI8()
            {
                Align();
                if (_bytePos >= _data.Length) return 0;
                return _data[_bytePos++];
            }

            public int ReadUI16()
            {
                Align();
                if (_bytePos + 1 >= _data.Length) return 0;
                int v = _data[_bytePos] | (_data[_bytePos + 1] << 8);
                _bytePos += 2;
                return v;
            }

            public int ReadSI16()
            {
                int v = ReadUI16();
                return (short)v;
            }

            public int ReadSI32()
            {
                Align();
                if (_bytePos + 3 >= _data.Length) return 0;
                int v = _data[_bytePos] | (_data[_bytePos + 1] << 8) | (_data[_bytePos + 2] << 16) | (_data[_bytePos + 3] << 24);
                _bytePos += 4;
                return v;
            }

            public byte[] ReadBytes(int count)
            {
                Align();
                count = Math.Min(count, Math.Max(0, _data.Length - _bytePos));
                var buf = new byte[count];
                Buffer.BlockCopy(_data, _bytePos, buf, 0, count);
                _bytePos += count;
                return buf;
            }
        }
    }
}
