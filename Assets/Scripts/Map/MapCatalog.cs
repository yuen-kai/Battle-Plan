using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Every board the game can play, and which one is live.
///
/// <see cref="Active"/> is a plain cached field rather than a lookup, because
/// <c>GameLoop.wallLayout</c> resolves through it inside the line-of-sight inner loop. It is
/// repointed only from <see cref="MatchOptions.SetCurrent"/>, so host and client follow the same
/// replicated match options and can never disagree about where the walls are.
///
/// The set spans one dial — how exposed the objective is — so boards can be read against each
/// other. See <c>docs/design/MapPlan.md</c>.
/// </summary>
public static class MapCatalog
{
    public static readonly MapDefinition Concourse = new(
        MapId.Concourse,
        "Concourse",
        "Open hall · long crossing lanes",
        new[]
        {
            "...............",
            "....#.....#....",
            ".......#.......",
            "..#..#...#..#..",
            "#.............#",
            "#.............#",
            "..#..#...#..#..",
            ".......#.......",
            "....#.....#....",
            "...............",
        }
    );

    /// <summary>
    /// Concourse's blockout with corner-weighted deployment, so the contested axis runs corner to
    /// corner. Two slots reach the hill in one round and two take the long way, which makes roster
    /// order a real deployment decision.
    /// </summary>
    public static readonly MapDefinition ConcourseOblique = new(
        MapId.ConcourseOblique,
        "Concourse Oblique",
        "Same hall · diagonal contest",
        new[]
        {
            "...............",
            "....#.....#....",
            ".......#.......",
            "..#..#...#..#..",
            "#.............#",
            "#.............#",
            "..#..#...#..#..",
            ".......#.......",
            "....#.....#....",
            "...............",
        },
        hostDeploymentColumns: new Vector2Int(0, 8)
    );

    /// <summary>
    /// The hill as a walled compound with four one-cell doorways at (8,7), (6,2), (5,5) and (9,4),
    /// offset so no straight line runs through the objective.
    /// </summary>
    public static readonly MapDefinition Bastion = new(
        MapId.Bastion,
        "Bastion",
        "Fortified hill · four doorways",
        new[]
        {
            "...............",
            "..#.#.....#.#..",
            ".#...###.#...#.",
            "..#..#...#..#..",
            "...#.....#.#...",
            "...#.#.....#...",
            "..#..#...#..#..",
            ".#...#.###...#.",
            "..#.#.....#.#..",
            "...............",
        }
    );

    /// <summary>Dense close quarters: no straight line anywhere exceeds six cells.</summary>
    public static readonly MapDefinition Foundry = new(
        MapId.Foundry,
        "Foundry",
        "Close quarters · short sightlines",
        new[]
        {
            "...............",
            "..#...#.#...#..",
            "#...#..#..#...#",
            ".#...#...#...#.",
            "...##.....##...",
            "...##.....##...",
            ".#...#...#...#.",
            "#...#..#..#...#",
            "..#...#.#...#..",
            "...............",
        }
    );

    /// <summary>
    /// Two spines split the board into an exposed centre court and two protected side corridors,
    /// each with a near and a far doorway, so route choice costs something.
    /// </summary>
    public static readonly MapDefinition Causeway = new(
        MapId.Causeway,
        "Causeway",
        "Spines · centre court and side corridors",
        new[]
        {
            "...#.......#...",
            "...#..#....#...",
            ".......##......",
            "...#.#...#.#...",
            "...#.......#...",
            "...#.......#...",
            "...#.#...#.#...",
            "......##.......",
            "...#....#..#...",
            "...#.......#...",
        }
    );

    /// <summary>
    /// A seven-column lane for a phone held upright: the long axis runs between the two crews, so
    /// the board fills a portrait screen instead of a letterbox across it. Cover sits only on the
    /// flanks of the central hill rows, keeping the objective open, and the layout is symmetric
    /// under the half turn that mirrors the opponent's deployment.
    /// </summary>
    public static readonly MapDefinition Gully = new(
        MapId.Gully,
        "Gully",
        "Narrow lane · close quarters",
        new[]
        {
            "xxxx.......xxxx",
            "xxxx...#...xxxx",
            "xxxx.#...#.xxxx",
            "xxxx#.....#xxxx",
            "xxxx.#.....xxxx",
            "xxxx.....#.xxxx",
            "xxxx#.....#xxxx",
            "xxxx.#...#.xxxx",
            "xxxx...#...xxxx",
            "xxxx.......xxxx",
        },
        hostDeploymentColumns: new Vector2Int(5, 9)
    );

    /// <summary>
    /// An eleven-by-seventeen arena on its own grid, long axis between the crews. Two-by-two props
    /// of the source sketch became single walls (water included); its grass has no rule here yet
    /// and is marked ',' as open floor. Symmetric under the half turn, with the hill in the empty
    /// middle. It never turns for a sideways screen: the camera fits its width and the player scrolls.
    /// </summary>
    public static readonly MapDefinition Mesa = new(
        MapId.Mesa,
        "Mesa",
        "Tall arena · long lanes",
        new[]
        {
            "...........",
            "...........",
            "......##...",
            "......#...,",
            "...#......#",
            ".....,.####",
            "...,#......",
            ".#.,...#...",
            "...........",
            "...#...,.#.",
            "......#,...",
            "####.,.....",
            "#......#...",
            ",...#......",
            "...##......",
            "...........",
            "...........",
        },
        hostDeploymentColumns: new Vector2Int(4, 6),
        hillCells: BuildHill(new RectInt(4, 7, 3, 3)),
        scrollsInLandscape: true
    );

    /// <summary>
    /// Concourse's middle eleven columns and eight rows, with the walls that would have stood on the
    /// new back ranks removed so both crews deploy on open ground.
    /// </summary>
    public static readonly MapDefinition ConcourseCompact = new(
        MapId.ConcourseCompact,
        "Concourse Compact",
        "Concourse's centre · tighter hall",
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
        hillCells: BuildHill(new RectInt(4, 2, 3, 4))
    );

    public static readonly IReadOnlyList<MapDefinition> All = new[]
    {
        Concourse,
        ConcourseOblique,
        Bastion,
        Foundry,
        Causeway,
        Gully,
        Mesa,
        ConcourseCompact,
    };

    /// <summary>The boards a player can pick or be dealt. The rest stay playable by id for tools and tests.</summary>
    public static readonly IReadOnlyList<MapDefinition> Accessible = new[] { ConcourseCompact };

    public static bool IsAccessible(MapId id)
    {
        foreach (MapDefinition map in Accessible)
        {
            if (map.Id == id)
                return true;
        }
        return false;
    }

    /// <summary>The boards a quick match draws from: upright ones on a phone, wide ones elsewhere.</summary>
    public static List<MapDefinition> ForOrientation(bool portrait)
    {
        List<MapDefinition> maps = new();
        foreach (MapDefinition map in Accessible)
        {
            if (map.IsPortrait == portrait)
                maps.Add(map);
        }
        return maps.Count > 0 ? maps : new List<MapDefinition>(Accessible);
    }

    public static readonly MapDefinition Fallback = Concourse;

    private static MapDefinition active = Fallback;

    public static MapDefinition Active => active;

    public static bool IsKnown(MapId id) => Find(id) != null;

    public static MapDefinition ById(MapId id) => Find(id) ?? Fallback;

    public static void SetActive(MapId id)
    {
        active = ById(id);
    }

    /// <summary>
    /// Points the board at a definition directly, including an off-catalog
    /// <see cref="MapDefinition.Scratch"/>. Callers own restoring the previous value; the next
    /// <see cref="MatchOptions.SetCurrent"/> will reset it to the selected map regardless.
    /// </summary>
    public static void SetActive(MapDefinition map)
    {
        active = map ?? Fallback;
    }

    private static HashSet<Vector2Int> BuildHill(RectInt cells)
    {
        HashSet<Vector2Int> hill = new();
        foreach (Vector2Int cell in cells.allPositionsWithin)
            hill.Add(cell);
        return hill;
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
