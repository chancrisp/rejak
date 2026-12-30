// Run from the checkout root with dotnet run --project scripts/rejak/TrophyArt.csproj
// The emblems are drawn from paths at 128 units, then rasterized for WPF and OpenGL.
using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal partial class Jak2TrophyArt
{
    const string Ink = "211726", Dark = "443044", Shadow = "7A3C2B", Bronze = "D77630";
    const string Honey = "FFBD3B", Gold = "FFDE74", Cream = "FFF6CA", Red = "F34730";
    const string Ocean = "196480", Aqua = "36DDE3", Mint = "CEFFFF", Ice = "81A5BC";
    const string Plum = "7A36AC", Violet = "DD9FFF", Lime = "AEED43", Moss = "548237";

    static DrawingContext dc = null!;
    static Color ColorOf(string value) => (Color)ColorConverter.ConvertFromString("#" + value);
    static SolidColorBrush ColorBrush(string value) => new(ColorOf(value));
    static Pen? Outline(double width, string color = Ink) => width == 0 ? null :
        new Pen(ColorBrush(color), width) { LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    static void Plate(string path, string color, double width = 4) =>
        dc.DrawGeometry(ColorBrush(color), Outline(width), Geometry.Parse(path));
    static void Stroke(string path, string color = Ink, double width = 4) =>
        dc.DrawGeometry(null, Outline(width, color), Geometry.Parse(path));
    static void Disc(int x, int y, int r, string fill, double width = 4) =>
        dc.DrawEllipse(ColorBrush(fill), Outline(width), new Point(x,y), r,r);
    static void Rotate(double angle, int x = 64, int y = 64) =>
        dc.PushTransform(new RotateTransform(angle, x,y));
    static void Mirror(Action draw)
    {
        draw();
        dc.PushTransform(new ScaleTransform(-1, 1, 64,64));
        draw();
        dc.Pop();
    }
    static void Frame(string tier)
    {
        var (rim, shade, light, field) = tier switch
        {
            "Silver" => ("C6E4E7", "536383", "FFFFFF", "29455B"),
            "Gold" => ("FFC243", "A24019", "FFFFAD", "733126"),
            "Platinum" => ("CEEFFF", "7661CC", "FFFFFF", "402764"),
            _ => ("E68C48", "824130", "FFDF86", "5F3434")
        };
        Disc(64,65,57,shade,5);
        Disc(64,62,55,rim,3);
        Plate("M11,53 A54,54 0 0 1 101,23 L95,31 Q42,1 11,53Z",light,0);
        Disc(64,63,47,Ink,3);
        var brush = new LinearGradientBrush(ColorOf(field), ColorOf(Ink), 75);
        dc.DrawEllipse(brush, null, new Point(64,64),44,44);
        for (int i = 0; i < 8; i++)
        {
            Rotate(22.5 + i*45);
            Plate("M57,6 L58,17 70,17 71,6 68,3 60,3 Z",shade,3);
            Plate("M58,5 L69,5 68,10 59,10Z",light,0);
            dc.Pop();
        }
    }
    static void Star(int x, int y, double size = 1)
    {
        dc.PushTransform(new TranslateTransform(x,y));
        dc.PushTransform(new ScaleTransform(size,size));
        Plate("M0,-17 L4,-5 15,0 4,4 0,17 -4,5 -15,0 -4,-4 Z", Cream, 2.5);
        dc.Pop(); dc.Pop();
    }
    static void Marks(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Rotate((i-(count-1)*.5)*23);
            Plate("M52,100 L64,105 76,100 75,110 64,117 53,110 Z", Honey);
            Stroke("M56,104 L64,108 72,104",Cream,2);
            dc.Pop();
        }
    }
    static void Race(int number)
    {
        Mirror(() => {
            Plate("M54,48 L9,39 17,56 32,62 20,61 30,75 54,81 Z",Cream);
            Plate("M15,48 L48,59 48,69 19,55 Z",Honey,0);
        });
        Disc(64,65,34,Ice,5);
        Disc(64,65,27,Ocean);
        Disc(64,65,20,Ink,0);
        Plate(number switch {
            1 => "M48,51 L65,42 74,42 74,79 81,79 81,89 47,89 47,79 59,79 59,58 48,62Z",
            2 => "M47,58 Q47,41 65,41 Q84,41 82,58 Q81,67 62,78 L82,78 82,89 46,89 46,79 Q51,70 66,60 Q73,53 65,53 Q59,52 59,58 Z",
            _ => "M48,46 Q85,33 82,57 L76,64 Q88,73 79,84 Q69,95 46,86 L49,75 Q69,82 69,72 L56,70 56,60 Q72,60 68,54 Q65,51 50,56 Z"
        },Gold,3);
        Star(88,32,.75);
    }
    static void Gem(int count)
    {
        Plate("M25,50 L39,31 63,23 89,30 104,51 97,74 84,82 81,96 46,96 43,82 30,74 Z",Honey,5);
        Plate("M26,49 L42,33 63,25 83,29 55,61 36,71 Z",Gold,0);
        Plate("M94,43 L102,54 94,73 82,80 78,94 53,94 71,83Z",Bronze,0);
        Mirror(() => Plate("M35,54 Q44,53 58,64 Q53,78 43,72 Q37,69 35,54Z",Ink,2));
        Plate("M58,80 L64,71 70,80 Z",Shadow,2);
        Stroke("M58,96 L58,88 M70,96 L70,88");
        Star(45,34,.83);
        Marks(count);
    }
    static void Orb(int count)
    {
        Rotate(16);
        Plate("M64,16 C91,16 106,69 89,92 C76,110 42,106 35,82 C27,55 44,15 64,16Z",Bronze,5);
        Plate("M76,21 Q110,49 89,91 Q75,110 45,95 Q92,83 76,21Z",Shadow,0);
        Plate("M44,46 Q52,14 74,21 L70,32 Q56,33 44,46Z",Gold,0);
        Stroke("M37,52 Q65,57 92,45 M37,73 Q60,82 92,68",Shadow,7);
        Stroke("M38,49 Q65,54 90,43 M37,70 Q60,79 92,65",Honey,3);
        Plate("M49,61 L62,45 78,61 63,82 Z",Gold);
        Plate("M58,61 L63,55 69,61 63,69 Z",Shadow,2);
        Star(45,38,.73);
        dc.Pop();
        Marks(count);
    }

    static void Motif(string name)
    {
        switch (name)
        {
            case "guard":
                Plate("M64,17 Q80,30 104,28 L99,70 Q95,92 64,111 Q32,92 29,70 L24,28 Q47,30 64,17Z",Honey,5);
                Plate("M64,28 L93,38 89,69 Q83,85 64,98 Q41,81 39,67 L35,38Z",Red);
                Plate("M64,31 L64,95 Q86,78 87,63 L90,40 Z","982636",0);
                Plate("M37,44 L58,53 64,39 70,53 91,44 77,63 65,83 51,63Z",Cream);
                break;
            case "banner":
                Rotate(-12);
                Stroke("M35,108 L35,19",Ink,13);
                Stroke("M35,108 L35,19",Honey,6);
                Disc(35,20,7,Gold);
                Plate("M39,29 C64,14 78,54 112,32 L99,58 109,80 Q92,91 73,79 Q52,65 39,78Z",Red,5);
                Plate("M83,48 L101,44 95,58 102,78 84,78Z","A52A34",0);
                Plate("M45,51 L59,50 64,38 70,51 84,56 70,60 65,71 59,59 Z",Gold,3);
                dc.Pop();
                break;
            case "blast":
                Plate("M15,38 L44,46 50,15 67,42 110,14 91,55 121,63 88,76 102,108 68,89 39,111 42,80 8,80 30,60Z",Red);
                Plate("M30,50 L53,53 55,32 69,55 96,36 78,66 96,70 69,77 52,96 53,72 27,73 46,61Z",Gold,2);
                Star(65,63,1.33);
                break;
            case "scope":
                Disc(64,64,41,Ice,5);
                Disc(64,64,34,Ocean);
                Plate("M35,53 Q48,28 72,34 L40,81 Q32,69 35,53Z",Aqua,0);
                Stroke("M18,64 L48,64 M80,64 L110,64 M64,17 L64,48 M64,80 L64,111",Ink,10);
                Stroke("M18,64 L48,64 M80,64 L110,64 M64,17 L64,48 M64,80 L64,111",Cream,4);
                Disc(64,64,10,Red,3);
                break;
            case "turret":
                Plate("M46,57 L84,57 92,93 104,95 104,104 22,104 23,95 34,91Z",Ice);
                Stroke("M33,91 L92,91 M47,82 L73,82");
                Rotate(-22);
                Plate("M59,41 L109,41 109,64 60,64Z",Cream);
                Plate("M91,34 L112,34 112,71 91,71Z",Red);
                Plate("M26,39 L56,32 75,45 76,66 61,78 31,76 18,57Z",Red,5);
                Disc(48,56,14,Ink);
                Disc(48,56,8,Honey,0);
                dc.Pop();
                break;
            case "bolt":
                Disc(61,66,38,Ocean,5);
                Disc(61,66,31,Aqua,3);
                Plate("M66,12 L101,15 74,50 101,46 42,117 56,73 27,79 Z",Honey,6);
                Plate("M68,16 L87,18 57,60 88,54 56,90 66,65 39,70Z",Cream,0);
                break;
            case "egg":
                Plate("M25,70 Q29,40 58,17 Q71,11 87,34 L97,55 87,47 70,57 62,40 54,59Z",Lime,5);
                Plate("M22,61 L47,76 58,56 74,71 89,56 104,66 Q101,112 64,110 Q26,109 22,61Z",Lime,5);
                Plate("M27,76 Q67,108 101,70 Q96,108 63,108 Q34,107 27,76Z",Moss,0);
                Disc(52,37,6,Cream,0); Disc(65,28,3,Cream,0);
                break;
            case "coins":
                for (int i = 0; i < 3; i++)
                {
                    dc.PushTransform(new TranslateTransform(0,-i*15));
                    Plate("M21,80 Q51,68 82,80 L82,96 Q55,110 21,96Z",Bronze);
                    Plate("M21,81 Q42,66 82,81 Q55,98 21,81Z",Gold);
                    Stroke("M36,91 L36,98 M45,92 L45,99",Honey,3);
                    dc.Pop();
                }
                Disc(80,47,30,Honey,5); Disc(80,47,22,Bronze,2);
                Plate("M80,27 L93,46 80,65 66,46 Z",Cream,3);
                Star(93,22,.65);
                break;
            case "radar":
                Disc(64,64,44,Ice); Disc(64,64,36,Moss);
                Disc(64,64,25,"386045",2);
                Stroke("M30,64 L98,64 M64,30 L64,98",Ink,2);
                Plate("M64,64 L64,29 Q88,29 97,56Z",Lime,1);
                Stroke("M64,64 L92,43",Cream);
                Disc(49,50,6,Cream,2); Disc(81,76,7,Red,2);
                break;
            case "relic":
                for (int i = 0; i < 3; i++)
                {
                    Rotate(i*120);
                    Plate("M28,37 Q63,-2 100,37 L82,55 64,45 46,55Z",Honey);
                    Plate("M48,33 L64,21 80,33 64,41 Z",Aqua,3);
                    dc.Pop();
                }
                Disc(64,64,14,Bronze); Disc(64,64,7,Cream,1);
                break;
            case "switch":
                Plate("M32,33 L87,33 97,46 97,102 29,102 25,42Z",Ice,5);
                Plate("M40,47 L82,47 82,92 40,92 Z",Dark);
                Disc(61,75,16,Gold);
                Stroke("M61,75 L83,34",Ink,15);
                Stroke("M61,75 L83,34",Cream,7);
                Disc(86,30,16,Lime,5);
                Disc(81,25,5,Cream,0);
                break;
            case "lift":
                Stroke("M13,44 L108,12",Ink,11); Stroke("M13,44 L108,12",Gold,4);
                Disc(61,28,10,Ice,3);
                Stroke("M61,35 L61,55",Ice,8);
                Plate("M25,57 L38,47 88,47 102,57 98,95 86,104 39,104 28,94Z",Red,5);
                Plate("M34,57 L93,57 90,79 36,79Z",Aqua);
                Stroke("M64,56 L64,79");
                Disc(42,91,5,Gold,2); Disc(85,91,5,Gold,2);
                break;
            case "mask":
                Plate("M20,43 L42,21 81,18 103,37 98,70 80,102 44,102 27,69Z",Ice,5);
                Plate("M64,24 L84,24 101,38 96,69 79,98 63,98Z",Ocean,0);
                Plate("M17,39 L61,52 110,33 94,64 64,77 32,64Z",Red,5);
                Stroke("M37,52 L55,59 M72,59 L92,48",Gold,4);
                Plate("M44,103 L50,80 73,78 84,104Z",Dark);
                Stroke("M82,18 L64,37 78,44 62,67 M55,88 L55,98 M68,88 L69,98");
                break;
            case "board":
                Stroke("M12,76 L46,43 M31,101 L48,84 M64,102 L95,74",Aqua,5);
                Rotate(39);
                Plate("M65,6 L88,27 78,86 88,101 65,118 41,102 50,84 41,29Z",Honey,5);
                Plate("M65,20 L78,33 71,67 58,67 51,33Z",Ocean);
                Plate("M65,29 L72,39 65,58 58,39Z",Mint,1);
                Disc(65,91,13,Ink);
                Disc(65,91,8,Aqua,0);
                dc.Pop();
                break;
            case "crane":
                Plate("M30,97 L38,34 52,25 61,99 76,106 22,106Z",Honey);
                Stroke("M36,85 L55,66 39,47 M32,95 L62,95");
                Plate("M18,28 L101,28 111,43 15,43Z",Gold);
                Stroke("M90,44 L90,66",Ice,6);
                Stroke("M91,65 Q113,78 95,91 Q78,101 75,79",Ink,16);
                Stroke("M91,65 Q113,78 95,91 Q78,101 75,79",Cream,7);
                break;
            case "race1": case "race2": case "race3": Race(name[4]-'0'); break;
            case "timer":
                Plate("M49,14 L78,14 78,28 70,28 70,46 56,46 56,28 49,28Z",Ice);
                Stroke("M88,48 L100,32",Red,12);
                Disc(61,70,40,Honey,5);
                Disc(61,70,31,Dark);
                Plate("M61,69 L61,40 Q82,39 91,61 Z",Red,0);
                Stroke("M61,45 L61,52 M37,70 L43,70 M61,88 L61,95 M80,70 L86,70",Cream,3);
                Stroke("M61,70 L79,50",Cream,6);
                Disc(61,70,6,Gold,2);
                break;
            case "ship":
                Plate("M15,30 L56,51 64,30 75,50 114,25 101,82 64,101 26,82Z",Ice,5);
                Mirror(() => {
                    Plate("M21,44 L47,55 44,82 29,77Z",Red);
                    Disc(35,67,9,Ink,2); Disc(35,67,5,Honey,1);
                });
                Plate("M45,47 L64,26 83,47 76,90 64,106 51,90Z",Ocean);
                Plate("M52,53 L64,40 76,53 72,63 55,63 Z",Mint);
                break;
            case "seal":
                Rotate(20);
                Plate("M24,98 Q2,38 63,18 Q94,16 112,46 L89,45 85,67 60,63 57,84 39,78Z",Honey,5);
                Stroke("M29,75 Q23,32 67,28 Q81,27 90,36",Bronze,7);
                Plate("M72,78 L96,81 98,59 110,64 Q107,107 59,111Z",Gold);
                Disc(54,46,10,Aqua,3);
                dc.Pop();
                Star(74,71,.77);
                break;
            case "cruiser":
                Rotate(-15);
                Plate("M13,65 L39,44 48,23 62,44 84,43 116,60 88,81 49,80 39,94 15,93 28,73Z",Red);
                Plate("M53,44 L81,36 105,55 61,60Z",Aqua,5);
                Stroke("M50,68 L97,68",Ink,7);
                Disc(34,66,17,Ice); Disc(34,66,10,Ink,1); Disc(34,66,6,Honey,0);
                dc.Pop(); Star(94,83);
                break;
            case "door":
                Plate("M23,101 L23,46 45,22 82,22 105,46 105,101Z",Bronze,5);
                Plate("M37,100 L37,51 52,36 77,36 91,51 91,100Z",Dark);
                Stroke("M64,36 L64,99 M27,56 L36,56 M92,56 L102,56 M27,78 L36,78 M92,78 L102,78");
                Plate("M43,62 L64,43 85,62 64,84 Z",Gold);
                Plate("M55,62 L64,53 73,62 64,72Z",Aqua,2);
                break;
            case "torches":
                Mirror(() => {
                    Stroke("M30,104 L83,54",Ink,18);
                    Stroke("M30,104 L83,54",Bronze,9);
                    Plate("M63,45 Q65,31 92,14 L91,32 110,23 Q109,65 86,68Z",Red);
                    Plate("M72,49 L86,33 85,50 100,42 92,61 Z",Gold,0);
                    Plate("M60,42 L91,72 74,79 55,59Z",Ice);
                });
                break;
            case "crown":
                Plate("M13,30 L46,57 64,21 81,57 115,30 98,95 30,95Z",Honey,5);
                Plate("M24,47 L47,65 64,32 64,88 35,88Z",Gold,0);
                Plate("M27,81 L101,81 99,99 29,99Z",Bronze);
                Disc(64,87,13,Aqua,4); Disc(38,90,5,Cream,2); Disc(90,90,5,Cream,2);
                Star(63,23,.8);
                break;
            case "cuffs":
                Rotate(-32);
                Stroke("M50,64 L77,64",Ice,15);
                foreach (int x in new[] {31,97})
                {
                    Disc(x,64,24,Ice,5); Disc(x,64,14,Ink,3);
                }
                Plate("M50,24 L65,25 53,60 75,54 58,100 59,71 42,74Z",Gold,3);
                dc.Pop();
                break;
            case "bot":
                Mirror(() => {
                    Stroke("M44,56 L20,47 14,74 M43,67 L26,78 26,98 M54,73 L43,93 49,109",Ink,15);
                    Stroke("M44,56 L20,47 14,74 M43,67 L26,78 26,98 M54,73 L43,93 49,109",Ice,7);
                });
                Disc(64,55,32,Red,5);
                Plate("M36,44 Q55,12 87,39 L73,44 51,43Z",Honey,0);
                Disc(64,60,20,Dark);
                Disc(64,60,11,Aqua,1);
                Disc(60,56,4,Mint,0);
                break;
            case "pipe":
                Plate("M16,81 L58,81 58,53 Q58,22 88,22 L110,22 110,50 87,50 87,81 Q87,109 58,109 L16,109Z",Ice,5);
                Stroke("M21,99 L61,99 Q78,98 78,78 L78,54 Q78,41 90,41 L106,41",Ocean,6);
                Plate("M26,73 L39,73 39,115 26,115 Z M93,14 L104,14 104,57 93,57 Z",Honey);
                Plate("M35,20 Q15,45 20,54 Q33,69 47,55 Q55,45 35,20Z",Lime);
                Disc(30,45,5,Cream,0);
                break;
            case "tower":
                Rotate(16);
                Plate("M27,106 L50,38 76,38 100,106 80,106 64,64 47,106Z",Ice,5);
                Plate("M28,27 L102,27 90,48 39,48 Z",Honey);
                Stroke("M36,83 L77,63 M82,85 L52,66 M65,28 L65,11");
                Plate("M29,63 L76,51 56,68 95,64 45,85 60,68Z",Red,3);
                dc.Pop(); Star(35,62,.8);
                break;
            case "heart":
                Plate("M64,105 L20,60 Q9,25 39,21 Q56,20 64,35 Q82,11 102,31 Q117,46 102,65Z",Honey,6);
                Plate("M64,90 L31,53 44,33 64,49 84,33 98,54Z",Red,4);
                Plate("M63,84 L63,51 84,38 95,53Z","9B2338",0);
                Star(42,42,.79);
                break;
            case "ammo":
                Rotate(22);
                for (int i = 0; i < 3; i++)
                {
                    dc.PushTransform(new TranslateTransform(i*25-25, i==1 ? -7 : 4));
                    Plate("M53,89 L53,43 Q55,28 64,20 Q75,33 75,43 L75,89Z",Red);
                    Plate("M52,51 L76,51 76,93 80,93 80,101 48,101 48,93 52,93 Z",Honey);
                    Stroke("M58,55 L58,83",Cream,4);
                    Stroke("M53,90 L75,90");
                    dc.Pop();
                }
                dc.Pop();
                break;
            case "diver":
                Plate("M18,50 L35,50 36,81 18,81Z M91,50 L110,50 110,81 91,81Z",Ice);
                Disc(64,62,41,Bronze,5);
                Disc(64,62,31,Gold);
                Disc(64,62,24,Ocean);
                Stroke("M45,62 L62,45 M50,74 L74,50",Aqua,6);
                Plate("M38,95 L90,95 97,109 31,109Z",Ice);
                Disc(93,25,8,Aqua,3); Disc(105,12,5,Mint,2);
                break;
            case "nest":
                Mirror(() => {
                    Plate("M63,108 Q21,106 11,42 L37,62 35,17 58,53Z",Plum);
                    Plate("M33,80 L47,86 43,44 62,79 62,101Z",Violet,0);
                });
                Plate("M64,18 L83,63 64,100 45,63Z",Moss,5);
                Plate("M64,29 L64,88 51,63Z",Lime,0);
                Disc(64,61,11,Ink); Disc(64,61,6,Cream,0);
                break;
            case "fang":
                Mirror(() => {
                    Plate("M18,19 L49,35 64,77 43,110 39,68Z",Cream,5);
                    Plate("M30,42 L47,61 44,95 55,75 45,46Z",Honey,0);
                });
                Plate("M19,49 L52,37 64,20 77,37 107,49 84,69 65,62 44,69 Z",Plum);
                Mirror(() => Plate("M30,51 L59,46 53,57 42,58Z",Lime,2));
                break;
            case "gem1": case "gem2": case "gem3": Gem(name[3]-'0'); break;
            case "orb1": case "orb2": case "orb3": Orb(name[3]-'0'); break;
            case "hero":
                Mirror(() => {
                    Plate("M59,98 L14,58 35,62 8,30 48,47 40,17 64,40Z",Violet,5);
                    Plate("M22,42 L50,55 42,59Z M29,67 L55,72 54,87 Z",Cream,0);
                });
                Plate("M64,9 L85,59 64,115 42,59 Z",Aqua,5);
                Plate("M64,25 L64,98 48,59Z",Mint,0);
                Star(64,57,1.4);
                break;
            default: throw new InvalidDataException(name);
        }
    }
    [STAThread]
    public static void Main(string[] args)
    {
        var game = args switch
        {
            [] => "jak2", ["--jak3"] => "jak3",
            _ => throw new ArgumentException("Use --jak3 for the Jak 3 catalog."),
        };
        var folder = Directory.CreateDirectory($"game/assets/{game}/trophies");
        var catalog = File.ReadAllText($"game/external/{game}_trophies.inc");
        var entries = Regex.Matches(catalog, game.ToUpperInvariant() + @"_TROPHY\(\d+, (\w+), ""(\w+)\.png""");
        foreach (Match entry in entries)
        {
            var name = entry.Groups[2].Value;
            var visual = new DrawingVisual();
            using (dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(2,2));
                Frame(entry.Groups[1].Value);
                if (game == "jak3") WastelandMotif(name);
                else Motif(name);
                dc.Pop();
            }
            var icon = new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
            icon.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(icon));
            using var output = File.Create(Path.Combine(folder.FullName, name + ".png"));
            png.Save(output);
        }
        Console.WriteLine($"Rendered {entries.Count} emblems in {folder.FullName}.");
    }
}
