using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

/// <summary>
/// Makes the launcher's lettering, its corner frame and the Debug Mode font from three textures on the
/// player's own disc. Follows launcher/prepare_menu.py, so both give the same pictures.
/// </summary>
internal static partial class DiscArt
{
    private const int Scale = 4; // Pixels per glyph unit in the finished sheet.
    private const int Fine = 16; // Working resolution, averaged down for smooth edges.
    private const double Smooth = .45, Edge = .35; // Glyph units.
    private const int Columns = 10, Rows = 8, GlyphWidth = 24, GlyphHeight = 32;

    private sealed class Plane(int width, int height)
    {
        public readonly int Width = width, Height = height;
        public readonly float[] Data = new float[width * height];
        public ref float this[int x, int y] => ref Data[y * Width + x];

        public Plane Crop(int left, int top, int width, int height)
        {
            var part = new Plane(width, height);
            for (int y = 0; y < height; y++)
                Array.Copy(Data, (y + top) * Width + left, part.Data, y * width, width);
            return part;
        }
    }

    public static void Write(string textures, string scenes, bool overwrite)
    {
        var large = Alpha(Load(Path.Combine(textures, "ascii.24lo.png"), Columns * GlyphWidth, Rows * GlyphHeight));
        var small = Alpha(Load(Path.Combine(textures, "ascii.12lo.png"), 128, 256));
        var corner = Load(Path.Combine(textures, "left.png"), 128, 448);
        Directory.CreateDirectory(scenes);

        var glyphs = new Plane[Columns * Rows];
        Parallel.For(0, glyphs.Length, i => glyphs[i] = i == '%' - 16
            ? Percent() // The disc's page has no percent sign.
            : Outline(large.Crop(i % Columns * GlyphWidth, i / Columns * GlyphHeight, GlyphWidth, GlyphHeight)));
        Save(Path.Combine(scenes, "Lettering.png"), Sheet(glyphs), overwrite);
        Save(Path.Combine(scenes, "DebugLettering.png"), DebugSheet(small, glyphs), overwrite);
        Save(Path.Combine(scenes, "Corners.png"), Frame(corner), overwrite);
    }

    private static (int Width, int Height, byte[] Bgra) Load(string file, int width, int height)
    {
        using var stream = File.OpenRead(file);
        var image = new FormatConvertedBitmap(
            BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
        if (image.PixelWidth < width || image.PixelHeight < height)
            throw new InvalidDataException($"Unexpected Jak 1 texture size: {file}");
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = (byte)Math.Min(255, pixels[i] * 2); // The PS2 treats 128 as solid.
        return (image.PixelWidth, image.PixelHeight, pixels);
    }

    private static Plane Alpha((int Width, int Height, byte[] Bgra) image)
    {
        var plane = new Plane(image.Width, image.Height);
        for (int i = 0; i < plane.Data.Length; i++)
            plane.Data[i] = image.Bgra[i * 4 + 3];
        return plane;
    }

    // Each output sample is a short weighted run of input samples.
    private readonly record struct Taps(int First, float[] Weights);

    private static double Cubic(double x)
    {
        const double a = -.5;
        x = Math.Abs(x);
        return x < 1 ? ((a + 2) * x - (a + 3)) * x * x + 1 : x < 2 ? (((x - 5) * x + 8) * x - 4) * a : 0;
    }

    private static double Lanczos(double x)
    {
        static double Sinc(double v) => v == 0 ? 1 : Math.Sin(v * Math.PI) / (v * Math.PI);
        return Math.Abs(x) < 3 ? Sinc(x) * Sinc(x / 3) : 0;
    }

    private static Taps[] Resampler(int from, int to, Func<double, double> kernel, double support)
    {
        double step = (double)from / to, widen = Math.Max(1, step);
        var taps = new Taps[to];
        for (int i = 0; i < to; i++)
        {
            double centre = (i + .5) * step;
            int first = Math.Max(0, (int)(centre - support * widen + .5));
            int last = Math.Min(from, (int)(centre + support * widen + .5));
            var weights = new double[last - first];
            for (int k = 0; k < weights.Length; k++)
                weights[k] = kernel((first + k + .5 - centre) / widen);
            double total = weights.Sum();
            taps[i] = new(first, weights.Select(w => (float)(w / total)).ToArray());
        }
        return taps;
    }

    /// <summary>Folds a Gaussian blur of the output into the resampler, so both cost one pass.</summary>
    private static Taps[] Blurred(Taps[] taps, int from, double sigma)
    {
        int reach = (int)Math.Ceiling(sigma * 3.5);
        var bell = Enumerable.Range(-reach, 2 * reach + 1).Select(i => Math.Exp(-.5 * i * i / (sigma * sigma))).ToArray();
        double total = bell.Sum();
        var result = new Taps[taps.Length];
        for (int i = 0; i < taps.Length; i++)
        {
            var sum = new double[from];
            for (int k = -reach; k <= reach; k++)
            {
                var (first, weights) = taps[Math.Clamp(i + k, 0, taps.Length - 1)];
                for (int j = 0; j < weights.Length; j++)
                    sum[first + j] += weights[j] * bell[k + reach] / total;
            }
            int start = Array.FindIndex(sum, w => w != 0), end = Array.FindLastIndex(sum, w => w != 0);
            result[i] = new(start, sum[start..(end + 1)].Select(w => (float)w).ToArray());
        }
        return result;
    }

    private static Plane Apply(Plane source, Taps[] across, Taps[] down)
    {
        var middle = new Plane(across.Length, source.Height);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < across.Length; x++)
            {
                var (first, weights) = across[x];
                float sum = 0;
                for (int k = 0; k < weights.Length; k++)
                    sum += source[first + k, y] * weights[k];
                middle[x, y] = sum;
            }
        var result = new Plane(across.Length, down.Length);
        for (int y = 0; y < down.Length; y++)
        {
            var (first, weights) = down[y];
            var row = result.Data.AsSpan(y * result.Width, result.Width);
            for (int k = 0; k < weights.Length; k++)
            {
                float weight = weights[k];
                var from = middle.Data.AsSpan((first + k) * result.Width, result.Width);
                for (int x = 0; x < row.Length; x++)
                    row[x] += from[x] * weight;
            }
        }
        foreach (ref float value in result.Data.AsSpan())
            value = Math.Clamp(value, 0, 255);
        return result;
    }

    private static Plane Average(Plane source, int block)
    {
        var result = new Plane(source.Width / block, source.Height / block);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                result[x / block, y / block] += source[x, y] / (block * block);
        return result;
    }

    private static readonly Lazy<(Taps[] Across, Taps[] Down)> Enlarge = new(() =>
        (Blurred(Resampler(32, 32 * Fine, Cubic, 2), 32, Smooth * Fine), Blurred(Resampler(40, 40 * Fine, Cubic, 2), 40, Smooth * Fine)));

    /// <summary>Traces the half-coverage contour of an antialiased glyph.</summary>
    private static Plane Outline(Plane glyph)
    {
        var cell = new Plane(32, 40); // Keep the blur clear of the borders.
        for (int y = 0; y < GlyphHeight; y++)
            for (int x = 0; x < GlyphWidth; x++)
                cell[x + 4, y + 4] = glyph[x, y];
        // Half range, centred on 128, leaves headroom for the corrections below.
        var guess = new Plane(32, 40);
        for (int i = 0; i < guess.Data.Length; i++)
            guess.Data[i] = 64 + MathF.Floor(cell.Data[i] / 2);
        for (int pass = 0; ; pass++)
        {
            var big = Apply(guess, Enlarge.Value.Across, Enlarge.Value.Down);
            foreach (ref float value in big.Data.AsSpan())
                value = MathF.Round(Math.Clamp((value - 127.5f) * (float)(4 / Edge) + 127.5f, 0, 255));
            if (pass == 2)
                return Average(big.Crop(4 * Fine, 4 * Fine, GlyphWidth * Fine, GlyphHeight * Fine), Fine / Scale);
            // Feed back what the contour lost, to keep corners and thin gaps.
            var lost = Average(big, Fine);
            for (int i = 0; i < guess.Data.Length; i++)
                guess.Data[i] = Math.Clamp(guess.Data[i] + (cell.Data[i] - lost.Data[i]) / 4, 0, 255);
        }
    }

    private static Plane Percent()
    {
        var plane = new Plane(GlyphWidth * Fine, GlyphHeight * Fine);
        for (int py = 0; py < plane.Height; py++)
            for (int px = 0; px < plane.Width; px++)
            {
                double x = (px + .5) / Fine, y = (py + .5) / Fine;
                double dx = 17, dy = -24, length = Math.Sqrt(dx * dx + dy * dy);
                double along = ((x - 3.5) * dx + (y - 28.5) * dy) / length, off = Math.Abs((x - 3.5) * dy - (y - 28.5) * dx) / length;
                bool ink = along >= 0 && along <= length && off <= 1.5;
                foreach (var (left, top) in new[] { (1, 4), (13, 18) })
                {
                    double u = x - left - 5, v = y - top - 5.5;
                    ink |= u * u / 25 + v * v / 30.25 <= 1 && u * u / 4 + v * v / 6.25 >= 1;
                }
                plane[px, py] = ink ? 255 : 0;
            }
        return Average(plane, Fine / Scale);
    }

    private static BitmapSource Sheet(Plane[] glyphs, (Color Top, Color Bottom)[]? palette = null)
    {
        const int cellWidth = 28 * Scale, cellHeight = 36 * Scale, drop = 3 * Scale;
        (Color Top, Color Bottom)[] inks = palette ??
        [
            (Color.FromRgb(0xff, 0xfb, 0xe4), Color.FromRgb(0x75, 0x87, 0x7a)),
            (Color.FromRgb(0xff, 0xf4, 0x2a), Color.FromRgb(0x25, 0x89, 0x2c)),
        ];
        int width = Columns * cellWidth, height = inks.Length * Rows * cellHeight;
        var pixels = new byte[width * height * 4];
        for (int mode = 0; mode < inks.Length; mode++)
            for (int i = 0; i < glyphs.Length; i++)
                for (int y = 0; y < cellHeight; y++)
                    for (int x = 0; x < cellWidth; x++)
                    {
                        var glyph = glyphs[i];
                        float At(int gx, int gy) =>
                            gx >= 0 && gy >= 0 && gx < glyph.Width && gy < glyph.Height ? MathF.Round(glyph[gx, gy]) / 255 : 0;
                        float ink = At(x, y), shadow = At(x - drop, y - drop) * (1 - ink), alpha = ink + shadow;
                        if (alpha == 0) continue;
                        float down = Math.Clamp(((y + .5f) / glyph.Height * 256 - .5f) / 255, 0, 1);
                        byte Mix(byte top, byte bottom, byte dark) =>
                            (byte)MathF.Round(((top + (bottom - top) * down) * ink + dark * shadow) / alpha);
                        int at = (((i / Columns + mode * Rows) * cellHeight + y) * width + i % Columns * cellWidth + x) * 4;
                        pixels[at] = Mix(inks[mode].Top.B, inks[mode].Bottom.B, 3);
                        pixels[at + 1] = Mix(inks[mode].Top.G, inks[mode].Bottom.G, 5);
                        pixels[at + 2] = Mix(inks[mode].Top.R, inks[mode].Bottom.R, 9);
                        pixels[at + 3] = (byte)MathF.Round(alpha * 255);
                    }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    // Advances from *font12-table* in goal_src/jak1/engine/gfx/font.gc at 8x coverage. Bitmap
    // bounds alone let shapes such as H, W and two adjacent Ls touch.
    private const string DebugLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private static readonly int[] DebugAdvances =
    [
        69, 60, 54, 63, 54, 57, 60, 54, 30, 60, 60, 63, 78, 60, 60, 54, 60, 63, 51, 54, 60, 60, 72, 69, 54, 54,
        57, 54, 48, 54, 51, 51, 69, 54, 36, 54, 57, 39, 74, 57, 48, 54, 60, 48, 42, 48, 51, 54, 72, 54, 66, 48,
        66, 45, 66, 66, 66, 66, 66, 72, 72, 60,
    ];

    /// <summary>Keeps the game's 12x16 debug grid and its punctuation, with the larger letters drawn in.</summary>
    private static BitmapSource DebugSheet(Plane small, Plane[] glyphs)
    {
        const int width = 1024, height = 2048, unit = 8;
        var mask = Apply(small.Crop(0, 0, 128, 256), Blurred(Resampler(128, width, Cubic, 2), 128, 2.2),
            Blurred(Resampler(256, height, Cubic, 2), 256, 2.2));
        foreach (ref float value in mask.Data.AsSpan())
            value = Math.Clamp((value - 98) * 5, 0, 255);
        for (int n = 0; n < DebugLetters.Length; n++)
        {
            char letter = DebugLetters[n];
            var ink = glyphs[char.ToUpperInvariant(letter) - 16];
            int left = ink.Width, top = ink.Height, right = 0, bottom = 0;
            for (int y = 0; y < ink.Height; y++)
                for (int x = 0; x < ink.Width; x++)
                    if (ink[x, y] >= .5f)
                        (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
            if (right == 0) continue;
            // Small capitals preserve the case distinction at the original advances. Leave
            // half a texel at the edges for filtering and the shadow.
            int w = DebugAdvances[n] - 10, h = char.IsLower(letter) ? 81 : 99;
            var shape = Apply(ink.Crop(left, top, right - left, bottom - top),
                Resampler(right - left, w, Lanczos, 3), Resampler(bottom - top, h, Lanczos, 3));
            int slot = letter - 16, cx = slot % 10 * 12 * unit, cy = slot / 10 * 16 * unit;
            for (int y = 0; y < 16 * unit; y++)
                for (int x = 0; x < 12 * unit; x++)
                    mask[cx + x, cy + y] = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    mask[cx + unit + x, cy + 109 - h + y] = shape[x, y];
        }
        var pixels = Array.ConvertAll(mask.Data, value => (byte)MathF.Round(value));
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
    }

    private static BitmapSource Frame((int Width, int Height, byte[] Bgra) corner)
    {
        const int width = 1024, height = 448, side = 128;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < side; x++)
            {
                var from = corner.Bgra.AsSpan((y * corner.Width + x) * 4, 4);
                from.CopyTo(pixels.AsSpan((y * width + x) * 4));
                from.CopyTo(pixels.AsSpan((y * width + width - 1 - x) * 4));
            }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    private static void Save(string file, BitmapSource image, bool overwrite)
    {
        if (!overwrite && File.Exists(file)) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        var temporary = file + ".tmp";
        using (var stream = File.Create(temporary))
            encoder.Save(stream);
        File.Move(temporary, file, overwrite: true);
    }
}
