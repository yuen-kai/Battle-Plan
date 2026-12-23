using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum MessagePerspective
{
    Neutral,
    Friendly,
    Enemy,
}

public enum MatchOutcome : byte
{
    None,
    Win,
    Draw,
}

public enum MatchResultReason : byte
{
    None,
    Elimination,
    SimultaneousElimination,
    KingOfTheHill,
    DisconnectForfeit,

    EscortSeries,
    EscortStalemate,

    TutorialComplete,
}

public struct MatchResult : INetworkSerializable, System.IEquatable<MatchResult>
{
    public MatchOutcome Outcome;
    public MatchResultReason Reason;
    public int WinningTeamIndex;

    public bool HasWinner => Outcome == MatchOutcome.Win;
    public bool IsValid =>
        Outcome switch
        {
            MatchOutcome.Win => (
                WinningTeamIndex == GameLoop.HostTeamIndex
                || WinningTeamIndex == GameLoop.OpponentTeamIndex
            )
                && Reason != MatchResultReason.None
                && Reason != MatchResultReason.SimultaneousElimination,
            MatchOutcome.Draw => WinningTeamIndex == GameLoop.NoHillController
                && (
                    Reason == MatchResultReason.SimultaneousElimination
                    || Reason == MatchResultReason.EscortStalemate
                ),
            _ => false,
        };

    private MatchResult(MatchOutcome outcome, MatchResultReason reason, int winningTeamIndex)
    {
        Outcome = outcome;
        Reason = reason;
        WinningTeamIndex = winningTeamIndex;
    }

    public static MatchResult ForWinner(int winningTeamIndex, MatchResultReason reason)
    {
        MatchResult result = new(MatchOutcome.Win, reason, winningTeamIndex);
        if (!result.IsValid)
            throw new System.ArgumentException(
                "Winner and result reason must describe a valid win."
            );
        return result;
    }

    public static MatchResult Draw(MatchResultReason reason)
    {
        MatchResult result = new(MatchOutcome.Draw, reason, GameLoop.NoHillController);
        if (!result.IsValid)
            throw new System.ArgumentException("Draw reason must describe a valid draw.");
        return result;
    }

    public string GetStatusForTeam(int localTeamIndex)
    {
        if (!IsValid)
            return "Match complete.";
        if (Reason == MatchResultReason.TutorialComplete)
            return "Tutorial complete.";
        if (Outcome == MatchOutcome.Draw)
        {
            return Reason switch
            {
                MatchResultReason.SimultaneousElimination => "Draw — both crews eliminated.",
                MatchResultReason.EscortStalemate =>
                    "Draw — both motorcades ended the decider level.",
                _ => "Draw.",
            };
        }

        string status = WinningTeamIndex == localTeamIndex ? "You win!" : "You lose!";
        return Reason switch
        {
            MatchResultReason.KingOfTheHill =>
                $"{status} Held the hill for {GameLoop.HillControlRoundsToWin} consecutive rounds.",
            MatchResultReason.DisconnectForfeit => $"{status} Opponent disconnected.",
            MatchResultReason.EscortSeries =>
                $"{status} Escort series {EscortSeries.GetLegWins(localTeamIndex)}"
                + $"–{EscortSeries.GetLegWins(GameLoop.GetEnemyTeamIndex(localTeamIndex))}.",
            _ => status,
        };
    }

    public string GetHeadlineForTeam(int localTeamIndex)
    {
        if (!IsValid || Reason == MatchResultReason.TutorialComplete)
            return "Complete";
        if (Outcome == MatchOutcome.Draw)
            return "Draw";
        return WinningTeamIndex == localTeamIndex ? "Victory" : "Defeat";
    }

    public string GetDeciderLabel()
    {
        return Reason switch
        {
            MatchResultReason.Elimination or MatchResultReason.SimultaneousElimination =>
                "Elimination",
            MatchResultReason.KingOfTheHill => "King of the hill",
            MatchResultReason.DisconnectForfeit => "Forfeit",
            MatchResultReason.EscortSeries or MatchResultReason.EscortStalemate =>
                "Escort series",
            MatchResultReason.TutorialComplete => "Training",
            _ => "Match complete",
        };
    }

    public string GetReasonForTeam(int localTeamIndex)
    {
        if (!IsValid || Reason == MatchResultReason.TutorialComplete)
            return GetStatusForTeam(localTeamIndex);

        if (Outcome == MatchOutcome.Draw)
        {
            return Reason switch
            {
                MatchResultReason.SimultaneousElimination =>
                    "Both crews went down in the same round.",
                MatchResultReason.EscortStalemate =>
                    "Both motorcades ended the decider level together.",
                _ => "Neither crew could take it.",
            };
        }

        bool won = WinningTeamIndex == localTeamIndex;
        return Reason switch
        {
            MatchResultReason.KingOfTheHill => won
                ? $"You held the hill for {GameLoop.HillControlRoundsToWin} consecutive rounds."
                : "The hill was held against you for "
                    + $"{GameLoop.HillControlRoundsToWin} consecutive rounds.",
            MatchResultReason.DisconnectForfeit => won
                ? "Your opponent disconnected."
                : "Your seat dropped out of the match.",
            MatchResultReason.EscortSeries =>
                $"Escort series {EscortSeries.GetLegWins(localTeamIndex)}"
                + $"–{EscortSeries.GetLegWins(GameLoop.GetEnemyTeamIndex(localTeamIndex))}.",
            _ => won ? "The enemy crew is down." : "Your crew is down.",
        };
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer)
        where T : IReaderWriter
    {
        byte serializedOutcome = (byte)Outcome;
        byte serializedReason = (byte)Reason;
        serializer.SerializeValue(ref serializedOutcome);
        serializer.SerializeValue(ref serializedReason);
        serializer.SerializeValue(ref WinningTeamIndex);

        if (serializer.IsReader)
        {
            Outcome = (MatchOutcome)serializedOutcome;
            Reason = (MatchResultReason)serializedReason;
        }
    }

    public bool Equals(MatchResult other)
    {
        return Outcome == other.Outcome
            && Reason == other.Reason
            && WinningTeamIndex == other.WinningTeamIndex;
    }

    public override bool Equals(object obj)
    {
        return obj is MatchResult other && Equals(other);
    }

    public override int GetHashCode()
    {
        return System.HashCode.Combine(Outcome, Reason, WinningTeamIndex);
    }
}

public enum HillControlStatus : byte
{
    Empty,
    Contested,
    Controlled,
}

public struct HillControlState : INetworkSerializable, System.IEquatable<HillControlState>
{
    public HillControlStatus Status;
    public int ControllingTeamIndex;
    public int Streak;

    public static HillControlState Empty => new(HillControlStatus.Empty, -1, 0);

    public HillControlState(HillControlStatus status, int controllingTeamIndex, int streak)
    {
        bool validControl =
            status == HillControlStatus.Controlled
            && (
                controllingTeamIndex == GameLoop.HostTeamIndex
                || controllingTeamIndex == GameLoop.OpponentTeamIndex
            );
        Status = validControl
            ? HillControlStatus.Controlled
            : (
                status == HillControlStatus.Contested
                    ? HillControlStatus.Contested
                    : HillControlStatus.Empty
            );
        ControllingTeamIndex = validControl ? controllingTeamIndex : -1;
        Streak = validControl ? Mathf.Max(1, streak) : 0;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer)
        where T : IReaderWriter
    {
        byte serializedStatus = (byte)Status;
        serializer.SerializeValue(ref serializedStatus);
        serializer.SerializeValue(ref ControllingTeamIndex);
        serializer.SerializeValue(ref Streak);

        if (serializer.IsReader)
            this = new HillControlState(
                (HillControlStatus)serializedStatus,
                ControllingTeamIndex,
                Streak
            );
    }

    public bool Equals(HillControlState other)
    {
        return Status == other.Status
            && ControllingTeamIndex == other.ControllingTeamIndex
            && Streak == other.Streak;
    }

    public override bool Equals(object obj)
    {
        return obj is HillControlState other && Equals(other);
    }

    public override int GetHashCode()
    {
        return System.HashCode.Combine(Status, ControllingTeamIndex, Streak);
    }
}

public struct EscortState : INetworkSerializable, System.IEquatable<EscortState>
{
    public int LegNumber;
    public int HostLegWins;
    public int OpponentLegWins;
    public int RoundsRemaining;

    // Replicated so both peers deploy from the same coin result.
    public int FirstEscortTeamIndex;

    public static EscortState Empty => new(0, 0, 0, 0, GameLoop.HostTeamIndex);

    public EscortState(
        int legNumber,
        int hostLegWins,
        int opponentLegWins,
        int roundsRemaining,
        int firstEscortTeamIndex
    )
    {
        LegNumber = Mathf.Max(0, legNumber);
        HostLegWins = Mathf.Max(0, hostLegWins);
        OpponentLegWins = Mathf.Max(0, opponentLegWins);
        RoundsRemaining = Mathf.Max(0, roundsRemaining);
        FirstEscortTeamIndex =
            firstEscortTeamIndex == GameLoop.OpponentTeamIndex
                ? GameLoop.OpponentTeamIndex
                : GameLoop.HostTeamIndex;
    }

    public bool IsRunning => LegNumber > 0;

    public int LegWinsFor(int teamIndex) =>
        teamIndex == GameLoop.OpponentTeamIndex ? OpponentLegWins : HostLegWins;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer)
        where T : IReaderWriter
    {
        serializer.SerializeValue(ref LegNumber);
        serializer.SerializeValue(ref HostLegWins);
        serializer.SerializeValue(ref OpponentLegWins);
        serializer.SerializeValue(ref RoundsRemaining);
        serializer.SerializeValue(ref FirstEscortTeamIndex);

        if (serializer.IsReader)
        {
            this = new EscortState(
                LegNumber,
                HostLegWins,
                OpponentLegWins,
                RoundsRemaining,
                FirstEscortTeamIndex
            );
        }
    }

    public bool Equals(EscortState other)
    {
        return LegNumber == other.LegNumber
            && HostLegWins == other.HostLegWins
            && OpponentLegWins == other.OpponentLegWins
            && RoundsRemaining == other.RoundsRemaining
            && FirstEscortTeamIndex == other.FirstEscortTeamIndex;
    }

    public override bool Equals(object obj)
    {
        return obj is EscortState other && Equals(other);
    }

    public override int GetHashCode()
    {
        return System.HashCode.Combine(
            LegNumber,
            HostLegWins,
            OpponentLegWins,
            RoundsRemaining,
            FirstEscortTeamIndex
        );
    }
}

public class GameLoop : NetworkBehaviour
{
    // === EXPLICIT DEV MODE (no-mouse input, fast-forward, self-run) ===
    // Local MPPM connectivity is configured separately and must never turn this on.
    public static bool devMode = false;

    // Execution fast-forward, applied via Time.timeScale while devMode is on; reset to 1 otherwise.
    public static float devSpeedMultiplier = 6f;

    // Diagnostic: server seconds the last dev planning phase waited for the agent's submit.
    public static float lastPlanningSeconds;

    // Server-only: paths queued by DevInput, plus a flag that ends the otherwise unbounded dev planning wait.
    private PathsDict devSubmittedPaths;
    private bool devEndPlanningNow;

    // Dev-mode dodge phase control (mirrors the planning model: wait for an explicit submit).
    private bool devDodgeSubmitted;

    public enum Phase
    {
        Idle,
        Waiting,
        Planning,
        Dodging,
        Executing,
        Activating,
    }

    // Current round-loop phase, observable by dev tooling.
    public static Phase currentPhase = Phase.Idle;

    // === ABILITY / DODGE PHASE (server-only round state) ===
    // Ability plans ride in PathsDict as (true, [startCell, targetSquare]); movement plans are (false, [cells...]).
    // Enemies within an ability's responseRange get a dodge window whose dive replaces their planned move and ability.
    public Dictionary<int, HashSet<GameObject>> dodgeAlerted; // logical team -> alerted units

    // dodgeAlerted only exists while the window is open, possibly for zero frames, so round-scoped
    // observers read this instead. Cleared as each round opens.
    private readonly HashSet<int> dodgeAlertedTeamsThisRound = new();
    public bool WasTeamAlertedToDodgeThisRound(int teamIndex) =>
        dodgeAlertedTeamsThisRound.Contains(teamIndex);

    private PathsDict dodgeDivePaths;
    private readonly HashSet<int> dodgeResponsesReceived = new();

    // The latest executed round's orders as committed before any dive, and the dives that replaced them.
    // Kept through the next planning phase; cleared whenever the board is rebuilt.
    public PathsDict RoundCommittedOrders { get; private set; }
    public PathsDict RoundDives { get; } = new();
    public int RoundCommittedNumber { get; private set; }

    // Each unit and the board's walls as they stood when the latest round's orders were committed.
    public Dictionary<GameObject, (Vector2Int cell, float health, int cooldownRounds, bool alive)> RoundStartUnits { get; } = new();
    public HashSet<Vector2Int> RoundStartWalls { get; } = new();

    private void ClearRoundRecord()
    {
        RoundCommittedOrders = null;
        RoundDives.Clear();
        RoundCommittedNumber = 0;
        RoundStartUnits.Clear();
        RoundStartWalls.Clear();
    }

    private void CaptureRoundStart()
    {
        RoundStartUnits.Clear();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            foreach (GameObject unit in GetTeamUnits(teamIndex))
            {
                if (unit == null)
                    continue;
                RoundStartUnits[unit] = (
                    GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit)),
                    unit.GetComponent<Health>()?.CurrentHealth ?? 0f,
                    unit.GetComponent<Unit>()?.AbilityCooldownRoundsRemaining ?? 0,
                    unit.activeSelf
                );
            }
        }
        RoundStartWalls.Clear();
        RoundStartWalls.UnionWith(wallLayout);
    }
    private int maxDiveRangeThisRound;

    public const float DodgeRecoverySeconds = 2f;

    // Server time the open dodge window closes on (0 outside a window) and its telegraphs, kept so a
    // seat reclaimed inside the window is handed the same window back.
    private double dodgeWindowEndTime;
    private readonly HashSet<int> dodgeCasterTeams = new();
    private readonly List<(
        Vector3 origin,
        Vector3 square,
        float radiusCells,
        bool line,
        bool smokeScreen,
        bool cone,
        float coneHalfSpreadDegrees,
        int casterTeamIndex
    )> activeTelegraphs = new();

    // Shield Wall telegraphs keep the caster itself rather than a shape on the deck.
    private readonly List<(
        NetworkObject caster,
        Vector3 square,
        int teamIndex
    )> activeShieldTelegraphs = new();

    // Only shown to seats that could already see the caster, since the route starts on it.
    private readonly List<(
        GameObject caster,
        Vector3[] points,
        AbilityPathKind kind,
        int casterTeamIndex
    )> activeTelegraphPaths = new();
    private static readonly List<Vector3> telegraphPathPoints = new();
    private int runningAbilities;

    public const float AbilityLandingReturnFireSeconds = 1.5f;

    private float returnFireWindowUntil;

    private bool IsReturnFireWindowOpen => Time.time < returnFireWindowUntil;

    // === UNIT OVERLAP (server-only round state) ===
    // No two units share a cell; a unit arriving on an occupied cell is shoved aside.

    public const int MaxDisplacementSteps = 3;

    private const float DisplacementSlideSeconds = 0.3f;

    private bool resolvingOverlaps;

    // Shoves run concurrently, so each destination stays reserved until its slide lands.
    private readonly Dictionary<GameObject, Vector2Int> unitsBeingShoved = new();

    // The cell each unit has held without interruption; in a meeting the holder keeps it.
    private readonly Dictionary<GameObject, Vector2Int> heldCells = new();

    // Planned stop cells of units still under movement orders; nobody is shoved onto one.
    private readonly Dictionary<GameObject, Vector2Int> plannedEndCells = new();

    // Reported once each rather than on every retry frame.
    private readonly HashSet<GameObject> unitsWithNowhereToGo = new();

    // Smoke never enters wallLayout, physics, or pathing. Each deployment expires independently;
    // activeSmokeCells is their flattened union, rebuilt whenever a deployment is added or culled.
    private const int SmokeDeploymentRounds = 2;

    private sealed class SmokeDeployment
    {
        public readonly HashSet<Vector2Int> Cells;
        public int RoundsRemaining;

        public SmokeDeployment(HashSet<Vector2Int> cells, int roundsRemaining)
        {
            Cells = cells;
            RoundsRemaining = roundsRemaining;
        }
    }

    private readonly List<SmokeDeployment> smokeDeployments = new();
    private readonly HashSet<Vector2Int> activeSmokeCells = new();
    private bool acceptingSmokeRegistrations;

    // Client-side public smoke mirror plus telegraph visuals spawned by client RPCs.
    private readonly HashSet<Vector2Int> clientSmokeCells = new();
    private readonly HashSet<GameObject> smokeConcealedUnits = new();
    private readonly List<GameObject> clientTelegraphs = new();
    private GameObject clientSmokeVisualRoot;
    private SmokeScreenVisual clientSmokeVisual;
    private Coroutine clientSmokeVisionCoroutine;

    // Match-scoped clone of the active map carrying destroyed walls and the sandbox's edited walls, so neither
    // mutates the canonical MapCatalog entry. Built independently per peer, since MapCatalog.Active is per-peer.
    private MapDefinition wallDestructionMap;

    // Rescanned from CoverVariant components every match: CleanupAllNetworkObjects destroys walls between rematches.
    private readonly Dictionary<Vector2Int, GameObject> wallInstancesByCell = new();

    public UnitDatabase allUnits;

    public Color executingMoves;
    public List<Material> teamMaterials;

    // Logical teams. Participant IDs identify humans or the bot in match state only; the bot
    // sentinel is never passed to NGO ownership, RPC targeting, or connected-client APIs.
    public const int HostTeamIndex = 0;
    public const int OpponentTeamIndex = 1;
    public const int TeamCount = 2;
    public const ulong BotParticipantId = ulong.MaxValue;
    public const int NoHillController = -1;
    public const int HillControlRoundsToWin = 3;
    public const string ThreatenedDodgeGuidance = "DODGE now — drag flashing units to safety";
    public const string CasterDodgeGuidance = "Opponent is dodging your ability";
    public const string NeutralDodgeGuidance = "Waiting for dodge response";

    public static readonly int[] DefaultBotRoster = RosterRules.BuildPreferredRoster(
        2,
        3,
        4,
        0,
        1
    );
    public static readonly int[] DevHostRoster = RosterRules.BuildPreferredRoster(4, 1, 2, 0, 3);
    public static readonly int[] DevOpponentRoster = RosterRules.BuildPreferredRoster(
        2,
        3,
        4,
        0,
        1
    );
    public static readonly int[] DevBotHostRoster = RosterRules.BuildPreferredRoster(3, 4, 2, 0, 1);

    public static List<string> teamNames = new() { "BlueTeam", "RedTeam" };

    // Runtime unit objects are indexed by logical team, not participant/owner ID.
    public static Dictionary<int, GameObject[]> allTeamUnitObjects = new();
    private static readonly Dictionary<int, ulong> teamParticipants = new();
    private static readonly Dictionary<int, int[]> teamRosters = new();

    // Level Layout (col, row) from bottom left corner
    public static float cellSize = 2.7f;
    public static Rect gridBounds => new(
        new Vector2(0, 0),
        new Vector2(GridSystem.ColumnCount - 1, GridSystem.RowCount - 1) * cellSize
            + new Vector2(0.1f, 0.1f)
    );

    public static HashSet<Vector2Int> KingOfTheHillCells => MapCatalog.Active.HillCells;

    [SerializeField]
    private GameObject wallPrefab;
    public static HashSet<Vector2Int> wallLayout => MapCatalog.Active.Walls;

    private List<Vector2Int[]> spawns = CreateSpawnLayout(UseDevSpawnLayout());

#if UNITY_EDITOR
    // DEV: keep the production deployment in dev mode. Set before the Game scene loads.
    public static bool devUseProductionSpawns;

    // DEV: the crew a dev match fields, by catalogue index; null leaves the dev rosters alone. Set before the host starts.
    public static int[] devHostRosterOverride;
    public static int[] devOpponentRosterOverride;

#endif

    public static int[] ResolveDevRoster(int teamIndex, int[] configured)
    {
#if UNITY_EDITOR
        int[] chosen =
            teamIndex == HostTeamIndex ? devHostRosterOverride : devOpponentRosterOverride;
        if (chosen != null && chosen.Length == RosterRules.UnitsPerPlayer)
            return chosen;
#endif
        return configured;
    }

    private static bool UseDevSpawnLayout()
    {
#if UNITY_EDITOR
        if (devUseProductionSpawns)
            return false;
#endif
        return devMode;
    }

    // Rosters stay the configured length; the tutorial and character sandboxes just spawn fewer.
    public static int UnitsPerTeamThisMatch =>
        TutorialSession.IsActive ? TutorialSession.UnitsPerTeam
        : SandboxSession.IsActive ? SandboxSession.UnitsForTeam(HostTeamIndex)
        : RosterRules.UnitsPerPlayer;

    public static int UnitsForTeamThisMatch(int teamIndex)
    {
        if (TutorialSession.IsActive)
            return teamIndex == HostTeamIndex ? TutorialSession.UnitsPerTeam : 1;
        return SandboxSession.IsActive
            ? SandboxSession.UnitsForTeam(teamIndex)
            : UnitsPerTeamThisMatch;
    }

    private static List<Vector2Int[]> CreateSpawnLayout(bool useDevLayout)
    {
        if (TutorialSession.IsActive)
            return TutorialSession.CreateSpawnLayout();
        if (SandboxSession.IsActive)
            return SandboxSession.CreateSpawnLayout();

        return CreateSpawnLayout(
            MatchOptions.Current.gameMode,
            EscortSeries.LegNumber,
            useDevLayout
        );
    }

    // Public so the lobby preview draws the deployment from the same routine the match uses.
    public static List<Vector2Int[]> CreateSpawnLayout(
        GameMode gameMode,
        int legNumber,
        bool useDevLayout = false
    )
    {
        if (gameMode == GameMode.EscortThePresident)
            return EscortSeries.CreateSpawnLayout(legNumber);

        List<Vector2Int[]> layout = new(TeamCount);
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            layout.Add(
                CreateSpawnPositions(
                    useDevLayout,
                    teamIndex,
                    RosterRules.UnitsPerPlayer
                )
            );
        }
        return layout;
    }

    public static Vector2Int[] CreateSpawnPositions(
        bool useDevLayout,
        int teamIndex,
        int unitCount
    )
    {
        if (teamIndex < 0 || teamIndex >= TeamCount)
            throw new System.ArgumentOutOfRangeException(nameof(teamIndex));
        if (unitCount <= 0)
            throw new System.ArgumentOutOfRangeException(nameof(unitCount));

        return useDevLayout
            ? CreateDevSpawnPositions(teamIndex, unitCount)
            : CreateProductionSpawnPositions(teamIndex, unitCount);
    }

    private static Vector2Int[] CreateProductionSpawnPositions(int teamIndex, int unitCount)
    {
        Vector2Int? band = MapCatalog.Active.HostDeploymentColumns;
        int minimumColumn = band?.x ?? (unitCount <= GridSystem.ColumnCount - 4 ? 2 : 0);
        int maximumColumn = band?.y ?? (GridSystem.ColumnCount - 1 - minimumColumn);
        int availableColumns = maximumColumn - minimumColumn + 1;
        if (unitCount > availableColumns)
        {
            throw new System.InvalidOperationException(
                $"Cannot place {unitCount} distinct units on a {GridSystem.ColumnCount}-column deployment row."
            );
        }

        int row = teamIndex == HostTeamIndex ? 0 : GridSystem.RowCount - 1;
        Vector2Int[] positions = new Vector2Int[unitCount];
        for (int index = 0; index < unitCount; index++)
        {
            float progress = unitCount == 1 ? 0.5f : index / (float)(unitCount - 1);
            int column = Mathf.RoundToInt(Mathf.Lerp(minimumColumn, maximumColumn, progress));
            if (teamIndex == OpponentTeamIndex)
                column = GridSystem.ColumnCount - 1 - column;
            positions[index] = new Vector2Int(column, row);
        }
        return positions;
    }

    private static Vector2Int[] CreateDevSpawnPositions(int teamIndex, int unitCount)
    {
        Vector2Int[] testAnchors =
            teamIndex == HostTeamIndex
                ? new[]
                {
                    new Vector2Int(4, 3),
                    new Vector2Int(7, 5),
                    new Vector2Int(10, 3),
                    new Vector2Int(2, 2),
                    new Vector2Int(12, 2),
                }
                : new[]
                {
                    new Vector2Int(8, 6),
                    new Vector2Int(7, 6),
                    new Vector2Int(6, 6),
                    new Vector2Int(12, 7),
                    new Vector2Int(2, 7),
                };

        Vector2Int centring = new(
            (MapDefinition.ScratchColumnCount - GridSystem.ColumnCount) / 2,
            (MapDefinition.ScratchRowCount - GridSystem.RowCount) / 2
        );
        List<Vector2Int> positions = new(unitCount);
        foreach (Vector2Int anchor in testAnchors)
        {
            if (positions.Count == unitCount)
                return positions.ToArray();
            positions.Add(anchor - centring);
        }
        if (positions.Count == unitCount)
            return positions.ToArray();

        int halfRow = GridSystem.RowCount / 2;
        int preferredRow = teamIndex == HostTeamIndex ? halfRow - 2 : halfRow + 1;
        IEnumerable<int> candidateRows =
            teamIndex == HostTeamIndex
                ? Enumerable.Range(0, halfRow)
                : Enumerable.Range(halfRow, GridSystem.RowCount - halfRow);
        candidateRows = candidateRows
            .OrderBy(row => Mathf.Abs(row - preferredRow))
            .ThenBy(row => row);
        IEnumerable<int> candidateColumns = Enumerable
            .Range(0, GridSystem.ColumnCount)
            .OrderBy(column => Mathf.Abs(column - GridSystem.ColumnCount / 2))
            .ThenBy(column => column);

        foreach (int row in candidateRows)
        {
            foreach (int column in candidateColumns)
            {
                Vector2Int candidate = new(column, row);
                if (
                    positions.Contains(candidate)
                    || wallLayout.Contains(candidate)
                    || KingOfTheHillCells.Contains(candidate)
                )
                {
                    continue;
                }

                positions.Add(candidate);
                if (positions.Count == unitCount)
                    return positions.ToArray();
            }
        }

        throw new System.InvalidOperationException(
            $"The dev deployment area has fewer than {unitCount} valid spawn cells for team {teamIndex}."
        );
    }

    // Only the angle is authored; the position is solved from the viewport the HUD leaves (FramedCameraPosition).
    private readonly Quaternion[] cameraRotations =
    {
        new(0.59543306f, 0f, 0f, 0.8034049f),
        new(0f, 0.80340505f, -0.5954329f, 0f),
    };

    // Fraction of each half-extent; keeps the phase tab off the far row.
    private const float BoardFramingMargin = 0.06f;
    private const float BoardContentHeight = 4.5f;

    private int framedCameraTeamIndex = -1;
    private Vector3 framedCameraPosition;
    private bool matchBucksAwarded;

    // Game Settings
    const float planningTimePerUnit = 9f;
    const float minimumPlanningTime = 12f;
    const float planningUndoGraceSeconds = 1f;

    // Actions
    public static System.Action<bool> OrderAllowShooting;
    public static System.Action<bool> OrderStillShooting;
    public static System.Action OrderContinueShooting;

    private readonly Dictionary<int, PathsDict> submittedTeamPaths = new();
    private readonly Dictionary<int, int> latestTeamPlanVersions = new();
    private readonly Dictionary<int, PathsDict> retractedTeamPathFallbacks = new();
    private readonly Dictionary<
        GameObject,
        (Vector3 position, Quaternion rotation)
    > unitSpawnTransforms = new();
    private BotPlayer botPlayer;
    private TutorialDirector tutorialDirector;
    private SandboxDirector sandboxDirector;

    // Held so the sandbox can stop a finished round loop before starting the next one.
    private Coroutine gameLoopCoroutine;

    // Served at the next round boundary so a rebuild never lands mid-execution.
    private bool sandboxRebuildPending;
    private int roundNumber;
    private bool planningChangesOpen;
    private double planningDeadline;

    // === KING OF THE HILL ===
    // Lives on the always-visible GameLoop object so fog NetworkHide never drops a control update.
    private readonly NetworkVariable<HillControlState> replicatedHillControl = new(
        HillControlState.Empty
    );
    private HillControlDisplay hillOverlay;
    private Coroutine hillFillCoroutine;
    private static Color HillUncontestedColour => TeamPalette.HillUnclaimed;

    // === ESCORT THE PRESIDENT ===
    private readonly NetworkVariable<EscortState> replicatedEscortState = new(EscortState.Empty);
    private readonly Dictionary<int, ObjectiveOutline> escortOverlays = new();
    private int escortRoundsRemaining;
    private bool legTransitionStarted;
    private bool legRebuildPending;
    private EscortLegResult pendingLegResult;

    private const float LegIntermissionSeconds = 5f;

    private const float EscortCoinFlipSeconds = 6.6f;

    private const float EscortRoleCardSeconds = 4.4f;

    // Must clear EscortRoleBriefing.EntrySeconds, with margin for the curtain RPC arriving a frame or two late.
    private const float EscortLegCurtainSeconds = 0.22f;

    // Measured from the briefing's first frame; late enough for the rebuild's spawns to reach every client.
    private const float EscortBoardCoverSeconds = 0.8f;

    private const float LegCameraPullBack = 9f;
    private const float LegCameraLift = 4.5f;
    private const float LegCameraSettleSeconds = 1.3f;

    // -2 not yet resolved, -1 no president in the catalogue.
    private int presidentCatalogIndex = -2;
#if UNITY_EDITOR
    private readonly Dictionary<ulong, string> devHillPresentationReports = new();
#endif

    public GameObject teamCameraParent;
    public Camera TeamCamera;

#if UNITY_EDITOR
    // DEV: camera that camera-facing effects turn to instead of the board camera; only the trailer rig sets it.
    public static Camera devViewCameraOverride;
#endif

    // Camera-facing effects must face and measure depth along the camera actually recording, not assume the board camera.
    public static Camera ViewCamera
    {
        get
        {
#if UNITY_EDITOR
            if (devViewCameraOverride != null)
                return devViewCameraOverride;
#endif
            Camera board = Instance != null ? Instance.TeamCamera : null;
            return board != null ? board : Camera.main;
        }
    }

    private readonly HashSet<ulong> playAgain = new();
    private bool matchEnded;
    private bool disconnectRecoveryStarted;

    // === RECONNECT GRACE ===
    // A dropped seat holds the round loop at the round boundary. Execution and dodge windows are never
    // suspended; a drop during planning unwinds the round.
    private int rejoinHoldTeamIndex = -1;
    private double rejoinHoldDeadline;
    private readonly HashSet<ulong> pendingRejoinRestores = new();

    // A claimant approved but never finishing NGO synchronisation leaves the seat reading as filled, so the hold has its own bound.
    private const float RejoinSyncSeconds = 15f;

    // Client-side: stop retrying early enough that the lobby fallback lands inside the server's window.
    private const float ClientRejoinSafetyMarginSeconds = 5f;

    // PlanMovement submits the moment its deadline passes; below this much server time no dodge prompt is handed back.
    public const float RejoinDodgeMinimumSeconds = 1.5f;
    private const float ClientRejoinRetrySeconds = 1.5f;

    private bool IsHoldingForRejoin => rejoinHoldTeamIndex >= 0;

    // === BATTLE REPORT ===
    // Withheld until FinishGame: replicating earlier would leak the enemy's committed orders mid-match.
    private BattleReport battleReport;
    private BattleReportRound openReportRound;

    public BattleReport LastBattleReport { get; private set; }

    // === FOG OF WAR ===
    [Header("Fog of War")]
    [SerializeField]
    private GameObject fogOverlayCellPrefab;

    private const float FogUpdateIntervalSeconds = 0.15f;

    // One batched, fog-filtered snapshot per client instead of a NetworkTransform per unit: on WebGL every NGO
    // message is a reliable-ordered WebSocket frame, so message count costs more than message size.
    private const float UnitPositionSyncIntervalSeconds = 1f / 15f;
    private static int FogEdgeMaskId => Shader.PropertyToID("_EdgeMask");

    // Match-wide and server-authored so enemy NetworkHide state and every client's overlay
    // always switch together. This lives on the always-visible GameLoop scene object.
    private readonly NetworkVariable<MatchOptions> replicatedMatchOptions = new(
        MatchOptions.Default
    );
    private readonly NetworkVariable<ulong> teamZeroParticipant = new(BotParticipantId);
    private readonly NetworkVariable<ulong> teamOneParticipant = new(BotParticipantId);
    private readonly NetworkVariable<bool> fogOfWarEnabled = new(true);

    // Server: temporary visibility overrides by client (NGO) and team (targeting/bots).
    private readonly Dictionary<(GameObject unit, ulong clientId), double> forceRevealUntil = new();
    private readonly Dictionary<(GameObject unit, int teamIndex), double> forceRevealToTeamUntil =
        new();
    private readonly Dictionary<GameObject, Vector2Int> lastFogCells = new();
    private bool serverFogDirty = true;
    private Coroutine serverFogCoroutine;
    private Coroutine unitPositionSyncCoroutine;

    // Client: pooled 150-tile dark overlay from local-owned units plus the public smoke mirror.
    private readonly Dictionary<Vector2Int, Renderer> fogOverlayTiles = new();
    private MaterialPropertyBlock fogOverlayProperties;
    private GameObject fogOverlayRoot;
    private Coroutine clientFogCoroutine;

    public bool FogOfWarEnabled => fogOfWarEnabled.Value;
    public MatchOptions Options => replicatedMatchOptions.Value.Sanitized();
    public int LocalTeamIndex =>
        GetTeamIndexForClient(
            NetworkManager.Singleton != null
                ? NetworkManager.Singleton.LocalClientId
                : BotParticipantId
        );
    public int BotPlanningContributionCount => botPlayer?.PlanningContributionCount ?? 0;
    public int BotDodgeContributionCount => botPlayer?.DodgeContributionCount ?? 0;
    public int BotAbilityContributionCount => botPlayer?.AbilityContributionCount ?? 0;
    public bool BotLastPlanUsedAbility => botPlayer?.LastPlanUsedAbility ?? false;
    public int RoundNumber => roundNumber;

    // Deterministically ordered snapshot; callers cannot mutate the authoritative set.
    public IReadOnlyList<Vector2Int> ActiveSmokeCells =>
        activeSmokeCells.OrderBy(cell => cell.y).ThenBy(cell => cell.x).ToArray();

    public HillControlState HillControl => replicatedHillControl.Value;
    public MatchResult? LastMatchResult { get; private set; }
#if UNITY_EDITOR
    public int DevHillPresentationReportCount => devHillPresentationReports.Count;
    public string DevHillPresentationReport =>
        string.Join(
            " | ",
            devHillPresentationReports
                .OrderBy(entry => entry.Key)
                .Select(entry => $"client={entry.Key} {entry.Value}")
        );
#endif

    public static GameLoop Instance { get; private set; }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        Instance = this;
        TeamCamera = teamCameraParent != null ? teamCameraParent.GetComponent<Camera>() : null;
        BoardCameraController.Attach(TeamCamera);
        if (IsClient)
        {
            ReplayViewer viewer = GetComponent<ReplayViewer>();
            (viewer != null ? viewer : gameObject.AddComponent<ReplayViewer>()).Bind(this);
        }

        replicatedMatchOptions.OnValueChanged += OnMatchOptionsChanged;
        teamZeroParticipant.OnValueChanged += OnTeamParticipantChanged;
        teamOneParticipant.OnValueChanged += OnTeamParticipantChanged;
        fogOfWarEnabled.OnValueChanged += OnFogOfWarEnabledChanged;
        replicatedHillControl.OnValueChanged += OnHillControlChanged;
        replicatedEscortState.OnValueChanged += OnEscortStateChanged;
        if (NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
            NetworkManager.OnClientConnectedCallback += OnClientConnected;
        }
        matchEnded = false;
        LastMatchResult = null;
        LastBattleReport = null;
        battleReport = null;
        openReportRound = null;
        ResetReplayRecording();
        disconnectRecoveryStarted = false;
        rejoinHoldTeamIndex = -1;
        rejoinHoldDeadline = 0d;
        pendingRejoinRestores.Clear();
        GameHUDController.Instance?.HideRejoinNotice();
        smokeDeployments.Clear();
        activeSmokeCells.Clear();
        ClearSmokeScreenVisualsLocal();
        ClearWallDestructionState();
        legTransitionStarted = false;

        if (IsServer)
        {
            EnsureTeamConfiguration();
            replicatedMatchOptions.Value = MatchOptions.Current.Sanitized();
            MatchOptions.SetCurrent(replicatedMatchOptions.Value);
            teamZeroParticipant.Value = GetConfiguredParticipantId(HostTeamIndex);
            teamOneParticipant.Value = GetConfiguredParticipantId(OpponentTeamIndex);
            fogOfWarEnabled.Value = replicatedMatchOptions.Value.fogOfWar;
            replicatedHillControl.Value = HillControlState.Empty;

            if (replicatedMatchOptions.Value.IsEscort)
            {
                if (!EscortSeries.IsActive)
                    EscortSeries.Begin();
                escortRoundsRemaining = EscortSeries.RoundsPerLeg;
            }
            else
            {
                EscortSeries.End();
                escortRoundsRemaining = 0;
            }
            PublishEscortState();

            botPlayer = replicatedMatchOptions.Value.IsBotMatch
                ? new BotPlayer(this, OpponentTeamIndex)
                : null;
        }
        else
        {
            MatchOptions.SetCurrent(replicatedMatchOptions.Value);
            // Read before the layout is rebuilt, not in the value-changed callback, so a joining client never deploys from the host's default.
            if (replicatedMatchOptions.Value.IsEscort && replicatedEscortState.Value.IsRunning)
                SyncEscortSeriesFromState(replicatedEscortState.Value);
        }

        // The field initializer ran before the replicated options arrived; rebuild now that the server's map is known.
        spawns = CreateSpawnLayout(UseDevSpawnLayout());

        if (
            IsServer
            && GetHumanClientIds()
                .Any(clientId => !NetworkManager.ConnectedClients.ContainsKey(clientId))
        )
        {
            disconnectRecoveryStarted = true;
            currentPhase = Phase.Idle;
            StartCoroutine(ReturnHostToJoinGameAfterShutdown());
            return;
        }

        // The tutorial only runs on a loopback host, so one director scripts the opponent and drives the coaching.
        if (TutorialSession.IsActive && tutorialDirector == null)
            tutorialDirector = gameObject.AddComponent<TutorialDirector>();

        // Same arrangement for the sandbox, which is also loopback-host-only.
        if (SandboxSession.IsActive && sandboxDirector == null)
            sandboxDirector = gameObject.AddComponent<SandboxDirector>();

        GameHUDController.Instance?.SetMatchSummary(replicatedMatchOptions.Value);
        RefreshKingOfTheHillPresentation(replicatedHillControl.Value);
        OnEscortStateChanged(EscortState.Empty, replicatedEscortState.Value);
        Unit.RefreshAllTeamPresentation();

        if (IsServer)
            StartServerUnitPositionSync();

        if (IsClient && FogOfWarEnabled)
            StartClientFog();

        if (IsServer && ReplayCopySession.IsActive)
        {
            StartGame();
            InitializeCameraPosition();
            StartCoroutine(StandUpReplayCopy());
            return;
        }

        if (IsServer)
        {
            BeginReconnectGraceForMatch();
            StartGame();
            gameLoopCoroutine = StartCoroutine(StartGameLoopAfterFogSetup());
            InitializeCameraPosition();
        }
    }

    private IEnumerator StartGameLoopAfterFogSetup()
    {
        // Allow unit spawns and one-time setup RPCs to be queued before the first hide pass.
        yield return null;
        if (FogOfWarEnabled)
            StartServerFog();
        // Run as a child so stopping gameLoopCoroutine stops the round loop too; the sandbox rebuilds in place.
        yield return GameLoopTemp();

        // A rebuild requested mid-round whose match ended before reaching a boundary is served here.
        if (sandboxRebuildPending && IsServer && IsSpawned)
            ServeSandboxRebuildNow();
    }

    public override void OnNetworkDespawn()
    {
        replicatedMatchOptions.OnValueChanged -= OnMatchOptionsChanged;
        teamZeroParticipant.OnValueChanged -= OnTeamParticipantChanged;
        teamOneParticipant.OnValueChanged -= OnTeamParticipantChanged;
        fogOfWarEnabled.OnValueChanged -= OnFogOfWarEnabledChanged;
        replicatedHillControl.OnValueChanged -= OnHillControlChanged;
        replicatedEscortState.OnValueChanged -= OnEscortStateChanged;
        if (NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
            NetworkManager.OnClientConnectedCallback -= OnClientConnected;
        }
        if (IsServer)
            ReconnectGrace.Server.EndMatch();
        rejoinHoldTeamIndex = -1;
        rejoinHoldDeadline = 0d;
        pendingRejoinRestores.Clear();
        GameHUDController.Instance?.HideRejoinNotice();
        StopServerFog(false);
        forceRevealUntil.Clear();
        forceRevealToTeamUntil.Clear();
        StopClientFog();
        StopClientSmokeVision();
        ClearKingOfTheHillOverlay();
        ClearEscortOverlays();
        unitSpawnTransforms.Clear();
        ClearActiveSmokeCells(notifyClients: false);
        ClearWallDestructionState();

        if (Instance == this)
            Instance = null;

        base.OnNetworkDespawn();
    }

    private void OnMatchOptionsChanged(MatchOptions previousValue, MatchOptions newValue)
    {
        MatchOptions.SetCurrent(newValue);
        GameHUDController.Instance?.SetMatchSummary(newValue);
        RefreshKingOfTheHillPresentation(replicatedHillControl.Value);
        RefreshEscortPresentation(replicatedEscortState.Value);
    }

    private void OnHillControlChanged(HillControlState previousValue, HillControlState newValue)
    {
        RefreshKingOfTheHillPresentation(newValue);
    }

    private void OnTeamParticipantChanged(ulong previousValue, ulong newValue)
    {
        Unit.RefreshAllTeamPresentation();
    }

    public static void ResetMatchState()
    {
        Instance?.ClearActiveSmokeCells();
        Instance?.ClearWallDestructionState();
        allTeamUnitObjects.Clear();
        teamParticipants.Clear();
        teamRosters.Clear();
    }

    public static void ConfigureTeam(int teamIndex, ulong participantId, int[] roster)
    {
        if (teamIndex < 0 || teamIndex >= TeamCount)
            throw new System.ArgumentOutOfRangeException(nameof(teamIndex));
        if (participantId == BotParticipantId && teamIndex != OpponentTeamIndex)
            throw new System.ArgumentException("The bot may only occupy the opponent team.");
        if (roster == null || roster.Length != RosterRules.UnitsPerPlayer)
            throw new System.ArgumentException(
                $"A team roster must contain exactly {RosterRules.UnitsPerPlayer} units."
            );
        if (roster.Any(unitIndex => unitIndex < 0))
            throw new System.ArgumentException("A team roster contains an invalid unit index.");
        if (teamParticipants.Any(entry => entry.Key != teamIndex && entry.Value == participantId))
        {
            throw new System.ArgumentException(
                "A participant cannot be assigned to more than one logical team."
            );
        }

        teamParticipants[teamIndex] = participantId;
        teamRosters[teamIndex] = (int[])roster.Clone();
    }

    // A remote player's units start plain and are raised by that player's own cosmetics report once spawned.
    private int CosmeticLevelFor(ulong participantId, UnitData data)
    {
        if (IsBotParticipant(participantId))
            return Random.Range(0, PlayerProfile.MaxUnitLevel + 1);
        return participantId == NetworkManager.ServerClientId ? PlayerProfile.GetUnitLevel(data) : 0;
    }

    // Reconnects arrive with a fresh NGO client ID; the crew belongs to the seat, not the connection.
    public static void ReassignTeamParticipant(int teamIndex, ulong participantId)
    {
        if (teamIndex < 0 || teamIndex >= TeamCount)
            throw new System.ArgumentOutOfRangeException(nameof(teamIndex));
        if (!teamParticipants.ContainsKey(teamIndex))
            throw new System.InvalidOperationException("That logical team is not configured.");
        if (participantId == BotParticipantId)
            throw new System.ArgumentException("A seat cannot be reassigned to the bot.");
        if (teamParticipants.Any(entry => entry.Key != teamIndex && entry.Value == participantId))
        {
            throw new System.ArgumentException(
                "A participant cannot be assigned to more than one logical team."
            );
        }

        teamParticipants[teamIndex] = participantId;
    }

    private void EnsureTeamConfiguration()
    {
        RosterValidationResult catalogValidation = RosterRules.ValidateCatalog(allUnits?.units);
        if (!catalogValidation.IsValid)
        {
            throw new System.InvalidOperationException(
                $"Unit catalog cannot support {RosterRules.UnitsPerPlayer} units per player "
                    + $"({catalogValidation.Reason})."
            );
        }
        if (teamParticipants.Count == TeamCount && teamRosters.Count == TeamCount)
            return;

        throw new System.InvalidOperationException(
            "Both logical teams must be configured before the Game scene loads."
        );
    }

    private static ulong GetConfiguredParticipantId(int teamIndex)
    {
        return teamParticipants.TryGetValue(teamIndex, out ulong participantId)
            ? participantId
            : BotParticipantId;
    }

    public static bool TryGetConfiguredParticipantId(int teamIndex, out ulong participantId)
    {
        return teamParticipants.TryGetValue(teamIndex, out participantId);
    }

    private static int[] GetConfiguredRoster(int teamIndex)
    {
        return teamRosters.TryGetValue(teamIndex, out int[] roster) ? roster : null;
    }

    public bool TryGetParticipantId(int teamIndex, out ulong participantId)
    {
        if (teamIndex < 0 || teamIndex >= TeamCount)
        {
            participantId = BotParticipantId;
            return false;
        }

        if (IsSpawned)
        {
            participantId =
                teamIndex == HostTeamIndex ? teamZeroParticipant.Value : teamOneParticipant.Value;
            return true;
        }

        return teamParticipants.TryGetValue(teamIndex, out participantId);
    }

    public bool TryGetHumanClientId(int teamIndex, out ulong clientId)
    {
        if (!TryGetParticipantId(teamIndex, out clientId) || IsBotParticipant(clientId))
        {
            clientId = default;
            return false;
        }
        return true;
    }

    public int GetTeamIndexForClient(ulong clientId)
    {
        if (IsBotParticipant(clientId))
            return -1;

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                TryGetParticipantId(teamIndex, out ulong participantId)
                && participantId == clientId
            )
            {
                return teamIndex;
            }
        }
        return -1;
    }

    public bool IsBotTeam(int teamIndex)
    {
        return TryGetParticipantId(teamIndex, out ulong participantId)
            && IsBotParticipant(participantId);
    }

    public static bool IsBotParticipant(ulong participantId)
    {
        return participantId == BotParticipantId;
    }

    public static GameObject[] GetTeamUnits(int teamIndex)
    {
        return allTeamUnitObjects.TryGetValue(teamIndex, out GameObject[] units)
            ? units
            : System.Array.Empty<GameObject>();
    }

    public IEnumerable<ulong> GetHumanClientIds()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (TryGetHumanClientId(teamIndex, out ulong clientId))
                yield return clientId;
        }
    }

    public int HumanTeamCount => GetHumanClientIds().Distinct().Count();

    private void InitializeCameraPosition()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                !TryGetHumanClientId(teamIndex, out ulong clientId)
                || NetworkManager == null
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                continue;
            }

            InitializeCameraPositionClientRpc(teamIndex, NetworkHelper.ToClient(clientId));
        }
    }

    [ClientRpc]
    private void InitializeCameraPositionClientRpc(
        int teamIndex,
        ClientRpcParams clientRpcParams = default
    )
    {
        teamIndex = ReplayCopySession.CameraSeat(teamIndex);
        if (teamIndex >= 0 && teamIndex < spawns.Count && teamIndex < cameraRotations.Length)
        {
            if (teamCameraParent != null)
            {
                ImpactCamera.PrepareForExternalCameraMotion(TeamCamera);
                teamCameraParent.transform.rotation = cameraRotations[teamIndex];
                RestCameraAtFraming(teamIndex);
                TeamCamera?.GetComponent<BoardCameraController>()?.ResetInputState();
            }
        }
    }

    private static Rect BoardFootprint =>
        new(
            gridBounds.xMin - cellSize * 0.5f,
            gridBounds.yMin - cellSize * 0.5f,
            gridBounds.width + cellSize,
            gridBounds.height + cellSize
        );

    private Vector3 FramedCameraPosition(int teamIndex)
    {
        Camera view = TeamCamera;
        return BoardCameraController.FrameBoard(
            BoardFootprint,
            cameraRotations[teamIndex],
            view != null ? view.fieldOfView : 60f,
            view != null ? view.aspect : 16f / 9f,
            BoardFramingMargin,
            BoardContentHeight,
            cellSize * 0.5f
        );
    }

    private void RestCameraAtFraming(int teamIndex)
    {
        framedCameraTeamIndex = teamIndex;
        framedCameraPosition = FramedCameraPosition(teamIndex);
        teamCameraParent.transform.position = framedCameraPosition;
    }

    // A camera the player has panned or zoomed away from the resting frame is left where it is.
    public void RefitBoardCamera()
    {
        if (
            framedCameraTeamIndex < 0
            || teamCameraParent == null
            || (teamCameraParent.transform.position - framedCameraPosition).sqrMagnitude > 1e-4f
        )
        {
            return;
        }

        RestCameraAtFraming(framedCameraTeamIndex);
    }

    void StartGame()
    {
        unitSpawnTransforms.Clear();
        if (TutorialSession.IsActive && TutorialSession.Current == TutorialSession.Lesson.UsingAbilities)
            MapCatalog.SetActive(MapCatalog.Active.WithWalls(new[] { new Vector2Int(7, 5) }));
        else
            ApplySandboxWalls();
        foreach (var pos in wallLayout)
        {
            Vector3 worldPos = gridCoordToWorld(pos);
            GameObject wall = NetworkHelper.Spawn(wallPrefab, worldPos, Quaternion.identity);
            Vector3 heightOffset = Helper.heightOffset(wall.transform);
            wall.transform.position += heightOffset;

            // Registered at spawn: a board rebuilt in place still holds the previous walls this frame, so a scan would map stale instances.
            wallInstancesByCell[pos] = wall;

            NetworkHelper.SyncHeightAdjustedPositionStatic(wall, wall.transform.position);
        }

        foreach (string team in teamNames)
        {
            foreach (GameObject unit in GameObject.FindGameObjectsWithTag(team))
            {
                Destroy(unit);
            }
        }

        // Sized per crew: the sandbox allows uneven boards.
        SetFieldedCardCountClientRpc(
            UnitsForTeamThisMatch(HostTeamIndex),
            UnitsForTeamThisMatch(OpponentTeamIndex)
        );
        if (Options.IsBotMatch && !TutorialSession.IsActive && !SandboxSession.IsActive)
            GameHUDController.Instance?.ShowExitMatch("Leave", ExitToMainMenu);

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            ulong participantId = GetConfiguredParticipantId(teamIndex);
            int[] roster = GetConfiguredRoster(teamIndex);
            SetupUnitsAndCards(
                teamIndex,
                participantId,
                roster,
                spawns[teamIndex],
                Quaternion.Euler(0, 180 * teamIndex, 0),
                teamNames[teamIndex]
            );
        }
        RefreshAllUnitCards();
    }

    void SetupUnitsAndCards(
        int teamIndex,
        ulong participantId,
        int[] teamUnits,
        IReadOnlyList<Vector2Int> spawnPositions,
        Quaternion rotation,
        string team
    )
    {
        // The sandbox composes crews outside the roster rules; its boards are checked per index as they are fielded.
        if (!SandboxSession.IsActive)
        {
            RosterValidationResult rosterValidation = RosterRules.Validate(
                teamUnits,
                allUnits?.units
            );
            if (!rosterValidation.IsValid)
            {
                throw new System.InvalidOperationException(
                    $"Team {teamIndex} has an invalid roster ({rosterValidation.Reason})."
                );
            }
        }
        int fieldedCount = Mathf.Min(teamUnits.Length, UnitsForTeamThisMatch(teamIndex));
        if (spawnPositions == null || spawnPositions.Count < fieldedCount)
        {
            throw new System.InvalidOperationException(
                $"Team {teamIndex} requires at least {fieldedCount} spawn positions."
            );
        }

        allTeamUnitObjects[teamIndex] = new GameObject[fieldedCount];
        for (int i = 0; i < fieldedCount; i++)
        {
            int catalogIndex = ResolveFieldedCatalogIndex(teamIndex, i, teamUnits[i]);
            if (
                allUnits?.units == null
                || catalogIndex < 0
                || catalogIndex >= allUnits.units.Count
                || allUnits.units[catalogIndex] == null
                || allUnits.units[catalogIndex].unitModel == null
            )
            {
                throw new System.InvalidOperationException(
                    $"Team {teamIndex} slot {i} names catalog index {catalogIndex}, which has no "
                        + "unit model to field."
                );
            }
            GameObject unitModel = allUnits.units[catalogIndex].unitModel;
            NetworkObject.VisibilityDelegate visibility = IsAuthorizedGameplayObserver;
            GameObject unit = IsBotParticipant(participantId)
                ? NetworkHelper.Spawn(
                    unitModel,
                    gridCoordToWorld(spawnPositions[i]),
                    rotation,
                    visibility: visibility
                )
                : NetworkHelper.Spawn(
                    unitModel,
                    gridCoordToWorld(spawnPositions[i]),
                    rotation,
                    ownerClientId: participantId,
                    visibility: visibility
                );
            allTeamUnitObjects[teamIndex][i] = unit;

            Unit unitIdentity = unit.GetComponent<Unit>();
            if (unitIdentity == null)
                throw new System.InvalidOperationException($"{unit.name} is missing Unit.");
            unitIdentity.SetTeamIndex(teamIndex);
            unitIdentity.SetRosterSlot(i);
            unitIdentity.SetCosmeticLevel(
                CosmeticLevelFor(participantId, allUnits.units[catalogIndex])
            );

            Vector3 heightOffset = Helper.heightOffset(unit.transform);
            unit.transform.position += heightOffset;
            NetworkHelper.SyncHeightAdjustedPositionStatic(unit, unit.transform.position);
            unitSpawnTransforms[unit] = (unit.transform.position, unit.transform.rotation);

            unit.tag = team;
            SetGroupLayerGlobal(unit, LayerMask.NameToLayer(team));

            if (
                !IsBotParticipant(participantId)
                && NetworkManager != null
                && NetworkManager.ConnectedClients.ContainsKey(participantId)
            )
            {
                SetUnitCardClientRpc(
                    i,
                    catalogIndex,
                    unitIdentity.AbilityCooldownRoundsRemaining,
                    NetworkHelper.ToClient(participantId)
                );
            }
        }
    }

    [ClientRpc]
    void SetFieldedCardCountClientRpc(int fieldedCount, int enemyFieldedCount)
    {
        GameHUDController.Instance?.SetFieldedCardCount(fieldedCount, enemyFieldedCount);
    }

    [ClientRpc]
    void SetUnitCardClientRpc(
        int cardIndex,
        int unitIndex,
        int cooldownRoundsRemaining,
        ClientRpcParams clientRpcParams = default
    )
    {
        UnitData unitData = allUnits.units[unitIndex];
        bool hasAbility =
            unitData.unitModel != null && unitData.unitModel.GetComponent<Ability>() != null;

        GameHUDController.Instance?.ConfigureCard(
            cardIndex,
            unitData,
            hasAbility,
            cooldownRoundsRemaining
        );
    }

    private void RefreshAllUnitCards()
    {
        if (!IsServer || NetworkManager == null)
            return;

        for (int viewerTeamIndex = 0; viewerTeamIndex < TeamCount; viewerTeamIndex++)
        {
            if (
                !TryGetHumanClientId(viewerTeamIndex, out ulong viewerClientId)
                || !NetworkManager.ConnectedClients.ContainsKey(viewerClientId)
            )
            {
                continue;
            }

            foreach (GameObject ownUnit in GetTeamUnits(viewerTeamIndex))
                SendFriendlyUnitCardHealth(ownUnit, viewerClientId, false);
            int enemyTeamIndex = GetEnemyTeamIndex(viewerTeamIndex);
            foreach (GameObject enemyUnit in GetTeamUnits(enemyTeamIndex))
                SendEnemyUnitCardStatus(enemyUnit, viewerClientId, false);
        }
    }

    public void NotifyUnitCardStatusChanged(GameObject unit)
    {
        if (
            !IsServer
            || unit == null
            || NetworkManager == null
            || unit.GetComponent<Unit>() is not Unit identity
        )
        {
            return;
        }

        bool animate = !Health.SuppressPresentation;
        for (int viewerTeamIndex = 0; viewerTeamIndex < TeamCount; viewerTeamIndex++)
        {
            if (
                !TryGetHumanClientId(viewerTeamIndex, out ulong viewerClientId)
                || !NetworkManager.ConnectedClients.ContainsKey(viewerClientId)
            )
            {
                continue;
            }

            if (viewerTeamIndex == identity.TeamIndex)
                SendFriendlyUnitCardHealth(unit, viewerClientId, animate);
            else
                SendEnemyUnitCardStatus(unit, viewerClientId, animate);
        }
    }

    private void SendFriendlyUnitCardHealth(GameObject unit, ulong viewerClientId, bool animate)
    {
        Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
        Health health = unit != null ? unit.GetComponent<Health>() : null;
        if (
            identity == null
            || health == null
            || identity.RosterSlot < 0
            || identity.RosterSlot >= RosterRules.UnitsPerPlayer
        )
        {
            return;
        }

        SetUnitCardHealthClientRpc(
            identity.RosterSlot,
            health.CurrentHealth,
            health.MaxHealth,
            health.IsAlive,
            animate,
            NetworkHelper.ToClient(viewerClientId)
        );
    }

    [ClientRpc]
    private void SetUnitCardHealthClientRpc(
        int cardIndex,
        float currentHealth,
        float maxHealth,
        bool alive,
        bool animate,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.SetCardHealth(cardIndex, currentHealth, maxHealth, alive, animate);
    }

    private void SendEnemyUnitCardStatus(GameObject unit, ulong viewerClientId, bool animate)
    {
        Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
        Health health = unit != null ? unit.GetComponent<Health>() : null;
        if (
            identity == null
            || health == null
            || identity.RosterSlot < 0
            || identity.RosterSlot >= RosterRules.UnitsPerPlayer
            || !teamRosters.TryGetValue(identity.TeamIndex, out int[] roster)
            || roster == null
            || identity.RosterSlot >= roster.Length
        )
        {
            return;
        }

        // Resolved, not read off the roster: the escort president or a sandbox pick may have been substituted at spawn.
        int unitIndex = ResolveFieldedCatalogIndex(
            identity.TeamIndex,
            identity.RosterSlot,
            roster[identity.RosterSlot]
        );
        if (allUnits?.units == null || unitIndex < 0 || unitIndex >= allUnits.units.Count)
            return;

        SetEnemyUnitCardStatusClientRpc(
            identity.RosterSlot,
            unitIndex,
            health.CurrentHealth,
            health.MaxHealth,
            health.IsAlive,
            unit.GetComponent<Ability>() != null,
            identity.AbilityCooldownRoundsRemaining,
            animate,
            NetworkHelper.ToClient(viewerClientId)
        );
    }

    [ClientRpc]
    private void SetEnemyUnitCardStatusClientRpc(
        int cardIndex,
        int unitIndex,
        float currentHealth,
        float maxHealth,
        bool alive,
        bool hasAbility,
        int cooldownRoundsRemaining,
        bool animate,
        ClientRpcParams clientRpcParams = default
    )
    {
        if (allUnits?.units == null || unitIndex < 0 || unitIndex >= allUnits.units.Count)
            return;

        GameHUDController.Instance?.SetEnemyCardStatus(
            cardIndex,
            allUnits.units[unitIndex],
            hasAbility,
            cooldownRoundsRemaining,
            currentHealth,
            maxHealth,
            alive,
            animate
        );
    }

    [ClientRpc]
    private void SetCardsInteractableClientRpc(
        bool interactable,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.SetCardsInteractable(interactable);
    }

    public void DisableUnitCard(GameObject unit)
    {
        SetUnitCardDisabled(unit, true);
    }

    private void SetUnitCardDisabled(GameObject unit, bool disabled)
    {
        if (!IsServer || unit == null || NetworkManager == null)
            return;

        foreach (var teamEntry in allTeamUnitObjects)
        {
            int unitIndexInTeam = System.Array.IndexOf(teamEntry.Value, unit);
            if (
                unitIndexInTeam < 0
                || !TryGetHumanClientId(teamEntry.Key, out ulong clientId)
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                continue;
            }

            SetCardDisabledClientRpc(unitIndexInTeam, disabled, NetworkHelper.ToClient(clientId));
            return;
        }
    }

    [ClientRpc]
    private void SetCardDisabledClientRpc(
        int unitIndex,
        bool disabled,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.SetCardDisabled(unitIndex, disabled);
    }

    public static float GetPlanningDurationSeconds(int largestLivingTeamSize)
    {
        return Mathf.Max(
            minimumPlanningTime,
            planningTimePerUnit * Mathf.Max(0, largestLivingTeamSize)
        );
    }

    // Shared by the round loop and replay branches, so both resolve a round identically.
    private IEnumerator ExecuteRoundOrders(PathsDict paths)
    {
        PathsDict committedOrders = new();
        foreach (var entry in paths)
            committedOrders[entry.Key] = (entry.Value.Item1, new List<Vector3>(entry.Value.Item2 ?? new List<Vector3>()));
        RoundCommittedOrders = committedOrders;
        RoundDives.Clear();
        RoundCommittedNumber = roundNumber;
        CaptureRoundStart();

        // === ABILITY DODGE PHASE (start of execution, when applicable) ===
        // Dive paths returned here have already replaced the dodgers' planned moves in `paths` and cancelled their abilities.
        List<(GameObject unit, Vector3 square, UnitData data)> activations =
            CollectAbilityActivations(paths);
        if (activations.Count > 0)
        {
            // Resolve Close Ranks cancellations before the window opens so nobody dodges an already-cancelled ability.
            var previews = ActivationsSurvivingAlliedCancels(activations);
            yield return StartCoroutine(RunDodgePhase(previews, paths));
            // Dodging cancels the dodger's own ability plan; re-collect what survived.
            activations = CollectAbilityActivations(paths);
            foreach (var preview in previews)
            {
                if (matchEnded || !activations.Any(cast => cast.unit == preview.unit))
                    EndCastReveal(preview.unit);
            }
        }
        sandboxLoadedDives = null;
        if (matchEnded)
            yield break;
        CaptureReplayStartCooldowns();
        HashSet<Unit> cooldownsStartedThisRound = new();
        activations = StartAbilityCooldowns(activations, cooldownsStartedThisRound);

        // Dodge telegraphs are planning aids; clear them on every client before movement and abilities start.
        HideAbilityTelegraphsClientRpc();
        currentPhase = Phase.Executing;
        // Smoke registers as each canister lands, so the window stays open while abilities resolve.
        acceptingSmokeRegistrations = true;
        setOverlayUITextClientRpc("Executing Moves", MessagePerspective.Neutral);

        // Dodge dives and bot orders never passed the planning-phase end-cell rule, so it is applied again here.
        ApplyFriendlyEndCellSeparation(paths);
        Dictionary<GameObject, Vector2Int> cellsBeforeExecution = CaptureUnitCells();

        // Both crews' final orders, captured while dives are still distinguishable from moves.
        if (!branchExecuting)
            RecordBattleReportPlans(paths);
        BeginReplayRound(paths, activations, committedOrders);

        ExecuteMoves(paths);

        // Order-cancelling abilities run first so what they reach does not depend on collection order.
        foreach (
            var activation in activations.OrderByDescending(candidate =>
                candidate.unit.GetComponent<Ability>()?.CancelsAlliedOrders ?? false
            )
        )
        {
            StartCoroutine(RunAbility(activation.unit, activation.square, activation.data));
        }

        StartCoroutine(ResolveUnitOverlaps(paths, cellsBeforeExecution));

        while (
            !matchEnded
            && (
                CheckStillShooting()
                || runningAbilities > 0
                || resolvingOverlaps
                || IsReturnFireWindowOpen
            )
        )
        {
            if (CheckStillMoving() || IsReturnFireWindowOpen)
            {
                // Null-safe: every Shooting unsubscribes on despawn, so a mid-execution teardown empties these delegates
                // and a bare invoke would throw and strand the round.
                OrderContinueShooting?.Invoke();
                while (CheckStillMoving() || IsReturnFireWindowOpen)
                {
                    yield return null;
                }
                yield return null;
            }
            OrderAllowShooting?.Invoke(false);

            yield return null;
        }

        if (matchEnded)
            yield break;

        // A dead shooter's coroutine cannot hold the round open, so wait on the server-wide projectile registry.
        while (!matchEnded && Bullet.ActiveServerBulletCount > 0)
            yield return null;

        if (matchEnded)
            yield break;

        acceptingSmokeRegistrations = false;
        HideAbilityTelegraphsClientRpc();
        TickAbilityCooldownsAfterRound(cooldownsStartedThisRound);
        ClearMoveSpeedBoosts();
        ClearDamageReductions();
        if (!branchExecuting)
            RecordBattleReportOutcomes();
        EndReplayRound();
    }

    IEnumerator GameLoopTemp()
    {
        if (!IsServer)
            yield break;
        yield return null;

        if (Options.IsEscort && !devMode)
            yield return AnnounceEscortRoles();

        // A pending leg holds the loop open even after a wipe, since the leg rebuild is served inside it.
        while (
            !matchEnded
            && (legRebuildPending || Enumerable.Range(0, TeamCount).All(HasLivingTeamUnits))
        )
        {
            if (IsHoldingForRejoin)
            {
                yield return StartCoroutine(WaitForRejoinOrForfeit());
                if (matchEnded || !IsSpawned || IsHoldingForRejoin)
                    yield break;
            }

            // Served at the one point in the round where nothing is mid-flight, the same seam the sandbox rebuild uses.
            if (legRebuildPending)
            {
                legRebuildPending = false;
                yield return RunLegIntermission(pendingLegResult);
                if (!IsServer || matchEnded || !IsSpawned)
                    yield break;
                if (!CanOpenNextLeg())
                    yield break;

                yield return OpenNextLeg();
                if (!IsServer || matchEnded || !IsSpawned)
                    yield break;

                roundNumber = 0;
                // Outgoing crews are only reaped at the end of this frame.
                yield return null;
                continue;
            }

            AdvanceSmokeDeploymentsForRoundBoundary();
            roundNumber++;
            dodgeAlertedTeamsThisRound.Clear();
            submittedTeamPaths.Clear();
            latestTeamPlanVersions.Clear();
            retractedTeamPathFallbacks.Clear();
            planningChangesOpen = false;
            planningDeadline = 0d;
            devEndPlanningNow = false;
            resolvingOverlaps = false;
            unitsBeingShoved.Clear();
            returnFireWindowUntil = 0f;
            currentPhase = Phase.Planning;

            if (sandboxRebuildPending)
            {
                RebuildPracticeBoard();
                roundNumber = 0;
                // Replaced crews are only reaped at the end of this frame; one frame keeps them out of the new round.
                yield return null;
                continue;
            }

            // Fast-forward the whole simulation (movement/shooting/physics) in dev mode.
            Time.timeScale = devMode ? Mathf.Max(0.01f, devSpeedMultiplier) : 1f;

            SetCardsInteractableClientRpc(true);
            OrderStillShooting?.Invoke(true);

            int largestLivingTeamSize = Enumerable
                .Range(0, TeamCount)
                .Max(teamIndex => GetTeamUnits(teamIndex).Count(IsLivingUnit));
            // The tutorial and sandbox stretch only the planning window; the dodge response keeps its real length.
            float timerLength =
                TutorialSession.IsActive ? TutorialSession.PlanningSeconds
                : SandboxSession.IsActive ? SandboxSession.PlanningSeconds
                : GetPlanningDurationSeconds(largestLivingTeamSize);
            double startTime = NetworkManager.Singleton.ServerTime.Time;
            double endTime = startTime + timerLength;
            planningDeadline = endTime;

            bool resumeLoadedDodge = ApplySandboxLoadedRound();
            CameraEffects.Instance?.FlashClientRpc(MessagePerspective.Friendly);
            setOverlayUITextClientRpc("Planning", MessagePerspective.Friendly);

            if (botPlayer != null)
            {
                PathsDict botPlans = botPlayer.CreatePlanningContribution(roundNumber);
                submittedTeamPaths[botPlayer.TeamIndex] = SanitizePaths(
                    botPlans,
                    botPlayer.TeamIndex
                );
                latestTeamPlanVersions[botPlayer.TeamIndex] = 0;
            }

            // The scripted tutorial opponent's orders replace the bot's; the bot still answers dodge windows.
            if (tutorialDirector != null)
            {
                submittedTeamPaths[OpponentTeamIndex] = SanitizePaths(
                    tutorialDirector.CreateEnemyPlan(),
                    OpponentTeamIndex
                );
                latestTeamPlanVersions[OpponentTeamIndex] = 0;
            }

            if (tutorialDirector != null && TutorialSession.Current == TutorialSession.Lesson.DodgingAbilities)
            {
                GameObject soldier = GetTeamUnits(HostTeamIndex)[0];
                submittedTeamPaths[HostTeamIndex] = new PathsDict
                {
                    [soldier] = (false, new List<Vector3> { GridSystem.GetNearestGridCell(soldier) }),
                };
                yield return new WaitForSeconds(TutorialDirector.DodgeLessonLeadInSeconds);
            }
            else if (resumeLoadedDodge)
            {
                // The loaded orders are already committed, so the round goes straight to its dodge window.
            }
            else if (devMode)
            {
                // Agent-driven planning: DevInput submits plans server-side and execute_code takes real seconds, so wait
                // indefinitely for DevInput.SubmitPlans()/EndPlanning(). Plans queued before this round end planning immediately.
                if (devSubmittedPaths != null)
                    devEndPlanningNow = true;

                while (!devEndPlanningNow && devMode && !matchEnded && !IsHoldingForRejoin)
                    yield return null;
            }
            else
            {
                planningChangesOpen = true;
                StartPlanningClientRpc(endTime, roundNumber);

                double allTeamsCommittedAt = -1d;
                while (
                    !matchEnded
                    && !IsHoldingForRejoin
                    && NetworkManager.Singleton != null
                    && NetworkManager.Singleton.ServerTime.Time < endTime + 1
                    // devMode can turn on mid-planning (the sandbox clears it in JoinGameUIController.CreateMatch); bail out
                    // so the code below merges devSubmittedPaths instead of sitting out the whole window.
                    && !devMode
                    && !sandboxRebuildPending
                )
                {
                    double now = NetworkManager.Singleton.ServerTime.Time;
                    if (submittedTeamPaths.Count >= TeamCount)
                    {
                        if (allTeamsCommittedAt < 0d)
                            allTeamsCommittedAt = now;
                        else if (now - allTeamsCommittedAt >= planningUndoGraceSeconds)
                            break;
                    }
                    else
                    {
                        allTeamsCommittedAt = -1d;
                    }
                    yield return null;
                }
            }
            planningChangesOpen = false;

            // A drop mid-planning unwinds the round; the same round number is replanned once the seat is filled.
            if (IsHoldingForRejoin && !matchEnded && IsSpawned)
            {
                FinishPlanningClientRpc();
                SetCardsInteractableClientRpc(false);
                roundNumber--;
                continue;
            }

            // A sandbox rebuild unwinds it too: the orders belong to units about to be replaced.
            if (sandboxRebuildPending && !matchEnded && IsSpawned)
            {
                FinishPlanningClientRpc();
                SetCardsInteractableClientRpc(false);
                roundNumber--;
                continue;
            }

            if (
                matchEnded
                || !IsSpawned
                || NetworkManager.Singleton == null
                || !NetworkManager.Singleton.IsListening
            )
            {
                yield break;
            }

            if (!devMode)
                SetPlanningCommitLockedForHumanTeams();
            FinishPlanningClientRpc();
            lastPlanningSeconds = (float)(NetworkManager.Singleton.ServerTime.Time - startTime);

            CameraEffects.Instance?.FlashClientRpc(MessagePerspective.Neutral);
            SetCardsInteractableClientRpc(false);

            // The submit RPC only accepts the sender's own team, so the sandbox opponent's plans arrive here and replace the bot's.
            if (sandboxDirector != null)
            {
                submittedTeamPaths[OpponentTeamIndex] = SanitizePaths(
                    SandboxSession.ConsumeEnemyPlan(),
                    OpponentTeamIndex
                );
                latestTeamPlanVersions[OpponentTeamIndex] = 0;
            }

            RestoreRetractedPlanningFallbacks();
            PathsDict paths = new();
            foreach (
                PathsDict teamPaths in submittedTeamPaths
                    .OrderBy(entry => entry.Key)
                    .Select(entry => entry.Value)
            )
            {
                foreach (var kvp in teamPaths)
                    paths[kvp.Key] = kvp.Value;
            }

            if (devMode && devSubmittedPaths != null)
            {
                foreach (var kvp in devSubmittedPaths)
                    paths[kvp.Key] = kvp.Value;
                devSubmittedPaths = null;
            }

            yield return ExecuteRoundOrders(paths);
            if (matchEnded)
                yield break;

            if (tutorialDirector != null)
            {
                yield return tutorialDirector.EndLesson();
                if (matchEnded || !IsSpawned)
                    yield break;

                TutorialSession.Advance();
                RebuildPracticeBoard();
                roundNumber = 0;
                yield return null;
                continue;
            }

            // Elimination takes precedence over objective control; Escort reads a wiped crew as a leg result (ResolveEscortRound).
            int livingTeamCount = Enumerable.Range(0, TeamCount).Count(HasLivingTeamUnits);
            if (livingTeamCount < TeamCount && !Options.IsEscort)
                break;

            if (Options.IsKingOfTheHill && ResolveKingOfTheHillRound())
                yield break;

            if (Options.IsEscort && ResolveEscortRound())
            {
                // Without a pending leg the series is over and FinishGame has already run.
                if (!legRebuildPending)
                    yield break;
                continue;
            }

            if (ShouldRespawnEliminatedUnits(Options.gameMode, livingTeamCount))
                RespawnEliminatedUnits();
        }

        if (matchEnded)
            yield break;

        currentPhase = Phase.Idle;
        EndGame();
    }

    // Server-only. Clients get the whole active set, since both commanders can land a canister in one round.
    public bool TryRegisterSmokeFootprint(Vector2Int center)
    {
        if (
            !IsServer
            || matchEnded
            || currentPhase != Phase.Executing
            || !acceptingSmokeRegistrations
            || !GridSystem.IsCellInBounds(center)
        )
        {
            return false;
        }

        RegisterSmokeFootprintLocal(center);
        return true;
    }

    // Split from TryRegisterSmokeFootprint so the mutation can be exercised without IsServer on a spawned NetworkBehaviour.
    private void RegisterSmokeFootprintLocal(Vector2Int center)
    {
        smokeDeployments.Add(
            new SmokeDeployment(
                new HashSet<Vector2Int>(
                    GridSystem.GetBoardSquareFootprint(center, Smoke.FootprintRadius)
                ),
                SmokeDeploymentRounds
            )
        );
        RebuildActiveSmokeCellsFromDeployments();
        RecordReplaySmoke();

        RefreshServerFogForSmokeChange();
        if (IsSpawned && NetworkManager != null && NetworkManager.IsListening)
        {
            ShowSmokeScreenClientRpc(
                activeSmokeCells
                    .OrderBy(cell => cell.y)
                    .ThenBy(cell => cell.x)
                    .Select(gridCoordToWorld)
                    .ToArray()
            );
        }
    }

    private void RebuildActiveSmokeCellsFromDeployments()
    {
        activeSmokeCells.Clear();
        foreach (SmokeDeployment deployment in smokeDeployments)
            activeSmokeCells.UnionWith(deployment.Cells);
    }

    // A deployment lasts the round it is thrown in plus one; ClearActiveSmokeCells is the unconditional full clear.
    private void AdvanceSmokeDeploymentsForRoundBoundary()
    {
        bool anyExpired = false;
        for (int i = smokeDeployments.Count - 1; i >= 0; i--)
        {
            if (--smokeDeployments[i].RoundsRemaining <= 0)
            {
                smokeDeployments.RemoveAt(i);
                anyExpired = true;
            }
        }

        if (!anyExpired)
            return;

        HashSet<Vector2Int> previousCells = new(activeSmokeCells);
        RebuildActiveSmokeCellsFromDeployments();
        if (previousCells.SetEquals(activeSmokeCells))
            return;

        RefreshServerFogForSmokeChange();

        bool canNotifyClients =
            IsServer
            && IsSpawned
            && NetworkManager != null
            && NetworkManager.IsListening
            && !NetworkManager.ShutdownInProgress;

        if (activeSmokeCells.Count == 0)
        {
            if (canNotifyClients)
                HideSmokeScreenClientRpc();
            else
            {
                ClearSmokeScreenVisualsLocal();
                RefreshClientFogForSmokeChange();
            }
            return;
        }

        Vector3[] cellWorldPositions = activeSmokeCells
            .OrderBy(cell => cell.y)
            .ThenBy(cell => cell.x)
            .Select(gridCoordToWorld)
            .ToArray();

        if (canNotifyClients)
            ShowSmokeScreenClientRpc(cellWorldPositions);
        else
            ShowSmokeScreenLocal(cellWorldPositions);
    }

    public void ReportShieldBlockedDamage(GameObject shieldOwner, Vector3 impactPoint)
    {
        if (!IsServer || shieldOwner == null)
            return;

        NetworkObject owner = shieldOwner.GetComponent<NetworkObject>();
        if (owner == null || !owner.IsSpawned)
            return;

        ShieldBlockPulse.Play(shieldOwner, impactPoint);
        ShieldBlockedDamageClientRpc(owner.NetworkObjectId, impactPoint);
        RecordReplayFx(ReplayFxCue.ShieldBlock, shieldOwner, impactPoint, impactPoint);
    }

    // The contact point travels with the report so clients need not guess which shot landed where.
    [ClientRpc]
    private void ShieldBlockedDamageClientRpc(ulong shieldOwnerId, Vector3 impactPoint)
    {
        if (IsServer)
            return;

        if (
            NetworkManager.Singleton != null
            && NetworkManager.Singleton.SpawnManager != null
            && NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(
                shieldOwnerId,
                out NetworkObject owner
            )
            && owner != null
        )
        {
            ShieldBlockPulse.Play(owner.gameObject, impactPoint);
        }
    }

    public void HoldReturnFireWindow()
    {
        if (!IsServer || matchEnded || currentPhase != Phase.Executing)
            return;

        returnFireWindowUntil = Mathf.Max(
            returnFireWindowUntil,
            Time.time + AbilityLandingReturnFireSeconds
        );
    }

    public bool IsSmokeCellActive(Vector2Int cell)
    {
        return activeSmokeCells.Contains(cell);
    }

    public bool DoesCellSegmentCrossActiveSmoke(Vector2Int start, Vector2Int end)
    {
        return GridSystem.DoesCellSegmentCrossCells(start, end, activeSmokeCells);
    }

    public bool DoesWorldSegmentCrossActiveSmoke(Vector3 start, Vector3 end)
    {
        return GridSystem.DoesWorldSegmentCrossCells(start, end, activeSmokeCells);
    }

    private void RefreshServerFogForSmokeChange()
    {
        serverFogDirty = true;
        if (
            !IsServer
            || !IsSpawned
            || !FogOfWarEnabled
            || NetworkManager == null
            || !NetworkManager.IsListening
            || NetworkManager.ShutdownInProgress
        )
        {
            return;
        }

        RefreshFogCellCache();
        RemoveExpiredForceReveals();
        UpdateAllUnitVisibility();
        serverFogDirty = false;
    }

    private void ClearActiveSmokeCells(bool notifyClients = true)
    {
        acceptingSmokeRegistrations = false;
        bool hadActiveSmoke = activeSmokeCells.Count > 0;
        smokeDeployments.Clear();
        activeSmokeCells.Clear();
        if (hadActiveSmoke)
            RefreshServerFogForSmokeChange();

        bool canNotifyClients =
            notifyClients
            && IsServer
            && IsSpawned
            && NetworkManager != null
            && NetworkManager.IsListening
            && !NetworkManager.ShutdownInProgress;
        if (canNotifyClients)
            HideSmokeScreenClientRpc();
        else
        {
            ClearSmokeScreenVisualsLocal();
            RefreshClientFogForSmokeChange();
        }
    }

    // Server-only. The first call clones the active map so removals never touch the canonical MapCatalog entry;
    // the next match's MatchOptions.SetCurrent restores it. Not gated to a round phase.
    public bool TryDestroyWallCell(Vector2Int cell)
    {
        if (!IsServer || matchEnded || !wallLayout.Contains(cell))
            return false;

        ApplyWallDestructionLocal(cell);
        Vector3 wallCentre = gridCoordToWorld(cell);
        RecordReplayEvent(ReplayEventKind.WallDestroyed, null, wallCentre, wallCentre);

        if (IsSpawned && NetworkManager != null && NetworkManager.IsListening)
            DestroyWallCellClientRpc(cell);

        return true;
    }

    [ClientRpc]
    private void DestroyWallCellClientRpc(Vector2Int cell)
    {
        // The host already applied this through TryDestroyWallCell.
        if (IsServer)
            return;

        ApplyWallDestructionLocal(cell);
    }

    // Runs on the server and clients alike; setting serverFogDirty is inert on a client.
    private void ApplyWallDestructionLocal(Vector2Int cell)
    {
        EnsureWallDestructionMap().Walls.Remove(cell);
        if (TryGetWallInstance(cell, out GameObject wallInstance))
            wallInstance.SetActive(false);
        RefreshWallCornerPlugsAround(cell);
        serverFogDirty = true;
    }

    public void RefreshWallCornerPlugsAround(Vector2Int cell)
    {
        foreach (Vector2Int offset in WallCornerPlugs.DiagonalOffsets)
        {
            if (TryGetWallInstance(cell + offset, out GameObject neighbour))
                neighbour.GetComponent<WallCornerPlugs>()?.Apply();
        }
    }

    public bool TryGetWallInstance(Vector2Int cell, out GameObject wallInstance)
    {
        EnsureWallInstanceRegistry();
        return wallInstancesByCell.TryGetValue(cell, out wallInstance) && wallInstance != null;
    }

    private MapDefinition EnsureWallDestructionMap()
    {
        if (wallDestructionMap == null)
        {
            MapDefinition active = MapCatalog.Active;
            wallDestructionMap = active.WithWalls(active.Walls);
            MapCatalog.SetActive(wallDestructionMap);
        }
        return wallDestructionMap;
    }

    // Derives each wall's cell from its own transform, the same way CoverVariant does.
    private void EnsureWallInstanceRegistry()
    {
        if (wallInstancesByCell.Count > 0)
            return;

        foreach (
            CoverVariant coverVariant in FindObjectsByType<CoverVariant>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            Vector2Int cell = new(
                Mathf.RoundToInt(coverVariant.transform.position.x / cellSize),
                Mathf.RoundToInt(coverVariant.transform.position.z / cellSize)
            );
            wallInstancesByCell[cell] = coverVariant.gameObject;
        }
    }

    private void ClearWallDestructionState()
    {
        wallDestructionMap = null;
        wallInstancesByCell.Clear();
    }

    [ClientRpc]
    private void ShowSmokeScreenClientRpc(
        Vector3[] cellWorldPositions,
        ClientRpcParams clientRpcParams = default
    )
    {
        ShowSmokeScreenLocal(cellWorldPositions);
    }

    private void ShowSmokeScreenLocal(Vector3[] cellWorldPositions)
    {
        ClearSmokeScreenVisualsLocal();
        if (!IsClient)
            return;
        if (cellWorldPositions == null || cellWorldPositions.Length == 0)
        {
            RefreshClientFogForSmokeChange();
            return;
        }

        foreach (Vector3 cellWorldPosition in cellWorldPositions)
            clientSmokeCells.Add(GridSystem.ConvertToGridCoords(cellWorldPosition));

        clientSmokeVisual = SmokeScreenVisual.Create(transform, cellWorldPositions, cellSize);
        clientSmokeVisualRoot = clientSmokeVisual.gameObject;

        // Seeded now and kept current after: by the fog loop with fog on, by the smoke's own loop with fog off.
        RefreshClientFogForSmokeChange();
        StartClientSmokeVision();
    }

#if UNITY_EDITOR
    // DEV: stands a screen up through the real path so its seen cells are seeded and the vision loop runs.
    public void DevShowSmokeScreen(Vector3[] cellWorldPositions) =>
        ShowSmokeScreenLocal(cellWorldPositions);

    public void DevHideSmokeScreen()
    {
        ClearSmokeScreenVisualsLocal();
        RefreshClientFogForSmokeChange();
    }
#endif

    [ClientRpc]
    private void HideSmokeScreenClientRpc()
    {
        ClearSmokeScreenVisualsLocal();
        RefreshClientFogForSmokeChange();
    }

    private void ClearSmokeScreenVisualsLocal()
    {
        clientSmokeCells.Clear();
        ClearSmokeOccupantConcealment();

        StopClientSmokeVision();
        clientSmokeVisual = null;
        if (clientSmokeVisualRoot != null)
        {
            // The visual owns its runtime materials and releases them with the object.
            clientSmokeVisualRoot.SetActive(false);
            Destroy(clientSmokeVisualRoot);
            clientSmokeVisualRoot = null;
        }
    }

    private void RefreshClientFogForSmokeChange()
    {
        if (!IsClient || !IsSpawned)
            return;

        if (FogOfWarEnabled && fogOverlayTiles.Count > 0)
        {
            UpdateClientFogOverlay();
            return;
        }

        // No overlay to redraw, but the screen still needs the visible cells.
        if (TryComputeLocalVisibleCells(out HashSet<Vector2Int> visibleCells))
            RefreshSmokeSeenCells(visibleCells);
    }

    private void RefreshSmokeSeenCells(HashSet<Vector2Int> visibleCells)
    {
        if (clientSmokeVisual != null)
            clientSmokeVisual.SetSeenCells(visibleCells);
        RefreshSmokeOccupantConcealment(visibleCells);
    }

    private void RefreshSmokeOccupantConcealment(HashSet<Vector2Int> visibleCells)
    {
        if (!IsClient)
            return;

        HashSet<GameObject> conceal = new();
        if (clientSmokeCells.Count > 0 && visibleCells != null)
        {
            foreach (GameObject[] teamUnits in allTeamUnitObjects.Values)
            {
                if (teamUnits == null)
                    continue;

                foreach (GameObject unit in teamUnits)
                {
                    if (!IsLivingUnit(unit))
                        continue;

                    Vector2Int cell = GridSystem.ConvertToGridCoords(unit.transform.position);
                    if (
                        !clientSmokeCells.Contains(cell)
                        || visibleCells.Contains(cell)
                        || IsCastVisible(unit)
                        || IsForceRevealedToTeam(unit, LocalTeamIndex)
                    )
                    {
                        continue;
                    }

                    conceal.Add(unit);
                }
            }
        }

        foreach (GameObject unit in conceal)
        {
            smokeConcealedUnits.Add(unit);
            SetUnitVisualsLocal(unit, false);
        }

        List<GameObject> released = null;
        foreach (GameObject unit in smokeConcealedUnits)
        {
            if (unit != null && conceal.Contains(unit))
                continue;
            released ??= new List<GameObject>();
            released.Add(unit);
        }

        if (released == null)
            return;

        foreach (GameObject unit in released)
        {
            smokeConcealedUnits.Remove(unit);
            if (unit == null || !IsLivingUnit(unit))
                continue;
            if (ShouldRevealAfterSmokeConcealment(unit, visibleCells))
                SetUnitVisualsLocal(unit, true);
        }
    }

    private void ClearSmokeOccupantConcealment()
    {
        if (smokeConcealedUnits.Count == 0)
            return;

        TryComputeLocalVisibleCells(out HashSet<Vector2Int> visibleCells);
        GameObject[] concealed = new GameObject[smokeConcealedUnits.Count];
        smokeConcealedUnits.CopyTo(concealed);
        smokeConcealedUnits.Clear();

        foreach (GameObject unit in concealed)
        {
            if (unit == null || !IsLivingUnit(unit))
                continue;
            if (ShouldRevealAfterSmokeConcealment(unit, visibleCells))
                SetUnitVisualsLocal(unit, true);
        }
    }

    private bool ShouldRevealAfterSmokeConcealment(
        GameObject unit,
        HashSet<Vector2Int> visibleCells
    )
    {
        Unit identity = unit.GetComponent<Unit>();
        if (identity == null || identity.CastVisible || identity.TeamIndex == LocalTeamIndex || !FogOfWarEnabled)
            return true;

        Vector2Int cell = GridSystem.ConvertToGridCoords(unit.transform.position);
        return visibleCells != null
            && (
                visibleCells.Contains(cell) || IsForceRevealedToTeam(unit, LocalTeamIndex)
            );
    }

    // Fog off only: with fog on the client fog loop already hands vision over every tick.
    private void StartClientSmokeVision()
    {
        if (!IsClient || FogOfWarEnabled || clientSmokeVisionCoroutine != null)
            return;

        clientSmokeVisionCoroutine = StartCoroutine(ClientSmokeVisionLoop());
    }

    private IEnumerator ClientSmokeVisionLoop()
    {
        while (IsClient && IsSpawned && clientSmokeVisual != null && !FogOfWarEnabled)
        {
            if (TryComputeLocalVisibleCells(out HashSet<Vector2Int> visibleCells))
                RefreshSmokeSeenCells(visibleCells);
            yield return new WaitForSeconds(FogUpdateIntervalSeconds);
        }

        clientSmokeVisionCoroutine = null;
    }

    private void StopClientSmokeVision()
    {
        if (clientSmokeVisionCoroutine == null)
            return;

        StopCoroutine(clientSmokeVisionCoroutine);
        clientSmokeVisionCoroutine = null;
    }

    List<(GameObject unit, Vector3 square, UnitData data)> CollectAbilityActivations(
        PathsDict paths
    )
    {
        List<(GameObject, Vector3, UnitData)> activations = new();
        foreach (var kvp in paths)
        {
            GameObject unit = kvp.Key;
            if (unit == null || !unit.activeInHierarchy || !kvp.Value.Item1)
                continue;
            if (unit.GetComponent<Ability>() == null)
                continue;
            Unit identity = unit.GetComponent<Unit>();
            if (identity == null || !identity.CanUseAbility)
                continue;

            var movement = unit.GetComponent<Movement>();
            if (movement == null || movement.unitData == null)
                continue;

            UnitData data = movement.unitData;
            List<Vector3> plan = kvp.Value.Item2;
            // Self-targeted abilities target the unit's own cell.
            Vector3 square = !data.selectAbilitySquare || plan.Count < 2 ? plan[0] : plan[^1];
            activations.Add((unit, square, data));
        }
        return activations;
    }

    // The canceller survives; every other plan on its team is wiped.
    private List<(GameObject unit, Vector3 square, UnitData data)> ActivationsSurvivingAlliedCancels(
        List<(GameObject unit, Vector3 square, UnitData data)> activations
    )
    {
        return ActivationsSurvivingAlliedCancels(
            activations,
            activation => activation.unit.GetComponent<Unit>()?.TeamIndex ?? -1,
            activation => activation.unit.GetComponent<Ability>()?.CancelsAlliedOrders ?? false
        );
    }

    public static List<T> ActivationsSurvivingAlliedCancels<T>(
        List<T> activations,
        System.Func<T, int> teamOf,
        System.Func<T, bool> cancelsAlliedOrders
    )
    {
        HashSet<int> cancellingTeams = activations
            .Where(cancelsAlliedOrders)
            .Select(teamOf)
            .Where(teamIndex => teamIndex >= 0)
            .ToHashSet();

        if (cancellingTeams.Count == 0)
            return activations;

        return activations
            .Where(activation =>
                cancelsAlliedOrders(activation)
                || !cancellingTeams.Contains(teamOf(activation))
            )
            .ToList();
    }

    private List<(GameObject unit, Vector3 square, UnitData data)> StartAbilityCooldowns(
        IEnumerable<(GameObject unit, Vector3 square, UnitData data)> activations,
        ISet<Unit> startedThisRound
    )
    {
        List<(GameObject unit, Vector3 square, UnitData data)> started = new();
        foreach (var activation in activations)
        {
            Unit identity = activation.unit != null ? activation.unit.GetComponent<Unit>() : null;
            if (identity == null || !identity.TryStartAbilityCooldown())
            {
                EndCastReveal(activation.unit);
                continue;
            }

            started.Add(activation);
            startedThisRound?.Add(identity);
            NotifyAbilityCooldownChanged(
                activation.unit,
                identity.AbilityCooldownRoundsRemaining
            );
        }
        return started;
    }

    public bool RefundAbilityCharge(GameObject unit)
    {
        Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
        if (!IsServer || identity == null || !identity.RefundAbilityCooldown())
            return false;

        NotifyAbilityCooldownChanged(unit, identity.AbilityCooldownRoundsRemaining);
        return true;
    }

    private void TickAbilityCooldownsAfterRound(ISet<Unit> startedThisRound)
    {
        if (!IsServer)
            return;

        foreach (var teamEntry in allTeamUnitObjects.OrderBy(entry => entry.Key))
        {
            foreach (GameObject unit in teamEntry.Value ?? System.Array.Empty<GameObject>())
            {
                Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
                if (
                    identity == null
                    || (startedThisRound != null && startedThisRound.Contains(identity))
                    || !identity.TickAbilityCooldownRound()
                )
                {
                    continue;
                }

                NotifyAbilityCooldownChanged(unit, identity.AbilityCooldownRoundsRemaining);
            }
        }
    }

    // Only open-ended boosts need ending; timed ones run out by themselves.
    private void ClearMoveSpeedBoosts()
    {
        if (!IsServer)
            return;

        foreach (var teamEntry in allTeamUnitObjects)
        {
            foreach (GameObject unit in teamEntry.Value ?? System.Array.Empty<GameObject>())
            {
                if (unit != null)
                    unit.GetComponent<Movement>()?.ClearTemporaryMoveSpeedBoost();
            }
        }
    }

    private void NotifyAbilityCooldownChanged(GameObject unit, int remainingRounds)
    {
        if (!IsServer || unit == null || NetworkManager == null)
            return;

        foreach (var teamEntry in allTeamUnitObjects)
        {
            int cardIndex = System.Array.IndexOf(teamEntry.Value, unit);
            if (
                cardIndex < 0
                || !TryGetHumanClientId(teamEntry.Key, out ulong clientId)
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                continue;
            }

            SetCardAbilityCooldownClientRpc(
                cardIndex,
                remainingRounds,
                NetworkHelper.ToClient(clientId)
            );
            break;
        }

        NotifyUnitCardStatusChanged(unit);
    }

    [ClientRpc]
    private void SetCardAbilityCooldownClientRpc(
        int cardIndex,
        int remainingRounds,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.SetCardAbilityCooldown(cardIndex, remainingRounds);
    }

    private static bool IsCastVisible(GameObject unit) =>
        unit != null && unit.TryGetComponent(out Unit identity) && identity.CastVisible;

    private void EndCastReveal(GameObject unit)
    {
        if (unit == null || !unit.TryGetComponent(out Unit identity))
            return;

        identity.SetCastVisible(false);
        serverFogDirty = true;
    }

    IEnumerator RunAbility(GameObject unit, Vector3 square, UnitData data)
    {
        if (unit == null || !unit.activeInHierarchy || !unit.TryGetComponent(out Ability ability))
        {
            EndCastReveal(unit);
            yield break;
        }

        if (unit.TryGetComponent(out NetworkObject networkObject) && networkObject.IsSpawned)
            ShowAbilityActivationFxClientRpc(networkObject);

        RecordReplayEvent(ReplayEventKind.Ability, unit, unit.transform.position, square);

        runningAbilities++;
        try
        {
            yield return ability.RunAbility(square, data.abilityRadius);
        }
        finally
        {
            runningAbilities--;
            EndCastReveal(unit);
        }
    }

    [ClientRpc]
    private void ShowAbilityActivationFxClientRpc(NetworkObjectReference caster) =>
        StartCoroutine(ShowCasterAuraWhenVisible(caster, AbilityActivationAura.CastSeconds));

    private static IEnumerator ShowCasterAuraWhenVisible(
        NetworkObjectReference unitReference,
        float duration,
        float hold = 0f
    )
    {
        // NetworkShow can spawn the caster a frame after the cue arrives.
        float end = Time.time + duration;
        do
        {
            if (unitReference.TryGet(out NetworkObject networkObject))
            {
                if (networkObject.TryGetComponent(out Unit caster))
                    AbilityActivationAura.Play(
                        caster.transform,
                        GetTeamColorForViewer(caster.TeamIndex),
                        end - Time.time,
                        hold
                    );
                yield break;
            }
            yield return null;
        } while (Time.time < end);
    }

    private static Vector3 ResolveAbilityEffectSquare(
        GameObject unit,
        Vector3 selectedSquare,
        UnitData data
    )
    {
        if (unit == null || data == null || !data.selectAbilityDirection)
            return selectedSquare;

        Vector2Int start = GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
        Vector2Int selected = GridSystem.ConvertToGridCoords(selectedSquare);
        if (!GridSystem.TryGetAdjacentDirection(start, selected, out Vector2Int direction))
            return selectedSquare;

        Vector2Int destination = GridSystem.GetDirectionalDestination(
            start,
            direction,
            data.abilityFixedDistance,
            wallLayout
        );
        return gridCoordToWorld(destination);
    }

    // In dev mode the window waits indefinitely for DevInput.SubmitDodge() instead of a wall-clock timer.
    IEnumerator RunDodgePhase(
        List<(GameObject unit, Vector3 square, UnitData data)> activations,
        PathsDict paths
    )
    {
        currentPhase = Phase.Activating;
        HidePlanningCommitClientRpc();

        dodgeWindowEndTime = 0d;
        activeTelegraphs.Clear();
        activeShieldTelegraphs.Clear();
        activeTelegraphPaths.Clear();

        // Planning auras finish fading before the activation auras rise.
        yield return new WaitForSeconds(PlanningAuraClearSeconds);
        if (matchEnded || currentPhase != Phase.Activating)
            yield break;

        foreach (var activation in activations)
            activation.unit.GetComponent<Unit>().SetCastVisible(true);
        if (FogOfWarEnabled)
            UpdateAllUnitVisibility();

        foreach (var (unit, square, data) in activations)
        {
            bool isCone = unit.GetComponent<SuppressingFire>() != null;
            Vector3 effectSquare = ResolveAbilityEffectSquare(unit, square, data);
            if (isCone)
                effectSquare = SuppressingFire.ResolveConeAimPoint(unit, square);
            else if (data.responseDistLine)
                effectSquare = ResolveLineAbilityEndpoint(unit, square);
            // Only line and cone previews use a separate origin.
            Vector3 telegraphOrigin = data.responseDistLine || isCone
                ? unit.transform.position
                : effectSquare;
            bool isSmokeScreen = unit.GetComponent<Smoke>() != null;
            bool isLine = data.responseDistLine && !isCone;
            float telegraphRadius = isCone ? data.bulletRange : data.abilityRadius;
            float coneHalfSpread = isCone ? SuppressingFire.BarrageSpreadDegrees : 0f;
            int casterTeamIndex = unit.GetComponent<Unit>()?.TeamIndex ?? -1;
            // Kept so a rejoining seat is shown the same already-sanitized payload.
            activeTelegraphs.Add(
                (
                    telegraphOrigin,
                    effectSquare,
                    telegraphRadius,
                    isLine,
                    isSmokeScreen,
                    isCone,
                    coneHalfSpread,
                    casterTeamIndex
                )
            );
            ShowAbilityTelegraphClientRpc(
                telegraphOrigin,
                effectSquare,
                telegraphRadius,
                isLine,
                isSmokeScreen,
                isCone,
                coneHalfSpread,
                casterTeamIndex
            );

            Ability ability = unit.GetComponent<Ability>();
            if (!data.responseDistLine && !isCone && ability != null)
            {
                AbilityPathKind pathKind = ability.BuildPlannedPath(
                    square,
                    data,
                    telegraphPathPoints
                );
                if (pathKind != AbilityPathKind.None && telegraphPathPoints.Count >= 2)
                {
                    activeTelegraphPaths.Add(
                        (unit, telegraphPathPoints.ToArray(), pathKind, casterTeamIndex)
                    );
                    SendAbilityPathTelegraph(activeTelegraphPaths[^1]);
                }
            }

            NetworkObject casterObject = unit.GetComponent<NetworkObject>();
            if (
                unit.GetComponent<ShieldStance>() != null
                && casterObject != null
                && casterObject.IsSpawned
            )
            {
                activeShieldTelegraphs.Add((casterObject, square, casterTeamIndex));
                ShowShieldStanceTelegraphClientRpc(casterObject, square, casterTeamIndex);
            }
        }

        var threatenedTeams = new Dictionary<int, HashSet<GameObject>>();
        maxDiveRangeThisRound = 0;
        foreach (var (unit, square, data) in activations)
        {
            Unit casterIdentity = unit.GetComponent<Unit>();
            int enemyTeamIndex =
                casterIdentity != null ? GetEnemyTeamIndex(casterIdentity.TeamIndex) : -1;
            string enemyTeam = GetTeamName(enemyTeamIndex);
            if (enemyTeamIndex < 0 || enemyTeam == null || data.responseRange <= 0f)
                continue;

            Vector3 effectSquare = ResolveAbilityEffectSquare(unit, square, data);
            List<GameObject> threatened = data.responseDistLine
                ? GetUnitsInRangeOfLine(
                    unit.transform.position,
                    ResolveLineAbilityEndpoint(unit, square),
                    enemyTeam,
                    data.responseRange
                )
                : Helper.GetObjectsInRange(effectSquare, enemyTeam, data.responseRange);

            if (threatened.Count == 0)
                continue;

            maxDiveRangeThisRound = Mathf.Max(maxDiveRangeThisRound, data.diveRange);
            if (!threatenedTeams.TryGetValue(enemyTeamIndex, out var set))
                threatenedTeams[enemyTeamIndex] = set = new HashSet<GameObject>();
            foreach (GameObject t in threatened)
            {
                if (
                    t != null
                    && t.activeInHierarchy
                    && t.GetComponent<Unit>()?.TeamIndex == enemyTeamIndex
                )
                {
                    set.Add(t);
                }
            }
        }
        threatenedTeams = threatenedTeams
            .Where(kvp => kvp.Value.Count > 0)
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

        RevealAbilityTelegraphsClientRpc(
            activations.Select(cast => (NetworkObjectReference)cast.unit.GetComponent<NetworkObject>()).ToArray()
        );
        yield return new WaitForSeconds(AbilityRevealSeconds);
        if (matchEnded || currentPhase != Phase.Activating || threatenedTeams.Count == 0)
            yield break;

        currentPhase = Phase.Dodging;
        dodgeAlerted = threatenedTeams;
        dodgeAlertedTeamsThisRound.UnionWith(dodgeAlerted.Keys);

        // Alert icons and unit references are sent only to each threatened team's client.
        SetDodgeAlerts(true);

        dodgeDivePaths = new PathsDict();
        dodgeResponsesReceived.Clear();
        devDodgeSubmitted = false;

        HashSet<int> casterTeamsAwaitingDodge = activations
            .Select(activation => activation.unit.GetComponent<Unit>())
            .Where(identity =>
                identity != null && dodgeAlerted.ContainsKey(GetEnemyTeamIndex(identity.TeamIndex))
            )
            .Select(identity => identity.TeamIndex)
            .ToHashSet();
        SetDodgeGuidanceForHumanTeams(casterTeamsAwaitingDodge);
        // Kept for the window so a returning seat is told what it was told when the window opened.
        dodgeCasterTeams.Clear();
        dodgeCasterTeams.UnionWith(casterTeamsAwaitingDodge);

        if (
            botPlayer != null
            // The sandbox designer answers for this crew; a bot stand-still response would close the window first.
            && !DesignerControlsBothCrews
            && dodgeAlerted.TryGetValue(botPlayer.TeamIndex, out HashSet<GameObject> botAlerted)
        )
        {
            PathsDict crewOrders = new();
            foreach (GameObject ally in GetTeamUnits(botPlayer.TeamIndex))
            {
                if (ally != null && paths.TryGetValue(ally, out var order))
                    crewOrders[ally] = order;
            }
            PathsDict botDodges = SanitizePaths(
                botPlayer.CreateDodgeContribution(
                    botAlerted, activations, maxDiveRangeThisRound, crewOrders
                ),
                botPlayer.TeamIndex,
                maxDiveRangeThisRound
            );
            foreach (var kvp in botDodges)
            {
                if (botAlerted.Contains(kvp.Key))
                    dodgeDivePaths[kvp.Key] = kvp.Value;
            }
            dodgeResponsesReceived.Add(botPlayer.TeamIndex);
        }

        if (
            tutorialDirector != null
            && dodgeAlerted.TryGetValue(OpponentTeamIndex, out HashSet<GameObject> taughtAlerted)
        )
        {
            PathsDict scriptedDives = SanitizePaths(
                tutorialDirector.CreateEnemyDodge(taughtAlerted),
                OpponentTeamIndex,
                maxDiveRangeThisRound
            );
            foreach (var kvp in scriptedDives)
            {
                if (taughtAlerted.Contains(kvp.Key))
                    dodgeDivePaths[kvp.Key] = kvp.Value;
            }
            dodgeResponsesReceived.Add(OpponentTeamIndex);
            yield return new WaitForSeconds(TutorialDirector.EnemyDodgeDelaySeconds);
        }

        if (devMode)
        {
            bool humanResponseNeeded = dodgeAlerted.Keys.Any(teamIndex =>
                TryGetHumanClientId(teamIndex, out _)
            );
            if (humanResponseNeeded)
            {
                // DevInput drives human dodges. An alerted bot has already answered above.
                while (!devDodgeSubmitted && devMode && !matchEnded)
                    yield return null;
            }
        }
        else
        {
            int mostAlerted = dodgeAlerted.Values.Max(set => set.Count);
            // The tutorial and sandbox windows are effectively open-ended; the client closes them on a dive or confirm.
            float window =
                TutorialSession.IsActive ? TutorialSession.PlanningSeconds
                : SandboxSession.IsActive || branchControl ? SandboxSession.PlanningSeconds
                : activations.Max(entry => entry.data.timeDivePerUnit) * mostAlerted;
            double endTime = NetworkManager.Singleton.ServerTime.Time + window;
            dodgeWindowEndTime = endTime;

            if (DesignerControlsBothCrews)
                OpenSandboxDodgeWindow(endTime);
            else
            {
                foreach (var kvp in dodgeAlerted)
                {
                    if (IsBotTeam(kvp.Key))
                        continue;
                    if (
                        !TryGetHumanClientId(kvp.Key, out ulong clientId)
                        || !NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId)
                    )
                    {
                        dodgeResponsesReceived.Add(kvp.Key);
                        continue;
                    }

                    NetworkObjectReference[] refs = kvp
                        .Value.Select(u => (NetworkObjectReference)u.GetComponent<NetworkObject>())
                        .ToArray();
                    StartDodgePlanningClientRpc(
                        endTime,
                        refs,
                        maxDiveRangeThisRound,
                        NetworkHelper.ToClient(clientId)
                    );
                }
            }

            // Reads the field so a window extended after opening (a returning seat, the dev hook) is waited out.
            while (
                dodgeResponsesReceived.Count < dodgeAlerted.Count
                && !matchEnded
                && NetworkManager.Singleton.ServerTime.Time < dodgeWindowEndTime + 1
            )
            {
                yield return null;
            }
        }

        // Apply dives: replace the dodger's planned move and cancel its own ability plan.
        foreach (var kvp in dodgeDivePaths)
        {
            if (!IsValidDodgeMovementPlan(kvp.Value.Item1, kvp.Value.Item2))
                continue;
            paths[kvp.Key] = (false, kvp.Value.Item2);
            diveUnitsThisRound.Add(kvp.Key);
            RoundDives[kvp.Key] = (false, new List<Vector3>(kvp.Value.Item2));
        }

        SetDodgeAlerts(false);
        dodgeAlerted = null;
        dodgeDivePaths = null;
        dodgeWindowEndTime = 0d;
        dodgeCasterTeams.Clear();
    }

    public static string GetDodgeGuidance(bool isThreatened, bool isCaster)
    {
        if (isThreatened)
            return ThreatenedDodgeGuidance;
        return isCaster ? CasterDodgeGuidance : NeutralDodgeGuidance;
    }

    public static MessagePerspective GetDodgeGuidancePerspective(bool isThreatened, bool isCaster)
    {
        if (isThreatened)
            return MessagePerspective.Enemy;
        return isCaster ? MessagePerspective.Friendly : MessagePerspective.Neutral;
    }

    private void SetDodgeGuidanceForHumanTeams(HashSet<int> casterTeamsAwaitingDodge)
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                !TryGetHumanClientId(teamIndex, out ulong clientId)
                || NetworkManager == null
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                continue;
            }

            // The sandbox designer answers for every alerted crew.
            bool isThreatened = DesignerControlsBothCrews || dodgeAlerted.ContainsKey(teamIndex);
            bool isCaster = casterTeamsAwaitingDodge.Contains(teamIndex);
            setOverlayUITextClientRpc(
                GetDodgeGuidance(isThreatened, isCaster),
                GetDodgeGuidancePerspective(isThreatened, isCaster),
                NetworkHelper.ToClient(clientId)
            );
        }
    }

    // Units whose movement this round is a dodge dive (executed at diveSpeed, then held down for
    // DodgeRecoverySeconds before the dodger can shoot).
    private readonly HashSet<GameObject> diveUnitsThisRound = new();

    // Rejects ability-flagged plans so their looser target-square rules are never read as movement.
    public static bool IsValidDodgeMovementPlan(
        bool isAbilityPlan,
        IReadOnlyCollection<Vector3> path
    )
    {
        return !isAbilityPlan && path != null && path.Count > 1;
    }

    void SetDodgeAlerts(bool active, ulong? onlyClientId = null)
    {
        if (dodgeAlerted == null)
            return;
        foreach (var teamEntry in dodgeAlerted)
        {
            if (
                !TryGetDodgeAudienceClientId(teamEntry.Key, out ulong clientId)
                || NetworkManager.Singleton == null
                || !NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId)
                || (onlyClientId.HasValue && clientId != onlyClientId.Value)
            )
            {
                continue;
            }

            ClientRpcParams targetClient = NetworkHelper.ToClient(clientId);
            foreach (GameObject unit in teamEntry.Value)
            {
                var netObj = unit != null ? unit.GetComponent<NetworkObject>() : null;
                if (netObj != null && NetworkHelper.Instance != null)
                {
                    NetworkHelper.Instance.SetActiveClientRpc(
                        netObj,
                        "UnitCanvas/Alert",
                        active,
                        targetClient
                    );
                }

                // Sent to the dodging seat alone, like the alert, so the shooter is not told which units were shot at.
                if (netObj != null && netObj.IsSpawned && unit.TryGetComponent(out AnimationHandler rig))
                    rig.PlayPrivateAnimationClientRpc(active ? "Dodge" : "Idle", targetClient);
            }
        }
    }

    // The sandbox designer is handed every alerted unit, own crew first, and one confirm answers for all.
    private void OpenSandboxDodgeWindow(double endTime)
    {
        if (
            !TryGetHumanClientId(HostTeamIndex, out ulong designerClientId)
            || NetworkManager.Singleton == null
            || !NetworkManager.Singleton.ConnectedClients.ContainsKey(designerClientId)
        )
        {
            foreach (int alertedTeamIndex in dodgeAlerted.Keys)
                dodgeResponsesReceived.Add(alertedTeamIndex);
            return;
        }

        NetworkObjectReference[] refs = dodgeAlerted
            .OrderBy(entry => entry.Key == HostTeamIndex ? 0 : 1)
            .SelectMany(entry => entry.Value)
            .Where(unit => unit != null && unit.GetComponent<NetworkObject>() != null)
            .Select(unit => (NetworkObjectReference)unit.GetComponent<NetworkObject>())
            .ToArray();
        SandboxSession.SetLoadedDives(sandboxLoadedDives);
        sandboxLoadedDives = null;
        StartDodgePlanningClientRpc(
            endTime,
            refs,
            maxDiveRangeThisRound,
            NetworkHelper.ToClient(designerClientId)
        );
    }

    private bool TryGetDodgeAudienceClientId(int teamIndex, out ulong clientId)
    {
        return DesignerControlsBothCrews
            ? TryGetHumanClientId(HostTeamIndex, out clientId)
            : TryGetHumanClientId(teamIndex, out clientId);
    }

    [ClientRpc]
    void StartDodgePlanningClientRpc(
        double endTime,
        NetworkObjectReference[] unitRefs,
        int diveRange,
        ClientRpcParams clientRpcParams = default
    )
    {
        List<GameObject> units = new();
        foreach (NetworkObjectReference unitRef in unitRefs)
        {
            if (unitRef.TryGet(out NetworkObject netObj))
                units.Add(netObj.gameObject);
        }
        if (units.Count == 0)
            return;

        GameHUDController.Instance?.DismissOpenSheets();

        StartCoroutine(
            transform
                .GetComponent<PlanMovement>()
                .StartPlanning(
                    (paths, _) => SendDodgePathsToServerRpc(paths),
                    endTime,
                    units,
                    diveRange
                )
        );
    }

    [ServerRpc(RequireOwnership = false)]
    void SendDodgePathsToServerRpc(PathsDict paths, ServerRpcParams rpcParams = default)
    {
        if (devMode)
            return; // DevInput drives dodges in dev mode.

        ulong sender = rpcParams.Receive.SenderClientId;
        int senderTeamIndex = GetTeamIndexForClient(sender);
        if (senderTeamIndex < 0 || dodgeAlerted == null)
            return;

        AcceptDodgeResponse(senderTeamIndex, paths);

        // The sender path only accepts its own team, so the designer's dives for the opposing crew are read back from the session.
        if (DesignerControlsBothCrews)
            AcceptDodgeResponse(OpponentTeamIndex, SandboxSession.ConsumeEnemyDodge());
    }

    // Only for alerted units, and only once per team.
    private void AcceptDodgeResponse(int teamIndex, PathsDict paths)
    {
        if (
            !dodgeAlerted.TryGetValue(teamIndex, out HashSet<GameObject> allowed)
            || dodgeResponsesReceived.Contains(teamIndex)
        )
        {
            return;
        }

        PathsDict sanitized = SanitizePaths(
            paths ?? new PathsDict(),
            teamIndex,
            maxDiveRangeThisRound
        );
        foreach (var kvp in sanitized)
        {
            if (allowed.Contains(kvp.Key))
                dodgeDivePaths[kvp.Key] = kvp.Value;
        }
        dodgeResponsesReceived.Add(teamIndex);
    }

    // DEV: queue-free server-side dodge submission (any alerted unit, no mouse).
    public void DevSubmitDodgeServer(PathsDict rawPaths)
    {
        if (!IsServer)
        {
            Debug.LogWarning("[GameLoop] DevSubmitDodgeServer must be called on the server/host.");
            return;
        }
        if (dodgeAlerted == null)
        {
            Debug.LogWarning("[GameLoop] No dodge phase is active.");
            return;
        }

        foreach (var teamEntry in dodgeAlerted)
        {
            if (!TryGetHumanClientId(teamEntry.Key, out _))
                continue;

            PathsDict sanitized = SanitizePaths(
                rawPaths ?? new PathsDict(),
                teamEntry.Key,
                maxDiveRangeThisRound
            );
            foreach (var kvp in sanitized)
            {
                if (teamEntry.Value.Contains(kvp.Key))
                    dodgeDivePaths[kvp.Key] = kvp.Value;
            }
        }
        devDodgeSubmitted = true;
        Debug.Log(
            $"[GameLoop] Dev dodge submitted for {dodgeDivePaths.Count} unit(s); ending dodge window."
        );
    }

    List<GameObject> GetUnitsInRangeOfLine(
        Vector3 casterPos,
        Vector3 lineEnd,
        string team,
        float range
    )
    {
        List<GameObject> unitsInRange = new();
        if (lineEnd == casterPos)
            return unitsInRange;

        foreach (GameObject targetUnit in GameObject.FindGameObjectsWithTag(team))
        {
            float distanceToLine = DistancePointToLineSegment(
                targetUnit.transform.position,
                casterPos,
                lineEnd
            );
            if (distanceToLine <= range * cellSize)
                unitsInRange.Add(targetUnit);
        }
        return unitsInRange;
    }

    // Aimed level at muzzle height as AreaLock's beam runs; aiming at the floor square would tilt the
    // overshoot into the floor and under the cover meant to stop it.
    public static Vector3 ResolveLineAbilityEndpoint(GameObject unit, Vector3 selectedSquare)
    {
        if (unit == null)
            return selectedSquare;

        BunkerBuster bunkerBuster = unit.GetComponent<BunkerBuster>();
        if (bunkerBuster != null)
            return bunkerBuster.ResolvePlannedImpactPoint(selectedSquare);

        Vector3 casterPosition = unit.transform.position;
        Vector3 aimPoint = new(selectedSquare.x, casterPosition.y, selectedSquare.z);
        Vector3 direction = (aimPoint - casterPosition).normalized;
        if (direction == Vector3.zero)
            return casterPosition;

        Vector3 endpoint = aimPoint + direction * 50f;
        if (
            Physics.Raycast(
                casterPosition,
                direction,
                out RaycastHit hit,
                Mathf.Infinity,
                LayerMask.GetMask("Walls")
            )
        )
        {
            endpoint = hit.point;
        }

        return endpoint;
    }

    static float DistancePointToLineSegment(Vector3 point, Vector3 lineStart, Vector3 lineEnd)
    {
        Vector2 point2D = new(point.x, point.z);
        Vector2 lineStart2D = new(lineStart.x, lineStart.z);
        Vector2 lineEnd2D = new(lineEnd.x, lineEnd.z);

        Vector2 lineDirection = lineEnd2D - lineStart2D;
        float lineLength = lineDirection.magnitude;
        if (lineDirection == Vector2.zero)
            return Vector2.Distance(point2D, lineStart2D);

        Vector2 lineDirectionNormalized = lineDirection.normalized;
        float projectionLength = Vector2.Dot(point2D - lineStart2D, lineDirectionNormalized);

        if (projectionLength < 0f)
            return float.MaxValue; // Behind the caster: not threatened.
        if (projectionLength > lineLength)
            return Vector2.Distance(point2D, lineEnd2D);

        Vector2 closestPointOnLine = lineStart2D + lineDirectionNormalized * projectionLength;
        return Vector2.Distance(point2D, closestPointOnLine);
    }

    // === ABILITY TELEGRAPH VISUALS (client-side, runtime-generated like AreaLock's laser) ===

    private const string AbilityRevealLabel = "Activating abilities";
    private const float PlanningAuraClearSeconds = AbilityActivationAura.ReleaseSeconds + 0.3f;
    private const float AbilityChargeSeconds = 1.4f;
    private const float AbilityTargetDelay = 0.8f;
    private const float AbilityTraceSeconds = 0.65f;
    private const float AbilityTargetSeconds = 1.15f;
    private const float AbilityRevealSeconds = AbilityTargetDelay + AbilityTargetSeconds;
    private const float AbilityAuraHoldSeconds =
        AbilityRevealSeconds - AbilityChargeSeconds * AbilityActivationAura.HoldProgress;

    [ClientRpc]
    private void RevealAbilityTelegraphsClientRpc(NetworkObjectReference[] casters)
    {
        GameHUDController.Instance?.SetPhase(AbilityRevealLabel, MessagePerspective.Neutral);
        foreach (var caster in casters)
            StartCoroutine(ShowCasterAuraWhenVisible(caster, AbilityChargeSeconds, AbilityAuraHoldSeconds));

        StartCoroutine(RevealTargetsAfterCharge(clientTelegraphs.ToArray()));
    }

    private IEnumerator RevealTargetsAfterCharge(GameObject[] markers)
    {
        foreach (GameObject marker in markers)
        {
            if (marker != null)
                marker.SetActive(false);
        }

        yield return new WaitForSeconds(AbilityTargetDelay);
        foreach (GameObject marker in markers)
        {
            if (marker == null)
                continue;

            marker.SetActive(true);
            if (marker.TryGetComponent(out AbilityPathIndicator path))
                path.Reveal(AbilityTraceSeconds);
            else if (marker.TryGetComponent(out LineRenderer line))
                StartCoroutine(RevealTargetLine(line));
            else if (marker.TryGetComponent<MeshRenderer>(out _))
                StartCoroutine(RevealTargetArea(marker.transform));
        }
    }

    private static IEnumerator RevealTargetArea(Transform area)
    {
        Vector3 size = area.localScale;
        for (float elapsed = 0; elapsed < AbilityTargetSeconds; elapsed += Time.deltaTime)
        {
            if (area == null)
                yield break;

            float progress = Mathf.InverseLerp(0.25f, 0.8f, elapsed / AbilityTargetSeconds);
            float scale = Mathf.SmoothStep(0.08f, 1f, progress);
            area.localScale = new Vector3(size.x * scale, size.y, size.z * scale);
            yield return null;
        }
        if (area != null)
            area.localScale = size;
    }

    private static IEnumerator RevealTargetLine(LineRenderer line)
    {
        Vector3 start = line.GetPosition(0);
        Vector3 end = line.GetPosition(1);
        float width = line.widthMultiplier;
        for (float elapsed = 0; elapsed < AbilityTargetSeconds; elapsed += Time.deltaTime)
        {
            if (line == null)
                yield break;

            float progress = elapsed / AbilityTargetSeconds;
            if (!line.loop)
                line.SetPosition(1, Vector3.Lerp(start, end, elapsed / AbilityTraceSeconds));
            line.widthMultiplier = width * (1f + Mathf.Sin(progress * Mathf.PI));
            yield return null;
        }
        if (line != null)
        {
            line.SetPosition(1, end);
            line.widthMultiplier = width;
        }
    }

    [ClientRpc]
    void ShowAbilityTelegraphClientRpc(
        Vector3 casterPos,
        Vector3 square,
        float radiusCells,
        bool line,
        bool isSmokeScreen,
        bool isCone,
        float coneHalfSpreadDegrees,
        int casterTeamIndex,
        ClientRpcParams clientRpcParams = default
    )
    {
        Color color =
            casterTeamIndex >= 0
                ? GetTeamColorForViewer(casterTeamIndex)
                : TeamPalette.AbilityTelegraph;

        if (isCone)
        {
            if (square == casterPos)
                return;

            Vector3 direction = square - casterPos;
            direction.y = 0f;
            if (direction.sqrMagnitude < 1e-6f)
                return;

            GameObject cone = SuppressingFire.CreateConePreview(
                null,
                casterPos,
                direction,
                color.WithAlpha(0.8f),
                radiusCells,
                "AbilityTelegraphCone",
                coneHalfSpreadDegrees
            );
            if (cone != null)
                clientTelegraphs.Add(cone);
        }
        else if (line)
        {
            if (square == casterPos)
                return;

            GameObject laserObject = new("AbilityTelegraphLine");
            LineRenderer lr = laserObject.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = color.WithAlpha(0.8f);
            lr.startWidth = lr.endWidth = 0.15f;
            lr.positionCount = 2;
            lr.SetPosition(0, casterPos);
            lr.SetPosition(1, square);
            clientTelegraphs.Add(laserObject);

            if (radiusCells > 0f)
                CreateTelegraphBlastDisc(square, radiusCells, color);
        }
        else if (isSmokeScreen)
        {
            Vector2Int center = GridSystem.ConvertToGridCoords(square);
            foreach (
                Vector2Int cell in GridSystem.GetBoardSquareFootprint(center, Smoke.FootprintRadius)
            )
            {
                CreateTelegraphCellOutline(cell, color);
            }
        }
        else if (radiusCells > 0f)
        {
            CreateTelegraphBlastDisc(square, radiusCells, color);
        }
        else
        {
            CreateTelegraphCellOutline(GridSystem.ConvertToGridCoords(square), color);
        }
    }

    // Addressed by caster reference: the slab is cut from the caster's geometry, and a caster this client cannot see resolves to nothing.
    [ClientRpc]
    void ShowShieldStanceTelegraphClientRpc(
        NetworkObjectReference casterReference,
        Vector3 abilitySquare,
        int casterTeamIndex,
        ClientRpcParams clientRpcParams = default
    )
    {
        if (!casterReference.TryGet(out NetworkObject casterObject))
            return;

        GameObject preview = ShieldStancePreview.Create(
            casterObject.gameObject,
            abilitySquare,
            GetTeamColorForViewer(casterTeamIndex)
        );
        if (preview != null)
            clientTelegraphs.Add(preview);
    }

    void SendAbilityPathTelegraph(
        (GameObject caster, Vector3[] points, AbilityPathKind kind, int casterTeamIndex) path,
        ulong? onlyClientId = null
    )
    {
        if (path.caster == null || NetworkManager == null)
            return;

        HashSet<ulong> audience = new();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                TryGetDodgeAudienceClientId(teamIndex, out ulong clientId)
                && NetworkManager.ConnectedClients.ContainsKey(clientId)
                && (!onlyClientId.HasValue || clientId == onlyClientId.Value)
                && (
                    teamIndex == path.casterTeamIndex
                    || IsCastVisible(path.caster)
                    || CanTeamObserveUnit(teamIndex, path.caster)
                )
            )
            {
                audience.Add(clientId);
            }
        }

        foreach (ulong clientId in audience)
        {
            ShowAbilityPathTelegraphClientRpc(
                path.points,
                path.kind,
                path.casterTeamIndex,
                NetworkHelper.ToClient(clientId)
            );
        }
    }

    [ClientRpc]
    void ShowAbilityPathTelegraphClientRpc(
        Vector3[] points,
        AbilityPathKind kind,
        int casterTeamIndex,
        ClientRpcParams clientRpcParams = default
    )
    {
        Color color =
            casterTeamIndex >= 0
                ? GetTeamColorForViewer(casterTeamIndex)
                : TeamPalette.AbilityTelegraph;
        AbilityPathIndicator indicator = AbilityPathIndicator.Create(null, "AbilityTelegraphPath");
        indicator.Show(points, kind, color.WithAlpha(0.8f));
        clientTelegraphs.Add(indicator.gameObject);
    }

    // Above the dive-range overlay's opaque quad at y=0.227, or the telegraph is depth-rejected under it.
    private const float TelegraphDiscHeight = 0.26f;
    private const float TelegraphOutlineHeight = 0.28f;

    // Centred on the deck, since a rocket's endpoint arrives carrying its flight height.
    void CreateTelegraphBlastDisc(Vector3 center, float radiusCells, Color color) =>
        clientTelegraphs.Add(BuildTelegraphBlastDisc(null, center, radiusCells, color));

    void CreateTelegraphCellOutline(Vector2Int cell, Color color) =>
        clientTelegraphs.Add(BuildTelegraphCellOutline(null, cell, color));

    public static GameObject BuildTelegraphBlastDisc(
        Transform parent,
        Vector3 center,
        float radiusCells,
        Color color
    )
    {
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Collider markerCollider = marker.GetComponent<Collider>();
        markerCollider.enabled = false;
        Destroy(markerCollider);
        marker.name = "AbilityTelegraphMarker";
        float diameter = 2f * radiusCells * cellSize;
        marker.transform.position = new Vector3(center.x, TelegraphDiscHeight, center.z);
        marker.transform.localScale = new Vector3(diameter, 0.05f, diameter);
        var rend = marker.GetComponent<Renderer>();
        rend.material = new Material(Shader.Find("Sprites/Default"));
        rend.material.color = color.WithAlpha(0.5f);
        marker.transform.SetParent(parent, true);
        return marker;
    }

    public static GameObject BuildTelegraphCellOutline(Transform parent, Vector2Int cell, Color color)
    {
        GameObject marker = new($"AbilityTelegraphCell_{cell.x}_{cell.y}");
        LineRenderer lineRenderer = marker.AddComponent<LineRenderer>();
        lineRenderer.material = new Material(Shader.Find("Sprites/Default"));
        lineRenderer.startColor = lineRenderer.endColor = color.WithAlpha(0.85f);
        lineRenderer.startWidth = lineRenderer.endWidth = 0.08f;
        lineRenderer.loop = true;
        lineRenderer.positionCount = 4;

        Vector3 cellCenter = gridCoordToWorld(cell) + Vector3.up * TelegraphOutlineHeight;
        float halfSize = cellSize * 0.46f;
        lineRenderer.SetPositions(
            new[]
            {
                cellCenter + new Vector3(-halfSize, 0f, -halfSize),
                cellCenter + new Vector3(-halfSize, 0f, halfSize),
                cellCenter + new Vector3(halfSize, 0f, halfSize),
                cellCenter + new Vector3(halfSize, 0f, -halfSize),
            }
        );
        marker.transform.SetParent(parent, true);
        return marker;
    }

    // Only the smoke steps aside; the replay redraws the fog tiles itself.
    public void SetLiveBoardOverlaysVisible(bool visible)
    {
        if (clientSmokeVisualRoot != null)
            clientSmokeVisualRoot.SetActive(visible);
    }

    [ClientRpc]
    void HideAbilityTelegraphsClientRpc()
    {
        foreach (GameObject telegraph in clientTelegraphs)
        {
            if (telegraph != null)
            {
                // Destroy is deferred to the end of the frame; deactivate so it is already gone this frame.
                telegraph.SetActive(false);
                Destroy(telegraph);
            }
        }
        clientTelegraphs.Clear();
    }

    // === KING OF THE HILL ===

    public static HillControlStatus DetermineHillControl(
        IEnumerable<Vector2Int> hostTeamCells,
        IEnumerable<Vector2Int> opponentTeamCells,
        out int controllingTeamIndex
    )
    {
        bool hostPresent = (hostTeamCells ?? Enumerable.Empty<Vector2Int>()).Any(
            KingOfTheHillCells.Contains
        );
        bool opponentPresent = (opponentTeamCells ?? Enumerable.Empty<Vector2Int>()).Any(
            KingOfTheHillCells.Contains
        );

        if (hostPresent && opponentPresent)
        {
            controllingTeamIndex = NoHillController;
            return HillControlStatus.Contested;
        }

        if (hostPresent)
        {
            controllingTeamIndex = HostTeamIndex;
            return HillControlStatus.Controlled;
        }

        if (opponentPresent)
        {
            controllingTeamIndex = OpponentTeamIndex;
            return HillControlStatus.Controlled;
        }

        controllingTeamIndex = NoHillController;
        return HillControlStatus.Empty;
    }

    public static HillControlState AdvanceHillControlState(
        HillControlState previous,
        HillControlStatus status,
        int controllingTeamIndex
    )
    {
        if (
            status != HillControlStatus.Controlled
            || (controllingTeamIndex != HostTeamIndex && controllingTeamIndex != OpponentTeamIndex)
        )
        {
            return new HillControlState(status, NoHillController, 0);
        }

        int nextStreak =
            previous.Status == HillControlStatus.Controlled
            && previous.ControllingTeamIndex == controllingTeamIndex
                ? previous.Streak + 1
                : 1;
        return new HillControlState(
            HillControlStatus.Controlled,
            controllingTeamIndex,
            Mathf.Min(HillControlRoundsToWin, nextStreak)
        );
    }

    private static readonly HashSet<GameMode> RespawnEnabledGameModes = new();

    public static bool ShouldRespawnEliminatedUnits(GameMode gameMode, int livingTeamCount)
    {
        return livingTeamCount == TeamCount && RespawnEnabledGameModes.Contains(gameMode);
    }

    private bool ResolveKingOfTheHillRound()
    {
        HillControlStatus status = DetermineHillControl(
            GetLivingUnitCells(HostTeamIndex),
            GetLivingUnitCells(OpponentTeamIndex),
            out int controllingTeamIndex
        );
        HillControlState next = AdvanceHillControlState(
            replicatedHillControl.Value,
            status,
            controllingTeamIndex
        );
        replicatedHillControl.Value = next;
        RecordBattleReportHill(next);

        if (next.Status != HillControlStatus.Controlled || next.Streak < HillControlRoundsToWin)
        {
            return false;
        }

        FinishGame(
            MatchResult.ForWinner(next.ControllingTeamIndex, MatchResultReason.KingOfTheHill)
        );
        return true;
    }

    // === ESCORT THE PRESIDENT ===

    public EscortState EscortStatus => replicatedEscortState.Value;

    public HashSet<Vector2Int> EscortExtractionCellsFor(int teamIndex)
    {
        return EscortExtractionCellsFor(Options.gameMode, EscortSeries.LegNumber, teamIndex);
    }

    // Public for the lobby preview, for the same reason as CreateSpawnLayout.
    public static HashSet<Vector2Int> EscortExtractionCellsFor(
        GameMode gameMode,
        int legNumber,
        int teamIndex
    )
    {
        return gameMode == GameMode.EscortThePresident
            && EscortSeries.IsEscortingTeam(legNumber, teamIndex)
            ? EscortSeries.ExtractionCellsFor(teamIndex)
            : new HashSet<Vector2Int>();
    }

    public GameObject GetPresident(int teamIndex)
    {
        foreach (GameObject unit in GetTeamUnits(teamIndex))
        {
            if (unit != null && unit.GetComponent<PresidentialRecall>() != null)
                return unit;
        }
        return null;
    }

    private int PresidentCatalogIndex
    {
        get
        {
            if (presidentCatalogIndex != -2)
                return presidentCatalogIndex;

            presidentCatalogIndex = -1;
            for (int index = 0; index < (allUnits?.units?.Count ?? 0); index++)
            {
                GameObject model = allUnits.units[index]?.unitModel;
                if (model != null && model.GetComponent<PresidentialRecall>() != null)
                {
                    presidentCatalogIndex = index;
                    break;
                }
            }

            if (presidentCatalogIndex < 0)
            {
                Debug.LogError(
                    "[GameLoop] No unit in the catalogue carries PresidentialRecall, so Escort the "
                        + "President cannot field a president. Check AllUnits."
                );
            }
            return presidentCatalogIndex;
        }
    }

    private int ResolveFieldedCatalogIndex(int teamIndex, int rosterSlot, int selectedCatalogIndex)
    {
        if (
            !Options.IsEscort
            || rosterSlot != EscortSeries.PresidentRosterSlot
            || !EscortSeries.IsEscortingTeam(teamIndex)
        )
        {
            return selectedCatalogIndex;
        }

        int presidentIndex = PresidentCatalogIndex;
        return presidentIndex >= 0 ? presidentIndex : selectedCatalogIndex;
    }

    private bool ResolveEscortRound()
    {
        escortRoundsRemaining = Mathf.Max(0, escortRoundsRemaining - 1);
        PublishEscortState();
        if (escortRoundsRemaining == EscortSeries.FinalWarningRounds)
            AnnounceEscortFinalCall();

        List<EscortStanding> standings = new();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (!EscortSeries.IsEscortingTeam(teamIndex))
                continue;

            GameObject president = GetPresident(teamIndex);
            if (president == null)
            {
                Debug.LogError(
                    $"[GameLoop] Team {teamIndex} is escorting but has no president on the board."
                );
                continue;
            }

            bool alive = IsLivingUnit(president);
            Vector2Int cell = GridSystem.ConvertToGridCoords(
                GridSystem.GetNearestGridCell(president)
            );
            bool extracted =
                alive && EscortSeries.ExtractionCellsFor(teamIndex).Contains(cell);
            standings.Add(
                new EscortStanding(
                    teamIndex,
                    extracted,
                    !alive,
                    !HasLivingTeamUnits(GetEnemyTeamIndex(teamIndex)),
                    EscortSeries.StepsToExtraction(cell, teamIndex)
                )
            );
        }

        EscortLegResult result = EscortSeries.ResolveLeg(
            EscortSeries.LegNumber,
            standings,
            escortRoundsRemaining
        );
        if (!result.Decided)
            return false;

        FinishLeg(result);
        return true;
    }

    private void FinishLeg(EscortLegResult result)
    {
        if (!IsServer || matchEnded || legTransitionStarted)
            return;

        EscortSeries.RecordLeg(result.WinningTeamIndex);
        currentPhase = Phase.Idle;
        Time.timeScale = 1f;

        bool decided = EscortSeries.IsSeriesDecided(
            EscortSeries.GetLegWins(HostTeamIndex),
            EscortSeries.GetLegWins(OpponentTeamIndex),
            EscortSeries.CompletedLegs,
            out int seriesWinner
        );

        if (decided)
        {
            PublishEscortState();
            FinishGame(
                seriesWinner == NoHillController
                    ? MatchResult.Draw(MatchResultReason.EscortStalemate)
                    : MatchResult.ForWinner(seriesWinner, MatchResultReason.EscortSeries)
            );
            return;
        }

        legTransitionStarted = true;
        legRebuildPending = true;
        pendingLegResult = result;
        FinishPlanningClientRpc();
        SetCardsInteractableClientRpc(false);
        HideAbilityTelegraphsClientRpc();
    }

    private IEnumerator RunLegIntermission(EscortLegResult result)
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (!TryGetHumanClientId(teamIndex, out ulong clientId))
                continue;
            if (NetworkManager == null || !NetworkManager.ConnectedClients.ContainsKey(clientId))
                continue;

            MessagePerspective perspective = result.HasWinner
                ? (
                    result.WinningTeamIndex == teamIndex
                        ? MessagePerspective.Friendly
                        : MessagePerspective.Enemy
                )
                : MessagePerspective.Neutral;
            ClientRpcParams seat = NetworkHelper.ToClient(clientId);

            setOverlayUITextClientRpc("Leg complete", perspective, seat);
            ShowEscortLegVerdictClientRpc(
                DescribeLegHeadline(result, teamIndex),
                DescribeSeriesScore(teamIndex),
                LegIntermissionSeconds,
                seat
            );
        }

        yield return new WaitForSecondsRealtime(LegIntermissionSeconds);
    }

    public string DescribeSeriesScore(int viewerTeamIndex)
    {
        return $"{EscortSeries.GetLegWins(viewerTeamIndex)}–"
            + $"{EscortSeries.GetLegWins(GetEnemyTeamIndex(viewerTeamIndex))}";
    }

    public static string DescribeLegHeadline(EscortLegResult result, int viewerTeamIndex)
    {
        if (!result.HasWinner)
            return "Leg level";

        bool won = result.WinningTeamIndex == viewerTeamIndex;
        return result.Reason switch
        {
            EscortLegReason.Extracted => won
                ? "President extracted"
                : "Their president got through",
            EscortLegReason.PresidentDown => won ? "President down" : "Your president is down",
            EscortLegReason.DefendersHeld => won ? "You held the line" : "Time — they held",
            EscortLegReason.DefenceEliminated => won
                ? "Escort unopposed — crew wiped"
                : "Your crew was wiped out",
            _ => won ? "Leg won on ground covered" : "Leg lost on ground covered",
        };
    }

    // A seat that dropped during the intermission forfeits.
    private bool CanOpenNextLeg()
    {
        if (NetworkManager == null)
            return false;
        if (Options.IsBotMatch || GetConnectedHumanClientIds().Count() >= 2)
            return true;

        legTransitionStarted = false;
        ulong remaining = GetConnectedHumanClientIds().FirstOrDefault();
        int remainingTeam = GetTeamIndexForClient(remaining);
        if (remainingTeam >= 0)
        {
            FinishGame(MatchResult.ForWinner(remainingTeam, MatchResultReason.DisconnectForfeit));
        }
        else
        {
            disconnectRecoveryStarted = true;
            StartCoroutine(ReturnHostToJoinGameAfterShutdown());
        }
        return false;
    }

    // Opens the next leg in place: the board is rebuilt behind the briefing's opaque curtain.
    private IEnumerator OpenNextLeg()
    {
        float seconds = SendEscortRoleBriefing();

        yield return new WaitForSecondsRealtime(EscortLegCurtainSeconds);
        if (!IsServer || matchEnded || !IsSpawned)
            yield break;

        ApplyLegRebuild();
        yield return new WaitForSecondsRealtime(Mathf.Max(0f, seconds - EscortLegCurtainSeconds));
    }

    // Mirrors RebuildPracticeBoard, except that the series, rosters and seats survive.
    private void ApplyLegRebuild()
    {
        legTransitionStarted = false;
        battleReport = null;
        openReportRound = null;
        ResetReplayRecording();
        submittedTeamPaths.Clear();
        latestTeamPlanVersions.Clear();
        retractedTeamPathFallbacks.Clear();
        dodgeAlertedTeamsThisRound.Clear();
        ClearRoundRecord();
        forceRevealUntil.Clear();
        forceRevealToTeamUntil.Clear();
        ClearActiveSmokeCells();
        smokeDeployments.Clear();

        // Restore the canonical map before spawning walls, or the destroyed-wall clone stays active.
        ClearWallDestructionState();
        MatchOptions.SetCurrent(MatchOptions.Current);
        DespawnCover();

        // The leg number has already advanced, so this is the incoming leg's deployment.
        spawns = CreateSpawnLayout(UseDevSpawnLayout());
        StartGame();

        escortRoundsRemaining = EscortSeries.RoundsPerLeg;
        PublishEscortState();

        // The HUD survives the rebuild, so the intermission banner is moved on by hand while the curtain is down.
        setOverlayUITextClientRpc(
            EscortSeries.DescribeLeg(EscortSeries.LegNumber),
            MessagePerspective.Neutral
        );

        // The fog loop survives the rebuild but its caches describe the old crews, so it is re-seeded.
        StopServerFog(false);
        if (FogOfWarEnabled)
            StartServerFog();

        SettleCameraForLeg();
    }

    private void SettleCameraForLeg()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                !TryGetHumanClientId(teamIndex, out ulong clientId)
                || NetworkManager == null
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                continue;
            }

            SettleCameraForLegClientRpc(
                teamIndex,
                LegCameraSettleSeconds,
                NetworkHelper.ToClient(clientId)
            );
        }
    }

    [ClientRpc]
    private void SettleCameraForLegClientRpc(
        int teamIndex,
        float seconds,
        ClientRpcParams clientRpcParams = default
    )
    {
        if (teamIndex < 0 || teamIndex >= cameraRotations.Length || teamCameraParent == null)
            return;

        StartCoroutine(EaseCameraIntoLegFraming(teamIndex, seconds));
    }

    private IEnumerator EaseCameraIntoLegFraming(int teamIndex, float seconds)
    {
        framedCameraTeamIndex = -1;
        Quaternion rotation = cameraRotations[teamIndex];
        Vector3 offset = rotation * Vector3.back * LegCameraPullBack + Vector3.up * LegCameraLift;

        ImpactCamera.PrepareForExternalCameraMotion(TeamCamera);
        teamCameraParent.transform.rotation = rotation;

        // Real seconds, read rather than accumulated: a summed delta overshoots under dev fast-forward.
        float startedAt = Time.realtimeSinceStartup;
        for (
            float elapsed = 0f;
            elapsed < seconds && teamCameraParent != null;
            elapsed = Time.realtimeSinceStartup - startedAt
        )
        {
            float eased = Mathf.Clamp01(elapsed / seconds);
            eased = 1f - (1f - eased) * (1f - eased) * (1f - eased);
            Vector3 resting = FramedCameraPosition(teamIndex);
            teamCameraParent.transform.position = Vector3.Lerp(resting + offset, resting, eased);
            yield return null;
        }

        if (teamCameraParent == null)
            yield break;

        RestCameraAtFraming(teamIndex);
        TeamCamera?.GetComponent<BoardCameraController>()?.ResetInputState();
    }

    // Per seat because the roles are opposites; the wait keeps planning from opening under the animation.
    private IEnumerator AnnounceEscortRoles()
    {
        yield return new WaitForSecondsRealtime(SendEscortRoleBriefing());
    }

    // Split from the wait because a leg boundary rebuilds the board while this curtain is down (see OpenNextLeg).
    private float SendEscortRoleBriefing()
    {
        bool coinFlip = EscortSeries.LegNumber <= 1;
        float seconds = coinFlip ? EscortCoinFlipSeconds : EscortRoleCardSeconds;

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (!TryGetHumanClientId(teamIndex, out ulong clientId))
                continue;
            if (NetworkManager == null || !NetworkManager.ConnectedClients.ContainsKey(clientId))
                continue;

            ShowEscortRoleBriefingClientRpc(
                (byte)EscortSeries.RoleFor(EscortSeries.LegNumber, teamIndex),
                EscortSeries.LegNumber,
                coinFlip,
                seconds,
                EscortBoardCoverSeconds,
                NetworkHelper.ToClient(clientId)
            );
        }
        return seconds;
    }

    [ClientRpc]
    private void ShowEscortRoleBriefingClientRpc(
        byte role,
        int legNumber,
        bool coinFlip,
        float seconds,
        float coverSeconds,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.ShowEscortRoleBriefing(
            (EscortRole)role,
            legNumber,
            coinFlip,
            seconds,
            coverSeconds
        );
    }

    // The font capitalises, so the copy is written in prose.
    private void AnnounceEscortFinalCall()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (!TryGetHumanClientId(teamIndex, out ulong clientId))
                continue;
            if (NetworkManager == null || !NetworkManager.ConnectedClients.ContainsKey(clientId))
                continue;

            ShowEscortClockCallClientRpc(
                EscortSeries.IsEscortingTeam(teamIndex)
                    ? $"{escortRoundsRemaining} rounds to extract"
                    : $"Hold {escortRoundsRemaining} rounds",
                NetworkHelper.ToClient(clientId)
            );
        }
    }

    [ClientRpc]
    private void ShowEscortClockCallClientRpc(
        string message,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.ShowEscortClockCall(message);
    }

    [ClientRpc]
    private void ShowEscortLegVerdictClientRpc(
        string headline,
        string score,
        float seconds,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.ShowEscortLegVerdict(headline, score, seconds);
    }

    private void PublishEscortState()
    {
        if (!IsServer)
            return;

        replicatedEscortState.Value = new EscortState(
            EscortSeries.LegNumber,
            EscortSeries.GetLegWins(HostTeamIndex),
            EscortSeries.GetLegWins(OpponentTeamIndex),
            escortRoundsRemaining,
            EscortSeries.FirstEscortTeamIndex
        );
    }

    private void OnEscortStateChanged(EscortState previousValue, EscortState newValue)
    {
        if (!IsServer && newValue.IsRunning)
            SyncEscortSeriesFromState(newValue);
        RefreshEscortPresentation(newValue);
    }

    private static void SyncEscortSeriesFromState(EscortState state)
    {
        EscortSeries.SyncFromServer(
            state.LegNumber,
            state.HostLegWins,
            state.OpponentLegWins,
            state.FirstEscortTeamIndex
        );
    }

    private void RefreshEscortPresentation(EscortState state)
    {
        if (!IsClient)
            return;

        if (!Options.IsEscort || !state.IsRunning)
        {
            ClearEscortOverlays();
            GameHUDController.Instance?.SetEscortState(EscortState.Empty, -1);
            return;
        }

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            HashSet<Vector2Int> cells = EscortExtractionCellsFor(teamIndex);
            if (cells.Count == 0)
            {
                if (escortOverlays.TryGetValue(teamIndex, out ObjectiveOutline stale))
                {
                    stale?.Dispose();
                    escortOverlays.Remove(teamIndex);
                }
                continue;
            }

            if (!escortOverlays.TryGetValue(teamIndex, out ObjectiveOutline outline))
            {
                outline = ObjectiveOutline.Build(
                    transform,
                    $"EscortExtraction{teamIndex}",
                    cells
                );
                escortOverlays[teamIndex] = outline;
            }

            Color color = TeamPalette.ForTeamIndex(teamIndex);
            color.a = 1f;
            outline?.SetColor(color);
        }

        GameHUDController.Instance?.SetEscortState(state, LocalTeamIndex);
    }

    private void ClearEscortOverlays()
    {
        foreach (ObjectiveOutline outline in escortOverlays.Values)
            outline?.Dispose();
        escortOverlays.Clear();
    }

    private void ClearDamageReductions()
    {
        if (!IsServer)
            return;

        foreach (var teamEntry in allTeamUnitObjects)
        {
            foreach (GameObject unit in teamEntry.Value ?? System.Array.Empty<GameObject>())
            {
                if (unit != null)
                    unit.GetComponent<Health>()?.ClearDamageReduction();
            }
        }
    }

    private void RespawnEliminatedUnits()
    {
        List<(
            GameObject unit,
            int teamIndex,
            NetworkObject networkObject,
            Vector3 position,
            Quaternion rotation
        )> respawned = new();
        foreach (var team in allTeamUnitObjects.OrderBy(entry => entry.Key))
        {
            foreach (GameObject unit in team.Value ?? System.Array.Empty<GameObject>())
            {
                Health health = unit != null ? unit.GetComponent<Health>() : null;
                if (health == null || health.IsAlive)
                    continue;

                if (
                    !unitSpawnTransforms.TryGetValue(
                        unit,
                        out (Vector3 position, Quaternion rotation) spawn
                    )
                )
                {
                    Debug.LogError($"[GameLoop] No spawn transform recorded for {unit.name}.");
                    continue;
                }

                if (!health.RespawnAt(spawn.position, spawn.rotation))
                    continue;

                ClearForceReveals(unit);
                lastFogCells.Remove(unit);
                NetworkObject networkObject = unit.GetComponent<NetworkObject>();
                if (networkObject != null && networkObject.IsSpawned)
                {
                    respawned.Add((unit, team.Key, networkObject, spawn.position, spawn.rotation));
                }
                SetUnitCardDisabled(unit, false);
            }
        }

        if (respawned.Count == 0)
            return;

        serverFogDirty = true;
        if (FogOfWarEnabled)
        {
            RefreshFogCellCache();
            RemoveExpiredForceReveals();
            UpdateAllUnitVisibility();
            serverFogDirty = false;
        }

        foreach (var entry in respawned)
        {
            ulong[] observers = GetRespawnObserverClientIds(
                entry.unit,
                entry.teamIndex,
                GridSystem.ConvertToGridCoords(entry.position)
            );
            if (observers.Length == 0)
                continue;

            RespawnUnitClientRpc(
                entry.networkObject,
                entry.position,
                entry.rotation,
                new ClientRpcParams
                {
                    Send = new ClientRpcSendParams { TargetClientIds = observers },
                }
            );
        }

        Debug.Log(
            $"[GameLoop] Respawned {respawned.Count} unit(s) without resetting ability cooldowns."
        );
    }

    private ulong[] GetRespawnObserverClientIds(
        GameObject unit,
        int unitTeamIndex,
        Vector2Int spawnCell
    )
    {
        if (NetworkManager == null)
            return System.Array.Empty<ulong>();

        List<ulong> observers = new();
        foreach (ulong clientId in GetConnectedHumanClientIds())
        {
            int viewerTeamIndex = GetTeamIndexForClient(clientId);
            bool shouldSee =
                !FogOfWarEnabled
                || viewerTeamIndex == unitTeamIndex
                || (
                    viewerTeamIndex >= 0
                    && (
                        ComputeVisibleCellsForTeam(viewerTeamIndex).Contains(spawnCell)
                        || IsForceRevealed(unit, clientId)
                    )
                );
            if (shouldSee)
                observers.Add(clientId);
        }
        return observers.ToArray();
    }

    [ClientRpc]
    private void RespawnUnitClientRpc(
        NetworkObjectReference unitReference,
        Vector3 position,
        Quaternion rotation,
        ClientRpcParams clientRpcParams = default
    )
    {
        if (!unitReference.TryGet(out NetworkObject networkObject))
            return;

        networkObject.gameObject.SetActive(true);
        networkObject.transform.SetPositionAndRotation(position, rotation);
        networkObject.GetComponent<Ability>()?.ResetForRespawn();
    }

    private IEnumerable<Vector2Int> GetLivingUnitCells(int teamIndex)
    {
        return GetTeamUnits(teamIndex)
            .Where(IsLivingUnit)
            .Select(unit => GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit)));
    }

    private void RefreshKingOfTheHillPresentation(HillControlState state)
    {
        if (!IsClient)
            return;

        if (!Options.IsKingOfTheHill)
        {
            ClearKingOfTheHillOverlay();
            return;
        }

        UpdateKingOfTheHillOverlay(state);
        GameHUDController.Instance?.SetHillControl(state);
    }

    private void UpdateKingOfTheHillOverlay(HillControlState state, bool snap = false)
    {
        bool created = hillOverlay == null;
        hillOverlay ??= HillControlDisplay.Build(transform, KingOfTheHillCells);
        if (hillOverlay == null)
            return;

        bool controlled =
            state.Status == HillControlStatus.Controlled && state.ControllingTeamIndex >= 0;
        hillOverlay.Show(
            state,
            controlled ? GetTeamColorForViewer(state.ControllingTeamIndex) : HillUncontestedColour,
            HillUncontestedColour
        );
        if (snap || created || !isActiveAndEnabled)
        {
            hillOverlay.Snap();
            return;
        }
        hillFillCoroutine ??= StartCoroutine(AnimateHillFill());
    }

    private IEnumerator AnimateHillFill()
    {
        while (hillOverlay != null && hillOverlay.Tick(Time.deltaTime))
            yield return null;
        hillFillCoroutine = null;
    }

#if UNITY_EDITOR
    public void DevPreviewHill(HillControlState state, bool snap)
    {
        UpdateKingOfTheHillOverlay(state, snap);
    }
#endif

    private sealed class ObjectiveOutline
    {
        // World units on the deck plane.
        private const float BoundaryWidth = 0.12f;
        private const float BoundaryHeight = 0.05f;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly GameObject root;
        private readonly Material material;
        private readonly List<Renderer> strips = new();
        private readonly MaterialPropertyBlock properties = new();

        public int StripCount => strips.Count;

        private ObjectiveOutline(GameObject root, Material material)
        {
            this.root = root;
            this.material = material;
        }

        public static ObjectiveOutline Build(
            Transform parent,
            string name,
            IEnumerable<Vector2Int> cells
        )
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null)
            {
                Debug.LogError(
                    "[GameLoop] URP Unlit shader is required for an objective boundary."
                );
                return null;
            }
            if (!TryGetPadBounds(cells, out Vector3 min, out Vector3 max))
                return null;

            GameObject root = new(name);
            root.transform.SetParent(parent, true);
            ObjectiveOutline outline = new(
                root,
                new Material(unlit) { name = $"{name}Boundary (Runtime)" }
            );

            float y = BoundaryHeight;
            float w = BoundaryWidth;
            float spanX = max.x - min.x;
            float spanZ = max.z - min.z;
            float midX = (min.x + max.x) * 0.5f;
            float midZ = (min.z + max.z) * 0.5f;

            // End strips stop short of the corners so no two strips overlap and double their alpha.
            outline.AddStrip("South", new Vector3(midX, y, min.z), new Vector2(spanX, w));
            outline.AddStrip("North", new Vector3(midX, y, max.z), new Vector2(spanX, w));
            outline.AddStrip("West", new Vector3(min.x, y, midZ), new Vector2(w, spanZ - w * 2f));
            outline.AddStrip("East", new Vector3(max.x, y, midZ), new Vector2(w, spanZ - w * 2f));
            return outline;
        }

        public void SetColor(Color color)
        {
            if (strips.Count == 0)
                return;

            properties.Clear();
            properties.SetColor(BaseColorId, color);
            foreach (Renderer stripRenderer in strips)
            {
                if (stripRenderer != null)
                    stripRenderer.SetPropertyBlock(properties);
            }
        }

        public void Dispose()
        {
            strips.Clear();
            if (root != null)
                Object.Destroy(root);
            if (material != null)
                Object.Destroy(material);
        }

        public static bool TryGetPadBounds(
            IEnumerable<Vector2Int> cells,
            out Vector3 min,
            out Vector3 max
        )
        {
            bool first = true;
            min = max = Vector3.zero;
            foreach (Vector2Int cell in cells ?? Enumerable.Empty<Vector2Int>())
            {
                Vector3 centre = gridCoordToWorld(cell);
                if (first)
                {
                    min = max = centre;
                    first = false;
                    continue;
                }
                min = Vector3.Min(min, centre);
                max = Vector3.Max(max, centre);
            }

            if (first)
                return false;

            float half = cellSize * 0.5f;
            min -= new Vector3(half, 0f, half);
            max += new Vector3(half, 0f, half);
            return true;
        }

        private void AddStrip(string edge, Vector3 centre, Vector2 size)
        {
            GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Quad);
            strip.name = $"Boundary_{edge}";
            strip.transform.SetParent(root.transform, true);
            strip.transform.position = centre;
            strip.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            strip.transform.localScale = new Vector3(size.x, size.y, 1f);
            Object.Destroy(strip.GetComponent<Collider>());

            Renderer stripRenderer = strip.GetComponent<Renderer>();
            stripRenderer.sharedMaterial = material;
            stripRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            stripRenderer.receiveShadows = false;
            strips.Add(stripRenderer);
        }
    }

    private sealed class HillControlDisplay
    {
        private const float FillHeight = 0.03f;
        private const float FillAlpha = 0.45f;
        private const float SecondsPerRound = 0.5f;
        private const float ColorSeconds = 0.35f;

        private readonly GameObject root;
        private readonly ObjectiveOutline border;
        private readonly Material fillMaterial;
        private readonly Renderer[] bands = new Renderer[4];
        private readonly Vector3 min;
        private readonly Vector3 max;
        private float shownFill;
        private float targetFill;
        private Color shownColor;
        private Color fromColor;
        private Color targetColor;
        private float colorProgress = 1f;

        public int StripCount => border?.StripCount ?? 0;

        private HillControlDisplay(
            GameObject root,
            ObjectiveOutline border,
            Material fillMaterial,
            Vector3 min,
            Vector3 max
        )
        {
            this.root = root;
            this.border = border;
            this.fillMaterial = fillMaterial;
            this.min = min;
            this.max = max;
        }

        public static HillControlDisplay Build(Transform parent, IEnumerable<Vector2Int> cells)
        {
            Shader sprite = Shader.Find("Sprites/Default");
            if (sprite == null)
            {
                Debug.LogError("[GameLoop] Sprites/Default shader is required for the hill fill.");
                return null;
            }
            if (!ObjectiveOutline.TryGetPadBounds(cells, out Vector3 min, out Vector3 max))
                return null;

            GameObject root = new("KingOfTheHillOverlay");
            root.transform.SetParent(parent, true);
            ObjectiveOutline border = ObjectiveOutline.Build(root.transform, "KingOfTheHillBoundary", cells);
            HillControlDisplay display = new(
                root,
                border,
                new Material(sprite) { name = "HillFill (Runtime)" },
                min,
                max
            );
            for (int index = 0; index < display.bands.Length; index++)
                display.bands[index] = display.CreateBand(index);
            return display;
        }

        public void Show(HillControlState state, Color holder, Color neutral)
        {
            holder.a = neutral.a = 1f;
            bool controlled = state.Status == HillControlStatus.Controlled;
            bool contested = state.Status == HillControlStatus.Contested;
            border?.SetColor(controlled ? holder : neutral);
            targetFill = controlled
                ? Mathf.Clamp01(state.Streak / (float)HillControlRoundsToWin)
                : contested ? 1f : 0f;
            Color color = controlled ? holder : contested ? neutral : targetColor;
            if (color != targetColor)
            {
                fromColor = shownFill > 0f ? shownColor : color;
                targetColor = color;
                colorProgress = 0f;
            }
        }

        public void Snap()
        {
            shownFill = targetFill;
            shownColor = targetColor;
            colorProgress = 1f;
            Apply();
        }

        // Returns true while the fill or its color is still changing.
        public bool Tick(float deltaTime)
        {
            colorProgress = Mathf.MoveTowards(colorProgress, 1f, deltaTime / ColorSeconds);
            shownColor = Color.Lerp(fromColor, targetColor, colorProgress);
            float rate = deltaTime / (SecondsPerRound * HillControlRoundsToWin);
            shownFill = Mathf.MoveTowards(shownFill, targetFill, rate);
            Apply();
            return shownFill != targetFill || colorProgress < 1f;
        }

        public void Dispose()
        {
            border?.Dispose();
            if (root != null)
                Object.Destroy(root);
            if (fillMaterial != null)
                Object.Destroy(fillMaterial);
        }

        private void Apply()
        {
            fillMaterial.color = new Color(shownColor.r, shownColor.g, shownColor.b, FillAlpha);
            Vector3 centre = (min + max) * 0.5f;
            Vector3 innerMin = Vector3.Lerp(min, centre, shownFill);
            Vector3 innerMax = Vector3.Lerp(max, centre, shownFill);
            PlaceBand(bands[0], min.x, max.x, innerMax.z, max.z);
            PlaceBand(bands[1], min.x, max.x, min.z, innerMin.z);
            PlaceBand(bands[2], min.x, innerMin.x, innerMin.z, innerMax.z);
            PlaceBand(bands[3], innerMax.x, max.x, innerMin.z, innerMax.z);
        }

        private static void PlaceBand(Renderer band, float fromX, float toX, float fromZ, float toZ)
        {
            if (band == null)
                return;
            float width = toX - fromX;
            float depth = toZ - fromZ;
            band.enabled = width > 0.001f && depth > 0.001f;
            if (!band.enabled)
                return;
            band.transform.position = new Vector3((fromX + toX) * 0.5f, FillHeight, (fromZ + toZ) * 0.5f);
            band.transform.localScale = new Vector3(width, depth, 1f);
        }

        private Renderer CreateBand(int index)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = $"HillFill_{index}";
            quad.transform.SetParent(root.transform, true);
            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            Object.Destroy(quad.GetComponent<Collider>());
            Renderer band = quad.GetComponent<Renderer>();
            band.sharedMaterial = fillMaterial;
            band.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            band.receiveShadows = false;
            band.enabled = false;
            return band;
        }
    }

#if UNITY_EDITOR
    public void DevRequestHillPresentationReports()
    {
        if (!IsServer)
        {
            Debug.LogWarning(
                "[GameLoop] Hill presentation reports can only be requested by the server."
            );
            return;
        }

        devHillPresentationReports.Clear();
        DevReportHillPresentationClientRpc();
    }

    [ClientRpc]
    private void DevReportHillPresentationClientRpc()
    {
        HillControlState state = replicatedHillControl.Value;
        int localTeamIndex = LocalTeamIndex;
        string localUnits = string.Join(
            ",",
            FindObjectsByType<Unit>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(unit => unit.TeamIndex == localTeamIndex)
                .OrderBy(unit => unit.name)
                .Select(unit =>
                {
                    Health health = unit.GetComponent<Health>();
                    Collider unitCollider = unit.GetComponent<Collider>();
                    Vector2Int cell = GridSystem.ConvertToGridCoords(unit.transform.position);
                    return $"{unit.name}@{cell} active={unit.gameObject.activeSelf} "
                        + $"alive={health != null && health.IsAlive} "
                        + $"cooldown={unit.AbilityCooldownRoundsRemaining} "
                        + $"collider={unitCollider == null || unitCollider.enabled}";
                })
        );
        DevSubmitHillPresentationReportServerRpc(
            Options.gameMode,
            hillOverlay?.StripCount ?? 0,
            (byte)state.Status,
            state.ControllingTeamIndex,
            state.Streak,
            GameHUDController.Instance?.HillStatusText ?? string.Empty,
            localUnits
        );
    }

    [ServerRpc(RequireOwnership = false)]
    private void DevSubmitHillPresentationReportServerRpc(
        GameMode gameMode,
        int markerCount,
        byte status,
        int controllingTeamIndex,
        int streak,
        string hudText,
        string localUnits,
        ServerRpcParams rpcParams = default
    )
    {
        ulong clientId = rpcParams.Receive.SenderClientId;
        string report =
            $"mode={gameMode} markers={markerCount} status={(HillControlStatus)status} "
            + $"controller={controllingTeamIndex} streak={streak} hud=\"{hudText}\" "
            + $"localUnits=[{localUnits}]";
        devHillPresentationReports[clientId] = report;
        Debug.Log($"[GameLoop] Hill presentation report: client={clientId} {report}");
    }
#endif

    private void ClearKingOfTheHillOverlay()
    {
        if (hillFillCoroutine != null)
            StopCoroutine(hillFillCoroutine);
        hillFillCoroutine = null;
        hillOverlay?.Dispose();
        hillOverlay = null;
    }

    // === FOG OF WAR (server: authoritative per-client visibility) ===

    // Server-authored; clients react through the NetworkVariable on this always-visible object.
    public void SetFogOfWarEnabled(bool enabled)
    {
        if (!IsServer)
        {
            Debug.LogWarning("[GameLoop] Only the server can toggle fog of war.");
            return;
        }
        if (FogOfWarEnabled == enabled)
            return;

        fogOfWarEnabled.Value = enabled;
        Debug.Log($"[GameLoop] Fog of war {(enabled ? "enabled" : "disabled")}.");
    }

    private void OnFogOfWarEnabledChanged(bool previousValue, bool newValue)
    {
        if (IsServer)
        {
            if (newValue)
                StartServerFog();
            else
                StopServerFog(true);
        }

        if (IsClient)
        {
            if (newValue)
            {
                StartClientFog();
                // The fog loop recomputes vision anyway, so the smoke's own would be duplicate work.
                StopClientSmokeVision();
            }
            else
            {
                StopClientFog();
                StartClientSmokeVision();
            }
        }
    }

    // Replaces per-unit NetworkTransform, and runs regardless of the fog setting.
    private void StartServerUnitPositionSync()
    {
        if (!IsServer || unitPositionSyncCoroutine != null)
            return;

        unitPositionSyncCoroutine = StartCoroutine(ServerUnitPositionLoop());
    }

    private void StopServerUnitPositionSync()
    {
        if (unitPositionSyncCoroutine == null)
            return;

        StopCoroutine(unitPositionSyncCoroutine);
        unitPositionSyncCoroutine = null;
    }

    private IEnumerator ServerUnitPositionLoop()
    {
        List<ulong> ids = new();
        List<Vector3> positions = new();
        List<float> yaws = new();

        while (IsServer && IsSpawned)
        {
            yield return new WaitForSeconds(UnitPositionSyncIntervalSeconds);

            if (NetworkManager == null || !NetworkManager.IsListening)
                continue;

            foreach (ulong clientId in NetworkManager.ConnectedClientsIds)
            {
                // The host reads transforms directly; each remote client gets only what its own team may see.
                if (clientId == NetworkManager.ServerClientId)
                    continue;

                int viewerTeamIndex = GetTeamIndexForClient(clientId);
                if (viewerTeamIndex < 0)
                    continue;

                ids.Clear();
                positions.Clear();
                yaws.Clear();

                foreach (var team in allTeamUnitObjects)
                {
                    if (team.Value == null)
                        continue;

                    foreach (GameObject unit in team.Value)
                    {
                        if (unit == null || !unit.activeInHierarchy)
                            continue;

                        bool ownTeam = team.Key == viewerTeamIndex;
                        if (
                            !ownTeam
                            && FogOfWarEnabled
                            && !IsCastVisible(unit)
                            && !CanTeamObserveUnit(viewerTeamIndex, unit)
                        )
                        {
                            continue;
                        }

                        NetworkObject netObj = unit.GetComponent<NetworkObject>();
                        if (netObj == null || !netObj.IsSpawned)
                            continue;

                        ids.Add(netObj.NetworkObjectId);
                        positions.Add(unit.transform.position);
                        yaws.Add(unit.transform.eulerAngles.y);
                    }
                }

                if (ids.Count > 0)
                {
                    SyncUnitPositionsClientRpc(
                        ids.ToArray(),
                        positions.ToArray(),
                        yaws.ToArray(),
                        NetworkHelper.ToClient(clientId)
                    );
                }
            }
        }
    }

    [ClientRpc]
    private void SyncUnitPositionsClientRpc(
        ulong[] unitIds,
        Vector3[] positions,
        float[] yaws,
        ClientRpcParams clientRpcParams = default
    )
    {
        if (IsServer || NetworkManager == null || NetworkManager.SpawnManager == null)
            return;

        for (int i = 0; i < unitIds.Length; i++)
        {
            if (
                !NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
                    unitIds[i],
                    out NetworkObject netObj
                )
                || netObj == null
            )
            {
                continue;
            }

            UnitTransformInterpolator
                .For(netObj.gameObject)
                .SetTarget(positions[i], yaws[i], UnitPositionSyncIntervalSeconds);
        }
    }

    private void StartServerFog()
    {
        if (!IsServer || !FogOfWarEnabled || serverFogCoroutine != null)
            return;

        serverFogDirty = true;
        RefreshFogCellCache();
        RemoveExpiredForceReveals();
        UpdateAllUnitVisibility();
        serverFogDirty = false;
        serverFogCoroutine = StartCoroutine(ServerFogLoop());
    }

    private IEnumerator ServerFogLoop()
    {
        while (IsServer && IsSpawned)
        {
            yield return new WaitForSeconds(FogUpdateIntervalSeconds);

            bool cellsChanged = RefreshFogCellCache();
            bool revealsExpired = RemoveExpiredForceReveals();
            if (!cellsChanged && !revealsExpired && !serverFogDirty)
                continue;

            UpdateAllUnitVisibility();
            serverFogDirty = false;
        }
    }

    private void StopServerFog(bool restoreVisibility)
    {
        if (serverFogCoroutine != null)
        {
            StopCoroutine(serverFogCoroutine);
            serverFogCoroutine = null;
        }

        if (restoreVisibility && IsServer)
            ShowAllLivingUnits();

        lastFogCells.Clear();
        serverFogDirty = true;
    }

    private bool RefreshFogCellCache()
    {
        bool changed = false;
        HashSet<GameObject> livingUnits = new();

        foreach (GameObject[] teamUnits in allTeamUnitObjects.Values)
        {
            if (teamUnits == null)
                continue;

            foreach (GameObject unit in teamUnits)
            {
                if (!IsLivingUnit(unit))
                    continue;

                livingUnits.Add(unit);
                Vector2Int cell = GridSystem.ConvertToGridCoords(unit.transform.position);
                if (!lastFogCells.TryGetValue(unit, out Vector2Int previous) || previous != cell)
                {
                    lastFogCells[unit] = cell;
                    changed = true;
                }
            }
        }

        foreach (
            GameObject stale in lastFogCells
                .Keys.Where(unit => !livingUnits.Contains(unit))
                .ToList()
        )
        {
            lastFogCells.Remove(stale);
            changed = true;
        }

        return changed;
    }

    private bool RemoveExpiredForceReveals()
    {
        if (NetworkManager.Singleton == null)
            return false;

        double now = NetworkManager.Singleton.ServerTime.Time;
        List<(GameObject unit, ulong clientId)> expired = forceRevealUntil
            .Where(entry => entry.Key.unit == null || entry.Value <= now)
            .Select(entry => entry.Key)
            .ToList();

        foreach (var key in expired)
            forceRevealUntil.Remove(key);

        List<(GameObject unit, int teamIndex)> expiredTeams = forceRevealToTeamUntil
            .Where(entry => entry.Key.unit == null || entry.Value <= now)
            .Select(entry => entry.Key)
            .ToList();

        foreach (var key in expiredTeams)
            forceRevealToTeamUntil.Remove(key);

        return expired.Count > 0 || expiredTeams.Count > 0;
    }

    private void ClearForceReveals(GameObject unit)
    {
        foreach (var key in forceRevealUntil.Keys.Where(key => key.unit == unit).ToList())
            forceRevealUntil.Remove(key);

        foreach (var key in forceRevealToTeamUntil.Keys.Where(key => key.unit == unit).ToList())
            forceRevealToTeamUntil.Remove(key);
    }

    private void UpdateAllUnitVisibility()
    {
        HideUnitsFromUnassignedClients();
        for (int viewerTeamIndex = 0; viewerTeamIndex < TeamCount; viewerTeamIndex++)
        {
            if (TryGetHumanClientId(viewerTeamIndex, out ulong viewerClientId))
                UpdateUnitVisibilityForClient(viewerClientId);
        }
    }

    private bool IsAuthorizedGameplayObserver(ulong clientId)
    {
        return NetworkManager != null
            && IsAuthorizedGameplayObserver(
                clientId,
                NetworkManager.ServerClientId,
                GetHumanClientIds()
            );
    }

    public static bool IsAuthorizedGameplayObserver(
        ulong clientId,
        ulong serverClientId,
        IEnumerable<ulong> assignedHumanClients
    )
    {
        return clientId == serverClientId
            || (
                assignedHumanClients != null
                && assignedHumanClients.Any(id => !IsBotParticipant(id) && id == clientId)
            );
    }

    private void HideUnitsFromUnassignedClients()
    {
        if (NetworkManager == null)
            return;

        foreach (
            ulong clientId in NetworkManager.ConnectedClientsIds.Where(clientId =>
                clientId != NetworkManager.ServerClientId && GetTeamIndexForClient(clientId) < 0
            )
        )
        {
            foreach (
                GameObject unit in allTeamUnitObjects.Values.SelectMany(units =>
                    units ?? System.Array.Empty<GameObject>()
                )
            )
            {
                NetworkObject networkObject = unit?.GetComponent<NetworkObject>();
                if (
                    networkObject != null
                    && networkObject.IsSpawned
                    && networkObject.IsNetworkVisibleTo(clientId)
                )
                {
                    networkObject.NetworkHide(clientId);
                }
            }
        }
    }

    private void UpdateUnitVisibilityForClient(ulong viewerClientId)
    {
        int viewerTeamIndex = GetTeamIndexForClient(viewerClientId);
        if (
            viewerTeamIndex < 0
            || IsBotParticipant(viewerClientId)
            || NetworkManager.Singleton == null
            || !NetworkManager.Singleton.ConnectedClients.ContainsKey(viewerClientId)
        )
        {
            return;
        }

        HashSet<Vector2Int> visibleCells = ComputeVisibleCellsForTeam(viewerTeamIndex);

        foreach (var targetTeam in allTeamUnitObjects)
        {
            if (targetTeam.Key == viewerTeamIndex || targetTeam.Value == null)
                continue;

            foreach (GameObject unit in targetTeam.Value)
            {
                if (unit == null)
                    continue;

                bool shouldSee =
                    IsLivingUnit(unit)
                    && (
                        visibleCells.Contains(
                            GridSystem.ConvertToGridCoords(unit.transform.position)
                        ) || IsCastVisible(unit) || IsForceRevealed(unit, viewerClientId)
                    );

                if (viewerClientId == NetworkManager.ServerClientId)
                {
                    // NGO can't NetworkHide from the server, so the host suppresses presentation only. forceRenderingOff
                    // preserves each renderer's own state (Shield child, lasers, intentionally disabled variant meshes).
                    SetUnitVisualsLocal(unit, shouldSee);
                    continue;
                }

                NetworkObject netObj = unit.GetComponent<NetworkObject>();
                if (netObj == null || !netObj.IsSpawned)
                    continue;

                bool currentlyVisible = netObj.IsNetworkVisibleTo(viewerClientId);
                if (shouldSee && !currentlyVisible)
                    netObj.NetworkShow(viewerClientId);
                else if (!shouldSee && currentlyVisible)
                    netObj.NetworkHide(viewerClientId);
            }
        }
    }

    public HashSet<Vector2Int> ComputeVisibleCellsForTeam(int teamIndex)
    {
        List<(Vector2Int cell, int range)> viewers = new();
        if (!allTeamUnitObjects.TryGetValue(teamIndex, out GameObject[] units) || units == null)
            return new HashSet<Vector2Int>();

        foreach (GameObject unit in units)
        {
            if (!IsLivingUnit(unit))
                continue;

            Movement movement = unit.GetComponent<Movement>();
            if (movement?.unitData == null)
                continue;

            viewers.Add(
                (
                    GridSystem.ConvertToGridCoords(unit.transform.position),
                    movement.unitData.visionRange
                )
            );
        }

        return GridSystem.ComputeVisibleCells(viewers, activeSmokeCells);
    }

    // The observation boundary for BotPlayer: hidden enemy coordinates are filtered here before bot decisions.
    // ignoreFog grants the bot full board knowledge and never affects what a human client is shown.
    public HashSet<Vector2Int> GetObservableCellsForTeam(int teamIndex, bool ignoreFog = false)
    {
        if (FogOfWarEnabled && !ignoreFog)
            return ComputeVisibleCellsForTeam(teamIndex);

        HashSet<Vector2Int> allCells = new();
        for (int row = 0; row < GridSystem.RowCount; row++)
        {
            for (int column = 0; column < GridSystem.ColumnCount; column++)
                allCells.Add(new Vector2Int(column, row));
        }
        return allCells;
    }

    public bool CanTeamObserveUnit(int observerTeamIndex, GameObject target)
    {
        if (target == null)
            return false;

        Vector2Int targetCell = GridSystem.ConvertToGridCoords(target.transform.position);
        HashSet<Vector2Int> visibleCells =
            FogOfWarEnabled ? ComputeVisibleCellsForTeam(observerTeamIndex) : null;
        return IsTargetObservable(
            FogOfWarEnabled,
            visibleCells,
            targetCell,
            IsForceRevealedToTeam(target, observerTeamIndex)
        );
    }

    public static bool IsTargetObservable(
        bool fogEnabled,
        ISet<Vector2Int> visibleCells,
        Vector2Int targetCell,
        bool forceRevealed
    )
    {
        return !fogEnabled
            || forceRevealed
            || (visibleCells != null && visibleCells.Contains(targetCell));
    }

    public List<BotEnemySighting> GetVisibleEnemySightingsForTeam(
        int observerTeamIndex,
        ISet<Vector2Int> observableCells,
        bool ignoreFog = false
    )
    {
        List<BotEnemySighting> authoritativeSightings = new();
        int enemyTeamIndex = GetEnemyTeamIndex(observerTeamIndex);
        foreach (GameObject enemy in GetTeamUnits(enemyTeamIndex))
        {
            if (!IsLivingUnit(enemy))
                continue;

            Vector2Int cell = GridSystem.ConvertToGridCoords(enemy.transform.position);
            NetworkObject networkObject = enemy.GetComponent<NetworkObject>();
            ulong enemyId =
                networkObject != null && networkObject.IsSpawned
                    ? networkObject.NetworkObjectId
                    : enemy.GetEntityId().GetRawData();
            authoritativeSightings.Add(new BotEnemySighting(enemyId, cell));
        }

        return FilterObservableEnemySightings(
            authoritativeSightings,
            observableCells,
            FogOfWarEnabled && !ignoreFog
        );
    }

    public static List<BotEnemySighting> FilterObservableEnemySightings(
        IEnumerable<BotEnemySighting> authoritativeSightings,
        ISet<Vector2Int> observableCells,
        bool fogOfWarEnabled
    )
    {
        return (authoritativeSightings ?? Enumerable.Empty<BotEnemySighting>())
            .Where(sighting =>
                !fogOfWarEnabled
                || (observableCells != null && observableCells.Contains(sighting.Cell))
            )
            .OrderBy(sighting => sighting.EnemyId)
            .ToList();
    }

    private static bool IsLivingUnit(GameObject unit)
    {
        if (unit == null)
            return false;

        Health health = unit.GetComponent<Health>();
        return health != null ? health.IsAlive : unit.activeSelf;
    }

    private bool IsForceRevealed(GameObject unit, ulong clientId)
    {
        return NetworkManager.Singleton != null
            && forceRevealUntil.TryGetValue((unit, clientId), out double until)
            && NetworkManager.Singleton.ServerTime.Time < until;
    }

    private bool IsForceRevealedToTeam(GameObject unit, int teamIndex)
    {
        return NetworkManager.Singleton != null
            && forceRevealToTeamUntil.TryGetValue((unit, teamIndex), out double until)
            && NetworkManager.Singleton.ServerTime.Time < until;
    }

    public void ForceReveal(GameObject unit, ulong toClientId, float seconds)
    {
        int observerTeamIndex = GetTeamIndexForClient(toClientId);
        if (
            !IsServer
            || unit == null
            || seconds <= 0f
            || NetworkManager.Singleton == null
            || IsBotParticipant(toClientId)
            || observerTeamIndex < 0
            || !NetworkManager.Singleton.ConnectedClients.ContainsKey(toClientId)
        )
            return;

        double until = NetworkManager.Singleton.ServerTime.Time + seconds;
        var key = (unit, toClientId);
        if (!forceRevealUntil.TryGetValue(key, out double existing) || until > existing)
            forceRevealUntil[key] = until;
        var teamKey = (unit, observerTeamIndex);
        if (
            !forceRevealToTeamUntil.TryGetValue(teamKey, out double existingTeam)
            || until > existingTeam
        )
        {
            forceRevealToTeamUntil[teamKey] = until;
        }

        serverFogDirty = true;

        // Keep the deadline while fog is off so re-enabling it mid-lock restores the reveal state.
        if (!FogOfWarEnabled)
            return;

        // Show immediately so RPCs queued after this call are not sent to a hidden object.
        UpdateUnitVisibilityForClient(toClientId);
    }

    public void ForceRevealToTeam(GameObject unit, int observerTeamIndex, float seconds)
    {
        if (
            !IsServer
            || unit == null
            || observerTeamIndex < 0
            || observerTeamIndex >= TeamCount
            || seconds <= 0f
            || NetworkManager.Singleton == null
        )
        {
            return;
        }

        double until = NetworkManager.Singleton.ServerTime.Time + seconds;
        var key = (unit, observerTeamIndex);
        if (!forceRevealToTeamUntil.TryGetValue(key, out double existing) || until > existing)
            forceRevealToTeamUntil[key] = until;

        serverFogDirty = true;
        if (TryGetHumanClientId(observerTeamIndex, out ulong clientId))
            ForceReveal(unit, clientId, seconds);
    }

    public void ForceRevealToEnemyTeams(GameObject unit, float seconds)
    {
        if (!IsServer || unit == null)
            return;

        Unit identity = unit.GetComponent<Unit>();
        if (identity == null)
            return;

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (teamIndex != identity.TeamIndex)
                ForceRevealToTeam(unit, teamIndex, seconds);
        }
    }

    private void SetUnitVisualsLocal(GameObject unit, bool visible)
    {
        if (unit == null)
            return;

        // forceRenderingOff preserves intentionally disabled renderers and later Shield/laser state; Renderer.enabled would not.
        foreach (Renderer unitRenderer in unit.GetComponentsInChildren<Renderer>(true))
            unitRenderer.forceRenderingOff = !visible;

        Canvas unitCanvas = unit.transform.Find("UnitCanvas")?.GetComponent<Canvas>();
        if (unitCanvas != null)
            unitCanvas.enabled = visible;
    }

    private void ShowAllLivingUnits()
    {
        for (int viewerTeamIndex = 0; viewerTeamIndex < TeamCount; viewerTeamIndex++)
        {
            if (
                !TryGetHumanClientId(viewerTeamIndex, out ulong viewerClientId)
                || NetworkManager.Singleton == null
                || !NetworkManager.Singleton.ConnectedClients.ContainsKey(viewerClientId)
            )
            {
                continue;
            }

            foreach (var targetTeam in allTeamUnitObjects)
            {
                if (targetTeam.Key == viewerTeamIndex || targetTeam.Value == null)
                    continue;

                foreach (GameObject unit in targetTeam.Value)
                {
                    if (!IsLivingUnit(unit))
                        continue;

                    if (viewerClientId == NetworkManager.ServerClientId)
                    {
                        SetUnitVisualsLocal(unit, true);
                        continue;
                    }

                    NetworkObject netObj = unit.GetComponent<NetworkObject>();
                    if (
                        netObj != null
                        && netObj.IsSpawned
                        && !netObj.IsNetworkVisibleTo(viewerClientId)
                    )
                    {
                        netObj.NetworkShow(viewerClientId);
                    }
                }
            }
        }
    }

    // === FOG OF WAR (client: local pooled dark overlay, zero server traffic) ===

    private void StartClientFog()
    {
        if (!IsClient || !FogOfWarEnabled || clientFogCoroutine != null)
            return;
        if (fogOverlayCellPrefab == null)
        {
            Debug.LogError("[GameLoop] Fog overlay cell prefab is not assigned.");
            return;
        }

        fogOverlayProperties ??= new MaterialPropertyBlock();
        fogOverlayRoot = new GameObject("FogOverlay");
        fogOverlayTiles.Clear();

        for (int row = 0; row < GridSystem.RowCount; row++)
        {
            for (int column = 0; column < GridSystem.ColumnCount; column++)
            {
                Vector2Int cell = new(column, row);
                GameObject tile = Instantiate(
                    fogOverlayCellPrefab,
                    gridCoordToWorld(cell) + Vector3.up * 0.05f,
                    fogOverlayCellPrefab.transform.rotation,
                    fogOverlayRoot.transform
                );
                tile.name = $"FogCell_{column}_{row}";
                tile.SetActive(true);
                fogOverlayTiles[cell] = tile.GetComponent<Renderer>();
            }
        }

        clientFogCoroutine = StartCoroutine(ClientFogLoop());
    }

    private IEnumerator ClientFogLoop()
    {
        while (IsClient && IsSpawned)
        {
            if (!ReplayViewer.IsViewing)
                UpdateClientFogOverlay();
            yield return new WaitForSeconds(FogUpdateIntervalSeconds);
        }
    }

    // The live fog loop stands down while a replay owns the tiles.
    public void ShowReplayFog(HashSet<Vector2Int> visibleCells) => DrawFogOverlay(visibleCells);

    public void RestoreLiveBoard()
    {
        SetLiveBoardOverlaysVisible(true);
        UpdateClientFogOverlay();
        if (Options.IsKingOfTheHill)
            RefreshKingOfTheHillPresentation(replicatedHillControl.Value);
    }

    public void ShowReplayHill(HillControlState state)
    {
        if (!IsClient || !Options.IsKingOfTheHill)
            return;
        UpdateKingOfTheHillOverlay(state);
    }

    // Separate from the fog overlay: smoke denies acquisition with fog off too, so it needs the same answer.
    private bool TryComputeLocalVisibleCells(out HashSet<Vector2Int> visibleCells)
    {
        visibleCells = null;
        if (NetworkManager.Singleton?.SpawnManager == null)
            return false;

        int localTeamIndex = LocalTeamIndex;
        if (localTeamIndex < 0)
            return false;
        List<(Vector2Int cell, int range)> viewers = new();

        foreach (NetworkObject netObj in NetworkManager.Singleton.SpawnManager.SpawnedObjectsList)
        {
            if (netObj == null || netObj.GetComponent<Unit>()?.TeamIndex != localTeamIndex)
            {
                continue;
            }

            GameObject unit = netObj.gameObject;
            Health health = unit.GetComponent<Health>();
            Movement movement = unit.GetComponent<Movement>();
            if (
                !unit.activeInHierarchy
                || (health != null && !health.IsAlive)
                || movement?.unitData == null
            )
            {
                continue;
            }

            viewers.Add(
                (
                    GridSystem.ConvertToGridCoords(unit.transform.position),
                    movement.unitData.visionRange
                )
            );
        }

        visibleCells = GridSystem.ComputeVisibleCells(viewers, clientSmokeCells);
        return true;
    }

    private void UpdateClientFogOverlay()
    {
        if (!TryComputeLocalVisibleCells(out HashSet<Vector2Int> visibleCells))
            return;

        // Fed from the same set so the smoke and the fog tiles cannot drift apart.
        RefreshSmokeSeenCells(visibleCells);
        DrawFogOverlay(visibleCells);
    }

    private void DrawFogOverlay(HashSet<Vector2Int> visibleCells)
    {
        foreach (var tile in fogOverlayTiles)
        {
            Renderer tileRenderer = tile.Value;
            if (tileRenderer == null)
                continue;

            bool isFogged = !visibleCells.Contains(tile.Key);
            tileRenderer.gameObject.SetActive(isFogged);
            if (!isFogged)
                continue;

            fogOverlayProperties.Clear();
            fogOverlayProperties.SetVector(FogEdgeMaskId, GetFogEdgeMask(tile.Key, visibleCells));
            tileRenderer.SetPropertyBlock(fogOverlayProperties);
        }
    }

    private static Vector4 GetFogEdgeMask(Vector2Int cell, HashSet<Vector2Int> visibleCells)
    {
        return new Vector4(
            visibleCells.Contains(cell + Vector2Int.left) ? 1f : 0f,
            visibleCells.Contains(cell + Vector2Int.right) ? 1f : 0f,
            visibleCells.Contains(cell + Vector2Int.down) ? 1f : 0f,
            visibleCells.Contains(cell + Vector2Int.up) ? 1f : 0f
        );
    }

    private void StopClientFog()
    {
        if (clientFogCoroutine != null)
        {
            StopCoroutine(clientFogCoroutine);
            clientFogCoroutine = null;
        }

        if (fogOverlayRoot != null)
        {
            fogOverlayRoot.SetActive(false);
            Destroy(fogOverlayRoot);
            fogOverlayRoot = null;
        }

        fogOverlayTiles.Clear();
    }

    void EndGame()
    {
        if (matchEnded)
            return;

        FinishGame(
            ResolveEliminationResult(
                HasLivingTeamUnits(HostTeamIndex),
                HasLivingTeamUnits(OpponentTeamIndex)
            )
        );
    }

    // Server-only. Ends the open planning session first so the board stops taking orders behind the results.
    public void FinishTutorial()
    {
        if (!IsServer || matchEnded)
            return;

        FinishPlanningClientRpc();
        FinishGame(MatchResult.ForWinner(HostTeamIndex, MatchResultReason.TutorialComplete));
    }

    private void FinishGame(MatchResult result)
    {
        if (matchEnded)
            return;
        if (!result.IsValid)
            throw new System.ArgumentException("Cannot finish a match with an invalid result.");

        matchEnded = true;
        LastMatchResult = result;
        currentPhase = Phase.Idle;
        BattleSession.RecordResult(
            result.HasWinner && result.WinningTeamIndex == HostTeamIndex,
            !result.HasWinner
        );
        Time.timeScale = 1f;

        // Close the tutorial session here so its crew size does not leak into the next match.
        if (TutorialSession.IsActive)
        {
            GameHUDController.Instance?.SetCoachPrompt(string.Empty);
            GameHUDController.Instance?.SetLessonPopup(string.Empty);
            GameHUDController.Instance?.SuppressTimer(false);
            TutorialSession.MarkCompleted();
            TutorialSession.End();
        }

        ClearActiveSmokeCells();
        SetFogOfWarEnabled(false);
        forceRevealUntil.Clear();
        forceRevealToTeamUntil.Clear();
        SetCardsInteractableClientRpc(false);
        HideAbilityTelegraphsClientRpc();

        // A match can end mid-execution, so close the open round first. The report goes before EndGameClientRpc, which renders it.
        RecordBattleReportOutcomes();
        if (battleReport != null)
            SendBattleReportClientRpc(battleReport);
        EndReplayRound();
        StartCoroutine(RevealReplayRounds());

        EndGameClientRpc(result);
    }

    [ClientRpc]
    void EndGameClientRpc(MatchResult result)
    {
        LastMatchResult = result;
        GameHUDController.Instance?.ShowResults(result, LocalTeamIndex, PlayAgain, ExitToMainMenu);
        GameHUDController.Instance?.ShowTrophyChange(
            BattleSession.IsActive ? BattleSession.LastTrophyChange : null
        );
        GameHUDController.Instance?.ShowBucksEarned(AwardMatchBucks(result));
    }

    // Every peer pays itself, since bucks live in each player's own profile.
    private int? AwardMatchBucks(MatchResult result)
    {
        if (
            matchBucksAwarded
            || LocalTeamIndex < 0
            || result.Reason == MatchResultReason.TutorialComplete
            || TutorialSession.IsActive
            || SandboxSession.IsActive
            || ReplayCopySession.IsActive
        )
        {
            return null;
        }

        matchBucksAwarded = true;
        return PlayerProfile.AwardBucks(result.HasWinner && result.WinningTeamIndex == LocalTeamIndex);
    }

    void PlayAgain()
    {
        GameHUDController.Instance?.SetResultButtonsEnabled(false, true);
        PlayAgainServerRpc();
    }

    [ServerRpc(RequireOwnership = false)]
    void PlayAgainServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!matchEnded || rematchClosed)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (GetTeamIndexForClient(sender) < 0)
            return;

        playAgain.Add(sender);
        TryStartReplayIfReady();
    }

    private void TryStartReplayIfReady()
    {
        if (!IsServer || disconnectRecoveryStarted || NetworkManager == null)
            return;

        ulong[] connectedHumans = GetConnectedHumanClientIds().ToArray();
        if (!HasReplayQuorum(connectedHumans, playAgain))
            return;

        playAgain.Clear();
        if (!Options.IsBotMatch && connectedHumans.Length < 2)
        {
            disconnectRecoveryStarted = true;
            StartCoroutine(ReturnHostToJoinGameAfterShutdown());
            return;
        }

        bool replayTutorial = tutorialDirector != null;
        bool replaySandbox = sandboxDirector != null;
        ResetMatchState();
        NetworkHelper.CleanupAllNetworkObjects();

        if (BattleSession.IsActive)
        {
            BattleSession.Begin(allUnits.units);
            BattleSession.ConfigureTeams(NetworkManager.ServerClientId);
            NetworkManager.SceneManager.LoadScene("Game", LoadSceneMode.Single);
            return;
        }

        if (replayTutorial)
        {
            TutorialSession.Begin();
            MatchOptions.SetCurrent(TutorialSession.BuildMatchOptions());
            ConfigureTeam(HostTeamIndex, NetworkManager.ServerClientId, TutorialSession.BuildRoster());
            ConfigureTeam(OpponentTeamIndex, BotParticipantId, TutorialSession.BuildRoster());
            NetworkManager.SceneManager.LoadScene("Game", LoadSceneMode.Single);
            return;
        }

        if (replaySandbox)
        {
            SandboxSession.Begin();
            RequestSandboxRebuild();
            return;
        }

        NetworkManager.SceneManager.LoadScene("HomeScreen", LoadSceneMode.Single);
    }

    // === SANDBOX BOARD CONTROL (server-only, loopback host) ===
    // The round loop remains the only thing that builds a board; everything here is a request or a placement.

    // Served at the next round boundary, or immediately when no round loop is left to serve it.
    public void RequestSandboxRebuild()
    {
        if (!IsServer || !SandboxSession.IsActive)
            return;

        sandboxRebuildPending = true;
        if (!matchEnded && currentPhase != Phase.Idle)
            return;

        if (gameLoopCoroutine != null)
            StopCoroutine(gameLoopCoroutine);
        ServeSandboxRebuildNow();
    }

    private void ServeSandboxRebuildNow()
    {
        RebuildPracticeBoard();
        roundNumber = 0;
        gameLoopCoroutine = StartCoroutine(StartGameLoopAfterFogSetup());
    }

    private void RebuildPracticeBoard()
    {
        sandboxRebuildPending = false;
        matchEnded = false;
        disconnectRecoveryStarted = false;
        legTransitionStarted = false;
        battleReport = null;
        openReportRound = null;
        LastMatchResult = null;
        LastBattleReport = null;
        ResetReplayRecording();
        playAgain.Clear();
        rematchClosed = false;
        submittedTeamPaths.Clear();
        latestTeamPlanVersions.Clear();
        retractedTeamPathFallbacks.Clear();
        dodgeAlertedTeamsThisRound.Clear();
        ClearRoundRecord();
        sandboxLoadedDives = null;
        SandboxSession.ConsumeEnemyPlan();
        SandboxSession.ConsumeEnemyDodge();
        ClearActiveSmokeCells();
        smokeDeployments.Clear();

        // Restore the canonical map before spawning walls, or the destroyed-wall clone stays active.
        ClearWallDestructionState();
        MatchOptions.SetCurrent(MatchOptions.Current);
        DespawnCover();

        ConfigureTeam(
            HostTeamIndex,
            NetworkManager.ServerClientId,
            TutorialSession.IsActive ? TutorialSession.BuildRoster() : SandboxSession.BuildRoster(HostTeamIndex)
        );
        ConfigureTeam(
            OpponentTeamIndex,
            BotParticipantId,
            TutorialSession.IsActive ? TutorialSession.BuildRoster() : SandboxSession.BuildRoster(OpponentTeamIndex)
        );
        spawns = CreateSpawnLayout(UseDevSpawnLayout());

        // StartGame clears the previous crews out itself, so this is the whole teardown.
        StartGame();

        // Loopback host, so the result screen is dismissed directly rather than via RPC.
        GameHUDController.Instance?.SetResultButtonsEnabled(false, false);
        GameHUDController.Instance?.HideResults();
        GameHUDController.Instance?.HideDeployment();
    }

    private void DespawnCover()
    {
        foreach (
            CoverVariant cover in FindObjectsByType<CoverVariant>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            NetworkObject networkObject = cover.GetComponentInParent<NetworkObject>();
            if (networkObject != null)
                Destroy(networkObject.gameObject);
        }
    }

    private PathsDict sandboxLoadedDives;

    // Restores a loaded round's health and cooldowns. Its orders either seed planning or, for a round copied in
    // its dodge window, are committed here; returns whether planning is skipped.
    private bool ApplySandboxLoadedRound()
    {
        if (!IsServer || !SandboxSession.IsActive)
            return false;
        List<SandboxUnitState>[] states = SandboxSession.TakeLoadedUnitStates(out bool resumesDodge);
        if (states == null)
            return false;

        PathsDict orders = new();
        PathsDict dives = new();
        for (int teamIndex = 0; teamIndex < states.Length && teamIndex < TeamCount; teamIndex++)
        {
            PathsDict teamOrders = new();
            foreach (GameObject unit in GetTeamUnits(teamIndex))
            {
                Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
                if (identity == null || identity.RosterSlot < 0 || identity.RosterSlot >= states[teamIndex].Count)
                    continue;

                SandboxUnitState state = states[teamIndex][identity.RosterSlot];
#if UNITY_EDITOR
                Health health = unit.GetComponent<Health>();
                if (health != null && state.health > 0f && state.health < health.CurrentHealth)
                    health.DevSetHealth(state.health);
#endif
                identity.ServerRestoreState(state.cooldownRounds);
                NotifyAbilityCooldownChanged(unit, identity.AbilityCooldownRoundsRemaining);
                if (state.orderCells != null && state.orderCells.Count > 0)
                    teamOrders[unit] = (state.ability, state.orderCells.Select(gridCoordToWorld).ToList());
                if (state.diveCells != null && state.diveCells.Count > 1)
                    dives[unit] = (false, state.diveCells.Select(gridCoordToWorld).ToList());
            }

            foreach (var entry in teamOrders)
                orders[entry.Key] = entry.Value;
            if (!resumesDodge)
                continue;
            if (teamIndex == HostTeamIndex)
            {
                submittedTeamPaths[teamIndex] = SanitizePaths(teamOrders, teamIndex);
                latestTeamPlanVersions[teamIndex] = 0;
            }
            else
                SandboxSession.SetPendingEnemyPlan(teamOrders);
        }

        sandboxLoadedDives = dives.Count > 0 ? dives : null;
        if (!resumesDodge)
            SandboxSession.SetLoadedOrders(orders);
        return resumesDodge;
    }

    private void ApplySandboxWalls()
    {
        if (!SandboxSession.IsActive)
            return;

        wallDestructionMap = MapCatalog.Active.WithWalls(SandboxSession.Walls);
        MapCatalog.SetActive(wallDestructionMap);
        serverFogDirty = true;
    }

    // The setup follows the unit, so a rebuild puts it back on the cell it was dropped on.
    public bool SandboxPlaceUnitAtCell(GameObject unit, Vector2Int cell)
    {
        if (!IsServer || !SandboxSession.IsActive || unit == null)
            return false;
        if (unit.GetComponent<Unit>() is not Unit identity || identity.RosterSlot < 0)
            return false;
        if (!SandboxSession.TryMoveUnit(identity.TeamIndex, identity.RosterSlot, cell))
            return false;

        Vector3 position = gridCoordToWorld(cell) + Helper.heightOffset(unit.transform);
        unit.transform.position = position;
        NetworkHelper.SyncHeightAdjustedPositionStatic(unit, position);
        unitSpawnTransforms[unit] = (position, unit.transform.rotation);
        serverFogDirty = true;
        PlanMovement.Instance?.NotifyUnitPlacementChanged(unit);
        return true;
    }

    public void SandboxClearAbilityCooldowns()
    {
        if (!IsServer || !SandboxSession.IsActive)
            return;

        foreach (var teamEntry in allTeamUnitObjects)
        {
            foreach (GameObject unit in teamEntry.Value ?? System.Array.Empty<GameObject>())
            {
                Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
                if (identity != null && identity.ClearAbilityCooldown())
                    NotifyAbilityCooldownChanged(unit, identity.AbilityCooldownRoundsRemaining);
            }
        }
    }

    public void ExitToMainMenu()
    {
        // Close the character sandbox here so its crew size does not leak into the next match.
        SandboxSession.End();
        ReplayCopySession.End();
        if (!matchEnded)
            BattleSession.RecordResult(false, false);
        BattleSession.End();
        GameHUDController.Instance?.SetResultButtonsEnabled(false, false);
        ReconnectSession.Clear();
        NetworkManager networkManager = NetworkManager.Singleton;
        if (networkManager != null && networkManager.IsListening)
        {
            disconnectRecoveryStarted = true;
            if (networkManager.IsServer)
            {
                DisablePlayAgainButtonClientRpc();
                NetworkHelper.CleanupAllNetworkObjects();
                networkManager.Shutdown();
            }
            else
            {
                ExitServerRpc();
                networkManager.Shutdown();
            }
        }

        ReturnToTitleScreen();
    }

    private static void ReturnToTitleScreen()
    {
        ReplayCopySession.End();
        BattleSession.End();
        MatchOptions.Reset();
        EscortSeries.End();
        ResetMatchState();
        SceneManager.LoadScene("Title Screen");
    }

    [ServerRpc(RequireOwnership = false)]
    void ExitServerRpc(ServerRpcParams rpcParams = default)
    {
        if (NetworkManager == null)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (
            sender == NetworkManager.ServerClientId
            || GetTeamIndexForClient(sender) < 0
            || !NetworkManager.ConnectedClients.ContainsKey(sender)
        )
        {
            return;
        }

        // Leaving on purpose forfeits the seat immediately instead of holding the rejoin window.
        ReconnectGrace.Server.Forfeit(sender);
        DisablePlayAgainButtonClientRpc();
        NetworkManager.DisconnectClient(sender);
    }

    [ClientRpc]
    void DisablePlayAgainButtonClientRpc()
    {
        GameHUDController.Instance?.SetResultButtonsEnabled(false, true);
    }

    public static bool HasReplayQuorum(
        IEnumerable<ulong> humanParticipants,
        IEnumerable<ulong> votes
    )
    {
        if (humanParticipants == null)
            return false;

        HashSet<ulong> humans = new(humanParticipants.Where(id => !IsBotParticipant(id)));
        if (humans.Count == 0)
            return false;

        HashSet<ulong> receivedVotes =
            votes != null ? new HashSet<ulong>(votes) : new HashSet<ulong>();
        return humans.All(receivedVotes.Contains);
    }

    public static IEnumerable<ulong> FilterConnectedHumanParticipants(
        IEnumerable<ulong> configuredParticipants,
        IEnumerable<ulong> connectedClients
    )
    {
        if (configuredParticipants == null || connectedClients == null)
            return System.Array.Empty<ulong>();

        HashSet<ulong> connected = new(connectedClients);
        return configuredParticipants
            .Where(id => !IsBotParticipant(id) && connected.Contains(id))
            .Distinct()
            .ToArray();
    }

    private IEnumerable<ulong> GetConnectedHumanClientIds()
    {
        return FilterConnectedHumanParticipants(
            GetHumanClientIds(),
            NetworkManager != null
                ? NetworkManager.ConnectedClientsIds
                : System.Array.Empty<ulong>()
        );
    }

    private void OnClientDisconnected(ulong clientId)
    {
        playAgain.Remove(clientId);
        if (disconnectRecoveryStarted || NetworkManager == null)
            return;

        if (!IsServer)
        {
            if (rematchClosed && CanCopyForBranch)
            {
                int resumeRound = -1;
                float resumeTime = 0f;
                GetComponent<ReplayViewer>()?.TryGetPostMatchPosition(out resumeRound, out resumeTime);
                LeaveForReplayCopy(resumeRound, resumeTime);
                return;
            }

            disconnectRecoveryStarted = true;
            if (!matchEnded && ReconnectSession.CanAttemptRejoin)
            {
                GameHUDController.Instance?.ShowRejoinNotice(
                    "Connection lost",
                    ReconnectGrace.GraceSeconds - ClientRejoinSafetyMarginSeconds
                );
                StartCoroutine(RejoinOrReturnToJoinGame());
                return;
            }

            GameHUDController.Instance?.SetPhase("Host disconnected", MessagePerspective.Enemy);
            StartCoroutine(ReturnClientToJoinGameAfterShutdown());
            return;
        }

        int disconnectedTeam = GetTeamIndexForClient(clientId);
        if (disconnectedTeam < 0 || clientId == NetworkManager.ServerClientId)
            return;

        if (matchEnded)
        {
            TryStartReplayIfReady();
            return;
        }

        if (
            ReconnectGrace.Server.TryBeginGrace(clientId, ReconnectGrace.Now, out int heldTeamIndex)
        )
        {
            BeginRejoinHold(heldTeamIndex);
            return;
        }

        int winnerTeam = GetEnemyTeamIndex(disconnectedTeam);
        FinishGame(MatchResult.ForWinner(winnerTeam, MatchResultReason.DisconnectForfeit));
    }

    private void OnClientConnected(ulong clientId)
    {
        if (!IsServer || !pendingRejoinRestores.Remove(clientId))
            return;

        int teamIndex = GetTeamIndexForClient(clientId);
        if (teamIndex < 0)
            return;

        RestoreRejoinedParticipant(teamIndex, clientId);
        if (rejoinHoldTeamIndex == teamIndex)
            EndRejoinHold();
    }

    // The host is skipped: it is the server, so there is nothing to rejoin once it goes.
    private void BeginReconnectGraceForMatch()
    {
        if (!IsServer || NetworkManager == null)
            return;

        List<(int teamIndex, ulong clientId)> seats = new();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                TryGetHumanClientId(teamIndex, out ulong clientId)
                && clientId != NetworkManager.ServerClientId
            )
            {
                seats.Add((teamIndex, clientId));
            }
        }

        ReconnectGrace.Server.BeginMatch(seats);
    }

    private void BeginRejoinHold(int teamIndex)
    {
        if (rejoinHoldTeamIndex == teamIndex)
            return;

        rejoinHoldTeamIndex = teamIndex;
        rejoinHoldDeadline = ReconnectGrace.Now + ReconnectGrace.GraceSeconds;
        Debug.Log(
            $"[GameLoop] Team {teamIndex} dropped; holding the match for "
                + $"{ReconnectGrace.GraceSeconds:0}s."
        );
        ShowRejoinNoticeClientRpc(teamIndex, ReconnectGrace.GraceSeconds);
    }

    private void EndRejoinHold()
    {
        if (!IsHoldingForRejoin)
            return;

        rejoinHoldTeamIndex = -1;
        rejoinHoldDeadline = 0d;
        HideRejoinNoticeClientRpc();
    }

    private void ForfeitHeldSeat(int teamIndex)
    {
        if (ReconnectGrace.Server.TryGetSeatClientId(teamIndex, out ulong seatClientId))
            ReconnectGrace.Server.Forfeit(seatClientId);
        pendingRejoinRestores.Clear();
        EndRejoinHold();
        Debug.Log($"[GameLoop] Rejoin window closed for team {teamIndex}.");
        FinishGame(
            MatchResult.ForWinner(
                GetEnemyTeamIndex(teamIndex),
                MatchResultReason.DisconnectForfeit
            )
        );
    }

    private IEnumerator WaitForRejoinOrForfeit()
    {
        currentPhase = Phase.Waiting;
        Time.timeScale = 1f;
        SetCardsInteractableClientRpc(false);
        setOverlayUITextClientRpc("Opponent disconnected", MessagePerspective.Enemy);

        while (IsHoldingForRejoin && !matchEnded && !disconnectRecoveryStarted && IsSpawned)
        {
            double now = ReconnectGrace.Now;
            if (ReconnectGrace.Server.TryConsumeExpiredSeat(now, out int expiredTeamIndex))
            {
                ForfeitHeldSeat(expiredTeamIndex);
                yield break;
            }

            // Backstop for a claimant approved but never synchronised: the seat reads as filled, so nothing else expires it.
            if (now >= rejoinHoldDeadline)
            {
                ForfeitHeldSeat(rejoinHoldTeamIndex);
                yield break;
            }

            yield return null;
        }
    }

    // Called from connection approval, before NGO synchronises, so the visibility delegate already recognises the player.
    public void ServerReattachParticipant(int teamIndex, ulong clientId)
    {
        if (
            !IsServer
            || teamIndex < 0
            || teamIndex >= TeamCount
            || IsBotParticipant(clientId)
            || IsBotTeam(teamIndex)
        )
        {
            return;
        }

        // Called from the approval callback, so report rather than throw and take the handshake down.
        if (!TryGetConfiguredParticipantId(teamIndex, out ulong seatedParticipant))
        {
            Debug.LogError($"[GameLoop] Team {teamIndex} is not configured; cannot reattach.");
            return;
        }

        int alreadyHeldTeam = GetTeamIndexForClient(clientId);
        if (alreadyHeldTeam >= 0 && alreadyHeldTeam != teamIndex)
        {
            Debug.LogError($"[GameLoop] Client {clientId} already holds team {alreadyHeldTeam}.");
            return;
        }

        if (seatedParticipant != clientId)
            ReassignTeamParticipant(teamIndex, clientId);
        if (IsSpawned)
        {
            if (teamIndex == HostTeamIndex)
                teamZeroParticipant.Value = clientId;
            else
                teamOneParticipant.Value = clientId;
        }

        // Ownership and per-client cards need the client in each object's observer set, so wait for NGO synchronisation.
        pendingRejoinRestores.Add(clientId);
        rejoinHoldDeadline = ReconnectGrace.Now + RejoinSyncSeconds;
        serverFogDirty = true;
    }

    // Enemy visibility is left to the fog pass.
    private void RestoreRejoinedParticipant(int teamIndex, ulong clientId)
    {
        int[] roster = GetConfiguredRoster(teamIndex);
        GameObject[] units = GetTeamUnits(teamIndex);
        for (int i = 0; i < units.Length; i++)
        {
            GameObject unit = units[i];
            bool living = IsLivingUnit(unit);
            NetworkObject netObj = unit != null ? unit.GetComponent<NetworkObject>() : null;
            if (netObj != null && netObj.IsSpawned)
            {
                if (living && !netObj.IsNetworkVisibleTo(clientId))
                    netObj.NetworkShow(clientId);
                if (netObj.OwnerClientId != clientId)
                    netObj.ChangeOwnership(clientId);
            }

            if (roster == null || i >= roster.Length)
                continue;

            Unit unitIdentity = unit != null ? unit.GetComponent<Unit>() : null;
            SetUnitCardClientRpc(
                i,
                roster[i],
                unitIdentity != null ? unitIdentity.AbilityCooldownRoundsRemaining : 0,
                NetworkHelper.ToClient(clientId)
            );

            // Cards are greyed only by the one-shot death RPC, so a rebuilt HUD needs dead slots resent.
            if (!living)
                SetCardDisabledClientRpc(i, true, NetworkHelper.ToClient(clientId));
        }

        RefreshAllUnitCards();
        InitializeCameraPositionClientRpc(teamIndex, NetworkHelper.ToClient(clientId));
        SetCardsInteractableClientRpc(false, NetworkHelper.ToClient(clientId));
        ResendReplayRounds(clientId);
        if (!RestoreRejoinedDodgeWindow(teamIndex, clientId))
        {
            setOverlayUITextClientRpc(
                "Reconnected",
                MessagePerspective.Friendly,
                NetworkHelper.ToClient(clientId)
            );
        }

        // Clients learn smoke only from the landing RPC, so a reclaimed seat needs the active set resent or its vision is too wide.
        if (activeSmokeCells.Count > 0)
        {
            ShowSmokeScreenClientRpc(
                ActiveSmokeCells.Select(gridCoordToWorld).ToArray(),
                NetworkHelper.ToClient(clientId)
            );
        }

        serverFogDirty = true;
        Debug.Log($"[GameLoop] Team {teamIndex} resumed the match as client {clientId}.");
    }

    // Mirrors what SendDodgePathsToServerRpc will accept. The deadline is NGO server time, which advances on
    // unscaled delta, so dev fast-forward does not shorten the window.
    public static bool CanRestoreDodgePrompt(
        double serverTime,
        double windowEndTime,
        bool teamIsAlerted,
        bool teamAlreadyAnswered
    )
    {
        return teamIsAlerted
            && !teamAlreadyAnswered
            && windowEndTime > 0d
            && windowEndTime - serverTime >= RejoinDodgeMinimumSeconds;
    }

    // The deadline is resent verbatim, never a fresh window. Alerts and the prompt only return if the server would
    // still accept a dive. Returns whether the window claimed this client's guidance line.
    private bool RestoreRejoinedDodgeWindow(int teamIndex, ulong clientId)
    {
        bool revealing = currentPhase == Phase.Activating;
        bool responding = currentPhase == Phase.Dodging && dodgeAlerted != null;
        if (NetworkManager == null || (!revealing && !responding))
            return false;

        ClientRpcParams target = NetworkHelper.ToClient(clientId);
        foreach (var telegraph in activeTelegraphs)
        {
            ShowAbilityTelegraphClientRpc(
                telegraph.origin,
                telegraph.square,
                telegraph.radiusCells,
                telegraph.line,
                telegraph.smokeScreen,
                telegraph.cone,
                telegraph.coneHalfSpreadDegrees,
                telegraph.casterTeamIndex,
                target
            );
        }

        foreach (var shieldTelegraph in activeShieldTelegraphs)
        {
            if (shieldTelegraph.caster == null || !shieldTelegraph.caster.IsSpawned)
                continue;
            ShowShieldStanceTelegraphClientRpc(
                shieldTelegraph.caster,
                shieldTelegraph.square,
                shieldTelegraph.teamIndex,
                target
            );
        }

        foreach (var path in activeTelegraphPaths)
            SendAbilityPathTelegraph(path, clientId);

        if (revealing)
        {
            setOverlayUITextClientRpc(AbilityRevealLabel, MessagePerspective.Neutral, target);
            return true;
        }

        // No client prompt in devMode, and a team already counted as answered must not be prompted again.
        bool teamIsAlerted = dodgeAlerted.TryGetValue(teamIndex, out HashSet<GameObject> alerted);
        bool promptRestored = false;
        if (
            !devMode
            && CanRestoreDodgePrompt(
                NetworkManager.ServerTime.Time,
                dodgeWindowEndTime,
                teamIsAlerted,
                dodgeResponsesReceived.Contains(teamIndex)
            )
        )
        {
            NetworkObjectReference[] refs = alerted
                .Select(unit => unit != null ? unit.GetComponent<NetworkObject>() : null)
                .Where(netObj => netObj != null && netObj.IsSpawned)
                .Select(netObj => (NetworkObjectReference)netObj)
                .ToArray();
            if (refs.Length > 0)
            {
                SetDodgeAlerts(true, clientId);
                StartDodgePlanningClientRpc(
                    dodgeWindowEndTime,
                    refs,
                    maxDiveRangeThisRound,
                    target
                );
                promptRestored = true;
                Debug.Log(
                    $"[GameLoop] Team {teamIndex} returned inside the dodge window with "
                        + $"{dodgeWindowEndTime - NetworkManager.ServerTime.Time:0.#}s left on it."
                );
            }
        }

        bool isCaster = dodgeCasterTeams.Contains(teamIndex);
        setOverlayUITextClientRpc(
            GetDodgeGuidance(promptRestored, isCaster),
            GetDodgeGuidancePerspective(promptRestored, isCaster),
            target
        );
        return true;
    }

    [ClientRpc]
    private void ShowRejoinNoticeClientRpc(int droppedTeamIndex, float graceSeconds)
    {
        GameHUDController.Instance?.HideDeployment();
        GameHUDController.Instance?.ShowRejoinNotice(
            LocalTeamIndex == droppedTeamIndex ? "Reconnecting" : "Opponent dropped",
            graceSeconds
        );
    }

    [ClientRpc]
    private void HideRejoinNoticeClientRpc()
    {
        GameHUDController.Instance?.HideRejoinNotice();
    }

    private IEnumerator RejoinOrReturnToJoinGame()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress)
            manager.Shutdown();
        while (manager != null && (manager.IsListening || manager.ShutdownInProgress))
            yield return null;

        double deadline =
            ReconnectGrace.Now + ReconnectGrace.GraceSeconds - ClientRejoinSafetyMarginSeconds;
        int attempt = 0;
        while (manager != null && ReconnectSession.CanAttemptRejoin && ReconnectGrace.Now < deadline)
        {
            attempt++;
            System.Threading.Tasks.Task preparation = ReconnectSession.PrepareTransportAsync();
            while (!preparation.IsCompleted)
                yield return null;

            if (preparation.IsFaulted || preparation.IsCanceled)
            {
                Debug.LogWarning(
                    "[GameLoop] Rejoin transport preparation failed: "
                        + preparation.Exception?.GetBaseException().Message
                );
            }
            else
            {
                ReconnectSession.ApplyConnectionPayload(manager);
                if (manager.StartClient())
                {
                    while (
                        manager.IsListening
                        && !manager.IsConnectedClient
                        && ReconnectGrace.Now < deadline
                    )
                    {
                        yield return null;
                    }

                    if (manager.IsConnectedClient)
                    {
                        Debug.Log($"[GameLoop] Rejoined the match on attempt {attempt}.");
                        GameHUDController.Instance?.HideRejoinNotice();
                        yield break;
                    }
                }
            }

            if (manager.IsListening || manager.ShutdownInProgress)
                manager.Shutdown();
            while (manager.IsListening || manager.ShutdownInProgress)
                yield return null;

            yield return new WaitForSecondsRealtime(ClientRejoinRetrySeconds);
        }

        Debug.Log($"[GameLoop] Rejoin abandoned after {attempt} attempt(s).");
        GameHUDController.Instance?.HideRejoinNotice();
        GameHUDController.Instance?.SetPhase("Disconnected", MessagePerspective.Enemy);
        ReconnectSession.Clear();
        yield return StartCoroutine(ReturnClientToJoinGameAfterShutdown());
    }

    private IEnumerator ReturnHostToJoinGameAfterShutdown()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsServer)
            NetworkHelper.CleanupAllNetworkObjects();
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress)
        {
            manager.Shutdown();
        }

        while (manager != null && (manager.IsListening || manager.ShutdownInProgress))
        {
            yield return null;
        }

        MatchOptions.Reset();
        ResetMatchState();
        SceneManager.LoadScene("JoinGame");
    }

    private IEnumerator ReturnClientToJoinGameAfterShutdown()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress)
        {
            manager.Shutdown();
        }

        while (manager != null && (manager.IsListening || manager.ShutdownInProgress))
        {
            yield return null;
        }

        MatchOptions.Reset();
        ResetMatchState();
        SceneManager.LoadScene("JoinGame");
    }

    public static MatchResult ResolveEliminationResult(
        bool hostTeamHasLivingUnits,
        bool opponentTeamHasLivingUnits
    )
    {
        if (hostTeamHasLivingUnits && opponentTeamHasLivingUnits)
        {
            throw new System.InvalidOperationException(
                "Elimination cannot resolve while both crews still have living units."
            );
        }
        if (hostTeamHasLivingUnits)
            return MatchResult.ForWinner(HostTeamIndex, MatchResultReason.Elimination);
        if (opponentTeamHasLivingUnits)
            return MatchResult.ForWinner(OpponentTeamIndex, MatchResultReason.Elimination);
        return MatchResult.Draw(MatchResultReason.SimultaneousElimination);
    }

    [ClientRpc]
    void StartPlanningClientRpc(double endTime, int planningRound)
    {
        if (LocalTeamIndex < 0)
            return;

        StartCoroutine(
            transform
                .GetComponent<PlanMovement>()
                .StartPlanning(
                    (paths, commitVersion) =>
                        SendPathsToServerRpc(paths, planningRound, commitVersion),
                    endTime,
                    allowLockIn: true,
                    unlockCallback: commitVersion =>
                        RetractPathsServerRpc(planningRound, commitVersion),
                    planningRound: planningRound
                )
        );
    }

    [ClientRpc]
    void FinishPlanningClientRpc()
    {
        // Clear editing immediately, but leave the acknowledged LOCKED state visible for one
        // rendered frame. Dodge also hides it synchronously before dodge planning begins.
        transform.GetComponent<PlanMovement>()?.EndPlanningSession(hideCommit: false);
        StartCoroutine(HidePlanningCommitAfterFrame());
    }

    private IEnumerator HidePlanningCommitAfterFrame()
    {
        yield return null;
        // The sandbox rebuilds without an execution between sessions, so the chip may already belong to the next session.
        if (PlanMovement.Instance?.IsPlanningSessionOpen != true)
            GameHUDController.Instance?.HidePlanningCommit();
    }

    [ClientRpc]
    void HidePlanningCommitClientRpc()
    {
        GameHUDController.Instance?.HidePlanningCommit();
    }

    [ClientRpc]
    void SetPlanningCommitWaitingClientRpc(
        int planningRound,
        int commitVersion,
        ClientRpcParams clientRpcParams = default
    )
    {
        transform
            .GetComponent<PlanMovement>()
            ?.NotifyPlanningCommitAccepted(planningRound, commitVersion);
    }

    [ClientRpc]
    void SetPlanningCommitRetractedClientRpc(
        int planningRound,
        int commitVersion,
        ClientRpcParams clientRpcParams = default
    )
    {
        transform
            .GetComponent<PlanMovement>()
            ?.NotifyPlanningCommitRetracted(planningRound, commitVersion);
    }

    [ClientRpc]
    void SetPlanningCommitLockedClientRpc(
        int planningRound,
        ClientRpcParams clientRpcParams = default
    )
    {
        transform
            .GetComponent<PlanMovement>()
            ?.NotifyPlanningCommitFinalized(planningRound);
    }

    [ServerRpc(RequireOwnership = false)]
    void SendPathsToServerRpc(
        PathsDict paths,
        int planningRound,
        int commitVersion,
        ServerRpcParams rpcParams = default
    )
    {
        // In dev mode DevInput drives all input; ignore client submissions so they cannot overwrite dev plans.
        if (devMode)
            return;

        ulong senderClientId = rpcParams.Receive.SenderClientId;
        int senderTeamIndex = GetTeamIndexForClient(senderClientId);
        if (
            currentPhase != Phase.Planning
            || planningRound != roundNumber
            || commitVersion <= 0
            || !planningChangesOpen
            || NetworkManager == null
            || !NetworkManager.ConnectedClients.ContainsKey(senderClientId)
            || senderTeamIndex < 0
            || IsBotTeam(senderTeamIndex)
            || submittedTeamPaths.ContainsKey(senderTeamIndex)
            || !IsNewerPlanningCommitVersion(senderTeamIndex, commitVersion)
        )
        {
            return;
        }

        submittedTeamPaths[senderTeamIndex] = SanitizePaths(
            paths ?? new PathsDict(),
            senderTeamIndex
        );
        latestTeamPlanVersions[senderTeamIndex] = commitVersion;
        retractedTeamPathFallbacks.Remove(senderTeamIndex);
        NotifyPlanningCommitAccepted(senderTeamIndex, commitVersion);
    }

    private bool IsNewerPlanningCommitVersion(int teamIndex, int commitVersion)
    {
        return !latestTeamPlanVersions.TryGetValue(teamIndex, out int latestVersion)
            || commitVersion > latestVersion;
    }

    [ServerRpc(RequireOwnership = false)]
    void RetractPathsServerRpc(
        int planningRound,
        int commitVersion,
        ServerRpcParams rpcParams = default
    )
    {
        if (devMode)
            return;

        ulong senderClientId = rpcParams.Receive.SenderClientId;
        int senderTeamIndex = GetTeamIndexForClient(senderClientId);
        bool senderIsValid =
            NetworkManager != null
            && NetworkManager.ConnectedClients.ContainsKey(senderClientId)
            && senderTeamIndex >= 0
            && !IsBotTeam(senderTeamIndex);
        if (
            !senderIsValid
            || currentPhase != Phase.Planning
            || planningRound != roundNumber
            || commitVersion <= 0
            || !planningChangesOpen
            || NetworkManager.Singleton == null
            || NetworkManager.Singleton.ServerTime.Time >= planningDeadline
        )
        {
            if (senderIsValid)
            {
                SetPlanningCommitLockedClientRpc(
                    planningRound,
                    NetworkHelper.ToClient(senderClientId)
                );
            }
            return;
        }

        if (!TryRetractPlanningSubmission(senderTeamIndex, commitVersion))
            return;

        SetPlanningCommitRetractedClientRpc(
            planningRound,
            commitVersion,
            NetworkHelper.ToClient(senderClientId)
        );
    }

    private bool TryRetractPlanningSubmission(int teamIndex, int commitVersion)
    {
        if (
            !latestTeamPlanVersions.TryGetValue(teamIndex, out int submittedVersion)
            || submittedVersion != commitVersion
            || !submittedTeamPaths.TryGetValue(teamIndex, out PathsDict submittedPaths)
        )
        {
            return false;
        }

        retractedTeamPathFallbacks[teamIndex] = submittedPaths;
        return submittedTeamPaths.Remove(teamIndex);
    }

    private void RestoreRetractedPlanningFallbacks()
    {
        foreach (var entry in retractedTeamPathFallbacks)
        {
            if (!submittedTeamPaths.ContainsKey(entry.Key))
                submittedTeamPaths[entry.Key] = entry.Value;
        }
        retractedTeamPathFallbacks.Clear();
    }

    private void NotifyPlanningCommitAccepted(int senderTeamIndex, int commitVersion)
    {
        if (
            TryGetHumanClientId(senderTeamIndex, out ulong senderClientId)
            && NetworkManager != null
            && NetworkManager.ConnectedClients.ContainsKey(senderClientId)
        )
        {
            SetPlanningCommitWaitingClientRpc(
                roundNumber,
                commitVersion,
                NetworkHelper.ToClient(senderClientId)
            );
        }
    }

    private void SetPlanningCommitLockedForHumanTeams()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                TryGetHumanClientId(teamIndex, out ulong clientId)
                && NetworkManager != null
                && NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                SetPlanningCommitLockedClientRpc(
                    roundNumber,
                    NetworkHelper.ToClient(clientId)
                );
            }
        }
    }

    // Invalid plans degrade to a stay-put movement plan. Ability plans (Item1) are validated as [startCell, targetSquare].
    // maxStepsOverride caps movement length for dodge dives.
    PathsDict SanitizePaths(PathsDict paths, int? teamFilter, int maxStepsOverride = -1)
    {
        PathsDict sanitized = new();

        foreach (var kvp in paths)
        {
            GameObject unit = kvp.Key;
            if (unit == null || !unit.activeInHierarchy)
                continue;

            var netObj = unit.GetComponent<NetworkObject>();
            if (netObj == null || !netObj.IsSpawned)
                continue;

            Unit identity = unit.GetComponent<Unit>();
            if (
                identity == null
                || identity.TeamIndex < 0
                || (teamFilter.HasValue && identity.TeamIndex != teamFilter.Value)
            )
            {
                continue;
            }

            var movement = unit.GetComponent<Movement>();
            if (movement == null || movement.unitData == null)
                continue;

            // Ability plan: (true, [startCell, targetSquare]).
            if (kvp.Value.Item1)
            {
                sanitized[unit] = SanitizeAbilityPlan(unit, movement.unitData, kvp.Value.Item2);
                continue;
            }

            int maxSteps =
                maxStepsOverride >= 0 ? maxStepsOverride : Mathf.Max(0, movement.unitData.moveDist);
            List<Vector3> submitted = kvp.Value.Item2 ?? new List<Vector3>();

            List<Vector3> clean = new();
            Vector3 start = GridSystem.GetNearestGridCell(unit);
            clean.Add(start);

            int stepsAdded = 0;
            Vector3 last = start;
            foreach (var point in submitted)
            {
                if (stepsAdded >= maxSteps)
                    break;

                Vector3 snapped = GridSystem.GetNearestGridCell(point);

                float dist = Mathf.Abs(snapped.x - last.x) + Mathf.Abs(snapped.z - last.z);
                bool isAdjacent = Mathf.Abs(dist - cellSize) <= 0.1f;
                if (!isAdjacent)
                    continue;
                if (clean.Contains(snapped))
                    continue;

                if (wallLayout.Contains(GridSystem.ConvertToGridCoords(snapped)))
                    continue;

                if (!gridBounds.Contains(new Vector2(snapped.x, snapped.z)))
                    continue;

                clean.Add(snapped);
                last = snapped;
                stepsAdded++;
            }

            sanitized[unit] = (kvp.Value.Item1, clean);
        }

        return sanitized;
    }

    // Invalid plans degrade to a stay-put movement plan (false, [start]) so the round still resolves predictably.
    (bool, List<Vector3>) SanitizeAbilityPlan(
        GameObject unit,
        UnitData data,
        List<Vector3> submitted
    )
    {
        Vector3 start = GridSystem.GetNearestGridCell(unit);

        Unit identity = unit.GetComponent<Unit>();
        if (unit.GetComponent<Ability>() == null || identity == null || !identity.CanUseAbility)
            return (false, new List<Vector3> { start });

        // Self-targeted abilities need no square.
        if (!data.selectAbilitySquare)
            return (true, new List<Vector3> { start });

        if (submitted == null || submitted.Count < 2)
            return (false, new List<Vector3> { start });

        Vector3 square = GridSystem.GetNearestGridCell(submitted[^1]);
        bool inBounds = gridBounds.Contains(new Vector2(square.x, square.z));
        Vector2Int targetCell = GridSystem.ConvertToGridCoords(square);

        if (data.selectAbilityDirection)
        {
            Vector2Int startCell = GridSystem.ConvertToGridCoords(start);
            bool validDirection =
                data.abilityFixedDistance > 0
                && GridSystem.TryGetAdjacentDirection(startCell, targetCell, out _);
            return inBounds && validDirection
                ? (true, new List<Vector3> { start, square })
                : (false, new List<Vector3> { start });
        }

        float manhattanCells =
            (Mathf.Abs(square.x - start.x) + Mathf.Abs(square.z - start.z)) / cellSize;
        bool inRange = manhattanCells <= data.abilitySquareRange + 0.1f;
        // Line abilities (AreaLock) use the square only as a direction anchor; others land there.
        bool wallOk =
            data.responseDistLine || !wallLayout.Contains(GridSystem.ConvertToGridCoords(square));
        bool aimOk = data.CanTargetOwnCell || targetCell != GridSystem.ConvertToGridCoords(start);

        if (!inBounds || !inRange || !wallOk || !aimOk)
            return (false, new List<Vector3> { start });

        return (true, new List<Vector3> { start, square });
    }

    // Routes resolve in order: earlier ones keep their destination, later ones give up steps, down to their start.
    // claimedCells arrives holding stationary units' cells and collects each destination as it is handed out.
    public static List<int> ResolveUniqueEndCellLengths(
        IReadOnlyList<IReadOnlyList<Vector2Int>> routes,
        ISet<Vector2Int> claimedCells = null
    )
    {
        List<int> lengths = new();
        if (routes == null)
            return lengths;

        ISet<Vector2Int> claimed = claimedCells ?? new HashSet<Vector2Int>();
        foreach (IReadOnlyList<Vector2Int> route in routes)
        {
            if (route == null || route.Count == 0)
            {
                lengths.Add(0);
                continue;
            }

            int endIndex = route.Count - 1;
            while (endIndex > 0 && claimed.Contains(route[endIndex]))
                endIndex--;

            claimed.Add(route[endIndex]);
            lengths.Add(endIndex + 1);
        }
        return lengths;
    }

    // Authoritative backstop for one unit per cell per team (tampered submissions, partial dodge dives). Shorter
    // orders are honoured first, so a unit holding its ground keeps its cell.
    void ApplyFriendlyEndCellSeparation(PathsDict paths)
    {
        if (paths == null)
            return;

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            HashSet<Vector2Int> claimed = new();
            List<(GameObject unit, int rosterSlot, List<Vector3> route)> movers = new();
            GameObject[] teamUnits = GetTeamUnits(teamIndex);

            for (int rosterSlot = 0; rosterSlot < teamUnits.Length; rosterSlot++)
            {
                GameObject unit = teamUnits[rosterSlot];
                if (unit == null || !unit.activeInHierarchy || !IsLivingUnit(unit))
                    continue;

                // Units with no orders or on an ability never march (ExecuteMoves keeps casters put), but a rush or jump
                // carries its caster, so hold the cell the ability sets it down on, as planning does.
                if (
                    !paths.TryGetValue(unit, out (bool, List<Vector3>) plan)
                    || plan.Item1
                    || plan.Item2 == null
                    || plan.Item2.Count < 2
                )
                {
                    claimed.Add(PlanMovement.GetPlannedEndCell(unit, plan.Item1, plan.Item2));
                    continue;
                }

                movers.Add((unit, rosterSlot, plan.Item2));
            }

            // Shorter routes pick first; roster slot breaks ties so the outcome never depends on dictionary order.
            movers.Sort(
                (left, right) =>
                {
                    int lengthComparison = left.route.Count.CompareTo(right.route.Count);
                    return lengthComparison != 0
                        ? lengthComparison
                        : left.rosterSlot.CompareTo(right.rosterSlot);
                }
            );

            List<int> lengths = ResolveUniqueEndCellLengths(
                movers
                    .Select(mover =>
                        (IReadOnlyList<Vector2Int>)
                            mover.route.Select(GridSystem.ConvertToGridCoords).ToList()
                    )
                    .ToList(),
                claimed
            );

            for (int i = 0; i < movers.Count; i++)
            {
                List<Vector3> route = movers[i].route;
                if (lengths[i] >= route.Count)
                    continue;

                Debug.Log(
                    $"[GameLoop] {movers[i].unit.name} stops {route.Count - lengths[i]} cell(s) "
                        + "short of its order: an allied unit already ends the round there."
                );
                route.RemoveRange(lengths[i], route.Count - lengths[i]);
            }
        }
    }

    // DEV: server-only. Accepts paths for any team, sanitizes them as mouse input, and ends planning immediately.
    public void DevSubmitPlansServer(PathsDict rawPaths)
    {
        if (!IsServer)
        {
            Debug.LogWarning("[GameLoop] DevSubmitPlansServer must be called on the server/host.");
            return;
        }

        PathsDict sanitized = new();
        PathsDict submitted = rawPaths ?? new PathsDict();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            // A solo-bot dev run exercises the real bot. Dev input may not replace its orders.
            if (botPlayer != null && teamIndex == botPlayer.TeamIndex)
                continue;

            foreach (var kvp in SanitizePaths(submitted, teamIndex))
                sanitized[kvp.Key] = kvp.Value;
        }

        DevFillStationaryForControlledTeams(sanitized);
        devSubmittedPaths = sanitized;
        devEndPlanningNow = true;
        Debug.Log(
            $"[GameLoop] Dev plans submitted for {devSubmittedPaths.Count} unit(s); ending planning immediately."
        );
    }

    // DEV: server-only. Kicks the connection for real so NGO teardown, the grace hold and the client retry all run.
    public bool DevDropParticipant(int teamIndex)
    {
        if (!IsServer || NetworkManager == null)
        {
            Debug.LogWarning("[GameLoop] DevDropParticipant must be called on the server/host.");
            return false;
        }
        if (matchEnded)
        {
            Debug.LogWarning("[GameLoop] The match has already ended.");
            return false;
        }
        if (!TryGetHumanClientId(teamIndex, out ulong clientId))
        {
            Debug.LogWarning($"[GameLoop] Team {teamIndex} has no human seat to drop.");
            return false;
        }
        if (clientId == NetworkManager.ServerClientId)
        {
            Debug.LogWarning("[GameLoop] The host's own seat has nothing left to rejoin.");
            return false;
        }
        if (!NetworkManager.ConnectedClients.ContainsKey(clientId))
        {
            Debug.LogWarning($"[GameLoop] Client {clientId} is already gone.");
            return false;
        }

        Debug.Log($"[GameLoop] Dev-dropping team {teamIndex} (client {clientId}).");
        NetworkManager.DisconnectClient(clientId);
        return true;
    }

    // DEV: closes an open rejoin window now so the forfeit path resolves immediately.
    public bool DevExpireRejoinGrace()
    {
        if (!IsServer)
        {
            Debug.LogWarning("[GameLoop] DevExpireRejoinGrace must be called on the server/host.");
            return false;
        }

        bool expired = ReconnectGrace.Server.ExpireNow(ReconnectGrace.Now);
        Debug.Log(
            expired
                ? "[GameLoop] Rejoin window pulled to now."
                : "[GameLoop] No rejoin window is open."
        );
        return expired;
    }

    // DEV: one-line reconnect state for DevInput.Dump().
    public string DevDescribeRejoinState()
    {
        double now = ReconnectGrace.Now;
        string hold = IsHoldingForRejoin
            ? $"holding team {rejoinHoldTeamIndex} "
                + $"({ReconnectGrace.Server.RemainingSeconds(now):0.#}s left)"
            : "not holding";
        return $"{hold}; seats: {ReconnectGrace.Server.Describe(now)}";
    }

    // DEV: the server's smoke footprint next to the local mirror; server=n client=0 means a missing resend.
    public string DevDescribeSmokeModel()
    {
        return $"smoke server={activeSmokeCells.Count} [{DevDescribeCells(activeSmokeCells)}] "
            + $"client={clientSmokeCells.Count} [{DevDescribeCells(clientSmokeCells)}]";
    }

    // DEV: the open dodge window as the server sees it, next to what this peer was handed.
    public string DevDescribeDodgeWindow()
    {
        double remaining =
            NetworkManager != null && dodgeWindowEndTime > 0d
                ? dodgeWindowEndTime - NetworkManager.ServerTime.Time
                : 0d;
        string alerted =
            dodgeAlerted == null
                ? "none"
                : string.Join(
                    ",",
                    dodgeAlerted
                        .OrderBy(entry => entry.Key)
                        .Select(entry => $"team{entry.Key}x{entry.Value.Count}")
                );
        string answered =
            dodgeResponsesReceived.Count == 0
                ? "none"
                : string.Join(",", dodgeResponsesReceived.OrderBy(teamIndex => teamIndex));
        bool prompt = PlanMovement.Instance != null && PlanMovement.Instance.CanEditPlan;
        return $"dodge: alerted={alerted} answered={answered} remaining={remaining:0.#}s "
            + $"serverTelegraphs={activeTelegraphs.Count} "
            + $"localTelegraphs={clientTelegraphs.Count} prompt={(prompt ? "live" : "no")}";
    }

    // DEV: re-issuing restarts each prompted client's planning session, so extend before anybody draws a dive.
    public bool DevExtendDodgeWindow(float extraSeconds)
    {
        if (!IsServer || NetworkManager == null)
        {
            Debug.LogWarning("[GameLoop] DevExtendDodgeWindow must be called on the server/host.");
            return false;
        }
        if (dodgeAlerted == null || dodgeWindowEndTime <= 0d)
        {
            Debug.LogWarning("[GameLoop] No dodge window is open.");
            return false;
        }

        dodgeWindowEndTime += Mathf.Max(0f, extraSeconds);
        foreach (var teamEntry in dodgeAlerted)
        {
            if (
                dodgeResponsesReceived.Contains(teamEntry.Key)
                || !TryGetHumanClientId(teamEntry.Key, out ulong clientId)
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
            )
            {
                continue;
            }

            NetworkObjectReference[] refs = teamEntry
                .Value.Select(unit => unit != null ? unit.GetComponent<NetworkObject>() : null)
                .Where(netObj => netObj != null && netObj.IsSpawned)
                .Select(netObj => (NetworkObjectReference)netObj)
                .ToArray();
            if (refs.Length == 0)
                continue;

            StartDodgePlanningClientRpc(
                dodgeWindowEndTime,
                refs,
                maxDiveRangeThisRound,
                NetworkHelper.ToClient(clientId)
            );
        }

        Debug.Log(
            "[GameLoop] Dodge window extended to "
                + $"{dodgeWindowEndTime - NetworkManager.ServerTime.Time:0.#}s remaining."
        );
        return true;
    }

    private static string DevDescribeCells(IEnumerable<Vector2Int> cells)
    {
        return string.Join(
            ",",
            cells
                .OrderBy(cell => cell.y)
                .ThenBy(cell => cell.x)
                .Select(cell => $"{cell.x}:{cell.y}")
        );
    }

    // DEV: gives every agent-controlled living unit a deterministic stay-put fallback.
    void DevFillStationaryForControlledTeams(PathsDict dict)
    {
        foreach (var kvp in allTeamUnitObjects)
        {
            if (botPlayer != null && kvp.Key == botPlayer.TeamIndex)
                continue;

            foreach (GameObject unit in kvp.Value)
            {
                if (unit == null || !unit.activeSelf || dict.ContainsKey(unit))
                    continue;
                dict[unit] = (false, new List<Vector3> { GridSystem.GetNearestGridCell(unit) });
            }
        }
    }

    void ExecuteMoves(PathsDict paths)
    {
        foreach (var team in teamNames)
        {
            foreach (GameObject unit in GameObject.FindGameObjectsWithTag(team))
            {
                List<Vector3> movementPath = new();

                if (paths.ContainsKey(unit))
                {
                    // Ability units stay put; their Ability coroutine owns any repositioning (e.g. Pogo's jump).
                    movementPath = paths[unit].Item1
                        ? new List<Vector3> { paths[unit].Item2[0] }
                        : new List<Vector3>(paths[unit].Item2);
                }

                bool isDiving = diveUnitsThisRound.Contains(unit);
                Movement movement = unit.GetComponent<Movement>();
                movement.StartMovement(movementPath, isDiving);

                // Movement.MoveToCells skips its end-of-move restart for this case. Never for a dive: that would undercut
                // the dodge recovery window.
                if (!isDiving && movement.CanShootWhileMoving)
                {
                    Shooting shooting = unit.GetComponent<Shooting>();
                    if (shooting != null)
                        shooting.StartShooting();
                }
            }
        }
        diveUnitsThisRound.Clear();
    }

    // === BATTLE REPORT RECORDING (server) ===

    // Called on the first recorded round: units and their Health only exist after StartGame.
    private void EnsureBattleReportStarted()
    {
        if (battleReport != null)
            return;

        battleReport = new BattleReport { gameMode = Options.gameMode };

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            int[] roster = GetConfiguredRoster(teamIndex);
            GameObject[] units = GetTeamUnits(teamIndex);

            for (int slot = 0; slot < units.Length; slot++)
            {
                Health health = units[slot] != null ? units[slot].GetComponent<Health>() : null;
                battleReport.crew.Add(
                    new BattleReportCrewMember
                    {
                        teamIndex = teamIndex,
                        rosterSlot = slot,
                        catalogIndex =
                            roster != null && slot < roster.Length ? roster[slot] : -1,
                        maxHealth = health != null ? Mathf.CeilToInt(health.MaxHealth) : 0,
                    }
                );
            }
        }
    }

    // Must run after the dodge window folds dives into paths and before ExecuteMoves clears diveUnitsThisRound.
    private void RecordBattleReportPlans(PathsDict paths)
    {
        if (!IsServer)
            return;

        EnsureBattleReportStarted();
        if (battleReport.rounds.Count >= BattleReport.MaxRecordedRounds)
        {
            openReportRound = null;
            return;
        }

        BattleReportRound round = new() { roundNumber = roundNumber };

        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            GameObject[] units = GetTeamUnits(teamIndex);
            for (int slot = 0; slot < units.Length; slot++)
            {
                GameObject unit = units[slot];
                BattleReportEntry entry = new()
                {
                    teamIndex = teamIndex,
                    rosterSlot = slot,
                    path = new List<Vector2Int>(),
                };

                if (!IsLivingUnit(unit))
                {
                    entry.order = BattleReportOrder.Eliminated;
                    round.entries.Add(entry);
                    continue;
                }

                entry.startCell = GridSystem.ConvertToGridCoords(unit.transform.position);
                entry.endCell = entry.startCell;
                entry.aliveAtRoundEnd = true;

                bool hasPlan = paths != null && paths.TryGetValue(unit, out var plan);
                (bool isAbility, List<Vector3> route) = hasPlan ? paths[unit] : (false, null);
                List<Vector2Int> cells = ToGridPath(route);

                if (diveUnitsThisRound.Contains(unit))
                {
                    entry.order = BattleReportOrder.Dodge;
                    entry.path = cells;
                }
                else if (isAbility)
                {
                    entry.order = BattleReportOrder.Ability;
                    if (cells.Count >= 2)
                    {
                        entry.hasAbilityTarget = true;
                        entry.abilityTarget = cells[^1];
                    }
                }
                else if (cells.Count >= 2)
                {
                    entry.order = BattleReportOrder.Move;
                    entry.path = cells;
                }
                else
                {
                    entry.order = BattleReportOrder.Held;
                }

                round.entries.Add(entry);
            }
        }

        battleReport.rounds.Add(round);
        openReportRound = round;
    }

    private static List<Vector2Int> ToGridPath(List<Vector3> route)
    {
        List<Vector2Int> cells = new();
        if (route == null)
            return cells;

        foreach (Vector3 position in route)
        {
            Vector2Int cell = GridSystem.ConvertToGridCoords(position);
            if (cells.Count == 0 || cells[^1] != cell)
                cells.Add(cell);
        }

        return cells;
    }

    // Idempotent: a match can finish mid-execution and both paths record the final round.
    private void RecordBattleReportOutcomes()
    {
        if (!IsServer || openReportRound == null)
            return;

        BattleReportRound round = openReportRound;
        openReportRound = null;

        for (int i = 0; i < round.entries.Count; i++)
        {
            BattleReportEntry entry = round.entries[i];
            if (entry.order == BattleReportOrder.Eliminated)
                continue;

            GameObject[] units = GetTeamUnits(entry.teamIndex);
            GameObject unit =
                entry.rosterSlot >= 0 && entry.rosterSlot < units.Length
                    ? units[entry.rosterSlot]
                    : null;
            Health health = unit != null ? unit.GetComponent<Health>() : null;

            entry.aliveAtRoundEnd = IsLivingUnit(unit);
            entry.diedThisRound = !entry.aliveAtRoundEnd;
            entry.healthAtRoundEnd =
                health != null ? Mathf.Max(0, Mathf.CeilToInt(health.CurrentHealth)) : 0;
            if (unit != null)
                entry.endCell = GridSystem.ConvertToGridCoords(unit.transform.position);

            round.entries[i] = entry;
        }
    }

    // Separate from RecordBattleReportOutcomes because the hill is scored after outcomes settle.
    private void RecordBattleReportHill(HillControlState state)
    {
        if (!IsServer || battleReport == null || battleReport.rounds.Count == 0)
            return;

        BattleReportRound round = battleReport.rounds[^1];
        round.hillControllerTeamIndex = state.ControllingTeamIndex;
        round.hillStreak = state.Streak;
        round.hillContested = state.Status == HillControlStatus.Contested;
    }

    [ClientRpc]
    private void SendBattleReportClientRpc(BattleReport report)
    {
        LastBattleReport = report;
    }

    // === REPLAY BRANCHES (local host) ===

    // Branches only run where nobody else can see the board: a bot match, or a host the opponent has left.
    private bool branchControl;
    private bool branchExecuting;
    private int branchPlanningRound = -1;
    private int branchPlanningToken;
    private Coroutine branchCoroutine;
    private readonly Dictionary<GameObject, int> replayStartCooldowns = new();

    public static bool BranchControlActive => Instance != null && Instance.branchControl;
    public bool IsBranchExecuting => branchExecuting;

    public int BranchPlanningRound => branchPlanningRound;

    private bool DesignerControlsBothCrews => sandboxDirector != null || branchControl;

    private bool rematchClosed;

    public void NotifyRecapStarted()
    {
        if (Options.IsBotMatch || !IsSpawned)
            return;
        RecapStartedServerRpc();
    }

    [ServerRpc(RequireOwnership = false)]
    private void RecapStartedServerRpc()
    {
        rematchClosed = true;
        playAgain.Clear();
        RematchClosedClientRpc();
    }

    [ClientRpc]
    private void RematchClosedClientRpc()
    {
        rematchClosed = true;
        GameHUDController.Instance?.SetResultButtonsEnabled(false, true);
    }

    public bool CanBranch =>
        IsServer
        && IsClient
        && Options.IsBotMatch
        && LastMatchResult.HasValue
        && NetworkManager != null
        && NetworkManager.ConnectedClientsIds.Count == 1;

    private bool leavingForReplayCopy;

    // Escort is excluded: its legs rebuild the board between rounds, which one recorded line cannot restore.
    public bool CanCopyForBranch =>
        IsClient
        && !Options.IsBotMatch
        && !Options.IsEscort
        && LastMatchResult.HasValue
        && !leavingForReplayCopy
        && LocalTeamIndex >= 0
        && Replays.Count > 0
        && !Replays.IsAssembling;

    // resumeRound -1 reopens on the results.
    public void LeaveForReplayCopy(int resumeRound, float resumeTime)
    {
        if (!CanCopyForBranch)
            return;

        leavingForReplayCopy = true;
        disconnectRecoveryStarted = true;
        List<ReplayRound> line = new();
        foreach (int number in Replays.RoundNumbers)
        {
            if (Replays.TryGet(number, out ReplayRound round))
                line.Add(round);
        }
        ReplayCopySession.Begin(
            line,
            Options,
            LastMatchResult.Value,
            LocalTeamIndex,
            replicatedHillControl.Value,
            resumeRound,
            resumeTime
        );
        ReconnectSession.Clear();
        StartCoroutine(LoadReplayCopyAfterShutdown());
    }

    private IEnumerator LoadReplayCopyAfterShutdown()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress)
        {
            if (manager.IsServer)
                NetworkHelper.CleanupAllNetworkObjects();
            manager.Shutdown();
        }
        while (manager != null && (manager.IsListening || manager.ShutdownInProgress))
            yield return null;

        ResetMatchState();
        SceneManager.LoadScene("JoinGame");
    }

    private IEnumerator StandUpReplayCopy()
    {
        yield return null;
        foreach (ReplayRound round in ReplayCopySession.Rounds)
            Replays.Store(round);

        matchEnded = true;
        rematchClosed = true;
        currentPhase = Phase.Idle;
        LastMatchResult = ReplayCopySession.Result;
        if (Replays.TryGet(Replays.LatestRoundNumber, out ReplayRound last))
        {
            roundNumber = last.roundNumber;
            RestoreBoardFrom(last, true);
        }
        if (Options.IsKingOfTheHill)
            replicatedHillControl.Value = ReplayCopySession.FinalHill;
        SetCardsInteractableClientRpc(false);
        EndGameClientRpc(ReplayCopySession.Result);
        RematchClosedClientRpc();

        yield return null;
        int resumeRound = ReplayCopySession.ResumeRound;
        if (resumeRound >= 0)
            GetComponent<ReplayViewer>()?.OpenPostMatchAt(resumeRound, ReplayCopySession.ResumeTime);
    }

    public void BeginBranchPlanning(int roundNumber)
    {
        if (!CanBranch || branchExecuting)
            return;

        CancelBranchPlanning();
        Replays.TryGet(roundNumber, out ReplayRound opening);
        branchCoroutine = StartCoroutine(RunBranchRound(roundNumber, opening, ++branchPlanningToken));
    }

    public void CancelBranchPlanning()
    {
        if (branchExecuting || branchPlanningRound < 0)
            return;

        branchPlanningToken++;
        if (branchCoroutine != null)
            StopCoroutine(branchCoroutine);
        branchCoroutine = null;
        branchPlanningRound = -1;
        planningChangesOpen = false;
        currentPhase = Phase.Idle;
        FinishPlanningClientRpc();
        SetCardsInteractableClientRpc(false);
        GameHUDController.Instance?.HidePlanningCommit();
    }

    public void EndBranching()
    {
        CancelBranchPlanning();
        if (!branchControl)
            return;
        branchControl = false;
        matchEnded = true;
        currentPhase = Phase.Idle;
        BotFrozenUnits.SetTeamFrozen(OpponentTeamIndex, false);
        Replays.ClearBranch();
        GameHUDController.Instance?.SuppressTimer(false);
    }

    private IEnumerator RunBranchRound(int number, ReplayRound opening, int token)
    {
        branchPlanningRound = number;
        if (!branchControl)
        {
            branchControl = true;
            BotFrozenUnits.SetTeamFrozen(OpponentTeamIndex, true);
            GameHUDController.Instance?.SuppressTimer(true);
            GameHUDController.Instance?.EnableSandboxEnemyCardPresses();
        }
        matchEnded = false;

        if (opening != null)
        {
            RestoreBoardFrom(opening);
            yield return null;
            if (token != branchPlanningToken)
                yield break;
        }

        roundNumber = number;
        branchPlanningRound = number;
        resolvingOverlaps = false;
        unitsBeingShoved.Clear();
        returnFireWindowUntil = 0f;
        OrderStillShooting?.Invoke(true);
        submittedTeamPaths.Clear();
        latestTeamPlanVersions.Clear();
        retractedTeamPathFallbacks.Clear();
        dodgeAlertedTeamsThisRound.Clear();
        ClearRoundRecord();
        SandboxSession.ConsumeEnemyPlan();
        SandboxSession.ConsumeEnemyDodge();
        if (opening != null && PlanMovement.Instance != null)
            PlanMovement.Instance.SeedNextPlanning(BuildRecordedOrders(opening));
        currentPhase = Phase.Planning;
        double endTime = NetworkManager.Singleton.ServerTime.Time + SandboxSession.PlanningSeconds;
        planningDeadline = endTime;
        planningChangesOpen = true;
        SetCardsInteractableClientRpc(true);
        setOverlayUITextClientRpc("Planning", MessagePerspective.Friendly);
        StartPlanningClientRpc(endTime, roundNumber);

        double committedAt = -1d;
        while (token == branchPlanningToken)
        {
            double now = NetworkManager.Singleton.ServerTime.Time;
            if (submittedTeamPaths.ContainsKey(HostTeamIndex))
            {
                if (committedAt < 0d)
                    committedAt = now;
                else if (now - committedAt >= planningUndoGraceSeconds)
                    break;
            }
            else
            {
                committedAt = -1d;
            }
            yield return null;
        }
        if (token != branchPlanningToken)
            yield break;

        planningChangesOpen = false;
        SetPlanningCommitLockedForHumanTeams();
        FinishPlanningClientRpc();
        SetCardsInteractableClientRpc(false);
        branchPlanningRound = -1;

        submittedTeamPaths[OpponentTeamIndex] = SanitizePaths(
            SandboxSession.ConsumeEnemyPlan(),
            OpponentTeamIndex
        );
        PathsDict paths = new();
        foreach (PathsDict teamPaths in submittedTeamPaths.OrderBy(entry => entry.Key).Select(entry => entry.Value))
        {
            foreach (var kvp in teamPaths)
                paths[kvp.Key] = kvp.Value;
        }

        Replays.StartBranchAt(number);
        branchExecuting = true;
        yield return ExecuteRoundOrders(paths);
        branchExecuting = false;
        currentPhase = Phase.Idle;
        if (!branchControl)
            yield break;

        AdvanceSmokeDeploymentsForRoundBoundary();
        ClearMoveSpeedBoosts();
        ClearDamageReductions();
        if (Enumerable.Range(0, TeamCount).All(HasLivingTeamUnits))
            branchCoroutine = StartCoroutine(RunBranchRound(number + 1, null, ++branchPlanningToken));
    }

    private void RestoreBoardFrom(ReplayRound opening, bool asItEnded = false)
    {
        Health.SuppressPresentation = true;
        try
        {
            for (int i = 0; i < opening.units.Count; i++)
            {
                ReplayUnit recorded = opening.units[i];
                GameObject[] crew = GetTeamUnits(recorded.teamIndex);
                GameObject unit = recorded.rosterSlot < crew.Length ? crew[recorded.rosterSlot] : null;
                if (unit == null || opening.frames.Count == 0)
                    continue;

                ReplaySample sample = asItEnded ? opening.frames[^1][i] : opening.frames[0][i];
                Health health = unit.GetComponent<Health>();
                bool wasAlive = health != null && health.IsAlive;
                health?.ServerRestoreState(
                    sample.Alive,
                    sample.health,
                    sample.Position,
                    Quaternion.Euler(0f, sample.Yaw, 0f)
                );
                if (!sample.Alive)
                {
                    if (wasAlive)
                        DisableUnitCard(unit);
                    continue;
                }
                if (!wasAlive)
                    SetUnitCardDisabled(unit, false);

                Unit identity = unit.GetComponent<Unit>();
                if (identity != null)
                {
                    identity.ServerRestoreState(asItEnded ? sample.cooldown : recorded.startCooldown);
                    NotifyAbilityCooldownChanged(unit, identity.AbilityCooldownRoundsRemaining);
                }
                unit.GetComponent<Ability>()?.ResetForRespawn();
                NotifyUnitCardStatusChanged(unit);
            }

            // A unit fog hid before it died still carries that hiding, so every restored unit is shown.
            for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
            {
                foreach (GameObject unit in GetTeamUnits(teamIndex))
                {
                    if (IsLivingUnit(unit))
                        SetUnitVisualsLocal(unit, true);
                }
            }

            RestoreCoverAsOf(asItEnded ? opening.roundNumber + 1 : opening.roundNumber);

            ClearActiveSmokeCells();
            smokeDeployments.Clear();
            if (!asItEnded && opening.smokeCells.Count > 0)
            {
                smokeDeployments.Add(new SmokeDeployment(new HashSet<Vector2Int>(opening.smokeCells), 1));
                RebuildActiveSmokeCellsFromDeployments();
                ShowSmokeScreenClientRpc(
                    activeSmokeCells.OrderBy(cell => cell.y).ThenBy(cell => cell.x).Select(gridCoordToWorld).ToArray()
                );
            }

            if (opening.hasHill && !asItEnded)
                replicatedHillControl.Value = opening.hill;
        }
        finally
        {
            Health.SuppressPresentation = false;
        }
    }

    private PathsDict BuildRecordedOrders(ReplayRound round)
    {
        PathsDict orders = new();
        foreach (ReplayPlan plan in round.plans)
        {
            if (plan.unitIndex >= round.units.Count || plan.order.Count == 0)
                continue;
            ReplayUnit recorded = round.units[plan.unitIndex];
            GameObject[] crew = GetTeamUnits(recorded.teamIndex);
            GameObject unit = recorded.rosterSlot < crew.Length ? crew[recorded.rosterSlot] : null;
            if (!IsLivingUnit(unit))
                continue;
            if (plan.orderIsAbility && unit.GetComponent<Unit>()?.CanUseAbility != true)
                continue;

            List<Vector3> order = plan.order
                .Select(cell => new Vector3(cell.x * GridSystem.CellSize, 0f, cell.y * GridSystem.CellSize))
                .ToList();
            orders[unit] = (plan.orderIsAbility, order);
        }
        return orders;
    }

    private void RestoreCoverAsOf(int roundNumber)
    {
        MapDefinition pristine = MapCatalog.ById(Options.mapId);
        if (pristine == null)
            return;

        HashSet<Vector2Int> destroyed = new();
        foreach (int number in Replays.RoundNumbers)
        {
            if (number >= roundNumber || !Replays.TryGet(number, out ReplayRound earlier))
                continue;
            foreach (ReplayEvent replayEvent in earlier.events)
            {
                if (replayEvent.kind == ReplayEventKind.WallDestroyed)
                    destroyed.Add(GridSystem.ConvertToGridCoords(replayEvent.from));
            }
        }

        MapDefinition board = EnsureWallDestructionMap();
        foreach (Vector2Int cell in pristine.Walls)
        {
            bool standing = !destroyed.Contains(cell);
            if (standing)
                board.Walls.Add(cell);
            else
                board.Walls.Remove(cell);
            if (TryGetWallInstance(cell, out GameObject wall) && wall.activeSelf != standing)
            {
                wall.SetActive(standing);
                RefreshWallCornerPlugsAround(cell);
            }
        }
        serverFogDirty = true;
    }

    // === REPLAY RECORDING (server) ===

    private const int MaxReplayFrames = 600;

    public ReplayArchive Replays { get; } = new();

    private readonly List<ReplayRound> recordedReplayRounds = new();
    private readonly List<GameObject> replayUnitObjects = new();
    private readonly HashSet<Vector2Int>[] replayVisibleCells = new HashSet<Vector2Int>[TeamCount];
    private ReplayRound recordingReplayRound;
    private float replayRoundStartTime;
    private Coroutine replayFrameCoroutine;

    // Shares its moment with RecordBattleReportPlans: dives are still distinguishable from moves here.
    private void BeginReplayRound(
        PathsDict paths,
        List<(GameObject unit, Vector3 square, UnitData data)> activations,
        PathsDict committedOrders
    )
    {
        recordingReplayRound = null;
        if (!IsServer || recordedReplayRounds.Count >= BattleReport.MaxRecordedRounds)
            return;

        ReplayRound round = new() { roundNumber = roundNumber };
        round.smokeCells.AddRange(ActiveSmokeCells);
        replayUnitObjects.Clear();
        openReplayTracks.Clear();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            GameObject[] units = GetTeamUnits(teamIndex);
            for (int slot = 0; slot < units.Length; slot++)
            {
                if (units[slot] == null)
                    continue;

                Health health = units[slot].GetComponent<Health>();
                UnitData fielded = units[slot].GetComponent<Movement>()?.unitData;
                round.units.Add(
                    new ReplayUnit
                    {
                        teamIndex = (byte)teamIndex,
                        rosterSlot = (byte)slot,
                        catalogIndex = (sbyte)(
                            fielded != null && allUnits != null ? allUnits.units.IndexOf(fielded) : -1
                        ),
                        maxHealth = (ushort)(
                            health != null ? Mathf.CeilToInt(health.MaxHealth) : 0
                        ),
                        startCooldown = (byte)Mathf.Clamp(
                            replayStartCooldowns.TryGetValue(units[slot], out int carried) ? carried : 0,
                            0,
                            byte.MaxValue
                        ),
                    }
                );
                replayUnitObjects.Add(units[slot]);
            }
        }

        for (int i = 0; i < replayUnitObjects.Count; i++)
        {
            GameObject unit = replayUnitObjects[i];
            ReplayPlan plan = new() { unitIndex = (byte)i };
            if (!IsLivingUnit(unit))
            {
                plan.kind = ReplayPlanKind.Eliminated;
                round.plans.Add(plan);
                continue;
            }

            (bool isAbility, List<Vector3> route) =
                paths != null && paths.TryGetValue(unit, out var committed)
                    ? committed
                    : (false, null);
            plan.route = ToGridPath(route);
            if (committedOrders.TryGetValue(unit, out var ordered) && ordered.Item2.Count > 0)
            {
                plan.orderIsAbility = ordered.Item1;
                plan.order = ordered.Item1
                    ? ordered.Item2.Select(GridSystem.ConvertToGridCoords).ToList()
                    : ToGridPath(ordered.Item2);
            }
            if (diveUnitsThisRound.Contains(unit))
                plan.kind = ReplayPlanKind.Dodge;
            else if (isAbility)
                plan.kind = ReplayPlanKind.Ability;
            else
                plan.kind = plan.route.Count >= 2 ? ReplayPlanKind.Move : ReplayPlanKind.Held;

            if (plan.kind == ReplayPlanKind.Ability)
            {
                int activation = activations.FindIndex(candidate => candidate.unit == unit);
                if (activation < 0)
                    plan.kind = ReplayPlanKind.Held;
                else
                    DescribeReplayAbility(
                        plan,
                        unit,
                        activations[activation].square,
                        activations[activation].data
                    );
            }
            round.plans.Add(plan);
        }

        recordingReplayRound = round;
        replayRoundStartTime = Time.time;
        if (Options.IsKingOfTheHill)
        {
            round.hasHill = true;
            round.hill = replicatedHillControl.Value;
        }
        CaptureReplayFrame();
        foreach (GameObject unit in replayUnitObjects)
        {
            AnimationHandler rig = unit != null ? unit.GetComponent<AnimationHandler>() : null;
            if (rig != null && IsLivingUnit(unit))
                RecordReplayAnimation(unit, rig.HeldState, false);
        }
        if (replayFrameCoroutine != null)
            StopCoroutine(replayFrameCoroutine);
        replayFrameCoroutine = StartCoroutine(RecordReplayFrames());
    }

    // Taken before this round's casts spend their charge.
    private void CaptureReplayStartCooldowns()
    {
        replayStartCooldowns.Clear();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            foreach (GameObject unit in GetTeamUnits(teamIndex))
            {
                Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
                if (identity != null)
                    replayStartCooldowns[unit] = identity.AbilityCooldownRoundsRemaining;
            }
        }
    }

    // Resolved exactly as the dodge telegraph resolves it.
    private static void DescribeReplayAbility(
        ReplayPlan plan,
        GameObject unit,
        Vector3 square,
        UnitData data
    )
    {
        bool isCone = unit.GetComponent<SuppressingFire>() != null;
        Vector3 effectSquare = ResolveAbilityEffectSquare(unit, square, data);
        if (isCone)
            effectSquare = SuppressingFire.ResolveConeAimPoint(unit, square);
        else if (data.responseDistLine)
            effectSquare = ResolveLineAbilityEndpoint(unit, square);

        plan.abilityOrigin = unit.transform.position;
        plan.abilitySquare = effectSquare;
        plan.abilityRadiusCells = isCone ? data.bulletRange : data.abilityRadius;
        plan.abilityLine = data.responseDistLine && !isCone;
        plan.abilityCone = isCone;
        plan.abilitySmoke = unit.GetComponent<Smoke>() != null;
        plan.abilityShield = unit.GetComponent<ShieldStance>() != null;
        plan.abilityPicked = square;
        plan.abilityConeHalfSpread = isCone ? SuppressingFire.BarrageSpreadDegrees : 0f;

        Ability ability = unit.GetComponent<Ability>();
        if (ability == null)
            return;
        AbilityPathKind pathKind = ability.BuildPlannedPath(square, data, telegraphPathPoints);
        if (pathKind == AbilityPathKind.None || telegraphPathPoints.Count < 2)
            return;
        plan.abilityPathKind = pathKind;
        plan.abilityPath.AddRange(telegraphPathPoints);
    }

    private IEnumerator RecordReplayFrames()
    {
        while (recordingReplayRound != null)
        {
            yield return new WaitForSeconds(ReplayRound.FrameInterval);
            if (recordingReplayRound == null || recordingReplayRound.frames.Count >= MaxReplayFrames)
                yield break;
            CaptureReplayFrame();
        }
    }

    private void CaptureReplayFrame()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
            replayVisibleCells[teamIndex] = FogOfWarEnabled
                ? ComputeVisibleCellsForTeam(teamIndex)
                : null;

        ReplaySample[] frame = new ReplaySample[replayUnitObjects.Count];
        for (int i = 0; i < replayUnitObjects.Count; i++)
        {
            GameObject unit = replayUnitObjects[i];
            if (unit == null)
            {
                frame[i] = recordingReplayRound.frames.Count > 0
                    ? recordingReplayRound.frames[^1][i]
                    : default;
                continue;
            }

            Health health = unit.GetComponent<Health>();
            ReplaySample sample = ReplaySample.Capture(
                unit.transform.position,
                unit.transform.eulerAngles.y,
                health != null ? health.CurrentHealth : 0f,
                IsLivingUnit(unit)
            );
            int ownTeam = recordingReplayRound.units[i].teamIndex;
            for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
            {
                if (teamIndex == ownTeam || IsSeenForReplay(teamIndex, unit, unit.transform.position))
                    sample.flags |= ReplaySample.SeenBy(teamIndex);
            }
            CaptureReplayStatus(unit, ref sample);
            frame[i] = sample;
        }
        recordingReplayRound.frames.Add(frame);
        SampleReplayTracks(false);
    }

    private void CaptureReplayStatus(GameObject unit, ref ReplaySample sample)
    {
        Unit identity = unit.GetComponent<Unit>();
        Movement movement = unit.GetComponent<Movement>();
        Health health = unit.GetComponent<Health>();
        ShieldStance stance = unit.GetComponent<ShieldStance>();
        Shooting shooting = unit.GetComponent<Shooting>();

        if (identity != null && identity.IsStunned)
            sample.status |= ReplayStatus.Stunned;
        if (movement != null && movement.IsRecoveringFromDive)
            sample.status |= ReplayStatus.DiveRecovering;
        if (movement != null && movement.HasSpeedBoostPresentation)
            sample.status |= ReplayStatus.SpeedBoost;
        if (health != null && health.HasDamageReduction)
            sample.status |= ReplayStatus.Guarded;
        if (stance != null && stance.IsShieldRaised)
        {
            sample.status |= ReplayStatus.ShieldUp;
            sample.shieldDirection = ReplaySample.PackDirection(stance.ShieldDirection);
        }
        if (identity != null)
            sample.cooldown = (byte)Mathf.Clamp(identity.AbilityCooldownRoundsRemaining, 0, byte.MaxValue);

        TargetLockState targetLock = shooting != null ? shooting.CurrentTargetLock : default;
        if (targetLock.Active)
        {
            int target = replayUnitObjects.FindIndex(candidate =>
                candidate != null
                && candidate.GetComponent<NetworkObject>()?.NetworkObjectId == targetLock.TargetObjectId
            );
            if (target >= 0)
            {
                sample.status |= ReplayStatus.Locking;
                sample.lockTarget = (byte)(target + 1);
            }
        }
    }

    public void RecordReplayAnimation(GameObject unit, string state, bool oneShot)
    {
        ReplayRound round = recordingReplayRound;
        if (!IsServer || round == null || string.IsNullOrEmpty(state))
            return;

        int index = round.animationNames.IndexOf(state);
        if (index < 0)
        {
            round.animationNames.Add(state);
            index = round.animationNames.Count - 1;
        }
        int recorded = RecordReplayEvent(
            ReplayEventKind.Animation,
            unit,
            unit.transform.position,
            unit.transform.position,
            ReplayFxCue.None,
            index
        );
        if (recorded >= 0 && oneShot)
        {
            ReplayEvent replayEvent = round.events[recorded];
            replayEvent.detail = ReplayDetail.OneShotAnimation;
            round.events[recorded] = replayEvent;
        }
    }

    // Recorded per hit, since 10 Hz health samples would merge neighbouring hits.
    public void RecordReplayDamage(GameObject victim, float amount, bool crit, bool lethal, Vector3 source)
    {
        int recorded = RecordReplayEvent(
            ReplayEventKind.Damage,
            victim,
            victim.transform.position,
            source,
            ReplayFxCue.None,
            amount
        );
        if (recorded < 0)
            return;
        ReplayEvent replayEvent = recordingReplayRound.events[recorded];
        replayEvent.detail = (byte)(
            (crit ? ReplayDetail.CritHit : 0) | (lethal ? ReplayDetail.LethalHit : 0)
        );
        recordingReplayRound.events[recorded] = replayEvent;
    }

    private bool IsSeenForReplay(int teamIndex, GameObject unit, Vector3 position)
    {
        return IsTargetObservable(
            FogOfWarEnabled,
            replayVisibleCells[teamIndex],
            GridSystem.ConvertToGridCoords(position),
            IsCastVisible(unit) || (unit != null && IsForceRevealedToTeam(unit, teamIndex))
        );
    }

    // Server-only. Tagged with who could see it, so a hidden shooter's tracer is not handed to the crew it was hidden from.
    public int RecordReplayEvent(
        ReplayEventKind kind,
        GameObject actor,
        Vector3 from,
        Vector3 to,
        ReplayFxCue cue = ReplayFxCue.None,
        float value = 0f
    )
    {
        ReplayRound round = recordingReplayRound;
        if (!IsServer || round == null || round.events.Count >= ReplayRound.MaxEvents)
            return -1;

        int unitIndex = actor != null ? replayUnitObjects.IndexOf(actor) : -1;
        bool unowned = kind == ReplayEventKind.WallDestroyed || (kind == ReplayEventKind.Fx && actor == null);
        if (!unowned && unitIndex < 0)
            return -1;

        ReplaySampleFlags seenBy = ReplaySampleFlags.None;
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            bool own = unitIndex >= 0 && round.units[unitIndex].teamIndex == teamIndex;
            if (
                own
                || kind == ReplayEventKind.WallDestroyed
                || cue == ReplayFxCue.CameraShake
                || IsSeenForReplay(teamIndex, actor, from)
                || IsSeenForReplay(teamIndex, null, to)
            )
            {
                seenBy |= ReplaySample.SeenBy(teamIndex);
            }
        }

        round.events.Add(
            new ReplayEvent
            {
                timeCentiseconds = ReplayNow(),
                kind = kind,
                unitIndex = unitIndex >= 0 ? (byte)unitIndex : ReplayDetail.NoUnit,
                from = from,
                to = to,
                seenBy = seenBy,
                cue = cue,
                value = value,
            }
        );
        return round.events.Count - 1;
    }

    private ushort ReplayNow() =>
        (ushort)Mathf.Clamp(
            Mathf.RoundToInt((Time.time - replayRoundStartTime) * 100f),
            0,
            ushort.MaxValue
        );

    // Returns the event so a lasting effect (a held beam) can be closed with EndReplayFx.
    public int RecordReplayFx(ReplayFxCue cue, GameObject caster, Vector3 from, Vector3 to, float value = 0f) =>
        RecordReplayEvent(ReplayEventKind.Fx, caster, from, to, cue, value);

    public void EndReplayFx(int eventIndex)
    {
        ReplayRound round = recordingReplayRound;
        if (round == null || eventIndex < 0 || eventIndex >= round.events.Count)
            return;
        ReplayEvent replayEvent = round.events[eventIndex];
        replayEvent.value = Mathf.Max(0f, ReplayNow() / 100f - replayEvent.Time);
        round.events[eventIndex] = replayEvent;
    }

    // === REPLAY TRACKS (server) ===

    private const int MaxReplayTracks = 48;
    private readonly List<(GameObject body, ReplayTrack track)> openReplayTracks = new();

    public void TrackReplaySpawn(GameObject spawned)
    {
        ReplayRound round = recordingReplayRound;
        if (
            !IsServer
            || round == null
            || spawned == null
            || spawned.GetComponent<Unit>() != null
            || round.tracks.Count + openReplayTracks.Count >= MaxReplayTracks
        )
        {
            return;
        }

        NetworkObject networkObject = spawned.GetComponent<NetworkObject>();
        if (networkObject == null)
            return;

        ReplayTrack track = new() { prefabHash = networkObject.PrefabIdHash };
        AddReplayTrackPoint(track, spawned.transform);
        openReplayTracks.Add((spawned, track));
    }

    private void AddReplayTrackPoint(ReplayTrack track, Transform body)
    {
        track.points.Add(
            new ReplayTrackPoint
            {
                timeCentiseconds = ReplayNow(),
                position = body.position,
                euler = body.eulerAngles,
                scale = body.lossyScale.x,
            }
        );
    }

    private void SampleReplayTracks(bool closeAll)
    {
        ReplayRound round = recordingReplayRound;
        if (round == null)
            return;

        for (int i = openReplayTracks.Count - 1; i >= 0; i--)
        {
            (GameObject body, ReplayTrack track) = openReplayTracks[i];
            bool gone = body == null || !body.activeInHierarchy;
            if (!gone)
                AddReplayTrackPoint(track, body.transform);
            if (!gone && !closeAll)
                continue;

            track.endCentiseconds = ReplayNow();
            round.tracks.Add(track);
            openReplayTracks.RemoveAt(i);
        }
    }

    private void RecordReplaySmoke()
    {
        ReplayRound round = recordingReplayRound;
        if (!IsServer || round == null)
            return;

        round.smokeChanges.Add(
            new ReplaySmokeChange
            {
                timeCentiseconds = ReplayNow(),
                cells = activeSmokeCells.OrderBy(cell => cell.y).ThenBy(cell => cell.x).ToList(),
            }
        );
    }

    // Traced against the same colliders the bullet will meet, so a replayed shot never passes through cover.
    public void RecordReplayShot(
        GameObject shooter,
        Vector3 origin,
        Vector3 direction,
        float distance,
        float speed,
        bool pierces = false,
        bool volley = false
    )
    {
        if (!IsServer || recordingReplayRound == null || shooter == null)
            return;

        Vector3 end = origin + direction * distance;
        float nearest = distance;
        foreach (RaycastHit hit in Physics.RaycastAll(origin, direction, distance))
        {
            if (hit.collider == null || hit.transform.IsChildOf(shooter.transform))
                continue;
            bool stops =
                hit.collider.gameObject.layer == LayerMask.NameToLayer("Walls")
                || (!pierces && hit.collider.GetComponentInParent<Unit>() != null);
            if (stops && hit.distance < nearest)
            {
                nearest = hit.distance;
                end = hit.point;
            }
        }

        int recorded = RecordReplayEvent(ReplayEventKind.Shot, shooter, origin, end, ReplayFxCue.None, speed);
        if (recorded < 0)
            return;
        ReplayEvent shot = recordingReplayRound.events[recorded];
        shot.detail = (byte)(
            (volley ? ReplayDetail.VolleyShot : 0) | (pierces ? ReplayDetail.PiercingShot : 0)
        );
        recordingReplayRound.events[recorded] = shot;
    }

    // Idempotent.
    private void EndReplayRound()
    {
        ReplayRound round = recordingReplayRound;
        if (!IsServer || round == null)
            return;

        if (replayFrameCoroutine != null)
        {
            StopCoroutine(replayFrameCoroutine);
            replayFrameCoroutine = null;
        }
        CaptureReplayFrame();
        SampleReplayTracks(true);
        recordingReplayRound = null;

        if (branchExecuting)
        {
            Replays.AddBranchRound(round.FilterForTeam(-1));
            return;
        }

        recordedReplayRounds.Add(round);
        if (!matchEnded)
            DeliverReplayRound(round, null);
    }

    private void DeliverReplayRound(ReplayRound round, ulong? onlyClientId)
    {
        HashSet<ulong> delivered = new();
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            if (
                !TryGetHumanClientId(teamIndex, out ulong clientId)
                || (onlyClientId.HasValue && clientId != onlyClientId.Value)
                || NetworkManager == null
                || !NetworkManager.ConnectedClients.ContainsKey(clientId)
                || !delivered.Add(clientId)
            )
            {
                continue;
            }

            // The sandbox designer commands both crews and has seen every order, so that seat keeps the whole round.
            int viewer = DesignerControlsBothCrews || matchEnded ? -1 : teamIndex;
            SendReplayRound(round.FilterForTeam(viewer), clientId);
        }
    }

    private void SendReplayRound(ReplayRound round, ulong clientId)
    {
        ClientRpcParams target = NetworkHelper.ToClient(clientId);
        ReceiveReplayHeaderClientRpc(round.BuildHeader(), target);
        for (int frame = 0; frame < round.frames.Count; frame += round.FramesPerChunk)
            ReceiveReplayFramesClientRpc(round.BuildFrameChunk(frame), target);
        for (int replayEvent = 0; replayEvent < round.events.Count; replayEvent += ReplayRound.EventsPerChunk)
            ReceiveReplayEventsClientRpc(round.BuildEventChunk(replayEvent), target);
        foreach (ReplayTrack track in round.tracks)
            ReceiveReplayTrackClientRpc(
                new ReplayTrackMessage { roundNumber = round.roundNumber, track = track },
                target
            );
    }

    // One round a frame, so the whole match does not land in the transport's send queue as one burst.
    private IEnumerator RevealReplayRounds()
    {
        foreach (ReplayRound round in recordedReplayRounds.ToArray())
        {
            if (!IsSpawned)
                yield break;
            DeliverReplayRound(round, null);
            yield return null;
        }
    }

    private void ResendReplayRounds(ulong clientId)
    {
        foreach (ReplayRound round in recordedReplayRounds)
            DeliverReplayRound(round, clientId);
    }

    private void ResetReplayRecording()
    {
        recordingReplayRound = null;
        openReplayTracks.Clear();
        recordedReplayRounds.Clear();
        replayUnitObjects.Clear();
        if (replayFrameCoroutine != null)
        {
            StopCoroutine(replayFrameCoroutine);
            replayFrameCoroutine = null;
        }
        Replays.Clear();
        if (IsServer && IsSpawned && NetworkManager != null && NetworkManager.IsListening)
            ClearReplaysClientRpc();
    }

    [ClientRpc]
    private void ClearReplaysClientRpc() => Replays.Clear();

    [ClientRpc]
    private void ReceiveReplayHeaderClientRpc(
        ReplayRoundHeader header,
        ClientRpcParams clientRpcParams = default
    ) => Replays.Receive(header);

    [ClientRpc]
    private void ReceiveReplayFramesClientRpc(
        ReplayFrameChunk chunk,
        ClientRpcParams clientRpcParams = default
    ) => Replays.Receive(chunk);

    [ClientRpc]
    private void ReceiveReplayTrackClientRpc(
        ReplayTrackMessage message,
        ClientRpcParams clientRpcParams = default
    ) => Replays.Receive(message);

    [ClientRpc]
    private void ReceiveReplayEventsClientRpc(
        ReplayEventChunk chunk,
        ClientRpcParams clientRpcParams = default
    ) => Replays.Receive(chunk);

    private static IEnumerable<GameObject> EnumerateLivingUnits()
    {
        for (int teamIndex = 0; teamIndex < TeamCount; teamIndex++)
        {
            foreach (GameObject unit in GetTeamUnits(teamIndex))
            {
                if (unit != null && unit.activeInHierarchy && IsLivingUnit(unit))
                    yield return unit;
            }
        }
    }

    // Taken before execution so the overlap pass knows what each unit held when the round started.
    private static Dictionary<GameObject, Vector2Int> CaptureUnitCells()
    {
        Dictionary<GameObject, Vector2Int> cells = new();
        foreach (GameObject unit in EnumerateLivingUnits())
            cells[unit] = GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
        return cells;
    }

    // Every meeting is settled as it happens, while the rest of the board is still moving.
    IEnumerator ResolveUnitOverlaps(
        PathsDict paths,
        Dictionary<GameObject, Vector2Int> cellsBeforeExecution
    )
    {
        resolvingOverlaps = true;

        // An entry is dropped once its unit stands elsewhere, so holding a cell means having been on it since before the other arrived.
        heldCells.Clear();
        foreach (var startingCell in cellsBeforeExecution)
            heldCells[startingCell.Key] = startingCell.Value;

        CapturePlannedEndCells(paths);
        unitsWithNowhereToGo.Clear();

        while (!matchEnded)
        {
            List<(GameObject unit, Vector2Int cell)> displacements = BuildOverlapDisplacements(
                cellsBeforeExecution
            );
            if (displacements.Count > 0)
            {
                StartCoroutine(ShoveUnitsAside(displacements));
            }
            // Abilities are watched too: a rush holds its caster after landing, and a jump can land after the last walker stopped.
            else if (!CheckStillMoving() && runningAbilities == 0 && unitsBeingShoved.Count == 0)
            {
                break;
            }

            yield return null;
        }

        resolvingOverlaps = false;
    }

    // Casters are left out: where an ability sets its caster down is the ability's business, not a route's.
    private void CapturePlannedEndCells(PathsDict paths)
    {
        plannedEndCells.Clear();
        if (paths == null)
            return;

        foreach (var plan in paths)
        {
            (bool isAbility, List<Vector3> route) = plan.Value;
            if (plan.Key == null || isAbility || route == null || route.Count < 2)
                continue;

            plannedEndCells[plan.Key] = GridSystem.ConvertToGridCoords(route[route.Count - 1]);
        }
    }

    // Walking, a rush, a jump and a shove all count as in transit.
    private bool IsUnitInTransit(GameObject unit)
    {
        if (unitsBeingShoved.ContainsKey(unit))
            return true;

        Movement movement = unit.GetComponent<Movement>();
        return movement != null && movement.moving;
    }

    // The earlier occupant keeps the cell; on a same-frame tie every contender moves off. Units in transit are neither
    // shoved nor shoved into. Cells resolve bottom to top, contenders in team then roster order, so the result is deterministic.
    private List<(GameObject unit, Vector2Int cell)> BuildOverlapDisplacements(
        IReadOnlyDictionary<GameObject, Vector2Int> cellsBeforeExecution
    )
    {
        Dictionary<Vector2Int, List<GameObject>> occupants = new();
        List<Vector2Int> contestedCells = new();
        HashSet<Vector2Int> claimed = new(unitsBeingShoved.Values);
        foreach (GameObject unit in EnumerateLivingUnits())
        {
            Vector2Int cell = GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
            claimed.Add(cell);

            // Standing anywhere other than the cell on record means the unit has left it.
            if (heldCells.TryGetValue(unit, out Vector2Int held) && held != cell)
                heldCells.Remove(unit);

            if (IsUnitInTransit(unit))
            {
                if (plannedEndCells.TryGetValue(unit, out Vector2Int walkingTo))
                    claimed.Add(walkingTo);
                continue;
            }

            if (!occupants.TryGetValue(cell, out List<GameObject> sharing))
                occupants[cell] = sharing = new List<GameObject>();

            sharing.Add(unit);
            if (sharing.Count == 2)
                contestedCells.Add(cell);
        }

        List<(GameObject unit, Vector2Int cell)> displacements = new();
        HashSet<GameObject> movedOn = new();
        HashSet<GameObject> stuck = new();
        contestedCells.Sort(GridSystem.CompareCellsRowMajor);
        foreach (Vector2Int cell in contestedCells)
        {
            List<GameObject> sharing = occupants[cell];
            GameObject holder = sharing.FirstOrDefault(candidate =>
                heldCells.TryGetValue(candidate, out Vector2Int heldCell) && heldCell == cell
            );

            foreach (GameObject unit in sharing)
            {
                if (unit == holder)
                    continue;

                Vector2Int anchor = cell;
                if (
                    cellsBeforeExecution != null
                    && cellsBeforeExecution.TryGetValue(unit, out Vector2Int cellBeforeMove)
                )
                {
                    anchor = cellBeforeMove;
                }

                if (
                    !GridSystem.TryFindDisplacementCell(
                        cell,
                        anchor,
                        claimed,
                        MaxDisplacementSteps,
                        out Vector2Int destination
                    )
                )
                {
                    // Reported once, then reconsidered every frame: the blocker may yet walk on.
                    stuck.Add(unit);
                    if (unitsWithNowhereToGo.Add(unit))
                    {
                        Debug.LogWarning(
                            $"[GameLoop] {unit.name} shares cell ({cell.x},{cell.y}) and has no "
                                + $"free cell within {MaxDisplacementSteps} steps; it stays where "
                                + "it is for now."
                        );
                    }
                    continue;
                }

                claimed.Add(destination);
                movedOn.Add(unit);
                displacements.Add((unit, destination));
            }
        }

        // A unit that lost its cell but had nowhere to go does not hold the cell it is trespassing on.
        foreach (var entry in occupants)
        {
            foreach (GameObject unit in entry.Value)
            {
                if (!movedOn.Contains(unit) && !stuck.Contains(unit))
                    heldCells[unit] = entry.Key;
            }
        }

        // Pruned so a later pile-up is reported afresh.
        unitsWithNowhereToGo.IntersectWith(stuck);

        return displacements;
    }

    // Lets an external knockback (AbilityKnockback) book its destination so the round's completion wait covers its slide.
    public void RegisterUnitBeingShoved(GameObject unit, Vector2Int cell)
    {
        if (unit != null)
            unitsBeingShoved[unit] = cell;
    }

    public void UnregisterUnitBeingShoved(GameObject unit)
    {
        if (unit != null)
            unitsBeingShoved.Remove(unit);
    }

    // Destinations stay booked for the slide so a second meeting can be settled meanwhile.
    IEnumerator ShoveUnitsAside(List<(GameObject unit, Vector2Int cell)> displacements)
    {
        foreach (var (unit, cell) in displacements)
        {
            if (unit != null)
                unitsBeingShoved[unit] = cell;
        }

        yield return StartCoroutine(SlideUnitsToCells(displacements));

        // The cell was kept clear for the whole slide, so the unit now holds it.
        foreach (var (unit, cell) in displacements)
        {
            if (unit == null)
                continue;

            unitsBeingShoved.Remove(unit);
            heldCells[unit] = cell;
        }
    }

    // Slid server-side; clients receive it through the unit transform sync.
    IEnumerator SlideUnitsToCells(List<(GameObject unit, Vector2Int cell)> displacements)
    {
        List<(Transform unitTransform, Vector3 from, Vector3 to)> slides = new();
        foreach (var (unit, cell) in displacements)
        {
            if (unit == null)
                continue;

            Transform unitTransform = unit.transform;
            slides.Add(
                (
                    unitTransform,
                    unitTransform.position,
                    gridCoordToWorld(cell) + Helper.heightOffset(unitTransform)
                )
            );
        }

        if (slides.Count == 0)
            yield break;

        float elapsed = 0f;
        while (elapsed < DisplacementSlideSeconds)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / DisplacementSlideSeconds);
            foreach (var slide in slides)
            {
                if (slide.unitTransform != null)
                    slide.unitTransform.position = Vector3.Lerp(slide.from, slide.to, progress);
            }
            yield return null;
        }

        foreach (var slide in slides)
        {
            if (slide.unitTransform != null)
                slide.unitTransform.position = slide.to;
        }

        // Units move by Transform and shooting casts against colliders, so sync before the next shots.
        Physics.SyncTransforms();
    }

    public void SetGroupLayerGlobal(GameObject obj, int layer)
    {
        SetGroupLayer(obj, layer);
        var netObj = obj != null ? obj.GetComponent<NetworkObject>() : null;
        if (netObj != null)
        {
            NetworkObjectReference objRef = netObj;
            SetGroupLayerClientRpc(objRef, layer);
        }
    }

    [ClientRpc]
    public void SetGroupLayerClientRpc(NetworkObjectReference objRef, int layer)
    {
        if (IsServer)
            return;
        if (objRef.TryGet(out NetworkObject networkObject))
        {
            SetGroupLayer(networkObject.gameObject, layer);
        }
    }

    public static void SetGroupLayer(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform)
        {
            SetGroupLayer(child.gameObject, layer);
        }
    }

    bool CheckStillMoving()
    {
        foreach (var team in teamNames)
        {
            foreach (GameObject unit in GameObject.FindGameObjectsWithTag(team))
            {
                if (unit.GetComponent<Movement>().moving == true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    bool CheckStillShooting()
    {
        foreach (var team in teamNames)
        {
            foreach (GameObject unit in GameObject.FindGameObjectsWithTag(team))
            {
                if (unit.GetComponent<Shooting>().stillShooting == true)
                    return true;
            }
        }

        return false;
    }

    [ClientRpc]
    public void setOverlayUITextClientRpc(
        string message,
        MessagePerspective perspective,
        ClientRpcParams clientRpcParams = default
    )
    {
        GameHUDController.Instance?.HideDeployment();
        GameHUDController.Instance?.SetPhase(message, perspective);
        GameHUDController.Instance?.Flash(perspective, 0.35f);
    }

    public Color GetTeamColor(string team)
    {
        if (!teamNames.Contains(team))
        {
            Debug.LogWarning(
                $"[GameLoop] Team '{team}' not found in teams list, falling back to executingMoves color"
            );
            return executingMoves;
        }
        return TeamPalette.ForTeamIndex(teamNames.IndexOf(team));
    }

    // Team colours are viewer-relative (own crew blue, enemy red); anything coloured by team must agree.
    public static Color FriendlyTeamColor => TeamPalette.Friendly;
    public static Color EnemyTeamColor => TeamPalette.Enemy;

    public static bool IsTeamFriendlyToLocalPlayer(int teamIndex)
    {
        return Instance != null && teamIndex >= 0 && teamIndex == Instance.LocalTeamIndex;
    }

    public static Color GetTeamColorForViewer(int teamIndex)
    {
        return TeamPalette.ForViewer(IsTeamFriendlyToLocalPlayer(teamIndex));
    }

    public Material GetTeamMaterial(string team)
    {
        if (!teamNames.Contains(team))
        {
            Debug.LogWarning(
                $"[GameLoop] Team '{team}' not found in teams list, falling back to null material"
            );
            return null;
        }
        return teamMaterials[teamNames.IndexOf(team)];
    }

    public static string GetEnemyTeam(string team)
    {
        int teamIndex = GetTeamIndex(team);
        if (teamIndex < 0)
        {
            Debug.LogWarning(
                $"[GameLoop] Team '{team}' not found in teams list, cannot determine enemy team, falling back to null"
            );
            return null;
        }
        return GetTeamName(GetEnemyTeamIndex(teamIndex));
    }

    public static int GetTeamIndex(string team)
    {
        return string.IsNullOrEmpty(team) ? -1 : teamNames.IndexOf(team);
    }

    public static int GetTeamIndex(GameObject unit)
    {
        return unit != null && unit.TryGetComponent(out Unit identity) ? identity.TeamIndex : -1;
    }

    public static string GetTeamName(int teamIndex)
    {
        return teamIndex >= 0 && teamIndex < teamNames.Count ? teamNames[teamIndex] : null;
    }

    public static int GetEnemyTeamIndex(int teamIndex)
    {
        return teamIndex switch
        {
            HostTeamIndex => OpponentTeamIndex,
            OpponentTeamIndex => HostTeamIndex,
            _ => -1,
        };
    }

    public static int teamSize(string team)
    {
        return GameObject.FindGameObjectsWithTag(team).Length;
    }

    public static int teamSize(int teamIndex)
    {
        string team = GetTeamName(teamIndex);
        return team == null ? 0 : teamSize(team);
    }

    public static bool HasLivingTeamUnits(int teamIndex)
    {
        return GetTeamUnits(teamIndex).Any(IsLivingUnit);
    }

    public static Vector3 gridCoordToWorld(Vector2Int coords)
    {
        return new Vector3(
            gridBounds.xMin + coords.x * cellSize,
            0,
            gridBounds.yMin + coords.y * cellSize
        );
    }
}
