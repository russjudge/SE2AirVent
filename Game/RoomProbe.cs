using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Doors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Extensions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;
using Keen.VRage.Voxels.Storage;
using SE2Core;

namespace SE2AirVent.Game;

/// <summary>
/// Answers "is this cell of the ship filled?" for one look at a room. A cell is filled by a block that is welded
/// completely (and, for a door, closed), or by rock or ground. Blocks and rock are each asked once and remembered for the
/// length of the look.
/// </summary>
internal sealed class RoomProbe
{
    private const int Chunk = 8;      // rock is read in pieces of 8 x 8 x 8 voxels

    /// <summary>A piece of rock or a planet near the ship, with the way from the ship's cells to its voxels.</summary>
    private sealed class Rock(VoxelStorageComponentBase body, Vector3 origin, Vector3 x, Vector3 y, Vector3 z, Vector3I size)
    {
        public readonly VoxelStorageComponentBase Body = body;
        public readonly Vector3 Origin = origin, X = x, Y = y, Z = z;
        public readonly Vector3I Size = size;
        public readonly Dictionary<long, ulong[]?> Chunks = new();
        public bool Broken;
    }

    private readonly CubeGridComponent _grid;
    private readonly Frame _gridFrame, _blockFrame;
    private readonly Dictionary<Entity, bool> _airtight = new();
    private readonly List<Rock> _rocks = new();
    private static bool _saidRock, _saidBroken;

    public Cell Min { get; }
    public Cell Max { get; }
    public Cell[] Starts { get; }
    public CubeGridComponent Grid => _grid;
    /// <summary>Every block the look came up against, and whether it held air back then. If one of them changes, the room may have.</summary>
    public Dictionary<Entity, bool> Blocks => _airtight;

    /// <summary>The voxel bodies of the world. Looked up now and then by the server, not for every room.</summary>
    public static List<VoxelStorageComponentBase> Bodies(Session server)
    {
        var all = new HashSet<VoxelStorageComponentBase>();
        foreach (var e in server.GetEntitiesOfType<VoxelPhysicsComponent>())
            foreach (var c in e.Components)
                if (c is VoxelStorageComponentBase s)
                    all.Add(s);
        foreach (var e in server.GetEntitiesOfType<VoxelPlanetComponent>())
            foreach (var c in e.Components)
                if (c is VoxelStorageComponentBase s)
                    all.Add(s);
        return [.. all];
    }

    public RoomProbe(ServerVent vent, List<VoxelStorageComponentBase> bodies, Tuning t)
    {
        var block = vent.Block;
        _grid = block.Grid;
        var gridTransform = _grid.Entity.Data.GetWorldTransform();
        _gridFrame = Frame.Of(gridTransform);
        _blockFrame = Frame.Of(block.Entity.Data.GetWorldTransform());

        // The box round all the ship's blocks.
        Vector3I lo = new(int.MaxValue), hi = new(int.MinValue);
        _grid.VisitAllBlocksWithComponent<CubeBlockComponent>(b =>
        {
            var box = b.AABB;
            lo = Vector3I.Min(lo, box.Min);
            hi = Vector3I.Max(hi, box.Max);
        }, includeSubgrids: false);

        // Rock near the ship. With rock about, a room may reach a little beyond the ship's own blocks.
        if (t.CheckVoxels && lo.X <= hi.X)
        {
            var middle = _gridFrame.ToWorld(new Vector3(lo.X + hi.X, lo.Y + hi.Y, lo.Z + hi.Z) * (0.5f * CubeGridCoords.CELL_SIZE));
            float reach = new Vector3(hi.X - lo.X + 1, hi.Y - lo.Y + 1, hi.Z - lo.Z + 1).Length() * 0.5f * CubeGridCoords.CELL_SIZE + (float)t.RockReach;
            foreach (var body in bodies)
            {
                try
                {
                    var storage = body.Storage;
                    if (storage == null || storage.Closed || storage.MarkedForClose || body.VoxelSize <= 0)
                        continue;
                    var frame = Frame.Of(body.ComputeCenteredTransform());    // of the storage's first voxel
                    float voxel = body.VoxelSize;
                    Vector3I size = storage.Size;
                    Vector3 half = new Vector3(size.X, size.Y, size.Z) * (voxel * 0.5f);
                    if ((frame.ToLocal(middle) - half).Length() > half.Length() + reach)
                        continue;
                    var back = Quaternion.Conjugate(frame.Turn);
                    float step = CubeGridCoords.CELL_SIZE / voxel;
                    _rocks.Add(new Rock(body, frame.ToLocal(_gridFrame.Position) / voxel, back * _gridFrame.Direction(Vector3.UnitX) * step,
                        back * _gridFrame.Direction(Vector3.UnitY) * step, back * _gridFrame.Direction(Vector3.UnitZ) * step, size));
                }
                catch (Exception e)
                {
                    if (!_saidBroken)
                    {
                        _saidBroken = true;
                        Log.Write($"A piece of rock can't be looked at, so it doesn't count as a wall: {e.Message}");
                    }
                }
            }
            if (_rocks.Count > 0 && !_saidRock)
            {
                _saidRock = true;
                Log.Write($"First room looked at with rock nearby ({_rocks.Count} voxel bodies in reach, voxels of {_rocks[0].Body.VoxelSize} m).");
            }
        }
        int margin = _rocks.Count > 0 ? Math.Max(1, (int)Math.Ceiling(t.RockReach / CubeGridCoords.CELL_SIZE)) : 1;
        Min = new Cell(lo.X - margin, lo.Y - margin, lo.Z - margin);
        Max = new Cell(hi.X + margin, hi.Y + margin, hi.Z + margin);

        // The cells right in front of the fan: its middle is at (0.125, 0.125), and the vent's front face is at z = 0.125.
        var starts = new List<Cell>();
        foreach (float x in (float[])[-0.25f, 0f, 0.25f, 0.5f])
            foreach (float y in (float[])[-0.25f, 0f, 0.25f, 0.5f])
            {
                var c = CubeGridCoords.WorldToGrid(_blockFrame.ToWorld(new Vector3(x, y, 0f)), gridTransform);
                starts.Add(new Cell(c.X, c.Y, c.Z));
            }
        Starts = [.. starts.Distinct()];
    }

    /// <summary>Where a cell's middle is in the vent's own space, in metres.</summary>
    public Vector3 ToBlock(Cell c) => _blockFrame.ToLocal(_gridFrame.ToWorld(new Vector3(c.X, c.Y, c.Z) * CubeGridCoords.CELL_SIZE));

    public bool Solid(Cell c)
    {
        if (_grid.GetBlock(new Vector3I(c.X, c.Y, c.Z)) is { } entity)
        {
            if (!_airtight.TryGetValue(entity, out bool tight))
                _airtight[entity] = tight = Airtight(entity);
            if (tight)
                return true;
        }
        foreach (var rock in _rocks)
            if (!rock.Broken && InRock(rock, c))
                return true;
        return false;
    }

    public static bool Airtight(Entity entity)
    {
        if (entity.TryGet<CubeBlockComponent>() is not { } block)
            return true;
        if (block.BuildProgress < 0.999f)
            return false;     // air gets through a block that isn't welded up
        foreach (var c in entity.Components)
            if (c is DoorComponent door)
                return door.DoorOpeningData.IsClosed;
        return true;
    }

    private static bool InRock(Rock rock, Cell c)
    {
        var p = rock.Origin + rock.X * c.X + rock.Y * c.Y + rock.Z * c.Z;
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
        if (x < 0 || y < 0 || z < 0 || x >= rock.Size.X || y >= rock.Size.Y || z >= rock.Size.Z)
            return false;
        long key = ((long)(x / Chunk) << 42) | ((long)(y / Chunk) << 21) | (long)(z / Chunk);
        if (!rock.Chunks.TryGetValue(key, out var bits))
            rock.Chunks[key] = bits = Read(rock, new Vector3I(x / Chunk * Chunk, y / Chunk * Chunk, z / Chunk * Chunk));
        if (bits == null)
            return false;
        int i = x % Chunk | (y % Chunk) << 3 | (z % Chunk) << 6;
        return (bits[i >> 6] & 1UL << (i & 63)) != 0;
    }

    /// <summary>Which voxels of this piece are rock; null if none.</summary>
    private static ulong[]? Read(Rock rock, Vector3I min)
    {
        try
        {
            // An asteroid that was unloaded since it was found must not be read: the game counts that as a fault.
            if (rock.Body.Storage is not { MarkedForClose: false, Closed: false })
            {
                rock.Broken = true;
                return null;
            }
            var max = Vector3I.Min(min + (Chunk - 1), rock.Size - 1);
            var box = new BoundingBoxI(min, max);
            if (rock.Body.Intersect(in box) == ContainmentType.Disjoint)
                return null;      // quick and never wrong when it says "nothing here"
            var size = max - min + 1;
            var data = new StorageData(size, StorageDataTypeFlags.Content, true, "AirVent");
            try
            {
                rock.Body.ReadRange(ref data, StorageDataTypeFlags.Content, 0, min, max, pinned: false);
                ulong[]? bits = null;
                for (int z = 0; z < size.Z; z++)
                    for (int y = 0; y < size.Y; y++)
                        for (int x = 0; x < size.X; x++)
                            if (data.Content(x, y, z) > VoxelDataConstants.ISO_LEVEL)
                            {
                                int i = x | y << 3 | z << 6;
                                (bits ??= new ulong[8])[i >> 6] |= 1UL << (i & 63);
                            }
                return bits;
            }
            finally
            {
                data.Dispose();
            }
        }
        catch (Exception e)
        {
            rock.Broken = true;
            if (!_saidBroken)
            {
                _saidBroken = true;
                Log.Write($"Reading rock failed, so it doesn't count as a wall: {e.GetType().Name}: {e.Message}");
            }
            return null;
        }
    }
}
