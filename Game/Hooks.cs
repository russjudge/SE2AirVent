using Keen.Game2.Client.GameSystems.UI3D;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel.Views;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2AirVent.Game;

/// <summary>
/// The plugin's features and every game hook/member each one needs. SE2Core checks everything exists before
/// patching, then patches only complete features (one ON/OFF log line each).
///
///   Block - the Air Vent, added to the game's world definitions as they load.
///   Air   - which vents are in the world, and the server tick that looks at their rooms and moves the air.
///   View  - the client tick that sets the indicator's colour and turns the fan.
///   Lines - the wind before the fan and the ways to the leaks, drawn with the game's 3D lines.
///   Panel - the vent's settings and status on the terminal's Control page.
/// </summary>
[FeatureDeclarations]
internal static class Hooks
{
    public static Feature Block = null!, Air = null!, View = null!, Lines = null!, Panel = null!;

    public static void Declare()
    {
        Block = Feature.Define("Air Vent block", VentBlock.Declare);
        Air = Feature.Define("Rooms and air", f =>
        {
            Vents.Declare(f);
            AirServer.Declare(f);
            f.Postfix(typeof(PowerableBlockComponent), "OnAddedToScene", typeof(Hooks), nameof(AddedPostfix));
            f.Prefix(typeof(PowerableBlockComponent), "OnBeforeRemovedFromScene", typeof(Hooks), nameof(RemovedPrefix));
            f.Prefix(typeof(Scene), "Tick", typeof(Hooks), nameof(SceneTickPrefix));
        }, Block);
        View = Feature.Define("Indicator light and fan", f => f.Postfix(typeof(Scene), "Tick", typeof(Hooks), nameof(SceneTickPostfix)), Air);
        Lines = Feature.Define("Wind and leak lines", f => f.Postfix(typeof(UI3DSessionComponent), "UpdateTransform", typeof(Hooks), nameof(LinesPostfix)), View);
        Panel = Feature.Define("Vent settings on the Control page",
            f => f.Postfix(typeof(BlockControlsScreen), ".ctor", typeof(Hooks), nameof(BlockControlsPostfix)), Air);
    }

    /// <summary>Engine thread, 1 Hz (called by the plugin's pump).</summary>
    public static void Tick()
    {
        if (!_watchingExit)
        {
            _watchingExit = true;
            Singleton<VRageCore>.Instance.OnApplicationExiting += OnExit;
        }
        var file = Path.Combine(Path.GetDirectoryName(typeof(Hooks).Assembly.Location) ?? AppContext.BaseDirectory, "tuning.json");
        if (Tuning.Refresh(file) is { } news)
            Log.Write(news);
        if (Sessions.Server == null || !Air.On)
            AirServer.Leave();
        if (Sessions.Client == null || !View.On)
            VentView.Leave();
    }

    private static bool _watchingExit;

    /// <summary>The game's own announcement that it quits, before it takes anything apart. Must never stop it from quitting.</summary>
    private static void OnExit()
    {
        try { VentView.Exit(); }
        catch (Exception e) { Log.Write($"Cleaning up at exit failed: {e.Message}"); }
    }

    /// <summary>Every powered block of the client and the server passes here, so these two only compare a GUID.</summary>
    private static void AddedPostfix(PowerableBlockComponent __instance)
    {
        if (__instance.Definition is { } d && VentBlock.IsVent(d.Guid))
            Vents.Added(__instance);
    }

    private static void RemovedPrefix(PowerableBlockComponent __instance)
    {
        if (__instance.Definition is { } d && VentBlock.IsVent(d.Guid))
            Vents.Removed(__instance);
    }

    /// <summary>Every scene tick (client, server and others). Must stay cheap for scenes that aren't ours.</summary>
    private static void SceneTickPrefix(Scene __instance)
    {
        var server = Sessions.Server;
        if (server != null && ReferenceEquals(__instance, server.Scene))
            Air.Run(() => AirServer.Tick(server));
    }

    private static void SceneTickPostfix(Scene __instance)
    {
        var client = Sessions.Client;
        if (client != null && ReferenceEquals(__instance, client.Scene))
            View.Run(() => VentView.Tick(client));
    }

    private static void LinesPostfix(UI3DSessionComponent __instance) => Lines.Run(() => VentView.Lines(__instance));

    private static void BlockControlsPostfix(BlockControlsScreen __instance) => Panel.Run(() => VentPanel.AddTo(__instance));
}
