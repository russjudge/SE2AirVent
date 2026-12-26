using System.Reflection;
using Keen.Game2.Simulation.GameSystems.EntityConfigurators;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.CoreData;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2AirVent.Game;

/// <summary>Where something is and how it is turned, for going between its own space and the world.</summary>
internal readonly struct Frame(Vector3D position, Quaternion turn)
{
    public readonly Vector3D Position = position;
    public readonly Quaternion Turn = turn;

    public static Frame Of(in WorldTransform t) => new(t.Position, t.Orientation);
    public Vector3D ToWorld(Vector3 local) => Position + (Vector3D)(Turn * local);
    public Vector3 ToLocal(Vector3D world) => Quaternion.Conjugate(Turn) * (Vector3)(world - Position);
    public Vector3 Direction(Vector3 local) => Turn * local;
}

/// <summary>The air of one sealed room, shared by every vent that looks into it.</summary>
internal sealed class RoomAir
{
    /// <summary>0 = no air, 1 = full.</summary>
    public double Level;
    /// <summary>The room's size when this was last settled, in m3.</summary>
    public double Volume;
}

/// <summary>One vent on the server, with what it last saw of its room.</summary>
internal sealed class ServerVent(PowerableBlockComponent block)
{
    public readonly PowerableBlockComponent Block = block;
    public VentMode Mode = VentMode.Pressurize;
    public bool ShowLeaks = true;
    /// <summary>The air in front of the fan, 0..1: the room's while it is sealed, the outside's while it is not.</summary>
    public double Level;
    public bool Read;                 // its saved settings have been read
    public string Saved = "";         // what was last written into the block's label

    public bool Known;                // the room has been looked at once
    public RoomState Room = RoomState.Looking;
    public RoomScan? Sealed;          // the last look, if it found the room airtight
    public CubeGridComponent? SealedGrid;
    public RoomAir? Air;
    public double Volume;             // m3
    public Vector3[][] Leaks = [];
    public long LookedAt = -1_000_000;

    public int Flow;                  // +1 air goes in, -1 out
    public bool NoOxygen;
    public List<ResourceContainerComponent> Tanks = [];
    public long TanksAt = -1_000_000;
    public string TankNote = "";
    /// <summary>The blocks the last look came up against (walls, doors, unfinished blocks), with whether each held air. Watched for changes.</summary>
    public Dictionary<Entity, bool>? Watch;
    public string Why = "first look";   // what set off the look that is due       // what the last look for tanks found, for the log
}

/// <summary>The vents that are in the world, one list for the server's blocks and one for the client's.</summary>
internal static class Vents
{
    private static readonly object Gate = new();
    private static readonly Dictionary<PowerableBlockComponent, ServerVent> OnServer = new();
    private static readonly HashSet<PowerableBlockComponent> OnClient = new();
    private static volatile ServerVent[] _server = [];
    private static volatile PowerableBlockComponent[] _client = [];
    private static FieldInfo? _side;

    public static ServerVent[] Server => _server;
    public static PowerableBlockComponent[] Client => _client;

    public static void Declare(Feature f) => _side = f.NeedField(typeof(PowerableBlockComponent), "_serverInfoProvider");

    private static bool IsServer(PowerableBlockComponent block) => _side!.GetValue(block) is ServerInfoProvider { IsServer: true };

    public static bool Alive(Entity? e) => e?.CompositionData != null && e.Data.Scene is { } scene && scene.IsEntityAlive(e.DEntity) && !e.Data.Has<StagingTag>();

    public static void Added(PowerableBlockComponent block)
    {
        bool server = IsServer(block);
        lock (Gate)
        {
            if (server)
            {
                OnServer[block] = new ServerVent(block);
                _server = [.. OnServer.Values];
            }
            else
            {
                OnClient.Add(block);
                _client = [.. OnClient];
            }
        }
    }

    public static void Removed(PowerableBlockComponent block)
    {
        lock (Gate)
        {
            if (OnServer.Remove(block))
                _server = [.. OnServer.Values];
            else if (OnClient.Remove(block))
                _client = [.. OnClient];
        }
    }

    public static ServerVent? Find(PowerableBlockComponent block)
    {
        lock (Gate)
            return OnServer.GetValueOrDefault(block);
    }

    public static void Forget()
    {
        lock (Gate)
        {
            OnServer.Clear();
            OnClient.Clear();
            _server = [];
            _client = [];
        }
    }
}
