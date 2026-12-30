using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

// The left page of the mission menu is a view through a warp gate. The art
// and metal fittings come from the selected game, in the local menu cache.
public sealed class ReplayWindow : FrameworkElement
{
    BitmapSource? scenery;
    double top;
    double height = 1;

    public ReplayWindow()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    internal void SetScene(BitmapSource? source, string id)
    {
        scenery = source;
        (top,height) = id switch
        {
            "training" => (.015,.725),
            "haven" or "castle" => (0,.735),
            "snow" or "village3" => (0,.65),
            "citadel" or "ogre" => (.135,.73),
            _ => (0,1)
        };
        InvalidateVisual();
    }

    static LinearGradientBrush Alloy(string light, string medium, string dark)
    {
        var gradient = new LinearGradientBrush { StartPoint=new(.24,0), EndPoint=new(.68,1) };
        foreach (var (c,p) in new[] { (light,0d), (medium,.24), (dark,.53), (medium,.78), (light,1d) })
            gradient.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(c),p));
        gradient.Freeze();
        return gradient;
    }

    static readonly Brush Bronze = Alloy("#FFDB7A","#BD6623","#602811");
    static readonly Brush Steel = Alloy("#DEE2D0","#808F92","#2A3239");
    static readonly Brush Iron = Alloy("#FFCE88","#A25B35","#341D12");
    static readonly Brush Inset = Alloy("#623921","#392013","#150B08");
    static readonly Brush Stone = Alloy("#564E44","#252225","#0F1116");

    protected override void OnRender(DrawingContext dc)
    {
        const double c = 210;
        var title = MenuArt.GetTitle(this);
        var first = title == GameTitle.Jak1;
        var rim = title == GameTitle.Jak2 ? Steel : first ? Bronze : Iron;
        var deep = first ? Inset : Stone;
        var center = new Point(c,c);
        dc.PushTransform(new ScaleTransform(ActualWidth/420, ActualHeight/420));
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(123,18,7,3)),null,new(c+3,c+9),193,193);
        dc.DrawEllipse(rim,new Pen(deep,5),center,190,190);
        dc.DrawEllipse(deep,new Pen(rim,3),center,179,179);
        dc.DrawEllipse(Brushes.Black,new Pen(rim,4),center,161,161);
        if (scenery is { } art)
        {
            var photo = new ImageBrush(art)
            {
                ViewboxUnits=BrushMappingMode.RelativeToBoundingBox, Viewbox=new(0,top,1,height),
                Stretch=Stretch.UniformToFill, AlignmentX=AlignmentX.Center, AlignmentY=AlignmentY.Center
            };
            dc.DrawEllipse(photo,null,center,159,159);
            var shade = new RadialGradientBrush();
            shade.GradientStops.Add(new(Colors.Transparent,.72));
            shade.GradientStops.Add(new(Color.FromArgb(120,24,8,1),1));
            dc.DrawEllipse(shade,null,center,159,159);
        }
        if (!first) MenuArt.Paint(dc,title,"Ring",new(46,46,328,328),true);

        for (int i=0;i<12;i++)
        {
            dc.PushTransform(new RotateTransform(30*i,c,c));
            if (i%3 == 0)
            {
                var plate = new StreamGeometry();
                using (var g = plate.Open())
                {
                    g.BeginFigure(new(c-33,25),true,true);
                    g.PolyLineTo(new Point[] { new(c-18,7), new(c+18,7), new(c+33,25),
                        new(c+20,46), new(c,54), new(c-20,46) },true,false);
                }
                dc.DrawGeometry(rim,new Pen(deep,4),plate);
                if (first)
                {
                    dc.DrawEllipse(deep,null,new(c,30),16,16);
                    MenuArt.Paint(dc,title,"Next",new(c-12,17,24,26));
                }
                else MenuArt.Paint(dc,title,"Bolt",new(c-13,17,26,26));
            }
            else if (first)
            {
                MenuArt.Paint(dc,title,"Orbit",new(c-8,31,16,16));
                dc.DrawLine(new Pen(Brushes.BurlyWood,1.6),new(c-19,32),new(c-17,45));
                dc.DrawLine(new Pen(Brushes.BurlyWood,1.6),new(c+19,32),new(c+17,45));
            }
            else MenuArt.Paint(dc,title,"Seam",new(c-13,30,26,17),true);
            dc.Pop();
        }
        dc.Pop();
    }
}
