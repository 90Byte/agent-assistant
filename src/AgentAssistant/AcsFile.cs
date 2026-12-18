// Agent Assistant — SPDX-License-Identifier: GPL-3.0-or-later
// Parser for Microsoft Agent character files (.acs).
// The format layout and the image decompression algorithm are ported to C# from the
// packages/acs implementation of vivify (MIT, https://github.com/kbennett2000/vivify). See THIRD_PARTY_NOTICES.md.
// This repository contains no .acs files; it only reads files the user obtained.
// No UI framework dependency (shared by Windows and macOS).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AgentAssistant;

/// <summary>BGRA pixels, rows top to bottom (transparent = all zero).</summary>
public sealed class AcsImage
{
    public int Width, Height;
    public byte[] Bgra = Array.Empty<byte>();
}

public sealed class AcsFrameImage
{
    public int ImageIndex;
    public int X, Y;
}

public sealed class AcsBranch
{
    public int FrameIndex;
    public int Probability; // 0-100
}

public sealed class AcsFrame
{
    public List<AcsFrameImage> Images = new();
    public int SoundIndex = -1;
    public int DurationMs;
    public int ExitFrame = -1;
    public List<AcsBranch> Branches = new();
}

public sealed class AcsAnimation
{
    public string Name = "";
    /// <summary>0 = use the return animation, 1 = use exit branches, 2 = none.</summary>
    public int TransitionType;
    public string? ReturnAnimation;
    public List<AcsFrame> Frames = new();

    /// <summary>Playable length, ignoring trailing frames without images.</summary>
    public int PlayableLength
    {
        get
        {
            int n = Frames.Count;
            while (n > 0 && Frames[n - 1].Images.Count == 0) n--;
            return n;
        }
    }
}

public sealed class AcsFile
{
    private const uint Signature = 0xABCDABC3;
    private const uint StyleTts = 0x20;
    private const uint StyleBalloon = 0x200;

    public string Name { get; private set; } = "";
    public int Width { get; private set; }
    public int Height { get; private set; }
    public List<AcsImage?> Images { get; } = new();
    public Dictionary<string, AcsAnimation> Animations { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>State name (spaces removed, lower case) -> animation names. E.g. idlinglevel1, showing, hiding</summary>
    public Dictionary<string, List<string>> States { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<byte[]> Sounds { get; } = new();

    private readonly byte[] _b;
    private int _p;

    private AcsFile(byte[] bytes) { _b = bytes; }

    public static AcsFile Load(string path) => Parse(File.ReadAllBytes(path));

    public static AcsFile Parse(byte[] bytes)
    {
        var f = new AcsFile(bytes);
        f.ParseAll();
        return f;
    }

    // ---------------- Low-level reading ----------------
    private byte U8() => _b[_p++];
    private ushort U16() { var v = BitConverter.ToUInt16(_b, _p); _p += 2; return v; }
    private short I16() { var v = BitConverter.ToInt16(_b, _p); _p += 2; return v; }
    private uint U32() { var v = BitConverter.ToUInt32(_b, _p); _p += 4; return v; }
    private int I32() { var v = BitConverter.ToInt32(_b, _p); _p += 4; return v; }
    private void Skip(int n) => _p += n;

    /// <summary>u32 character count + UTF-16LE, followed by one NUL when not empty.</summary>
    private string Str()
    {
        uint len = U32();
        if (len == 0) return "";
        if (len > 1_000_000) throw new InvalidDataException("Invalid string length.");
        var s = Encoding.Unicode.GetString(_b, _p, (int)len * 2);
        _p += (int)len * 2 + 2;
        return s;
    }

    // ---------------- Main structure ----------------
    private void ParseAll()
    {
        if (_b.Length < 36 || U32() != Signature)
            throw new InvalidDataException(L.T("err.notAcs"));

        var loc = new (int off, int size)[4];
        for (int i = 0; i < 4; i++) loc[i] = ((int)U32(), (int)U32());

        // Character info
        _p = loc[0].off;
        U16(); U16(); // version
        int namesOffset = (int)U32();
        U32(); // names size
        Skip(16); // GUID
        Width = U16();
        Height = U16();
        int transparent = U8();
        uint style = U32();
        U32(); // unknown

        if ((style & StyleTts) != 0) SkipVoice();
        if ((style & StyleBalloon) != 0) SkipBalloon();

        int palCount = (int)U32();
        var palette = new (byte r, byte g, byte b)[Math.Max(palCount, 256)];
        for (int i = 0; i < palCount; i++)
        {
            byte b = U8(), g = U8(), r = U8();
            U8();
            if (i < palette.Length) palette[i] = (r, g, b);
        }

        if (U8() != 0) // tray icon
        {
            Skip((int)U32());
            Skip((int)U32());
        }

        int stateCount = U16();
        for (int i = 0; i < stateCount; i++)
        {
            var name = NormalizeState(Str());
            int gc = U16();
            var list = new List<string>();
            for (int g = 0; g < gc; g++) list.Add(Str());
            States[name] = list;
        }

        if (namesOffset > 0 && namesOffset < _b.Length)
        {
            try
            {
                _p = namesOffset;
                int nc = U16();
                for (int i = 0; i < nc; i++)
                {
                    int lang = U16();
                    var n = Str();
                    Str(); Str();
                    // Prefer the English (0x09) name, otherwise the first one
                    if (n.Length > 0 && (Name.Length == 0 || (lang & 0x3FF) == 0x09)) Name = n;
                }
            }
            catch { }
        }

        ReadImages(loc[2].off, palette, transparent);
        ReadAnimations(loc[1].off);
        if (loc[3].size > 0) ReadSounds(loc[3].off);
    }

    /// <summary>Composites a frame's images in list order (later ones on top) into a character-sized BGRA buffer.</summary>
    public byte[] Composite(AcsFrame fr, bool reverseLayers = false)
    {
        int W = Math.Max(1, Width), H = Math.Max(1, Height);
        var buf = new byte[W * H * 4];
        int n = fr.Images.Count;
        for (int k = 0; k < n; k++)
        {
            var fi = fr.Images[reverseLayers ? n - 1 - k : k];
            if (fi.ImageIndex < 0 || fi.ImageIndex >= Images.Count) continue;
            var img = Images[fi.ImageIndex];
            if (img == null) continue;
            for (int y = 0; y < img.Height; y++)
            {
                int ty = fi.Y + y;
                if (ty < 0 || ty >= H) continue;
                for (int x = 0; x < img.Width; x++)
                {
                    int tx = fi.X + x;
                    if (tx < 0 || tx >= W) continue;
                    int s = (y * img.Width + x) * 4;
                    if (img.Bgra[s + 3] == 0) continue;
                    int d = (ty * W + tx) * 4;
                    buf[d] = img.Bgra[s]; buf[d + 1] = img.Bgra[s + 1]; buf[d + 2] = img.Bgra[s + 2]; buf[d + 3] = 255;
                }
            }
        }
        return buf;
    }

    public static string NormalizeState(string s) => s.Replace(" ", "").ToLowerInvariant();

    private void SkipVoice()
    {
        Skip(16 + 16); // engine GUID, mode GUID
        I32(); I16(); // speed, pitch
        if (U8() != 0)
        {
            U16(); Str(); U16(); U16(); Str();
        }
    }

    private void SkipBalloon()
    {
        U8(); U8();
        Skip(12); // fg, bg, border
        Str();
        I32(); U16(); U16(); U16();
    }

    private void ReadImages(int offset, (byte r, byte g, byte b)[] palette, int transparent)
    {
        _p = offset;
        int count = (int)U32();
        var offsets = new int[count];
        for (int i = 0; i < count; i++)
        {
            offsets[i] = (int)U32();
            U32(); U32();
        }
        foreach (var off in offsets)
        {
            try { Images.Add(ReadImage(off, palette, transparent)); }
            catch { Images.Add(null); }
        }
    }

    private AcsImage? ReadImage(int offset, (byte r, byte g, byte b)[] palette, int transparent)
    {
        _p = offset;
        U8();
        int w = U16(), h = U16();
        bool compressed = U8() != 0;
        int len = (int)U32();
        if (w <= 0 || h <= 0) return null;
        var data = new ReadOnlySpan<byte>(_b, _p, Math.Min(len, _b.Length - _p));

        int stride = (w + 3) & ~3;
        int size = stride * h;
        byte[] idx;
        if (compressed) idx = Decompress(data, size);
        else
        {
            idx = new byte[size];
            data[..Math.Min(size, data.Length)].CopyTo(idx);
        }

        // Bottom-up indexed rows -> top-down BGRA
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int src = (h - 1 - y) * stride;
            int dst = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int i = idx[src + x];
                if (i == transparent) { dst += 4; continue; }
                var c = palette[i];
                px[dst++] = c.b; px[dst++] = c.g; px[dst++] = c.r; px[dst++] = 255;
            }
        }
        return new AcsImage { Width = w, Height = h, Bgra = px };
    }

    private void ReadAnimations(int offset)
    {
        _p = offset;
        int count = (int)U32();
        var entries = new List<(string name, int off)>();
        for (int i = 0; i < count; i++)
        {
            var name = Str();
            int off = (int)U32();
            U32();
            entries.Add((name, off));
        }
        foreach (var (name, off) in entries)
        {
            try
            {
                var a = ReadAnimation(off);
                if (name.Length > 0) a.Name = name;
                Animations[a.Name] = a;
            }
            catch { }
        }
    }

    private AcsAnimation ReadAnimation(int offset)
    {
        _p = offset;
        var a = new AcsAnimation { Name = Str(), TransitionType = U8() };
        var ret = Str();
        if (a.TransitionType != 1 && a.TransitionType != 2 && ret.Length > 0) a.ReturnAnimation = ret;
        int fc = U16();
        for (int f = 0; f < fc; f++)
        {
            var fr = new AcsFrame();
            int ic = U16();
            for (int i = 0; i < ic; i++)
                fr.Images.Add(new AcsFrameImage { ImageIndex = (int)U32(), X = I16(), Y = I16() });
            fr.SoundIndex = I16();
            fr.DurationMs = U16() * 10;
            fr.ExitFrame = I16();
            int bc = U8();
            for (int b = 0; b < bc; b++)
            {
                uint packed = U32();
                fr.Branches.Add(new AcsBranch { FrameIndex = (int)(packed & 0xFFFF), Probability = (int)Math.Min(100, packed >> 16) });
            }
            int oc = U8();
            Skip(oc * 14); // mouth overlays (lip sync) are not used
            a.Frames.Add(fr);
        }
        return a;
    }

    private void ReadSounds(int offset)
    {
        _p = offset;
        int count = (int)U32();
        var refs = new List<(int off, int size)>();
        for (int i = 0; i < count; i++)
        {
            refs.Add(((int)U32(), (int)U32()));
            U32();
        }
        foreach (var (off, size) in refs)
        {
            if (off >= 0 && size > 0 && off + size <= _b.Length)
                Sounds.Add(_b.AsSpan(off, size).ToArray());
            else
                Sounds.Add(Array.Empty<byte>());
        }
    }

    // ---------------- Image decompression (bit-stream LZ77) ----------------

    private static uint U32At(ReadOnlySpan<byte> a, int p)
    {
        uint b0 = p >= 0 && p < a.Length ? a[p] : 0u;
        uint b1 = p + 1 >= 0 && p + 1 < a.Length ? a[p + 1] : 0u;
        uint b2 = p + 2 >= 0 && p + 2 < a.Length ? a[p + 2] : 0u;
        uint b3 = p + 3 >= 0 && p + 3 < a.Length ? a[p + 3] : 0u;
        return b0 | (b1 << 8) | (b2 << 16) | (b3 << 24);
    }

    private static bool Bit(uint q, int n) => n < 32 && (q & (1u << n)) != 0;
    private static uint Shr(uint q, int n) => n >= 32 ? 0 : q >> n;

    public static byte[] Decompress(ReadOnlySpan<byte> src, int targetSize)
    {
        var output = new byte[targetSize];
        if (src.Length <= 7 || src[0] != 0) throw new InvalidDataException("Invalid compressed image header.");
        int tail = 1;
        for (; src[src.Length - tail] == 0xFF; tail++) if (tail > 6) break;
        if (tail < 6) throw new InvalidDataException("Invalid compressed image trailer.");

        int srcPos = 5, bit = 0, outPos = 0;
        while (srcPos < src.Length && outPos < targetSize)
        {
            uint quad = U32At(src, srcPos - 4);
            if (Bit(quad, bit))
            {
                int srcOffset = 1;
                if (Bit(quad, bit + 1))
                {
                    if (Bit(quad, bit + 2))
                    {
                        if (Bit(quad, bit + 3))
                        {
                            quad = Shr(quad, bit + 4) & 0x000FFFFF;
                            if (quad == 0x000FFFFF) break; // end marker
                            quad += 4673;
                            bit += 24;
                            srcOffset = 2;
                        }
                        else
                        {
                            quad = (Shr(quad, bit + 4) & 0x00000FFF) + 577;
                            bit += 16;
                        }
                    }
                    else
                    {
                        quad = (Shr(quad, bit + 3) & 0x000001FF) + 65;
                        bit += 12;
                    }
                }
                else
                {
                    quad = (Shr(quad, bit + 2) & 0x0000003F) + 1;
                    bit += 8;
                }
                int distance = (int)quad;
                srcPos += bit >> 3;
                bit &= 7;

                uint runBits = U32At(src, srcPos - 4);
                int runCount = 0;
                while (Bit(runBits, bit + runCount))
                {
                    runCount++;
                    if (runCount > 11) break;
                }
                int runLen = (int)(Shr(runBits, bit + runCount + 1) & ((1u << runCount) - 1));
                runLen += 1 << runCount;
                runLen += srcOffset;
                bit += runCount * 2 + 1;

                if (outPos + runLen > targetSize) break;
                if (outPos - distance < 0) break;
                for (; runLen > 0; runLen--, outPos++) output[outPos] = output[outPos - distance];
            }
            else
            {
                output[outPos++] = (byte)(Shr(quad, bit + 1) & 0xFF);
                bit += 9;
            }
            srcPos += bit >> 3;
            bit &= 7;
        }
        return output;
    }
}
