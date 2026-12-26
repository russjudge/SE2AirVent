namespace SE2AirVent;

/// <summary>A cell of the ship's 25 cm lattice.</summary>
public readonly record struct Cell(int X, int Y, int Z)
{
    public static readonly Cell[] Sides = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
    public static Cell operator +(Cell a, Cell b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Cell operator -(Cell a, Cell b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
}

/// <summary>One byte of notes per cell, kept in blocks of 16 x 16 x 16 that are made when first written to.</summary>
public sealed class CellNotes
{
    private readonly Dictionary<long, byte[]> _blocks = new();
    private long _lastKey = long.MinValue;
    private byte[]? _last;

    private static long Key(int x, int y, int z) => ((long)((x >> 4) & 0x1FFFFF) << 42) | ((long)((y >> 4) & 0x1FFFFF) << 21) | (long)((z >> 4) & 0x1FFFFF);
    private static int Index(int x, int y, int z) => (x & 15) | (y & 15) << 4 | (z & 15) << 8;

    /// <summary>For the one who fills it in. Not for reading from another thread.</summary>
    public ref byte At(Cell c)
    {
        long key = Key(c.X, c.Y, c.Z);
        if (key != _lastKey || _last == null)
        {
            if (!_blocks.TryGetValue(key, out _last))
                _blocks[key] = _last = new byte[4096];
            _lastKey = key;
        }
        return ref _last[Index(c.X, c.Y, c.Z)];
    }

    /// <summary>Reads without changing anything, so a finished set can be read by anyone.</summary>
    public byte Read(Cell c) => _blocks.TryGetValue(Key(c.X, c.Y, c.Z), out var block) ? block[Index(c.X, c.Y, c.Z)] : (byte)0;

    public void ClearBits(byte bits)
    {
        byte keep = (byte)~bits;
        foreach (var block in _blocks.Values)
            for (int i = 0; i < block.Length; i++)
                block[i] &= keep;
    }
}

public enum RoomState { Looking, Sealed, Leaks, Covered, TooLarge }

/// <summary>
/// Looks at the room in front of a vent: spreads from the cells before the fan through every free cell, a little work
/// at a time. If that never gets outside the box round the ship, the room is airtight. If it does, the way it went leads
/// to a leak; that leak is then stopped up in the notes and the search starts again, to find the next one.
/// Solid: is this cell filled, by a welded block or by rock? Asked once per cell.
/// </summary>
public sealed class RoomScan
{
    private const byte Seen = 1, IsSolid = 2, IsFree = 4, Plug = 8, HasParent = 128;
    private const int PlugReach = 5;      // a stopped-up leak covers a cube of 11 cells: a little more than one large block
    private const int RayReach = 40, LookBack = 400;   // how far a passage's walls may be apart (10 m), and how far back along the way out is looked

    private readonly Func<Cell, bool> _solid;
    private readonly Cell _min, _max;
    private readonly Cell[] _starts;
    private readonly int _maxCells, _maxLeaks, _leakBudget;
    private long _stopAt = long.MaxValue;
    // Cells still to spread from, sorted by how near they are to the edge of the box: the nearest are taken first. A
    // room that leaks is then known as soon as the search gets through the hole, without filling all of the outside
    // first. An airtight room is searched completely either way.
    private readonly Queue<Cell>?[] _waiting;
    private int _nearest, _count;
    private readonly CellNotes _notes = new();
    private Cell _lowest;

    public RoomState State { get; private set; } = RoomState.Looking;
    /// <summary>Free cells in the room. Only means something when sealed.</summary>
    public int Cells { get; private set; }
    /// <summary>From the fan to each leak, cell by cell; the last one is in the hole.</summary>
    public List<List<Cell>> Leaks { get; } = new();
    /// <summary>The same for every vent that looks into the same room.</summary>
    public Cell Lowest => _lowest;
    public long Asked { get; private set; }

    /// <summary>min and max: the box round the ship, inclusive. Getting out of it is a leak.</summary>
    public RoomScan(Func<Cell, bool> solid, Cell min, Cell max, IEnumerable<Cell> starts, int maxCells, int maxLeaks, int leakBudget = int.MaxValue)
    {
        (_solid, _min, _max, _maxCells, _maxLeaks, _leakBudget) = (solid, min, max, maxCells, maxLeaks, leakBudget);
        _waiting = new Queue<Cell>?[Math.Max(1, Math.Min(max.X - min.X, Math.Min(max.Y - min.Y, max.Z - min.Z)) / 2 + 2)];
        _nearest = _waiting.Length;
        _starts = starts.Where(Inside).Where(c => !Solid(c)).Distinct().ToArray();
        if (_starts.Length == 0)
            State = RoomState.Covered;
        else
            Begin();
    }

    /// <summary>Is this cell air of the room? Safe to ask from anywhere once the scan is done.</summary>
    public bool InRoom(Cell c) => (_notes.Read(c) & Seen) != 0;

    private bool Inside(Cell c) => c.X >= _min.X && c.Y >= _min.Y && c.Z >= _min.Z && c.X <= _max.X && c.Y <= _max.Y && c.Z <= _max.Z;

    private bool Solid(Cell c)
    {
        ref byte note = ref _notes.At(c);
        if ((note & (IsSolid | IsFree)) == 0)
        {
            Asked++;
            note |= _solid(c) ? IsSolid : IsFree;
        }
        return (note & IsSolid) != 0;
    }

    /// <summary>How many cells from the edge of the box.</summary>
    private int FromEdge(Cell c) => Math.Min(Math.Min(Math.Min(c.X - _min.X, _max.X - c.X), Math.Min(c.Y - _min.Y, _max.Y - c.Y)), Math.Min(c.Z - _min.Z, _max.Z - c.Z));

    private void Wait(Cell c)
    {
        int at = Math.Clamp(FromEdge(c), 0, _waiting.Length - 1);
        (_waiting[at] ??= new Queue<Cell>()).Enqueue(c);
        if (at < _nearest)
            _nearest = at;
        _count++;
    }

    private Cell Next()
    {
        while (_waiting[_nearest] is not { Count: > 0 })
            _nearest++;
        _count--;
        return _waiting[_nearest]!.Dequeue();
    }

    private void Begin()
    {
        foreach (var q in _waiting)
            q?.Clear();
        (_nearest, _count) = (_waiting.Length, 0);
        Cells = 0;
        _lowest = _starts[0];
        foreach (var s in _starts)
        {
            ref byte note = ref _notes.At(s);
            if ((note & (Seen | Plug)) != 0)
                continue;
            note |= Seen;
            Count(s);
            Wait(s);
        }
    }

    private void Count(Cell c)
    {
        Cells++;
        if (c.X < _lowest.X || c.X == _lowest.X && (c.Y < _lowest.Y || c.Y == _lowest.Y && c.Z < _lowest.Z))
            _lowest = c;
    }

    /// <summary>Does up to this many cells' worth of looking. True when there is nothing left to do.</summary>
    public bool Step(int cells)
    {
        while (State == RoomState.Looking && cells-- > 0)
        {
            if (_count == 0)
            {
                State = Leaks.Count == 0 ? RoomState.Sealed : RoomState.Leaks;
                break;
            }
            var at = Next();
            for (int side = 0; side < 6; side++)
            {
                var next = at + Cell.Sides[side];
                if (!Inside(next))
                {
                    Leak(at);
                    break;
                }
                ref byte note = ref _notes.At(next);
                if ((note & (Seen | Plug)) != 0 || Solid(next))
                    continue;
                _notes.At(next) |= (byte)(Seen | HasParent | side << 4);
                Count(next);
                Wait(next);
            }
            if (State == RoomState.Looking && (Cells > _maxCells || Asked > _stopAt))
                State = Leaks.Count == 0 ? RoomState.TooLarge : RoomState.Leaks;
        }
        return State != RoomState.Looking;
    }

    /// <summary>The search got out of the box at this cell.</summary>
    private void Leak(Cell exit)
    {
        var way = new List<Cell> { exit };
        for (var c = exit; (_notes.Read(c) & HasParent) != 0 && way.Count < 100_000;)
        {
            c -= Cell.Sides[(_notes.Read(c) >> 4) & 7];
            way.Add(c);
        }
        way.Reverse();
        // The hole is the outer mouth of the passage through the hull: coming back in from outside, the first cell that
        // is walled in across at least two of the three axes.
        int hole = way.Count - 1, open = -1;
        for (int i = way.Count - 1; i >= Math.Max(0, way.Count - LookBack); i--)
            if (Passage(way[i], out open))
            {
                hole = i;
                break;
            }
        way.RemoveRange(hole + 1, way.Count - hole - 1);
        Leaks.Add(way);
        if (Leaks.Count == 1)
            _stopAt = Asked + _leakBudget;      // the others are worth only so much more looking
        if (Leaks.Count >= _maxLeaks)
        {
            State = RoomState.Leaks;
            return;
        }
        StopUp(way[^1], open);
        _notes.ClearBits(Seen | HasParent | 0x70);
        Begin();
    }

    /// <summary>
    /// Stops up a found leak in the notes, so that the next search finds another one. Across a passage: every free cell
    /// of its cross-section, three cells thick. Where there is no clear passage: a cube of 11 cells.
    /// </summary>
    private void StopUp(Cell at, int open)
    {
        if (open < 0)
        {
            for (int x = -PlugReach; x <= PlugReach; x++)
                for (int y = -PlugReach; y <= PlugReach; y++)
                    for (int z = -PlugReach; z <= PlugReach; z++)
                        _notes.At(at + new Cell(x, y, z)) |= Plug;
            return;
        }
        var along = Cell.Sides[open * 2];
        var todo = new Queue<Cell>();
        _notes.At(at) |= Plug;
        todo.Enqueue(at);
        while (todo.Count > 0)
        {
            var c = todo.Dequeue();
            _notes.At(c + along) |= Plug;
            _notes.At(c - along) |= Plug;
            for (int side = 0; side < 6; side++)
            {
                if (side / 2 == open)
                    continue;
                var next = c + Cell.Sides[side];
                if (Math.Abs(next.X - at.X) > RayReach || Math.Abs(next.Y - at.Y) > RayReach || Math.Abs(next.Z - at.Z) > RayReach || !Inside(next))
                    continue;
                if ((_notes.At(next) & Plug) != 0 || Solid(next))
                    continue;
                _notes.At(next) |= Plug;
                todo.Enqueue(next);
            }
        }
    }

    /// <summary>Is this cell in a passage: something solid on both sides along at least two axes? open: the axis that isn't, or -1.</summary>
    private bool Passage(Cell c, out int open)
    {
        int walled = 0;
        open = -1;
        for (int axis = 0; axis < 3; axis++)
            if (Hits(c, Cell.Sides[axis * 2]) && Hits(c, Cell.Sides[axis * 2 + 1]))
                walled++;
            else
                open = axis;
        if (walled == 3)
            open = -1;
        return walled >= 2;
    }

    private bool Hits(Cell c, Cell side)
    {
        var at = c + side;
        for (int n = 0; n < RayReach && Inside(at); n++, at += side)
            if (Solid(at))
                return true;
        return false;
    }
}