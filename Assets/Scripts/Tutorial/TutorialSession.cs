using System.Collections.Generic;
using UnityEngine;

// The tutorial player is always the loopback host, so this state is read statically rather than replicated.
public static class TutorialSession
{
    public const string CompletedPreferenceKey = "BattlePlan.Tutorial.Completed";

    public enum Lesson { Battling, UsingAbilities, DodgingAbilities }

    public static Lesson Current { get; private set; }
    public static int SoldierSlot => Current == Lesson.Battling ? 1 : 0;
    public static int UnitsPerTeam => Current == Lesson.DodgingAbilities ? 1 : 2;
    public const int TutorialUnitIndex = 4;
    public const float PlanningSeconds = 600f;
    public static readonly Vector2Int GrenadeTarget = new(8, 6);

    public static bool IsActive { get; private set; }

    // Set once the join screen starts this session's loopback host, so a scene re-enable cannot start a second.
    public static bool HostStartRequested { get; set; }

    public static bool HasCompleted => PlayerPrefs.GetInt(CompletedPreferenceKey, 0) != 0;

    public static void Begin()
    {
        Current = Lesson.Battling;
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

    public static void Advance()
    {
        if (Current != Lesson.DodgingAbilities)
            Current++;
    }

    public static int[] BuildRoster()
    {
        return Current switch
        {
            Lesson.Battling => RosterRules.BuildPreferredRoster(0, TutorialUnitIndex),
            Lesson.UsingAbilities => RosterRules.BuildPreferredRoster(TutorialUnitIndex, 3),
            _ => RosterRules.BuildPreferredRoster(TutorialUnitIndex),
        };
    }

    public static List<Vector2Int[]> CreateSpawnLayout()
    {
        return Current switch
        {
            Lesson.Battling => new()
            {
                new Vector2Int[] { new(8, 1), new(7, 1) },
                new Vector2Int[] { new(8, 4) },
            },
            Lesson.UsingAbilities => new()
            {
                new Vector2Int[] { new(8, 3), new(6, 2) },
                new Vector2Int[] { new(7, 6) },
            },
            _ => new()
            {
                new Vector2Int[] { new(9, 1) },
                new Vector2Int[] { new(9, 5) },
            },
        };
    }
}
