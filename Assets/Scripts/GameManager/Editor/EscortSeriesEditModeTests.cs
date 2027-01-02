using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

// Pure/serialized coverage only; the server-authoritative half needs a spawned GameLoop.
[TestFixture]
[Category("Escort")]
public class EscortSeriesEditModeTests
{
    private const string CatalogPath = "Assets/UnitStats/AllUnits.asset";
    private const string PresidentDataPath = "Assets/UnitStats/President.asset";
    private const string PresidentPrefabPath = "Assets/Prefabs/Units/President.prefab";

    private static EscortStanding Escorting(
        int teamIndex,
        bool extracted = false,
        bool presidentDown = false,
        bool opposingCrewWiped = false,
        int stepsRemaining = 5
    )
    {
        return new EscortStanding(
            teamIndex,
            extracted,
            presidentDown,
            opposingCrewWiped,
            stepsRemaining
        );
    }

    [SetUp]
    public void UseTheConcourseTestBoard()
    {
        MapCatalog.SetActive(TestBoards.Concourse);
        EscortSeries.End();
    }

    [TearDown]
    public void CloseTheSeries()
    {
        EscortSeries.End();
        MatchOptions.Reset();
    }

    // === WHO ESCORTS ===

    [Test]
    public void PresidentTakesTheMiddleCrewSlot()
    {
        Assert.That(EscortSeries.PresidentRosterSlot, Is.EqualTo(RosterRules.UnitsPerPlayer / 2));
        Assert.That(EscortSeries.PresidentRosterSlot, Is.EqualTo(2));
    }

    [Test]
    public void EachCrewEscortsOnceThenBothDoInTheDecider()
    {
        foreach (int first in new[] { GameLoop.HostTeamIndex, GameLoop.OpponentTeamIndex })
        {
            int second = GameLoop.GetEnemyTeamIndex(first);
            EscortSeries.Begin(first);

            Assert.That(EscortSeries.IsEscortingTeam(1, first), Is.True);
            Assert.That(EscortSeries.IsEscortingTeam(1, second), Is.False);
            Assert.That(EscortSeries.IsEscortingTeam(2, first), Is.False);
            Assert.That(EscortSeries.IsEscortingTeam(2, second), Is.True);
            Assert.That(EscortSeries.IsEscortingTeam(3, first), Is.True);
            Assert.That(EscortSeries.IsEscortingTeam(3, second), Is.True);
        }
    }

    [Test]
    public void TheDrawSendsEitherCrewOutFirstAndOutsideASeriesReadsAsTheHost()
    {
        Assert.That(
            EscortSeries.FirstEscortTeamIndex,
            Is.EqualTo(GameLoop.HostTeamIndex),
            "The lobby preview draws leg 1 with no series open, so it must have a fixed answer."
        );

        HashSet<int> drawn = new();
        for (int attempt = 0; attempt < 200; attempt++)
        {
            EscortSeries.Begin();
            drawn.Add(EscortSeries.FirstEscortTeamIndex);
        }

        CollectionAssert.AreEquivalent(
            new[] { GameLoop.HostTeamIndex, GameLoop.OpponentTeamIndex },
            drawn,
            "Leg 1's escort is a coin toss, so 200 draws must have produced both crews."
        );
    }

    [Test]
    public void TheDrawSurvivesTheHopToTheClient()
    {
        EscortSeries.Begin(GameLoop.OpponentTeamIndex);
        EscortSeries.RecordLeg(GameLoop.OpponentTeamIndex);

        EscortState replicated = new(
            EscortSeries.LegNumber,
            EscortSeries.GetLegWins(GameLoop.HostTeamIndex),
            EscortSeries.GetLegWins(GameLoop.OpponentTeamIndex),
            EscortSeries.RoundsPerLeg,
            EscortSeries.FirstEscortTeamIndex
        );

        EscortSeries.End();
        EscortSeries.SyncFromServer(
            replicated.LegNumber,
            replicated.HostLegWins,
            replicated.OpponentLegWins,
            replicated.FirstEscortTeamIndex
        );

        Assert.That(EscortSeries.FirstEscortTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
        Assert.That(EscortSeries.LegNumber, Is.EqualTo(2));
        Assert.That(EscortSeries.IsEscortingTeam(GameLoop.HostTeamIndex), Is.True);
    }

    // === WHAT EACH SEAT IS TOLD ===

    [Test]
    public void EverySeatIsHandedExactlyOneRolePerLeg()
    {
        EscortSeries.Begin(GameLoop.OpponentTeamIndex);

        Assert.That(
            EscortSeries.RoleFor(1, GameLoop.OpponentTeamIndex),
            Is.EqualTo(EscortRole.Protect)
        );
        Assert.That(
            EscortSeries.RoleFor(1, GameLoop.HostTeamIndex),
            Is.EqualTo(EscortRole.Defend)
        );
        Assert.That(
            EscortSeries.RoleFor(2, GameLoop.OpponentTeamIndex),
            Is.EqualTo(EscortRole.Defend)
        );
        Assert.That(
            EscortSeries.RoleFor(2, GameLoop.HostTeamIndex),
            Is.EqualTo(EscortRole.Protect)
        );
        Assert.That(
            EscortSeries.RoleFor(EscortSeries.DeciderLeg, GameLoop.HostTeamIndex),
            Is.EqualTo(EscortRole.Both)
        );
        Assert.That(
            EscortSeries.RoleFor(EscortSeries.DeciderLeg, GameLoop.OpponentTeamIndex),
            Is.EqualTo(EscortRole.Both)
        );
    }

    [Test]
    public void TheCoinsTwoFacesAreTheTwoRolesAndEveryRoleHasCopy()
    {
        Assert.That(
            EscortSeries.OpposingRole(EscortRole.Protect),
            Is.EqualTo(EscortRole.Defend)
        );
        Assert.That(
            EscortSeries.OpposingRole(EscortRole.Defend),
            Is.EqualTo(EscortRole.Protect)
        );
        Assert.That(
            EscortSeries.OpposingRole(EscortRole.Both),
            Is.EqualTo(EscortRole.Both),
            "Both crews escort the decider, so the card has no other side to show."
        );

        foreach (EscortRole role in System.Enum.GetValues(typeof(EscortRole)))
        {
            Assert.That(EscortSeries.RoleHeadline(role), Is.Not.Empty);
            Assert.That(EscortSeries.RoleBrief(role), Is.Not.Empty);
        }

        Assert.That(EscortSeries.RoleHeadline(EscortRole.Protect), Is.EqualTo("Protect"));
        Assert.That(EscortSeries.RoleHeadline(EscortRole.Defend), Is.EqualTo("Defend"));
        Assert.That(EscortSeries.RoleHeadline(EscortRole.Both), Is.EqualTo("Both"));
    }

    // === SERIES ARITHMETIC ===

    [Test]
    public void TwoLegsSettleASweepAndSplitRunsTheDecider()
    {
        Assert.That(
            EscortSeries.IsSeriesDecided(1, 0, 1, out int afterOne),
            Is.False,
            "A single leg cannot settle a best-of-three."
        );

        Assert.That(EscortSeries.IsSeriesDecided(2, 0, 2, out int sweep), Is.True);
        Assert.That(sweep, Is.EqualTo(GameLoop.HostTeamIndex));

        Assert.That(
            EscortSeries.IsSeriesDecided(1, 1, 2, out int split),
            Is.False,
            "1-1 has to open the decider rather than close the series."
        );
        Assert.That(split, Is.EqualTo(GameLoop.NoHillController));
    }

    [Test]
    public void DeciderClosesTheSeriesEvenWhenNobodyBanksIt()
    {
        Assert.That(EscortSeries.IsSeriesDecided(2, 1, 3, out int winner), Is.True);
        Assert.That(winner, Is.EqualTo(GameLoop.HostTeamIndex));

        Assert.That(EscortSeries.IsSeriesDecided(1, 1, 3, out int level), Is.True);
        Assert.That(level, Is.EqualTo(GameLoop.NoHillController));
    }

    // === LEG RULES: ONE PRESIDENT ===

    [Test]
    public void ExtractionWinsTheLegForTheEscortingCrew()
    {
        EscortLegResult result = EscortSeries.ResolveLeg(
            1,
            new List<EscortStanding> { Escorting(GameLoop.HostTeamIndex, extracted: true, stepsRemaining: 0) },
            5
        );
        Assert.That(result.Decided, Is.True);
        Assert.That(result.WinningTeamIndex, Is.EqualTo(GameLoop.HostTeamIndex));
        Assert.That(result.Reason, Is.EqualTo(EscortLegReason.Extracted));
    }

    [Test]
    public void ADeadPresidentHandsTheLegToTheDefence()
    {
        EscortLegResult result = EscortSeries.ResolveLeg(
            1,
            new List<EscortStanding> { Escorting(GameLoop.HostTeamIndex, presidentDown: true) },
            5
        );
        Assert.That(result.WinningTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
        Assert.That(result.Reason, Is.EqualTo(EscortLegReason.PresidentDown));
    }

    [Test]
    public void AWipedDefenceEndsTheLegRatherThanBeingWalkedPast()
    {
        EscortLegResult result = EscortSeries.ResolveLeg(
            1,
            new List<EscortStanding> { Escorting(GameLoop.HostTeamIndex, opposingCrewWiped: true) },
            5
        );
        Assert.That(result.WinningTeamIndex, Is.EqualTo(GameLoop.HostTeamIndex));
        Assert.That(result.Reason, Is.EqualTo(EscortLegReason.DefenceEliminated));
    }

    [Test]
    public void AMutualWipeStillReadsAsAPresidentLost()
    {
        EscortLegResult result = EscortSeries.ResolveLeg(
            1,
            new List<EscortStanding>
            {
                Escorting(GameLoop.HostTeamIndex, presidentDown: true, opposingCrewWiped: true),
            },
            5
        );
        Assert.That(result.WinningTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
        Assert.That(result.Reason, Is.EqualTo(EscortLegReason.PresidentDown));
    }

    [Test]
    public void TheClockIsWhatMakesTheEscortPush()
    {
        List<EscortStanding> quiet = new() { Escorting(GameLoop.HostTeamIndex, stepsRemaining: 4) };
        Assert.That(EscortSeries.ResolveLeg(1, quiet, 1).Decided, Is.False);

        EscortLegResult expired = EscortSeries.ResolveLeg(1, quiet, 0);
        Assert.That(expired.WinningTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
        Assert.That(expired.Reason, Is.EqualTo(EscortLegReason.DefendersHeld));
    }

    [Test]
    public void LegTwoReadsTheOpponentAsTheEscort()
    {
        EscortLegResult result = EscortSeries.ResolveLeg(
            2,
            new List<EscortStanding> { Escorting(GameLoop.OpponentTeamIndex, stepsRemaining: 3) },
            0
        );
        Assert.That(result.WinningTeamIndex, Is.EqualTo(GameLoop.HostTeamIndex));
        Assert.That(result.Reason, Is.EqualTo(EscortLegReason.DefendersHeld));
    }

    // === LEG RULES: THE DECIDER ===

    [Test]
    public void DeciderRunsOnUntilAPresidentResolves()
    {
        EscortLegResult result = EscortSeries.ResolveLeg(
            3,
            new List<EscortStanding>
            {
                Escorting(GameLoop.HostTeamIndex, stepsRemaining: 4),
                Escorting(GameLoop.OpponentTeamIndex, stepsRemaining: 2),
            },
            5
        );
        Assert.That(result.Decided, Is.False);
    }

    [Test]
    public void DeciderIsSettledByGroundCoveredHoweverThePresidentsResolve()
    {
        EscortLegResult arrival = EscortSeries.ResolveLeg(
            3,
            new List<EscortStanding>
            {
                Escorting(GameLoop.HostTeamIndex, extracted: true, stepsRemaining: 0),
                Escorting(GameLoop.OpponentTeamIndex, presidentDown: true),
            },
            5
        );
        Assert.That(arrival.WinningTeamIndex, Is.EqualTo(GameLoop.HostTeamIndex));
        Assert.That(arrival.Reason, Is.EqualTo(EscortLegReason.Extracted));

        EscortLegResult survival = EscortSeries.ResolveLeg(
            3,
            new List<EscortStanding>
            {
                Escorting(GameLoop.HostTeamIndex, presidentDown: true),
                Escorting(GameLoop.OpponentTeamIndex, stepsRemaining: 6),
            },
            5
        );
        Assert.That(survival.WinningTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
        Assert.That(survival.Reason, Is.EqualTo(EscortLegReason.PresidentDown));

        EscortLegResult onTheClock = EscortSeries.ResolveLeg(
            3,
            new List<EscortStanding>
            {
                Escorting(GameLoop.HostTeamIndex, stepsRemaining: 5),
                Escorting(GameLoop.OpponentTeamIndex, stepsRemaining: 1),
            },
            0
        );
        Assert.That(onTheClock.WinningTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
        Assert.That(onTheClock.Reason, Is.EqualTo(EscortLegReason.GroundCovered));
    }

    [Test]
    public void OnlyAnExactMirrorEndsTheDeciderLevel()
    {
        foreach (
            List<EscortStanding> mirror in new[]
            {
                new List<EscortStanding>
                {
                    Escorting(GameLoop.HostTeamIndex, extracted: true, stepsRemaining: 0),
                    Escorting(GameLoop.OpponentTeamIndex, extracted: true, stepsRemaining: 0),
                },
                new List<EscortStanding>
                {
                    Escorting(GameLoop.HostTeamIndex, presidentDown: true),
                    Escorting(GameLoop.OpponentTeamIndex, presidentDown: true),
                },
            }
        )
        {
            EscortLegResult result = EscortSeries.ResolveLeg(3, mirror, 5);
            Assert.That(result.Decided, Is.True);
            Assert.That(result.HasWinner, Is.False);
            Assert.That(result.Reason, Is.EqualTo(EscortLegReason.GroundCovered));
        }
    }

    [Test]
    public void ALevelDeciderIsAValidDrawResult()
    {
        MatchResult draw = MatchResult.Draw(MatchResultReason.EscortStalemate);
        Assert.That(draw.IsValid, Is.True);
        Assert.That(draw.HasWinner, Is.False);

        MatchResult win = MatchResult.ForWinner(
            GameLoop.OpponentTeamIndex,
            MatchResultReason.EscortSeries
        );
        Assert.That(win.IsValid, Is.True);
        Assert.That(win.WinningTeamIndex, Is.EqualTo(GameLoop.OpponentTeamIndex));
    }

    // === BOARD GEOMETRY ===

    [Test]
    public void EachCrewRunsAtTheFarEdgeOfTheBoard()
    {
        HashSet<Vector2Int> hostZone = EscortSeries.ExtractionCellsFor(GameLoop.HostTeamIndex);
        HashSet<Vector2Int> opponentZone = EscortSeries.ExtractionCellsFor(
            GameLoop.OpponentTeamIndex
        );

        Assert.That(hostZone.Count, Is.EqualTo(EscortSeries.ExtractionZoneWidthCells));
        Assert.That(hostZone.All(cell => cell.y == GridSystem.RowCount - 1), Is.True);
        Assert.That(opponentZone.All(cell => cell.y == 0), Is.True);
        Assert.That(hostZone.Intersect(opponentZone).Any(), Is.False);
    }

    [Test]
    public void EveryBoardDeploysBothCrewsOnOpenGround()
    {
        foreach (MapDefinition map in MapCatalog.All.Append(TestBoards.Concourse))
        {
            MapCatalog.SetActive(map);
            for (int leg = 1; leg <= EscortSeries.DeciderLeg; leg++)
            {
                List<Vector2Int[]> layout = EscortSeries.CreateSpawnLayout(leg);
                List<Vector2Int> everyone = layout.SelectMany(cells => cells).ToList();

                Assert.That(
                    everyone.Count,
                    Is.EqualTo(GameLoop.TeamCount * RosterRules.UnitsPerPlayer),
                    $"{map.DisplayName} leg {leg} fielded the wrong number of units."
                );
                Assert.That(
                    everyone.Distinct().Count(),
                    Is.EqualTo(everyone.Count),
                    $"{map.DisplayName} leg {leg} put two units on one cell."
                );
                Assert.That(
                    everyone.Any(cell => GameLoop.wallLayout.Contains(cell)),
                    Is.False,
                    $"{map.DisplayName} leg {leg} deployed a unit inside cover."
                );
                Assert.That(
                    everyone.All(GridSystem.IsCellInBounds),
                    Is.True,
                    $"{map.DisplayName} leg {leg} deployed a unit off the board."
                );
            }
        }
    }

    [Test]
    public void BothCrewsUseTheirNormalDeploymentRows()
    {
        List<Vector2Int[]> layout = EscortSeries.CreateSpawnLayout(1);

        Assert.That(
            layout[GameLoop.HostTeamIndex].All(cell => cell.y == 0),
            Is.True,
            "The escorting crew starts on its own back rank."
        );
        Assert.That(
            layout[GameLoop.OpponentTeamIndex].All(cell => cell.y == GridSystem.RowCount - 1),
            Is.True,
            "The defence starts on its normal back rank."
        );
    }

    [Test]
    public void TheDeciderDeploysBothCrewsSymmetrically()
    {
        List<Vector2Int[]> layout = EscortSeries.CreateSpawnLayout(EscortSeries.DeciderLeg);
        Assert.That(layout[GameLoop.HostTeamIndex].All(cell => cell.y == 0), Is.True);
        Assert.That(
            layout[GameLoop.OpponentTeamIndex].All(cell => cell.y == GridSystem.RowCount - 1),
            Is.True
        );
    }

    [Test]
    public void ADeadPresidentIsInfinitelyFarFromHisZone()
    {
        EscortStanding down = Escorting(GameLoop.HostTeamIndex, presidentDown: true, stepsRemaining: 1);
        Assert.That(down.StepsRemaining, Is.EqualTo(int.MaxValue));
        Assert.That(down.Resolved, Is.True);

        int fromOwnRank = EscortSeries.StepsToExtraction(
            new Vector2Int(GridSystem.ColumnCount / 2, 0),
            GameLoop.HostTeamIndex
        );
        Assert.That(fromOwnRank, Is.EqualTo(GridSystem.RowCount - 1));
    }

    // === BOT ROLE TARGETING ===

    [Test]
    public void TheEscortCrewScreensAheadOfItsPresidentRatherThanBehindHim()
    {
        int team = GameLoop.HostTeamIndex;
        foreach (int row in new[] { 0, 2, 4, 6 })
        {
            Vector2Int president = new(GridSystem.ColumnCount / 2, row);
            int presidentSteps = EscortSeries.StepsToExtraction(president, team);
            List<Vector2Int> screen = BotPlayer.BuildEscortScreenTargets(president, team);

            Assert.That(screen, Is.Not.Empty);
            Assert.That(
                screen.Average(cell => EscortSeries.StepsToExtraction(cell, team)),
                Is.LessThan(presidentSteps),
                $"The screen has to sit between him at row {row} and the zone."
            );
        }
    }

    [Test]
    public void TheScreenConvergesOnTheZoneRatherThanRunningUpTheFlank()
    {
        int team = GameLoop.HostTeamIndex;
        Vector2Int flanking = new(1, 2);
        List<Vector2Int> screen = BotPlayer.BuildEscortScreenTargets(flanking, team);

        Assert.That(screen.Average(cell => cell.x), Is.GreaterThan(flanking.x));
        Assert.That(screen.Average(cell => cell.y), Is.GreaterThan(flanking.y));
    }

    [Test]
    public void TheDefenceOnlyEverTakesGroundBetweenThePresidentAndHisZone()
    {
        int team = GameLoop.HostTeamIndex;
        for (int row = 0; row < GridSystem.RowCount - 1; row++)
        {
            for (int column = 0; column < GridSystem.ColumnCount; column++)
            {
                Vector2Int president = new(column, row);
                if (GameLoop.wallLayout.Contains(president))
                    continue;

                int presidentSteps = EscortSeries.StepsToExtraction(president, team);
                List<Vector2Int> intercept = BotPlayer.BuildEscortInterceptTargets(president, team);

                Assert.That(intercept, Is.Not.Empty, $"No intercept ground for {president}.");
                Assert.That(
                    intercept.All(cell =>
                        EscortSeries.StepsToExtraction(cell, team) <= presidentSteps
                    ),
                    Is.True,
                    $"Intercept ground for a president at {president} reached behind him."
                );
            }
        }
    }

    [Test]
    public void TheDefenceGoesStraightAtAPresidentAlreadyOnTheZone()
    {
        int team = GameLoop.HostTeamIndex;
        Vector2Int onTheZone = EscortSeries
            .ExtractionCellsFor(team)
            .OrderBy(cell => cell.x)
            .First();

        List<Vector2Int> intercept = BotPlayer.BuildEscortInterceptTargets(onTheZone, team);
        Assert.That(intercept, Does.Contain(onTheZone));
    }

    [Test]
    public void NeitherRoleEverNamesCoverOrGroundOffTheBoard()
    {
        foreach (MapDefinition map in MapCatalog.All.Append(TestBoards.Concourse))
        {
            MapCatalog.SetActive(map);
            for (int team = 0; team < GameLoop.TeamCount; team++)
            {
                foreach (int row in new[] { 0, 4, GridSystem.RowCount - 1 })
                {
                    Vector2Int president = new(GridSystem.ColumnCount / 2, row);
                    foreach (
                        List<Vector2Int> role in new[]
                        {
                            BotPlayer.BuildEscortScreenTargets(president, team),
                            BotPlayer.BuildEscortInterceptTargets(president, team),
                        }
                    )
                    {
                        Assert.That(role.All(GridSystem.IsCellInBounds), Is.True, map.DisplayName);
                        Assert.That(
                            role.Any(cell => GameLoop.wallLayout.Contains(cell)),
                            Is.False,
                            $"{map.DisplayName} named a wall cell as somewhere to stand."
                        );
                    }
                }
            }
        }
    }

    [Test]
    public void AGuardInTheLaneCoversMoreThanOneWhoOnlyDrawsFire()
    {
        Vector2Int shooter = new(5, 7);
        Vector2Int president = new(5, 3);

        MapCatalog.SetActive(MapCatalog.Runway);
        float inLane = BotPlayer.GuardCover(shooter, president, new Vector2Int(5, 4));
        float beside = BotPlayer.GuardCover(shooter, president, new Vector2Int(6, 4));
        float behind = BotPlayer.GuardCover(shooter, president, new Vector2Int(5, 2));

        Assert.That(inLane, Is.GreaterThan(beside));
        Assert.That(beside, Is.GreaterThan(behind));
        Assert.That(behind, Is.Zero);
    }

    [Test]
    public void AnUnguardedPresidentStaysOutOfFireWhileTheClockAllows()
    {
        MapCatalog.SetActive(MapCatalog.Runway);
        int team = GameLoop.HostTeamIndex;
        Vector2Int start = new(5, 1);
        List<BotShooter> threats = new[] { 4, 5, 6 }
            .SelectMany(column => BotPlayer.PredictShooter(new Vector2Int(column, 6 + column % 2), 5f, 0))
            .ToList();
        (Vector2Int, int)[] noGuards = System.Array.Empty<(Vector2Int, int)>();

        Vector2Int early = BotPlayer.ChoosePresidentCell(
            start, 3, team, EscortSeries.RoundsPerLeg, threats, noGuards, new HashSet<Vector2Int>());
        Vector2Int late = BotPlayer.ChoosePresidentCell(
            start, 3, team, 2, threats, noGuards, new HashSet<Vector2Int>());

        Assert.That(BotPlayer.EscortExposure(early, threats, System.Array.Empty<Vector2Int>()), Is.Zero);
        Assert.That(
            EscortSeries.StepsToExtraction(late, team),
            Is.LessThan(EscortSeries.StepsToExtraction(start, team)),
            "With the clock nearly out he has to go."
        );
    }

    [Test]
    public void TheEscortReachesTheZoneOnEveryBoardWithinTheClock()
    {
        foreach (MapDefinition map in MapCatalog.All)
        {
            MapCatalog.SetActive(map);
            for (int team = 0; team < GameLoop.TeamCount; team++)
            {
                Vector2Int president = new(GridSystem.ColumnCount / 2, EscortSeries.HomeRow(team));
                List<Vector2Int> guards = new() { president + Vector2Int.left * 2,
                    president + Vector2Int.left, president + Vector2Int.right };
                List<BotShooter> threats = new[] { 1, 4, 6, 9 }
                    .SelectMany(column => BotPlayer.PredictShooter(
                        new Vector2Int(column, EscortSeries.ExtractionRowFor(team)), 5f, 3))
                    .ToList();
                HashSet<Vector2Int> zone = EscortSeries.ExtractionCellsFor(team);

                for (int rounds = EscortSeries.RoundsPerLeg; rounds > 0 && !zone.Contains(president); rounds--)
                {
                    president = BotPlayer.ChoosePresidentCell(president, 3, team, rounds, threats,
                        guards.Select(cell => (cell, 3)).ToList(), new HashSet<Vector2Int>(guards));
                    List<Vector2Int> posts = new();
                    foreach (Vector2Int guard in guards)
                    {
                        HashSet<Vector2Int> taken = new(posts) { president };
                        posts.Add(BotPlayer.TryChooseGuardPost(president, team,
                            GridSystem.GetReachableCells(guard, 3, taken), threats, posts, null,
                            out Vector2Int post) ? post : guard);
                    }
                    guards = posts;
                }
                Assert.That(zone, Does.Contain(president), $"{map.DisplayName}, team {team}");
            }
        }
    }

    [Test]
    public void NoStayPutRulePinsAnEscortDefenceToItsZone()
    {
        Vector2Int onZone = EscortSeries
            .ExtractionCellsFor(GameLoop.HostTeamIndex)
            .OrderBy(cell => cell.x)
            .First();
        Vector2Int offZone = new(onZone.x, onZone.y - 3);

        Assert.That(
            BotPlayer.WouldAbandonHill(GameMode.EscortThePresident, onZone, offZone),
            Is.False
        );
        Assert.That(
            BotPlayer.WouldAbandonHill(
                GameMode.KingOfTheHill,
                GameLoop.KingOfTheHillCells.OrderBy(cell => cell.x).First(),
                new Vector2Int(0, 0)
            ),
            Is.True,
            "King of the Hill still holds its pad."
        );
    }

    // === THE PRESIDENT'S SERIALIZED CONTRACT ===

    [Test]
    public void ThePresidentIsInTheCatalogueButNeverPickable()
    {
        UnitDatabase catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitDatabase>(CatalogPath);
        UnitData president = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitData>(PresidentDataPath);

        Assert.That(catalog, Is.Not.Null);
        Assert.That(president, Is.Not.Null);
        Assert.That(
            catalog.units.Contains(president),
            Is.True,
            "GameLoop substitutes him by catalogue index, so he has to be in the catalogue."
        );
        Assert.That(
            president.IsRosterEligible,
            Is.False,
            "He is substituted into the middle slot, never chosen, so roster validation must reject him."
        );
    }

    [Test]
    public void ThePresidentCarriesTheRecallAndNothingThatOpensADodgeWindow()
    {
        GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
            PresidentPrefabPath
        );
        UnitData president = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitData>(PresidentDataPath);

        Assert.That(prefab, Is.Not.Null);
        Assert.That(
            prefab.GetComponent<PresidentialRecall>(),
            Is.Not.Null,
            "GameLoop.GetPresident finds him by this component, not by his crew slot."
        );
        Assert.That(president.unitModel, Is.EqualTo(prefab));

        Assert.That(president.selectAbilitySquare, Is.False);
        Assert.That(president.responseRange, Is.EqualTo(0f));
        Assert.That(president.abilityCooldownRounds, Is.GreaterThan(1));
    }

    [Test]
    public void ThePresidentIsTheFragileUnitTheModeNeedsHimToBe()
    {
        UnitDatabase catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitDatabase>(CatalogPath);
        UnitData president = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitData>(PresidentDataPath);

        float weakestCombatant = catalog
            .units.Where(unit => unit != null && unit != president)
            .Min(unit => unit.maxHealth);
        Assert.That(
            president.maxHealth,
            Is.LessThan(weakestCombatant),
            "Killing him has to be a real win condition, so he cannot out-live the crew guarding him."
        );

        float weakestShot = catalog
            .units.Where(unit => unit != null && unit != president)
            .Min(unit => unit.damage);
        Assert.That(
            president.damage,
            Is.LessThanOrEqualTo(weakestShot),
            "He is armed so he is not a passenger, not so he can trade."
        );

        float[] otherRanges = catalog
            .units.Where(unit => unit != null && unit != president)
            .Select(unit => unit.targetRange)
            .OrderBy(range => range)
            .ToArray();
        Assert.That(
            president.targetRange,
            Is.LessThan(otherRanges[otherRanges.Length / 2]),
            "His reach has to sit in the near half of the roster."
        );

        Assert.That(president.visionRange, Is.GreaterThanOrEqualTo(president.targetRange));
    }

    // === ORDER CANCELLATION ===

    [Test]
    public void TheRecallIsTheOnlyAbilityThatCancelsAlliedOrders()
    {
        UnitDatabase catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitDatabase>(CatalogPath);
        List<string> cancellers = new();
        foreach (UnitData unit in catalog.units)
        {
            Ability ability = unit?.unitModel?.GetComponent<Ability>();
            if (ability != null && ability.CancelsAlliedOrders)
                cancellers.Add(unit.unitName);
        }

        Assert.That(cancellers, Is.EquivalentTo(new[] { "The President" }));
    }

    [Test]
    public void AChargeComesBackOnlyWhenOneWasActuallySpent()
    {
        int spent = 3;
        Assert.That(Unit.RefundAbilityCooldown(ref spent), Is.True);
        Assert.That(spent, Is.EqualTo(0), "A refund clears the cooldown rather than ticking it.");

        int ready = 0;
        Assert.That(
            Unit.RefundAbilityCooldown(ref ready),
            Is.False,
            "A unit already off cooldown has nothing to be handed back."
        );
        Assert.That(ready, Is.EqualTo(0));

        int fresh = 0;
        Assert.That(
            Unit.TryStartAbilityCooldown(
                ref fresh,
                Unit.GetConfiguredAbilityCooldownRounds(
                    UnityEditor.AssetDatabase.LoadAssetAtPath<UnitData>(PresidentDataPath),
                    true
                ),
                true
            ),
            Is.True
        );
        Assert.That(fresh, Is.GreaterThan(0));
        Assert.That(Unit.RefundAbilityCooldown(ref fresh), Is.True);
        Assert.That(fresh, Is.EqualTo(0));
    }

    [Test]
    public void TheRallyAnimationFitsInsideTheRoundItIsCastIn()
    {
        Assert.That(PresidentialRecall.BeckonSeconds, Is.GreaterThan(0f));
        Assert.That(
            PresidentialRecall.MaxRecallSeconds(RosterRules.UnitsPerPlayer - 1),
            Is.LessThan(2.5f)
        );

        Assert.That(PresidentialRecall.LeapStaggerSeconds, Is.GreaterThan(0f));
        Assert.That(
            PresidentialRecall.MaxRecallSeconds(4),
            Is.GreaterThan(PresidentialRecall.MaxRecallSeconds(1))
        );

        Assert.That(PresidentialRecall.MinLeapSeconds, Is.GreaterThan(0f));
        Assert.That(
            PresidentialRecall.MaxLeapSeconds,
            Is.GreaterThan(PresidentialRecall.MinLeapSeconds)
        );
        float longestLeapCells = PresidentialRecall.MaxLeapSeconds
            * PresidentialRecall.LeapCellsPerSecond;
        Assert.That(longestLeapCells, Is.GreaterThanOrEqualTo(GridSystem.RowCount / 2f));
    }

    [Test]
    public void TheLegClockAnnouncesItselfBeforeItExpires()
    {
        Assert.That(EscortSeries.FinalWarningRounds, Is.GreaterThan(0));
        Assert.That(
            EscortSeries.FinalWarningRounds,
            Is.LessThan(EscortSeries.RoundsPerLeg),
            "A warning fired on the opening round is not a warning."
        );

        // Rounds remaining must fall by exactly one a round so the threshold equality check fires once per leg.
        int remaining = EscortSeries.RoundsPerLeg;
        int announcements = 0;
        while (remaining > 0)
        {
            remaining--;
            if (remaining == EscortSeries.FinalWarningRounds)
                announcements++;
        }
        Assert.That(announcements, Is.EqualTo(1));
    }

    [Test]
    public void TheHudCarriesTheFullScreenLegClockCall()
    {
        const string hudPath = "Assets/UI/Game/GameHUD.uxml";
        var hud = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(
            hudPath
        );
        Assert.That(hud, Is.Not.Null, $"Could not import {hudPath}.");

        UnityEngine.UIElements.TemplateContainer tree = hud.Instantiate();
        UnityEngine.UIElements.VisualElement alert =
            UnityEngine.UIElements.UQueryExtensions.Q(tree, "escort-alert");
        UnityEngine.UIElements.VisualElement label =
            UnityEngine.UIElements.UQueryExtensions.Q(tree, "escort-alert-label");

        UnityEngine.UIElements.VisualElement detail =
            UnityEngine.UIElements.UQueryExtensions.Q(tree, "escort-alert-detail");

        Assert.That(alert, Is.Not.Null);
        Assert.That(label, Is.Not.Null);
        Assert.That(detail, Is.Not.Null);
        Assert.That(
            alert.ClassListContains("hidden"),
            Is.True,
            "The call starts down; the round that needs it raises it."
        );
        Assert.That(
            alert.pickingMode,
            Is.EqualTo(UnityEngine.UIElements.PickingMode.Ignore),
            "It lies over the board, so it must not eat clicks meant for units."
        );
    }

    [Test]
    public void EveryLegEndingHasAHeadlineForBothSeats()
    {
        foreach (
            EscortLegReason reason in (EscortLegReason[])
                System.Enum.GetValues(typeof(EscortLegReason))
        )
        {
            if (reason == EscortLegReason.None)
                continue;

            EscortLegResult won = EscortLegResult.Won(GameLoop.HostTeamIndex, reason);
            string winner = GameLoop.DescribeLegHeadline(won, GameLoop.HostTeamIndex);
            string loser = GameLoop.DescribeLegHeadline(won, GameLoop.OpponentTeamIndex);

            Assert.That(winner, Is.Not.Empty, $"{reason} has no winning headline.");
            Assert.That(loser, Is.Not.Empty, $"{reason} has no losing headline.");
            Assert.That(
                winner,
                Is.Not.EqualTo(loser),
                $"{reason} tells both seats the same thing."
            );
        }

        Assert.That(
            GameLoop.DescribeLegHeadline(
                EscortLegResult.Level(EscortLegReason.GroundCovered),
                GameLoop.HostTeamIndex
            ),
            Is.Not.Empty,
            "A level decider still has to say so."
        );
    }

    [Test]
    public void TheGuardOrbHugsItsUnitAndCarriesNoCollider()
    {
        GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
            PresidentPrefabPath
        );
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        try
        {
            instance.transform.position = Vector3.zero;
            CapsuleCollider hitbox = instance.GetComponent<CapsuleCollider>();
            Assert.That(hitbox, Is.Not.Null, "A unit's hitbox is the capsule the shell has to track.");

            GuardOrbVisual orb = GuardOrbVisual.Attach(instance);
            orb.SetGuarded(true);

            Transform shell = instance.transform.Find(GuardOrbVisual.GameObjectName);
            Assert.That(shell, Is.Not.Null, "A guarded unit has to carry a shell.");

            Collider shellCollider = shell.GetComponent<Collider>();
            Assert.That(
                shellCollider == null || !shellCollider.enabled,
                Is.True,
                "An indicator that bullets and targeting casts can hit is not an indicator."
            );

            Bounds settled = SettleShell(orb, shell);
            Assert.That(
                settled.size.x,
                Is.EqualTo(hitbox.radius * 2f * GuardOrbVisual.HitboxScale).Within(0.05f)
            );
            Assert.That(
                settled.size.y,
                Is.EqualTo(Mathf.Max(hitbox.height, hitbox.radius * 2f) * GuardOrbVisual.HitboxScale)
                    .Within(0.05f)
            );
            Assert.That(settled.size.x, Is.EqualTo(settled.size.z).Within(0.01f));
            Assert.That(settled.size.y, Is.GreaterThan(settled.size.x));
            Assert.That(
                settled.Contains(hitbox.bounds.min) && settled.Contains(hitbox.bounds.max),
                Is.True
            );
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    private static Bounds SettleShell(GuardOrbVisual orb, Transform shell)
    {
        const System.Reflection.BindingFlags Hidden =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(GuardOrbVisual).GetField("bloom", Hidden).SetValue(orb, 1f);
        typeof(GuardOrbVisual).GetMethod("Draw", Hidden).Invoke(orb, null);
        return shell.GetComponent<Renderer>().bounds;
    }

    [Test]
    public void TheRecallHalvesIncomingDamageAndClosesToOneRing()
    {
        Assert.That(PresidentialRecall.DamageTakenMultiplier, Is.EqualTo(0.5f));
        Assert.That(PresidentialRecall.RecallRingRadiusCells, Is.EqualTo(1));

        Assert.That(
            GridSystem.GetSquareFootprint(
                new Vector2Int(7, 5),
                PresidentialRecall.RecallRingRadiusCells
            ).Count - 1,
            Is.GreaterThanOrEqualTo(RosterRules.UnitsPerPlayer - 1)
        );
    }

    // === PRECOMPUTED DODGE NEED ===

    private static List<(int team, bool cancels)> Surviving(
        params (int team, bool cancels)[] plans
    ) =>
        GameLoop.ActivationsSurvivingAlliedCancels(
            plans.ToList(),
            plan => plan.team,
            plan => plan.cancels
        );

    [Test]
    public void CloseRanksDropsItsOwnCrewsPlansBeforeTheDodgeWindowOpens()
    {
        List<(int team, bool cancels)> surviving = Surviving(
            (GameLoop.HostTeamIndex, true),
            (GameLoop.HostTeamIndex, false),
            (GameLoop.OpponentTeamIndex, false)
        );

        Assert.That(
            surviving,
            Is.EquivalentTo(
                new[] { (GameLoop.HostTeamIndex, true), (GameLoop.OpponentTeamIndex, false) }
            ),
            "A plan Close Ranks cancels never fires, so it must not telegraph or ask for a dive."
        );
    }

    [Test]
    public void EveryPlanSurvivesWhenNoCrewCallsCloseRanks()
    {
        Assert.That(
            Surviving((GameLoop.HostTeamIndex, false), (GameLoop.OpponentTeamIndex, false)),
            Is.EquivalentTo(
                new[] { (GameLoop.HostTeamIndex, false), (GameLoop.OpponentTeamIndex, false) }
            )
        );
    }

    [Test]
    public void OneCrewsCloseRanksLeavesTheOtherCrewsPlansAlone()
    {
        Assert.That(
            Surviving((GameLoop.HostTeamIndex, true), (GameLoop.OpponentTeamIndex, true)),
            Is.EquivalentTo(
                new[] { (GameLoop.HostTeamIndex, true), (GameLoop.OpponentTeamIndex, true) }
            )
        );
    }
}
