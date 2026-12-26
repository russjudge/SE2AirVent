using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Stats;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Extensions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.CoreData;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Multiplayer.SecureIds;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2AirVent.Game;

/// <summary>
/// The server's side of the vents, once per game tick: looks at each vent's room in turn (a little per tick), moves air
/// between the room and the oxygen tanks on the vent's conveyors, lets people breathe in rooms that hold air, and tells
/// the picture and the terminal what each vent is doing.
/// </summary>
internal static class AirServer
{
    private static readonly Guid Oxygen = new("d129d38e-116d-4424-a1a8-bbb298ac9dba");
    private const string Mark = "|air:";
    private const double Tick60 = 1 / 60.0;
    private static readonly Vector3 FanFront = new(0.125f, 0.125f, 0.05f);

    private static readonly Dictionary<object, int> Misses = new();
    private static readonly List<ServerVent> Now = new();
    private static readonly List<EnvironmentStatModifierComponent> Breathers = new();
    private static FieldInfo? _definition, _stats;
    private static Session? _server;
    private static ResourceTypeDefinition? _oxygen;
    private static List<VoxelStorageComponentBase> _bodies = new();
    private static ServerVent? _looking;
    private static RoomScan? _scan;
    private static RoomProbe? _probe;
    private static long _tick, _bodiesAt = -1_000_000, _lookStart;
    private static bool _saidSealed, _saidLeak, _saidBreath, _saidTank, _saidFlow;

    public static void Declare(Feature f)
    {
        _definition = f.NeedField(typeof(EnvironmentStatModifierComponent), "_definition");
        _stats = f.NeedField(typeof(EnvironmentStatModifierComponent), "_stats");
    }

    public static void Leave()
    {
        if (_server == null)
            return;
        _server = null;
        _oxygen = null;
        (_looking, _scan, _probe) = (null, null, null);
        _bodies = new();
        _bodiesAt = -1_000_000;
        Breathers.Clear();
        Misses.Clear();
        StopListening();
        VentBoard.All = [];
        VentBoard.Found = new Dictionary<object, VentStatus>();
    }

    public static void Tick(Session server)
    {
        if (!ReferenceEquals(server, _server))
        {
            Leave();
            _server = server;
            if (!Singleton<DefinitionManager>.Instance.TryGetDefinition<ResourceTypeDefinition>(Oxygen, out _oxygen))
                Log.Write("The game's oxygen is gone; the vents can't take it from tanks.");
        }
        if (!server.Scene.IsCurrentThreadDCS())
            return;
        _tick++;
        var t = Tuning.Current;
        Now.Clear();
        foreach (var v in Vents.Server)
            if (ReferenceEquals(v.Block.Entity.Scene, server.Scene) && Vents.Alive(v.Block.Entity) && v.Block.Grid != null)
                Now.Add(v);
        if (Now.Count == 0 && _scan == null)
        {
            if (VentBoard.All.Length > 0)
                VentBoard.All = [];
            return;
        }
        foreach (var v in Now)
            if (!v.Read)
                ReadSaved(v);
        Orders(server);
        if (_tick % 2 == 0)
            Watch();
        Look(server, t);
        bool free = server.Get<GameModeSessionComponent>()?.CreativeGlobal == true;
        foreach (var v in Now)
            Air(v, t, free);
        Breathe(server, t);
        if (_tick % 6 == 0)
            Publish(server, t);
        if (_tick % 60 == 0)
            foreach (var v in Now)
                Save(v);
    }

    // ------------------------------------------------------------------ looking at rooms
    private static void Look(Session server, Tuning t)
    {
        if (_scan != null && _looking != null && _probe != null)
        {
            if (!Vents.Alive(_looking.Block.Entity) || !Vents.Alive(_probe.Grid.Entity))
            {
                (_looking, _scan, _probe) = (null, null, null);     // taken away meanwhile
                return;
            }
            var watch = Stopwatch.StartNew();
            while (!_scan.Step(256) && watch.Elapsed.TotalMilliseconds < t.ScanMilliseconds) { }
            if (_scan.State != RoomState.Looking)
                Seen(t);
            else if (_scan.Leaks.Count > 0 && _looking.Sealed != null)
            {
                // The first leak is enough to know that the room has stopped being airtight: say so now, and go on looking for the others.
                var v = _looking;
                (v.Sealed, v.SealedGrid, v.Air, v.Volume, v.Room) = (null, null, null, 0, RoomState.Leaks);
                v.Leaks = LeakLines(_scan, _probe);
                v.Watch = _probe.Blocks;
                Log.Write($"A vent's room: Sealed -> Leaks ({v.Why}; first leak found after {(_tick - _lookStart) / 60.0:0.00} s and {_scan.Asked} cells; looking for more).");
            }
            return;
        }
        long every = (long)(t.RecheckSeconds * 60);
        ServerVent? next = null;
        foreach (var v in Now)
            if (_tick - v.LookedAt >= every && (next == null || v.LookedAt < next.LookedAt))
                next = v;
        if (next == null)
            return;
        if (!next.Block.Functional)
        {
            next.LookedAt = _tick;      // an unfinished vent holds no room
            (next.Known, next.Sealed, next.SealedGrid, next.Air, next.Leaks) = (false, null, null, null, []);
            return;
        }
        if (_tick - _bodiesAt >= 300)
        {
            _bodiesAt = _tick;
            _bodies = t.CheckVoxels ? RoomProbe.Bodies(server) : new();
        }
        _looking = next;
        _lookStart = _tick;
        _probe = new RoomProbe(next, _bodies, t);
        _scan = new RoomScan(_probe.Solid, _probe.Min, _probe.Max, _probe.Starts, t.MaxRoomCells, t.MaxLeaks, t.MaxLeakCells);
        if (_scan.State != RoomState.Looking)
            Seen(t);
    }

    /// <summary>
    /// Rooms are looked at when something happens, not by the clock: a door at the room opens or closes, a block at the
    /// room is welded up, ground down or taken away, or a block is added to or removed from the ship. (A slow look by the
    /// clock stays, for what gives no sign: rock that is dug away.)
    /// </summary>
    private static void Watch()
    {
        foreach (var v in Now)
        {
            string? why = null;
            if (v.Watch != null)
                foreach (var (entity, held) in v.Watch)
                    if (!Vents.Alive(entity))
                    {
                        why = "a block at the room was removed";
                        break;
                    }
                    else if (RoomProbe.Airtight(entity) != held)
                    {
                        why = held ? "a door opened or a block was ground down" : "a door closed or a block was welded up";
                        break;
                    }
            if (v.Block.Grid is { } grid && Vents.Alive(grid.Entity))
            {
                var ship = grid.Entity;
                if (Listening.Add(ship))
                    CubeGridComponent.BlocksChangedSignal.Subscribe(ship, BlocksChanged);     // the game tells us when blocks come or go
                bool changed;
                lock (Changed)
                    changed = Changed.Contains(ship);
                if (changed)
                    why ??= "a block was added to or removed from the ship";
            }
            if (why != null)
                LookNow(v, why);
        }
        lock (Changed)
            Changed.Clear();
    }

    private static readonly HashSet<Entity> Listening = new(), Changed = new();
    private static readonly CubeGridComponent.BlocksChangedSignal.ExternalApi BlocksChanged = OnBlocksChanged;

    /// <summary>Called by the game, for ships with a vent: blocks were added or removed. Only notes which ship; the lists it gets are the game's to reuse.</summary>
    private static void OnBlocksChanged(Entity ship, CubeGridComponent.BlocksChangedArgs blocks)
    {
        lock (Changed)
            Changed.Add(ship);
    }

    private static void StopListening()
    {
        foreach (var ship in Listening)
            try
            {
                if (Vents.Alive(ship))
                    CubeGridComponent.BlocksChangedSignal.Unsubscribe(ship, BlocksChanged);
            }
            catch (Exception e)
            {
                Log.Write($"Couldn't stop listening to a ship: {e.Message}");
            }
        Listening.Clear();
        lock (Changed)
            Changed.Clear();
    }

    /// <summary>The next look is this vent's, at once; one that is under way for it is dropped, as it may hold old answers.</summary>
    private static void LookNow(ServerVent v, string why)
    {
        v.Watch = null;
        v.Why = why;
        v.LookedAt = -1_000_000;
        if (ReferenceEquals(_looking, v))
            (_looking, _scan, _probe) = (null, null, null);
    }

    /// <summary>A look is finished: note what it found.</summary>
    private static void Seen(Tuning t)
    {
        var (v, scan, probe) = (_looking!, _scan!, _probe!);
        (_looking, _scan, _probe) = (null, null, null);
        var before = v.Known ? v.Room : RoomState.Looking;
        v.LookedAt = _tick;
        v.Known = true;
        v.Room = scan.State;
        v.Watch = probe.Blocks;
        if (scan.State == RoomState.Sealed)
        {
            v.Sealed = scan;
            v.SealedGrid = probe.Grid;
            v.Volume = scan.Cells * AirLogic.CellVolume;
            v.Leaks = [];
            // One air for every vent that looks into the same room. The amount of air stays what it was: rooms that
            // became one (a door opened) mix, and space that had no vent comes with the air that is outside.
            var parts = new List<RoomAir>();
            var together = new List<ServerVent>();
            bool othersHaveMine = false;
            if (v.Air != null)
                parts.Add(v.Air);
            foreach (var o in Vents.Server)
            {
                if (ReferenceEquals(o, v) || o.Air == null || o.Sealed == null)
                    continue;
                if (ReferenceEquals(o.SealedGrid, v.SealedGrid) && scan.InRoom(o.Sealed.Lowest))
                {
                    together.Add(o);
                    if (!parts.Contains(o.Air))
                        parts.Add(o.Air);
                }
                else if (ReferenceEquals(o.Air, v.Air))
                    othersHaveMine = true;
            }
            if (parts.Count == 0)
                v.Air = new RoomAir { Level = v.Level, Volume = v.Volume };
            else if (parts.Count > 1 || othersHaveMine || !ReferenceEquals(parts[0], v.Air) || Math.Abs(parts[0].Volume - v.Volume) > 0.01)
            {
                double amount = 0, had = 0;
                foreach (var p in parts)
                {
                    amount += p.Level * p.Volume;
                    had += p.Volume;
                }
                double level = had <= 0 ? parts[0].Level : v.Volume > had ? (amount + Outside(probe.Grid) * (v.Volume - had)) / v.Volume : amount / had;
                v.Air = new RoomAir { Level = Math.Clamp(level, 0, 1), Volume = v.Volume };
            }
            foreach (var o in together)
                o.Air = v.Air;
            v.Level = v.Air!.Level;
            if (!_saidSealed)
            {
                _saidSealed = true;
                Log.Write($"First airtight room: {v.Volume:0.#} m3 ({scan.Cells} cells, {scan.Asked} asked about), fills in {AirLogic.FillSeconds(v.Volume, t):0.##} s.");
            }
        }
        else
        {
            (v.Sealed, v.SealedGrid, v.Air, v.Volume) = (null, null, null, 0);
            v.Leaks = LeakLines(scan, probe);
            if (!_saidLeak && scan.State == RoomState.Leaks)
            {
                _saidLeak = true;
                Log.Write($"First room that leaks: {scan.Leaks.Count} leak(s), the first {scan.Leaks[0].Count * 0.25:0.#} m from the fan ({scan.Asked} cells asked about).");
            }
        }
        if (before != v.Room)
            Log.Write($"A vent's room: {before} -> {v.Room}{(v.Room == RoomState.Sealed ? $", {v.Volume:0.#} m3" : v.Room == RoomState.Leaks ? $", {scan.Leaks.Count} leak(s)" : "")} ({v.Why}; the look took {(_tick - _lookStart) / 60.0:0.00} s, {scan.Asked} cells).");
        v.Why = "the clock";
    }

    /// <summary>From the fan to each leak, in the vent's own space.</summary>
    private static Vector3[][] LeakLines(RoomScan scan, RoomProbe probe) => scan.Leaks.Select(way =>
    {
        var line = new List<Vector3> { FanFront };
        for (int i = 0; i < way.Count - 1; i += 3)
            line.Add(probe.ToBlock(way[i]));
        line.Add(probe.ToBlock(way[^1]));
        return line.ToArray();
    }).ToArray();

    // ------------------------------------------------------------------ moving air
    private static double Outside(CubeGridComponent? grid) =>
        grid != null && _oxygen != null && grid.Entity.Data.TryGet<AirData>(out var air) && air.Density > 0 && air.Resource == _oxygen.Name.TextId ? Math.Clamp(air.Density, 0, 1) : 0;

    private static void Air(ServerVent v, Tuning t, bool free)
    {
        var b = v.Block;
        v.Flow = 0;
        if (!v.Known)
            return;
        if (v.Sealed == null || v.Air == null)
        {
            // An open room ends up with the air that is outside. What it had more than that escapes through the leaks.
            double outside = Outside(b.Grid);
            v.Level = v.Level > outside ? Math.Max(outside, v.Level - Tick60 / Math.Max(0.1, t.LeakSeconds)) : outside;
            return;
        }
        double level = v.Air.Level;
        if (b.Functional && b.Enabled && b.Supplied && v.Volume > 0)
        {
            double step = Tick60 / AirLogic.FillSeconds(v.Volume, t), litresPerLevel = v.Volume * t.LitresPerCubicMetre;
            if (v.Mode == VentMode.Pressurize && level < 1)
            {
                double want = Math.Min(step, 1 - level), litres = want * litresPerLevel;
                double share = free || litres <= 0 ? 1 : Take(v, litres) / litres;
                level += want * share;
                v.NoOxygen = share < 0.01;
                if (!v.NoOxygen)
                    v.Flow = 1;
                if (level > 0.9995)
                    level = 1;
            }
            else if (v.Mode == VentMode.Depressurize && level > 0)
            {
                double less = Math.Min(step, level);
                if (!free)
                    Put(v, less * litresPerLevel);
                level -= less;
                v.Flow = -1;
                if (level < 0.0005)
                    level = 0;
            }
            if (v.Flow != 0 && !_saidFlow)
            {
                _saidFlow = true;
                Log.Write($"First air moved: {(v.Flow > 0 ? "into" : "out of")} a room of {v.Volume:0.#} m3{(free ? " (creative: tanks untouched)" : "")}.");
            }
        }
        v.Air.Level = v.Level = level;
    }

    /// <summary>The oxygen tanks on the vent's conveyors, looked up once a second.</summary>
    private static List<ResourceContainerComponent> Tanks(ServerVent v)
    {
        if (_tick - v.TanksAt < 60)
            return v.Tanks;
        v.TanksAt = _tick;
        var found = new List<ResourceContainerComponent>();
        var conveyors = v.Block.Grid?.Entity.TryGet<ConveyorSystemComponent>();
        string note = conveyors == null ? "its ship has no conveyor system" : "the vent is not part of its ship's conveyors";
        if (_server != null && conveyors != null && Group(conveyors, v.Block.Entity) is { } ours)
        {
            int all = 0, oxygen = 0, onConveyors = 0;
            // The vent's own conveyors and those joined to them on other grids (docked ships, rotors).
            var reached = new Dictionary<ConveyorSystemComponent, HashSet<ConveyorGroup>> { [conveyors] = [ours] };
            foreach (var other in conveyors.ConveyorGroupConnections.IterateConnectedGroups(ours))
                if (reached.TryGetValue(other.System, out var groups))
                    groups.Add(other.Group);
                else
                    reached[other.System] = [other.Group];
            foreach (var e in _server.GetEntitiesOfType<ResourceContainerComponent>())
            {
                all++;
                if (e.TryGet<ResourceContainerComponent>() is not { } tank || tank.ResourceType?.Guid != Oxygen)
                    continue;
                oxygen++;
                if (e.TryGet<CubeBlockComponent>()?.Grid?.Entity.TryGet<ConveyorSystemComponent>() is not { } its || Group(its, e) is not { } group)
                    continue;
                onConveyors++;
                if (reached.TryGetValue(its, out var joined) && joined.Contains(group))
                    found.Add(tank);
            }
            note = $"{found.Count} oxygen tank(s) reached; the vent's conveyors join {reached.Values.Sum(g => g.Count)} group(s) on {reached.Count} ship(s); "
                + $"the world has {all} tanks, {oxygen} for oxygen, {onConveyors} of those on conveyors";
        }
        if (note != v.TankNote)
        {
            v.TankNote = note;
            Log.Write($"A vent's tanks: {note}.");
        }
        if (found.Count > 0 && !_saidTank)
        {
            _saidTank = true;
            Log.Write($"First vent with oxygen tanks on its conveyors: {found.Count}.");
        }
        return v.Tanks = found;
    }

    /// <summary>The conveyor group a block is in. A block's conveyor part is filed under a small number; which one isn't certain, so the first few are tried.</summary>
    private static ConveyorGroup? Group(ConveyorSystemComponent system, Entity block)
    {
        for (int node = 0; node < 4; node++)
            if (system.TryGetGroup(block.DEntity, node) is { } group)
                return group;
        return null;
    }

    /// <summary>Litres taken out of the tanks; less than asked if they hold less.</summary>
    private static double Take(ServerVent v, double litres)
    {
        double left = litres;
        foreach (var tank in Tanks(v))
        {
            if (left <= 0)
                break;
            if (!Vents.Alive(tank.Entity))
                continue;
            ref var data = ref tank.ResourceEntity.GetWritePtr<ResourceContainerComponent.ResourceContainerData>();
            double have = (double)data.CurrentChargeValue, take = Math.Min(have, left);
            if (take <= 0)
                continue;
            data.CurrentChargeValue = (FixedPoint)(have - take);
            left -= take;
        }
        return litres - left;
    }

    /// <summary>Puts air back into the tanks; what doesn't fit is let go.</summary>
    private static void Put(ServerVent v, double litres)
    {
        foreach (var tank in Tanks(v))
        {
            if (litres <= 0)
                break;
            if (!Vents.Alive(tank.Entity))
                continue;
            ref var data = ref tank.ResourceEntity.GetWritePtr<ResourceContainerComponent.ResourceContainerData>();
            double have = (double)data.CurrentChargeValue, room = (double)data.MaxCapacity - have, put = Math.Min(room, litres);
            if (put <= 0)
                continue;
            data.CurrentChargeValue = (FixedPoint)(have + put);
            litres -= put;
        }
    }

    // ------------------------------------------------------------------ breathing
    /// <summary>
    /// The game gives a suit oxygen from the air round it (a planet's). In a sealed room the air is the room's instead:
    /// whatever the game gives for the outside is taken back, and the room's share is given.
    /// </summary>
    private static void Breathe(Session server, Tuning t)
    {
        if (_tick % 60 == 1)
        {
            Breathers.Clear();
            foreach (var e in server.GetEntitiesOfType<EnvironmentStatModifierComponent>())
                foreach (var c in e.Components)
                    if (c is EnvironmentStatModifierComponent one)
                        Breathers.Add(one);
        }
        bool any = false;
        foreach (var v in Now)
            any |= v.Sealed != null && v.Air != null;
        if (!any)
            return;
        foreach (var breather in Breathers)
        {
            var entity = breather.Entity;
            if (!Vents.Alive(entity) || !ReferenceEquals(entity.Scene, server.Scene))
                continue;
            var body = Frame.Of(entity.Data.GetWorldTransform());
            RoomAir? room = null;
            foreach (var v in Now)
            {
                if (v.Sealed == null || v.Air == null || v.SealedGrid == null || !Vents.Alive(v.SealedGrid.Entity))
                    continue;
                var grid = v.SealedGrid.Entity.Data.GetWorldTransform();
                foreach (float height in (float[])[0.9f, 0.3f, 1.5f])
                {
                    var c = CubeGridCoords.WorldToGrid(body.ToWorld(new Vector3(0, height, 0)), grid);
                    if (v.Sealed.InRoom(new Cell(c.X, c.Y, c.Z)))
                    {
                        room = v.Air;
                        break;
                    }
                }
                if (room != null)
                    break;
            }
            if (room == null)
                continue;
            if (_definition!.GetValue(breather) is not EnvironnmentStatModifierDefinition definition || _stats!.GetValue(breather) is not StatCollectionComponent stats)
                continue;
            entity.Data.TryGet<AirData>(out var outside);
            float inside = room.Level >= t.BreathableFrom ? (float)room.Level : 0;
            foreach (var modifier in definition.AirModifiers)
            {
                if (modifier.Resource?.Guid != Oxygen || modifier.Stat == null)
                    continue;
                float game = outside.Density != 0 ? modifier.GetDelta(outside) : 0, ours = inside * modifier.Delta;
                if (Math.Abs(ours - game) > 1e-7f)
                    stats.TryUpdateValue(modifier.Stat, (ours - game) * (float)Tick60);
                if (!_saidBreath)
                {
                    _saidBreath = true;
                    Log.Write($"First person in a sealed room: air {room.Level:P0}; the suit gets {ours:0.###}/s there, where the outside would give {game:0.###}/s.");
                }
            }
        }
    }

    // ------------------------------------------------------------------ the terminal and the picture
    private static void Orders(Session server)
    {
        while (VentBoard.Asked.TryDequeue(out var order))
        {
            if (Find(server, order.Id) is not { } v)
                continue;
            switch (order.What)
            {
                case "pressurize": v.Mode = VentMode.Pressurize; break;
                case "depressurize": v.Mode = VentMode.Depressurize; break;
                case "leaks on": v.ShowLeaks = true; break;
                case "leaks off": v.ShowLeaks = false; break;
            }
            Log.Write($"A vent was told: {order.What}.");
            Save(v);
        }
    }

    private static ServerVent? Find(Session server, object key)
    {
        // asking about a removed block writes a line in the game's log each time
        if (key is not EntityId id || Misses.GetValueOrDefault(key) > 5)
            return null;
        var entity = server.SessionComponents.Components.OfType<ISecureEntityIds>().FirstOrDefault()?.TryGetEntity(id, null);
        if (entity != null)
            foreach (var c in entity.Components)
                if (c is PowerableBlockComponent block && Vents.Find(block) is { } vent)
                    return vent;
        Misses[key] = Misses.GetValueOrDefault(key) + 1;
        return null;
    }

    private static void Publish(Session server, Tuning t)
    {
        var all = new VentStatus[Now.Count];
        var byVent = new Dictionary<ServerVent, VentStatus>();
        for (int i = 0; i < Now.Count; i++)
            byVent[Now[i]] = all[i] = See(Now[i], t);
        VentBoard.All = all;

        var selected = VentBoard.Selected;
        if (selected.Count == 0)
        {
            Misses.Clear();
            if (VentBoard.Found.Count > 0)
                VentBoard.Found = new Dictionary<object, VentStatus>();
            return;
        }
        var found = new Dictionary<object, VentStatus>();
        foreach (var key in selected)
            if (Find(server, key) is { } v && byVent.TryGetValue(v, out var status))
                found[key] = status;
        VentBoard.Found = found;
    }

    private static VentStatus See(ServerVent v, Tuning t)
    {
        var b = v.Block;
        bool working = b.Functional && b.Enabled && b.Supplied;
        var (lamp, blink) = AirLogic.Light(working, v.Known, v.Sealed != null, v.Mode, v.Level, v.Flow);
        int tanks = 0;
        double litres = 0, space = 0;
        foreach (var tank in Tanks(v))
            if (Vents.Alive(tank.Entity))
            {
                tanks++;
                litres += (double)tank.CurrentChargeValue;
                space += (double)tank.MaxChargeValue;
            }
        var (title, detail) = AirLogic.Describe(b.Functional, b.Enabled, b.Supplied, v.Known, v.Room, v.Leaks.Length, v.Mode, v.Level, v.Flow, v.Volume, tanks, litres, space,
            v.NoOxygen, Outside(b.Grid), t);
        double escaping = v.Known && v.Sealed == null ? Math.Max(0, v.Level - Outside(b.Grid)) : 0;
        if (escaping > 0.005 && v.Room == RoomState.Leaks)
            title = $"Not airtight - air is escaping ({v.Level:P0} left)";
        return new VentStatus(b.Entity.Data.GetWorldTransform().Position, lamp, blink, v.Flow, v.Mode, v.ShowLeaks, title, detail,
            (working || escaping > 0.005) && v.Known && v.Sealed == null ? v.Leaks : [], (float)escaping);
    }

    // ------------------------------------------------------------------ what a vent remembers in a save
    // Kept in the block's own label, which the game writes into the save with the block.
    private static void ReadSaved(ServerVent v)
    {
        v.Read = true;
        string label = v.Block.Entity.DebugName ?? "";
        int at = label.IndexOf(Mark, StringComparison.Ordinal);
        if (at < 0)
            return;
        v.Saved = label[at..];
        var parts = label[(at + Mark.Length)..].Split(':');
        if (parts.Length < 2 || parts[0].Length < 2)
            return;
        v.Mode = parts[0][0] == 'D' ? VentMode.Depressurize : VentMode.Pressurize;
        v.ShowLeaks = parts[0][1] != '0';
        if (double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double level))
            v.Level = Math.Clamp(level, 0, 1);
    }

    private static void Save(ServerVent v)
    {
        string now = Mark + (v.Mode == VentMode.Depressurize ? 'D' : 'P') + (v.ShowLeaks ? '1' : '0') + ":" + v.Level.ToString("0.##", CultureInfo.InvariantCulture);
        if (now == v.Saved || !Vents.Alive(v.Block.Entity))
            return;
        string label = v.Block.Entity.DebugName ?? "";
        int at = label.IndexOf(Mark, StringComparison.Ordinal);
        v.Block.Entity.Data.GetWritePtr<DebugName>() = (at < 0 ? label : label[..at]) + now;
        v.Saved = now;
    }
}
