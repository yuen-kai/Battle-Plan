using System.Collections.Generic;
using UnityEngine;

public enum MapId : byte
{
    ConcourseCompact = 0,
    ConcourseSpine = 1,
    Runway = 2,
    Switchback = 3,
}

public sealed class MapDefinition
{
    public const int ScratchColumnCount = 15;
    public const int ScratchRowCount = 10;

    public readonly MapId Id;
    public readonly string DisplayName;
    public readonly string Caption;
    public readonly HashSet<Vector2Int> Walls;
    public readonly HashSet<Vector2Int> HillCells;
    public readonly int ColumnCount;
    public readonly int RowCount;
    public readonly float RandomPickWeight;

    // Columns the host crew spreads across on its back rank, opponent mirrored. Null uses the widest inset band.
    public readonly Vector2Int? HostDeploymentColumns;

    // Rows are listed top row first. '#' is a wall, anything else is open.
    public MapDefinition(
        MapId id,
        string displayName,
        string caption,
        string[] layout,
        HashSet<Vector2Int> hillCells,
        Vector2Int? hostDeploymentColumns = null,
        float randomPickWeight = 1f
    )
    {
        Id = id;
        DisplayName = displayName;
        Caption = caption;
        Walls = ParseLayout(layout, out ColumnCount, out RowCount);
        HillCells = hillCells;
        HillCells.ExceptWith(Walls);
        HostDeploymentColumns = hostDeploymentColumns;
        RandomPickWeight = randomPickWeight;
    }

    private MapDefinition(
        MapId id,
        string displayName,
        string caption,
        HashSet<Vector2Int> walls,
        HashSet<Vector2Int> hillCells,
        Vector2Int? hostDeploymentColumns,
        int columnCount,
        int rowCount,
        float randomPickWeight = 1f
    )
    {
        Id = id;
        DisplayName = displayName;
        Caption = caption;
        Walls = walls;
        HillCells = hillCells;
        HostDeploymentColumns = hostDeploymentColumns;
        ColumnCount = columnCount;
        RowCount = rowCount;
        RandomPickWeight = randomPickWeight;
    }

    public static RectInt ScratchGrid => new(0, 0, ScratchColumnCount, ScratchRowCount);

    public static HashSet<Vector2Int> ScratchHill => Cells(new RectInt(6, 3, 3, 4));

    // Off-catalog 15x10 board for tests and tools; pass the live map's id through when it stands in for that map mid-match.
    public static MapDefinition Scratch(
        IEnumerable<Vector2Int> walls,
        HashSet<Vector2Int> hillCells = null,
        Vector2Int? hostDeploymentColumns = null,
        MapId id = MapId.ConcourseCompact
    )
    {
        return new MapDefinition(
            id,
            "Scratch board",
            "Ad-hoc geometry",
            new HashSet<Vector2Int>(walls ?? System.Array.Empty<Vector2Int>()),
            hillCells ?? ScratchHill,
            hostDeploymentColumns,
            ScratchColumnCount,
            ScratchRowCount
        );
    }

    public MapDefinition WithWalls(IEnumerable<Vector2Int> walls)
    {
        return new MapDefinition(
            Id,
            DisplayName,
            Caption,
            new HashSet<Vector2Int>(walls),
            HillCells,
            HostDeploymentColumns,
            ColumnCount,
            RowCount,
            RandomPickWeight
        );
    }

    public static HashSet<Vector2Int> Cells(RectInt rect)
    {
        HashSet<Vector2Int> cells = new();
        foreach (Vector2Int cell in rect.allPositionsWithin)
            cells.Add(cell);
        return cells;
    }

    private static HashSet<Vector2Int> ParseLayout(
        string[] rowsTopDown,
        out int columnCount,
        out int rowCount
    )
    {
        if (rowsTopDown == null || rowsTopDown.Length == 0)
            throw new System.ArgumentException("Layout needs at least one row.");

        rowCount = rowsTopDown.Length;
        columnCount = rowsTopDown[0]?.Length ?? 0;
        HashSet<Vector2Int> walls = new();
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
                if (row[x] == '#')
                    walls.Add(new Vector2Int(x, y));
            }
        }
        return walls;
    }
}
