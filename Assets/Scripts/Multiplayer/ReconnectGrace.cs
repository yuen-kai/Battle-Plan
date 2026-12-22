using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum ReconnectSeatStatus : byte
{
    Unknown,
    Connected,
    AwaitingRejoin,
    Forfeited,
}

// NGO issues a fresh client ID per connection, so seats are keyed on the reconnect token from the approval
// payload; the client ID only caches whichever connection currently holds the seat.
public sealed class ReconnectGrace
{
    public const float GraceSeconds = 45f;

    private sealed class Seat
    {
        public int TeamIndex;
        public string Token;
        public ulong ClientId;
        public ReconnectSeatStatus Status;
        public double GraceDeadline;
    }

    private readonly Dictionary<ulong, string> tokensByClientId = new();
    private readonly Dictionary<int, Seat> seatsByTeam = new();

    private static ReconnectGrace server = new();

    public static ReconnectGrace Server => server;

    // Same rate as NGO ServerTime but a different epoch: never mix the two in one subtraction.
    public static double Now => Time.realtimeSinceStartupAsDouble;

    public static void ResetServer()
    {
        server = new ReconnectGrace();
    }

    public void RegisterConnection(ulong clientId, string token)
    {
        if (!ReconnectSession.IsValidToken(token))
        {
            tokensByClientId.Remove(clientId);
            return;
        }

        tokensByClientId[clientId] = token;
    }

    public bool TryGetRegisteredToken(ulong clientId, out string token)
    {
        return tokensByClientId.TryGetValue(clientId, out token);
    }

    // Remote human seats only: the host's seat cannot outlive the session it would rejoin.
    public void BeginMatch(IEnumerable<(int teamIndex, ulong clientId)> humanSeats)
    {
        seatsByTeam.Clear();
        if (humanSeats == null)
            return;

        foreach ((int teamIndex, ulong clientId) in humanSeats)
        {
            if (teamIndex < 0 || !tokensByClientId.TryGetValue(clientId, out string token))
                continue;

            seatsByTeam[teamIndex] = new Seat
            {
                TeamIndex = teamIndex,
                Token = token,
                ClientId = clientId,
                Status = ReconnectSeatStatus.Connected,
                GraceDeadline = 0d,
            };
        }
    }

    // Identities are kept so a fresh match can rebind them.
    public void EndMatch()
    {
        seatsByTeam.Clear();
    }

    public int SeatCount => seatsByTeam.Count;

    // False for bots, seatless connections and deliberate leavers; callers fall through to an immediate forfeit.
    public bool TryBeginGrace(ulong clientId, double now, out int teamIndex)
    {
        teamIndex = -1;
        Seat seat = FindSeat(ReconnectSeatStatus.Connected, entry => entry.ClientId == clientId);
        if (seat == null)
            return false;

        tokensByClientId.Remove(clientId);
        seat.Status = ReconnectSeatStatus.AwaitingRejoin;
        seat.GraceDeadline = now + GraceSeconds;
        teamIndex = seat.TeamIndex;
        return true;
    }

    // Refuses unknown tokens, occupied seats and closed windows so a stale or hostile client cannot take another crew.
    public bool TryClaimSeat(string token, ulong claimantClientId, double now, out int teamIndex)
    {
        teamIndex = -1;
        if (!ReconnectSession.IsValidToken(token))
            return false;

        Seat seat = FindSeat(
            ReconnectSeatStatus.AwaitingRejoin,
            entry => string.Equals(entry.Token, token, StringComparison.Ordinal)
        );
        if (seat == null || now >= seat.GraceDeadline)
            return false;

        seat.ClientId = claimantClientId;
        seat.Status = ReconnectSeatStatus.Connected;
        seat.GraceDeadline = 0d;
        tokensByClientId[claimantClientId] = token;
        teamIndex = seat.TeamIndex;
        return true;
    }

    public bool Forfeit(ulong clientId)
    {
        Seat seat = seatsByTeam.Values.FirstOrDefault(entry =>
            entry.Status != ReconnectSeatStatus.Forfeited && entry.ClientId == clientId
        );
        tokensByClientId.Remove(clientId);
        if (seat == null)
            return false;

        seat.Status = ReconnectSeatStatus.Forfeited;
        seat.GraceDeadline = 0d;
        return true;
    }

    // Marks the seat forfeited so the match ends exactly once however often this is polled.
    public bool TryConsumeExpiredSeat(double now, out int teamIndex)
    {
        teamIndex = -1;
        Seat seat = FindSeat(
            ReconnectSeatStatus.AwaitingRejoin,
            entry => now >= entry.GraceDeadline
        );
        if (seat == null)
            return false;

        seat.Status = ReconnectSeatStatus.Forfeited;
        seat.GraceDeadline = 0d;
        teamIndex = seat.TeamIndex;
        return true;
    }

    // Dev hook for expiry tests.
    public bool ExpireNow(double now)
    {
        Seat seat = FindSeat(ReconnectSeatStatus.AwaitingRejoin, _ => true);
        if (seat == null)
            return false;

        seat.GraceDeadline = now;
        return true;
    }

    public bool IsAwaitingRejoin =>
        seatsByTeam.Values.Any(entry => entry.Status == ReconnectSeatStatus.AwaitingRejoin);

    public int AwaitingTeamIndex =>
        FindSeat(ReconnectSeatStatus.AwaitingRejoin, _ => true)?.TeamIndex ?? -1;

    public double RemainingSeconds(double now)
    {
        Seat seat = FindSeat(ReconnectSeatStatus.AwaitingRejoin, _ => true);
        return seat == null ? 0d : Math.Max(0d, seat.GraceDeadline - now);
    }

    public ReconnectSeatStatus GetSeatStatus(int teamIndex)
    {
        return seatsByTeam.TryGetValue(teamIndex, out Seat seat)
            ? seat.Status
            : ReconnectSeatStatus.Unknown;
    }

    public bool TryGetSeatClientId(int teamIndex, out ulong clientId)
    {
        if (
            seatsByTeam.TryGetValue(teamIndex, out Seat seat)
            && seat.Status == ReconnectSeatStatus.Connected
        )
        {
            clientId = seat.ClientId;
            return true;
        }

        clientId = default;
        return false;
    }

    public string Describe(double now)
    {
        if (seatsByTeam.Count == 0)
            return "no held seats";

        return string.Join(
            ", ",
            seatsByTeam
                .OrderBy(entry => entry.Key)
                .Select(entry =>
                    entry.Value.Status == ReconnectSeatStatus.AwaitingRejoin
                        ? $"team {entry.Key}=awaiting rejoin ({Math.Max(0d, entry.Value.GraceDeadline - now):0.#}s left)"
                        : $"team {entry.Key}={entry.Value.Status} (client {entry.Value.ClientId})"
                )
        );
    }

    private Seat FindSeat(ReconnectSeatStatus status, Func<Seat, bool> predicate)
    {
        return seatsByTeam
            .OrderBy(entry => entry.Key)
            .Select(entry => entry.Value)
            .FirstOrDefault(seat => seat.Status == status && predicate(seat));
    }
}
