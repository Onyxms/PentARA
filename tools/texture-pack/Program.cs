// texture-pack: turns a PNG into a .ktx2 texture that stays compressed on the graphics card, as the game's own part textures do.
// A PNG takes 4 bytes a pixel there, this 1 byte a pixel. The smaller sizes (mipmaps) are made here as well.
//
//   dotnet run -c Release -- <in.png> <out.ktx2> color|data|normal
//
// color and data become BC7 (color is averaged as light for the smaller sizes), normal becomes BC5.
// Needs the game's folder in KSA_DIR: its Ktx.dll packs the file (Zstandard).
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

if (args.Length < 3 || args[2] is not ("color" or "data" or "normal")) { Console.WriteLine("texture-pack <in.png> <out.ktx2> color|data|normal"); return 1; }
var kind = args[2];
var game = Environment.GetEnvironmentVariable("KSA_DIR") ?? throw new Exception("set KSA_DIR to the game's folder");

using var bitmap = new Bitmap(args[0]);
int w = bitmap.Width, h = bitmap.Height;
if (w % 4 != 0 || h % 4 != 0) throw new Exception("the size has to be a multiple of 4");
var raw = new int[w * h];
var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
for (var y = 0; y < h; y++) Marshal.Copy(bits.Scan0 + y * bits.Stride, raw, y * w, w);
bitmap.UnlockBits(bits);
var level = new float[w * h * 3];   // 0 to 255
for (var i = 0; i < raw.Length; i++) { level[i * 3] = raw[i] >> 16 & 255; level[i * 3 + 1] = raw[i] >> 8 & 255; level[i * 3 + 2] = raw[i] & 255; }

var levels = new List<byte[]>();
for (int lw = w, lh = h; ;)
{
    var (data, error) = Encode(level, lw, lh, kind == "normal");
    if (levels.Count == 0) Console.WriteLine($"{Path.GetFileName(args[0])}: {w}x{h}, quality {10 * Math.Log10(255 * 255 / Math.Max(error, 1e-9)):F1} dB");
    levels.Add(data);
    if (lw == 1 && lh == 1) break;
    level = Half(level, ref lw, ref lh, kind);
}
Write(args[1], levels);
Console.WriteLine($"{new FileInfo(args[0]).Length / 1024} KB -> {new FileInfo(args[1]).Length / 1024} KB on disk, {levels.Sum(l => (long)l.Length) / 1024} KB on the graphics card");
return 0;

static float[] Half(float[] from, ref int w, ref int h, string kind)
{
    int nw = Math.Max(w / 2, 1), nh = Math.Max(h / 2, 1), ow = w, oh = h;
    var to = new float[nw * nh * 3];
    Parallel.For(0, nh, y =>
    {
        Span<double> sum = stackalloc double[3];
        for (var x = 0; x < nw; x++)
        {
            sum.Clear();
            for (var k = 0; k < 4; k++)
            {
                var at = (Math.Min(y * 2 + k / 2, oh - 1) * ow + Math.Min(x * 2 + k % 2, ow - 1)) * 3;
                for (var c = 0; c < 3; c++) sum[c] += kind == "color" ? Math.Pow(from[at + c] / 255.0, 2.2) : from[at + c];
            }
            for (var c = 0; c < 3; c++) sum[c] = kind == "color" ? Math.Pow(sum[c] / 4, 1 / 2.2) * 255 : sum[c] / 4;
            if (kind == "normal")
            {
                double a = sum[0] / 127.5 - 1, b = sum[1] / 127.5 - 1, d = sum[2] / 127.5 - 1, length = Math.Sqrt(a * a + b * b + d * d);
                if (length > 1e-6) { sum[0] = (a / length + 1) * 127.5; sum[1] = (b / length + 1) * 127.5; sum[2] = (d / length + 1) * 127.5; }
            }
            for (var c = 0; c < 3; c++) to[(y * nw + x) * 3 + c] = (float)sum[c];
        }
    });
    (w, h) = (nw, nh);
    return to;
}

static (byte[] Data, double Error) Encode(float[] image, int w, int h, bool normal)
{
    int bw = (w + 3) / 4, bh = (h + 3) / 4;
    var data = new byte[bw * bh * 16];
    var errors = new double[bh];
    Parallel.For(0, bh, by =>
    {
        var px = new double[16 * 3];
        for (var bx = 0; bx < bw; bx++)
        {
            for (var i = 0; i < 16; i++)
            {
                var at = (Math.Min(by * 4 + i / 4, h - 1) * w + Math.Min(bx * 4 + i % 4, w - 1)) * 3;
                for (var c = 0; c < 3; c++) px[i * 3 + c] = image[at + c];
            }
            var block = data.AsSpan((by * bw + bx) * 16, 16);
            if (normal) errors[by] += Bc4(px, 0, block[..8]) + Bc4(px, 1, block[8..]);
            else errors[by] += Bc7(px, block);
        }
    });
    return (data, errors.Sum() / ((double)bw * bh * 16 * (normal ? 2 : 3)));
}

// One channel: 8 values between two ends
static double Bc4(double[] px, int channel, Span<byte> block)
{
    double lo = 255, hi = 0;
    for (var i = 0; i < 16; i++) { lo = Math.Min(lo, px[i * 3 + channel]); hi = Math.Max(hi, px[i * 3 + channel]); }
    int b = (int)Math.Floor(lo), a = (int)Math.Ceiling(hi);
    if (a == b) { if (a < 255) a++; else b--; }   // a > b picks the mode with 8 values
    ulong indices = 0; double error = 0;
    for (var i = 0; i < 16; i++)
    {
        double v = px[i * 3 + channel], best = 1e18; ulong pick = 0;
        for (var k = 0; k < 8; k++)
        {
            var e = (k == 0 ? a : k == 1 ? b : ((8 - k) * a + (k - 1) * b) / 7.0) - v;
            if (e * e < best) { best = e * e; pick = (ulong)k; }
        }
        indices |= pick << (3 * i); error += best;
    }
    block[0] = (byte)a; block[1] = (byte)b;
    for (var i = 0; i < 6; i++) block[2 + i] = (byte)(indices >> (8 * i));
    return error;
}

// BC7, mode 6 (one line of 16 colours) or mode 1 (two lines of 8, split in one of 64 ways): whichever is closer
static double Bc7(double[] px, Span<byte> block)
{
    Span<int> all = stackalloc int[16];
    for (var i = 0; i < 16; i++) all[i] = i;
    var one = new Line(); var error = one.Fit(px, all, 6);
    if (error < 16 * 3 * 0.5) { Mode6(one, block); return error; }

    // the two-line way: guess the best few splits from how well each half lies on a line, then fit those properly
    Span<double> guess = stackalloc double[64];
    Span<int> half = stackalloc int[16];
    for (var p = 0; p < 64; p++)
        for (var s = 0; s < 2; s++)
        {
            var n = 0; for (var i = 0; i < 16; i++) if ((Tables.Split[p] >> i & 1) == s) half[n++] = i;
            guess[p] += Line.Spread(px, half[..n]);
        }
    Line bestA = new(), bestB = new(); var split = -1;
    for (var attempt = 0; attempt < 6; attempt++)
    {
        var p = 0; for (var q = 1; q < 64; q++) if (guess[q] < guess[p]) p = q;
        guess[p] = double.MaxValue;
        Line a = new(), b = new(); int n = 0;
        for (var i = 0; i < 16; i++) if ((Tables.Split[p] >> i & 1) == 0) half[n++] = i;
        var e = a.Fit(px, half[..n], 1); n = 0;
        if (e >= error) continue;
        for (var i = 0; i < 16; i++) if ((Tables.Split[p] >> i & 1) == 1) half[n++] = i;
        e += b.Fit(px, half[..n], 1);
        if (e < error) { error = e; bestA = a; bestB = b; split = p; }
    }
    if (split < 0) Mode6(one, block); else Mode1(bestA, bestB, split, block);
    return error;
}

static void Mode6(Line line, Span<byte> block)
{
    if (line.Index[0] >= 8) line.Turn(15);   // the first pixel's top bit is not stored
    var w = new Bits(block);
    w.Put(1 << 6, 7);
    for (var c = 0; c < 3; c++) { w.Put(line.A[c] >> 1, 7); w.Put(line.B[c] >> 1, 7); }
    w.Put(127, 7); w.Put(127, 7);            // not see-through
    w.Put(1, 1); w.Put(1, 1);
    for (var i = 0; i < 16; i++) w.Put(line.Index[i], i == 0 ? 3 : 4);
}

static void Mode1(Line a, Line b, int split, Span<byte> block)
{
    int anchor = Tables.Anchor[split];
    if (a.Index[0] >= 4) a.Turn(7);
    if (b.Index[anchor] >= 4) b.Turn(7);
    var w = new Bits(block);
    w.Put(2, 2); w.Put(split, 6);
    for (var c = 0; c < 3; c++) { w.Put(a.A[c] >> 1, 6); w.Put(a.B[c] >> 1, 6); w.Put(b.A[c] >> 1, 6); w.Put(b.B[c] >> 1, 6); }
    w.Put(a.Low, 1); w.Put(b.Low, 1);
    for (var i = 0; i < 16; i++) w.Put(((Tables.Split[split] >> i & 1) == 0 ? a : b).Index[i], i == 0 || i == anchor ? 2 : 3);
}

void Write(string path, List<byte[]> data)
{
    var normal = kind == "normal";
    var dfd = normal
        ? new uint[] { 60, 0, 0x00380002, 0x00010184, 0x00000303, 0x00000010, 0, 0x003F0000, 0, 0, 0xFFFFFFFF, 0x013F0040, 0, 0, 0xFFFFFFFF }
        : new uint[] { 44, 0, 0x00280002, 0x00010186, 0x00000303, 0x00000010, 0, 0x007F0000, 0, 0, 0xFFFFFFFF };
    var file = new MemoryStream(); var o = new BinaryWriter(file);
    o.Write([0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A]);
    foreach (var v in new[] { normal ? 141 : 145, 1, w, h, 0, 0, 1, data.Count, 0 }) o.Write(v);
    var dfdAt = 80 + 24 * data.Count;
    o.Write(dfdAt); o.Write(dfd.Length * 4); o.Write(0); o.Write(0); o.Write(0L); o.Write(0L);
    long at = (dfdAt + dfd.Length * 4 + 15) / 16 * 16;
    var places = new long[data.Count];
    for (var i = data.Count - 1; i >= 0; i--) { places[i] = at; at += data[i].Length; }   // the smallest first
    for (var i = 0; i < data.Count; i++) { o.Write(places[i]); o.Write((long)data[i].Length); o.Write((long)data[i].Length); }
    foreach (var v in dfd) o.Write(v);
    while (file.Position % 16 != 0) o.Write((byte)0);
    for (var i = data.Count - 1; i >= 0; i--) o.Write(data[i]);

    NativeLibrary.SetDllImportResolver(typeof(Line).Assembly, (_, _, _) => NativeLibrary.Load(Path.Combine(game, "Ktx.dll")));
    var bytes = file.ToArray();
    Check(Ktx.ktxTexture2_CreateFromMemory(bytes, bytes.Length, 1, out var texture));
    Check(Ktx.ktxTexture2_DeflateZstd(texture, 20));
    Check(Ktx.ktxTexture_WriteToNamedFile(texture, path));
    static void Check(int result) { if (result != 0) throw new Exception($"Ktx.dll error {result}"); }
}

static class Ktx
{
    [DllImport("Ktx", EntryPoint = "ktxTexture2_CreateFromMemory1")] public static extern int ktxTexture2_CreateFromMemory(byte[] bytes, nint size, uint flags, out nint texture);
    [DllImport("Ktx", EntryPoint = "ktxTexture2_DeflateZstd1")] public static extern int ktxTexture2_DeflateZstd(nint texture, uint level);
    [DllImport("Ktx", EntryPoint = "ktxTexture_WriteToNamedFile1")] public static extern int ktxTexture_WriteToNamedFile(nint texture, [MarshalAs(UnmanagedType.LPStr)] string path);
}

ref struct Bits(Span<byte> to)
{
    private readonly Span<byte> _to = to;
    private int _at;
    public void Put(int value, int count) { for (var i = 0; i < count; i++, _at++) _to[_at >> 3] |= (byte)((value >> i & 1) << (_at & 7)); }
}

// Two end colours, and for each pixel how far it is from one to the other
sealed class Line
{
    public int[] A = new int[3], B = new int[3], Index = new int[16];
    public int Low = 1;
    private static readonly int[] Steps16 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 }, Steps8 = { 0, 9, 18, 27, 37, 46, 55, 64 };

    public void Turn(int top) { (A, B) = (B, A); for (var i = 0; i < 16; i++) Index[i] = top - Index[i]; }

    private static void Axis(double[] px, ReadOnlySpan<int> which, Span<double> mean, Span<double> axis, out double across)
    {
        Span<double> m = stackalloc double[6]; mean.Clear(); m.Clear();
        foreach (var i in which) for (var c = 0; c < 3; c++) mean[c] += px[i * 3 + c] / which.Length;
        foreach (var i in which)
        {
            double r = px[i * 3] - mean[0], g = px[i * 3 + 1] - mean[1], b = px[i * 3 + 2] - mean[2];
            m[0] += r * r; m[1] += r * g; m[2] += r * b; m[3] += g * g; m[4] += g * b; m[5] += b * b;
        }
        axis[0] = m[0] + m[1] + m[2] + 1e-3; axis[1] = m[1] + m[3] + m[4] + 1e-3; axis[2] = m[2] + m[4] + m[5] + 1e-3;
        double length = 0;
        for (var k = 0; k < 8; k++)
        {
            double x = m[0] * axis[0] + m[1] * axis[1] + m[2] * axis[2], y = m[1] * axis[0] + m[3] * axis[1] + m[4] * axis[2], z = m[2] * axis[0] + m[4] * axis[1] + m[5] * axis[2];
            length = Math.Sqrt(x * x + y * y + z * z);
            if (length < 1e-9) break;
            axis[0] = x / length; axis[1] = y / length; axis[2] = z / length;
        }
        if (length < 1e-9) { axis[0] = axis[1] = axis[2] = 0.577; length = 0; }
        across = Math.Max(m[0] + m[3] + m[5] - length, 0);
    }

    // How far these pixels are from lying on one line
    public static double Spread(double[] px, ReadOnlySpan<int> which)
    {
        Span<double> mean = stackalloc double[3], axis = stackalloc double[3];
        Axis(px, which, mean, axis, out var across);
        return across;
    }

    public double Fit(double[] px, ReadOnlySpan<int> which, int mode)
    {
        Span<double> mean = stackalloc double[3], axis = stackalloc double[3], a = stackalloc double[3], b = stackalloc double[3];
        Axis(px, which, mean, axis, out _);
        double lo = 1e9, hi = -1e9;
        foreach (var i in which)
        {
            var t = 0.0; for (var c = 0; c < 3; c++) t += (px[i * 3 + c] - mean[c]) * axis[c];
            lo = Math.Min(lo, t); hi = Math.Max(hi, t);
        }
        for (var c = 0; c < 3; c++) { a[c] = mean[c] + axis[c] * lo; b[c] = mean[c] + axis[c] * hi; }

        var steps = mode == 6 ? Steps16 : Steps8;
        var best = double.MaxValue;
        Span<int> index = stackalloc int[16]; Span<int> qa = stackalloc int[3], qb = stackalloc int[3];
        for (var round = 0; round < 4; round++)
        {
            for (var low = mode == 6 ? 1 : 0; low < 2; low++)   // the ends share their lowest bit; in mode 6 it has to be 1 for a solid colour
            {
                for (var c = 0; c < 3; c++) { qa[c] = Quantize(a[c], mode, low); qb[c] = Quantize(b[c], mode, low); }
                var error = 0.0;
                foreach (var i in which)
                {
                    var nearest = double.MaxValue;
                    for (var k = 0; k < steps.Length; k++)
                    {
                        var e = 0.0;
                        for (var c = 0; c < 3; c++) { var d = (((64 - steps[k]) * Wide(qa[c], mode) + steps[k] * Wide(qb[c], mode) + 32) >> 6) - px[i * 3 + c]; e += d * d; }
                        if (e < nearest) { nearest = e; index[i] = k; }
                    }
                    error += nearest;
                }
                if (error >= best) continue;
                best = error; Low = low;
                for (var c = 0; c < 3; c++) { A[c] = qa[c]; B[c] = qb[c]; }
                foreach (var i in which) Index[i] = index[i];
            }
            // with these steps, the ends that fit best
            double aa = 0, ab = 0, bb = 0; Span<double> ax = stackalloc double[3], bx = stackalloc double[3]; ax.Clear(); bx.Clear();
            foreach (var i in which)
            {
                double t = steps[Index[i]] / 64.0, s = 1 - t; aa += s * s; ab += s * t; bb += t * t;
                for (var c = 0; c < 3; c++) { ax[c] += s * px[i * 3 + c]; bx[c] += t * px[i * 3 + c]; }
            }
            var det = aa * bb - ab * ab;
            if (Math.Abs(det) < 1e-9) break;
            for (var c = 0; c < 3; c++) { a[c] = (ax[c] * bb - bx[c] * ab) / det; b[c] = (bx[c] * aa - ax[c] * ab) / det; }
        }
        return best;
    }

    // Stored with the shared lowest bit at the end: 8 bits in mode 6, 7 in mode 1
    private static int Quantize(double v, int mode, int low)
    {
        var top = mode == 6 ? 127 : 63;
        var scaled = mode == 6 ? v : v * 127 / 255;
        return Math.Clamp((int)Math.Round((scaled - low) / 2), 0, top) << 1 | low;
    }
    private static int Wide(int stored, int mode) => mode == 6 ? stored : stored << 1 | stored >> 6;
}

static class Tables
{
    // BC7's 64 ways to split a block in two (bit i = the half of pixel i), and the pixel in the second half whose top bit is not stored
    public static readonly ushort[] Split =
    {
        0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
        0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
        0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
        0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22,
    };
    public static readonly byte[] Anchor =
    {
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
        6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    };
}
