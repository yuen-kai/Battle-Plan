using System.Collections.Generic;

// Always seats the player as host, mirroring a second-seat recording. Loopback host only, so read
// statically rather than replicated.
public static class ReplayCopySession
{
    private static readonly List<ReplayRound> rounds = new();

    public static bool IsActive { get; private set; }

    // Set once the join screen starts this copy's host, so a re-enable cannot start a second.
    public static bool HostStartRequested { get; set; }

    public static bool SeatMirrored { get; private set; }
    public static MatchOptions Options { get; private set; }
    public static MatchResult Result { get; private set; }
    public static HillControlState FinalHill { get; private set; }

    // A round and a time in it, or -1 for the results.
    public static int ResumeRound { get; private set; } = -1;
    public static float ResumeTime { get; private set; }

    public static IReadOnlyList<ReplayRound> Rounds => rounds;

    public static void Begin(
        IEnumerable<ReplayRound> line,
        MatchOptions options,
        MatchResult result,
        int localTeamIndex,
        HillControlState finalHill,
        int resumeRound,
        float resumeTime
    )
    {
        SeatMirrored = localTeamIndex != GameLoop.HostTeamIndex;
        rounds.Clear();
        foreach (ReplayRound round in line)
            rounds.Add(SeatMirrored ? round.MirrorTeams() : round);

        options.opponentType = OpponentType.AI;
        options.fogOfWar = false;
        Options = options.Sanitized();
        Result = SeatMirrored ? MirrorResult(result) : result;
        FinalHill =
            SeatMirrored && finalHill.Status == HillControlStatus.Controlled
                ? new HillControlState(finalHill.Status, Mirror(finalHill.ControllingTeamIndex), finalHill.Streak)
                : finalHill;
        ResumeRound = resumeRound;
        ResumeTime = resumeTime;
        HostStartRequested = false;
        IsActive = true;
    }

    public static void End()
    {
        IsActive = false;
        HostStartRequested = false;
        SeatMirrored = false;
        ResumeRound = -1;
        rounds.Clear();
    }

    public static int CameraSeat(int teamIndex) =>
        IsActive && SeatMirrored ? Mirror(teamIndex) : teamIndex;

    public static int[] BuildRoster(int teamIndex)
    {
        int[] roster = new int[RosterRules.UnitsPerPlayer];
        for (int slot = 0; slot < roster.Length; slot++)
            roster[slot] = -1;

        int fallback = 0;
        if (rounds.Count > 0)
        {
            foreach (ReplayUnit unit in rounds[0].units)
            {
                if (unit.teamIndex != teamIndex || unit.catalogIndex < 0)
                    continue;
                if (unit.rosterSlot < roster.Length)
                    roster[unit.rosterSlot] = unit.catalogIndex;
                fallback = unit.catalogIndex;
            }
        }

        for (int slot = 0; slot < roster.Length; slot++)
        {
            if (roster[slot] < 0)
                roster[slot] = fallback;
        }
        return roster;
    }

    public static MatchResult MirrorResult(MatchResult result) =>
        result.HasWinner ? MatchResult.ForWinner(Mirror(result.WinningTeamIndex), result.Reason) : result;

    private static int Mirror(int teamIndex) => GameLoop.TeamCount - 1 - teamIndex;
}
