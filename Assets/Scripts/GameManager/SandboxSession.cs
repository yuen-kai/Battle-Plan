using System.Collections.Generic;
using UnityEngine;

// Slots are dense (0..Count-1): a slot is a fielded unit, never an empty roster position.
public sealed class SandboxCrew
{
    public readonly List<int> unitIndices = new();
    public readonly List<Vector2Int> cells = new();
    public bool immortal;

    public int Count => unitIndices.Count;

    public bool HasSlot(int slot) => slot >= 0 && slot < Count;
}

// A loaded round's per-unit state; health of zero or less is full health, and null cells hold.
public sealed class SandboxUnitState
{
    public float health;
    public int cooldownRounds;
    public bool ability;
    public List<Vector2Int> orderCells;
    public List<Vector2Int> diveCells;
}

// The sandbox player is always the loopback host, so this is read statically rather than replicated.
public static class SandboxSession
{
    // Must not exceed the roster size, which ConfigureTeam, RosterRules and the HUD card strips assume.
    public const int MaxUnitsPerTeam = RosterRules.UnitsPerPlayer;

    public const int DefaultUnitIndex = 4;

    public const float PlanningSeconds = 3600f;

    public const MapId BoardMapId = MapId.ConcourseCompact;

    private const int HostRow = 2;
    private const int OpponentRow = 5;

    private static readonly int[] PreferredColumns = { 5, 4, 6, 2, 8 };

    private static readonly SandboxCrew[] crews = { new(), new() };

    private static readonly HashSet<Vector2Int> walls = new(BoardMap.Walls);

    private static PathsDict pendingEnemyPlan;
    private static PathsDict pendingEnemyDodge;
    private static List<SandboxUnitState>[] loadedUnitStates;
    private static bool loadedRoundResumesDodge;
    private static PathsDict loadedOrders;
    private static PathsDict loadedDives;

    public static bool IsActive { get; private set; }

    public static bool FogOfWar { get; set; }

    // Prevents a scene re-enable from starting a second loopback host.
    public static bool HostStartRequested { get; set; }

    public static bool BoardEditActive { get; set; }

    // Picks board-edit mode's tool: tapping cover in and out instead of dragging units.
    public static bool WallEditActive { get; set; }

    // A unit dragged mid-route would be pulled two ways, and the dodge window needs the pointer for its own drag.
    public static bool IsBoardEditLive =>
        IsActive
        && BoardEditActive
        && (
            GameLoop.currentPhase == GameLoop.Phase.Planning
            || GameLoop.currentPhase == GameLoop.Phase.Idle
        );

    public static MapDefinition BoardMap => MapCatalog.ById(BoardMapId);

    public static IEnumerable<Vector2Int> Walls => walls;

    public static bool WallsMatchMap => walls.SetEquals(BoardMap.Walls);

    public static SandboxCrew Crew(int teamIndex)
    {
        return crews[Mathf.Clamp(teamIndex, 0, crews.Length - 1)];
    }

    public static void Begin()
    {
        IsActive = true;
        HostStartRequested = false;
        BoardEditActive = false;
        WallEditActive = false;
        pendingEnemyPlan = null;
        pendingEnemyDodge = null;
        loadedUnitStates = null;
        loadedOrders = null;
        loadedDives = null;

        for (int teamIndex = 0; teamIndex < crews.Length; teamIndex++)
        {
            if (crews[teamIndex].Count == 0)
                ResetCrew(teamIndex);
        }

        BotFrozenUnits.SetTeamFrozen(GameLoop.OpponentTeamIndex, true);
    }

    public static void End()
    {
        IsActive = false;
        HostStartRequested = false;
        BoardEditActive = false;
        WallEditActive = false;
        pendingEnemyPlan = null;
        pendingEnemyDodge = null;
        loadedUnitStates = null;
        loadedOrders = null;
        loadedDives = null;
        BotFrozenUnits.ClearAll();
    }

    public static void ResetCrew(int teamIndex)
    {
        SandboxCrew crew = Crew(teamIndex);
        crew.unitIndices.Clear();
        crew.cells.Clear();
        crew.immortal = false;
        TryAddUnit(teamIndex, DefaultUnitIndex);
    }

    public static void ResetAllCrews()
    {
        for (int teamIndex = 0; teamIndex < crews.Length; teamIndex++)
            ResetCrew(teamIndex);
    }

    public static bool TryAddUnit(int teamIndex, int catalogIndex)
    {
        SandboxCrew crew = Crew(teamIndex);
        if (crew.Count >= MaxUnitsPerTeam || catalogIndex < 0)
            return false;
        if (!TryFindFreeCell(teamIndex, out Vector2Int cell))
            return false;

        crew.unitIndices.Add(catalogIndex);
        crew.cells.Add(cell);
        return true;
    }

    // A crew never empties: the round loop would resolve an empty side as a finished match.
    public static bool RemoveUnit(int teamIndex, int slot)
    {
        SandboxCrew crew = Crew(teamIndex);
        if (!crew.HasSlot(slot) || crew.Count <= 1)
            return false;

        crew.unitIndices.RemoveAt(slot);
        crew.cells.RemoveAt(slot);
        return true;
    }

    public static bool ReplaceUnit(int teamIndex, int slot, int catalogIndex)
    {
        SandboxCrew crew = Crew(teamIndex);
        if (!crew.HasSlot(slot) || catalogIndex < 0)
            return false;

        crew.unitIndices[slot] = catalogIndex;
        return true;
    }

    public static bool TryMoveUnit(int teamIndex, int slot, Vector2Int cell)
    {
        SandboxCrew crew = Crew(teamIndex);
        if (!crew.HasSlot(slot) || !IsCellPlaceable(cell))
            return false;
        if (!IsCellFree(cell, teamIndex, slot))
            return false;

        crew.cells[slot] = cell;
        return true;
    }

    public static int UnitsForTeam(int teamIndex)
    {
        return Mathf.Max(1, Crew(teamIndex).Count);
    }

    public static bool IsImmortal(int teamIndex)
    {
        return IsActive && teamIndex >= 0 && teamIndex < crews.Length && crews[teamIndex].immortal;
    }

    public static bool IsCellPlaceable(Vector2Int cell)
    {
        return GridSystem.IsCellInBounds(cell) && !walls.Contains(cell);
    }

    // A unit's square stays open, or a rebuild would stand it inside cover.
    public static bool TryToggleWall(Vector2Int cell)
    {
        if (walls.Remove(cell))
            return true;
        if (!GridSystem.IsCellInBounds(cell) || !IsCellFree(cell))
            return false;

        walls.Add(cell);
        return true;
    }

    public static void ResetWalls()
    {
        walls.Clear();
        walls.UnionWith(BoardMap.Walls);
    }

    public static void ClearWalls()
    {
        walls.Clear();
    }

    public static bool WallsMatch(MapDefinition map) => walls.SetEquals(map.Walls);

    // A unit standing on one of the map's walls is moved to the nearest open square.
    public static void SetMapWalls(MapDefinition map)
    {
        SetWalls(map.Walls);
        for (int teamIndex = 0; teamIndex < crews.Length; teamIndex++)
        {
            SandboxCrew crew = crews[teamIndex];
            for (int slot = 0; slot < crew.Count; slot++)
            {
                if (walls.Contains(crew.cells[slot]) && TryFindNearestFreeCell(crew.cells[slot], out Vector2Int cell))
                    crew.cells[slot] = cell;
            }
        }
    }

    private static bool TryFindNearestFreeCell(Vector2Int origin, out Vector2Int nearest)
    {
        nearest = default;
        int bestDistance = int.MaxValue;
        for (int row = 0; row < GridSystem.RowCount; row++)
        {
            for (int column = 0; column < GridSystem.ColumnCount; column++)
            {
                Vector2Int cell = new(column, row);
                int distance = Mathf.Abs(cell.x - origin.x) + Mathf.Abs(cell.y - origin.y);
                if (distance >= bestDistance || !IsCellPlaceable(cell) || !IsCellFree(cell))
                    continue;
                nearest = cell;
                bestDistance = distance;
            }
        }
        return bestDistance != int.MaxValue;
    }

    public static void SetWalls(IEnumerable<Vector2Int> cells)
    {
        walls.Clear();
        foreach (Vector2Int cell in cells)
        {
            if (GridSystem.IsCellInBounds(cell))
                walls.Add(cell);
        }
    }

    public static bool IsCellFree(Vector2Int cell, int exceptTeamIndex = -1, int exceptSlot = -1)
    {
        for (int teamIndex = 0; teamIndex < crews.Length; teamIndex++)
        {
            SandboxCrew crew = crews[teamIndex];
            for (int slot = 0; slot < crew.Count; slot++)
            {
                if (teamIndex == exceptTeamIndex && slot == exceptSlot)
                    continue;
                if (crew.cells[slot] == cell)
                    return false;
            }
        }
        return true;
    }

    public static bool TryFindFreeCell(int teamIndex, out Vector2Int cell)
    {
        int row = teamIndex == GameLoop.OpponentTeamIndex ? OpponentRow : HostRow;
        foreach (int column in PreferredColumns)
        {
            cell = new Vector2Int(column, row);
            if (IsCellPlaceable(cell) && IsCellFree(cell))
                return true;
        }

        for (int rowOffset = 0; rowOffset < GridSystem.RowCount; rowOffset++)
        {
            foreach (int candidateRow in RowsAtOffset(row, rowOffset))
            {
                for (int column = 0; column < GridSystem.ColumnCount; column++)
                {
                    cell = new Vector2Int(column, candidateRow);
                    if (IsCellPlaceable(cell) && IsCellFree(cell))
                        return true;
                }
            }
        }

        cell = default;
        return false;
    }

    private static IEnumerable<int> RowsAtOffset(int row, int offset)
    {
        if (offset == 0)
        {
            yield return row;
            yield break;
        }
        if (row - offset >= 0)
            yield return row - offset;
        if (row + offset < GridSystem.RowCount)
            yield return row + offset;
    }

    // Only fielded slots are read; the tail repeats the first pick to fill the expected shape. Restricted
    // picks pass through unsubstituted because GameLoop.SetupUnitsAndCards skips eligibility for sandbox boards.
    public static int[] BuildRoster(int teamIndex)
    {
        SandboxCrew crew = Crew(teamIndex);
        int[] roster = new int[RosterRules.UnitsPerPlayer];
        for (int slot = 0; slot < roster.Length; slot++)
        {
            roster[slot] = crew.HasSlot(slot)
                ? crew.unitIndices[slot]
                : (crew.Count > 0 ? crew.unitIndices[0] : DefaultUnitIndex);
        }
        return roster;
    }

    public static List<Vector2Int[]> CreateSpawnLayout()
    {
        List<Vector2Int[]> layout = new(GameLoop.TeamCount);
        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            SandboxCrew crew = Crew(teamIndex);
            Vector2Int[] cells = new Vector2Int[UnitsForTeam(teamIndex)];
            for (int slot = 0; slot < cells.Length; slot++)
            {
                cells[slot] = crew.HasSlot(slot)
                    ? crew.cells[slot]
                    : new Vector2Int(
                        PreferredColumns[slot % PreferredColumns.Length],
                        teamIndex == GameLoop.OpponentTeamIndex ? OpponentRow : HostRow
                    );
            }
            layout.Add(cells);
        }
        return layout;
    }

    public static MatchOptions BuildMatchOptions()
    {
        return new MatchOptions
        {
            gameMode = GameMode.Elimination,
            opponentType = OpponentType.AI,
            fogOfWar = FogOfWar,
            mapId = BoardMapId,
        }.Sanitized();
    }

    // Indexed by team, then roster slot; GameLoop applies it when the rebuilt board's first planning opens.
    // A round that resumes its dodge window commits the orders at once and opens the window with the dives drawn.
    public static void SetLoadedUnitStates(List<SandboxUnitState>[] states, bool resumesDodge)
    {
        loadedUnitStates = states;
        loadedRoundResumesDodge = resumesDodge;
    }

    public static List<SandboxUnitState>[] TakeLoadedUnitStates(out bool resumesDodge)
    {
        List<SandboxUnitState>[] states = loadedUnitStates;
        resumesDodge = loadedRoundResumesDodge;
        loadedUnitStates = null;
        loadedRoundResumesDodge = false;
        return states;
    }

    public static void SetLoadedDives(PathsDict dives)
    {
        loadedDives = dives;
    }

    public static PathsDict TakeLoadedDives()
    {
        PathsDict dives = loadedDives;
        loadedDives = null;
        return dives;
    }

    public static void SetLoadedOrders(PathsDict orders)
    {
        loadedOrders = orders;
    }

    public static PathsDict TakeLoadedOrders()
    {
        PathsDict orders = loadedOrders;
        loadedOrders = null;
        return orders;
    }

    // Held here rather than sent over the wire: the submit RPC only accepts the sender's own team.
    public static void SetPendingEnemyPlan(PathsDict plan)
    {
        pendingEnemyPlan = plan;
    }

    public static PathsDict ConsumeEnemyPlan()
    {
        PathsDict plan = pendingEnemyPlan;
        pendingEnemyPlan = null;
        return plan ?? new PathsDict();
    }

    // Held apart from orders: dives are accepted by a different server path in a different phase.
    public static void SetPendingEnemyDodge(PathsDict dives)
    {
        pendingEnemyDodge = dives;
    }

    public static PathsDict ConsumeEnemyDodge()
    {
        PathsDict dives = pendingEnemyDodge;
        pendingEnemyDodge = null;
        return dives ?? new PathsDict();
    }
}
