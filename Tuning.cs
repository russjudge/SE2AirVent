using System.Text.Json;

namespace SE2AirVent;

/// <summary>Numbers to play with while the game runs: tuning.json beside the DLL, read again when it changes.</summary>
public sealed record Tuning
{
    /// <summary>Seconds to fill (or empty) a room of 5 x 5 x 5 large blocks. Other rooms take longer or shorter by their size.</summary>
    public double FillSecondsFor5x5x5 { get; init; } = 3;
    /// <summary>Litres of oxygen that one cubic metre of room holds. A stock oxygen tank holds 8,000 L.</summary>
    public double LitresPerCubicMetre { get; init; } = 1;
    /// <summary>A vent looks at its room when a door or block at it changes. Besides that it looks again this often, in seconds, for changes that give no sign (rock dug away).</summary>
    public double RecheckSeconds { get; init; } = 5;
    /// <summary>The largest room a vent can handle, in 25 cm cells (64 cells = 1 m3). Larger counts as not airtight.</summary>
    public int MaxRoomCells { get; init; } = 2_000_000;
    /// <summary>How many leaks are looked for and shown per vent.</summary>
    public int MaxLeaks { get; init; } = 8;
    /// <summary>How far a room may reach beyond the ship's own blocks when rock closes it, in metres.</summary>
    public double RockReach { get; init; } = 4;
    /// <summary>Rock and ground count as walls. Switch off if the game stutters near planets.</summary>
    public bool CheckVoxels { get; init; } = true;
    /// <summary>Milliseconds per game tick spent on looking at rooms.</summary>
    public double ScanMilliseconds { get; init; } = 4;
    /// <summary>Once a first leak is found, how many more 25 cm cells are looked at to find the others. Less: the vent answers sooner.</summary>
    public int MaxLeakCells { get; init; } = 60_000;
    /// <summary>Seconds for the air of a full room to escape once it leaks.</summary>
    public double LeakSeconds { get; init; } = 4;
    /// <summary>Turns per second of the fan while air moves.</summary>
    public double FanTurnsPerSecond { get; init; } = 3;
    /// <summary>How many streaks of wind are drawn in front of a working fan; 0 for none.</summary>
    public int WindStreaks { get; init; } = 18;
    /// <summary>A sealed room with at least this much air (0..1) can be breathed in.</summary>
    public double BreathableFrom { get; init; } = 0.2;

    public static volatile Tuning Current = new();
    private static DateTime _read;

    /// <summary>What to log, if the file changed.</summary>
    public static string? Refresh(string file)
    {
        try
        {
            var at = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : default;
            if (at == _read)
                return null;
            _read = at;
            if (at == default)
            {
                Current = new Tuning();
                return "tuning.json is gone; back to the built-in numbers.";
            }
            var t = JsonSerializer.Deserialize<Tuning>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) ?? new Tuning();
            if (!(t.FillSecondsFor5x5x5 is > 0 and <= 3600 && t.LitresPerCubicMetre is >= 0 and <= 100_000 && t.RecheckSeconds is >= 0.2 and <= 600
                  && t.MaxRoomCells is >= 1000 and <= 50_000_000 && t.MaxLeaks is >= 1 and <= 64 && t.RockReach is >= 0 and <= 50 && t.ScanMilliseconds is >= 0.1 and <= 10
                  && t.FanTurnsPerSecond is >= 0 and <= 30 && t.WindStreaks is >= 0 and <= 60 && t.BreathableFrom is >= 0 and <= 1 && t.MaxLeakCells is >= 1000 and <= 50_000_000 && t.LeakSeconds is >= 0.1 and <= 600))
                return "tuning.json holds a number that makes no sense; keeping the previous ones.";
            Current = t;
            return $"Tuning: {t}";
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return $"tuning.json can't be read, keeping the previous numbers: {e.Message}";
        }
    }
}
