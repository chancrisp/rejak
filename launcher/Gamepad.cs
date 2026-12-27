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
            int repeatable = repeatVertical() ? 15 : 12;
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
                if (pad.LeftX < -17500) held |= 4;
                if (pad.LeftX > 17500) held |= 8;
                if (pad.LeftY < -17500) held |= 2;
                if (pad.LeftY > 17500) held |= 1;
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
            if ((edge & 0x2000) != 0) press(Key.Escape);
            else if ((edge & 0x1010) != 0) press(Key.Enter);
            else if ((edge & 0x4000) != 0) press(Key.F1);
            else if ((edge & 0x8000) != 0) press(Key.F2);
            else if ((edge & 0x20) != 0) press(Key.F3);
            else if ((edge & 4) != 0) press(Key.Left);
            else if ((edge & 8) != 0) press(Key.Right);
            else if ((edge & 1) != 0) press(Key.Up);
            else if ((edge & 2) != 0) press(Key.Down);
        }
    }
}
