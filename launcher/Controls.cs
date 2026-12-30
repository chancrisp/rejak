using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReJak.Launcher;

public enum Device { Keyboard, Mouse, Controller }

/// <summary>Something the player can do. Sticks have two directions, one of them the low end of the axis.</summary>
public sealed record GameAction(string Name, int Index, bool Stick = false, bool Low = false);

/// <summary>
/// The keys and buttons in input-settings.json, which the game reads, writes and can change from its own
/// pause menu. Codes are SDL's: https://wiki.libsdl.org/SDL3/SDL_Keycode and SDL_GamepadButton.
/// Everything this class doesn't edit stays in the file.
/// </summary>
public sealed class Controls
{
    // PadData in game/system/hid/input_bindings.h.
    private const int LeftX = 0, LeftY = 1, RightX = 2, RightY = 3;

    /// <summary>A trigger is an analog axis to SDL, so it's saved apart from the buttons.</summary>
    private sealed record Binding(int Code, bool Trigger, int Index, bool Stick, bool Low, JsonNode? Modifiers = null);

    private static readonly Binding[] KeyboardDefaults =
    [
        Stick('w', LeftY, true), Stick('s', LeftY), Stick('a', LeftX, true), Stick('d', LeftX),
        Stick('i', RightY, true), Stick('k', RightY), Stick('j', RightX, true), Stick('l', RightX),
        Button(' ', 14), Button('e', 13), Button('f', 15), Button('r', 12), Button('q', 10), Button('o', 11),
        Button('1', 8), Button('p', 9), Button('\r', 3), Button(Keys.Escape, 3), Button('\'', 0),
        Button(',', 1), Button('.', 2),
        Button(Keys.Up, 4), Button(Keys.Right, 5), Button(Keys.Down, 6), Button(Keys.Left, 7),
    ];

    private static readonly Binding[] MouseDefaults = [Button(1, 13), Button(3, 15)];
    private static readonly Binding[] SequelMouseDefaults =
        [Button(1, 11), Button(3, 13), Button(2, 15), Button(4, 9), Button(5, 8)];
    private readonly Binding[] mouseDefaults;

    private static readonly Binding[] ControllerDefaults =
    [
        Button(0, 14), Button(1, 13), Button(2, 15), Button(3, 12), Button(4, 0), Button(6, 3), Button(7, 1), Button(8, 2),
        Button(9, 10), Button(10, 11), Button(11, 4), Button(12, 6), Button(13, 7), Button(14, 5),
        new(4, true, 8, false, false), new(5, true, 9, false, false),
    ];

    private static Binding Button(int code, int index) => new(code, false, index, false, false);
    private static Binding Stick(int code, int index, bool low = false) => new(code, false, index, true, low);

    private readonly JsonObject _file;
    private readonly List<Binding>[] _bindings = new List<Binding>[3];
    private readonly bool[] _changed = new bool[3];

    /// <param name="modernCamera">The game reverses the horizontal camera for the Original setting.</param>
    public Controls(string? json, bool modernCamera, GameTitle title = GameTitle.Jak1, bool swapTriggers = false)
    {
        bool sequel = title != GameTitle.Jak1;
        bool jak3 = title == GameTitle.Jak3;
        mouseDefaults = sequel ? SequelMouseDefaults : MouseDefaults;
        try
        {
            _file = json is null ? new() { ["keyboard_enabled"] = true }
                : JsonNode.Parse(json, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip })!.AsObject();
            _bindings[(int)Device.Keyboard] = Read(_file["keyboard_binds"], KeyboardDefaults);
            _bindings[(int)Device.Mouse] = Read(_file["mouse_binds"], mouseDefaults);
            _bindings[(int)Device.Controller] = Read(CurrentPad(), ControllerDefaults);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or
                                       ArgumentException or NullReferenceException or IndexOutOfRangeException)
        {
            throw new FormatException("The saved controls are damaged.", e);
        }

        Actions =
        [
            new("Move forward", LeftY, true, true), new("Move back", LeftY, true),
            new("Move left", LeftX, true, true), new("Move right", LeftX, true),
            new("Jump / Confirm", 14), new(sequel ? "Spin" : "Spin / Confirm", 13), new(sequel ? "Punch" : "Punch / Back", 15),
            new("Crouch / Roll", 10), new(sequel ? "Fire weapon" : "Crouch 2", swapTriggers ? 9 : 11),
            new(sequel ? "Interact / Back" : "Look around / Back", 12),
            new("Camera up", RightY, true, true), new("Camera down", RightY, true),
            new("Camera left", RightX, true, modernCamera), new("Camera right", RightX, true, !modernCamera),
            new("Pause menu", 3), new(sequel ? "Select" : "Freeze game", 0),
            new(jak3 ? "Dark / Light Jak" : sequel ? "Dark Jak" : "Show items", 8), new(sequel ? "Jet-Board" : "Show items 2", swapTriggers ? 11 : 9),
            new(jak3 ? "Red gun / Up" : sequel ? "Scatter Gun / Up" : "Menu up", 4), new(jak3 ? "Yellow gun / Down" : sequel ? "Blaster / Down" : "Menu down", 6),
            new(jak3 ? "Blue gun / Left" : sequel ? "Vulcan Fury / Left" : "Menu left", 7), new(jak3 ? "Dark gun / Right" : sequel ? "Peace Maker / Right" : "Menu right", 5),
            new("L3", 1), new(sequel ? "Look / Debug menu" : "R3", 2),
        ];
    }

    public IReadOnlyList<GameAction> Actions { get; }

    public bool Changed => _changed.Contains(true);

    /// <summary>The mouse moves the camera and a controller's sticks stay as they are, so neither has directions to assign.</summary>
    public static bool CanAssign(GameAction action, Device device) => device == Device.Keyboard || !action.Stick;

    public static string? Jak3DrivingAction(GameAction action) => action switch
    {
        { Stick: true, Index: LeftY, Low: true } => "Gas",
        { Stick: true, Index: LeftY } => "Brake",
        { Stick: true, Index: LeftX } => "Steer",
        _ => null,
    };

    /// <summary>What's assigned, or null. Two or more are joined with a slash.</summary>
    public string? Describe(GameAction action, Device device, string family = "xbox")
    {
        var names = Of(action, device).OrderBy(binding => binding.Code == Keys.Escape).Select(binding => device switch
        {
            Device.Keyboard => Held(binding) + Keys.Name(binding.Code),
            Device.Mouse => Held(binding) + Keys.MouseName(binding.Code),
            _ => Keys.PadName(binding.Code, binding.Trigger, family),
        }).ToArray();
        return names.Length == 0 ? null : string.Join(" / ", names);
    }

    /// <summary>
    /// Assigns one input to an action. An action that already used it takes over this action's old input,
    /// as in the game's own menu, so nothing is left without a control.
    /// </summary>
    public void Assign(GameAction action, Device device, int code, bool trigger = false)
    {
        var all = _bindings[(int)device];
        var old = Of(action, device).ToArray();
        if (old is [{ Modifiers: var held } only] && only.Code == code && only.Trigger == trigger && !IsHeld(held)) return;
        var spare = old.FirstOrDefault(binding => binding.Code != code || binding.Trigger != trigger);
        all.RemoveAll(old.Contains);
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if (all[i].Code != code || all[i].Trigger != trigger) continue;
            var other = new GameAction("", all[i].Index, all[i].Stick, all[i].Low);
            bool hasAnother = Of(other, device).Count() > 1;
            if (spare is null || hasAnother) all.RemoveAt(i);
            else all[i] = all[i] with { Code = spare.Code, Trigger = spare.Trigger };
        }
        all.Add(new(code, trigger, action.Index, action.Stick, action.Low));
        _changed[(int)device] = true;
    }

    public void Clear(GameAction action, Device device)
    {
        if (_bindings[(int)device].RemoveAll(Of(action, device).ToArray().Contains) > 0) _changed[(int)device] = true;
    }

    public void Reset()
    {
        _bindings[(int)Device.Keyboard] = [.. KeyboardDefaults];
        _bindings[(int)Device.Mouse] = [.. mouseDefaults];
        _bindings[(int)Device.Controller] = [.. ControllerDefaults];
        Array.Fill(_changed, true);
    }

    /// <summary>The whole file. Only devices the player changed are rewritten.</summary>
    public string ToJson()
    {
        if (_changed[(int)Device.Keyboard])
            _file["keyboard_binds"] = Write(_file["keyboard_binds"], Device.Keyboard);
        if (_changed[(int)Device.Mouse])
            _file["mouse_binds"] = Write(_file["mouse_binds"], Device.Mouse);
        if (_changed[(int)Device.Controller])
        {
            // One layout for every controller, including ones the game hasn't seen yet.
            _file["controller_default_binds"] = Write(_file["controller_default_binds"], Device.Controller);
            if (_file["controller_binds"] is JsonObject pads)
                foreach (var id in pads.Select(pad => pad.Key).ToArray())
                    pads[id] = Write(pads[id], Device.Controller);
        }
        return _file.ToJsonString(new() { WriteIndented = true }) + "\n";
    }

    private IEnumerable<Binding> Of(GameAction action, Device device) => _bindings[(int)device].Where(binding =>
        binding.Index == action.Index && binding.Stick == action.Stick && (!action.Stick || binding.Low == action.Low));

    /// <summary>The game can keep a layout for each controller. Show the one it would use first.</summary>
    private JsonNode? CurrentPad()
    {
        var pads = _file["controller_binds"] as JsonObject;
        var last = (string?)_file["last_selected_controller_guid"];
        if (pads is { Count: > 0 })
        {
            if (!string.IsNullOrEmpty(last) && pads[last] is { } chosen) return chosen;
            var ports = _file["controller_port_mapping"] as JsonObject;
            return pads.OrderBy(pad => (int?)ports?[pad.Key] ?? int.MaxValue).First().Value;
        }
        return _file["controller_default_binds"];
    }

    private static List<Binding> Read(JsonNode? groups, Binding[] defaults)
    {
        if (groups is null) return [.. defaults];
        List<Binding> bindings = [];
        foreach (var (name, stick, trigger) in new[] { ("analog_axii", true, false), ("buttons", false, false), ("button_axii", false, true) })
            foreach (var entry in groups[name]?.AsArray() ?? [])
            {
                int code = unchecked((int)(uint)entry![0]!);
                foreach (var target in entry[1]!.AsArray())
                    bindings.Add(new(code, trigger, (int)target!["pad_data_index"]!, stick,
                        stick && ((bool?)target["minimum_in_range"] ?? false), target["modifiers"]?.DeepClone()));
            }
        return bindings;
    }

    private JsonObject Write(JsonNode? previous, Device device)
    {
        var bindings = _bindings[(int)device];
        // The controller's own sticks aren't on this page, so they stay as the game left them.
        var sticks = device == Device.Controller
            ? previous?["analog_axii"]?.DeepClone() ?? new JsonArray([.. Enumerable.Range(0, 4).Select(axis => Entry(axis, [Stick(axis, axis)]))])
            : Group(binding => binding.Stick);
        return new()
        {
            ["analog_axii"] = sticks,
            ["button_axii"] = Group(binding => binding is { Stick: false, Trigger: true }),
            ["buttons"] = Group(binding => binding is { Stick: false, Trigger: false }),
            ["device_type"] = device switch { Device.Controller => 0, Device.Keyboard => 1, _ => 2 },
        };

        JsonArray Group(Func<Binding, bool> part) =>
            new([.. bindings.Where(part).GroupBy(binding => binding.Code).Select(group => Entry(group.Key, group))]);
    }

    private static JsonNode Entry(int code, IEnumerable<Binding> targets) => new JsonArray(unchecked((uint)code),
        new JsonArray([.. targets.Select(target => new JsonObject
        {
            ["minimum_in_range"] = target.Low,
            ["modifiers"] = target.Modifiers?.DeepClone() ?? new JsonObject
                { ["need_alt"] = false, ["need_ctrl"] = false, ["need_meta"] = false, ["need_shift"] = false },
            ["pad_data_index"] = target.Index,
        })]));

    // The game's own menu can save a combination like Shift + E.
    private static readonly (string Key, string Name)[] Modifiers =
        [("need_ctrl", "Ctrl"), ("need_alt", "Alt"), ("need_shift", "Shift"), ("need_meta", "Win")];

    private static bool IsHeld(JsonNode? modifiers) => Modifiers.Any(modifier => (bool?)modifiers?[modifier.Key] == true);

    private static string Held(Binding binding) => string.Concat(Modifiers
        .Where(modifier => (bool?)binding.Modifiers?[modifier.Key] == true).Select(modifier => modifier.Name + " + "));
}

/// <summary>SDL's codes for keys and buttons, and names for them the menu font can draw.</summary>
public static class Keys
{
    private const int Scan = 1 << 30;
    public const int Escape = 27, Right = Scan | 79, Left = Scan | 80, Down = Scan | 81, Up = Scan | 82, Screenshot = Scan | 59;

    private static readonly Dictionary<int, string> Names = new()
    {
        [' '] = "Space", ['\r'] = "Enter", [Escape] = "Esc", ['\t'] = "Tab", [8] = "Backspace", [127] = "Delete",
        [','] = "Comma", ['.'] = "Period", ['\''] = "Quote", [';'] = "Semicolon", ['/'] = "Slash", ['\\'] = "Backslash",
        ['['] = "Left bracket", [']'] = "Right bracket", ['-'] = "Minus", ['='] = "Equals", ['`'] = "Backquote",
        [Right] = "Right", [Left] = "Left", [Down] = "Down", [Up] = "Up",
        [Scan | 57] = "Caps Lock", [Scan | 71] = "Scroll Lock", [Scan | 72] = "Pause", [Scan | 73] = "Insert",
        [Scan | 74] = "Home", [Scan | 75] = "Page Up", [Scan | 77] = "End", [Scan | 78] = "Page Down",
        [Scan | 84] = "Num /", [Scan | 85] = "Num *", [Scan | 86] = "Num -", [Scan | 87] = "Num +", [Scan | 88] = "Num Enter",
        [Scan | 98] = "Num 0", [Scan | 99] = "Num .",
        [Scan | 224] = "Left Ctrl", [Scan | 225] = "Left Shift", [Scan | 226] = "Left Alt",
        [Scan | 228] = "Right Ctrl", [Scan | 229] = "Right Shift", [Scan | 230] = "Right Alt",
    };

    /// <summary>A Windows virtual key as SDL's code, or null for keys the game can't use.</summary>
    /// <param name="character">What the key types on this keyboard layout.</param>
    public static int? FromVirtualKey(int key, Func<int, int> character) => key switch
    {
        >= '0' and <= '9' => key,
        >= 'A' and <= 'Z' => key + 32,
        0x20 or 0x0D or Escape or 0x09 or 0x08 => key,
        0x2E => 127,
        0x25 => Left, 0x26 => Up, 0x27 => Right, 0x28 => Down,
        0x21 => Scan | 75, 0x22 => Scan | 78, 0x23 => Scan | 77, 0x24 => Scan | 74, 0x2D => Scan | 73,
        0x14 => Scan | 57, 0x13 => Scan | 72, 0x91 => Scan | 71,
        0x60 => Scan | 98, >= 0x61 and <= 0x69 => Scan | (89 + key - 0x61),
        0x6A => Scan | 85, 0x6B => Scan | 87, 0x6D => Scan | 86, 0x6E => Scan | 99, 0x6F => Scan | 84,
        >= 0x70 and <= 0x7B => Scan | (58 + key - 0x70),
        >= 0x7C and <= 0x87 => Scan | (104 + key - 0x7C),
        0xA0 => Scan | 225, 0xA1 => Scan | 229, 0xA2 => Scan | 224, 0xA3 => Scan | 228, 0xA4 => Scan | 226, 0xA5 => Scan | 230,
        // Punctuation moves around between layouts. The high bit marks a dead key.
        >= 0xBA and <= 0xE2 when (character(key) & 0x7FFF_FFFF) is > 32 and var typed => char.ToLowerInvariant((char)typed),
        _ => null,
    };

    public static string Name(int code) =>
        Names.TryGetValue(code, out var name) ? name
        : (code & Scan) == 0 ? code > 32 ? char.ToUpperInvariant((char)code).ToString() : $"Key {code}"
        : (code & ~Scan) switch
        {
            >= 58 and <= 69 and var key => $"F{key - 57}",
            >= 89 and <= 97 and var key => $"Num {key - 88}",
            >= 104 and <= 115 and var key => $"F{key - 91}",
            var key => $"Key {key}",
        };

    public static string MouseName(int button) => button switch
    {
        1 => "Left click", 2 => "Middle click", 3 => "Right click", _ => $"Button {button}",
    };

    public static string PadName(int code, bool trigger, string family)
    {
        int column = family switch { "playstation" => 1, "nintendo" => 2, _ => 0 };
        if (trigger) return (code == 4 ? new[] { "LT", "L2", "ZL" } : ["RT", "R2", "ZR"])[column];
        string[]? names = code switch
        {
            // SDL counts by position, so the bottom button is A on Xbox and B on Nintendo.
            0 => ["A", "Cross", "B"], 1 => ["B", "Circle", "A"], 2 => ["X", "Square", "Y"], 3 => ["Y", "Triangle", "X"],
            4 => ["View", "Select", "Minus"], 5 => ["Xbox", "PS", "Home"], 6 => ["Menu", "Start", "Plus"],
            7 => ["LS click", "L3", "L stick"], 8 => ["RS click", "R3", "R stick"],
            9 => ["LB", "L1", "L"], 10 => ["RB", "R1", "R"],
            11 => ["D-pad up", "D-pad up", "D-pad up"], 12 => ["D-pad down", "D-pad down", "D-pad down"],
            13 => ["D-pad left", "D-pad left", "D-pad left"], 14 => ["D-pad right", "D-pad right", "D-pad right"],
            15 => ["Share", "Mute", "Capture"], 20 => ["Touchpad", "Touchpad", "Touchpad"],
            _ => null,
        };
        return names?[column] ?? $"Button {code}";
    }
}
