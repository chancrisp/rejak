using System.Windows;
using System.Windows.Media;

namespace ReJak.Launcher;

/// <summary>Pause-menu mask and the metal edge around the map.</summary>
public sealed class AtlasFrame : FrameworkElement
{
    public bool Outer { get; set; }
    public bool Corners { get; set; }
    public AtlasFrame()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    internal static Geometry Edge(double w, double h, double inset, double cut)
    {
        var frame = new StreamGeometry();
        using (var path = frame.Open())
        {
            path.BeginFigure(new(inset+cut,inset),true,true);
            path.PolyLineTo(new Point[] {
                new(w-inset-cut,inset), new(w-inset,inset+cut), new(w-inset,h-inset-cut),
                new(w-inset-cut,h-inset), new(inset+cut,h-inset), new(inset,h-inset-cut),
                new(inset,inset+cut) },true,false);
        }
        frame.Freeze();
        return frame;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 60 || h < 60) return;
        GameTitle game = MenuArt.GetTitle(this);
        if (Corners)
        {
            if (game == GameTitle.Jak1 || MenuArt.Sprite(game,"Rim") is not { } rim) return;
            var trim = new ImageBrush(rim) { TileMode=TileMode.Tile,
                ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,100,43) };
            var band = Geometry.Parse("M-3,-3 L98,-3 70,19 52,19 19,52 19,70 -3,98 Z");
            var edge = Geometry.Parse("M-2,94 L17,70 17,50 50,17 70,17 94,-2");
            foreach (double mx in new[] { 1d,-1d })
            foreach (double my in new[] { 1d,-1d })
            {
                dc.PushTransform(new ScaleTransform(mx,my,w/2,h/2));
                dc.DrawGeometry(trim,new Pen(Brushes.Black,3),band);
                dc.DrawGeometry(null,new Pen(game == GameTitle.Jak2 ? Brushes.Silver : Brushes.Peru,2),edge);
                MenuArt.Paint(dc,game,"Bolt",new Rect(7,7,19,19));
                dc.Pop();
            }
            return;
        }
        if (Outer && game == GameTitle.Jak1)
        {
            MenuArt.Paint(dc,game,"Left",new Rect(0,0,142,h),true);
            MenuArt.Paint(dc,game,"Right",new Rect(w-321,0,321,h),true);
            return;
        }
        var dark = new SolidColorBrush(Color.FromRgb(35,15,9));
        var brass = new LinearGradientBrush(Color.FromRgb(255,220,127),Color.FromRgb(164,69,19),72);
        brass.GradientStops.Add(new GradientStop(Color.FromRgb(184,89,24),.37));
        brass.GradientStops.Add(new GradientStop(Color.FromRgb(255,192,84),.64));
        var metal = game == GameTitle.Jak2 ? Brushes.Silver : Brushes.Peru;
        if (Outer)
        {
            // The sequels use the inset metalwork from the load/save wheel.
            var panel = Edge(160,h-98,1,30);
            dc.PushTransform(new TranslateTransform(w-180,60));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(170,29,19,13)),new Pen(dark,6),panel);
            if (MenuArt.Sprite(game,"Rim") is { } texture)
            {
                var border = new ImageBrush(texture) { TileMode=TileMode.Tile,
                    ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,96,32) };
                dc.DrawGeometry(null,new Pen(border,17),panel);
            }
            dc.DrawGeometry(null,new Pen(metal,1.5),Edge(160,h-98,8,26));
            foreach (var x in new[] { 15.0,145 })
                foreach (var y in new[] { 15.0,h-113 })
                    MenuArt.Paint(dc,game,"Bolt",new Rect(x-10,y-10,20,20));
            dc.Pop();
            return;
        }

        var shape = Edge(w,h,6,18);
        dc.DrawGeometry(null,new Pen(dark,12),shape);
        dc.DrawGeometry(null,new Pen(brass,8),shape);
        if (game != GameTitle.Jak1 && MenuArt.Sprite(game,"Plate") is { } steel)
            dc.DrawGeometry(null,new Pen(new ImageBrush(steel) { TileMode=TileMode.Tile,
                ViewportUnits=BrushMappingMode.Absolute, Viewport=new Rect(0,0,50,40) },8),shape);
        dc.DrawGeometry(null,new Pen(game == GameTitle.Jak1 ? Brushes.Wheat : metal,1.25),Edge(w,h,9,17));
        foreach (var x in new[] { 12.0,w-12 })
            foreach (var y in new[] { 12.0,h-12 })
            {
                if (game == GameTitle.Jak1)
                {
                    dc.DrawEllipse(dark,new Pen(brass,3),new(x,y),6,6);
                    dc.DrawEllipse(Brushes.Turquoise,null,new(x,y),3.4,3.4);
                }
                else MenuArt.Paint(dc,game,"Bolt",new Rect(x-8,y-8,16,16));
            }
    }
}
