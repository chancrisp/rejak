using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

// Draw the player's menu atlas at its native spacing. The atlas may hold several
// pixels per spacing unit, so it is filtered down to the screen size. Fall back to system text
// on checkouts without the optional, locally generated artwork.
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

    internal static void Load(string root)
    {
        string file = Path.Combine(root, "out/launcher/scenes/Lettering.png");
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

    protected override void OnRender(DrawingContext context)
    {
        string text = (Text ?? "").ToUpperInvariant();
        if (text.Length == 0 || ActualWidth == 0 || ActualHeight == 0) return;
        if (Glyphs[0,0] is null || text.Any(c => c is < ' ' or > 'Z'))
        {
            var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Trebuchet MS"), ActualHeight * .73, Lit ? Brushes.GreenYellow : Brushes.Ivory,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            label.SetFontWeight(FontWeights.Bold);
            if (label.Width > ActualWidth) label.SetFontSize(ActualHeight * .73 * ActualWidth / label.Width);
            context.DrawText(label, new Point(AlignLeft ? 0 : (ActualWidth - label.Width)/2, 0));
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
