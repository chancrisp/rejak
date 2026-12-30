// dotnet run --project scripts/rejak/TrophyArt.csproj -- --jak3
// Reuse the collection's metal frames and shared objects for both sequels.
internal partial class Jak2TrophyArt
{
    static void WastelandMotif(string name)
    {
        switch (name)
        {
            case "arena":
                Mirror(() => {
                    Plate("M25,14 L63,61 55,72 25,48 19,33Z",Ice);
                    Plate("M25,16 L58,62 39,46Z",Mint,0);
                    Plate("M36,92 L82,42 91,51 45,102Z",Bronze);
                    Plate("M31,64 L67,93 58,101 25,73Z",Gold);
                });
                Disc(64,68,13,Red); Star(64,66,.55); break;
            case "rat":
                Disc(36,42,21,Bronze); Disc(35,42,13,Red,3);
                Disc(89,38,18,Bronze); Disc(88,39,11,Red,3);
                Plate("M26,56 Q65,10 100,57 L96,78 65,108 33,83Z",Honey);
                Plate("M36,78 L65,69 92,76 67,102Z",Cream,0);
                Mirror(() => Disc(50,61,6,Ink,0));
                Plate("M54,80 Q64,73 75,80 L65,91Z",Ink); break;
            case "leaper":
                Plate("M17,98 L42,84 27,78 45,68 29,62 48,52 31,26 62,38 77,20 79,42 104,56 110,78 92,85 66,74 53,105Z",Lime);
                Plate("M36,95 L61,58 77,74 62,74 52,105Z",Moss,0);
                Disc(75,53,9,Cream,3); Disc(78,54,4,Ink,0);
                Stroke("M93,75 L109,73 M100,62 L102,63"); break;
            case "glider":
                Disc(67,58,35,Red);
                Plate("M9,81 L64,21 119,81 81,68 64,83 45,68Z",Gold);
                Plate("M19,73 L64,25 46,63Z M106,73 L64,25 83,63Z",Bronze,1);
                Stroke("M64,29 L64,93 M47,70 L64,100 82,69",Ink,5);
                Disc(64,92,6,Aqua,2); break;
            case "oasis":
                Disc(78,51,27,Honey);
                Plate("M14,84 Q52,69 112,86 Q56,116 14,84Z",Aqua);
                Plate("M46,85 L60,42 66,42 61,85Z",Bronze);
                Plate("M64,44 Q33,13 17,52 L49,44 27,70 66,49 91,67 80,45 109,39 Q85,27 66,39 L66,19 52,32Z",Lime,3); break;
            case "rail":
                Plate("M39,21 L88,21 109,62 92,99 33,99 16,59Z",Ice);
                Disc(63,59,30,Ink); Disc(63,59,18,Ocean,2);
                Plate("M59,55 L67,55 103,110 20,110Z",Dark);
                Stroke("M37,108 L59,56 M89,108 L67,56 M44,94 L82,94 M52,81 L74,81 M55,70 L70,70",Honey,4); break;
            case "bomb":
                Stroke("M65,41 Q58,14 86,26",Cream,6); Star(88,25);
                Disc(61,69,36,Ice); Disc(64,73,28,Dark,2);
                Plate("M39,75 L56,63 75,68 85,61 82,83 52,89Z",Red,3);
                Stroke("M49,40 L72,38",Ink,8); break;
            case "tanks":
                Mirror(() => {
                    Plate("M26,35 L53,31 58,89 24,89Z",Violet);
                    Plate("M21,30 L55,27 55,41 22,44Z M20,85 L59,84 59,97 21,99Z",Ice);
                    Stroke("M36,52 L35,73",Cream,4);
                });
                Plate("M54,50 L75,41 67,63 82,62 52,91 59,69 44,70Z",Gold,3); break;
            case "thorn":
                Plate("M23,95 L51,89 24,63 45,64 34,24 58,44 78,14 84,48 108,39 94,72 76,84 101,91 61,107Z",Plum);
                Plate("M40,70 L54,59 68,61 87,55 74,76 55,80Z",Lime,3);
                Stroke("M58,63 L63,74",Ink,5); break;
            case "fort": case "gate":
                Plate("M23,90 L25,29 36,27 38,43 49,44 52,27 75,27 77,43 91,41 93,26 103,23 106,91 74,102 74,66 55,66 54,101Z",Bronze);
                Stroke("M29,53 L98,51 M33,62 L33,81 M95,63 L95,80",Gold,4);
                if (name == "fort") Motif("blast");
                else { Disc(64,48,15,Honey,3); Star(64,48,.75); }
                break;
            case "sun":
                for (int i = 0; i < 8; ++i)
                {
                    Rotate(45*i);
                    Plate("M55,33 L64,8 73,33Z",Gold,3);
                    dc.Pop();
                }
                Disc(64,64,31,Bronze); Disc(64,64,22,Honey,2); Star(64,62); break;
            case "rubble":
                Plate("M9,85 L16,56 42,52 49,81 33,100Z M42,81 L73,65 85,93 65,110Z M78,76 L92,39 112,54 106,91Z",Ice);
                Plate("M49,15 L69,12 83,52 47,69 29,40Z",Bronze);
                Stroke("M44,32 L65,26 M51,43 L69,37",Gold,4); break;
            case "shield":
                Plate("M17,38 L54,19 67,40 51,52 69,62 48,97 25,76Z M75,20 L112,39 99,79 64,108 83,59 66,52 83,41Z",Aqua);
                Stroke("M27,43 L48,32 M104,45 L92,70 84,78",Mint,4); break;
            case "core":
                Mirror(() => Plate("M50,12 L34,39 30,75 49,113 20,94 9,58 26,30Z",Violet));
                Disc(64,64,27,Red); Disc(64,64,18,Gold,3); Star(64,65); break;
            case "walker":
                Mirror(() => {
                    Plate("M54,39 L25,50 11,86 29,81 24,105 42,91 44,63 57,56Z",Ice);
                    Disc(34,55,9,Red,3);
                });
                Plate("M37,26 L63,14 91,26 82,71 64,82 45,72Z",Plum);
                Disc(64,46,16,Red); Star(64,45,.65);
                Stroke("M57,68 L71,68",Gold,4); break;
            default: Motif(name); break;
        }
    }
}
