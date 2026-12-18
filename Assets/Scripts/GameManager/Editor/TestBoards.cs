public static class TestBoards
{
    public static readonly MapDefinition Concourse = new(
        MapId.ConcourseCompact,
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
        },
        MapDefinition.ScratchHill
    );
}
