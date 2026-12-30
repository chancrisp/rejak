using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReJak.Launcher;

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

static void Near(double expected, double actual, string message)
{
    Check(Math.Abs(expected - actual) < .01, $"{message}: expected {expected:0.###}, got {actual:0.###}");
}

const double NormalLetter = 1.8, CompactLetter = 1.4;
const double NormalWord = 14.5, CompactWord = 13.5;
const double NormalRepeat = 7, CompactRepeat = 6.5;

var root = args.Length > 0 ? args[0] : FindCheckout();
var art = Path.Combine(root, "out", "launcher");
if (!File.Exists(Path.Combine(art, "scenes", "Lettering.png")))
{
    Console.WriteLine("Skipped: no launcher lettering in this checkout.");
    return;
}

MenuText.Load(art);
string[] labels =
[
    "CONTROLS", "THE LAST SEED", "DEBUG MODE", "SANDOVER VILLAGE",
    "SETTINGS CONTROLS ATLAS TROPHIES DEBUG MODE",
    "GATHER THREE LIGHTS AND CHOOSE WHERE TO PLANT THE SEED",
    "MISSION REPLAY", "ALL PICKUPS   ▶",
    "LOST PRECURSOR CITY    105/200 ORBS    6/7 FLIES    6/8 CELLS",
];
string[] surfaceLabels =
[
    "CONTROLS", "THE LAST SEED", "SANDOVER VILLAGE", "DEBUG MODE",
    "LOST PRECURSOR CITY    105/200 ORBS    6/7 FLIES    6/8 CELLS", "ALL PICKUPS   ▶",
];
var sheets = new Dictionary<(string File, int Row, bool Fallback), Sheet>();
double native = double.NaN;
foreach (var game in Enum.GetValues<GameTitle>())
{
    foreach (bool compact in new[] { false, true })
    {
        double letter = compact ? CompactLetter : NormalLetter;
        double word = compact ? CompactWord : NormalWord;
        foreach (string label in labels)
        {
            var widths = new double[4];
            foreach (var tone in Enum.GetValues<MenuTone>())
            {
                Check(MenuText.Measure(game, tone, label, compact, out var m), $"{game} {tone} lacks glyphs for {label}");
                Check(m.Width > 0, $"{game} {tone} {label} has no width");
                Near(letter, m.MinLetterGap, $"{game} {tone} {label} minimum letter gap");
                Near(letter, m.MaxLetterGap, $"{game} {tone} {label} maximum letter gap");
                if (label.Contains(' '))
                    Near(word, m.MinWordGap, $"{game} {tone} {label} word gap");
                widths[(int)tone] = m.Width;
                if (tone != MenuTone.Normal)
                    Near(widths[0], m.Width, $"{game} {tone} {label} focus/colour width");
                Check(MenuText.Measure(game, tone, label, compact, out _) &&
                    Math.Abs(MenuText.NaturalWidth(game, label, 36, compact) - m.Width) < .01,
                    $"{game} {tone} {label} NaturalWidth differs from measured layout");
                Check(Math.Abs(MenuText.NaturalWidth(game, label, 27, compact) - m.Width * 27 / 36) < .01,
                    $"{game} {tone} {label} NaturalWidth does not scale with height");
            }
        }
        // A single space gets the full word gap; extra spaces add a smaller
        // repeat gap instead of multiplying the whole word gap.
        foreach (var tone in new[] { MenuTone.Normal, MenuTone.Lit, MenuTone.Sky, MenuTone.Gold })
        {
            double repeat = compact ? CompactRepeat : NormalRepeat;
            Check(MenuText.Measure(game, tone, "A B", compact, out var one), $"{game} {tone} one-space failed");
            Check(MenuText.Measure(game, tone, "A  B", compact, out var two), $"{game} {tone} two-space failed");
            Check(MenuText.Measure(game, tone, "A    B", compact, out var four), $"{game} {tone} four-space failed");
            Near(word, one.MinWordGap, $"{game} {tone} single word gap");
            Near(word + repeat, two.MinWordGap, $"{game} {tone} double word gap");
            Near(word + 3 * repeat, four.MinWordGap, $"{game} {tone} grouped word gap");
            Check(two.MinWordGap < 2 * word && four.MinWordGap < 4 * word,
                $"{game} {tone} repeated spaces were inflated linearly");
            double bare = MenuText.NaturalWidth(game, "A", 36, compact) + MenuText.NaturalWidth(game, "B", 36, compact);
            Near(word, MenuText.NaturalWidth(game, "A B", 36, compact) - bare,
                $"{game} {tone} NaturalWidth single space");
            Near(word + repeat, MenuText.NaturalWidth(game, "A  B", 36, compact) - bare,
                $"{game} {tone} NaturalWidth double space");
            double bare27 = MenuText.NaturalWidth(game, "A", 27, compact) + MenuText.NaturalWidth(game, "B", 27, compact);
            Near(word * 27 / 36, MenuText.NaturalWidth(game, "A B", 27, compact) - bare27,
                $"{game} {tone} NaturalWidth height scaling");
        }
        Check(MenuText.Measure(game, MenuTone.Normal, "A ▶ B", compact, out var arrowWord), $"{game} arrow word failed");
        Near(word, arrowWord.MinWordGap, $"{game} arrow word gap");
        Check(MenuText.Measure(game, MenuTone.Normal, "A▶B", compact, out var arrow), $"{game} arrow letter failed");
        Near(letter, arrow.MinLetterGap, $"{game} arrow letter gap");
    }
    // Each game uses the ink in its own glyph sheet, not Jak 1's advances for all three.
    Check(MenuText.Measure(game, MenuTone.Normal, "A", false, out var single), $"{game} single glyph failed");
    if (double.IsNaN(native)) native = single.Width;
    if (game == GameTitle.Jak2 && File.Exists(Path.Combine(art, "MenuArt", "jak2", "Glyphs.png")))
        Check(single.Width > native + 1, "Jak II did not use its wider glyph metrics");
    bool local = File.Exists(Path.Combine(art, "MenuArt", game.Id(), "Glyphs.png"));
    string source = local ? Path.Combine(art, "MenuArt", game.Id(), "Glyphs.png")
        : Path.Combine(art, "scenes", "Lettering.png");
    for (int compact = 0; compact < 2; compact++)
    foreach (var tone in Enum.GetValues<MenuTone>())
    foreach (string label in surfaceLabels)
    {
        Check(MenuText.Measure(game, tone, label, compact == 1, out var m), $"{game} surface width failed");
        Near(ExpectedWidth(source, !local, (int)tone, label, compact == 1), m.Width,
            $"{game} {tone} compact={compact} {label} horizontal width from source");
    }
    CheckVertical(game, $"{game} local");
    Console.WriteLine($"PASS  {game}: gaps, tones, cap/baseline alignment, punctuation, source widths and NaturalWidth");
}

// Exercise the legacy Lettering.png atlas without writing any files: point MenuArt at
// a folder with no MenuArt sprites and clear the local glyph cache.
MenuArt.Load(Path.Combine(art, "scenes"));
MenuText.ClearLocalGlyphs();
foreach (var game in Enum.GetValues<GameTitle>())
{
    string source = Path.Combine(art, "scenes", "Lettering.png");
    for (int compact = 0; compact < 2; compact++)
    foreach (var tone in Enum.GetValues<MenuTone>())
    foreach (string label in surfaceLabels)
    {
        Check(MenuText.Measure(game, tone, label, compact == 1, out var m), $"{game} fallback width failed");
        Near(ExpectedWidth(source, true, (int)tone, label, compact == 1), m.Width,
            $"{game} {tone} fallback compact={compact} {label} horizontal width from source");
    }
    CheckVertical(game, $"{game} fallback");
    Console.WriteLine($"PASS  {game}: fallback atlas cap/baseline alignment, punctuation and source widths");
}
MenuText.Load(art);

double ExpectedWidth(string file, bool fallback, int tone, string text, bool compact)
{
    int row = fallback ? (tone == (int)MenuTone.Lit ? 1 : 0) : tone;
    if (!sheets.TryGetValue((file, row, fallback), out var sheet))
        sheets[(file, row, fallback)] = sheet = new Sheet(file);
    double gap = compact ? CompactLetter : NormalLetter;
    double word = compact ? CompactWord : NormalWord;
    double repeat = compact ? CompactRepeat : NormalRepeat;
    double pen = 0;
    int spaces = 0;
    bool first = true;
    foreach (char c in text.ToUpperInvariant())
    {
        if (c == ' ')
        {
            if (!first) spaces++;
            continue;
        }
        double width;
        if (c is '◀' or '▶' or '▲' or '▼') width = 22;
        else
        {
            var (left, right) = sheet.Horizontal(c, row, fallback, file);
            width = Math.Max(0, right - left);
        }
        if (!first) pen += spaces > 0 ? word + (spaces - 1) * repeat : gap;
        spaces = 0;
        pen += width;
        first = false;
    }
    return pen;
}

void CheckVertical(GameTitle game, string surface)
{
    foreach (var tone in Enum.GetValues<MenuTone>())
    {
        double? top = null, baseline = null;
        foreach (char ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789%!?")
        {
            Check(MenuText.GlyphInfo(game, tone, ch, out var gm), $"{surface} {tone} {ch} missing glyph metrics");
            Check(gm.CapAligned, $"{surface} {tone} {ch} should align to the cap band");
            double scale = gm.DrawHeight / 36.0;
            Near(gm.CapTop, gm.DrawTop + gm.FaceTop * scale, $"{surface} {tone} {ch} cap top");
            Near(gm.Baseline, gm.DrawTop + gm.FaceBottom * scale, $"{surface} {tone} {ch} baseline");
            if (top is null)
            {
                top = gm.CapTop;
                baseline = gm.Baseline;
            }
            Near(top.Value, gm.CapTop, $"{surface} {tone} {ch} shared cap top");
            Near(baseline!.Value, gm.Baseline, $"{surface} {tone} {ch} shared baseline");
            Check(MenuText.GlyphInfo(game, MenuTone.Normal, ch, out var normal), $"{surface} normal {ch} failed");
            Near(normal.Left, gm.Left, $"{surface} {ch} left across tones");
            Near(normal.Right, gm.Right, $"{surface} {ch} right across tones");
            Near(normal.Width, gm.Width, $"{surface} {ch} width across tones");
            Near(normal.CapTop, gm.CapTop, $"{surface} {ch} cap top across tones");
            Near(normal.Baseline, gm.Baseline, $"{surface} {ch} baseline across tones");
        }
        foreach (char ch in ".,:'-/*()+")
        {
            Check(MenuText.GlyphInfo(game, tone, ch, out var pm), $"{surface} {tone} {ch} punctuation missing");
            Check(!pm.CapAligned, $"{surface} {tone} {ch} should preserve optical placement");
            Near(0, pm.DrawTop, $"{surface} {tone} {ch} punctuation top");
            Near(36, pm.DrawHeight, $"{surface} {tone} {ch} punctuation size");
            Check(MenuText.GlyphInfo(game, MenuTone.Normal, ch, out var normal), $"{surface} normal {ch} failed");
            Near(normal.Left, pm.Left, $"{surface} {ch} punctuation left across tones");
            Near(normal.Right, pm.Right, $"{surface} {ch} punctuation right across tones");
            Near(normal.Width, pm.Width, $"{surface} {ch} punctuation width across tones");
        }
    }
}

static string FindCheckout()
{
    for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        if (File.Exists(Path.Combine(folder.FullName, "CMakeLists.txt")) && Directory.Exists(Path.Combine(folder.FullName, "launcher")))
            return folder.FullName;
    throw new DirectoryNotFoundException("Run these checks from the ReJak project or pass the checkout folder.");
}

sealed class Sheet
{
    readonly byte[] pixels;
    readonly int width, height, unit;

    public Sheet(string file)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        BitmapSource readable = frame.Format == PixelFormats.Bgra32
            ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        width = readable.PixelWidth;
        height = readable.PixelHeight;
        unit = width / 280;
        pixels = new byte[width * height * 4];
        readable.CopyPixels(pixels, width * 4, 0);
    }

    public (double Left, double Right) Horizontal(char ch, int row, bool fallback, string file)
    {
        int index = ch - 16;
        int cellUnits = 28;
        if (fallback && ch == '\'')
        {
            index = '"' - 16;
            cellUnits = 5;
        }
        else if (!fallback && ch == '\'' && file.Replace('\\', '/').Contains("/jak1/"))
            cellUnits = 6;
        int x0 = index % 10 * 28 * unit, y0 = (index / 10 + row * 8) * 36 * unit;
        int w = cellUnits * unit, h = 36 * unit;
        int left = w, right = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (pixels[((y0 + y) * width + x0 + x) * 4 + 3] >= 32)
            {
                if (x < left) left = x;
                if (x + 1 > right) right = x + 1;
            }
        return right <= left ? (0, 0) : ((double)left / unit, (double)right / unit);
    }
}
