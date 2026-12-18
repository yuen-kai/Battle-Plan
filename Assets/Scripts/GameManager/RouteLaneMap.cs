using System.Collections.Generic;
using UnityEngine;

// Records which roster slots use each cell per axis, so a route centres where it has a corridor to itself and offsets only where it genuinely shares one.
public sealed class RouteLaneMap
{
    private readonly struct LaneKey : System.IEquatable<LaneKey>
    {
        public readonly Vector2Int Cell;
        public readonly int Axis;

        public LaneKey(Vector2Int cell, int axis)
        {
            Cell = cell;
            Axis = axis;
        }

        public bool Equals(LaneKey other) => Cell == other.Cell && Axis == other.Axis;

        public override bool Equals(object obj) => obj is LaneKey other && Equals(other);

        public override int GetHashCode() => (Cell.GetHashCode() * 397) ^ Axis;
    }

    private readonly struct Occupant : System.IComparable<Occupant>
    {
        public readonly int Slot;
        public readonly int DirectionSign;

        // Folded into the shared frame so ascending order runs the same way regardless of travel direction.
        public readonly int EntryKey;
        public readonly float EntryProgress;
        public readonly int CarriedKey;
        public readonly int ExitKey;

        // Assigned after sorting; routes that never overlap may share one.
        public readonly int Lane;

        public Occupant(
            int slot,
            int directionSign,
            int entryBias,
            float entryProgress,
            int previousEntryBias,
            int exitBias
        )
        {
            Slot = slot;
            DirectionSign = directionSign;
            EntryKey = entryBias * directionSign;
            EntryProgress = entryProgress;
            CarriedKey = previousEntryBias * directionSign;
            ExitKey = exitBias * directionSign;
            Lane = 0;
        }

        private Occupant(Occupant source, int lane)
        {
            Slot = source.Slot;
            DirectionSign = source.DirectionSign;
            EntryKey = source.EntryKey;
            EntryProgress = source.EntryProgress;
            CarriedKey = source.CarriedKey;
            ExitKey = source.ExitKey;
            Lane = lane;
        }

        public Occupant WithLane(int lane) => new(this, lane);

        public int CompareTo(Occupant other)
        {
            // Entry side decides first: joining any other lane means crossing everyone already in the corridor.
            int byEntry = EntryKey.CompareTo(other.EntryKey);
            if (byEntry != 0)
                return byEntry;

            // Merged from the same side, so the earlier arrival sits furthest from it. Routes starting inside the corridor are placed by exit instead.
            if (EntryKey != 0)
            {
                int byProgress = EntryProgress.CompareTo(other.EntryProgress);
                if (byProgress != 0)
                {
                    // The comparison flips with the entry side.
                    return EntryKey > 0 ? byProgress : -byProgress;
                }
            }

            // Identical approach: keep arrival order so routes rounding the same corner don't swap.
            int byCarried = CarriedKey.CompareTo(other.CarriedKey);
            if (byCarried != 0)
                return byCarried;

            int byExit = ExitKey.CompareTo(other.ExitKey);
            return byExit != 0 ? byExit : Slot.CompareTo(other.Slot);
        }
    }

    // Kept because lanes cannot be resolved until every route is known.
    private readonly List<int> routeSlots = new();
    private readonly List<List<Vector3>> routeCells = new();
    private readonly Stack<List<Vector3>> cellPool = new();

    // Narrowing views: every route using a step; every route touching a cell on an axis; and only lane holders, which the contention checks read.
    private readonly Dictionary<LaneKey, List<int>> edges = new();
    private readonly Dictionary<LaneKey, List<int>> cellUsers = new();
    private readonly Dictionary<LaneKey, List<int>> laneHolders = new();
    private readonly Stack<List<int>> slotListPool = new();

    // Cells a corner overruns into; they need sharing out even though no step is shared there.
    private readonly HashSet<LaneKey> forcedCells = new();

    private readonly Dictionary<LaneKey, List<Occupant>> occupants = new();
    private readonly Stack<List<Occupant>> occupantPool = new();
    private readonly Dictionary<LaneKey, List<Vector2>> runExtents = new();
    private readonly Stack<List<Vector2>> extentPool = new();

    private const float ExtentTouchTolerance = 1e-3f;
    private bool needsRebuild;

    public void Clear()
    {
        ReleaseOccupants();
        ReleaseCellLists();

        for (int i = 0; i < routeCells.Count; i++)
        {
            routeCells[i].Clear();
            cellPool.Push(routeCells[i]);
        }
        routeCells.Clear();
        routeSlots.Clear();
        needsRebuild = false;
    }

    // Lanes resolve lazily once every route is known. Plans under two cells hold position and push no one aside.
    public void AddRoute(int rosterSlot, IReadOnlyList<Vector3> cells)
    {
        if (cells == null || cells.Count < 2)
            return;

        List<Vector3> copy = cellPool.Count > 0 ? cellPool.Pop() : new List<Vector3>();
        copy.Clear();
        for (int i = 0; i < cells.Count; i++)
            copy.Add(cells[i]);

        routeSlots.Add(rosterSlot);
        routeCells.Add(copy);
        needsRebuild = true;
    }

    // Four ordered stages: record occupancy, place shared steps, find corner overruns, fold disjoint routes onto shared lanes.
    private void Rebuild()
    {
        needsRebuild = false;
        ReleaseOccupants();
        ReleaseCellLists();

        // Sharing is a property of the step between cells; runs that only meet at one cell cover disjoint stretches.
        for (int r = 0; r < routeCells.Count; r++)
        {
            List<Vector3> cells = routeCells[r];
            for (int i = 0; i < cells.Count - 1; i++)
            {
                int axis = PlanPathStyle.GetAxis(cells[i], cells[i + 1]);
                AddSlot(edges, GetEdgeKey(cells[i], cells[i + 1]), routeSlots[r]);
                AddSlot(cellUsers, GetCellKey(cells[i], axis), routeSlots[r]);
                AddSlot(cellUsers, GetCellKey(cells[i + 1], axis), routeSlots[r]);
            }
        }

        // Shared steps first: the overrun tests need those lanes settled.
        RegisterSteps(false);
        FindOverrunCells();

        ReleaseOccupants();
        RegisterSteps(true);

        // Overruns are now known, so extents can be measured and disjoint routes folded together.
        CacheRunExtents();
        AssignLanes(false);
    }

    private void FindOverrunCells()
    {
        forcedCells.Clear();
        for (int r = 0; r < routeCells.Count; r++)
        {
            List<Vector3> cells = routeCells[r];
            for (int i = 0; i < cells.Count - 1; i++)
            {
                if (IsSharedStep(cells[i], cells[i + 1]))
                    continue;

                int axis = PlanPathStyle.GetAxis(cells[i], cells[i + 1]);

                // A run pushed back into its start cell, or carried past its end cell, reaches ground it holds no lane for.
                if (NeedsRoomAtRunStart(cells, i, routeSlots[r]))
                    forcedCells.Add(GetCellKey(cells[i], axis));

                int runEnd = PlanPathStyle.GetRunEndIndex(cells, i);
                if (runEnd == i + 1 && OverrunsRunEnd(cells, runEnd, routeSlots[r], axis))
                    forcedCells.Add(GetCellKey(cells[runEnd], axis));
            }
        }
    }

    private void ReleaseOccupants()
    {
        foreach (KeyValuePair<LaneKey, List<Occupant>> entry in occupants)
        {
            entry.Value.Clear();
            occupantPool.Push(entry.Value);
        }
        occupants.Clear();
    }

    private void RegisterSteps(bool applyForcedCells)
    {
        foreach (KeyValuePair<LaneKey, List<int>> entry in laneHolders)
        {
            entry.Value.Clear();
            slotListPool.Push(entry.Value);
        }
        laneHolders.Clear();

        for (int r = 0; r < routeCells.Count; r++)
        {
            List<Vector3> cells = routeCells[r];
            for (int i = 0; i < cells.Count - 1; i++)
            {
                if (!ShouldRegisterStep(r, i, applyForcedCells))
                    continue;

                int axis = PlanPathStyle.GetAxis(cells[i], cells[i + 1]);
                AddSlot(laneHolders, GetCellKey(cells[i], axis), routeSlots[r]);
                AddSlot(laneHolders, GetCellKey(cells[i + 1], axis), routeSlots[r]);
            }
        }

        for (int r = 0; r < routeCells.Count; r++)
        {
            List<Vector3> cells = routeCells[r];
            int rosterSlot = routeSlots[r];
            for (int i = 0; i < cells.Count - 1; i++)
            {
                if (!ShouldRegisterStep(r, i, applyForcedCells))
                    continue;

                int axis = PlanPathStyle.GetAxis(cells[i], cells[i + 1]);
                int sign = PlanPathStyle.GetDirectionSign(cells[i], cells[i + 1]);

                // Joining or leaving only pins a lane where someone else is alongside at that cell.
                int runStart = PlanPathStyle.GetRunStartIndex(cells, i);
                int runEnd = PlanPathStyle.GetRunEndIndex(cells, i);
                int entryBias = IsContested(cells[runStart], axis, rosterSlot)
                    ? PlanPathStyle.GetEntryBias(cells, i)
                    : 0;
                int exitBias = IsContested(cells[runEnd], axis, rosterSlot)
                    ? PlanPathStyle.GetExitBias(cells, i)
                    : 0;

                // All constant along a run, so every step in it agrees on one lane.
                int carried = PlanPathStyle.GetPreviousEntryBias(cells, i);
                float entry = PlanPathStyle.GetRunEntryProgress(cells, i);
                Register(cells[i], axis, rosterSlot, sign, entryBias, entry, carried, exitBias);
                Register(cells[i + 1], axis, rosterSlot, sign, entryBias, entry, carried, exitBias);
            }
        }

        AssignLanes(true);
    }

    private bool ShouldRegisterStep(int routeIndex, int stepIndex, bool applyForcedCells)
    {
        List<Vector3> cells = routeCells[routeIndex];
        if (IsSharedStep(cells[stepIndex], cells[stepIndex + 1]))
            return true;
        if (!applyForcedCells)
            return false;

        // Once a cell is shared out, every route through it on that axis needs a lane to order the overrun against.
        int axis = PlanPathStyle.GetAxis(cells[stepIndex], cells[stepIndex + 1]);
        return forcedCells.Contains(GetCellKey(cells[stepIndex], axis))
            || forcedCells.Contains(GetCellKey(cells[stepIndex + 1], axis));
    }

    private bool OverrunsRunEnd(List<Vector3> cells, int cellIndex, int rosterSlot, int axis)
    {
        if (cellIndex <= 0 || cellIndex >= cells.Count - 1)
            return false;
        if (!HasOtherUser(cells[cellIndex], axis, rosterSlot))
            return false;

        int outgoingAxis = PlanPathStyle.GetAxis(cells[cellIndex], cells[cellIndex + 1]);
        float outgoing = GetPlacementCore(rosterSlot, cells[cellIndex], outgoingAxis).Offset;
        return PlanPathStyle.GetRunEndShift(cells, cellIndex, outgoing) > 1e-4f;
    }

    private bool HasOtherUser(Vector3 cell, int axis, int rosterSlot)
    {
        if (!cellUsers.TryGetValue(GetCellKey(cell, axis), out List<int> slots))
            return false;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] != rosterSlot)
                return true;
        }
        return false;
    }

    private static LaneKey GetCellKey(Vector3 cell, int axis)
    {
        return new LaneKey(GridSystem.ConvertToGridCoords(cell), axis);
    }

    // Keyed by the lower cell along the axis, so both directions agree.
    private static LaneKey GetEdgeKey(Vector3 from, Vector3 to)
    {
        int axis = PlanPathStyle.GetAxis(from, to);
        Vector2Int a = GridSystem.ConvertToGridCoords(from);
        Vector2Int b = GridSystem.ConvertToGridCoords(to);
        Vector2Int lower =
            axis == PlanPathStyle.AxisX
                ? new Vector2Int(Mathf.Min(a.x, b.x), a.y)
                : new Vector2Int(a.x, Mathf.Min(a.y, b.y));
        return new LaneKey(lower, axis);
    }

    private void AddSlot(Dictionary<LaneKey, List<int>> map, LaneKey key, int rosterSlot)
    {
        if (!map.TryGetValue(key, out List<int> slots))
        {
            slots = slotListPool.Count > 0 ? slotListPool.Pop() : new List<int>();
            map[key] = slots;
        }
        if (!slots.Contains(rosterSlot))
            slots.Add(rosterSlot);
    }

    private bool IsSharedStep(Vector3 from, Vector3 to)
    {
        return edges.TryGetValue(GetEdgeKey(from, to), out List<int> slots) && slots.Count > 1;
    }

    // A turn pushes a run back into its start cell, so runs leaving one cell in opposite directions overlap there and must make room; converging runs are pulled back and need none.
    private bool NeedsRoomAtRunStart(List<Vector3> cells, int stepIndex, int rosterSlot)
    {
        if (stepIndex == 0 || stepIndex != PlanPathStyle.GetRunStartIndex(cells, stepIndex))
            return false;

        int axis = PlanPathStyle.GetAxis(cells[stepIndex], cells[stepIndex + 1]);
        if (!HasOtherUser(cells[stepIndex], axis, rosterSlot))
            return false;

        // Only a backward-pushed corner reaches far enough; forcing room for a forward one would jog the route sideways for one cell.
        int incomingAxis = PlanPathStyle.GetAxis(cells[stepIndex - 1], cells[stepIndex]);
        float incoming = GetPlacementCore(rosterSlot, cells[stepIndex], incomingAxis).Offset;
        return PlanPathStyle.GetRunStartShift(cells, stepIndex, incoming) < -1e-4f;
    }

    private bool IsContested(Vector3 cell, int axis, int rosterSlot)
    {
        if (!laneHolders.TryGetValue(GetCellKey(cell, axis), out List<int> slots))
            return false;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] == rosterSlot)
                continue;

            // A route ending here has no line past this cell, so it must not pin a lane.
            if (IsRouteEndCell(slots[i], cell))
                continue;

            return true;
        }
        return false;
    }

    private bool IsRouteEndCell(int rosterSlot, Vector3 cell)
    {
        Vector2Int target = GridSystem.ConvertToGridCoords(cell);
        for (int r = 0; r < routeSlots.Count; r++)
        {
            if (routeSlots[r] != rosterSlot)
                continue;

            List<Vector3> cells = routeCells[r];
            return GridSystem.ConvertToGridCoords(cells[cells.Count - 1]) == target;
        }
        return false;
    }

    private void ReleaseCellLists()
    {
        ReleaseSlotLists(laneHolders);
        ReleaseSlotLists(edges);
        ReleaseSlotLists(cellUsers);

        foreach (KeyValuePair<LaneKey, List<Vector2>> entry in runExtents)
        {
            entry.Value.Clear();
            extentPool.Push(entry.Value);
        }
        runExtents.Clear();
    }

    private void ReleaseSlotLists(Dictionary<LaneKey, List<int>> map)
    {
        foreach (KeyValuePair<LaneKey, List<int>> entry in map)
        {
            entry.Value.Clear();
            slotListPool.Push(entry.Value);
        }
        map.Clear();
    }

    private void Register(
        Vector3 cell,
        int axis,
        int rosterSlot,
        int directionSign,
        int entryBias,
        float entryProgress,
        int previousEntryBias,
        int exitBias
    )
    {
        LaneKey key = new(GridSystem.ConvertToGridCoords(cell), axis);
        if (!occupants.TryGetValue(key, out List<Occupant> slots))
        {
            slots = occupantPool.Count > 0 ? occupantPool.Pop() : new List<Occupant>();
            occupants[key] = slots;
        }

        Occupant occupant = new(
            rosterSlot,
            directionSign,
            entryBias,
            entryProgress,
            previousEntryBias,
            exitBias
        );
        int index = slots.BinarySearch(occupant);
        if (index < 0)
            slots.Insert(~index, occupant);
    }

    // Routes travelling against the reference direction read the slot order backwards, so each keeps its own side.
    public bool TryGetLane(
        int rosterSlot,
        Vector3 cell,
        int axis,
        out int laneIndex,
        out int laneCount
    )
    {
        if (needsRebuild)
            Rebuild();

        return TryGetLaneCore(rosterSlot, cell, axis, out laneIndex, out laneCount);
    }

    private bool TryGetLaneCore(
        int rosterSlot,
        Vector3 cell,
        int axis,
        out int laneIndex,
        out int laneCount
    )
    {
        laneIndex = 0;
        laneCount = 1;
        LaneKey key = new(GridSystem.ConvertToGridCoords(cell), axis);
        if (!occupants.TryGetValue(key, out List<Occupant> slots))
            return false;

        int position = -1;
        int span = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            span = Mathf.Max(span, slots[i].Lane + 1);
            if (slots[i].Slot == rosterSlot)
                position = i;
        }
        if (position < 0)
            return false;

        laneCount = Mathf.Max(1, span);
        laneIndex =
            slots[position].DirectionSign >= 0
                ? slots[position].Lane
                : laneCount - 1 - slots[position].Lane;
        return true;
    }

    // Lanes are shared unless drawn extents along this axis overlap; structural shortcuts fail because corner overruns and terminating routes can still collide.
    private void AssignLanes(bool oneLaneEach)
    {
        foreach (KeyValuePair<LaneKey, List<Occupant>> entry in occupants)
        {
            List<Occupant> slots = entry.Value;
            List<Vector2> spans = null;
            if (!oneLaneEach)
                runExtents.TryGetValue(entry.Key, out spans);

            for (int i = 0; i < slots.Count; i++)
            {
                int lane = 0;
                bool clash = true;
                while (clash)
                {
                    clash = false;
                    for (int j = 0; j < i; j++)
                    {
                        if (slots[j].Lane != lane)
                            continue;
                        if (!RunsAlongside(entry.Key, spans, i, j, oneLaneEach))
                            continue;

                        lane++;
                        clash = true;
                        break;
                    }
                }
                slots[i] = slots[i].WithLane(lane);
            }
        }
    }

    private bool RunsAlongside(LaneKey key, List<Vector2> spans, int first, int second, bool oneLaneEach)
    {
        if (oneLaneEach || spans == null || first >= spans.Count || second >= spans.Count)
            return true;

        // Only corner overruns reach this set, where extents are not trustworthy.
        if (forcedCells.Contains(key))
            return true;

        Vector2 a = spans[first];
        Vector2 b = spans[second];
        return Mathf.Min(a.y, b.y) - Mathf.Max(a.x, b.x) > ExtentTouchTolerance;
    }

    // Uses the one-lane-each offsets so extents, corner overruns included, are settled before the relaxed pass.
    private void CacheRunExtents()
    {
        foreach (KeyValuePair<LaneKey, List<Vector2>> entry in runExtents)
        {
            entry.Value.Clear();
            extentPool.Push(entry.Value);
        }
        runExtents.Clear();

        foreach (KeyValuePair<LaneKey, List<Occupant>> entry in occupants)
        {
            List<Vector2> spans = extentPool.Count > 0 ? extentPool.Pop() : new List<Vector2>();
            List<Occupant> slots = entry.Value;
            for (int i = 0; i < slots.Count; i++)
                spans.Add(GetRunExtent(slots[i].Slot, entry.Key));

            runExtents[entry.Key] = spans;
        }
    }

    private Vector2 GetRunExtent(int rosterSlot, LaneKey key)
    {
        for (int r = 0; r < routeSlots.Count; r++)
        {
            if (routeSlots[r] != rosterSlot)
                continue;

            List<Vector3> cells = routeCells[r];
            for (int i = 0; i < cells.Count - 1; i++)
            {
                if (PlanPathStyle.GetAxis(cells[i], cells[i + 1]) != key.Axis)
                    continue;
                if (
                    GridSystem.ConvertToGridCoords(cells[i]) != key.Cell
                    && GridSystem.ConvertToGridCoords(cells[i + 1]) != key.Cell
                )
                {
                    continue;
                }

                int start = PlanPathStyle.GetRunStartIndex(cells, i);
                int end = PlanPathStyle.GetRunEndIndex(cells, i);
                float from = GetRunEdgeCoordinate(cells, start, rosterSlot, key.Axis, true);
                float to = GetRunEdgeCoordinate(cells, end, rosterSlot, key.Axis, false);
                return new Vector2(Mathf.Min(from, to), Mathf.Max(from, to));
            }
        }
        return new Vector2(float.MinValue, float.MaxValue);
    }

    // A turn places the corner at the joining corridor's offset along this axis, so the run can reach past its turn cell.
    private float GetRunEdgeCoordinate(
        List<Vector3> cells,
        int cellIndex,
        int rosterSlot,
        int axis,
        bool isStart
    )
    {
        Vector3 cell = cells[cellIndex];
        float coordinate = axis == PlanPathStyle.AxisX ? cell.x : cell.z;

        int neighbour = isStart ? cellIndex - 1 : cellIndex + 1;
        if (neighbour < 0 || neighbour >= cells.Count)
            return coordinate;

        Vector3 perpendicular = isStart
            ? PlanPathStyle.GetPerpendicular(cells[neighbour], cell)
            : PlanPathStyle.GetPerpendicular(cell, cells[neighbour]);
        int turnAxis = isStart
            ? PlanPathStyle.GetAxis(cells[neighbour], cell)
            : PlanPathStyle.GetAxis(cell, cells[neighbour]);
        float offset = GetPlacementCore(rosterSlot, cell, turnAxis).Offset;

        return coordinate
            + (axis == PlanPathStyle.AxisX ? perpendicular.x : perpendicular.z) * offset;
    }

    // Zero when the slot has that corridor to itself.
    public float GetLaneOffset(int rosterSlot, Vector3 cell, int axis)
    {
        return GetPlacement(rosterSlot, cell, axis).Offset;
    }

    // Includes how many routes share the cell, which decides where a lane change sits.
    public LanePlacement GetPlacement(int rosterSlot, Vector3 cell, int axis)
    {
        if (needsRebuild)
            Rebuild();

        return GetPlacementCore(rosterSlot, cell, axis);
    }

    private LanePlacement GetPlacementCore(int rosterSlot, Vector3 cell, int axis)
    {
        if (
            !TryGetLaneCore(rosterSlot, cell, axis, out int laneIndex, out int laneCount)
            || laneCount <= 1
        )
        {
            return new LanePlacement(0f, 1);
        }

        return new LanePlacement(
            (laneIndex - (laneCount - 1) * 0.5f) * PlanPathStyle.LaneSpacing,
            laneCount
        );
    }
}
