using System.Collections.Generic;
using UnityEngine;

public enum MapId : byte
{
    Concourse = 0,
    ConcourseOblique = 1,
    Bastion = 2,
    Foundry = 3,
    Causeway = 4,
    Gully = 5,
    Mesa = 6,
    ConcourseCompact = 7,
}

/// <summary>
/// One board: its grid, blockout, objective, and where crews deploy. Cell size and camera seats are
/// shared, so a map is pure data and adding one costs no scene or prefab work. The grid is the
/// layout's own size (15x10 for every board but Mesa). A board may mark cells as void; those are off
/// the board for every rule, and the camera frames only the playable cells.
///
/// Layouts are authored as ASCII rather than coordinate lists because the design plan
/// (<c>docs/design/MapPlan.md</c>) carries the same pictures — a drift between plan and code is
/// visible at a glance instead of hiding in eighteen <c>Vector2Int</c> constructors.
/// </summary>
public sealed class MapDefinition
{
    /// <summary>Central 3x4 objective shared by every current board.</summary>
    public static readonly HashSet<Vector2Int> CentralHill = BuildCentralHill();

    public const int StandardColumnCount = 15;
    public const int StandardRowCount = 10;

    public readonly MapId Id;
    public readonly string DisplayName;
    public readonly string Caption;
    public readonly HashSet<Vector2Int> Walls;
    public readonly HashSet<Vector2Int> HillCells;
    public readonly RectInt PlayableCells;
    public readonly int ColumnCount;
    public readonly int RowCount;

    /// <summary>
    /// A tall board that keeps its orientation on a sideways phone: the camera fits its width and the
    /// player scrolls along it, instead of the seat turning to lay it across the screen.
    /// </summary>
    public readonly bool ScrollsInLandscape;

    /// <summary>
    /// Columns the host crew spreads across on its back rank, opponent mirrored. Null keeps the
    /// historical behaviour: the widest inset band the unit count allows.
    /// </summary>
    public readonly Vector2Int? HostDeploymentColumns;

    public MapDefinition(
        MapId id,
        string displayName,
        string caption,
        string[] layout,
        Vector2Int? hostDeploymentColumns = null,
        HashSet<Vector2Int> hillCells = null,
        bool scrollsInLandscape = false
    )
    {
        Id = id;
        DisplayName = displayName;
        Caption = caption;
        Walls = ParseLayout(layout, out PlayableCells, out ColumnCount, out RowCount);
        HillCells = hillCells ?? CentralHill;
        HostDeploymentColumns = hostDeploymentColumns;
        ScrollsInLandscape = scrollsInLandscape;
    }

    private MapDefinition(
        MapId id,
        string displayName,
        string caption,
        HashSet<Vector2Int> walls,
        HashSet<Vector2Int> hillCells,
        Vector2Int? hostDeploymentColumns,
        RectInt playableCells,
        int columnCount,
        int rowCount,
        bool scrollsInLandscape
    )
    {
        Id = id;
        DisplayName = displayName;
        Caption = caption;
        Walls = walls;
        HillCells = hillCells ?? CentralHill;
        HostDeploymentColumns = hostDeploymentColumns;
        PlayableCells = playableCells;
        ColumnCount = columnCount;
        RowCount = rowCount;
        ScrollsInLandscape = scrollsInLandscape;
    }

    public static RectInt FullGrid => new(0, 0, StandardColumnCount, StandardRowCount);

    /// <summary>Taller than it is wide on screen, so it suits a phone held upright.</summary>
    public bool IsPortrait => PlayableCells.width < PlayableCells.height;

    public bool IsPlayable(Vector2Int cell) => PlayableCells.Contains(cell);

    /// <summary>
    /// An off-catalog board built from an explicit wall set, for tests and tools that need to
    /// isolate behaviour against geometry no shipped map has. It borrows the fallback's id by
    /// default, so it is never something a peer can select or a lobby can list. A caller mid-match
    /// (e.g. cloning the live board to make a wall destructible) can pass the real id through so
    /// anything that later keys off it still names the map actually being played.
    /// </summary>
    public static MapDefinition Scratch(
        IEnumerable<Vector2Int> walls,
        HashSet<Vector2Int> hillCells = null,
        Vector2Int? hostDeploymentColumns = null,
        MapId id = MapId.Concourse
    )
    {
        return new MapDefinition(
            id,
            "Scratch board",
            "Ad-hoc geometry",
            new HashSet<Vector2Int>(walls ?? System.Array.Empty<Vector2Int>()),
            hillCells,
            hostDeploymentColumns,
            FullGrid,
            StandardColumnCount,
            StandardRowCount,
            false
        );
    }

    /// <summary>This board with a different wall set, keeping its id, grid, objective and deployment.</summary>
    public MapDefinition WithWalls(IEnumerable<Vector2Int> walls)
    {
        return new MapDefinition(
            Id,
            DisplayName,
            Caption,
            new HashSet<Vector2Int>(walls),
            HillCells,
            HostDeploymentColumns,
            PlayableCells,
            ColumnCount,
            RowCount,
            ScrollsInLandscape
        );
    }

    /// <summary>
    /// Rows are given top-down so the literal reads like the board on screen: the first string is
    /// the top row, the last is row 0. The grid is as wide as the rows and as tall as their count.
    /// '#' is a wall, 'x' is void, anything else is open. The playable cells are the rectangle the
    /// non-void cells span.
    /// </summary>
    private static HashSet<Vector2Int> ParseLayout(
        string[] rowsTopDown,
        out RectInt playable,
        out int columnCount,
        out int rowCount
    )
    {
        if (rowsTopDown == null || rowsTopDown.Length == 0)
            throw new System.ArgumentException("Layout needs at least one row.");

        rowCount = rowsTopDown.Length;
        columnCount = rowsTopDown[0]?.Length ?? 0;
        HashSet<Vector2Int> walls = new();
        Vector2Int min = new(int.MaxValue, int.MaxValue);
        Vector2Int max = new(int.MinValue, int.MinValue);
        for (int index = 0; index < rowsTopDown.Length; index++)
        {
            string row = rowsTopDown[index];
            if (row == null || row.Length != columnCount || columnCount == 0)
            {
                throw new System.ArgumentException(
                    $"Layout row {index} needs exactly {columnCount} columns, got {row?.Length ?? 0}."
                );
            }

            int y = rowCount - 1 - index;
            for (int x = 0; x < row.Length; x++)
            {
                if (row[x] == 'x')
                    continue;
                min = Vector2Int.Min(min, new Vector2Int(x, y));
                max = Vector2Int.Max(max, new Vector2Int(x, y));
                if (row[x] == '#')
                    walls.Add(new Vector2Int(x, y));
            }
        }

        if (min.x > max.x)
            throw new System.ArgumentException("Layout has no playable cells.");
        playable = new RectInt(min, max - min + Vector2Int.one);
        return walls;
    }

    private static HashSet<Vector2Int> BuildCentralHill()
    {
        HashSet<Vector2Int> cells = new();
        for (int x = 6; x <= 8; x++)
        {
            for (int y = 3; y <= 6; y++)
                cells.Add(new Vector2Int(x, y));
        }
        return cells;
    }
}
