using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

// A local backdrop for the Jak 3 section, available even before disc import.
internal static class Wasteland
{
    public static BitmapSource Draw()
    {
        var scene = new DrawingVisual();
        using (var ink = scene.RenderOpen())
        {
            static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString("#" + hex);
            static SolidColorBrush Paint(string hex) => new(ColorOf(hex));
            static LinearGradientBrush Fade(params (double At, string Hex)[] stops)
            {
                var brush = new LinearGradientBrush { StartPoint = new(.5, 0), EndPoint = new(.5, 1) };
                foreach (var (at, hex) in stops) brush.GradientStops.Add(new(ColorOf(hex), at));
                return brush;
            }
            void Shape(string hex, string path) => ink.DrawGeometry(Paint(hex), null, Geometry.Parse(path));
            void Layer(Brush brush, string path) => ink.DrawGeometry(brush, null, Geometry.Parse(path));
            void Line(string hex, double width, string path) =>
                ink.DrawGeometry(null, new Pen(Paint(hex), width), Geometry.Parse(path));

            var bounds = new Rect(0, 0, 1200, 675);
            ink.DrawRectangle(Fade((0, "391B23"), (.18, "A1412C"), (.39, "E97E32"),
                (.57, "FFCC63"), (.7, "FFF0A3"), (1, "B54122")), null, bounds);
            var glow = new RadialGradientBrush(ColorOf("CCFFED91"), Colors.Transparent);
            ink.DrawEllipse(glow, null, new(868, 303), 328, 310);
            ink.DrawEllipse(Paint("FFFFCC"), null, new(868, 303), 82, 82);
            Shape("65FFD477", "M10,197 L202,173 355,180 539,200 306,194 173,204 Z M599,248 L783,232 824,239 938,235 1010,246 797,246 Z M417,165 L611,157 721,166 751,172 623,166 Z");
            Shape("ACFFB74F", "M773,309 L923,296 1086,300 953,308 Z M805,330 L991,312 1052,317 1005,335 Z M233,286 L314,277 458,281 518,289 392,288 Z");
            Shape("D97536", "M0,420 L91,267 204,281 316,387 361,371 386,337 398,332 403,315 420,315 437,373 453,377 481,410 607,418 702,379 750,373 788,363 792,345 817,341 830,359 844,359 860,386 961,329 1200,313 1200,675 0,675Z");
            Shape("FFB552", "M394,341 L403,316 416,315 424,354 414,353 423,378 395,370 411,332 Z M792,346 L818,342 823,359 814,367 812,353 802,363 Z");
            Shape("B34928", "M0,391 L163,386 246,332 286,328 308,359 374,383 388,396 457,398 564,435 688,435 766,405 862,394 932,353 1200,275 1200,675 0,675 Z");
            Shape("E78636", "M240,478 Q409,391 615,431 Q733,457 904,411 L1006,507 202,531 Z");
            Shape("FFBC56", "M433,433 Q544,407 659,438 L575,432 516,434 456,445 Z M709,458 Q831,403 935,412 L806,439 Z");

            // Wind towers, cloth pennants and cut stone above the city wall.
            void Tower(double x, double y, double scale)
            {
                ink.PushTransform(new TranslateTransform(x, y));
                ink.PushTransform(new ScaleTransform(scale, scale));
                Shape("57252A", "M-35,251 L-28,150 -22,65 -35,59 -38,36 -27,38 -24,17 -17,20 -10,41 10,41 19,15 27,12 25,36 39,32 36,56 22,65 28,157 35,251Z");
                Shape("9C3A24", "M6,63 L22,60 31,222 5,222Z M6,40 L39,32 36,53 7,62Z");
                Shape("EB8230", "M21,70 L24,69 31,153 29,158Z M20,16 L27,12 25,35 22,35Z M24,39 L39,32 37,42Z");
                Shape("301926", "M-22,72 L24,67 24,77 -22,82Z M-27,138 L26,131 29,147 -28,155Z M-5,89 L0,83 4,87 4,118 -5,119Z M10,88 L15,85 17,113 11,115 Z");
                Shape("F4983C", "M-16,87 L-11,86 -10,101 -16,102Z M-14,161 L-10,161 -9,173 -14,174 Z");
                Line("482027", 3, "M-2,42 L0,-45");
                Shape("9A2020", "M0,-42 Q-20,-50 -34,-38 T-81,-35 L-61,-27 -70,-19 Q-44,-9 -31,-18 T0,-19Z");
                Shape("EA551F", "M-1,-42 Q-20,-50 -34,-38 T-80,-35 Q-54,-24 -35,-33 T-1,-36Z");
                ink.Pop();
                ink.Pop();
            }
            Tower(334, 299, .53);
            Tower(892, 335, .47);
            Tower(219, 213, .84);
            Tower(994, 202, 1.04);
            Shape("54202A", "M0,369 L223,375 233,357 248,358 250,377 288,384 297,369 311,373 311,387 355,396 364,386 375,390 378,410 416,421 443,456 406,517 0,522 Z M822,494 L838,429 868,416 870,399 884,396 887,407 922,397 924,382 938,377 945,390 984,370 1200,323 1200,525 Z");
            Shape("903822", "M229,393 L382,419 410,436 407,445 251,420Z M839,436 L988,395 1016,408 850,454Z");
            Line("54202A", 3, "M0,186 Q101,325 219,246 Q270,370 334,319 M894,355 Q945,357 994,247 Q1104,295 1200,161");
            Shape("632129", "M247,291 L270,311 252,343Z M278,314 L291,319 287,343Z M923,346 L937,337 936,366Z M949,325 L969,301 968,341Z");
            // Sand runs down into the foreground ravine, leaving the control area in shadow.
            Layer(Fade((0, "A94422"), (.55, "6E2220"), (1, "381521")),
                  "M0,413 Q161,359 378,453 Q540,549 900,433 Q1000,374 1200,351 L1200,675 0,675Z");
            Shape("D45E22", "M289,424 Q472,519 658,477 Q464,542 360,479 Z M673,474 Q857,449 988,380 L893,447Z");
            Shape("391827", "M0,0 L72,0 59,63 88,73 76,141 112,149 119,195 98,210 129,253 150,341 180,360 194,419 281,464 328,505 0,572Z M1200,16 L1157,69 1122,88 1117,162 1097,192 1100,276 1064,310 1040,373 945,454 884,488 1200,600Z");
            Shape("773025", "M72,0 L59,63 88,73 76,141 112,149 119,195 98,210 129,253 150,341 180,360 194,419 148,384 118,295 75,262 70,203 94,170 39,159 51,88 19,81Z M1157,69 L1122,88 1117,162 1097,192 1100,276 1064,310 1040,373 1077,346 1119,298 1114,257 1131,245 1129,194 1154,160 Z");
            Shape("2B131E", "M0,372 L133,462 237,473 351,511 492,540 741,523 952,468 987,440 1046,431 1200,358 1200,675 0,675Z");
            ink.DrawRectangle(Fade((0, "840D080E"), (.22, "000D080E"), (.57, "000D080E"),
                (.8, "680D080E"), (1, "E80D080E")), null, bounds);
            Line("7D3928", 2, "M755,219 Q761,216 766,221 Q769,216 778,213 M734,209 Q738,207 740,211 Q743,207 748,207 M716,229 Q719,228 722,231 Q724,227 730,227");
        }
        var sceneImage = new RenderTargetBitmap(1200, 675, 96, 96, PixelFormats.Pbgra32);
        sceneImage.Render(scene);
        sceneImage.Freeze();
        return sceneImage;
    }
}
