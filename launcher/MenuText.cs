using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

// Draw the player's menu atlas at its native spacing. The atlas may hold several
// pixels per spacing unit, so it is filtered down to the screen size. Before the player's disc
// has been imported there is no atlas, so a system font gets the same colours and shadow.
public sealed class MenuText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MenuText), new FrameworkPropertyMetadata("",
            FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LitProperty = DependencyProperty.Register(
        nameof(Lit), typeof(bool), typeof(MenuText), new FrameworkPropertyMetadata(false,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool Lit { get => (bool)GetValue(LitProperty); set => SetValue(LitProperty, value); }
    public bool AlignLeft { get; set; }

    private static readonly BitmapSource?[,] Glyphs = new BitmapSource?[2, 80];
    private static readonly int[] Advances =
        [19,19,19,21,19,18,20,20,11,16,21,17,23,18,21,19,22,20,20,20,22,23,23,23,23,20];

    public MenuText() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    internal static void Load(string art)
    {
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
                var glyph = new CroppedBitmap(image, new Int32Rect(
                    glyphIndex % 10 * 28 * unit, (glyphIndex / 10 + mode * 8) * 36 * unit,
                    GlyphWidth((char)(i + 16)) * unit, 36 * unit));
                glyph.Freeze();
                Glyphs[mode, i] = glyph;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }

    private static int GlyphWidth(char c) => c == '\'' ? 5 : 28;

    private static int Advance(char c) => c switch
    {
        >= 'A' and <= 'Z' => Advances[c - 'A'],
        ' ' => 12, '.' => 9, '\'' => 11, '1' => 13, '%' => 24, _ => 21
    };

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

    private void DrawPlain(DrawingContext context, string text)
    {
        var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, PlainFont,
            ActualHeight * .72, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (label.Width > ActualWidth) label.SetFontSize(ActualHeight * .72 * ActualWidth / label.Width);
        var place = new Point(AlignLeft ? 0 : (ActualWidth - label.Width) / 2, (ActualHeight - label.Height) / 2);
        var letters = label.BuildGeometry(place);
        double drop = ActualHeight * .055;
        context.PushTransform(new TranslateTransform(drop, drop));
        context.DrawGeometry(PlainShadow, new Pen(PlainShadow, drop) { LineJoin = PenLineJoin.Round }, letters);
        context.Pop();
        context.DrawGeometry(Lit ? PlainLit : PlainInk, null, letters);
    }

    protected override void OnRender(DrawingContext context)
    {
        string text = (Text ?? "").ToUpperInvariant();
        if (text.Length == 0 || ActualWidth == 0 || ActualHeight == 0) return;
        if (Glyphs[0,0] is null || text.Any(c => c is < ' ' or > 'Z'))
        {
            DrawPlain(context, text);
            return;
        }

        int width = text.Sum(Advance) + 5;
        double scale = Math.Min(ActualHeight / 36, ActualWidth / (width * 1.22));
        double x = AlignLeft ? 0 : (ActualWidth - width * scale * 1.22) / 2;
        double y = (ActualHeight - 36 * scale) / 2;
        foreach (char c in text)
        {
            if (c != ' ')
                context.DrawImage(Glyphs[Lit ? 1 : 0, c - 16],
                    new Rect(x, y, GlyphWidth(c) * scale * 1.22, 36 * scale));
            x += Advance(c) * scale * 1.22;
        }
    }
}
