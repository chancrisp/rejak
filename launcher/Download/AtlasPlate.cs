using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

// Local equivalent of plate() in Build-Atlas.py. The same projection
// positions both the terrain and the selectable pickup markers in the launcher.
internal sealed class AtlasPlate
{
    const int Width = 1816, Height = 779;
    const double Aspect = 692.0 / 297;
    readonly float[] surface = new float[Width * Height];
    readonly double low, high, scale, cx, cz;
    readonly bool coast;
    readonly int seed;
    public double[] Bounds { get; }

    public AtlasPlate(GameTitle game, AtlasArea area)
    {
        if (area.Markers.Length == 0) throw new InvalidDataException($"No markers for {area.Id}.");
        double x0 = area.Markers.Min(p => p.X), x1 = area.Markers.Max(p => p.X);
        double z0 = area.Markers.Min(p => p.Z), z1 = area.Markers.Max(p => p.Z);
        low = area.Markers.Min(p => p.Y);
        high = area.Markers.Max(p => p.Y);
        double span = Math.Max(x1 - x0, Math.Max(high - low, z1 - z0));
        double pad = area.IsBonus ? 7 : Math.Clamp(span * .105, 23, 65);
        double width = Math.Max(63, Math.Max(x1 - x0 + 2 * pad, (z1 - z0 + 2 * pad) * Aspect));
        scale = Width / width;
        cx = (x0 + x1) / 2;
        cz = (z0 + z1) / 2;
        Bounds = [cx - width / 2, cz - width / (2 * Aspect), width, Height / scale];
        coast = game == GameTitle.Jak1 && area.Id is "training" or "village1" or "beach" or "misty" or "village2" or "jungle";
        seed = area.Id.Sum(c => (int)c);
        Array.Fill(surface, float.NegativeInfinity);
    }

    // Replay also visits rooms without pickups. Frame the central geometry,
    // ignoring outlying collision walls and kill planes below the terrain.
    private AtlasPlate(string room, ReadOnlySpan<Vector3> vertices)
    {
        var points = new Vector3[Math.Min(8192, vertices.Length)];
        for (int i = 0; i < points.Length; i++) points[i] = vertices[(int)((long)i * vertices.Length / points.Length)];
        var xs = points.Select(v => v.X).Order().ToArray();
        var ys = points.Select(v => v.Y).Order().ToArray();
        var zs = points.Select(v => v.Z).Order().ToArray();
        int start = points.Length / 20, end = points.Length - 1 - start;
        cx = (xs[start] + xs[end]) / 2;
        cz = (zs[start] + zs[end]) / 2;
        low = ys[start];
        high = ys[end];
        double height = Math.Max(40, Math.Max(xs[end] - xs[start], zs[end] - zs[start]));
        scale = Height / height;
        Bounds = [cx - Width / scale / 2, cz - height / 2, Width / scale, height];
        seed = room.Sum(c => (int)c);
    }

    internal static void Overview(string room, MemoryStream mesh, string file, CancellationToken cancel)
    {
        var plate = new AtlasPlate(room, Vertices(mesh));
        plate.Add(mesh);
        plate.Save(file, cancel);
    }

    static ReadOnlySpan<Vector3> Vertices(MemoryStream mesh)
    {
        if (mesh.Length == 0 || mesh.Length % 36 != 0) throw new InvalidDataException("Incomplete map geometry.");
        return MemoryMarshal.Cast<byte, Vector3>(mesh.GetBuffer().AsSpan(0, (int)mesh.Length));
    }

    public void Add(MemoryStream mesh)
    {
        using var input = mesh;
        var vertices = Vertices(mesh);
        Vector2 Project(Vector3 v) => new((float)Math.Round((v.X - Bounds[0]) * scale),
                                          (float)Math.Round((v.Z - Bounds[1]) * scale));
        for (int i = 0; i < vertices.Length; i += 3)
        {
            var a = vertices[i];
            var b = vertices[i + 1];
            var c = vertices[i + 2];
            var q = (a + b + c) / 3;
            if (q.Y >= high + 24 || q.Y <= low - 50 || coast && q.Y <= -1.5 ||
                Math.Abs(q.X - cx) >= Bounds[2] * .55 + 15 || Math.Abs(q.Z - cz) >= Bounds[3] * .55 + 15) continue;
            var n = Vector3.Cross(b - a, c - a);
            if (n.Y <= .09 * n.Length()) continue;
            Fill(Project(a), Project(b), Project(c), q.Y);
        }
    }

    void Fill(Vector2 a, Vector2 b, Vector2 c, float height)
    {
        if (a.Y > b.Y) (a, b) = (b, a);
        if (a.Y > c.Y) (a, c) = (c, a);
        if (b.Y > c.Y) (b, c) = (c, b);
        static float Edge(Vector2 u, Vector2 v, int y) =>
            u.Y == v.Y ? u.X : u.X + (v.X - u.X) * (y - u.Y) / (v.Y - u.Y);
        for (int y = Math.Max(0, (int)a.Y); y <= Math.Min(Height - 1, (int)c.Y); y++)
        {
            float x0 = Edge(a, c, y), x1 = y < b.Y ? Edge(a, b, y) : Edge(b, c, y);
            if (x0 > x1) (x0, x1) = (x1, x0);
            int end = Math.Min(Width - 1, (int)MathF.Round(x1));
            for (int x = Math.Max(0, (int)MathF.Round(x0)); x <= end; x++)
            {
                ref float pixel = ref surface[y * Width + x];
                pixel = Math.Max(pixel, height);
            }
        }
    }

    // Three sliding box filters approximate the soft engraved ridges in the
    // offline renderer. Reuse the scratch buffer and clamp at each edge.
    static void Blur(float[] data, float[] scratch, int radius)
    {
        static void Pass(float[] src, float[] dst, int lines, int length, int step, int stride, int r)
        {
            for (int i = 0; i < lines; i++)
            {
                int start = i * stride;
                double sum = (r + 1) * src[start];
                for (int k = 1; k <= r; k++) sum += src[start + k * step];
                for (int j = 0; j < length; j++)
                {
                    dst[start + j * step] = (float)(sum / (2 * r + 1));
                    sum += src[start + Math.Min(length - 1, j + r + 1) * step]
                        - src[start + Math.Max(0, j - r) * step];
                }
            }
        }
        for (int pass = 0; pass < 3; pass++)
        {
            int r = pass == 0 ? radius - 1 : radius;
            Pass(data, scratch, Height, Width, 1, Width, r);
            Pass(scratch, data, Width, Height, Width, 1, r);
        }
    }

    public void Save(string file, CancellationToken cancel)
    {
        var tone = new float[surface.Length];
        var shore = new float[surface.Length];
        var scratch = new float[surface.Length];
        double amplitude = Math.Max(30, high - low + 22);
        for (int i = 0; i < surface.Length; i++)
        {
            tone[i] = (float)Math.Clamp((surface[i] - low + 10) / amplitude, 0, 1);
            shore[i] = float.IsFinite(surface[i]) ? 1 : 0;
        }
        if (!shore.Contains(1f)) throw new InvalidDataException($"No terrain for {Path.GetFileName(file)}.");
        Blur(tone, scratch, 2);
        cancel.ThrowIfCancellationRequested();
        Blur(shore, scratch, 4);

        int grid = Math.Max(12, (int)Math.Round(50 * scale));
        while (grid < 100) grid *= 2;
        while (grid > 240) grid /= 2;
        var pixels = new byte[surface.Length * 3];
        var random = new Random(seed);
        for (int y = 0; y < Height; y++)
        {
            if ((y & 31) == 0) cancel.ThrowIfCancellationRequested();
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x;
                bool land = float.IsFinite(surface[i]);
                float gx = (tone[x == Width - 1 ? i : i + 1] - tone[x == 0 ? i : i - 1]) / 2;
                float gy = (tone[y == Height - 1 ? i : i + Width] - tone[y == 0 ? i : i - Width]) / 2;
                float relief = Math.Clamp((gx + gy) * 3.7f, -.30f, .21f);
                float steep = Math.Min(.66f, MathF.Sqrt(gx * gx + gy * gy) * 9);
                float contour = Math.Abs(tone[i] * 15 % 1 - .5f) < .044f ? .09f : 0;
                float light = Math.Clamp(.30f + .72f * tone[i] + relief - steep - contour, 0, 1) * (.72f + .28f * shore[i]);
                float edge = Math.Max(0, 1 - Math.Abs(shore[i] - .28f) * 4.5f);
                float fibre = (random.NextSingle() + random.NextSingle() - 1) * 8;
                if ((x - Width / 2) % grid == 0 || (y - Height / 2) % grid == 0) fibre += land ? -18 : 23;
                float d = Math.Max(Math.Abs(2f * x / Width - 1), Math.Abs(2f * y / Height - 1));
                float fade = 1 - .22f * d * d * d * d * d;
                byte Ink(float value) => (byte)Math.Clamp((value + fibre) * fade, 0, 255);
                pixels[3 * i] = Ink(land ? 80 + 166 * light : 31 + 48 * edge);
                pixels[3 * i + 1] = Ink(land ? 53 + 164 * light : 63 + 63 * edge);
                pixels[3 * i + 2] = Ink(land ? 35 + 110 * light : 61 + 48 * edge);
            }
        }
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Rgb24,
                                                                  null, pixels, Width * 3)));
        using var output = File.Create(file);
        encoder.Save(output);
    }
}
