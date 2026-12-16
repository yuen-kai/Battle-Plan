using System;
using System.Collections.Generic;
using UnityEngine;

public readonly struct TrophyMilestone
{
    public readonly int Trophies;
    public readonly int UnitIndex;

    public TrophyMilestone(int trophies, int unitIndex)
    {
        Trophies = trophies;
        UnitIndex = unitIndex;
    }
}

/// <summary>
/// What the player carries between matches: their crew, the mode and fog they queue into, their
/// trophy count, their bucks and the cosmetic level they have bought for each unit. Stored in
/// PlayerPrefs, like <see cref="GameSettings"/>. Unlocks follow the best trophy count ever reached,
/// so dropping trophies never takes a unit away.
/// </summary>
public static class PlayerProfile
{
    public const string TrophiesKey = "BattlePlan.Profile.Trophies";
    public const string BestTrophiesKey = "BattlePlan.Profile.BestTrophies";
    public const string CrewKey = "BattlePlan.Profile.Crew";
    public const string GameModeKey = "BattlePlan.Profile.GameMode";
    public const string FogOfWarKey = "BattlePlan.Profile.FogOfWar";
    public const string RevealedUnlocksKey = "BattlePlan.Profile.RevealedUnlocks";
    public const string BucksKey = "BattlePlan.Profile.Bucks";
    public const string UnitLevelKeyPrefix = "BattlePlan.Profile.UnitLevel.";

    public const int StarterUnitCount = 4;
    public const int TrophiesForWin = 30;
    public const int TrophiesForLoss = -15;
    public const int BucksForWin = 30;
    public const int BucksForPlaying = 10;
    public const int MaxUnitLevel = 3;

    private static readonly int[] LevelCosts = { 50, 125, 250 };

    public static readonly IReadOnlyList<TrophyMilestone> Road = new[]
    {
        new TrophyMilestone(60, 4),
        new TrophyMilestone(150, 5),
        new TrophyMilestone(270, 6),
        new TrophyMilestone(420, 7),
        new TrophyMilestone(600, 8),
        new TrophyMilestone(810, 9),
        new TrophyMilestone(1050, 10),
        new TrophyMilestone(1320, 11),
    };

    public static event Action Changed;

    public static int Trophies => PlayerPrefs.GetInt(TrophiesKey, 0);
    public static int BestTrophies => Mathf.Max(Trophies, PlayerPrefs.GetInt(BestTrophiesKey, 0));

    public static GameMode GameMode
    {
        get
        {
            GameMode stored = (GameMode)PlayerPrefs.GetInt(GameModeKey, (int)GameMode.Elimination);
            return new MatchOptions { gameMode = stored }.Sanitized().gameMode;
        }
        set => Store(() => PlayerPrefs.SetInt(GameModeKey, (int)value));
    }

    public static bool FogOfWar
    {
        get => PlayerPrefs.GetInt(FogOfWarKey, 1) != 0;
        set => Store(() => PlayerPrefs.SetInt(FogOfWarKey, value ? 1 : 0));
    }

    public static int Bucks => Mathf.Max(0, PlayerPrefs.GetInt(BucksKey, 0));

    public static int BucksFor(bool won) => won ? BucksForWin : BucksForPlaying;

    public static int AwardBucks(bool won)
    {
        int earned = BucksFor(won);
        int total = Bucks + earned;
        Store(() => PlayerPrefs.SetInt(BucksKey, total));
        return earned;
    }

    /// <summary>
    /// Keyed by the unit's asset name rather than its catalog index: a purchase must survive the
    /// catalog being reordered, which only costs a saved crew its slot order.
    /// </summary>
    public static int GetUnitLevel(UnitData unit)
    {
        if (unit == null)
            return 0;
        return Mathf.Clamp(PlayerPrefs.GetInt(UnitLevelKeyPrefix + unit.name, 0), 0, MaxUnitLevel);
    }

    /// <summary>Price of the level after <paramref name="currentLevel"/>, or -1 at the top.</summary>
    public static int UpgradeCost(int currentLevel)
    {
        return currentLevel >= 0 && currentLevel < MaxUnitLevel ? LevelCosts[currentLevel] : -1;
    }

    public static bool TryBuyLevel(UnitData unit)
    {
        int level = GetUnitLevel(unit);
        int cost = UpgradeCost(level);
        int balance = Bucks;
        if (unit == null || cost < 0 || balance < cost)
            return false;
        Store(() =>
        {
            PlayerPrefs.SetInt(BucksKey, balance - cost);
            PlayerPrefs.SetInt(UnitLevelKeyPrefix + unit.name, level + 1);
        });
        return true;
    }

    public static int UnlockThreshold(int unitIndex)
    {
        if (unitIndex < StarterUnitCount)
            return 0;
        foreach (TrophyMilestone milestone in Road)
        {
            if (milestone.UnitIndex == unitIndex)
                return milestone.Trophies;
        }
        return -1;
    }

    public static bool IsUnlocked(int unitIndex)
    {
        int threshold = UnlockThreshold(unitIndex);
        return threshold >= 0 && BestTrophies >= threshold;
    }

    public static int UnlockedMilestoneCount
    {
        get
        {
            int best = BestTrophies;
            int count = 0;
            foreach (TrophyMilestone milestone in Road)
            {
                if (best >= milestone.Trophies)
                    count++;
            }
            return count;
        }
    }

    public static bool TryGetNextMilestone(out TrophyMilestone milestone)
    {
        int best = BestTrophies;
        foreach (TrophyMilestone candidate in Road)
        {
            if (best < candidate.Trophies)
            {
                milestone = candidate;
                return true;
            }
        }
        milestone = default;
        return false;
    }

    /// <summary>Milestones reached but not yet celebrated on the home screen, oldest first.</summary>
    public static List<TrophyMilestone> TakeUnrevealedUnlocks()
    {
        int revealed = Mathf.Clamp(PlayerPrefs.GetInt(RevealedUnlocksKey, 0), 0, Road.Count);
        int unlocked = UnlockedMilestoneCount;
        List<TrophyMilestone> pending = new();
        for (int index = revealed; index < unlocked; index++)
            pending.Add(Road[index]);
        if (pending.Count > 0)
            Store(() => PlayerPrefs.SetInt(RevealedUnlocksKey, unlocked));
        return pending;
    }

    public static int TrophyChangeFor(bool won, bool draw)
    {
        if (draw)
            return 0;
        return won ? TrophiesForWin : TrophiesForLoss;
    }

    /// <summary>Applies a result and returns the change actually made after the zero floor.</summary>
    public static int RecordResult(bool won, bool draw)
    {
        int before = Trophies;
        int after = Mathf.Max(0, before + TrophyChangeFor(won, draw));
        int best = Mathf.Max(BestTrophies, after);
        Store(() =>
        {
            PlayerPrefs.SetInt(TrophiesKey, after);
            PlayerPrefs.SetInt(BestTrophiesKey, best);
        });
        return after - before;
    }

    /// <summary>
    /// The saved crew, repaired against the catalog and the player's unlocks. Slots holding a locked
    /// or unknown unit fall back to the first unlocked unit not already fielded.
    /// </summary>
    public static int[] GetCrew(IReadOnlyList<UnitData> catalog)
    {
        int[] crew = ParseCrew(PlayerPrefs.GetString(CrewKey, string.Empty));
        List<int> unlocked = new();
        for (int unitIndex = 0; catalog != null && unitIndex < catalog.Count; unitIndex++)
        {
            if (IsSelectable(catalog, unitIndex))
                unlocked.Add(unitIndex);
        }

        for (int slot = 0; slot < crew.Length; slot++)
        {
            if (IsSelectable(catalog, crew[slot]))
                continue;
            crew[slot] = -1;
            foreach (int candidate in unlocked)
            {
                if (Array.IndexOf(crew, candidate) < 0)
                {
                    crew[slot] = candidate;
                    break;
                }
            }
            if (crew[slot] < 0 && unlocked.Count > 0)
                crew[slot] = unlocked[slot % unlocked.Count];
        }
        return crew;
    }

    public static void SetCrew(IReadOnlyList<int> crew)
    {
        if (crew == null || crew.Count != RosterRules.UnitsPerPlayer)
            return;
        Store(() => PlayerPrefs.SetString(CrewKey, string.Join(",", crew)));
    }

    public static bool IsSelectable(IReadOnlyList<UnitData> catalog, int unitIndex)
    {
        return catalog != null
            && unitIndex >= 0
            && unitIndex < catalog.Count
            && catalog[unitIndex] != null
            && catalog[unitIndex].IsRosterEligible
            && IsUnlocked(unitIndex);
    }

    private static int[] ParseCrew(string stored)
    {
        int[] crew = new int[RosterRules.UnitsPerPlayer];
        string[] parts = stored.Split(',', StringSplitOptions.RemoveEmptyEntries);
        for (int slot = 0; slot < crew.Length; slot++)
            crew[slot] = slot < parts.Length && int.TryParse(parts[slot], out int unitIndex) ? unitIndex : slot;
        return crew;
    }

    private static void Store(Action write)
    {
        write();
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearRuntimeState()
    {
        Changed = null;
    }
}
