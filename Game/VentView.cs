using System.Collections.Immutable;
using System.Diagnostics;
using Keen.Game2.Client.GameSystems.UI3D;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Extensions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Model;
using Keen.VRage.Core.Render;
using Keen.VRage.Core.Render.Materials;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.EngineComponents;
using Keen.VRage.Render.Materials;
using SE2Core;

namespace SE2AirVent.Game;

/// <summary>
/// What the player sees of a vent, on the client: the colour of its indicator, the fan turning behind the grid (a model
/// of its own, because it moves), streaks of wind before the fan while air moves, and a line to each leak.
/// </summary>
internal static class VentView
{
    private const double Near = 4;                // a vent belongs to the server's report this close to it, in metres
    private const float WindReach = 3.5f, SeeLinesWithin = 150;
    private static readonly Vector3 FanAt = new(0.125f, 0.125f, 0.425f);
    /// <summary>What Blender calls the lights' material, which is also the name of that part of the model.</summary>
    private static readonly StringId Part = StringId.Get("EmissiveGreen"), ScreenPart = StringId.Get("ScreenBlue");
    private static readonly object Key = new();

    private sealed class Shown
    {
        public RootEntity Root;
        public ModelEntity Model;
        public bool HasFan, Seen;
        public double Angle, Speed;
        public Lamp? Lamp;
    }

    /// <summary>One vent as the lines are drawn for it.</summary>
    private readonly record struct Drawn(Frame Block, int Flow, Vector3[][] Leaks, Vector3[][] Escape, float Escaping);

    private static readonly Dictionary<PowerableBlockComponent, Shown> All = new();
    private static readonly Dictionary<ResourceHandle<ModelAsset>, ImmutableArray<MeshPartMaterialPair>>?[] Looks = new Dictionary<ResourceHandle<ModelAsset>, ImmutableArray<MeshPartMaterialPair>>?[5];
    private static volatile Drawn[] _drawn = [];
    private static Session? _client;
    private static long _last;
    private static bool _saidFan, _saidLamp, _saidLines, _exiting;

    public static void Tick(Session client)
    {
        if (_exiting)
            return;
        if (!ReferenceEquals(client, _client))
        {
            Leave();
            _client = client;
            foreach (Lamp lamp in Enum.GetValues<Lamp>())
                Looks[(int)lamp] = Look(lamp);
        }
        long now = Stopwatch.GetTimestamp();
        float dt = _last == 0 ? 0 : Math.Clamp((float)(now - _last) / Stopwatch.Frequency, 0, .25f);
        _last = now;
        var vents = Vents.Client;
        if (vents.Length == 0 && All.Count == 0)
        {
            if (_drawn.Length > 0)
                _drawn = [];
            return;
        }
        var reports = VentBoard.All;
        var t = Tuning.Current;
        bool dark = Stopwatch.GetElapsedTime(0, now).TotalSeconds % 1 > 0.5;    // the off half of a blink
        var drawn = new List<Drawn>();
        foreach (var s in All.Values)
            s.Seen = false;
        foreach (var block in vents)
        {
            var entity = block.Entity;
            if (!ReferenceEquals(entity.Scene, client.Scene) || !Vents.Alive(entity))
                continue;
            if (!All.TryGetValue(block, out var s))
                All[block] = s = new Shown();
            s.Seen = true;
            var frame = Frame.Of(entity.Data.GetWorldTransform());
            VentStatus? report = null;
            double best = Near * Near;
            foreach (var r in reports)
            {
                double d = (r.Position - frame.Position).LengthSquared();
                if (d < best)
                    (best, report) = (d, r);
            }

            // the indicator
            var lamp = report == null ? (block.Functional && block.Enabled && block.Supplied ? Lamp.Yellow : Lamp.Red) : report.Blink && dark ? Lamp.Dark : report.Lamp;
            if (s.Lamp != lamp && Looks[(int)lamp] is { } look && entity.TryGet<BlockRenderComponent>() is { } render)
            {
                render.SetMaterialReplacements(Key, look);
                s.Lamp = lamp;
                if (!_saidLamp)
                {
                    _saidLamp = true;
                    Log.Write($"First indicator set: {lamp}.");
                }
            }

            // the fan
            int flow = report?.Flow ?? 0;
            if (block.Functional)
            {
                // It turns while air moves, and goes on turning for as long as it holds a room under pressure.
                int spin = flow != 0 ? flow : report is { Mode: VentMode.Pressurize, Lamp: Lamp.Green } ? 1 : 0;
                s.Speed += (spin * t.FanTurnsPerSecond * Math.Tau - s.Speed) * Math.Min(1, dt * 2.5);
                s.Angle = (s.Angle + s.Speed * dt) % Math.Tau;
                var place = new WorldTransform(frame.ToWorld(FanAt), frame.Turn * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)s.Angle));
                if (!s.HasFan)
                {
                    Guid fan = VentBlock.Fan;
                    var contracts = RenderEngineComponent.Instance.RenderContracts;
                    s.Root = contracts.CreateRootEntity("Air Vent", place);
                    s.Model = contracts.CreateModelEntity("Air Vent fan", new ResourceHandle(in fan), RelativeTransform.Identity, s.Root, RenderFlags.Visible);
                    s.HasFan = true;
                    if (!_saidFan)
                    {
                        _saidFan = true;
                        Log.Write("First fan drawn.");
                    }
                }
                else
                    s.Root.UpdateTransform(place);
            }
            else if (s.HasFan)
                Remove(s);

            bool escaping = report is { Escaping: > 0.01f, Leaks.Length: > 0 };
            if (flow != 0 || escaping || report is { ShowLeaks: true, Leaks.Length: > 0 })
                drawn.Add(new Drawn(frame, flow, report!.ShowLeaks ? report.Leaks : [], escaping ? report.Leaks : [], report.Escaping));
        }
        List<PowerableBlockComponent>? gone = null;
        foreach (var (block, s) in All)
            if (!s.Seen)
                (gone ??= new()).Add(block);
        if (gone != null)
            foreach (var block in gone)
            {
                Remove(All[block]);
                All.Remove(block);
            }
        _drawn = [.. drawn];
    }

    /// <summary>Called while the game's own 3D lines are being drawn: the wind and the ways to the leaks.</summary>
    public static void Lines(UI3DSessionComponent ui)
    {
        var drawn = _drawn;
        if (drawn.Length == 0 || _exiting)
            return;
        var camera = ui.CameraTransform;
        double time = Stopwatch.GetElapsedTime(0).TotalSeconds;
        int streaks = Tuning.Current.WindStreaks;
        foreach (var d in drawn)
        {
            if ((d.Block.Position - camera).Length() > SeeLinesWithin)
                continue;
            if (d.Flow != 0)
                for (int i = 0; i < streaks; i++)
                {
                    float a = Hash(i * 3 + 1), b = Hash(i * 3 + 2), c = Hash(i * 3 + 3);
                    float along = (float)((time * (0.55 + 0.5 * c) + a) % 1);
                    if (d.Flow < 0)
                        along = 1 - along;       // drawn towards the fan
                    float angle = b * MathF.Tau, r = 0.15f + 0.7f * MathF.Sqrt(c), glow = MathF.Sin(MathF.PI * along) * 0.6f;
                    Vector3 At(float metres)
                    {
                        float wide = r * (1 + metres * 0.3f);
                        return new Vector3(0.125f + MathF.Cos(angle) * wide, 0.125f + MathF.Sin(angle) * wide, 0.1f - metres);
                    }
                    var tail = new ColorSRGB(0.85f, 0.95f, 1f, 0f);
                    var head = new ColorSRGB(0.85f, 0.95f, 1f, glow);
                    float from = along * WindReach, to = from + 0.55f;
                    ui.DrawLine(d.Block.ToWorld(At(d.Flow > 0 ? from : to)), tail, d.Block.ToWorld(At(d.Flow > 0 ? to : from)), head, 1.6f);
                }
            // Air that escapes: streaks that rush from the room along the way to each leak, draw together at the hole and shoot out of it.
            foreach (var way in d.Escape)
            {
                if (way.Length < 2)
                    continue;
                float total = 0;
                for (int i = 0; i + 1 < way.Length; i++)
                    total += (way[i + 1] - way[i]).Length();
                if (total < 0.05f)
                    continue;
                const float Beyond = 3f, Long = 1.1f;
                float strong = 0.3f + 0.7f * MathF.Min(1, d.Escaping * 2.5f), span = total + Beyond;
                for (int i = 0; i < 16; i++)
                {
                    float a = Hash(i * 5 + 11), b = Hash(i * 5 + 12), c = Hash(i * 5 + 13), e = Hash(i * 5 + 14);
                    float at = (float)((time * (9 + 7 * c) + a * span) % span);
                    var aside = new Vector3(a - 0.5f, b - 0.5f, e - 0.5f) * 1.2f;
                    float glow = strong * (at < total ? 0.75f : 0.75f * (1 - (at - total) / Beyond));
                    Vector3 tail = Along(way, at, total, aside), head = Along(way, at + Long, total, aside);
                    ui.DrawLine(d.Block.ToWorld(tail), new ColorSRGB(0.9f, 0.97f, 1f, 0f), d.Block.ToWorld(head), new ColorSRGB(0.9f, 0.97f, 1f, glow), 2.2f);
                }
            }
            float pulse = 0.55f + 0.45f * MathF.Sin((float)(time * 5));
            foreach (var way in d.Leaks)
            {
                if (way.Length == 0)
                    continue;
                var line = new ColorSRGB(1f, 0.8f, 0.1f, 0.9f);
                var faint = new ColorSRGB(1f, 0.8f, 0.1f, 0.3f);
                for (int i = 0; i + 1 < way.Length; i++)
                {
                    Vector3D p = d.Block.ToWorld(way[i]), q = d.Block.ToWorld(way[i + 1]);
                    ui.DrawLine(p, line, q, line, 2.5f);
                    ui.DrawLine(p, faint, q, faint, 2f, UI3DSessionComponent.DepthBehavior.Behind);   // seen through walls too
                }
                // the hole: a red box that pulses
                var red = new ColorSRGB(1f, 0.15f, 0.1f, pulse);
                var dim = new ColorSRGB(1f, 0.15f, 0.1f, pulse * 0.4f);
                var hole = way[^1];
                const float h = 0.3f;
                for (int e = 0; e < 12; e++)
                {
                    int axis = e / 4;
                    float su = (e & 1) == 0 ? -h : h, sw = (e & 2) == 0 ? -h : h;
                    Vector3 along = axis == 0 ? new(h, 0, 0) : axis == 1 ? new(0, h, 0) : new(0, 0, h);
                    Vector3 side = axis == 0 ? new(0, su, sw) : axis == 1 ? new(sw, 0, su) : new(su, sw, 0);
                    Vector3D pw = d.Block.ToWorld(hole + side - along), qw = d.Block.ToWorld(hole + side + along);
                    ui.DrawLine(pw, red, qw, red, 3f);
                    ui.DrawLine(pw, dim, qw, dim, 2.5f, UI3DSessionComponent.DepthBehavior.Behind);
                }
            }
            if (!_saidLines)
            {
                _saidLines = true;
                Log.Write($"First lines drawn: {(d.Flow != 0 ? "wind" : "")}{(d.Leaks.Length > 0 ? $" {d.Leaks.Length} leak(s)" : "")}.");
            }
        }
    }

    /// <summary>The point this many metres along a way; past its end, straight on. aside: how far beside the way, which shrinks to nothing at the hole.</summary>
    private static Vector3 Along(Vector3[] way, float metres, float total, Vector3 aside)
    {
        aside *= Math.Clamp((total - metres) / 3f, -0.35f, 1f);    // past the hole the streaks spread a little again
        for (int i = 0; i + 1 < way.Length; i++)
        {
            var step = way[i + 1] - way[i];
            float length = step.Length();
            if (metres <= length || i + 2 == way.Length)
                return way[i] + step * (length < 1e-4f ? 0 : metres / length) + aside;
            metres -= length;
        }
        return way[^1] + aside;
    }

    private static float Hash(int i)
    {
        float s = MathF.Sin(i * 12.9898f) * 43758.547f;
        return s - MathF.Floor(s);
    }

#pragma warning disable CS8631 // the game's own signature says "not null" but gives null when there is none
    private static Dictionary<ResourceHandle<ModelAsset>, ImmutableArray<MeshPartMaterialPair>>? Look(Lamp lamp)
    {
        if (!Singleton<DefinitionManager>.Instance.TryGetDefinition(VentBlock.Light(lamp), out MaterialDefinition? light) || light is null)
        {
            Log.Write($"The {lamp} light's material is missing, so the indicator can't show it.");
            return null;
        }
        // The control panel's screen gets its blue in the same go; without that material it stays white.
        ImmutableArray<MeshPartMaterialPair> parts = Singleton<DefinitionManager>.Instance.TryGetDefinition(VentBlock.Screen, out MaterialDefinition? screen) && screen is not null
            ? [new MeshPartMaterialPair(Part, light), new MeshPartMaterialPair(ScreenPart, screen)]
            : [new MeshPartMaterialPair(Part, light)];
        return VentBlock.Models.ToDictionary(g => new ResourceHandle<ModelAsset>(g), _ => parts);
    }
#pragma warning restore CS8631

    private static void Remove(Shown s)
    {
        if (!s.HasFan)
            return;
        s.HasFan = false;
        if (s.Model.IsValid)
            s.Model.Dispose();
        if (s.Root.IsValid)
            s.Root.Dispose();
    }

    public static void Leave()
    {
        foreach (var s in All.Values)
            Remove(s);
        All.Clear();
        Array.Clear(Looks);
        _drawn = [];
        _client = null;
        _last = 0;
    }

    /// <summary>The game is about to quit: the renderer still listens now, soon it doesn't. Nothing is made after this.</summary>
    public static void Exit()
    {
        _exiting = true;
        Leave();
    }
}
