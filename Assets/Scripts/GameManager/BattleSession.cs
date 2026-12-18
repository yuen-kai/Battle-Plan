using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A trophy match started from the home screen's Battle button: the saved crew and mode against a
/// bot crew drawn from the player's own unlocks on a random board. Like the tutorial, the player is
/// always the loopback host, so the match reads this state statically and character selection is
/// skipped.
/// </summary>
public static class BattleSession
{
    private const double NextUnlockChance = 0.15;

    public static bool IsActive { get; private set; }
    public static bool HostStartRequested { get; set; }
    public static bool ResultRecorded { get; private set; }
    public static int LastTrophyChange { get; private set; }
    public static MatchOptions Options { get; private set; }
    public static int[] HostRoster { get; private set; }
    public static int[] BotRoster { get; private set; }

    public static void Begin(IReadOnlyList<UnitData> catalog)
    {
        System.Random random = new();
        List<MapDefinition> maps = MapCatalog.ForOrientation(
            MobileDisplay.IsHandheld && !MobileDisplay.IsLandscapeLayout
        );
        Options = new MatchOptions
        {
            gameMode = PlayerProfile.GameMode,
            opponentType = OpponentType.AI,
            fogOfWar = PlayerProfile.FogOfWar,
            mapId = maps[random.Next(maps.Count)].Id,
        }.Sanitized();
        HostRoster = PlayerProfile.GetCrew(catalog);
        BotRoster = BuildBotRoster(catalog, random);
        IsActive = true;
        HostStartRequested = false;
        ResultRecorded = false;
        LastTrophyChange = 0;
        MatchOptions.SetCurrent(Options);
    }

    public static int[] BuildBotRoster(IReadOnlyList<UnitData> catalog, System.Random random)
    {
        int[] drawn = RosterRules.BuildRandomRoster(catalog, random, include: PlayerProfile.IsUnlocked);
        if (drawn.Length == 0)
            return drawn;

        int[] roster = new int[RosterRules.UnitsPerPlayer];
        for (int slot = 0; slot < roster.Length; slot++)
            roster[slot] = drawn[slot % drawn.Length];

        if (
            PlayerProfile.TryGetNextMilestone(out TrophyMilestone next)
            && RosterRules.IsUnitEligible(catalog, next.UnitIndex)
            && random.NextDouble() < NextUnlockChance
        )
            roster[SlotSharingClass(catalog, roster, next.UnitIndex, random)] = next.UnitIndex;
        return roster;
    }

    private static int SlotSharingClass(
        IReadOnlyList<UnitData> catalog,
        int[] roster,
        int unitIndex,
        System.Random random
    )
    {
        UnitClass unitClass = catalog[unitIndex].unitClass;
        List<int> matches = new();
        for (int slot = 0; slot < roster.Length; slot++)
        {
            if (catalog[roster[slot]].unitClass == unitClass)
                matches.Add(slot);
        }
        return matches.Count > 0 ? matches[random.Next(matches.Count)] : random.Next(roster.Length);
    }

    public static void End()
    {
        IsActive = false;
        HostStartRequested = false;
        ResultRecorded = false;
    }

    public static void ConfigureTeams(ulong hostClientId)
    {
        GameLoop.ResetMatchState();
        EscortSeries.End();
        MatchOptions.SetCurrent(Options);
        GameLoop.ConfigureTeam(GameLoop.HostTeamIndex, hostClientId, HostRoster);
        GameLoop.ConfigureTeam(GameLoop.OpponentTeamIndex, GameLoop.BotParticipantId, BotRoster);
    }

    public static int RecordResult(bool won, bool draw)
    {
        if (!IsActive || ResultRecorded)
            return 0;
        ResultRecorded = true;
        LastTrophyChange = PlayerProfile.RecordResult(won, draw);
        return LastTrophyChange;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearRuntimeState()
    {
        End();
        LastTrophyChange = 0;
        HostRoster = null;
        BotRoster = null;
    }
}
