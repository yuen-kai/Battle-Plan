using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A trophy match started from the home screen's Battle button: the saved crew and mode against a
/// random bot crew on a random board. Like the tutorial, the player is always the loopback host,
/// so the match reads this state statically and character selection is skipped.
/// </summary>
public static class BattleSession
{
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
        IReadOnlyList<MapDefinition> maps = MapCatalog.All;
        Options = new MatchOptions
        {
            gameMode = PlayerProfile.GameMode,
            opponentType = OpponentType.AI,
            fogOfWar = PlayerProfile.FogOfWar,
            mapId = maps[random.Next(maps.Count)].Id,
        }.Sanitized();
        HostRoster = PlayerProfile.GetCrew(catalog);
        BotRoster = RosterRules.BuildRandomRoster(catalog, random);
        IsActive = true;
        HostStartRequested = false;
        ResultRecorded = false;
        LastTrophyChange = 0;
        MatchOptions.SetCurrent(Options);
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
