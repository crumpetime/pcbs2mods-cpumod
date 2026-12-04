using System;
using System.IO;
using System.IO.Compression;

namespace CustomParts.Core
{
    // 8-bit RGBA image, rows top to bottom (PNG order).
    public sealed class Image
    {
        public int W, H; public byte[] Px;
        public Image(int w, int h) { W = w; H = h; Px = new byte[w * h * 4]; }

        // ---------- PNG ----------
        public byte[] PngBytes() { using var ms = new MemoryStream(); WritePng(ms); return ms.ToArray(); }

        void WritePng(Stream fs)
        {
            fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var ihdr = new byte[13];
            Be(ihdr, 0, W); Be(ihdr, 4, H); ihdr[8] = 8; ihdr[9] = 6;
            Chunk(fs, "IHDR", ihdr);
            using (var ms = new MemoryStream())
            {
                using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true))
                {
                    var row = new byte[W * 4 + 1];
                    for (int y = 0; y < H; y++) { Buffer.BlockCopy(Px, y * W * 4, row, 1, W * 4); z.Write(row); }
                }
                Chunk(fs, "IDAT", ms.ToArray());
            }
            Chunk(fs, "IEND", Array.Empty<byte>());
        }

        static void Be(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; Be(len, 0, data.Length); s.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type); s.Write(t); s.Write(data);
            uint crc = Crc(Crc(0xffffffff, t), data) ^ 0xffffffff;
            var c = new byte[4]; Be(c, 0, (int)crc); s.Write(c);
        }

        static uint[] _crc;
        static uint Crc(uint c, byte[] b)
        {
            if (_crc == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++) { uint k = n; for (int i = 0; i < 8; i++) k = (k & 1) != 0 ? 0xedb88320 ^ (k >> 1) : k >> 1; t[n] = k; }
                _crc = t;
            }
            foreach (var x in b) c = _crc[(c ^ x) & 0xff] ^ (c >> 8);
            return c;
        }
    }
}
