using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[TestFixture]
[Category("Tutorial")]
public class TutorialSandboxEditModeTests
{
    private const string CatalogPath = "Assets/UnitStats/AllUnits.asset";

    [TearDown]
    public void TearDown()
    {
        TutorialSession.End();
    }

    private static UnitData LoadTutorialUnit()
    {
        UnitDatabase catalog = AssetDatabase.LoadAssetAtPath<UnitDatabase>(CatalogPath);
        Assert.That(catalog?.units, Is.Not.Null, $"Could not load {CatalogPath}.");
        Assert.That(
            catalog.units.Count,
            Is.GreaterThan(TutorialSession.TutorialUnitIndex),
            "The tutorial unit index must exist in the live catalog."
        );
        return catalog.units[TutorialSession.TutorialUnitIndex];
    }

    [Test]
    public void TutorialUnitIsTheSoldierAndItsAbilityOpensADodgeWindow()
    {
        UnitData unit = LoadTutorialUnit();

        // Roster indices are a serialized contract; a catalog reorder must fail here.
        Assert.That(unit.unitName, Is.EqualTo("Soldier"));

        // Without a response range the tutorial's dodge lesson never opens a dodge window.
        Assert.That(
            unit.responseRange,
            Is.GreaterThan(0f),
            $"{unit.abilityName} must alert its targets for the tutorial's dodge lesson."
        );
        Assert.That(unit.selectAbilitySquare, Is.True, "The taught ability targets a cell.");
    }

    [Test]
    public void LessonsFieldTheirScriptedCrewsAndResetOnReplay()
    {
        UnitDatabase catalog = AssetDatabase.LoadAssetAtPath<UnitDatabase>(CatalogPath);
        TutorialSession.Begin();
        CheckBoard(new[] { 0, 4 }, new Vector2Int(8, 1), new Vector2Int(7, 1), new Vector2Int(8, 4));
        TutorialSession.Advance();
        CheckBoard(new[] { 4, 3 }, new Vector2Int(8, 3), new Vector2Int(6, 2), new Vector2Int(7, 6));
        TutorialSession.Advance();
        CheckBoard(new[] { 4 }, new Vector2Int(9, 1), new Vector2Int(9, 5));
        TutorialSession.Begin();
        Assert.That(TutorialSession.Current, Is.EqualTo(TutorialSession.Lesson.Battling));
        TutorialSession.End();
        Assert.That(GameLoop.UnitsPerTeamThisMatch, Is.EqualTo(RosterRules.UnitsPerPlayer));

        void CheckBoard(int[] expected, params Vector2Int[] cells)
        {
            int[] roster = TutorialSession.BuildRoster();
            Assert.That(RosterRules.Validate(roster, catalog.units).IsValid, Is.True);
            Assert.That(roster.Take(expected.Length), Is.EqualTo(expected));
            Assert.That(roster[TutorialSession.SoldierSlot], Is.EqualTo(TutorialSession.TutorialUnitIndex));
            var layout = TutorialSession.CreateSpawnLayout();
            Assert.That(layout.SelectMany(team => team), Is.EqualTo(cells));
            for (int team = 0; team < GameLoop.TeamCount; team++)
                Assert.That(layout[team].Length, Is.EqualTo(GameLoop.UnitsForTeamThisMatch(team)));
        }
    }

    [Test]
    public void MatchOptionsAreEliminationAgainstAiWithoutFog()
    {
        MatchOptions options = TutorialSession.BuildMatchOptions();

        Assert.That(options.gameMode, Is.EqualTo(GameMode.Elimination));
        Assert.That(options.IsBotMatch, Is.True, "The sandbox runs as a single-client host match.");
        Assert.That(
            options.fogOfWar,
            Is.False,
            "Hiding the opponent would hide the lesson; fog is left for real matches."
        );
    }

    [Test]
    public void LessonCaptionsAreShortLabelsUnderTheirDiagrams()
    {
        string[] lessons =
        {
            TutorialDirector.AutoShootLesson,
            TutorialDirector.EnemyDodgedLesson,
            TutorialDirector.ClosingLesson,
        };

        foreach (string line in lessons)
        {
            Assert.That(line, Is.Not.Empty);
            Assert.That(line.Trim(), Is.EqualTo(line));
            Assert.That(
                line,
                Does.Not.Contain("—").And.Not.Contain("–").And.Not.EndWith("."),
                "A caption names the diagram above it; it is not a sentence to read."
            );
            Assert.That(
                line.Split(' ').Length,
                Is.LessThanOrEqualTo(6),
                "The diagram carries the lesson, so its caption stays a glance long."
            );
        }

        Assert.That(lessons.Distinct().Count(), Is.EqualTo(lessons.Length));
        Assert.That(
            TutorialDirector.ClosingLesson,
            Does.Contain(RosterRules.UnitsPerPlayer.ToString()),
            "The closing card states the real crew size, which follows the roster rule."
        );
    }

    [Test]
    public void TutorialEndsOnItsOwnResultRatherThanAVictory()
    {
        MatchResult result = MatchResult.ForWinner(
            GameLoop.HostTeamIndex,
            MatchResultReason.TutorialComplete
        );

        Assert.That(result.IsValid, Is.True);
        Assert.That(
            result.GetStatusForTeam(GameLoop.HostTeamIndex),
            Is.EqualTo("Tutorial complete."),
            "The sandbox closes because the lessons ran out, so it must not claim a win."
        );
        Assert.That(
            result.GetStatusForTeam(GameLoop.OpponentTeamIndex),
            Is.EqualTo(result.GetStatusForTeam(GameLoop.HostTeamIndex)),
            "The result reads the same from either seat because nobody actually won."
        );
    }
}
