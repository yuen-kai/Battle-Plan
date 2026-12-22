using System;
using System.Collections.Generic;
using UnityEngine;

public enum RoadReward : byte
{
    Unit,
    Mode,
    Fog,
}

public readonly struct TrophyMilestone
{
    public readonly int Trophies;
    public readonly RoadReward Reward;
    public readonly int UnitIndex;
    public readonly GameMode Mode;

    private TrophyMilestone(int trophies, RoadReward reward, int unitIndex, GameMode mode)
    {
        Trophies = trophies;
        Reward = reward;
        UnitIndex = unitIndex;
        Mode = mode;
    }

    public static TrophyMilestone ForUnit(int trophies, int unitIndex) =>
        new(trophies, RoadReward.Unit, unitIndex, GameMode.Elimination);

    public static TrophyMilestone ForMode(int trophies, GameMode mode) =>
        new(trophies, RoadReward.Mode, -1, mode);

    public static TrophyMilestone ForFog(int trophies, GameMode mode) =>
        new(trophies, RoadReward.Fog, -1, mode);
}

// Stored in PlayerPrefs, like GameSettings.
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

    public const GameMode StarterMode = GameMode.Elimination;

    public static readonly IReadOnlyList<TrophyMilestone> Road = new[]
    {
        TrophyMilestone.ForUnit(60, 4),
        TrophyMilestone.ForFog(120, GameMode.Elimination),
        TrophyMilestone.ForUnit(190, 5),
        TrophyMilestone.ForUnit(270, 6),
        TrophyMilestone.ForMode(360, GameMode.KingOfTheHill),
        TrophyMilestone.ForUnit(460, 7),
        TrophyMilestone.ForFog(570, GameMode.KingOfTheHill),
        TrophyMilestone.ForUnit(690, 8),
        TrophyMilestone.ForUnit(820, 9),
        TrophyMilestone.ForMode(960, GameMode.EscortThePresident),
        TrophyMilestone.ForUnit(1110, 10),
        TrophyMilestone.ForFog(1270, GameMode.EscortThePresident),
        TrophyMilestone.ForUnit(1440, 11),
    };

    public static event Action Changed;

    public static int Trophies => PlayerPrefs.GetInt(TrophiesKey, 0);
    public static int BestTrophies => Mathf.Max(Trophies, PlayerPrefs.GetInt(BestTrophiesKey, 0));

    public static GameMode GameMode
    {
        get
        {
            GameMode stored = (GameMode)PlayerPrefs.GetInt(GameModeKey, (int)StarterMode);
            GameMode sanitized = new MatchOptions { gameMode = stored }.Sanitized().gameMode;
            return IsModeUnlocked(sanitized) ? sanitized : StarterMode;
        }
        set => Store(() => PlayerPrefs.SetInt(GameModeKey, (int)value));
    }

    public static bool FogOfWar
    {
        get => PlayerPrefs.GetInt(FogOfWarKey, 1) != 0 && IsFogUnlocked(GameMode);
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

    // Keyed by asset name rather than catalog index so purchases survive the catalog being reordered.
    public static int GetUnitLevel(UnitData unit)
    {
        if (unit == null)
            return 0;
        return Mathf.Clamp(PlayerPrefs.GetInt(UnitLevelKeyPrefix + unit.name, 0), 0, MaxUnitLevel);
    }

    // Price of the level after currentLevel, or -1 at the top.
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
            if (milestone.Reward == RoadReward.Unit && milestone.UnitIndex == unitIndex)
                return milestone.Trophies;
        }
        return -1;
    }

    public static bool IsUnlocked(int unitIndex) => IsReached(UnlockThreshold(unitIndex));

    public static int ModeThreshold(GameMode mode) =>
        mode == StarterMode ? 0 : RewardThreshold(RoadReward.Mode, mode);

    public static int FogThreshold(GameMode mode) => RewardThreshold(RoadReward.Fog, mode);

    public static bool IsModeUnlocked(GameMode mode) => IsReached(ModeThreshold(mode));

    public static bool IsFogUnlocked(GameMode mode) => IsModeUnlocked(mode) && IsReached(FogThreshold(mode));

    private static int RewardThreshold(RoadReward reward, GameMode mode)
    {
        foreach (TrophyMilestone milestone in Road)
        {
            if (milestone.Reward == reward && milestone.Mode == mode)
                return milestone.Trophies;
        }
        return -1;
    }

    private static bool IsReached(int threshold) => threshold >= 0 && BestTrophies >= threshold;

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

    public static bool TryGetNextMilestone(out TrophyMilestone milestone) =>
        TryGetNextMilestone(null, out milestone);

    public static bool TryGetNextMilestone(RoadReward? reward, out TrophyMilestone milestone)
    {
        int best = BestTrophies;
        foreach (TrophyMilestone candidate in Road)
        {
            if (best < candidate.Trophies && (reward == null || candidate.Reward == reward))
            {
                milestone = candidate;
                return true;
            }
        }
        milestone = default;
        return false;
    }

    // Milestones reached but not yet celebrated on the home screen, oldest first.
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

    // Sets trophies and best trophies to exactly this count, so unlocks above it lock again.
    // A forward jump leaves the milestone landed on unrevealed so the home screen celebrates it.
    public static void SetProgress(int trophies)
    {
        int target = Mathf.Max(0, trophies);
        bool forward = target > BestTrophies;
        Store(() =>
        {
            PlayerPrefs.SetInt(TrophiesKey, target);
            PlayerPrefs.SetInt(BestTrophiesKey, target);
            int unlocked = UnlockedMilestoneCount;
            bool landedOnMilestone = unlocked > 0 && Road[unlocked - 1].Trophies == target;
            int revealed = Mathf.Min(PlayerPrefs.GetInt(RevealedUnlocksKey, 0), unlocked);
            if (forward)
                revealed = landedOnMilestone ? unlocked - 1 : unlocked;
            PlayerPrefs.SetInt(RevealedUnlocksKey, revealed);
        });
    }

    public static int TrophyChangeFor(bool won, bool draw)
    {
        if (draw)
            return 0;
        return won ? TrophiesForWin : TrophiesForLoss;
    }

    // Returns the change actually made after the zero floor.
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

    // Slots holding a locked or unknown unit fall back to the first unlocked unit not already fielded.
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
