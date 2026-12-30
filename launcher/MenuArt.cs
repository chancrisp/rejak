using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

/// <summary>Artwork from this installation. All descendants switch with the game tab.</summary>
public sealed class MenuArt : FrameworkElement
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.RegisterAttached(
        "Title", typeof(GameTitle), typeof(MenuArt), new FrameworkPropertyMetadata(GameTitle.Jak1,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(MenuArt), new FrameworkPropertyMetadata("",
            FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PadProperty = DependencyProperty.RegisterAttached(
        "Pad", typeof(bool), typeof(MenuArt), new FrameworkPropertyMetadata(false,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public static GameTitle GetTitle(DependencyObject element) => (GameTitle)element.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject element, GameTitle value) => element.SetValue(TitleProperty, value);

    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty,value); }
    public bool Fill { get; set; }

    static readonly Dictionary<(GameTitle, string), BitmapSource?> sprites = [];
    static string? root;

    public MenuArt()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    internal static void Load(string art)
    {
        root = Path.Combine(art, "MenuArt");
        sprites.Clear();
    }

    internal static BitmapSource? Sprite(GameTitle game, string key)
    {
        if (root is null || string.IsNullOrWhiteSpace(key)) return null;
        if (sprites.TryGetValue((game, key),out var image)) return image;
        try
        {
            string path = Path.Combine(root,game.Id(),key + ".png");
            if (File.Exists(path))
            {
                using var input = File.OpenRead(path);
                var frame = BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                frame.Freeze();
                image = frame;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
        return sprites[(game,key)] = image;
    }

    // A pipe separates equivalent sprites in the two or three sets of game data.
    internal static string Variant(GameTitle game, string key)
    {
        if (!key.Contains('|')) return key;
        var parts = key.Split('|');
        return parts[Math.Min((int)game,parts.Length-1)];
    }

    internal static bool Paint(DrawingContext dc, GameTitle game, string key, Rect rect, bool fill = false)
    {
        key = Variant(game,key);
        if (Sprite(game,key) is not { } sprite) return false;
        if (!fill)
        {
            double factor = Math.Min(rect.Width/sprite.PixelWidth,rect.Height/sprite.PixelHeight);
            double w = sprite.PixelWidth*factor, h = sprite.PixelHeight*factor;
            rect = new Rect(rect.X+(rect.Width-w)/2,rect.Y+(rect.Height-h)/2,w,h);
        }
        if (key == "Egg" && game == GameTitle.Jak1 && Sprite(game,"Halo") is { } light)
        {
            var halo = rect;
            halo.Inflate(rect.Width*.21,rect.Height*.21);
            dc.DrawImage(light,halo);
        }
        dc.DrawImage(sprite,rect);
        if (key == "Cell" && Sprite(game,"Orbit") is { } bead)
        {
            double side = rect.Width*.21;
            foreach (var (x,y) in new[] { (.36,.20),(.83,.43),(.43,.81) })
                dc.DrawImage(bead,new Rect(rect.X+x*rect.Width-side/2,rect.Y+y*rect.Height-side/2,side,side));
        }
        return true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var title = GetTitle(this);
        var icon = Variant(title,Icon ?? "");
        if (!icon.StartsWith("Key.")) { Paint(dc,title,icon,new Rect(RenderSize),Fill); return; }
        var keys = icon.Split('.');
        bool pad = (bool)GetValue(PadProperty);
        var caption = keys[pad ? 2 : 1];
        if (ActualWidth < 12 || ActualHeight < 12) return;
        bool circular = pad && caption.Length==1;
        var h = Math.Min(ActualHeight-3, 29);
        var w = Math.Min(ActualWidth-3, circular ? h : caption.Length*13+14);
        var body = new Rect((ActualWidth-w)/2,(ActualHeight-h)/2,w,h);
        var (light, dark, edge) = title switch
        {
            GameTitle.Jak2 => (Color.FromRgb(99,122,135), Color.FromRgb(18,30,40), Brushes.LightSteelBlue),
            GameTitle.Jak3 => (Color.FromRgb(158,102,54), Color.FromRgb(46,25,17), Brushes.BurlyWood),
            _ => (Color.FromRgb(207,112,39), Color.FromRgb(73,35,17), Brushes.Wheat)
        };
        var face = new LinearGradientBrush(light,dark,90);
        var shadow = new Pen(new SolidColorBrush(Color.FromArgb(220,20,9,4)),5);
        if (title == GameTitle.Jak1 || circular)
        {
            double bevel = circular ? h/2 : 6;
            dc.DrawRoundedRectangle(null,shadow,body,bevel,bevel);
            dc.DrawRoundedRectangle(face,new Pen(edge,1.5),body,bevel,bevel);
        }
        else
        {
            dc.PushTransform(new TranslateTransform(body.X,body.Y));
            var key = AtlasFrame.Edge(w,h,0,Math.Min(6,h/3));
            dc.DrawGeometry(null,shadow,key);
            dc.DrawGeometry(face,new Pen(edge,1.5),key);
            dc.Pop();
        }
        body.Inflate(-3,-2);
        MenuText.DrawGame(dc,title,caption,body,MenuTone.Normal);
    }
}
