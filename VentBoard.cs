using System.Collections.Concurrent;
using Keen.VRage.Library.Mathematics;

namespace SE2AirVent;

public enum VentMode { Pressurize, Depressurize }

public enum Lamp { Red, Yellow, Blue, Green, Dark }

/// <summary>What one vent is doing, as the server last saw it. Leaks: lines from the fan to each leak, in the block's own
/// space (metres), so that whoever draws them can use the block as it is on his side. Escaping: how much air (0..1) a room that leaks still has to lose.</summary>
public sealed record VentStatus(Vector3D Position, Lamp Lamp, bool Blink, int Flow, VentMode Mode, bool ShowLeaks, string Title, string Detail, Vector3[][] Leaks, float Escaping);

/// <summary>Where the server, the picture and the terminal leave things for each other. Each side replaces whole values; nobody changes one in place.</summary>
public static class VentBoard
{
    /// <summary>Every vent in the world. Written by the server.</summary>
    public static volatile VentStatus[] All = [];
    /// <summary>The vents selected in the terminal, by the game's ids. Written by the terminal.</summary>
    public static volatile IReadOnlyList<object> Selected = [];
    /// <summary>Those the server found. Written by the server.</summary>
    public static volatile Dictionary<object, VentStatus> Found = new();
    /// <summary>What the player asked for in the terminal: (the vent's id, "pressurize" | "depressurize" | "leaks on" | "leaks off").</summary>
    public static readonly ConcurrentQueue<(object Id, string What)> Asked = new();
}

/// <summary>The rules that need nothing from the game.</summary>
public static class AirLogic
{
    public const double CellVolume = 0.25 * 0.25 * 0.25, ReferenceVolume = 125 * 2.5 * 2.5 * 2.5;

    /// <summary>Seconds from empty to full for a room of this many cubic metres.</summary>
    public static double FillSeconds(double volume, Tuning t) => Math.Max(0.25, t.FillSecondsFor5x5x5 * volume / ReferenceVolume);

    /// <summary>working: built, switched on and powered. known: the room has been looked at. flow: +1 air goes in, -1 it goes out.</summary>
    public static (Lamp Lamp, bool Blink) Light(bool working, bool known, bool airtight, VentMode mode, double level, int flow)
    {
        if (!working)
            return (Lamp.Red, false);
        if (!known)
            return (Lamp.Yellow, true);
        if (!airtight)
            return (Lamp.Yellow, false);
        if (flow > 0)
            return (Lamp.Green, true);
        if (flow < 0)
            return (Lamp.Blue, true);
        return level >= 0.999 && mode == VentMode.Pressurize ? (Lamp.Green, false) : (Lamp.Blue, false);
    }

    public static (string Title, string Detail) Describe(bool built, bool on, bool powered, bool known, RoomState room, int leaks, VentMode mode, double level, int flow,
        double volume, int tanks, double litres, double space, bool noOxygen, double outside, Tuning t)
    {
        string store = tanks == 0 ? "No oxygen tank on its conveyors." : $"{tanks} oxygen tank{(tanks == 1 ? "" : "s")} on its conveyors: {litres:N0} of {space:N0} L.";
        if (!built)
            return ("Not finished", "Weld the vent completely before it can work.");
        if (!on)
            return ("Switched off", store);
        if (!powered)
            return ("No power", "The vent needs 100 W.");
        if (!known)
            return ("Looking at the room...", store);
        string air = outside > 0.01 ? $" Air outside: {outside:P0}." : "";
        switch (room)
        {
            case RoomState.Covered:
                return ("The fan is covered", "Something is built right in front of the fan. It has to look into the room.");
            case RoomState.TooLarge:
                return ("Not airtight", $"The space in front of the fan is larger than {t.MaxRoomCells * CellVolume:N0} m\u00b3, which is more than a vent can handle.{air}");
            case RoomState.Leaks:
                return ("Not airtight", $"{(leaks >= t.MaxLeaks ? $"At least {leaks}" : leaks.ToString())} leak{(leaks == 1 ? "" : "s")} found. " +
                    "A line leads from the fan to each one; the red box is the hole. Close them with fully welded blocks. The vent does nothing until the room is airtight." + air);
        }
        string size = $"Room: {volume:N0} m\u00b3, {level:P0} air ({level * volume * t.LitresPerCubicMetre:N0} of {volume * t.LitresPerCubicMetre:N0} L). ";
        double seconds = FillSeconds(volume, t);
        if (flow > 0)
            return ("Pressurizing", size + $"About {(1 - level) * seconds:0.#} s to go. " + store);
        if (flow < 0)
            return ("Depressurizing", size + $"About {level * seconds:0.#} s to go. " + (tanks == 0 ? "The air is let go, as there is no tank to put it in." : store));
        if (mode == VentMode.Pressurize)
            return level >= 0.999 ? ("Pressurized", size + store) : (noOxygen ? "No oxygen to fill the room" : "Waiting for oxygen", size + store);
        return ("Depressurized", size + store);
    }
}
