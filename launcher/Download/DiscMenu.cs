using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

internal static partial class DiscArt
{
    // Same texture names and four lettering colours as scripts/rejak/Prepare-MenuArt.py.
    internal static void WriteMenu(Stream stream, GameTitle game, string folder, CancellationToken cancel)
    {
        using var input = new BinaryReader(stream);
        var textures = new Dictionary<string, (int Width, int Height, byte[] Bgra)>();
        while (true)
        {
            int length = input.ReadInt32();
            if (length == 0) break;
            if (length is < 1 or > 1024) throw new InvalidDataException("Invalid texture name.");
            var name = Encoding.UTF8.GetString(input.ReadBytes(length));
            int w = input.ReadInt32(), h = input.ReadInt32();
            if (w is < 1 or > 4096 || h is < 1 or > 4096) throw new InvalidDataException("Invalid texture size.");
            var data = input.ReadBytes(w * h * 4);
            if (data.Length != w * h * 4) throw new EndOfStreamException();
            for (int i = 0; i < data.Length; i += 4)
            {
                (data[i], data[i + 2]) = (data[i + 2], data[i]); // RGBA to WPF's BGRA.
                data[i + 3] = (byte)Math.Min(255, data[i + 3] * 2);
            }
            textures[name] = (w, h, data);
        }

        bool first = game == GameTitle.Jak1;
        var font = Alpha(textures[first ? "ascii.24lo" : "font.24lo"]);
        var glyphs = new Plane[Columns * Rows];
        Parallel.For(0, glyphs.Length, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = 4 }, i =>
        {
            int code = i + 16;
            if (code is < 33 or > 90) { glyphs[i] = new Plane(GlyphWidth * Scale, GlyphHeight * Scale); return; }
            if (code == '%' && first) { glyphs[i] = Percent(); return; }
            int source = code == '\'' ? '"' - 16 : i;
            var cell = font.Crop(source % Columns * GlyphWidth, (source / Columns + (first ? 0 : 1)) * GlyphHeight,
                                 GlyphWidth, GlyphHeight);
            if (code == '\'')
                for (int y = 0; y < GlyphHeight; y++)
                    for (int x = first ? 5 : 8; x < GlyphWidth; x++) cell[x, y] = 0;
            glyphs[i] = Outline(cell);
        });

        static Color Ink(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        (int, int)[] shades = game switch
        {
            GameTitle.Jak1 => [(0xfffdea,0x91a99e), (0xfff65b,0x64aa38), (0xe8fcff,0x4fbcf0), (0xfff37b,0xdf8524)],
            GameTitle.Jak2 => [(0xfffdee,0xd2d6c3), (0xfeffba,0x98df52), (0xdeffff,0x78d7d9), (0xfff893,0xec9c2d)],
            _ => [(0xfff9d0,0xd9c38b), (0xfbffad,0xa2c350), (0xfbf3af,0xe1c665), (0xfff7a3,0xe09725)]
        };
        Directory.CreateDirectory(folder);
        Save(Path.Combine(folder, "Glyphs.png"), Sheet(glyphs, shades.Select(s => (Ink(s.Item1), Ink(s.Item2))).ToArray()), true);

        (string, string)[] sprites = first ?
        [
            ("Fly","hud-buzzer"), ("Cell","hud-powercell"), ("Orbit","hud-powercell-orbit"),
            ("Egg","egg-ndimadman"), ("Halo","hud-egg"), ("Next","next"), ("Previous","previous"),
            ("Select","selector"), ("Accept","headhud-button-01"), ("Return","headhud-button-04"),
            ("Other","headhud-button-02"), ("Extra","headhud-button-03"), ("Right","right"), ("Left","left")
        ] :
        [
            ("Egg","hud-orb"), ("Halo","hud-egg-glow"), ("Select","hud-npcring-01"), ("Ring","hud-mapring-01"),
            ("Next","hud-screen-uparrow"), ("Previous","hud-screen-downarrow"), ("Arrow","hud-screen-lftrt-arrow"),
            ("Bolt","loadsave-02"), ("Plate","loadsave-01"), ("Seam","loadsave-04"), ("Rim","loadsave-05"),
            ("Map","loadsave-map"), ("Missions","loadsave-mission"), ("Journal","loadsave-journal"),
            ("Back","loadsave-back"), ("Save","loadsave-save"), ("Load","loadsave-load"),
            ("Settings","loadsave-game-options"), ("Gem","hud-skullgem")
        ];
        if (game == GameTitle.Jak3)
            sprites = [.. sprites, ("Post","loadsave-post"), ("Hinge","loadsave-metalframe"), ("Top","loadsave-frametop")];
        foreach (var (file, key) in sprites)
        {
            cancel.ThrowIfCancellationRequested();
            var (w, h, pixels) = textures[key];
            if (file is "Left" or "Right") h = Math.Min(h, 448);
            var image = first && file == "Egg" ? Orb(w, h, pixels)
                : BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            Save(Path.Combine(folder, file + ".png"), image, true);
        }
    }

    // The pause menu's tiny icon loses detail when enlarged. Wrap the game's
    // actual texture with the same projection and lighting as the offline tool.
    static BitmapSource Orb(int width, int height, byte[] texture)
    {
        var pixels = new byte[128 * 128 * 4];
        for (int j = 0; j < 128; j++)
        {
            double y = (63.5 - j) / 61;
            if (Math.Abs(y) >= 1) continue;
            double r = Math.Sqrt(1 - y * y) * (.78 - .10 * y);
            for (int i = 0; i < 128; i++)
            {
                double x = (i - 63.5) / 61;
                if (Math.Abs(x) >= r) continue;
                double z = Math.Sqrt(r * r - x * x);
                double u = .62 + Math.Asin(x / r) / (2 * Math.PI), v = .5 - Math.Asin(y) / Math.PI;
                int src = ((int)(v * height) * width + (int)(u * width)) * 4, dest = (j * 128 + i) * 4;
                double light = .48 + .52 * Math.Max(0, (-.5 * x + .34 * y + .86 * z) * 1.46);
                double shine = 180 * Math.Pow(Math.Max(0, (-.34 * x + .5 * y + z) * 1.1), 16);
                double rim = 45 * Math.Pow(1 - z / r, 3);
                for (int k = 0; k < 3; k++)
                    pixels[dest + k] = (byte)Math.Min(255, texture[src + k] * light + shine + rim);
                pixels[dest + 3] = 255;
            }
        }
        return BitmapSource.Create(128, 128, 96, 96, PixelFormats.Bgra32, null, pixels, 128 * 4);
    }
}
