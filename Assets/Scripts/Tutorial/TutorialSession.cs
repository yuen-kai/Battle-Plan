using System.Collections.Generic;
using UnityEngine;

// The tutorial player is always the loopback host, so this state is read statically rather than replicated.
public static class TutorialSession
{
    public const string CompletedPreferenceKey = "BattlePlan.Tutorial.Completed";

    // Rosters stay full length so roster validation and GameLoop.ConfigureTeam are untouched; only spawning changes.
    public const int UnitsPerTeam = 1;

    // Soldier: its Grenade reaches across the spawn gap and opens a dodge window, which the script relies on.
    public const int TutorialUnitIndex = 4;

    // The tutorial hides the timer and ends each round on lock-in.
    public const float PlanningSeconds = 600f;

    // Column 6 has no walls at any row. Five cells apart is outside Soldier targetRange (4) and inside
    // Grenade abilitySquareRange (5).
    public static readonly Vector2Int PlayerSpawn = new(6, 2);
    public static readonly Vector2Int EnemySpawn = new(6, 7);

    public static bool IsActive { get; private set; }

    // Set once the join screen starts this session's loopback host, so a scene re-enable cannot start a second.
    public static bool HostStartRequested { get; set; }

    public static bool HasCompleted => PlayerPrefs.GetInt(CompletedPreferenceKey, 0) != 0;

    public static void Begin()
    {
        IsActive = true;
        HostStartRequested = false;
    }

    public static void End()
    {
        IsActive = false;
        HostStartRequested = false;
    }

    public static void MarkCompleted()
    {
        PlayerPrefs.SetInt(CompletedPreferenceKey, 1);
        PlayerPrefs.Save();
    }

    public static MatchOptions BuildMatchOptions()
    {
        return new MatchOptions
        {
            gameMode = GameMode.Elimination,
            opponentType = OpponentType.AI,
            fogOfWar = false,
        }.Sanitized();
    }

    public static int[] BuildRoster()
    {
        return RosterRules.BuildPreferredRoster(TutorialUnitIndex);
    }

    public static List<Vector2Int[]> CreateSpawnLayout()
    {
        List<Vector2Int[]> layout = new(GameLoop.TeamCount);
        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            layout.Add(
                new[] { teamIndex == GameLoop.HostTeamIndex ? PlayerSpawn : EnemySpawn }
            );
        }
        return layout;
    }
}
