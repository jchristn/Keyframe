namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    /// <summary>
    /// Builds small image and metadata fixtures byte by byte, so tests need no image tools and no committed photos.
    /// </summary>
    public static class ImageBuilder
    {
        // A 1x1 lossy WebP. ffmpeg builds without a WebP encoder cannot make one.
        private const string _WebpPixel = "UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA";

        private static readonly Dictionary<char, string> _Glyphs = new Dictionary<char, string>
        {
            { 'A', "01110100011000111111100011000110001" }, { 'C', "01110100011000010000100001000101110" },
            { 'D', "11110100011000110001100011000111110" }, { 'E', "11111100001000011110100001000011111" },
            { 'G', "01110100011000010111100011000101111" }, { 'H', "10001100011000111111100011000110001" },
            { 'I', "01110001000010000100001000010001110" }, { 'K', "10001100101010011000101001001010001" },
            { 'L', "10000100001000010000100001000011111" }, { 'N', "10001110011010110011100011000110001" },
            { 'O', "01110100011000110001100011000101110" }, { 'P', "11110100011000111110100001000010000" },
            { 'R', "11110100011000111110101001001010001" }, { 'S', "01111100001000001110000010000111110" },
            { 'T', "11111001000010000100001000010000100" }, { 'V', "10001100011000110001100010101000100" },
            { ' ', "00000000000000000000000000000000000" }
        };

        /// <summary>
        /// Write a white PGM image with one line of black text. Edges are antialiased so an OCR engine sees letter shapes.
        /// </summary>
        /// <param name="path">File to write.</param>
        /// <param name="text">Uppercase text made of the supported letters, or an empty string for a blank image.</param>
        /// <param name="width">Width in pixels.</param>
        /// <param name="height">Height in pixels.</param>
        /// <param name="scale">Pixels per font dot.</param>
        public static void WriteText(string path, string text, int width, int height, int scale)
        {
            byte[] pixels = new byte[width * height];
            Array.Fill(pixels, (byte)255);
            int left = (width - text.Length * 6 * scale) / 2;
            int top = (height - 7 * scale) / 2;
            double radius = 0.72;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    double u = (x - left + 0.5) / scale;
                    double v = (y - top + 0.5) / scale;
                    double nearest = 9;
                    for (int row = Math.Max(0, (int)v - 1); row <= Math.Min(6, (int)v + 1); row++)
                    {
                        for (int column = Math.Max(0, (int)u - 1); column <= (int)u + 1; column++)
                        {
                            int index = column / 6;
                            if (index >= text.Length || column % 6 == 5 || _Glyphs[text[index]][row * 5 + column % 6] != '1') continue;
                            double dx = u - column - 0.5;
                            double dy = v - row - 0.5;
                            nearest = Math.Min(nearest, Math.Sqrt(dx * dx + dy * dy));
                        }
                    }

                    pixels[y * width + x] = (byte)(255 * Math.Clamp((nearest - radius) * scale + 0.5, 0, 1));
                }
            }

            using (FileStream stream = File.Create(path))
            {
                stream.Write(Encoding.ASCII.GetBytes("P5\n" + width + " " + height + "\n255\n"));
                stream.Write(pixels);
            }
        }

        /// <summary>
        /// Build a TIFF structure with typical camera metadata. As a JPEG, PNG, or WebP EXIF block it is complete; with pixels
        /// it is also a valid TIFF image whose quadrants are red, green, blue, and white.
        /// </summary>
        /// <param name="orientation">Orientation value.</param>
        /// <param name="gps">Whether to store a position (37.7749 N, 122.4194 W, 16.5 m).</param>
        /// <param name="size">Image size in pixels when pixels are wanted, else 0.</param>
        /// <param name="date">Capture time text.</param>
        /// <returns>Bytes.</returns>
        public static byte[] Exif(int orientation, bool gps = true, int size = 0, string date = "2024:05:06 07:08:09")
        {
            List<byte[]> main = new List<byte[]>();
            List<byte> heap = new List<byte>();
            int mainCount = 6 + (gps ? 1 : 0) + (size > 0 ? 9 : 0);
            int subStart = 8 + 2 + mainCount * 12 + 4;
            int gpsStart = subStart + 2 + 4 * 12 + 4;
            int heapStart = gpsStart + 2 + 6 * 12 + 4;

            byte[] pixels = size > 0 ? Quadrants(size) : Array.Empty<byte>();
            if (size > 0)
            {
                main.Add(Number(256, 3, size));
                main.Add(Number(257, 3, size));
                main.Add(Data(258, 3, 3, new byte[] { 8, 0, 8, 0, 8, 0 }, heap, heapStart));
                main.Add(Number(259, 3, 1));
                main.Add(Number(262, 3, 2));
            }

            main.Add(Text(271, "Contoso", heap, heapStart));
            main.Add(Text(272, "Camera One", heap, heapStart));
            int strip = heapStart + heap.Count;
            if (size > 0)
            {
                heap.AddRange(pixels);
                main.Add(Number(273, 4, strip));
            }

            main.Add(Number(274, 3, orientation));
            if (size > 0)
            {
                main.Add(Number(277, 3, 3));
                main.Add(Number(278, 3, size));
                main.Add(Number(279, 4, pixels.Length));
            }

            main.Add(Text(315, "Exif Artist", heap, heapStart));
            main.Add(Text(33432, "Exif Copyright", heap, heapStart));
            main.Add(Number(34665, 4, subStart));
            if (gps) main.Add(Number(34853, 4, gpsStart));

            List<byte[]> sub = new List<byte[]>
            {
                Text(0x9003, date, heap, heapStart),
                Text(0x9011, "+02:00", heap, heapStart),
                Text(0x9291, "250", heap, heapStart),
                Text(0xA434, "Contoso 35mm", heap, heapStart)
            };

            List<byte[]> position = new List<byte[]>
            {
                Text(1, "N", heap, heapStart),
                Data(2, 5, 3, Rationals(37, 1, 46, 1, 2964, 100), heap, heapStart),
                Text(3, "W", heap, heapStart),
                Data(4, 5, 3, Rationals(122, 1, 25, 1, 984, 100), heap, heapStart),
                Data(5, 1, 1, new byte[] { 0 }, heap, heapStart),
                Data(6, 5, 1, Rationals(165, 10), heap, heapStart)
            };

            using (MemoryStream output = new MemoryStream())
            {
                output.Write(new byte[] { 0x49, 0x49, 42, 0, 8, 0, 0, 0 });
                WriteDirectory(output, main);
                WriteDirectory(output, sub);
                WriteDirectory(output, position);
                output.Write(heap.ToArray());
                return output.ToArray();
            }
        }

        /// <summary>
        /// Insert metadata segments after the start marker of a JPEG.
        /// </summary>
        /// <param name="jpeg">JPEG bytes.</param>
        /// <param name="exif">EXIF block, or null.</param>
        /// <param name="xmp">XMP packet, or null.</param>
        /// <param name="iptc">IPTC records, or null.</param>
        /// <returns>JPEG bytes.</returns>
        public static byte[] Jpeg(byte[] jpeg, byte[]? exif, string? xmp = null, byte[]? iptc = null)
        {
            using (MemoryStream output = new MemoryStream())
            {
                output.Write(jpeg, 0, 2);
                if (exif != null) Segment(output, 0xE1, Encoding.ASCII.GetBytes("Exif\0\0"), exif);
                if (xmp != null) Segment(output, 0xE1, Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0"), Encoding.UTF8.GetBytes(xmp));
                if (iptc != null)
                {
                    byte[] header = new byte[4];
                    BinaryPrimitives.WriteInt32BigEndian(header, iptc.Length);
                    byte[] resource = Join(Encoding.ASCII.GetBytes("8BIM"), new byte[] { 4, 4, 0, 0 }, header, iptc, new byte[iptc.Length % 2]);
                    Segment(output, 0xED, Encoding.ASCII.GetBytes("Photoshop 3.0\0"), resource);
                }

                output.Write(jpeg, 2, jpeg.Length - 2);
                return output.ToArray();
            }
        }

        /// <summary>
        /// Insert an EXIF chunk after the header of a PNG.
        /// </summary>
        /// <param name="png">PNG bytes.</param>
        /// <param name="exif">EXIF block.</param>
        /// <returns>PNG bytes.</returns>
        public static byte[] Png(byte[] png, byte[] exif)
        {
            byte[] body = Join(Encoding.ASCII.GetBytes("eXIf"), exif);
            byte[] length = new byte[4];
            byte[] check = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, exif.Length);
            BinaryPrimitives.WriteUInt32BigEndian(check, Crc(body));
            return Join(png.AsSpan(0, 33).ToArray(), length, body, check, png.AsSpan(33).ToArray());
        }

        /// <summary>
        /// Build a 1x1 WebP with an EXIF chunk.
        /// </summary>
        /// <param name="exif">EXIF block.</param>
        /// <returns>WebP bytes.</returns>
        public static byte[] Webp(byte[] exif)
        {
            byte[] pixel = Convert.FromBase64String(_WebpPixel);
            byte[] extended = Join(Encoding.ASCII.GetBytes("VP8X"), new byte[] { 10, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            byte[] size = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(size, exif.Length);
            byte[] payload = Join(Encoding.ASCII.GetBytes("WEBP"), extended, pixel.AsSpan(12).ToArray(), Encoding.ASCII.GetBytes("EXIF"), size, exif, new byte[exif.Length % 2]);
            byte[] total = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(total, payload.Length);
            return Join(Encoding.ASCII.GetBytes("RIFF"), total, payload);
        }

        /// <summary>
        /// Build IPTC records.
        /// </summary>
        /// <param name="records">Dataset number and value pairs, as "number=value".</param>
        /// <returns>Bytes.</returns>
        public static byte[] Iptc(params string[] records)
        {
            using (MemoryStream output = new MemoryStream())
            {
                foreach (string record in records)
                {
                    int split = record.IndexOf('=');
                    byte[] value = Encoding.ASCII.GetBytes(record.Substring(split + 1));
                    output.Write(new byte[] { 0x1C, 2, Byte.Parse(record.Substring(0, split)), (byte)(value.Length >> 8), (byte)value.Length });
                    output.Write(value);
                }

                return output.ToArray();
            }
        }

        /// <summary>
        /// Build an XMP packet.
        /// </summary>
        /// <param name="properties">Elements placed inside the description.</param>
        /// <returns>XML text.</returns>
        public static string Xmp(string properties)
        {
            return "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:exif=\"http://ns.adobe.com/exif/1.0/\">"
                + properties + "</rdf:Description></rdf:RDF></x:xmpmeta>";
        }

        /// <summary>
        /// Build a Blu-ray (PGS) subtitle stream with one small bitmap caption.
        /// </summary>
        /// <returns>Bytes of a .sup file.</returns>
        public static byte[] Pgs()
        {
            using (MemoryStream output = new MemoryStream())
            {
                byte[] bitmap = Join(new byte[] { 0, 0x88, 1, 0, 0 }, new byte[] { 0, 0x88, 1, 0, 0 });
                int length = bitmap.Length + 4;
                Pgs(output, 1, 0x16, new byte[] { 1, 64, 0, 240, 0x10, 0, 0, 0x80, 0, 0, 1, 0, 0, 0, 0, 0, 16, 0, 16 });
                Pgs(output, 1, 0x17, new byte[] { 1, 0, 0, 16, 0, 16, 0, 8, 0, 2 });
                Pgs(output, 1, 0x14, new byte[] { 0, 0, 1, 235, 128, 128, 255 });
                Pgs(output, 1, 0x15, Join(new byte[] { 0, 0, 0, 0xC0, 0, 0, (byte)length, 0, 8, 0, 2 }, bitmap));
                Pgs(output, 1, 0x80, Array.Empty<byte>());
                Pgs(output, 2, 0x16, new byte[] { 1, 64, 0, 240, 0x10, 0, 1, 0, 0, 0, 0 });
                Pgs(output, 2, 0x17, new byte[] { 1, 0, 0, 16, 0, 16, 0, 8, 0, 2 });
                Pgs(output, 2, 0x80, Array.Empty<byte>());
                return output.ToArray();
            }
        }

        private static void Pgs(MemoryStream output, int seconds, byte type, byte[] payload)
        {
            byte[] time = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(time, seconds * 90000);
            output.Write(Join(Encoding.ASCII.GetBytes("PG"), time, new byte[4], new byte[] { type, (byte)(payload.Length >> 8), (byte)payload.Length }, payload));
        }

        private static byte[] Quadrants(int size)
        {
            byte[] pixels = new byte[size * size * 3];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool right = x >= size / 2;
                    bool bottom = y >= size / 2;
                    int i = (y * size + x) * 3;
                    pixels[i] = (byte)(right == bottom ? 255 : 0);
                    pixels[i + 1] = (byte)(right ? 255 : 0);
                    pixels[i + 2] = (byte)(bottom ? 255 : 0);
                }
            }

            return pixels;
        }

        private static void Segment(MemoryStream output, byte marker, byte[] header, byte[] data)
        {
            int length = 2 + header.Length + data.Length;
            output.Write(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length });
            output.Write(header);
            output.Write(data);
        }

        private static void WriteDirectory(MemoryStream output, List<byte[]> entries)
        {
            output.Write(new byte[] { (byte)entries.Count, 0 });
            foreach (byte[] entry in entries) output.Write(entry);
            output.Write(new byte[4]);
        }

        private static byte[] Number(int tag, int type, int value)
        {
            byte[] entry = new byte[12];
            BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), (ushort)type);
            BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(8), value);
            return entry;
        }

        private static byte[] Text(int tag, string value, List<byte> heap, int heapStart)
        {
            byte[] data = Encoding.ASCII.GetBytes(value + "\0");
            return Data(tag, 2, data.Length, data, heap, heapStart);
        }

        private static byte[] Data(int tag, int type, int count, byte[] data, List<byte> heap, int heapStart)
        {
            byte[] entry = Number(tag, type, 0);
            BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), count);
            if (data.Length <= 4)
            {
                data.CopyTo(entry, 8);
                return entry;
            }

            BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(8), heapStart + heap.Count);
            heap.AddRange(data);
            if (heap.Count % 2 == 1) heap.Add(0);
            return entry;
        }

        private static byte[] Rationals(params int[] values)
        {
            byte[] data = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * 4), values[i]);
            return data;
        }

        private static byte[] Join(params byte[][] parts)
        {
            using (MemoryStream output = new MemoryStream())
            {
                foreach (byte[] part in parts) output.Write(part);
                return output.ToArray();
            }
        }

        private static uint Crc(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte value in data)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }

            return ~crc;
        }
    }
}
