using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Minimal self-contained animated-GIF89a encoder (RGB332 palette + GIF-LZW), so we can produce
    // a clip without any external tool installed.
    public static class GifEncoder
    {
        static byte Index(Color32 c) => (byte)((c.r & 0xE0) | ((c.g & 0xE0) >> 3) | ((c.b & 0xC0) >> 6));

        public static void Write(string path, List<Color32[]> frames, int w, int h, int delayCs)
        {
            using var fs = new FileStream(path, FileMode.Create);
            using var bw = new BinaryWriter(fs);

            // header + logical screen descriptor (global color table, 256 entries)
            foreach (char ch in "GIF89a") bw.Write((byte)ch);
            bw.Write((ushort)w); bw.Write((ushort)h);
            bw.Write((byte)0xF7); bw.Write((byte)0); bw.Write((byte)0);

            // global color table: RGB332
            for (int i = 0; i < 256; i++)
            {
                bw.Write((byte)(((i >> 5) & 7) * 255 / 7));
                bw.Write((byte)(((i >> 2) & 7) * 255 / 7));
                bw.Write((byte)((i & 3) * 255 / 3));
            }

            // loop forever
            bw.Write((byte)0x21); bw.Write((byte)0xFF); bw.Write((byte)0x0B);
            foreach (char ch in "NETSCAPE2.0") bw.Write((byte)ch);
            bw.Write((byte)0x03); bw.Write((byte)0x01); bw.Write((byte)0x00); bw.Write((byte)0x00); bw.Write((byte)0x00);

            foreach (var frame in frames)
            {
                // graphic control extension (delay)
                bw.Write((byte)0x21); bw.Write((byte)0xF9); bw.Write((byte)0x04); bw.Write((byte)0x00);
                bw.Write((ushort)delayCs); bw.Write((byte)0x00); bw.Write((byte)0x00);
                // image descriptor (top-down: GIF rows go top->bottom; ReadPixels is bottom-up, so flip)
                bw.Write((byte)0x2C); bw.Write((ushort)0); bw.Write((ushort)0);
                bw.Write((ushort)w); bw.Write((ushort)h); bw.Write((byte)0x00);

                var idx = new byte[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        idx[y * w + x] = Index(frame[(h - 1 - y) * w + x]);

                bw.Write((byte)8); // LZW min code size
                WriteLzw(bw, idx);
                bw.Write((byte)0x00); // block terminator
            }
            bw.Write((byte)0x3B); // trailer
        }

        static void WriteLzw(BinaryWriter bw, byte[] data)
        {
            const int clear = 256, end = 257;
            var block = new List<byte>(256);
            int bitBuf = 0, bitCnt = 0;

            void Flush() { while (block.Count > 0) { int n = Mathf.Min(255, block.Count); bw.Write((byte)n); for (int i = 0; i < n; i++) bw.Write(block[i]); block.RemoveRange(0, n); } }
            void Emit(int code, int size)
            {
                bitBuf |= code << bitCnt; bitCnt += size;
                while (bitCnt >= 8) { block.Add((byte)(bitBuf & 0xFF)); bitBuf >>= 8; bitCnt -= 8; if (block.Count >= 255) { bw.Write((byte)255); for (int i = 0; i < 255; i++) bw.Write(block[i]); block.RemoveRange(0, 255); } }
            }

            var dict = new Dictionary<int, int>();
            int codeSize = 9, next = 258;
            Emit(clear, codeSize);
            int prefix = data[0];
            for (int i = 1; i < data.Length; i++)
            {
                int sym = data[i];
                int key = (prefix << 8) | sym;
                if (dict.TryGetValue(key, out int code)) { prefix = code; continue; }
                Emit(prefix, codeSize);
                dict[key] = next++;
                if (next == 4096) { Emit(clear, codeSize); dict.Clear(); next = 258; codeSize = 9; }
                else if (next == (1 << codeSize) + 1) codeSize++;   // decoder is one entry behind: grow one code later
                prefix = sym;
            }
            Emit(prefix, codeSize);
            Emit(end, codeSize);
            if (bitCnt > 0) block.Add((byte)(bitBuf & 0xFF));
            Flush();
        }
    }
}
