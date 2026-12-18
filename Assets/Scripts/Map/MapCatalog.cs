using System.Collections.Generic;
using UnityEngine;

// Active is a cached field because line of sight reads it in its inner loop; only MatchOptions.SetCurrent repoints it.
public static class MapCatalog
{
    public static readonly MapDefinition ConcourseCompact = new(
        MapId.ConcourseCompact,
        "Concourse Compact",
        "Central hall · four lanes",
        new[]
        {
            "...........",
            ".....#.....",
            "#..#...#..#",
            "...........",
            "...........",
            "#..#...#..#",
            ".....#.....",
            "...........",
        },
        MapDefinition.Cells(new RectInt(4, 2, 3, 4))
    );

    public static readonly IReadOnlyList<MapDefinition> All = new[] { ConcourseCompact };

    public static readonly MapDefinition Fallback = ConcourseCompact;

    private static MapDefinition active = Fallback;

    public static MapDefinition Active => active;

    public static bool IsKnown(MapId id) => Find(id) != null;

    public static MapDefinition ById(MapId id) => Find(id) ?? Fallback;

    public static void SetActive(MapId id)
    {
        active = ById(id);
    }

    // Callers own restoring the previous board; the next MatchOptions.SetCurrent resets it regardless.
    public static void SetActive(MapDefinition map)
    {
        active = map ?? Fallback;
    }

    private static MapDefinition Find(MapId id)
    {
        for (int index = 0; index < All.Count; index++)
        {
            if (All[index].Id == id)
                return All[index];
        }
        return null;
    }
}
