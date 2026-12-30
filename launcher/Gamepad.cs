using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ReJak.Launcher;

internal sealed class Gamepad
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    // XINPUT_GAMEPAD button bits. The left stick is folded into the D-pad's.
    private const int Up = 1, Down = 2, Left = 4, Right = 8, Start = 0x10, Back = 0x20,
        LeftShoulder = 0x100, RightShoulder = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
    private const int StickPush = 17500;

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint index, out State state);

    private readonly DispatcherTimer timer = new();
    private readonly int?[] previous = new int?[4];
    private long repeatAt;

    public Gamepad(Window window, Action<Key> press, Func<bool> repeatVertical)
    {
        timer.Interval = TimeSpan.FromMilliseconds(50);
        timer.Tick += (_, _) => Poll();
        window.Activated += (_, _) => Resume();
        window.Deactivated += (_, _) => timer.Stop();
        window.IsVisibleChanged += (_, _) =>
        {
            if (window.IsVisible) Resume();
            else timer.Stop();
        };
        window.Closed += (_, _) => timer.Stop();

        // Hide/Show need not fire Activated. Sample immediately so a held confirm
        // stays down and a new press before the next timer tick still counts.
        void Resume()
        {
            if (!window.IsActive || !window.IsVisible) return;
            Array.Clear(previous);
            repeatAt = 0;
            Poll();
            timer.Start();
        }

        void Poll()
        {
            if (!window.IsActive || !window.IsVisible) return;
            bool connected = false;
            int edge = 0;
            int repeatable = repeatVertical() ? Up | Down | Left | Right : Left | Right;
            int repeating = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out var pad) != 0)
                {
                    previous[i] = null;
                    continue;
                }
                connected = true;
                int held = pad.Buttons;
                if (pad.LeftX < -StickPush) held |= Left;
                if (pad.LeftX > StickPush) held |= Right;
                if (pad.LeftY < -StickPush) held |= Down;
                if (pad.LeftY > StickPush) held |= Up;
                edge |= held & ~(previous[i] ?? held);
                previous[i] = held;
                repeating |= held & repeatable;
            }
            timer.Interval = TimeSpan.FromMilliseconds(connected ? 25 : 750);
            long now = Environment.TickCount64;
            if ((edge & repeatable) != 0) repeatAt = now + 500;
            else if (repeating == 0) repeatAt = 0;
            else if (repeatAt != 0 && now >= repeatAt)
            {
                edge |= repeating;
                repeatAt = now + 140;
            }
            if ((edge & B) != 0) press(Key.Escape);
            else if ((edge & (A | Start)) != 0) press(Key.Enter);
            else if ((edge & X) != 0) press(Key.F1);
            else if ((edge & Y) != 0) press(Key.F2);
            else if ((edge & Back) != 0) press(Key.F3);
            else if ((edge & LeftShoulder) != 0) press(Key.BrowserBack);
            else if ((edge & RightShoulder) != 0) press(Key.BrowserForward);
            else if ((edge & Left) != 0) press(Key.Left);
            else if ((edge & Right) != 0) press(Key.Right);
            else if ((edge & Up) != 0) press(Key.Up);
            else if ((edge & Down) != 0) press(Key.Down);
        }
    }
}
