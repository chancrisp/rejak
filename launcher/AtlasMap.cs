using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace ReJak.Launcher;

/// <summary>World-space drawing surface. The plate and pins share one transform at every zoom.</summary>
public sealed class AtlasMap : FrameworkElement
{
    static readonly Brush Sea = Ink(25,48,45), Coffee = Ink(40,19,10), Bone = Ink(255,236,178),
        Highlight = Ink(255,253,220), Orange = Ink(253,129,44), Yellow = Ink(255,216,63),
        Flyer = Ink(222,55,40), Found = Ink(109,177,146), Deep = Ink(71,42,26);
    static readonly Typeface Face = new("Candara Bold");
    static readonly Pen Outline = new(Coffee, 2), Engraved = new(Bone, 1.5);
    static readonly Geometry Cell = Shape("M0,-10 L4,-4 8,-4 8,4 4,4 0,10 -4,4 -8,4 -8,-4 -4,-4 Z");
    static readonly Geometry Wings = Shape("M0,-1 Q-15,-15 -11,-4 Q-8,2 0,2 Q8,2 11,-4 Q15,-15 0,-1 Z");
    static readonly Geometry Tip = Shape("M0,-15 L6,5 0,2 -6,5 Z");
    static readonly Geometry Orb = Shape("M0,-9 C-5,-9 -10,1 -5,6 C-2,9 2,9 5,6 C10,1 5,-9 0,-9 Z");
    static readonly Geometry Tick = Shape("M-4,0 L-1,3 4,-3");
    static readonly Geometry Hidden = Shape("M-10,0 L-5,-9 5,-9 10,0 5,9 -5,9 Z");
    static Geometry Shape(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    static Brush Ink(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r,g,b));
        brush.Freeze();
        return brush;
    }

    sealed record Pin(Point Position, List<AtlasMarker> Items);
    readonly List<Pin> pins = [];
    internal Action? SelectionChanged;
    internal AtlasMarker? Selection { get; private set; }
    internal AtlasMarker[] VisibleMarkers { get; private set; } = [];
    AtlasArea? area;
    AtlasProgress? state;
    BitmapSource? plate;
    double zoom = 1;
    Vector shift;
    Point down, last;
    bool dragged;
    public AtlasMap()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
    }

    internal void Display(string folder, AtlasArea next, AtlasProgress progress, AtlasMarker[] visible)
    {
        if (area != next)
        {
            using var file = File.OpenRead(Path.Combine(folder, next.Id + ".jpg"));
            plate = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            plate.Freeze();
            ResetView();
        }
        area = next;
        state = progress;
        VisibleMarkers = visible;
        Selection = null;
        InvalidateVisual();
    }

    internal void ResetView()
    {
        zoom = 1;
        shift = default;
        InvalidateVisual();
    }

    Point Center => new(ActualWidth/2, ActualHeight/2);
    double Scale => area is null ? 1 : zoom*Math.Min(ActualWidth/area.Bounds[2], ActualHeight/area.Bounds[3]);
    Vector Local(AtlasMarker m)
    {
        var b = area!.Bounds;
        return new Vector(m.X-b[0]-b[2]/2, m.Z-b[1]-b[3]/2)*Scale;
    }
    Point View(AtlasMarker m) => Center + shift + Local(m);
    void Constrain()
    {
        if (area is null) return;
        double dx = Math.Max(0, (Scale*area.Bounds[2] - ActualWidth)/2);
        double dy = Math.Max(0, (Scale*area.Bounds[3] - ActualHeight)/2);
        shift = zoom == 1 ? default : new(Math.Clamp(shift.X,-dx,dx), Math.Clamp(shift.Y,-dy,dy));
    }

    void Zoom(double factor, Point anchor)
    {
        var next = Math.Clamp(zoom*factor, 1, 10);
        shift = anchor - Center - (anchor - Center - shift)*(next/zoom);
        zoom = next;
        Constrain();
        InvalidateVisual();
    }
    internal void ZoomBy(double factor) => Zoom(factor, Selection is null ? Center : View(Selection));

    internal void SelectPin(AtlasMarker? m, bool center = false)
    {
        Selection = m;
        if (center && m is not null && zoom > 1)
        {
            shift = -Local(m);
            Constrain();
        }
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    internal void Step(int step)
    {
        if (VisibleMarkers.Length == 0) return;
        int i = Selection is null ? (step < 0 ? 0 : -1) : Array.IndexOf(VisibleMarkers, Selection);
        SelectPin(VisibleMarkers[(i + step + VisibleMarkers.Length) % VisibleMarkers.Length], true);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Delta != 0) Zoom(e.Delta > 0 ? 1.4 : 1/1.4, e.GetPosition(this));
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        down = last = e.GetPosition(this);
        dragged = false;
        CaptureMouse();
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var here = e.GetPosition(this);
        dragged |= (here-down).LengthSquared > 16;
        if (dragged)
        {
            shift += here-last;
            Constrain();
            InvalidateVisual();
        }
        last = here;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        if (dragged) return;
        var here = e.GetPosition(this);
        var pin = pins.Where(p => (p.Position-here).Length <= 17).MinBy(p => (p.Position-here).LengthSquared);
        if (pin is { Items.Count: > 1 } && zoom < 9.9)
        {
            Zoom(2, pin.Position);
            SelectPin(pin.Items[0], true);
        }
        else if (pin is not null)
        {
            int i = Selection is null ? -1 : pin.Items.IndexOf(Selection);
            SelectPin(pin.Items[(i+1)%pin.Items.Count]);
        }
        else SelectPin(null);
        e.Handled = true;
    }

    void Label(DrawingContext d, string text, Point at, double size, Brush brush)
    {
        if (MenuText.DrawGame(d,MenuArt.GetTitle(this),text.ToUpperInvariant(),
            new Rect(at.X-3*size,at.Y-size*.68,6*size,size*1.36),
            brush == Bone ? MenuTone.Gold : MenuTone.Normal)) return;
        var glyph = new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Face,
            size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        d.DrawText(glyph,new Point(at.X - glyph.Width/2, at.Y - glyph.Height/2));
    }

    protected override void OnRender(DrawingContext d)
    {
        var frame = new Rect(RenderSize);
        if (area is null || plate is null || state is null || Scale <= 0) return;
        var game = MenuArt.GetTitle(this);
        d.PushClip(AtlasFrame.Edge(ActualWidth,ActualHeight,0,17));
        d.DrawRectangle(Sea, null, frame);
        Constrain();
        var center = Center + shift;
        double w = area.Bounds[2]*Scale, h = area.Bounds[3]*Scale;
        var bounds = new Rect(center.X-w/2, center.Y-h/2, w, h);
        d.DrawImage(plate, bounds);
        pins.Clear();
        foreach (var m in VisibleMarkers)
        {
            var pos = View(m);
            if (pos.X < -15 || pos.X > ActualWidth+15 || pos.Y < -15 || pos.Y > ActualHeight+15) continue;
            var group = pins.FirstOrDefault(p => (p.Position-pos).LengthSquared < 24*24);
            if (group is not null) group.Items.Add(m);
            else pins.Add(new(pos, [m]));
        }
        foreach (var pin in pins)
        {
            var p = pin.Position;
            var marker = pin.Items[0];
            bool done = state.Bank is not null && pin.Items.All(m => state.Taken(m) == m.Total);
            bool active = Selection is not null && pin.Items.Contains(Selection);
            d.PushTransform(new TranslateTransform(p.X,p.Y));
            if (active)
            {
                d.DrawEllipse(Deep,new Pen(Coffee,4),default,15,15);
                if (!MenuArt.Paint(d,game,"Select|Ring",new Rect(-21,-21,42,42)))
                    d.DrawEllipse(null,new Pen(Highlight,3),default,15,15);
            }
            if (active && Selection is { } selected)
            {
                marker = selected;
                done = state.Bank is not null && state.Taken(marker) == marker.Total;
            }
            if (done)
            {
                d.DrawEllipse(Found,Outline,default,7,7);
                d.DrawGeometry(null,Outline,Tick);
            }
            else if (pin.Items.Count > 1 && !active)
            {
                d.DrawEllipse(Deep,new Pen(Bone,1.5),default,11,11);
                Label(d,pin.Items.Count.ToString(),default,pin.Items.Count > 9 ? 12 : 14,Highlight);
            }
            else if (marker.Kind == AtlasKind.Cell && !MenuArt.Paint(d,game,"Cell",new Rect(-17,-17,34,34)))
            {
                d.DrawGeometry(Yellow,Outline,Cell);
                d.DrawEllipse(Highlight,Outline,default,3,3);
            }
            else if (marker.Kind == AtlasKind.Fly && !MenuArt.Paint(d,game,"Fly",new Rect(-13,-13,26,26)))
            {
                d.DrawGeometry(Bone,Outline,Wings);
                d.DrawEllipse(Flyer,Outline,default,5,7);
            }
            else if (marker.IsOrb)
            {
                double radius = marker.Hidden ? 7 : 10;
                if (marker.Hidden)
                {
                    d.DrawGeometry(Deep,new Pen(Coffee,4),Hidden);
                    d.DrawGeometry(null,new Pen(marker.Kind == AtlasKind.Cache ? Brushes.Cyan : Yellow,2),Hidden);
                }
                else d.DrawEllipse(Coffee,null,default,8,10);
                if (!MenuArt.Paint(d,game,"Egg",new Rect(-radius,-radius,2*radius,2*radius)))
                {
                    d.DrawGeometry(Orange,Outline,Orb);
                    d.DrawEllipse(Yellow,null,new Point(-1,-3),2.2,2.8);
                    d.DrawLine(Outline,new Point(-5,2),new Point(5,2));
                }
            }
            d.Pop();
        }
        d.PushTransform(new TranslateTransform(ActualWidth - 30,32));
        d.DrawEllipse(Deep,Engraved,default,19,19);
        d.PushTransform(new TranslateTransform(0,-3));
        d.DrawGeometry(Bone,null,Tip);
        d.Pop();
        Label(d,"N",new Point(0,9),10,Bone);
        d.Pop();
        var meters = new[] { 1,2,5,10,20,50,100,200,500,1000 }.LastOrDefault(m => m*Scale <= 96, 1);
        double length = meters*Scale;
        var bar = new Point(21,ActualHeight-18);
        d.DrawLine(new Pen(Coffee,4),bar,bar+new Vector(length,0));
        d.DrawLine(Engraved,bar,bar+new Vector(length,0));
        foreach (var delta in new[]{0d,length})
            d.DrawLine(Engraved,bar+new Vector(delta,0),bar+new Vector(delta,-5));
        Label(d,$"{meters} m",bar+new Vector(Math.Max(25,length/2),-16),14,Bone);
        if (IsKeyboardFocused) d.DrawGeometry(null, new Pen(Yellow,6),AtlasFrame.Edge(ActualWidth,ActualHeight,2,15));
        d.Pop();
    }
}
