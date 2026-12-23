using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

public class MapCatalogEditModeTests
{
    private const int MoveDistance = 3;
    private const int MaximumRoundsToHill = 4;

    private static IEnumerable<MapId> MapIds => MapCatalog.All.Select(map => map.Id);

    private MapDefinition Map;

    [SetUp]
    public void SetUp() => Use(MapCatalog.Fallback.Id);

    [TearDown]
    public void TearDown() => MatchOptions.Reset();

    [TestCaseSource(nameof(MapIds))]
    public void Catalog_ResolvesTheBoardById(MapId id)
    {
        Use(id);
        Assert.That(MapCatalog.All.Count(map => map.Id == Map.Id), Is.EqualTo(1));
        Assert.That(MapCatalog.Fallback, Is.SameAs(MapCatalog.ConcourseCompact));
        Assert.That(MapCatalog.IsKnown(Map.Id), Is.True);
        Assert.That(MapCatalog.ById(Map.Id), Is.SameAs(Map));
        Assert.That(Map.DisplayName, Is.Not.Null.And.Not.Empty);
        Assert.That(Map.Caption, Is.Not.Null.And.Not.Empty);
        Assert.That(Map.ColumnCount, Is.EqualTo(11));
        Assert.That(Map.RowCount, Is.EqualTo(8));
    }

    [TestCase(MapId.ConcourseCompact, 0.10f)]
    [TestCase(MapId.ConcourseSpine, 0.40f)]
    [TestCase(MapId.Runway, 0.25f)]
    [TestCase(MapId.Switchback, 0.25f)]
    public void RandomPick_UsesPoolWeights(MapId id, float expected)
    {
        System.Random random = new(1234);
        const int draws = 20000;
        int hits = 0;
        for (int draw = 0; draw < draws; draw++)
        {
            if (MapCatalog.PickRandom(random).Id == id)
                hits++;
        }
        Assert.That(hits / (float)draws, Is.EqualTo(expected).Within(0.01f));
    }

    [Test]
    public void UnknownId_DegradesToTheFallbackBoard()
    {
        Assert.That(MapCatalog.IsKnown((MapId)200), Is.False);
        Assert.That(MapCatalog.ById((MapId)200), Is.SameAs(MapCatalog.Fallback));

        MapCatalog.SetActive((MapId)200);
        Assert.That(MapCatalog.Active, Is.SameAs(MapCatalog.Fallback));

        MapCatalog.SetActive((MapDefinition)null);
        Assert.That(MapCatalog.Active, Is.SameAs(MapCatalog.Fallback));
    }

    [Test]
    public void DefaultMatchOptions_SelectTheShippedBoard()
    {
        MapCatalog.SetActive(TestBoards.Concourse);
        MatchOptions.Reset();

        Assert.That(MatchOptions.Current.mapId, Is.EqualTo(MapId.ConcourseCompact));
        Assert.That(MapCatalog.Active, Is.SameAs(MapCatalog.ConcourseCompact));
    }

    [TestCaseSource(nameof(MapIds))]
    public void Walls_ArePointSymmetric(MapId id)
    {
        Use(id);
        foreach (Vector2Int wall in Map.Walls)
        {
            Vector2Int rotated = Rotated(wall);
            Assert.That(
                Map.Walls.Contains(rotated),
                Is.True,
                $"{wall} has no 180-degree partner at {rotated}."
            );
        }
    }

    [TestCaseSource(nameof(MapIds))]
    public void Walls_AreInBoundsAndLeaveTheBoardFullyConnected(MapId id)
    {
        Use(id);
        foreach (Vector2Int wall in Map.Walls)
            Assert.That(GridSystem.IsCellInBounds(wall), Is.True, $"Wall {wall} is off the board.");

        int openCells = Map.ColumnCount * Map.RowCount - Map.Walls.Count;
        Assert.That(
            GridSystem.GetReachableCells(FirstOpenCell(), 999).Count,
            Is.EqualTo(openCells),
            "The board is not one connected region."
        );
    }

    [TestCaseSource(nameof(MapIds))]
    public void Hill_IsClearSymmetricCells(MapId id)
    {
        Use(id);
        Assert.That(Map.HillCells.Count, Is.GreaterThan(0));
        foreach (Vector2Int cell in Map.HillCells)
        {
            Assert.That(GridSystem.IsCellInBounds(cell), Is.True, $"Hill cell {cell} is off the board.");
            Assert.That(Map.Walls.Contains(cell), Is.False, $"Hill cell {cell} is walled.");
            Assert.That(
                Map.HillCells.Contains(Rotated(cell)),
                Is.True,
                $"Hill cell {cell} has no 180-degree partner."
            );
        }
    }

    [TestCaseSource(nameof(MapIds))]
    public void ProductionSpawns_AreDistinctOpenAndOffTheHill(MapId id)
    {
        Use(id);
        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            Vector2Int[] spawns = Spawns(teamIndex);
            Assert.That(spawns.Length, Is.EqualTo(RosterRules.UnitsPerPlayer));
            Assert.That(spawns.Distinct().Count(), Is.EqualTo(spawns.Length));
            foreach (Vector2Int cell in spawns)
            {
                Assert.That(GridSystem.IsCellInBounds(cell), Is.True, $"Spawn {cell} is off the board.");
                Assert.That(Map.Walls.Contains(cell), Is.False, $"Spawn {cell} is inside a wall.");
                Assert.That(Map.HillCells.Contains(cell), Is.False, $"Spawn {cell} starts on the hill.");
            }
        }
    }

    [TestCaseSource(nameof(MapIds))]
    public void ProductionSpawns_LineTheBackRanksAndMirrorBetweenTeams(MapId id)
    {
        Use(id);
        Vector2Int[] host = Spawns(GameLoop.HostTeamIndex);
        Vector2Int[] opponent = Spawns(GameLoop.OpponentTeamIndex);

        CollectionAssert.AreEqual(
            new[] { new Vector2Int(2, 0), new Vector2Int(4, 0), new Vector2Int(6, 0), new Vector2Int(8, 0) },
            host
        );
        for (int slot = 0; slot < host.Length; slot++)
        {
            Assert.That(
                opponent[slot],
                Is.EqualTo(Rotated(host[slot])),
                $"Slot {slot} is not mirrored between teams."
            );
            Assert.That(opponent[slot].y, Is.EqualTo(Map.RowCount - 1));
        }
    }

    [TestCaseSource(nameof(MapIds))]
    public void EverySpawn_ReachesTheHillWithinFourRounds(MapId id)
    {
        Use(id);
        List<int> hostRounds = RoundsToHill(GameLoop.HostTeamIndex);
        List<int> opponentRounds = RoundsToHill(GameLoop.OpponentTeamIndex);

        CollectionAssert.AreEqual(
            hostRounds,
            opponentRounds,
            "The two teams do not face the same travel profile."
        );
        foreach (int rounds in hostRounds)
        {
            Assert.That(
                rounds,
                Is.InRange(1, MaximumRoundsToHill),
                $"A slot needs {rounds} rounds to reach the hill."
            );
        }
    }

    private void Use(MapId id)
    {
        Map = MapCatalog.ById(id);
        MapCatalog.SetActive(Map);
    }

    private Vector2Int Rotated(Vector2Int cell) =>
        new(Map.ColumnCount - 1 - cell.x, Map.RowCount - 1 - cell.y);

    private Vector2Int[] Spawns(int teamIndex) =>
        GameLoop.CreateSpawnPositions(false, teamIndex, RosterRules.UnitsPerPlayer);

    private List<int> RoundsToHill(int teamIndex)
    {
        List<int> rounds = new();
        foreach (Vector2Int spawn in Spawns(teamIndex))
        {
            int best = int.MaxValue;
            foreach (Vector2Int hill in Map.HillCells)
            {
                List<Vector2Int> path = GridSystem.FindPath(spawn, hill);
                if (path != null && path.Count > 0)
                    best = Mathf.Min(best, path.Count - 1);
            }

            Assert.That(best, Is.Not.EqualTo(int.MaxValue), $"Spawn {spawn} cannot reach the hill.");
            rounds.Add(Mathf.CeilToInt(best / (float)MoveDistance));
        }
        return rounds;
    }

    private Vector2Int FirstOpenCell()
    {
        for (int x = 0; x < Map.ColumnCount; x++)
        {
            for (int y = 0; y < Map.RowCount; y++)
            {
                Vector2Int cell = new(x, y);
                if (!Map.Walls.Contains(cell))
                    return cell;
            }
        }
        throw new AssertionException($"{Map.DisplayName} has no open cells.");
    }
}
