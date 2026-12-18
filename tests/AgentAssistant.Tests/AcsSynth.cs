// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AgentAssistant.Tests;

/// <summary>
/// Builds a synthetic .acs file (simple shapes, not a Microsoft work) to exercise the parser,
/// the decompressor and the playback data: compressed images (literals plus back-references in
/// three distance ranges), an uncompressed image, multi-image frames, probabilistic branches,
/// exit branches, a return animation, states and a sound.
/// </summary>
public static class AcsSynth
{
    public const int W = 64, H = 80;

    public static readonly (byte R, byte G, byte B)[] Palette =
    {
        (255, 0, 255), (40, 40, 40), (230, 230, 240), (120, 130, 150),
        (255, 255, 255), (250, 200, 40), (60, 160, 80), (220, 60, 60),
    };

    /// <summary>The ACS compressed bit stream (starts at byte 1, least significant bit first).</summary>
    private sealed class Bits
    {
        private readonly List<int> _bits = new();

        public void Put(long value, int n)
        {
            for (int i = 0; i < n; i++) _bits.Add((int)((value >> i) & 1));
        }

        public void Literal(byte b)
        {
            Put(0, 1);
            Put(b, 8);
        }

        public void BackRef(int dist, int length)
        {
            Put(1, 1);
            int bias;
            if (dist <= 64) { Put(0, 1); Put(dist - 1, 6); bias = 1; }
            else if (dist <= 576) { Put(0b01, 2); Put(dist - 65, 9); bias = 1; }
            else if (dist <= 4672) { Put(0b011, 3); Put(dist - 577, 12); bias = 1; }
            else { Put(0b111, 3); Put(dist - 4673, 20); bias = 2; }
            int v = length - bias;
            if (v < 1) throw new ArgumentOutOfRangeException(nameof(length));
            int k = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)v);
            int m = v - (1 << k);
            Put((1L << k) - 1, k); // k ones
            Put(0, 1);
            Put(m, k);
        }

        public byte[] Finish()
        {
            Put(1, 1); Put(0b111, 3); Put(0xFFFFF, 20); // end marker
            while (_bits.Count % 8 != 0) _bits.Add(1);
            var output = new List<byte> { 0 }; // header byte 0
            for (int i = 0; i < _bits.Count; i += 8)
            {
                int b = 0;
                for (int j = 0; j < 8; j++) b |= _bits[i + j] << j;
                output.Add((byte)b);
            }
            output.AddRange(Enumerable.Repeat((byte)0xFF, 6));
            return output.ToArray();
        }
    }

    /// <summary>
    /// Per row: a literal first pixel plus runs of the same color (distance 1); some rows copy the
    /// previous row (distance = stride) or the row three above (distance = 3 * stride).
    /// </summary>
    public static byte[] Compress(byte[] idx, int stride, int h)
    {
        var bs = new Bits();
        Span<byte> Row(int y) => idx.AsSpan(y * stride, stride);
        for (int y = 0; y < h; y++)
        {
            var row = Row(y);
            if (y >= 3 && row.SequenceEqual(Row(y - 3)) && 3 * stride > 64) bs.BackRef(3 * stride, stride);
            else if (y >= 1 && row.SequenceEqual(Row(y - 1))) bs.BackRef(stride, stride);
            else
            {
                int x = 0;
                while (x < stride)
                {
                    bs.Literal(row[x]);
                    int run = 1;
                    while (x + run < stride && row[x + run] == row[x]) run++;
                    if (run >= 3) bs.BackRef(1, run - 1);
                    else for (int j = 1; j < run; j++) bs.Literal(row[x + j]);
                    x += run;
                }
            }
        }
        return bs.Finish();
    }

    /// <summary>8-bit indexed body image, rows bottom to top as stored in the file.</summary>
    public static (byte[] Flat, int Stride) BodyImage(int eyeDy = 0, byte mouth = 6)
    {
        int stride = (W + 3) & ~3;
        var rows = new byte[H][];
        for (int y = 0; y < H; y++)
        {
            var row = rows[y] = new byte[stride];
            for (int x = 0; x < W; x++)
            {
                if (x is >= 12 and < 52 && y is >= 10 and < 76) row[x] = (byte)(x is 12 or 51 || y is 10 or 75 ? 3 : 2);
                if (x is >= 20 and < 28 && y >= 24 + eyeDy && y < 34 + eyeDy) row[x] = (byte)(x < 26 ? 4 : 1);
                if (x is >= 36 and < 44 && y >= 24 + eyeDy && y < 34 + eyeDy) row[x] = (byte)(x < 42 ? 4 : 1);
                if (x is >= 24 and < 40 && y >= 50 && y < 50 + (mouth / 3 + 1)) row[x] = mouth;
            }
        }
        return (rows.Reverse().SelectMany(r => r).ToArray(), stride);
    }

    public static byte[] BadgeImage() =>
        Enumerable.Range(0, 12 * 12).Select(i => (byte)(i % 12 is >= 2 and < 10 && i / 12 is >= 2 and < 10 ? 5 : 0)).ToArray();

    public static byte[] Wav(int freq = 880, int ms = 80, int rate = 8000)
    {
        int n = rate * ms / 1000;
        var data = Enumerable.Range(0, n).Select(i => (byte)(128 + 60 * Math.Sin(2 * Math.PI * freq * i / rate))).ToArray();
        var w = new Writer();
        w.Raw("RIFF"u8); w.U32(36 + n); w.Raw("WAVEfmt "u8); w.U32(16);
        w.U16(1); w.U16(1); w.U32(rate); w.U32(rate); w.U16(1); w.U16(8);
        w.Raw("data"u8); w.U32(n); w.Raw(data);
        return w.ToArray();
    }

    public sealed class Writer
    {
        private readonly MemoryStream _ms = new();
        public int Length => (int)_ms.Length;
        public void U8(int v) => _ms.WriteByte((byte)v);
        public void U16(int v) { U8(v); U8(v >> 8); }
        public void I16(int v) => U16(v);
        public void U32(long v) { U16((int)(v & 0xFFFF)); U16((int)(v >> 16)); }
        public void Raw(ReadOnlySpan<byte> b) => _ms.Write(b);
        public void Str(string? text)
        {
            if (string.IsNullOrEmpty(text)) { U32(0); return; }
            U32(text.Length);
            Raw(Encoding.Unicode.GetBytes(text));
            U16(0);
        }
        public byte[] ToArray() => _ms.ToArray();
    }

    private static byte[] Frame((int Img, int X, int Y)[] images, int dur, int sound = -1, int exitFrame = -1,
                                (int Frame, int P)[]? branches = null)
    {
        var w = new Writer();
        w.U16(images.Length);
        foreach (var (img, x, y) in images) { w.U32(img); w.I16(x); w.I16(y); }
        w.I16(sound); w.U16(dur); w.I16(exitFrame);
        branches ??= Array.Empty<(int, int)>();
        w.U8(branches.Length);
        foreach (var (fi, p) in branches) w.U32(((long)p << 16) | (uint)fi);
        w.U8(0); // no mouth overlays
        return w.ToArray();
    }

    private static byte[] Anim(string name, byte[][] frames, int transition = 2, string ret = "")
    {
        var w = new Writer();
        w.Str(name); w.U8(transition); w.Str(ret); w.U16(frames.Length);
        foreach (var f in frames) w.Raw(f);
        return w.ToArray();
    }

    public static byte[] Build()
    {
        var data = new Writer();
        data.Raw(new byte[36]);

        // Images: 0 base (compressed), 1 eyes up (compressed), 2 red mouth (uncompressed), 3 badge (compressed)
        var offsets = new List<(int Off, int Len)>();
        void AddImage(int w, int h, byte[] flat, int stride, bool compressed)
        {
            var payload = compressed ? Compress(flat, stride, h) : flat;
            var im = new Writer();
            im.U8(1); im.U16(w); im.U16(h); im.U8(compressed ? 1 : 0); im.U32(payload.Length);
            im.Raw(payload); im.U32(0); im.U32(0);
            offsets.Add((data.Length, im.Length));
            data.Raw(im.ToArray());
        }
        foreach (var (eyeDy, mouth, comp) in new[] { (0, (byte)6, true), (-6, (byte)6, true), (0, (byte)7, false) })
        {
            var (flat, stride) = BodyImage(eyeDy, mouth);
            AddImage(W, H, flat, stride, comp);
        }
        AddImage(12, 12, BadgeImage(), 12, true);

        var anims = new (string Name, byte[] Blob)[]
        {
            ("RestPose", Anim("RestPose", new[] { Frame(new[] { (0, 0, 0) }, 10) })),
            ("Show", Anim("Show", new[] { Frame(new[] { (1, 0, 0) }, 30, sound: 0), Frame(new[] { (0, 0, 0) }, 30) })),
            ("GetAttention", Anim("GetAttention", new[]
            {
                Frame(new[] { (1, 0, 0) }, 20, sound: 0), Frame(new[] { (3, 4, 4), (1, 0, 0) }, 20), Frame(new[] { (1, 0, 0) }, 20),
                Frame(new[] { (3, 48, 4), (1, 0, 0) }, 20), Frame(new[] { (0, 0, 0) }, 20),
            }, transition: 1)),
            ("Congratulate", Anim("Congratulate", new[] { Frame(new[] { (2, 0, 0) }, 40), Frame(new[] { (3, 26, 60), (2, 0, 0) }, 40) },
                transition: 0, ret: "RestPose")),
            ("Idle1_1", Anim("Idle1_1", new[]
            {
                Frame(new[] { (0, 0, 0) }, 50, exitFrame: 3), Frame(new[] { (1, 0, 0) }, 30, exitFrame: 3),
                Frame(new[] { (0, 0, 0) }, 30, exitFrame: 3, branches: new[] { (1, 30) }), Frame(new[] { (0, 0, 0) }, 10),
            }, transition: 1)),
        };
        var animIndex = new List<(string, int, int)>();
        foreach (var (name, blob) in anims)
        {
            animIndex.Add((name, data.Length, blob.Length));
            data.Raw(blob);
        }

        var snd = Wav();
        int sndOff = data.Length;
        data.Raw(snd);

        var names = new Writer();
        names.U16(1); names.U16(0x0409); names.Str("TestBlob"); names.Str("synthetic test character"); names.Str("");
        int namesOff = data.Length;
        data.Raw(names.ToArray());

        var states = new (string, string[])[] { ("Showing", new[] { "Show" }), ("Idling Level 1", new[] { "Idle1_1" }), ("Hiding", Array.Empty<string>()) };
        var header = new Writer();
        header.U16(0); header.U16(2); header.U32(namesOff); header.U32(names.Length);
        header.Raw(Enumerable.Repeat((byte)0x11, 16).ToArray());
        header.U16(W); header.U16(H); header.U8(0); header.U32(0); header.U32(2);
        header.U32(256);
        for (int i = 0; i < 256; i++)
        {
            var (r, g, b) = i < Palette.Length ? Palette[i] : ((byte)0, (byte)0, (byte)0);
            header.U8(b); header.U8(g); header.U8(r); header.U8(0);
        }
        header.U8(0); // no tray icon
        header.U16(states.Length);
        foreach (var (st, gs) in states)
        {
            header.Str(st); header.U16(gs.Length);
            foreach (var g in gs) header.Str(g);
        }
        int hdrOff = data.Length;
        data.Raw(header.ToArray());

        var ai = new Writer();
        ai.U32(animIndex.Count);
        foreach (var (n, o, l) in animIndex) { ai.Str(n); ai.U32(o); ai.U32(l); }
        int aiOff = data.Length; data.Raw(ai.ToArray());

        var ii = new Writer();
        ii.U32(offsets.Count);
        foreach (var (o, l) in offsets) { ii.U32(o); ii.U32(l); ii.U32(0); }
        int iiOff = data.Length; data.Raw(ii.ToArray());

        var si = new Writer();
        si.U32(1); si.U32(sndOff); si.U32(snd.Length); si.U32(0);
        int siOff = data.Length; data.Raw(si.ToArray());

        var bytes = data.ToArray();
        var top = new Writer();
        top.U32(0xABCDABC3);
        foreach (var v in new[] { hdrOff, header.Length, aiOff, ai.Length, iiOff, ii.Length, siOff, si.Length }) top.U32(v);
        top.ToArray().CopyTo(bytes, 0);
        return bytes;
    }
}
