using System.Windows;
using System.Windows.Media;

namespace ReJak.Launcher;

// The five chapter buttons sit on one continuous, engraved route. Coordinates
// are in the same 1200 x 675 design space as the other launcher pages.
public sealed class SeedTrail : FrameworkElement
{
    SeedProgress progress;
    SeedChapter selected;
    static readonly Dictionary<string,Geometry> shapes = [];
    static readonly Dictionary<uint,Brush> paint = [];

    internal void Update(SeedProgress next, SeedChapter target)
    {
        if (progress == next && selected == target) return;
        progress = next;
        selected = target;
        InvalidateVisual();
    }

    static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    static Brush Ink(uint color)
    {
        if (paint.TryGetValue(color, out var brush)) return brush;
        brush = new SolidColorBrush(Rgb(color));
        brush.Freeze();
        return paint[color] = brush;
    }

    static Pen Edge(uint color, double width) => new(Ink(color), width)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
    };

    static Brush Shade(uint top, uint bottom) => new LinearGradientBrush(Rgb(top), Rgb(bottom), 80);

    static Geometry Shape(string path)
    {
        if (shapes.TryGetValue(path, out var shape)) return shape;
        shape = Geometry.Parse(path);
        shape.Freeze();
        return shapes[path] = shape;
    }

    static void Inlay(DrawingContext dc, string path, uint top, uint bottom, uint trim = 0x281006, double edge = 2) =>
        dc.DrawGeometry(Shade(top, bottom), Edge(trim, edge), Shape(path));

    static void Stroke(DrawingContext dc, string path, uint color, double width) =>
        dc.DrawGeometry(null, Edge(color, width), Shape(path));

    static void Halo(DrawingContext dc, double radius, uint tint, byte strength)
    {
        var color = Rgb(tint);
        color.A = strength;
        var fade = color;
        fade.A = 0;
        dc.DrawEllipse(new RadialGradientBrush(color, fade), null, default, radius, radius);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var game = MenuArt.GetTitle(this);
        var (light, dark) = game switch
        {
            GameTitle.Jak2 => (0xe7e7cdU, 0x455861U),
            GameTitle.Jak3 => (0xffcb77U, 0x623a25U),
            _ => (0xffcc66U, 0x8c3b12U)
        };
        void Link(string path, bool wet, bool active)
        {
            Stroke(dc, path, 0x1b0c06, 21);
            Stroke(dc, path, light, 16);
            Stroke(dc, path, dark, 13);
            Stroke(dc, path, 0x27180f, 9);
            Stroke(dc, path, active ? wet ? 0x39d8f5U : 0xffab21U : 0x574539U, 6);
            if (active) Stroke(dc, path, wet ? 0xdfffffU : 0xfffc99U, 2.2);
        }
        Link("M 321 305 C 393 307 388 213 468 213 H 589", false, progress.Sun > 0);
        Link("M 321 321 C 393 319 388 412 468 412 H 589", true, progress.Rain > 0);
        Link("M 635 213 H 910", false, progress.Sun >= 2);
        Link("M 635 412 H 910", true, progress.Rain >= 2);
        void Buckle(int x, int y, bool wet, bool active)
        {
            dc.PushTransform(new TranslateTransform(x,y));
            Inlay(dc, "M -37 -12 L -5 -12 L 0 -18 L 5 -12 L 36 -12 L 44 0 L 36 12 L 5 12 L 0 18 L -5 12 L -37 12 L -28 0 Z", light, dark);
            Inlay(dc, "M -25 -7 H 27 L 34 0 L 27 7 H -25 L -20 0 Z", 0x130d08, 0x633419);
            for (int i = 0; i < 3; i++)
            {
                dc.PushTransform(new TranslateTransform(i * 15 - 11,0));
                Inlay(dc, "M -3 -6 L 6 0 L -3 6 L 0 0 Z",
                    active ? 0xfeffcdU : 0x9d8a68U, active ? wet ? 0x3eeaffU : 0xffb71eU : 0x7b664dU, 0x2d1a0c, 1);
                dc.Pop();
            }
            dc.Pop();
        }
        Buckle(464, 213, false, progress.Sun > 0);
        Buckle(464, 412, true, progress.Rain > 0);
        Buckle(778, 213, false, progress.Sun >= 2);
        Buckle(778, 412, true, progress.Rain >= 2);

        void Chapter(SeedChapter chapter, double x, double y, double scale = 1)
        {
            bool focus = chapter == selected;
            bool locked = !progress.Available(chapter);
            bool finished = progress.Finished(chapter);
            bool wet = chapter is SeedChapter.RainTree or SeedChapter.RainChamber;
            uint tint = chapter == SeedChapter.Sandover ? 0xa9f83bU : wet ? 0x42ecfeU : 0xffb525U;
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new ScaleTransform(scale,scale));
            if (focus) Halo(dc, 121, 0xf2ec37, 168);
            dc.DrawEllipse(Ink(0x150905), Edge(0x130b03, 4), new Point(1,3), 68, 68);
            dc.DrawEllipse(Shade(light, dark), Edge(focus ? 0xf3ff73U : 0x371f14U, focus ? 3.5 : 2), default, 67, 67);
            dc.DrawEllipse(Shade(dark, light), Edge(0x542909, 2), default, 63, 63);
            for (int i = 0; i < 12; i++)
            {
                dc.PushTransform(new RotateTransform(i * 30));
                if (i % 3 == 0)
                    Inlay(dc,"M -10 -62 L -5 -70 L 5 -70 L 10 -62 L 2 -54 L -2 -54 Z",light,dark,0x2d1309,1.6);
                else
                    dc.DrawEllipse(Shade(light,dark), Edge(0x341d10,1.2), new Point(0,-59),3,3);
                dc.Pop();
            }
            dc.DrawEllipse(Shade(0x140f0b, wet ? 0x103537U : 0x553316U), Edge(0x2b1309, 3), default, 54, 54);
            dc.DrawEllipse(null, Edge(locked ? 0x7a6042U : tint, 1.6), default, 51, 51);
            if (locked) dc.PushOpacity(.57);
            Halo(dc, 51, tint, 113);
            switch (chapter)
            {
                case SeedChapter.Sandover: Sprout(dc); break;
                case SeedChapter.SunTree: Tree(dc, false); break;
                case SeedChapter.RainTree: Tree(dc, true); break;
                case SeedChapter.SunChamber: Flower(dc); break;
                case SeedChapter.RainChamber: Spring(dc); break;
            }
            if (locked) dc.Pop();
            if (locked || finished)
            {
                dc.PushTransform(new TranslateTransform(43,42));
                dc.DrawEllipse(Shade(light, dark), Edge(0x2b160c, 2.5), default, 20, 20);
                dc.DrawEllipse(Ink(0x23190f), Edge(0x4d2911, 1), default, 16, 16);
                if (locked)
                {
                    Stroke(dc, "M -6 0 V -6 A 6 6 0 0 1 6 -6 V 0", 0xfad171, 3);
                    Inlay(dc, "M -10 -2 H 10 V 9 L 0 12 L -10 9 Z",0xffed9c,0xb75d19,0x6e3811,1);
                    dc.DrawEllipse(Ink(0x361808), null, new Point(0,3), 2.4, 2.4);
                    Stroke(dc,"M 0 4 V 7",0x361808,2.8);
                }
                else Stroke(dc,"M -10 0 L -3 8 L 11 -8",0xc6fa42,5);
                dc.Pop();
            }
            if (focus)
            {
                for (int i = 0; i < 2; ++i)
                {
                    dc.PushTransform(new ScaleTransform(i == 0 ? -1 : 1, 1));
                    Inlay(dc, "M 72 0 L 94 -15 L 90 0 L 94 15 Z", 0xffffa6, 0xb0dd12, 0x3e2905, 2.5);
                    dc.Pop();
                }
            }
            dc.Pop();
            dc.Pop();
        }

        Chapter(SeedChapter.Sandover,236,312,1.53);
        Chapter(SeedChapter.SunTree,601,213);
        Chapter(SeedChapter.RainTree,601,412);
        Chapter(SeedChapter.SunChamber,955,213);
        Chapter(SeedChapter.RainChamber,955,412);
    }

    static void Sprout(DrawingContext dc)
    {
        Inlay(dc,"M -30 23 Q -11 20 -7 7 Q 10 0 24 12 Q 33 27 13 39 C -8 48 -27 37 -30 23 Z",0xffe781,0xae3e09);
        Stroke(dc,"M -24 26 Q -3 36 9 20 T 26 18",0x683207,3);
        Stroke(dc,"M -22 24 Q -4 33 7 18 Q 15 9 22 15",0xffe386,1.5);
        Stroke(dc,"M -10 18 Q 6 5 -2 -16",0x321a05,8);
        Stroke(dc,"M -10 18 Q 6 5 -2 -16",0xcde637,4);
        Inlay(dc,"M 0 -9 Q -13 -35 26 -39 Q 28 -14 0 -9 Z",0xfffe8d,0x69a807);
        Inlay(dc,"M 0 0 Q -33 9 -38 -22 Q -8 -30 0 0 Z",0xcdff4c,0x448a09);
        Inlay(dc,"M 1 8 Q 9 -13 39 -10 Q 27 9 1 8 Z",0xc7ea27,0x519d0a);
        Stroke(dc,"M -27 -16 L -2 -2 M 1 -10 L 17 -30 M 4 6 L 26 -5",0x447e0d,2.2);
        Stroke(dc,"M -33 -20 Q -16 -22 -7 -10 M 1 -23 Q 6 -33 21 -36",0xf5ff99,2);
    }

    static void Tree(DrawingContext dc, bool rain)
    {
        uint foliage = rain ? 0x3adae8U : 0xffce2eU;
        if (rain)
        {
            Inlay(dc,"M -38 -3 Q -46 -26 -22 -26 Q -10 -46 8 -34 Q 23 -31 21 -21 Q 42 -23 39 4 Q 21 -4 0 1 Q -17 -8 -38 -3 Z",0xb9feff,0x139898);
            Stroke(dc,"M -33 -13 Q -39 2 -35 16 M -26 -12 V 4 M 26 -9 Q 25 9 22 13 M 34 -5 V 17",foliage,3);
        }
        else
        {
            for (var i = 0; i < 10; ++i)
            {
                dc.PushTransform(new RotateTransform(36*i,0,-10));
                Inlay(dc,"M -5 -32 L 0 -44 L 5 -32 Z",0xfffa7a,0xff8512,0x75340b,1);
                dc.Pop();
            }
            dc.DrawEllipse(Shade(0xfff893,0xff8607),Edge(0xffda57,2),new Point(0,-10),21,21);
        }
        Inlay(dc,"M -33 31 Q -8 26 -7 12 Q -9 -3 -25 -6 L -25 -18 L -18 -9 L -7 -6 L -12 -23 L -2 -16 L 2 -29 L 5 -8 L 17 -12 L 25 -21 L 21 -5 Q 2 3 6 14 Q 9 25 31 30 L 11 30 L 15 37 L 0 30 L -15 37 L -13 30 Z",
              rain ? 0x88c8beU : 0xd69134U, 0x683016,0x301908);
        Stroke(dc,"M -19 28 Q 4 24 -3 -7 M -1 12 Q 0 1 14 -5",rain ? 0xb2fbecU : 0xffd677U,2);
        if (!rain)
        {
            Inlay(dc,"M -20 -10 Q -36 -4 -40 -21 Q -27 -24 -20 -10 Z",foliage,0xe15b0a);
            Inlay(dc,"M 18 -6 Q 26 -25 40 -17 Q 34 0 18 -6 Z",foliage,0xd98206);
        }
    }

    static void Flower(DrawingContext dc)
    {
        for (int i = 0; i < 8; ++i)
        {
            dc.PushTransform(new RotateTransform(45*i));
            Inlay(dc,"M 0 -8 Q -21 -19 0 -44 Q 19 -23 0 -8 Z",0xfff38c,0xed5a0b,0x70360e);
            Stroke(dc,"M 0 -12 Q -5 -24 0 -36",0xffdb39,2);
            dc.Pop();
        }
        dc.DrawEllipse(Shade(0xfeee89,0xdc5c0a),Edge(0x66350b,2),default,17,17);
        Stroke(dc,"M 3 0 Q -2 -6 -6 0 C -11 11 12 15 12 0 Q 12 -11 -2 -12",0x833a09,3);
    }

    static void Spring(DrawingContext dc)
    {
        dc.DrawEllipse(Shade(0x348ea3,0x105f71),Edge(0x57b9c1,2),new Point(0,23),36,11);
        dc.DrawEllipse(null,Edge(0x88f6fc,2),new Point(0,23),22,6);
        Inlay(dc,"M 0 -43 C -4 -27 -22 -18 -20 -2 C -18 23 19 24 20 -2 C 22 -17 4 -30 0 -43 Z",0xe2ffff,0x1186de,0x19364c);
        Stroke(dc,"M -4 -17 Q -22 1 -5 8",0xf1ffff,4);
        Stroke(dc,"M 18 18 Q 26 1 40 4 M -18 18 Q -26 1 -40 4",0x63dbef,3);
        dc.DrawEllipse(Ink(0xb0fdff),null,new Point(32,-5),3,5);
        dc.DrawEllipse(Ink(0xb0fdff),null,new Point(-28,-12),3,5);
    }
}
