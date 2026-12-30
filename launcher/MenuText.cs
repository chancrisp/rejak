using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

public enum MenuTone { Normal, Lit, Sky, Gold }

// Draw the player's menu atlas with optical spacing measured from each glyph's ink.
// The atlas may hold several pixels per spacing unit, so it is filtered down to the
// screen size. Before the player's disc has been imported there is no atlas, so a
// system font gets the same colours and shadow.
public sealed class MenuText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MenuText), new FrameworkPropertyMetadata("",
            FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LitProperty = DependencyProperty.Register(
        nameof(Lit), typeof(bool), typeof(MenuText), new FrameworkPropertyMetadata(false,
            FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(MenuTone), typeof(MenuText), new FrameworkPropertyMetadata(MenuTone.Normal,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool Lit { get => (bool)GetValue(LitProperty); set => SetValue(LitProperty, value); }
    public MenuTone Tone { get => (MenuTone)GetValue(ToneProperty); set => SetValue(ToneProperty,value); }
    public bool AlignLeft { get; set; }
    public bool AlignRight { get; set; }
    public bool TopAlign { get; set; }
    public bool Compact { get; set; }
    public int MaxLines { get; set; } = 1;

    // Glyph cells are 28 x 36 units, with the ink from the disc's 24 x 32 glyph
    // inside them. Advances are derived from the ink edges so the spacing stays
    // even for all three games' different lettering sheets.
    private const double CellWidth = 28, CellHeight = 36, ArrowWidth = 22, ArrowHeight = 26, ArrowTop = 4;
    private const double NormalGap = 1.8, NormalWordGap = 14.5, NormalRepeatGap = 7;
    private const double CompactGap = 1.4, CompactWordGap = 13.5, CompactRepeatGap = 6.5;

    private sealed record Glyph(BitmapSource Image, double Width, double Left, double Right,
        double FaceTop, double FaceBottom);
    private readonly record struct VerticalBand(double Top, double Baseline)
    {
        public double Height => Baseline - Top;
    }
    internal readonly record struct GlyphMetrics(double Left, double Right, double Width,
        double FaceTop, double FaceBottom, double CapTop, double Baseline,
        double DrawTop, double DrawHeight, bool CapAligned);
    private readonly record struct Piece(char Character, Glyph? Glyph, double X, int Spaces = 0);
    private readonly record struct Line(double Width, List<Piece> Pieces);
    internal readonly record struct LineMetrics(double Width, double MinLetterGap, double MaxLetterGap, double MinWordGap);

    private static readonly Glyph?[,] Glyphs = new Glyph?[2, 80];
    private static readonly Glyph?[,,] Local = new Glyph?[3, 4, 80];
    private static readonly VerticalBand?[] LocalBands = new VerticalBand?[3];
    private static VerticalBand? FallbackBand;

    public MenuText() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    internal static void Load(string art)
    {
        MenuArt.Load(art);
        Array.Clear(Local);
        Array.Clear(Glyphs);
        Array.Clear(LocalBands);
        FallbackBand = null;
        string file = Path.Combine(art, "scenes", "Lettering.png");
        if (!File.Exists(file)) return;
        try
        {
            using var stream = File.OpenRead(file);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            int unit = image.PixelWidth / 280;
            if (unit < 1 || image.PixelWidth != 280 * unit || image.PixelHeight != 576 * unit) return;
            for (int mode = 0; mode < 2; mode++)
            for (int i = 0; i < 80; i++)
            {
                // The atlas has kana at the ASCII apostrophe. Use one stroke of its double quote.
                int glyphIndex = i == '\'' - 16 ? '"' - 16 : i;
                int width = GlyphWidth((char)(i + 16));
                var glyph = new CroppedBitmap(image, new Int32Rect(
                    glyphIndex % 10 * 28 * unit, (glyphIndex / 10 + mode * 8) * 36 * unit,
                    width * unit, 36 * unit));
                glyph.Freeze();
                Glyphs[mode, i] = Measure(glyph, width);
            }
            FallbackBand = CollectBand(Glyphs, 2);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }

    internal static void ClearLocalGlyphs()
    {
        Array.Clear(Local);
        Array.Clear(LocalBands);
    }

    private static int GlyphWidth(char c) => c == '\'' ? 5 : 28;

    // Keep the horizontal ink bounds in cell units (alpha >= 32, as before). The
    // vertical face bounds ignore the baked dark shadow and transparent padding.
    private static Glyph Measure(BitmapSource image, int cellUnits)
    {
        int width = image.PixelWidth, height = image.PixelHeight;
        var pixels = new byte[width * height * 4];
        BitmapSource readable = image.Format == PixelFormats.Bgra32
            ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        readable.CopyPixels(pixels, width * 4, 0);
        int left = width, right = 0;
        int faceTop = height, faceBottom = 0;
        bool hasFace = false;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = (y * width + x) * 4;
            int alpha = pixels[at + 3];
            if (alpha >= 32)
            {
                if (x < left) left = x;
                if (x + 1 > right) right = x + 1;
            }
            if (alpha >= 136 && Math.Max(pixels[at], Math.Max(pixels[at + 1], pixels[at + 2])) >= 100)
            {
                if (y < faceTop) faceTop = y;
                if (y + 1 > faceBottom) faceBottom = y + 1;
                hasFace = true;
            }
        }
        double scale = (double)cellUnits / width;
        double vertical = (double)CellHeight / height;
        double top = hasFace ? faceTop * vertical : 0, bottom = hasFace ? faceBottom * vertical : 0;
        if (right <= left) return new Glyph(image, cellUnits, 0, 0, top, bottom);
        return new Glyph(image, cellUnits, left * scale, right * scale, top, bottom);
    }

    static VerticalBand? MakeBand(List<double> tops, List<double> bottoms)
    {
        if (tops.Count == 0 || bottoms.Count == 0) return null;
        tops.Sort();
        bottoms.Sort();
        double Median(List<double> values) => values.Count % 2 == 1
            ? values[values.Count / 2]
            : (values[values.Count / 2 - 1] + values[values.Count / 2]) / 2;
        double top = Median(tops), baseline = Median(bottoms);
        return baseline > top ? new VerticalBand(top, baseline) : null;
    }

    static VerticalBand? CollectBand(Glyph?[,] glyphs, int modes)
    {
        var tops = new List<double>();
        var bottoms = new List<double>();
        for (int mode = 0; mode < modes; mode++)
        for (int i = 'A' - 16; i <= 'Z' - 16; i++)
            if (glyphs[mode, i] is { } glyph && glyph.FaceBottom > glyph.FaceTop)
            {
                tops.Add(glyph.FaceTop);
                bottoms.Add(glyph.FaceBottom);
            }
        return MakeBand(tops, bottoms);
    }

    static bool HasLocalSheet(GameTitle game, out BitmapSource sheet)
    {
        if (MenuArt.Sprite(game, "Glyphs") is { } found && found.PixelWidth % 280 == 0 &&
            found.PixelHeight == found.PixelWidth / 280 * 1152)
        {
            sheet = found;
            return true;
        }
        sheet = null!;
        return false;
    }

    static Glyph MakeLocalGlyph(BitmapSource sheet, int unit, GameTitle game, MenuTone tone, char ch)
    {
        int index = ch - 16;
        // On the first game's font the two strokes of a quote are closer
        // together. Keep only the left stroke in names like Farthy's.
        int width = game == GameTitle.Jak1 && ch == '\'' ? 6 : 28;
        var part = new CroppedBitmap(sheet, new Int32Rect(index % 10 * 28 * unit,
            (index / 10 + (int)tone * 8) * 36 * unit, width * unit, 36 * unit));
        part.Freeze();
        return Measure(part, width);
    }

    static VerticalBand? EnsureLocalBand(GameTitle game, BitmapSource sheet)
    {
        if (LocalBands[(int)game] is { } existing) return existing;
        int unit = sheet.PixelWidth / 280;
        var tops = new List<double>();
        var bottoms = new List<double>();
        for (char c = 'A'; c <= 'Z'; c++)
        {
            int index = c - 16;
            var glyph = Local[(int)game, 0, index];
            if (glyph is null)
            {
                glyph = MakeLocalGlyph(sheet, unit, game, MenuTone.Normal, c);
                Local[(int)game, 0, index] = glyph;
            }
            if (glyph.FaceBottom > glyph.FaceTop)
            {
                tops.Add(glyph.FaceTop);
                bottoms.Add(glyph.FaceBottom);
            }
        }
        var band = MakeBand(tops, bottoms);
        LocalBands[(int)game] = band;
        return band;
    }

    static VerticalBand BandFor(GameTitle game)
    {
        if (HasLocalSheet(game, out var sheet) && EnsureLocalBand(game, sheet) is { } local) return local;
        if (FallbackBand is { } fallback) return fallback;
        var band = CollectBand(Glyphs, 2) ?? new VerticalBand(3, 30);
        FallbackBand = band;
        return band;
    }

    static Glyph? Letter(GameTitle game, MenuTone tone, char ch)
    {
        int index = ch - 16;
        if ((uint)index >= 80) return null;
        if (Local[(int)game, (int)tone, index] is { } existing) return existing;
        if (HasLocalSheet(game, out var sheet))
        {
            EnsureLocalBand(game, sheet);
            if (Local[(int)game, (int)tone, index] is { } cached) return cached;
            return Local[(int)game, (int)tone, index] =
                MakeLocalGlyph(sheet, sheet.PixelWidth / 280, game, tone, ch);
        }
        return Glyphs[tone == MenuTone.Lit ? 1 : 0, index];
    }

    private static readonly Typeface PlainFont = new(new FontFamily("Segoe Print, Trebuchet MS"), FontStyles.Normal,
        FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush PlainShadow = Frozen(new SolidColorBrush(Color.FromRgb(9, 5, 3)));
    private static readonly Brush PlainInk = Frozen(new LinearGradientBrush(
        Color.FromRgb(0xff, 0xfb, 0xe4), Color.FromRgb(0xb9, 0xc0, 0xa8), 90));
    private static readonly Brush PlainLit = Frozen(new LinearGradientBrush(
        Color.FromRgb(0xff, 0xf4, 0x2a), Color.FromRgb(0x4f, 0xb0, 0x34), 90));

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private FormattedText PlainLabel(string text, double size) => new(text, CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight, PlainFont, size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void DrawPlain(DrawingContext context, string text)
    {
        int maxLines = Math.Max(1, MaxLines);
        FormattedText label;
        double x, y;
        if (maxLines == 1)
        {
            double size = ActualHeight * .72;
            label = PlainLabel(text, size);
            if (label.Width > ActualWidth)
            {
                size *= ActualWidth / label.Width;
                label = PlainLabel(text, size);
            }
            x = AlignLeft ? 0 : AlignRight ? ActualWidth - label.Width : (ActualWidth - label.Width) / 2;
            y = (ActualHeight - label.Height) / 2;
        }
        else
        {
            double size = ActualHeight * .72 / maxLines;
            label = PlainLabel(text, size);
            label.MaxTextWidth = ActualWidth;
            label.TextAlignment = AlignLeft ? TextAlignment.Left : AlignRight ? TextAlignment.Right : TextAlignment.Center;
            if (label.Height > ActualHeight && label.Height > 0)
            {
                label = PlainLabel(text, size * ActualHeight / label.Height * .98);
                label.MaxTextWidth = ActualWidth;
                label.TextAlignment = AlignLeft ? TextAlignment.Left : AlignRight ? TextAlignment.Right : TextAlignment.Center;
            }
            label.MaxTextHeight = ActualHeight;
            label.Trimming = TextTrimming.CharacterEllipsis;
            x = 0;
            y = Math.Max(0, (ActualHeight - label.Height) / 2);
        }
        var letters = label.BuildGeometry(new Point(x, y));
        double drop = Math.Max(1, ActualHeight * .055);
        context.PushTransform(new TranslateTransform(drop, drop));
        context.DrawGeometry(PlainShadow, new Pen(PlainShadow, drop) { LineJoin = PenLineJoin.Round }, letters);
        context.Pop();
        context.DrawGeometry(Lit ? PlainLit : PlainInk, null, letters);
    }

    static string Normalize(string s) => s.ToUpperInvariant()
        .Replace('’','\'').Replace('‘','\'').Replace('“','"').Replace('”','"')
        .Replace('–','-').Replace('—','-').Replace('−','-').Replace('×','*')
        .Replace('·','/').Replace('•','/').Replace("…","...").Replace('_',' ')
        .Replace("&","AND").Replace('▸','▶').Replace('↓','▼').Replace('↑','▲')
        .Replace('←','◀').Replace('→','▶');

    static string ArrowSprite(GameTitle game, char c)
    {
        bool up = c == '▲', down = c == '▼';
        return game == GameTitle.Jak1 ? (down ? "Next" : "Previous")
            : up ? "Next" : down ? "Previous" : "Arrow";
    }

    static bool DrawArrow(DrawingContext dc, GameTitle game, char c, Rect rect)
    {
        bool left = c == '◀', up = c == '▲', down = c == '▼';
        bool first = game == GameTitle.Jak1;
        string sprite = ArrowSprite(game, c);
        double angle = up || down ? 0 : first ? (left ? -90 : 90) : left ? 180 : 0;
        dc.PushTransform(new RotateTransform(angle,rect.X+rect.Width/2,rect.Y+rect.Height/2));
        bool result = MenuArt.Paint(dc,game,sprite,rect);
        dc.Pop();
        return result;
    }

    static bool IsArrow(char c) => c is '◀' or '▶' or '▲' or '▼';

    static bool IsCapAligned(char c) =>
        (c is >= 'A' and <= 'Z') || (c is >= '0' and <= '9') || c is '%' or '!' or '?';

    static (double Top, double Height) VerticalRect(Glyph glyph, char c, VerticalBand band)
    {
        if (!IsCapAligned(c) || glyph.FaceBottom <= glyph.FaceTop) return (0, CellHeight);
        double faceHeight = glyph.FaceBottom - glyph.FaceTop;
        double vertical = band.Height / faceHeight;
        return (band.Top - glyph.FaceTop * vertical, CellHeight * vertical);
    }

    static bool CanDraw(GameTitle game, Line line) =>
        line.Pieces.All(piece => !IsArrow(piece.Character) || MenuArt.Sprite(game, ArrowSprite(game, piece.Character)) is not null);

    // Place each letter after the previous letter's ink plus a fixed gap. Spaces
    // use a wider word gap, repeated spaces add another gap, and all glyphs keep
    // their native aspect ratio when the result is fitted to a box.
    static double BreakGap(int spaces, double wordGap, double repeatGap) =>
        spaces <= 0 ? 0 : wordGap + (spaces - 1) * repeatGap;

    static bool Layout(GameTitle game, MenuTone tone, string text, double gap, double wordGap,
        double repeatGap, out Line line)
    {
        var pieces = new List<Piece>();
        double pen = 0;
        int spaces = 0;
        bool first = true;
        foreach (char c in text)
        {
            if (c == ' ')
            {
                if (!first) spaces++;
                continue;
            }
            Glyph? glyph = null;
            double width;
            if (IsArrow(c))
            {
                width = ArrowWidth;
            }
            else
            {
                glyph = Letter(game, tone, c);
                if (glyph is null)
                {
                    line = default;
                    return false;
                }
                width = Math.Max(0, glyph.Right - glyph.Left);
            }
            if (!first)
                pen += spaces > 0 ? BreakGap(spaces, wordGap, repeatGap) : gap;
            if (glyph is not null || IsArrow(c))
                pieces.Add(new Piece(c, glyph, pen, spaces));
            spaces = 0;
            pen += width;
            first = false;
        }
        line = new Line(pen, pieces);
        return true;
    }

    static bool Paint(DrawingContext dc, GameTitle game, Line line, Rect box, double scale, bool left, bool right,
        VerticalBand band)
    {
        double spare = box.Width / scale - line.Width;
        double x0 = box.X + (left ? 0 : spare / (right ? 1 : 2)) * scale;
        double y = box.Y + (box.Height - CellHeight * scale) / 2;
        foreach (var piece in line.Pieces)
        {
            double x = x0 + piece.X * scale;
            if (IsArrow(piece.Character))
            {
                if (!DrawArrow(dc, game, piece.Character,
                        new Rect(x, y + ArrowTop * scale, ArrowWidth * scale, ArrowHeight * scale))) return false;
            }
            else
            {
                var glyph = piece.Glyph!;
                var (top, height) = VerticalRect(glyph, piece.Character, band);
                dc.DrawImage(glyph.Image, new Rect(x - glyph.Left * scale, y + top * scale,
                    glyph.Width * scale, height * scale));
            }
        }
        return true;
    }

    static (double Gap, double WordGap, double RepeatGap) Spacing(bool compact) =>
        compact ? (CompactGap, CompactWordGap, CompactRepeatGap) : (NormalGap, NormalWordGap, NormalRepeatGap);

    internal static bool Measure(GameTitle game, MenuTone tone, string text, bool compact, out LineMetrics metrics)
    {
        var (gap, wordGap, repeatGap) = Spacing(compact);
        if (!Layout(game, tone, text, gap, wordGap, repeatGap, out var line))
        {
            metrics = default;
            return false;
        }
        double minLetter = double.PositiveInfinity, maxLetter = 0, minWord = double.PositiveInfinity;
        for (int i = 1; i < line.Pieces.Count; i++)
        {
            var previous = line.Pieces[i - 1];
            double right = previous.X + (IsArrow(previous.Character) ? ArrowWidth
                : previous.Glyph!.Right - previous.Glyph.Left);
            double between = line.Pieces[i].X - right;
            if (line.Pieces[i].Spaces > 0)
                minWord = Math.Min(minWord, between);
            else
            {
                minLetter = Math.Min(minLetter, between);
                maxLetter = Math.Max(maxLetter, between);
            }
        }
        metrics = new(line.Width,
            double.IsPositiveInfinity(minLetter) ? 0 : minLetter, maxLetter,
            double.IsPositiveInfinity(minWord) ? 0 : minWord);
        return true;
    }

    static bool Supported(GameTitle game, MenuTone tone, string text) =>
        !text.Any(c => (c < ' ' || c > 'Z') && !IsArrow(c)) && Letter(game, tone, 'A') is not null;

    internal static bool DrawGame(DrawingContext dc, GameTitle game, string text, Rect box,
        MenuTone tone, bool compact = true, bool left = false, bool right = false)
    {
        if (!Supported(game, tone, text)) return false;
        if (box.Width <= 0 || box.Height <= 0) return true;
        var (gap, wordGap, repeatGap) = Spacing(compact);
        if (!Layout(game, tone, text, gap, wordGap, repeatGap, out var line)) return false;
        if (!CanDraw(game, line)) return false;
        if (line.Width <= 0) return true;
        double scale = Math.Min(box.Height / CellHeight, box.Width / line.Width);
        return Paint(dc, game, line, box, scale, left, right, BandFor(game));
    }

    internal static double NaturalWidth(GameTitle game, string text, double height, bool compact = false)
    {
        var (gap, wordGap, repeatGap) = Spacing(compact);
        if (!Layout(game, MenuTone.Normal, Normalize(text), gap, wordGap, repeatGap, out var line) || line.Width <= 0) return 0;
        return line.Width * height / CellHeight;
    }

    internal static bool GlyphInfo(GameTitle game, MenuTone tone, char ch, out GlyphMetrics metrics)
    {
        var glyph = Letter(game, tone, ch);
        if (glyph is null)
        {
            metrics = default;
            return false;
        }
        var band = BandFor(game);
        var (top, height) = VerticalRect(glyph, ch, band);
        metrics = new(glyph.Left, glyph.Right, glyph.Width, glyph.FaceTop, glyph.FaceBottom,
            band.Top, band.Baseline, top, height, IsCapAligned(ch));
        return true;
    }

    // Split the text into at most 'limit' balanced lines. Runs of two or more
    // spaces mark intentional groups (for example a title and its counters),
    // so when those exist they are the preferred places to wrap.
    static List<Line> Wrap(GameTitle game, MenuTone tone, string text, double gap, double wordGap,
        double repeatGap, int limit, out bool supported)
    {
        supported = true;
        var words = new List<(string Text, int Gap)>();
        for (int at = 0; at < text.Length;)
        {
            int spaces = 0;
            while (at < text.Length && text[at] == ' ') { spaces++; at++; }
            if (at >= text.Length) break;
            int start = at;
            while (at < text.Length && text[at] != ' ') at++;
            words.Add((text[start..at], words.Count == 0 ? 0 : spaces));
        }
        if (words.Count == 0) return [];
        if (words.Count == 1)
        {
            if (!Layout(game, tone, words[0].Text, gap, wordGap, repeatGap, out var one)) supported = false;
            else if (one.Width > 0) return [one];
            return [];
        }
        bool wide = words.Skip(1).Any(w => w.Gap >= 2);
        // starts[i] is the first word of chunk i, with a sentinel at the end.
        var starts = new List<int> { 0 };
        for (int i = 1; i < words.Count; i++)
            if (!wide || words[i].Gap >= 2) starts.Add(i);
        starts.Add(words.Count);
        string Join(int fromWord, int toWord)
        {
            var builder = new System.Text.StringBuilder();
            for (int i = fromWord; i <= toWord; i++)
            {
                if (i > fromWord) builder.Append(' ', Math.Max(1, words[i].Gap));
                builder.Append(words[i].Text);
            }
            return builder.ToString();
        }
        int m = starts.Count - 1;
        // Word widths and the fixed spaces between them add up, so every line
        // candidate's width is a prefix-sum subtraction rather than another
        // full scan of the substring.
        var wordWidth = new double[words.Count];
        var seen = new Dictionary<string, double>();
        for (int i = 0; i < words.Count; i++)
        {
            if (!seen.TryGetValue(words[i].Text, out double w))
            {
                if (!Layout(game, tone, words[i].Text, gap, wordGap, repeatGap, out var wordLine))
                {
                    supported = false;
                    return [];
                }
                seen[words[i].Text] = w = wordLine.Width;
            }
            wordWidth[i] = w;
        }
        var prefix = new double[words.Count];
        double accumulated = 0;
        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0) accumulated += BreakGap(words[i].Gap, wordGap, repeatGap);
            accumulated += wordWidth[i];
            prefix[i] = accumulated;
        }
        double RangeWidth(int fromWord, int toWord)
        {
            double value = prefix[toWord] - (fromWord > 0 ? prefix[fromWord - 1] : 0);
            if (fromWord > 0) value -= BreakGap(words[fromWord].Gap, wordGap, repeatGap);
            return value;
        }
        var widths = new double[m, m];
        for (int i = 0; i < m; i++)
        for (int j = i; j < m; j++)
            widths[i, j] = RangeWidth(starts[i], starts[j + 1] - 1);
        int count = Math.Min(limit, m);
        // dp[k, i]: the most even way to set the first i chunks in k lines, first
        // minimising the widest line and then the sum of squares.
        var dp = new (double Max, double Sum)[count + 1, m + 1];
        var cut = new int[count + 1, m + 1];
        for (int k = 0; k <= count; k++)
        for (int i = 0; i <= m; i++) dp[k, i] = (double.PositiveInfinity, double.PositiveInfinity);
        dp[0, 0] = (0, 0);
        for (int k = 1; k <= count; k++)
        for (int i = k; i <= m; i++)
        for (int j = k - 1; j < i; j++)
        {
            double w = widths[j, i - 1];
            var previous = dp[k - 1, j];
            var candidate = (Max: Math.Max(previous.Max, w), Sum: previous.Sum + w * w);
            bool better = candidate.Max < dp[k, i].Max - 1e-6 ||
                (Math.Abs(candidate.Max - dp[k, i].Max) <= 1e-6 && candidate.Sum < dp[k, i].Sum - 1e-6);
            if (better)
            {
                dp[k, i] = candidate;
                cut[k, i] = j;
            }
        }
        int bestLines = 1;
        var best = (Max: double.PositiveInfinity, Sum: double.PositiveInfinity);
        for (int k = 1; k <= count; k++)
            if (dp[k, m].Max < best.Max - 1e-6 ||
                (Math.Abs(dp[k, m].Max - best.Max) <= 1e-6 && dp[k, m].Sum < best.Sum - 1e-6))
            {
                best = dp[k, m];
                bestLines = k;
            }
        var cuts = new int[bestLines];
        int end = m, r = bestLines;
        while (r > 0)
        {
            int start = cut[r, end];
            cuts[r - 1] = start;
            end = start;
            r--;
        }
        var lines = new List<Line>(bestLines);
        for (int k = 0; k < bestLines; k++)
        {
            int from = starts[cuts[k]];
            int to = starts[k + 1 < bestLines ? cuts[k + 1] : m] - 1;
            if (!Layout(game, tone, Join(from, to), gap, wordGap, repeatGap, out var line))
            {
                supported = false;
                return [];
            }
            lines.Add(line);
        }
        return lines;
    }

    protected override void OnRender(DrawingContext context)
    {
        if (string.IsNullOrEmpty(Text) || ActualWidth <= 0 || ActualHeight <= 0) return;
        var text = Normalize(Text);
        int maxLines = Math.Max(1, MaxLines);
        var game = MenuArt.GetTitle(this);
        var tone = Lit ? MenuTone.Lit : Tone;
        if (maxLines == 1)
        {
            if (!DrawGame(context,game,text,new Rect(RenderSize),tone,Compact,AlignLeft,AlignRight))
                DrawPlain(context,text);
            return;
        }
        if (!Supported(game, tone, text) || string.IsNullOrWhiteSpace(text))
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            DrawPlain(context, Text);
            return;
        }

        // Keep the line box fixed to the height reserved for MaxLines. Pick the
        // fewest lines that fit it, then draw every line at one shared scale so a
        // long line never shrinks while its neighbour stays large.
        const bool compact = true;
        var (gap, wordGap, repeatGap) = Spacing(compact);
        double lineBox = ActualHeight / maxLines;
        double maxUnits = ActualWidth * CellHeight / lineBox;
        List<Line> wrapped = [];
        for (int n = 1; n <= maxLines; n++)
        {
            var candidate = Wrap(game, tone, text, gap, wordGap, repeatGap, n, out bool ok);
            if (!ok) { DrawPlain(context, Text); return; }
            wrapped = candidate;
            if (candidate.Count == 0) return;
            if (candidate.Max(line => line.Width) <= maxUnits + 1e-6 || n == maxLines) break;
        }
        if (wrapped.Count == 0)
        {
            DrawPlain(context, Text);
            return;
        }
        if (!wrapped.All(line => CanDraw(game, line)))
        {
            DrawPlain(context, Text);
            return;
        }
        double widest = wrapped.Max(line => line.Width);
        double scale = Math.Min(lineBox / CellHeight, widest > 0 ? ActualWidth / widest : double.PositiveInfinity);
        if (scale <= 0 || double.IsInfinity(scale)) return;
        double y = TopAlign ? 0 : (ActualHeight - lineBox * wrapped.Count) / 2;
        var band = BandFor(game);
        foreach (var line in wrapped)
        {
            if (!Paint(context, game, line, new Rect(0, y, ActualWidth, lineBox), scale, AlignLeft, AlignRight, band))
            {
                DrawPlain(context, Text);
                return;
            }
            y += lineBox;
        }
    }
}
