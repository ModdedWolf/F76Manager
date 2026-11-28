using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace F76ManagerApp.Managers
{
    public static partial class SwfPreview
    {
        private sealed class ShapeDraw
        {
            public string Path = "";
            public string Fill = "#c8c8c8";
            public float Opacity = 0.9f;
        }

        private static List<string> BuildStageFrames(ParsedMovie movie, List<ImageInfo> images, Action<string>? log)
        {
            var frames = new List<string>();
            int clipLength = ResolveClipLength(movie);
            if (clipLength <= 0) return frames;

            int payloadChars = 0;
            for (int i = 0; i < clipLength; i++)
            {
                string? dataUrl = BuildStageSvgAtFrame(movie, images, i);
                if (string.IsNullOrEmpty(dataUrl))
                {
                    if (i == 0) break;
                    log?.Invoke($"[SWF] Stage frame {i} skipped (too large or empty).");
                    break;
                }
                payloadChars += dataUrl.Length;
                if (payloadChars > MaxStagePayloadChars && frames.Count > 0)
                {
                    log?.Invoke($"[SWF] Stage frames truncated at {frames.Count} (payload limit).");
                    break;
                }
                frames.Add(dataUrl);
            }
            return frames;
        }

        private static int ResolveClipLength(ParsedMovie movie)
        {
            int length = movie.RootFrames.Count;
            var placedIds = new HashSet<int>();
            foreach (List<PlaceRecord> frame in movie.RootFrames)
            {
                foreach (PlaceRecord place in frame)
                {
                    if (place.CharacterId != 0)
                        placedIds.Add(place.CharacterId);
                }
            }
            foreach (int id in placedIds)
            {
                if (movie.Sprites.TryGetValue(id, out List<List<PlaceRecord>>? spriteFrames)
                    && spriteFrames.Count > length)
                {
                    length = spriteFrames.Count;
                }
            }
            if (length <= 0 && movie.Places.Count > 0)
                length = 1;
            return Math.Min(MaxStageFrames, length);
        }

        private static string? BuildStageSvgAtFrame(ParsedMovie movie, List<ImageInfo> images, int frameIndex)
        {
            int stageW = Math.Max(1, movie.StageTwipsW / 20);
            int stageH = Math.Max(1, movie.StageTwipsH / 20);
            if (stageW > 4096 || stageH > 4096)
            {
                float scale = 1024f / Math.Max(stageW, stageH);
                stageW = Math.Max(1, (int)(stageW * scale));
                stageH = Math.Max(1, (int)(stageH * scale));
            }

            var imageById = new Dictionary<int, ImageInfo>();
            foreach (ImageInfo img in images)
                imageById[img.Id] = img;

            var shapeById = new Dictionary<int, ShapeRecord>();
            foreach (ShapeRecord shape in movie.Shapes)
                shapeById[shape.Id] = shape;

            string bg = "#000000";
            if (movie.BgColor != null && movie.BgColor.Length >= 3)
                bg = $"#{movie.BgColor[0]:X2}{movie.BgColor[1]:X2}{movie.BgColor[2]:X2}";

            List<PlaceRecord> rootPlaces;
            if (movie.RootFrames.Count > 0)
            {
                int rootIdx = Math.Min(frameIndex, movie.RootFrames.Count - 1);
                rootPlaces = movie.RootFrames[rootIdx];
            }
            else
            {
                rootPlaces = SnapshotPlaces(movie.Places);
            }

            var sb = new StringBuilder(8192);
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" ");
            sb.Append(CultureInfo.InvariantCulture, $"width=\"{stageW}\" height=\"{stageH}\" ");
            sb.Append(CultureInfo.InvariantCulture, $"viewBox=\"0 0 {stageW} {stageH}\">");
            sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"100%\" height=\"100%\" fill=\"{bg}\"/>");

            int drawn = 0;
            const int maxDraw = 400;
            DrawDisplayList(sb, rootPlaces, movie, imageById, shapeById, parentTransform: "",
                depth: 0, frameIndex, ref drawn, maxDraw);

            sb.Append("</svg>");
            string svg = sb.ToString();
            if (svg.Length > 2_000_000)
                return null;
            return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
        }

        private static void DrawDisplayList(
            StringBuilder sb,
            List<PlaceRecord> places,
            ParsedMovie movie,
            Dictionary<int, ImageInfo> imageById,
            Dictionary<int, ShapeRecord> shapeById,
            string parentTransform,
            int depth,
            int frameIndex,
            ref int drawn,
            int maxDraw)
        {
            if (depth > 8 || drawn >= maxDraw) return;

            var active = new SortedDictionary<int, PlaceRecord>();
            foreach (PlaceRecord place in places)
            {
                if (place.Removed)
                {
                    active.Remove(place.Depth);
                    continue;
                }
                active[place.Depth] = place;
            }

            foreach (PlaceRecord place in active.Values)
            {
                if (drawn >= maxDraw) break;
                if (place.CharacterId == 0) continue;

                string local = MatrixToSvg(place, twipsToPx: true);
                string transform = CombineTransforms(parentTransform, local);

                if (imageById.TryGetValue(place.CharacterId, out ImageInfo? img) && !string.IsNullOrEmpty(img.DataUrl))
                {
                    int w = img.Width > 0 ? img.Width : 32;
                    int h = img.Height > 0 ? img.Height : 32;
                    string href = HtmlEncode(img.DataUrl);
                    sb.Append("<g");
                    if (!string.IsNullOrEmpty(transform))
                        sb.Append(CultureInfo.InvariantCulture, $" transform=\"{transform}\"");
                    sb.Append(">");
                    sb.Append(CultureInfo.InvariantCulture, $"<image width=\"{w}\" height=\"{h}\" href=\"{href}\" xlink:href=\"{href}\"/>");
                    sb.Append("</g>");
                    drawn++;
                    continue;
                }

                if (shapeById.TryGetValue(place.CharacterId, out ShapeRecord? shape))
                {
                    ShapeDraw? draw = TryShapeToSvg(shape);
                    if (draw == null || string.IsNullOrEmpty(draw.Path)) continue;
                    sb.Append("<g");
                    if (!string.IsNullOrEmpty(transform))
                        sb.Append(CultureInfo.InvariantCulture, $" transform=\"{transform}\"");
                    sb.Append(">");
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<path d=\"{draw.Path}\" fill=\"{draw.Fill}\" fill-opacity=\"{draw.Opacity.ToString(CultureInfo.InvariantCulture)}\"/>");
                    sb.Append("</g>");
                    drawn++;
                    continue;
                }

                if (movie.Sprites.TryGetValue(place.CharacterId, out List<List<PlaceRecord>>? spriteFrames)
                    && spriteFrames.Count > 0)
                {
                    int spriteIdx = Math.Min(frameIndex, spriteFrames.Count - 1);
                    DrawDisplayList(sb, spriteFrames[spriteIdx], movie, imageById, shapeById, transform,
                        depth + 1, frameIndex, ref drawn, maxDraw);
                }
            }
        }

        private static string CombineTransforms(string parent, string local)
        {
            if (string.IsNullOrEmpty(parent)) return local;
            if (string.IsNullOrEmpty(local)) return parent;
            return parent + " " + local;
        }

        private static string HtmlEncode(string value)
        {
            return value
                .Replace("&", "&amp;", StringComparison.Ordinal)
                .Replace("\"", "&quot;", StringComparison.Ordinal)
                .Replace("<", "&lt;", StringComparison.Ordinal);
        }

        private static string MatrixToSvg(PlaceRecord place, bool twipsToPx)
        {
            if (!place.HasMatrix)
                return "";
            float scale = twipsToPx ? 1f / 20f : 1f;
            float a = place.A;
            float b = place.B;
            float c = place.C;
            float d = place.D;
            float e = place.Tx * scale;
            float f = place.Ty * scale;
            return string.Create(CultureInfo.InvariantCulture,
                $"matrix({a},{b},{c},{d},{e},{f})");
        }

        /// <summary>
        /// Best-effort shape path with solid fill color. Returns null when the shape cannot be read.
        /// </summary>
        private static ShapeDraw? TryShapeToSvg(ShapeRecord shape)
        {
            try
            {
                if (shape.Data.Length < 4) return null;
                var br = new BitReader(shape.Data, 2);
                ReadRect(br, out _, out _, out _, out _);
                br.Align();

                if (!ReadShapeStyles(br, shape.Kind, out int fillBits, out int lineBits, out string fillColor, out float fillOpacity))
                    return null;

                var sb = new StringBuilder();
                float x = 0, y = 0;
                bool started = false;
                int edges = 0;
                const int maxEdges = 2000;

                while (br.RemainingBits() >= 1 && edges < maxEdges)
                {
                    bool edgeFlag = br.ReadBit();
                    if (!edgeFlag)
                    {
                        int stateNewStyles = br.ReadUB(1);
                        int stateLineStyle = br.ReadUB(1);
                        int stateFillStyle1 = br.ReadUB(1);
                        int stateFillStyle0 = br.ReadUB(1);
                        int stateMoveTo = br.ReadUB(1);
                        if (stateNewStyles == 0 && stateLineStyle == 0 && stateFillStyle1 == 0
                            && stateFillStyle0 == 0 && stateMoveTo == 0)
                            break; // EndShape

                        if (stateMoveTo != 0)
                        {
                            int moveBits = br.ReadUB(5);
                            int dx = br.ReadSB(moveBits);
                            int dy = br.ReadSB(moveBits);
                            x = dx / 20f;
                            y = dy / 20f;
                            sb.Append(CultureInfo.InvariantCulture, $"M{x},{y} ");
                            started = true;
                        }
                        if (stateFillStyle0 != 0) br.ReadUB(fillBits);
                        if (stateFillStyle1 != 0) br.ReadUB(fillBits);
                        if (stateLineStyle != 0) br.ReadUB(lineBits);
                        if (stateNewStyles != 0)
                        {
                            if (!ReadShapeStyles(br, shape.Kind, out fillBits, out lineBits, out string nextFill, out float nextOpacity))
                                break;
                            if (fillColor == "#c8c8c8" && nextFill != "#c8c8c8")
                            {
                                fillColor = nextFill;
                                fillOpacity = nextOpacity;
                            }
                        }
                        continue;
                    }

                    bool straight = br.ReadBit();
                    int numBits = br.ReadUB(4) + 2;
                    if (straight)
                    {
                        bool general = br.ReadBit();
                        int dx, dy;
                        if (general)
                        {
                            dx = br.ReadSB(numBits);
                            dy = br.ReadSB(numBits);
                        }
                        else
                        {
                            bool vert = br.ReadBit();
                            if (vert) { dx = 0; dy = br.ReadSB(numBits); }
                            else { dx = br.ReadSB(numBits); dy = 0; }
                        }
                        x += dx / 20f;
                        y += dy / 20f;
                        if (!started) { sb.Append(CultureInfo.InvariantCulture, $"M{x},{y} "); started = true; }
                        else sb.Append(CultureInfo.InvariantCulture, $"L{x},{y} ");
                    }
                    else
                    {
                        int cdx = br.ReadSB(numBits);
                        int cdy = br.ReadSB(numBits);
                        int adx = br.ReadSB(numBits);
                        int ady = br.ReadSB(numBits);
                        float cx = x + cdx / 20f;
                        float cy = y + cdy / 20f;
                        x = cx + adx / 20f;
                        y = cy + ady / 20f;
                        if (!started) { sb.Append(CultureInfo.InvariantCulture, $"M{cx},{cy} "); started = true; }
                        sb.Append(CultureInfo.InvariantCulture, $"Q{cx},{cy} {x},{y} ");
                    }
                    edges++;
                }

                if (sb.Length == 0) return null;
                return new ShapeDraw
                {
                    Path = sb.ToString().Trim(),
                    Fill = fillColor,
                    Opacity = fillOpacity
                };
            }
            catch
            {
                return null;
            }
        }

        private static bool ReadShapeStyles(BitReader br, int shapeKind, out int fillBits, out int lineBits,
            out string fillColor, out float fillOpacity)
        {
            fillBits = lineBits = 0;
            fillColor = "#c8c8c8";
            fillOpacity = 0.9f;
            try
            {
                int fillStyleCount = br.ReadUI8();
                if (fillStyleCount == 0xFF) fillStyleCount = br.ReadUI16();
                bool haveSolid = false;
                for (int i = 0; i < fillStyleCount; i++)
                {
                    if (!ReadFillStyle(br, shapeKind, out string color, out float opacity)) return false;
                    if (!haveSolid && color != null)
                    {
                        fillColor = color;
                        fillOpacity = opacity;
                        haveSolid = true;
                    }
                }

                int lineStyleCount = br.ReadUI8();
                if (lineStyleCount == 0xFF) lineStyleCount = br.ReadUI16();
                for (int i = 0; i < lineStyleCount; i++)
                {
                    if (!SkipLineStyle(br, shapeKind)) return false;
                }

                fillBits = br.ReadUB(4);
                lineBits = br.ReadUB(4);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool ReadFillStyle(BitReader br, int shapeKind, out string? color, out float opacity)
        {
            color = null;
            opacity = 1f;
            int type = br.ReadUI8();
            if (type == 0x00) // solid
            {
                int r = br.ReadUI8();
                int g = br.ReadUI8();
                int b = br.ReadUI8();
                int a = shapeKind is 32 or 83 ? br.ReadUI8() : 255;
                color = $"#{r:X2}{g:X2}{b:X2}";
                opacity = Math.Clamp(a / 255f, 0.05f, 1f);
                return true;
            }
            if (type is 0x10 or 0x12 or 0x13) // gradient
            {
                var dummy = new PlaceRecord();
                ReadMatrix(br, dummy);
                int spread = br.ReadUB(2);
                int interp = br.ReadUB(2);
                int count = br.ReadUB(4);
                _ = spread; _ = interp;
                for (int i = 0; i < count; i++)
                {
                    br.ReadUI8();
                    int r = br.ReadUI8();
                    int g = br.ReadUI8();
                    int b = br.ReadUI8();
                    int a = shapeKind is 32 or 83 ? br.ReadUI8() : 255;
                    if (color == null)
                    {
                        color = $"#{r:X2}{g:X2}{b:X2}";
                        opacity = Math.Clamp(a / 255f, 0.05f, 1f);
                    }
                }
                if (type == 0x13) br.ReadSI16(); // focal point
                return true;
            }
            if (type is 0x40 or 0x41 or 0x42 or 0x43) // bitmap
            {
                br.ReadUI16();
                var dummy = new PlaceRecord();
                ReadMatrix(br, dummy);
                color = "#a0a0a0";
                opacity = 0.75f;
                return true;
            }
            return false;
        }

        private static bool SkipLineStyle(BitReader br, int shapeKind)
        {
            if (shapeKind == 83) // DefineShape4 LINESTYLE2
            {
                br.ReadUI16(); // width
                br.ReadUB(2); // startCap
                int join = br.ReadUB(2);
                bool hasFill = br.ReadBit();
                br.ReadBit(); // noHScale
                br.ReadBit(); // noVScale
                br.ReadBit(); // pixelHinting
                br.ReadUB(5); // reserved
                br.ReadBit(); // noClose
                br.ReadUB(2); // endCap
                if (join == 2) br.ReadUI16(); // miter
                if (hasFill)
                {
                    if (!ReadFillStyle(br, shapeKind, out _, out _)) return false;
                }
                else
                {
                    br.ReadUI8(); br.ReadUI8(); br.ReadUI8(); br.ReadUI8();
                }
                return true;
            }

            br.ReadUI16(); // width
            br.ReadUI8(); br.ReadUI8(); br.ReadUI8();
            if (shapeKind is 32 or 83) br.ReadUI8();
            return true;
        }
    }
}
