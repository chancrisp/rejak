using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace ReJak.Launcher;

/// <summary>
/// Runs the game program in a mode that only reports controller presses. Windows alone would miss
/// PlayStation and Switch controllers, and the game already knows how to read them.
/// </summary>
internal sealed class ControllerListener : IDisposable
{
    private readonly Process process;
    private readonly Dictionary<int, string> pads = []; // SDL's id for each controller, and its family

    /// <summary>Raised on a background thread. The code is SDL's, and triggers count as an axis.</summary>
    public event Action<int, bool>? Pressed;
    public event Action? Connections;

    public int ProcessId { get; }
    public bool Connected => pads.Count > 0;

    /// <summary>The controller used last: xbox, playstation, nintendo or other.</summary>
    public string Family { get; private set; } = "xbox";

    private ControllerListener(Process process) => (this.process, ProcessId) = (process, process.Id);

    /// <summary>Returns null if the game program can't run. The rest of the page works without it.</summary>
    public static ControllerListener? Start(Installation installation, GameTitle title = GameTitle.Jak1)
    {
        var program = installation.GameProgram(title);
        if (!File.Exists(program)) return null;
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = installation.Project, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
        };
        foreach (var argument in new[] { "--proj-path", installation.Project, "--listen-controllers" })
            start.ArgumentList.Add(argument);
        try { return Process.Start(start) is { } process ? new(process) : null; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine(e);
            return null;
        }
    }

    /// <summary>Call after adding the event handlers.</summary>
    public void Listen()
    {
        process.OutputDataReceived += (_, e) => Hear(e.Data);
        process.BeginOutputReadLine();
    }

    private void Hear(string? line)
    {
        if (line?.Split(' ') is not [var word, var number, .. var rest] || !int.TryParse(number, out int id)) return;
        switch (word)
        {
            case "pad" when rest.Length > 0:
                lock (pads) pads[id] = Family = rest[0];
                Connections?.Invoke();
                break;
            case "gone":
                lock (pads) pads.Remove(id);
                Connections?.Invoke();
                break;
            case "button" or "trigger" when rest.Length > 0 && int.TryParse(rest[0], out int code):
                lock (pads) Family = pads.GetValueOrDefault(id, Family);
                Pressed?.Invoke(code, word == "trigger");
                break;
        }
    }

    public void Dispose()
    {
        Pressed = null;
        Connections = null;
        try
        {
            process.Kill();
            process.WaitForExit(1000);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        process.Dispose();
    }
}
