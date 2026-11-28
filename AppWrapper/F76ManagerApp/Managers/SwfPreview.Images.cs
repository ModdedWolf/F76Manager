using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using SevenZip.Compression.LZMA;

namespace F76ManagerApp.Managers
{
    public static partial class SwfPreview
    {
        private static void ReadDefineBits(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 2) return;
            int id = data[0] | (data[1] << 8);
            var jpeg = new byte[data.Length - 2];
            Buffer.BlockCopy(data, 2, jpeg, 0, jpeg.Length);
            movie.Bitmaps[id] = jpeg;
            movie.BitmapFormats[id] = "JPEG";
        }

        private static void ReadJpeg2(byte[] data, ParsedMovie movie)
        {
            if (data.Length < 2) return;
            int id = data[0] | (data[1] << 8);
            var image = new byte[data.Length - 2];
            Buffer.BlockCopy(data, 2, image, 0, image.Length);
            movie.Bitmaps[id] = image;
            movie.BitmapFormats[id] = DetectImageFormat(image);
        }

        private static void ReadJpeg3(byte[] data, ParsedMovie movie, bool jpeg4)
        {
            if (data.Length < 6) return;
            int id = data[0] | (data[1] << 8);
            int alphaOffset = (int)ReadU32(data, 2);
            int header = jpeg4 ? 8 : 6; // JPEG4 also has UI16 deblock
            if (jpeg4 && data.Length < 8) return;
            int imageStart = header;
            int imageLen = Math.Min(alphaOffset, data.Length - imageStart);
            if (imageLen <= 0) return;
            var image = new byte[imageLen];
            Buffer.BlockCopy(data, imageStart, image, 0, imageLen);

            byte[]? alpha = null;
            int alphaStart = imageStart + alphaOffset;
            if (alphaStart < data.Length)
            {
                try
                {
                    alpha = ZlibInflate(data, alphaStart, data.Length - alphaStart);
                }
                catch { /* keep opaque */ }
            }

            if (alpha != null && alpha.Length > 0)
            {
                if (TryDecodeToRgba(image, movie.JpegTables, out byte[] rgba, out int w, out int h))
                {
                    int pixels = Math.Min(w * h, alpha.Length);
                    for (int i = 0; i < pixels; i++)
                        rgba[i * 4 + 3] = alpha[i];
                    movie.Bitmaps[id] = EncodePng(rgba, w, h);
                    movie.BitmapFormats[id] = "PNG";
                    movie.BitmapSizes[id] = (w, h);
                    return;
                }
            }

            movie.Bitmaps[id] = image;
            movie.BitmapFormats[id] = DetectImageFormat(image);
        }

        private static void ReadLossless(byte[] data, ParsedMovie movie, bool withAlpha)
        {
            if (data.Length < 7) return;
            int id = data[0] | (data[1] << 8);
            int format = data[2];
            int width = data[3] | (data[4] << 8);
            int height = data[5] | (data[6] << 8);
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192) return;

            byte[] inflated;
            try
            {
                inflated = ZlibInflate(data, 7, data.Length - 7);
            }
            catch
            {
                return;
            }

            byte[]? rgba = null;
            try
            {
                if (format == 3) // 8-bit colormap
                    rgba = DecodeLosslessColormap(inflated, width, height, withAlpha);
                else if (format == 4 && !withAlpha) // 15-bit RGB
                    rgba = DecodeLossless15(inflated, width, height);
                else if (format == 5) // 24-bit RGB or 32-bit ARGB
                    rgba = withAlpha
                        ? DecodeLossless32(inflated, width, height)
                        : DecodeLossless24(inflated, width, height);
            }
            catch
            {
                return;
            }

            if (rgba == null) return;
            DownscaleIfNeeded(ref rgba, ref width, ref height, MaxEdge);
            movie.Bitmaps[id] = EncodePng(rgba, width, height);
            movie.BitmapFormats[id] = "PNG";
            movie.BitmapSizes[id] = (width, height);
        }

        private static byte[] DecodeLosslessColormap(byte[] data, int width, int height, bool withAlpha)
        {
            if (data.Length < 1) return new byte[width * height * 4];
            int colorCount = data[0] + 1;
            int entrySize = withAlpha ? 4 : 3;
            int paletteBytes = colorCount * entrySize;
            if (data.Length < 1 + paletteBytes) return new byte[width * height * 4];

            var palette = new byte[colorCount * 4];
            int src = 1;
            for (int i = 0; i < colorCount; i++)
            {
                palette[i * 4] = data[src++];
                palette[i * 4 + 1] = data[src++];
                palette[i * 4 + 2] = data[src++];
                palette[i * 4 + 3] = withAlpha ? data[src++] : (byte)255;
            }

            int stride = (width + 3) & ~3;
            var rgba = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                int row = src + y * stride;
                for (int x = 0; x < width; x++)
                {
                    int idx = row + x < data.Length ? data[row + x] : 0;
                    if (idx >= colorCount) idx = 0;
                    int dest = (y * width + x) * 4;
                    rgba[dest] = palette[idx * 4];
                    rgba[dest + 1] = palette[idx * 4 + 1];
                    rgba[dest + 2] = palette[idx * 4 + 2];
                    rgba[dest + 3] = palette[idx * 4 + 3];
                }
            }
            return rgba;
        }

        private static byte[] DecodeLossless15(byte[] data, int width, int height)
        {
            int stride = ((width * 2 + 3) & ~3);
            var rgba = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int o = row + x * 2;
                    if (o + 1 >= data.Length) break;
                    int pix = data[o] | (data[o + 1] << 8);
                    int dest = (y * width + x) * 4;
                    rgba[dest] = (byte)(((pix >> 10) & 0x1F) * 255 / 31);
                    rgba[dest + 1] = (byte)(((pix >> 5) & 0x1F) * 255 / 31);
                    rgba[dest + 2] = (byte)((pix & 0x1F) * 255 / 31);
                    rgba[dest + 3] = 255;
                }
            }
            return rgba;
        }

        private static byte[] DecodeLossless24(byte[] data, int width, int height)
        {
            // Stored as 32-bit 0RGB
            var rgba = new byte[width * height * 4];
            int needed = width * height * 4;
            for (int i = 0, p = 0; p + 3 < data.Length && i < needed; i += 4, p += 4)
            {
                rgba[i] = data[p + 1];
                rgba[i + 1] = data[p + 2];
                rgba[i + 2] = data[p + 3];
                rgba[i + 3] = 255;
            }
            return rgba;
        }

        private static byte[] DecodeLossless32(byte[] data, int width, int height)
        {
            // ARGB
            var rgba = new byte[width * height * 4];
            int needed = width * height * 4;
            for (int i = 0, p = 0; p + 3 < data.Length && i < needed; i += 4, p += 4)
            {
                rgba[i] = data[p + 1];
                rgba[i + 1] = data[p + 2];
                rgba[i + 2] = data[p + 3];
                rgba[i + 3] = data[p];
            }
            return rgba;
        }

        private static string DetectImageFormat(byte[] data)
        {
            if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50) return "PNG";
            if (data.Length >= 6 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F') return "GIF";
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8) return "JPEG";
            return "IMAGE";
        }

        private static bool TryDecodeToRgba(byte[] image, byte[]? jpegTables, out byte[] rgba, out int width, out int height)
        {
            rgba = Array.Empty<byte>();
            width = height = 0;
            try
            {
                byte[] bytes = image;
                if (jpegTables != null && jpegTables.Length > 0 && DetectImageFormat(image) == "JPEG")
                {
                    // DefineBits: stitch JPEGTables + image data (skip SOI/EOI overlap)
                    bytes = StitchJpeg(jpegTables, image);
                }

                using var ms = new MemoryStream(bytes);
                using var bmp = new Bitmap(ms);
                width = bmp.Width;
                height = bmp.Height;
                if (width <= 0 || height <= 0) return false;

                var rect = new Rectangle(0, 0, width, height);
                var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int srcStride = data.Stride;
                    rgba = new byte[width * height * 4];
                    var row = new byte[Math.Abs(srcStride)];
                    for (int y = 0; y < height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * srcStride), row, 0, width * 4);
                        for (int x = 0; x < width; x++)
                        {
                            int si = x * 4;
                            int di = (y * width + x) * 4;
                            // BGRA -> RGBA
                            rgba[di] = row[si + 2];
                            rgba[di + 1] = row[si + 1];
                            rgba[di + 2] = row[si];
                            rgba[di + 3] = row[si + 3];
                        }
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] StitchJpeg(byte[] tables, byte[] image)
        {
            // Remove EOI from tables and SOI from image when present
            int tableLen = tables.Length;
            if (tableLen >= 2 && tables[tableLen - 2] == 0xFF && tables[tableLen - 1] == 0xD9)
                tableLen -= 2;
            int imageStart = 0;
            if (image.Length >= 2 && image[0] == 0xFF && image[1] == 0xD8)
                imageStart = 2;
            var result = new byte[tableLen + (image.Length - imageStart)];
            Buffer.BlockCopy(tables, 0, result, 0, tableLen);
            Buffer.BlockCopy(image, imageStart, result, tableLen, image.Length - imageStart);
            return result;
        }

        private static byte[] ZlibInflate(byte[] data, int offset, int count)
        {
            using var input = new MemoryStream(data, offset, count);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            return output.ToArray();
        }

        private static void DownscaleIfNeeded(ref byte[] rgba, ref int width, ref int height, int maxEdge)
        {
            if (Math.Max(width, height) <= maxEdge) return;
            float scale = maxEdge / (float)Math.Max(width, height);
            int nw = Math.Max(1, (int)Math.Round(width * scale));
            int nh = Math.Max(1, (int)Math.Round(height * scale));
            var next = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++)
            {
                int sy = Math.Min(height - 1, y * height / nh);
                for (int x = 0; x < nw; x++)
                {
                    int sx = Math.Min(width - 1, x * width / nw);
                    int si = (sy * width + sx) * 4;
                    int di = (y * nw + x) * 4;
                    next[di] = rgba[si];
                    next[di + 1] = rgba[si + 1];
                    next[di + 2] = rgba[si + 2];
                    next[di + 3] = rgba[si + 3];
                }
            }
            rgba = next;
            width = nw;
            height = nh;
        }

        private static Result BuildResult(ParsedMovie movie, Action<string>? log)
        {
            var images = new List<ImageInfo>();
            foreach (var kv in movie.Bitmaps)
            {
                int id = kv.Key;
                byte[] bytes = kv.Value;
                string format = movie.BitmapFormats.TryGetValue(id, out string? f) ? f : DetectImageFormat(bytes);
                int w = 0, h = 0;
                string? dataUrl = null;

                try
                {
                    if (movie.BitmapSizes.TryGetValue(id, out var size) && format == "PNG"
                        && bytes.Length >= 8 && bytes[0] == 0x89)
                    {
                        w = size.W;
                        h = size.H;
                        dataUrl = "data:image/png;base64," + Convert.ToBase64String(bytes);
                    }
                    else if (TryDecodeToRgba(bytes, format == "JPEG" ? movie.JpegTables : null, out byte[] rgba, out w, out h))
                    {
                        DownscaleIfNeeded(ref rgba, ref w, ref h, MaxEdge);
                        byte[] png = EncodePng(rgba, w, h);
                        dataUrl = "data:image/png;base64," + Convert.ToBase64String(png);
                        format = "PNG";
                    }
                    else if (format is "PNG" or "JPEG" or "GIF")
                    {
                        string mime = format == "JPEG" ? "image/jpeg" : format == "GIF" ? "image/gif" : "image/png";
                        dataUrl = $"data:{mime};base64," + Convert.ToBase64String(bytes);
                        if (movie.BitmapSizes.TryGetValue(id, out var sz))
                        {
                            w = sz.W;
                            h = sz.H;
                        }
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[SWF] Image {id} decode failed: {ex.Message}");
                }

                if (dataUrl == null) continue;
                movie.SymbolNames.TryGetValue(id, out string? name);
                images.Add(new ImageInfo
                {
                    Id = id,
                    Name = name ?? $"Bitmap {id}",
                    Width = w,
                    Height = h,
                    Format = format,
                    DataUrl = dataUrl
                });
            }

            images.Sort((a, b) => a.Id.CompareTo(b.Id));

            string? stageDataUrl = null;
            var stageFrames = new List<string>();
            try
            {
                stageFrames = BuildStageFrames(movie, images, log);
                if (stageFrames.Count > 0)
                    stageDataUrl = stageFrames[0];
            }
            catch (Exception ex)
            {
                log?.Invoke($"[SWF] Stage render failed: {ex.Message}");
            }

            var scripts = new List<ScriptInfo>();
            bool truncated = false;
            try
            {
                var collected = new List<ScriptInfo>();
                foreach (var abc in movie.AbcBlocks)
                    collected.AddRange(DecompileAbc(abc, log));

                OrderScripts(collected, movie.SymbolNames.Values);

                int scriptChars = 0;
                foreach (var script in collected)
                {
                    if (scriptChars >= MaxScriptChars)
                    {
                        truncated = true;
                        break;
                    }
                    string text = script.Text;
                    if (scriptChars + text.Length > MaxScriptChars)
                    {
                        text = text.Substring(0, Math.Max(0, MaxScriptChars - scriptChars)) + "\n/* truncated */";
                        truncated = true;
                    }
                    scripts.Add(new ScriptInfo { Name = script.Name, Text = text });
                    scriptChars += text.Length;
                    if (truncated) break;
                }

                if (movie.As2Blocks.Count > 0 && scriptChars < MaxScriptChars)
                {
                    var as2 = DisassembleAs2(movie.As2Blocks);
                    if (scriptChars + as2.Length > MaxScriptChars)
                    {
                        as2 = as2.Substring(0, Math.Max(0, MaxScriptChars - scriptChars)) + "\n/* truncated */";
                        truncated = true;
                    }
                    scripts.Add(new ScriptInfo { Name = "ActionScript 2", Text = as2 });
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"[SWF] Script decompile failed: {ex.Message}");
            }

            var symbols = new List<string>();
            foreach (var kv in movie.SymbolNames)
                symbols.Add($"{kv.Key}: {kv.Value}");
            symbols.Sort(StringComparer.OrdinalIgnoreCase);

            var texts = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string t in movie.Texts)
            {
                string trimmed = CleanPreviewText(t);
                if (trimmed.Length == 0 || !seen.Add(trimmed)) continue;
                texts.Add(trimmed);
            }

            int stageW = Math.Max(1, movie.StageTwipsW / 20);
            int stageH = Math.Max(1, movie.StageTwipsH / 20);

            return new Result
            {
                Ok = true,
                Version = movie.Version,
                FrameCount = movie.FrameCount,
                Fps = movie.Fps,
                StageWidth = stageW,
                StageHeight = stageH,
                StageDataUrl = stageDataUrl,
                StageFrames = stageFrames,
                Images = images,
                Scripts = scripts,
                Texts = texts,
                Symbols = symbols,
                Truncated = truncated
            };
        }

        private static string CleanPreviewText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var sb = new System.Text.StringBuilder(value.Length);
            foreach (char c in value.Trim())
            {
                if (c == '\n' || c == '\r' || c == '\t' || (c >= 32 && c != 127))
                    sb.Append(c);
            }
            string cleaned = sb.ToString().Trim();
            if (cleaned.Length < 2) return "";
            int printable = 0;
            foreach (char c in cleaned)
                if (c >= 32 && c != 127) printable++;
            return printable * 2 >= cleaned.Length ? cleaned : "";
        }

        private static byte[] EncodePng(byte[] rgba, int width, int height)
        {
            int stride = width * 4;
            var raw = new byte[(stride + 1) * height];
            for (int y = 0; y < height; y++)
            {
                int dest = y * (stride + 1);
                raw[dest] = 0;
                Buffer.BlockCopy(rgba, y * stride, raw, dest + 1, stride);
            }

            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                    z.Write(raw, 0, raw.Length);
                compressed = ms.ToArray();
            }

            using var png = new MemoryStream(compressed.Length + 128);
            png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

            var ihdr = new byte[13];
            WriteBE(ihdr, 0, width);
            WriteBE(ihdr, 4, height);
            ihdr[8] = 8;
            ihdr[9] = 6;
            WriteChunk(png, "IHDR", ihdr);
            WriteChunk(png, "IDAT", compressed);
            WriteChunk(png, "IEND", Array.Empty<byte>());
            return png.ToArray();
        }

        private static void WriteChunk(Stream png, string type, byte[] data)
        {
            var len = new byte[4];
            WriteBE(len, 0, data.Length);
            png.Write(len, 0, 4);
            byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            png.Write(typeBytes, 0, 4);
            if (data.Length > 0) png.Write(data, 0, data.Length);

            var crcBuf = new byte[4 + data.Length];
            Buffer.BlockCopy(typeBytes, 0, crcBuf, 0, 4);
            if (data.Length > 0) Buffer.BlockCopy(data, 0, crcBuf, 4, data.Length);
            var crc = new byte[4];
            WriteBE(crc, 0, (int)PngCrc(crcBuf));
            png.Write(crc, 0, 4);
        }

        private static void WriteBE(byte[] dest, int offset, int value)
        {
            dest[offset] = (byte)(value >> 24);
            dest[offset + 1] = (byte)(value >> 16);
            dest[offset + 2] = (byte)(value >> 8);
            dest[offset + 3] = (byte)value;
        }

        private static uint PngCrc(byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < data.Length; i++)
            {
                crc ^= data[i];
                for (int k = 0; k < 8; k++)
                    crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            return crc ^ 0xFFFFFFFFu;
        }

        /// <summary>
        /// SWF ZWS LZMA: 5-byte properties + payload.
        /// </summary>
        private static byte[] LzmaDecode(byte[] props, Stream compressed, long uncompressedSize)
        {
            var decoder = new Decoder();
            decoder.SetDecoderProperties(props);
            using var output = new MemoryStream(uncompressedSize > 0 && uncompressedSize < int.MaxValue ? (int)uncompressedSize : 0);
            long inSize = Math.Max(0, compressed.Length - compressed.Position);
            decoder.Code(compressed, output, inSize, uncompressedSize < 0 ? -1 : uncompressedSize, null);
            return output.ToArray();
        }
    }
}
