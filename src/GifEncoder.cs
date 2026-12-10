using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReadyZoom;

/// <summary>
/// Writes animated GIFs. Each frame stores only the rectangle that changed since the previous one (unchanged
/// pixels inside it are transparent), so screen recordings stay small. Frames with 255 colours or fewer keep their
/// exact colours; busier frames get a median-cut palette, optionally with Floyd–Steinberg dithering.
/// Pixels are 0x00RRGGBB.
/// </summary>
internal sealed class GifEncoder : IDisposable
{
    readonly Stream s;
    readonly int w, h, maxColors;
    readonly bool dither;
    uint[]? prev;
    byte[]? pending;              // the last frame, written once its display time is known
    double pendingStart, pendingLength, timeline;
    public int FramesWritten { get; private set; }

    public GifEncoder(Stream output, int width, int height, bool loop, int maxColors, bool dither)
    {
        s = output; w = width; h = height;
        this.maxColors = Math.Clamp(maxColors, 2, 256);
        this.dither = dither;
        var hdr = new BinaryWriter(s);
        hdr.Write("GIF89a"u8.ToArray());
        hdr.Write((ushort)w); hdr.Write((ushort)h);
        hdr.Write((byte)0x70);                // no global colour table, 8-bit colour resolution
        hdr.Write((byte)0); hdr.Write((byte)0);
        if (loop)
        {
            hdr.Write(new byte[] { 0x21, 0xFF, 0x0B });
            hdr.Write("NETSCAPE2.0"u8.ToArray());
            hdr.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });     // loop forever
        }
        hdr.Flush();
    }

    /// <summary>Adds a frame shown for <paramref name="seconds"/>.</summary>
    public void AddFrame(uint[] px, double seconds)
    {
        int x0 = 0, y0 = 0, x1 = w - 1, y1 = h - 1;
        bool partial = prev != null;
        if (prev != null)
        {
            x0 = w; y0 = h; x1 = -1; y1 = -1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (px[row + x] == prev[row + x]) continue;
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    y1 = y;
                }
            }
            if (x1 < 0) { pendingLength += seconds; timeline += seconds; return; }    // nothing changed: show the last one longer
        }
        var frame = EncodeFrame(px, x0, y0, x1 - x0 + 1, y1 - y0 + 1, partial);
        Flush();
        pending = frame;
        pendingStart = timeline;
        pendingLength = seconds;
        timeline += seconds;
        prev ??= new uint[px.Length];
        Array.Copy(px, prev, px.Length);
    }

    void Flush()
    {
        if (pending == null) return;
        // Delays are in hundredths of a second; round on the timeline so the total stays exact.
        int delay = (int)Math.Round((pendingStart + pendingLength) * 100) - (int)Math.Round(pendingStart * 100);
        delay = Math.Clamp(delay, 2, 65535);         // browsers slow anything under 2 down to 10
        pending[4] = (byte)delay;
        pending[5] = (byte)(delay >> 8);
        s.Write(pending);
        pending = null;
        FramesWritten++;
    }

    public void Finish()
    {
        Flush();
        s.WriteByte(0x3B);
        s.Flush();
    }

    public void Dispose() { }

    // ------------------------------------------------------------------ one frame

    byte[] EncodeFrame(uint[] px, int rx, int ry, int rw, int rh, bool partial)
    {
        int transparent = partial ? 0 : -1;          // index 0 is "unchanged" when the frame is partial
        int room = maxColors - (partial ? 1 : 0);

        // The colours in the changed area.
        var exact = new Dictionary<uint, int>();
        bool fits = true;
        for (int y = ry; y < ry + rh && fits; y++)
            for (int x = rx; x < rx + rw; x++)
            {
                int i = y * w + x;
                uint c = px[i];
                if (partial && c == prev![i]) continue;
                if (!exact.ContainsKey(c))
                {
                    if (exact.Count >= room) { fits = false; break; }
                    exact[c] = 0;
                }
            }

        uint[] palette;
        Func<int, int, int, int> nearest;
        if (fits)
        {
            palette = exact.Keys.ToArray();
            for (int k = 0; k < palette.Length; k++) exact[palette[k]] = k + (partial ? 1 : 0);
            nearest = (r, g, b) => exact.TryGetValue((uint)(r << 16 | g << 8 | b), out int v) ? v : Nearest(palette, r, g, b, partial);
        }
        else
        {
            palette = MedianCut(px, rx, ry, rw, rh, partial, room);
            var cache = new int[32768];
            Array.Fill(cache, -1);
            nearest = (r, g, b) =>
            {
                int key = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3);
                int v = cache[key];
                if (v < 0) cache[key] = v = Nearest(palette, r, g, b, partial);
                return v;
            };
        }

        // Pixels → palette indices.
        var idx = new byte[rw * rh];
        bool diffuse = dither && !fits;
        float[]? errCur = diffuse ? new float[(rw + 2) * 3] : null, errNext = diffuse ? new float[(rw + 2) * 3] : null;
        int offset = partial ? 1 : 0;
        for (int y = 0; y < rh; y++)
        {
            for (int x = 0; x < rw; x++)
            {
                int i = (ry + y) * w + rx + x;
                uint c = px[i];
                if (partial && c == prev![i]) { idx[y * rw + x] = (byte)transparent; continue; }
                int r = (int)(c >> 16) & 255, g = (int)(c >> 8) & 255, b = (int)c & 255;
                if (diffuse)
                {
                    int e = (x + 1) * 3;
                    r = Math.Clamp(r + (int)errCur![e], 0, 255); g = Math.Clamp(g + (int)errCur[e + 1], 0, 255); b = Math.Clamp(b + (int)errCur[e + 2], 0, 255);
                    int k = nearest(r, g, b);
                    uint p = palette[k - offset];
                    float er = r - (int)(p >> 16 & 255), eg = g - (int)(p >> 8 & 255), eb = b - (int)(p & 255);
                    Spread(errCur, e + 3, er, eg, eb, 7 / 16f);
                    Spread(errNext!, e - 3, er, eg, eb, 3 / 16f);
                    Spread(errNext!, e, er, eg, eb, 5 / 16f);
                    Spread(errNext!, e + 3, er, eg, eb, 1 / 16f);
                    idx[y * rw + x] = (byte)k;
                }
                else idx[y * rw + x] = (byte)nearest(r, g, b);
            }
            if (diffuse) { (errCur, errNext) = (errNext, errCur); Array.Clear(errNext!); }
        }

        // Colour table: the smallest power of two that holds everything.
        int used = palette.Length + offset;
        int bits = 1;
        while ((1 << bits) < used) bits++;
        int tableSize = 1 << bits;

        var ms = new MemoryStream();
        ms.Write(new byte[] { 0x21, 0xF9, 0x04, (byte)(0x04 | (partial ? 0x01 : 0x00)), 0, 0, (byte)Math.Max(0, transparent), 0x00 });   // keep the frame; delay filled in later
        ms.WriteByte(0x2C);
        ms.Write(BitConverter.GetBytes((ushort)rx)); ms.Write(BitConverter.GetBytes((ushort)ry));
        ms.Write(BitConverter.GetBytes((ushort)rw)); ms.Write(BitConverter.GetBytes((ushort)rh));
        ms.WriteByte((byte)(0x80 | (bits - 1)));     // local colour table
        for (int k = 0; k < tableSize; k++)
        {
            uint c = k >= offset && k - offset < palette.Length ? palette[k - offset] : 0;
            ms.WriteByte((byte)(c >> 16)); ms.WriteByte((byte)(c >> 8)); ms.WriteByte((byte)c);
        }
        int minCode = Math.Max(2, bits);
        ms.WriteByte((byte)minCode);
        Lzw(idx, minCode, ms);
        return ms.ToArray();
    }

    static void Spread(float[] err, int i, float r, float g, float b, float f)
    {
        if (i < 0 || i + 2 >= err.Length) return;
        err[i] += r * f; err[i + 1] += g * f; err[i + 2] += b * f;
    }

    static int Nearest(uint[] palette, int r, int g, int b, bool partial) => Quantizer.Nearest(palette, r, g, b) + (partial ? 1 : 0);

    /// <summary>Median cut on a 15-bit colour histogram of the changed area.</summary>
    uint[] MedianCut(uint[] px, int rx, int ry, int rw, int rh, bool partial, int colors)
    {
        var count = new int[32768];
        var sum = new long[32768 * 3];
        for (int y = ry; y < ry + rh; y++)
            for (int x = rx; x < rx + rw; x++)
            {
                int i = y * w + x;
                uint c = px[i];
                if (partial && c == prev![i]) continue;
                Quantizer.Count(c, count, sum);
            }
        return Quantizer.MedianCut(count, sum, colors);
    }

    // ------------------------------------------------------------------ LZW

    static void Lzw(byte[] data, int minCode, Stream output)
    {
        int clear = 1 << minCode, eoi = clear + 1;
        int codeSize = minCode + 1, maxCode = eoi;
        var table = new int[4096 * 256];
        Array.Fill(table, -1);
        var block = new byte[255];
        int blockLen = 0, bitBuf = 0, bitCount = 0;

        void Byte(byte b)
        {
            block[blockLen++] = b;
            if (blockLen == 255) { output.WriteByte(255); output.Write(block, 0, 255); blockLen = 0; }
        }
        void Code(int code, int size)
        {
            bitBuf |= code << bitCount;
            bitCount += size;
            while (bitCount >= 8) { Byte((byte)bitBuf); bitBuf >>= 8; bitCount -= 8; }
        }

        Code(clear, codeSize);
        int cur = -1;
        foreach (byte k in data)
        {
            if (cur < 0) { cur = k; continue; }
            int key = cur << 8 | k;
            int next = table[key];
            if (next >= 0) { cur = next; continue; }
            Code(cur, codeSize);
            table[key] = ++maxCode;
            if (maxCode >= (1 << codeSize)) codeSize++;
            if (maxCode == 4095)
            {
                Code(clear, codeSize);
                Array.Fill(table, -1);
                codeSize = minCode + 1;
                maxCode = eoi;
            }
            cur = k;
        }
        if (cur >= 0) Code(cur, codeSize);
        Code(eoi, codeSize);
        if (bitCount > 0) Byte((byte)bitBuf);
        if (blockLen > 0) { output.WriteByte((byte)blockLen); output.Write(block, 0, blockLen); }
        output.WriteByte(0);
    }
}

/// <summary>Picks up to 256 colours for a picture (median cut) and finds the nearest one. Pixels are 0x00RRGGBB.</summary>
internal static class Quantizer
{
    /// <summary>Adds a pixel to a 15-bit colour histogram (count[32768], sum[32768 × 3]).</summary>
    public static void Count(uint c, int[] count, long[] sum)
    {
        int r = (int)(c >> 16) & 255, g = (int)(c >> 8) & 255, b = (int)c & 255;
        int key = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3);
        count[key]++;
        sum[key * 3] += r; sum[key * 3 + 1] += g; sum[key * 3 + 2] += b;
    }

    public static int Nearest(uint[] palette, int r, int g, int b)
    {
        int best = 0, bestD = int.MaxValue;
        for (int k = 0; k < palette.Length; k++)
        {
            uint p = palette[k];
            int dr = r - (int)(p >> 16 & 255), dg = g - (int)(p >> 8 & 255), db = b - (int)(p & 255);
            int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;      // a little nearer to how eyes weigh colours
            if (d < bestD) { bestD = d; best = k; }
        }
        return best;
    }

    public static uint[] MedianCut(int[] count, long[] sum, int colors)
    {
        var boxes = new List<List<int>> { Enumerable.Range(0, 32768).Where(k => count[k] > 0).ToList() };
        while (boxes.Count < colors)
        {
            int pick = -1;
            long bestScore = 0;
            int bestAxis = 0;
            for (int bi = 0; bi < boxes.Count; bi++)
            {
                var box = boxes[bi];
                if (box.Count < 2) continue;
                int axis = 0, range = 0;
                for (int a = 0; a < 3; a++)
                {
                    int shift = 10 - a * 5, lo = 31, hi = 0;
                    foreach (int k in box) { int v = k >> shift & 31; if (v < lo) lo = v; if (v > hi) hi = v; }
                    if (hi - lo > range) { range = hi - lo; axis = a; }
                }
                long n = 0;
                foreach (int k in box) n += count[k];
                long score = n * (range + 1);
                if (range > 0 && score > bestScore) { bestScore = score; pick = bi; bestAxis = axis; }
            }
            if (pick < 0) break;
            var target = boxes[pick];
            int sh = 10 - bestAxis * 5;
            target.Sort((p, q) => (p >> sh & 31).CompareTo(q >> sh & 31));
            long total = 0;
            foreach (int k in target) total += count[k];
            long acc = 0;
            int cut = 1;
            for (int j = 0; j < target.Count - 1; j++)
            {
                acc += count[target[j]];
                if (acc * 2 >= total) { cut = j + 1; break; }
                cut = j + 1;
            }
            boxes[pick] = target.GetRange(0, cut);
            boxes.Add(target.GetRange(cut, target.Count - cut));
        }
        var pal = new uint[boxes.Count];
        for (int bi = 0; bi < boxes.Count; bi++)
        {
            long n = 0, r = 0, g = 0, b = 0;
            foreach (int k in boxes[bi]) { n += count[k]; r += sum[k * 3]; g += sum[k * 3 + 1]; b += sum[k * 3 + 2]; }
            if (n == 0) n = 1;
            pal[bi] = (uint)((r / n) << 16 | (g / n) << 8 | (b / n));
        }
        return pal;
    }
}
