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
        MapDefinition.Cells(new RectInt(4, 2, 3, 4)),
        randomPickWeight: 1f
    );

    public static readonly MapDefinition ConcourseSpine = new(
        MapId.ConcourseSpine,
        "Concourse Spine",
        "Split hill · central spine",
        new[]
        {
            "...........",
            "...#...#...",
            ".#.#...##..",
            ".....#.....",
            ".....#.....",
            "..##...#.#.",
            "...#...#...",
            "...........",
        },
        MapDefinition.Cells(new RectInt(4, 2, 3, 4)),
        randomPickWeight: 4f
    );

    public static readonly MapDefinition Runway = new(
        MapId.Runway,
        "Runway",
        "Open centre · side bunkers",
        new[]
        {
            "...........",
            "....#.#....",
            "..#.....#..",
            "..##.......",
            ".......##..",
            "..#.....#..",
            "....#.#....",
            "...........",
        },
        MapDefinition.Cells(new RectInt(4, 2, 3, 4)),
        randomPickWeight: 2.5f
    );

    public static readonly MapDefinition Switchback = new(
        MapId.Switchback,
        "Switchback",
        "Offset gates · close quarters",
        new[]
        {
            "...........",
            "..#.....#..",
            "...###...#.",
            ".#.....##..",
            "..##.....#.",
            ".#...###...",
            "..#.....#..",
            "...........",
        },
        MapDefinition.Cells(new RectInt(4, 2, 3, 4)),
        randomPickWeight: 2.5f
    );

    public static readonly IReadOnlyList<MapDefinition> All = new[]
    {
        ConcourseCompact, ConcourseSpine, Runway, Switchback
    };

    public static readonly MapDefinition Fallback = ConcourseCompact;

    private static MapDefinition active = Fallback;

    public static MapDefinition Active => active;

    public static bool IsKnown(MapId id) => Find(id) != null;

    public static MapDefinition ById(MapId id) => Find(id) ?? Fallback;

    public static MapDefinition PickRandom(System.Random random)
    {
        float total = 0f;
        for (int index = 0; index < All.Count; index++)
            total += All[index].RandomPickWeight;

        double roll = random.NextDouble() * total;
        for (int index = 0; index < All.Count; index++)
        {
            roll -= All[index].RandomPickWeight;
            if (roll < 0)
                return All[index];
        }
        return All[All.Count - 1];
    }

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
