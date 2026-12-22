using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Netcode;
using UnityEngine;

// Dev-only no-mouse API for execute_code. Runs server-side and is inert unless GameLoop.devMode.
// Dev-mode planning and dodge windows wait indefinitely until SubmitPlans() / SubmitDodge().
public static class DevInput
{
    // Queued plans for the next SubmitPlans(): unit -> (useAbility, world-space path incl. start).
    private static readonly Dictionary<GameObject, (bool ability, List<Vector3> path)> pending =
        new();

    // ---- Match / mode control -------------------------------------------------------------

    public static void StartMatch(float speed = -1f)
    {
        StartConfiguredMatch(GameMode.Elimination, OpponentType.Player, speed, true);
    }

    public static void StartBotMatch(float speed = -1f, bool fogOfWar = true)
    {
        StartConfiguredMatch(GameMode.Elimination, OpponentType.AI, speed, fogOfWar);
    }

    public static void StartKingOfTheHillMatch(
        float speed = -1f,
        bool botOpponent = false,
        bool fogOfWar = true
    )
    {
        StartConfiguredMatch(
            GameMode.KingOfTheHill,
            botOpponent ? OpponentType.AI : OpponentType.Player,
            speed,
            fogOfWar
        );
    }

    // Leg 1's escort is random; pass firstEscortTeamIndex for a repeatable deployment.
    public static void StartEscortMatch(
        float speed = -1f,
        bool botOpponent = false,
        bool fogOfWar = true,
        int firstEscortTeamIndex = -1
    )
    {
        EscortSeries.End();
        if (firstEscortTeamIndex >= 0)
            EscortSeries.Begin(firstEscortTeamIndex);
        StartConfiguredMatch(
            GameMode.EscortThePresident,
            botOpponent ? OpponentType.AI : OpponentType.Player,
            speed,
            fogOfWar
        );
    }

    private static void StartConfiguredMatch(
        GameMode gameMode,
        OpponentType opponentType,
        float speed,
        bool fogOfWar
    )
    {
        GameLoop.devMode = true;
        if (speed > 0f)
            GameLoop.devSpeedMultiplier = speed;

#if UNITY_EDITOR
        if (opponentType == OpponentType.AI)
            DevMppmAutoJoin.DisableAutoJoin();
        else
            DevMppmAutoJoin.EnableLocalAutoJoin();
#endif
        MatchOptions options = MatchOptions.Default;
        options.gameMode = gameMode;
        options.opponentType = opponentType;
        options.fogOfWar = fogOfWar;
        MatchOptions.SetCurrent(options);
        GameLoop.ResetMatchState();
        StartHost();
    }

    public static void StartHost()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null)
        {
#if UNITY_EDITOR
            DevMppmAutoJoin.DisableAutoJoin();
#endif
            Debug.LogWarning("[DevInput] No NetworkManager in scene yet; enter Play mode first.");
            return;
        }
        if (nm.IsListening || nm.IsServer || nm.IsClient)
        {
#if UNITY_EDITOR
            DevMppmAutoJoin.DisableAutoJoin();
#endif
            Debug.Log("[DevInput] Host/client already running.");
            return;
        }
        // Mirrors the shipped solo path so dev bot matches use the same transport.
        if (MatchOptions.Current.IsBotMatch)
        {
            OfflineTransport.Configure(nm);
        }
        else
        {
            OfflineTransport.Restore(nm);
#if UNITY_EDITOR
            DevMppmAutoJoin.ConfigureLoopbackTransport(nm);
#endif
        }
        ReconnectSession.Clear();
        ReconnectSession.ApplyConnectionPayload(nm);
        if (!nm.StartHost())
        {
#if UNITY_EDITOR
            DevMppmAutoJoin.DisableAutoJoin();
#endif
            Debug.LogError("[DevInput] StartHost() failed.");
            return;
        }

        string waitState = MatchOptions.Current.IsBotMatch
            ? "authoritative bot match started"
            : "waiting for explicit Player 2 auto-join";
        Debug.Log($"[DevInput] StartHost() called; {waitState}.");
    }

    public static void SetDevMode(bool on)
    {
        GameLoop.devMode = on;
        Time.timeScale = on ? Mathf.Max(0.01f, GameLoop.devSpeedMultiplier) : 1f;
#if UNITY_EDITOR
        if (!on)
            DevMppmAutoJoin.DisableAutoJoin();
#endif
        Debug.Log($"[DevInput] devMode={on} timeScale={Time.timeScale}");
    }

    public static void SetFog(bool on)
    {
        if (GameLoop.Instance == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop; is a match running?");
            return;
        }

        GameLoop.Instance.SetFogOfWarEnabled(on);
    }

    public static void ToggleFog()
    {
        if (GameLoop.Instance == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop; is a match running?");
            return;
        }

        SetFog(!GameLoop.Instance.FogOfWarEnabled);
    }

    public static void SetSpeed(float multiplier)
    {
        GameLoop.devSpeedMultiplier = Mathf.Max(0.01f, multiplier);
        if (GameLoop.devMode)
            Time.timeScale = GameLoop.devSpeedMultiplier;
        Debug.Log($"[DevInput] speed={GameLoop.devSpeedMultiplier} timeScale={Time.timeScale}");
    }

    public static void ResetSpeed() => Time.timeScale = 1f;

    // ---- Plan queueing --------------------------------------------------------------------

    // Flat col,row pairs; the unit's current cell is prepended.
    public static void SetPath(int team, int unitIndex, params int[] colRowPairs)
    {
        var cells = new List<Vector2Int>();
        for (int i = 0; i + 1 < colRowPairs.Length; i += 2)
            cells.Add(new Vector2Int(colRowPairs[i], colRowPairs[i + 1]));
        SetPath(team, unitIndex, cells);
    }

    public static void SetPath(
        int team,
        int unitIndex,
        List<Vector2Int> cells,
        bool ability = false
    )
    {
        GameObject unit = GetUnit(team, unitIndex);
        if (unit == null)
            return;

        var path = new List<Vector3> { GridSystem.GetNearestGridCell(unit) };
        if (cells != null)
            foreach (var c in cells)
                path.Add(GameLoop.gridCoordToWorld(c));

        pending[unit] = (ability, path);
        Debug.Log(
            $"[DevInput] Queued team {team} unit {unitIndex} ({unit.name}) path: "
                + string.Join(
                    " -> ",
                    path.Select(p =>
                    {
                        var g = GridSystem.ConvertToGridCoords(p);
                        return $"({g.x},{g.y})";
                    })
                )
        );
    }

    public static void SetAbility(int team, int unitIndex, int targetCol, int targetRow)
    {
        GameObject unit = GetUnit(team, unitIndex);
        if (unit == null)
            return;
        pending[unit] = (
            true,
            new List<Vector3>
            {
                GridSystem.GetNearestGridCell(unit),
                GameLoop.gridCoordToWorld(new Vector2Int(targetCol, targetRow)),
            }
        );
        Debug.Log(
            $"[DevInput] Queued ability at ({targetCol},{targetRow}) for team {team} unit {unitIndex}."
        );
    }

    public static void SetAbility(int team, int unitIndex)
    {
        GameObject unit = GetUnit(team, unitIndex);
        if (unit == null)
            return;
        pending[unit] = (true, new List<Vector3> { GridSystem.GetNearestGridCell(unit) });
        Debug.Log($"[DevInput] Queued self-targeted ability for team {team} unit {unitIndex}.");
    }

    // ---- Dodge phase -----------------------------------------------------------------------

    private static readonly Dictionary<GameObject, List<Vector3>> pendingDodges = new();

    // Only for an alerted unit during a dodge window; capped at the ability's diveRange.
    public static void SetDodgePath(int team, int unitIndex, params int[] colRowPairs)
    {
        GameObject unit = GetUnit(team, unitIndex);
        if (unit == null)
            return;
        var path = new List<Vector3> { GridSystem.GetNearestGridCell(unit) };
        for (int i = 0; i + 1 < colRowPairs.Length; i += 2)
            path.Add(GameLoop.gridCoordToWorld(new Vector2Int(colRowPairs[i], colRowPairs[i + 1])));
        pendingDodges[unit] = path;
        Debug.Log(
            $"[DevInput] Queued dodge for team {team} unit {unitIndex} ({path.Count - 1} step(s))."
        );
    }

    // Call with nothing queued to decline dodging.
    public static void SubmitDodge()
    {
        var gl = GameLoop.Instance;
        if (gl == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop; is a match running?");
            return;
        }

        var dict = new PathsDict();
        foreach (var kv in pendingDodges)
            dict[kv.Key] = (false, kv.Value);

        gl.DevSubmitDodgeServer(dict);
        pendingDodges.Clear();
    }

    public static void AutoFillRemaining()
    {
        for (int t = 0; t < GameLoop.teamNames.Count; t++)
            ForEachUnit(
                t,
                (unit, i) =>
                {
                    if (!pending.ContainsKey(unit))
                        pending[unit] = (
                            false,
                            new List<Vector3> { GridSystem.GetNearestGridCell(unit) }
                        );
                }
            );
    }

    // ---- Submission -----------------------------------------------------------------------

    // The server auto-fills every unset unit with a no-move plan.
    public static void SubmitPlans()
    {
        var gl = GameLoop.Instance;
        if (gl == null)
        {
            Debug.LogWarning(
                "[DevInput] No GameLoop yet; start a match and wait for the Game scene."
            );
            return;
        }

        var dict = new PathsDict();
        foreach (var kv in pending)
            dict[kv.Key] = (kv.Value.ability, kv.Value.path);

        gl.DevSubmitPlansServer(dict);
        Debug.Log(
            $"[DevInput] SubmitPlans() -> {dict.Count} explicit unit(s); server auto-fills the rest."
        );
        pending.Clear();
    }

    public static void EndPlanning() => SubmitPlans();

    public static void ResolveRound() => SubmitPlans();

    // ---- Reconnect grace -------------------------------------------------------------------

    // Kicks a remote human seat to exercise the reconnect path; bots and the host cannot be dropped.
    public static bool DropParticipant(int team = GameLoop.OpponentTeamIndex)
    {
        if (GameLoop.Instance == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop; is a match running?");
            return false;
        }

        return GameLoop.Instance.DevDropParticipant(team);
    }

    public static bool ExpireRejoinGrace()
    {
        if (GameLoop.Instance == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop; is a match running?");
            return false;
        }

        return GameLoop.Instance.DevExpireRejoinGrace();
    }

    // Re-issues the prompt to everyone still owed one, so extend before anyone draws a dive.
    public static bool ExtendDodgeWindow(float extraSeconds = 30f)
    {
        if (GameLoop.Instance == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop; is a match running?");
            return false;
        }

        return GameLoop.Instance.DevExtendDodgeWindow(extraSeconds);
    }

    // ---- Observation ----------------------------------------------------------------------

    // (-1,-1) if unavailable.
    public static Vector2Int GridOf(int team, int unitIndex)
    {
        GameObject unit = GetUnit(team, unitIndex);
        return unit == null
            ? new Vector2Int(-1, -1)
            : GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
    }

#if UNITY_EDITOR
    public static void RequestHillPresentationReports()
    {
        if (GameLoop.Instance == null)
        {
            Debug.LogWarning("[DevInput] No GameLoop available for hill presentation reports.");
            return;
        }

        GameLoop.Instance.DevRequestHillPresentationReports();
    }
#endif

    public static string Dump()
    {
        var sb = new StringBuilder();
        string fogState =
            GameLoop.Instance == null ? "n/a" : (GameLoop.Instance.FogOfWarEnabled ? "on" : "off");
        string mode =
            GameLoop.Instance != null
                ? GameLoop.Instance.Options.GameModeDisplayName
                : MatchOptions.Current.GameModeDisplayName;
        sb.AppendLine(
            $"devMode={GameLoop.devMode} mode={mode} phase={GameLoop.currentPhase} "
                + $"fog={fogState} "
                + $"speed={GameLoop.devSpeedMultiplier} timeScale={Time.timeScale} "
                + $"lastPlanningWait={GameLoop.lastPlanningSeconds:0.###}s"
        );

        var alerted = GameLoop.Instance != null ? GameLoop.Instance.dodgeAlerted : null;
        if (alerted != null)
        {
            foreach (var kvp in alerted)
            {
                sb.AppendLine(
                    $"dodge window: team {kvp.Key} may dive: "
                        + string.Join(", ", kvp.Value.Select(u => u == null ? "<null>" : u.name))
                );
            }
        }

        var nm = NetworkManager.Singleton;
        sb.AppendLine(
            $"network: listening={nm?.IsListening} server={nm?.IsServer} clients={nm?.ConnectedClients?.Count}"
        );
        sb.AppendLine(
            "reconnect: "
                + (
                    GameLoop.Instance != null
                        ? GameLoop.Instance.DevDescribeRejoinState()
                        : $"seats: {ReconnectGrace.Server.Describe(ReconnectGrace.Now)}"
                )
                + $"; localRoute={ReconnectSession.TransportMode}"
        );

        // A seat that rejoined mid-round without the smoke resend reads client=0 while the server still holds cells.
        if (GameLoop.Instance != null)
            sb.AppendLine(GameLoop.Instance.DevDescribeSmokeModel());

        // A seat that came back without the re-derivation reads localTelegraphs=0 prompt=no while the window is open.
        if (GameLoop.Instance != null)
            sb.AppendLine(GameLoop.Instance.DevDescribeDodgeWindow());

        if (GameLoop.Instance != null && GameLoop.Instance.Options.IsKingOfTheHill)
        {
            HillControlState hill = GameLoop.Instance.HillControl;
            sb.AppendLine(
                $"hill: round={GameLoop.Instance.RoundNumber} status={hill.Status} "
                    + $"controller={hill.ControllingTeamIndex} "
                    + $"streak={hill.Streak}/{GameLoop.HillControlRoundsToWin}"
            );
#if UNITY_EDITOR
            if (!string.IsNullOrWhiteSpace(GameLoop.Instance.DevHillPresentationReport))
            {
                sb.AppendLine(
                    "hill presentation: " + GameLoop.Instance.DevHillPresentationReport
                );
            }
#endif
        }

        for (int t = 0; t < GameLoop.TeamCount; t++)
        {
            sb.AppendLine($"Team {t} ({GameLoop.teamNames[t]}):");
            ForEachUnit(
                t,
                (unit, i) =>
                {
                    bool alive = unit != null && unit.activeSelf;
                    Vector2Int c =
                        unit == null
                            ? new Vector2Int(-1, -1)
                            : GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
                    bool recovering =
                        unit != null
                        && unit.TryGetComponent(out Movement movement)
                        && movement.IsRecoveringFromDive;
                    sb.AppendLine(
                        $"  [{i}] {(unit == null ? "<null>" : unit.name)} cell=({c.x},{c.y}) alive={alive}"
                            + (recovering ? " recoveringFromDive=yes" : string.Empty)
                    );
                }
            );
        }
        return sb.ToString();
    }

    // ---- Internals ------------------------------------------------------------------------

    private static GameObject GetUnit(int team, int unitIndex)
    {
        if (team < 0 || team >= GameLoop.TeamCount)
        {
            Debug.LogWarning($"[DevInput] Team {team} not available (is a match running?).");
            return null;
        }
        GameObject[] units = GameLoop.GetTeamUnits(team);
        if (units.Length == 0)
        {
            Debug.LogWarning($"[DevInput] No unit objects for team {team}.");
            return null;
        }
        if (unitIndex < 0 || unitIndex >= units.Length)
        {
            Debug.LogWarning($"[DevInput] Unit index {unitIndex} out of range for team {team}.");
            return null;
        }
        return units[unitIndex];
    }

    private static void ForEachUnit(int team, System.Action<GameObject, int> action)
    {
        if (team < 0 || team >= GameLoop.TeamCount)
            return;
        GameObject[] units = GameLoop.GetTeamUnits(team);
        if (units.Length == 0)
            return;
        for (int i = 0; i < units.Length; i++)
            action(units[i], i);
    }
}

#if UNITY_EDITOR
// Auto-hosts in the main editor on Play when dev mode was retained (e.g. domain reload disabled).
public static class DevAutoHost
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (!Unity.Multiplayer.PlayMode.CurrentPlayer.IsMainEditor)
            return;
        if (!GameLoop.devMode)
            return;

        var runner = new GameObject("DevAutoHost").AddComponent<DevAutoHostRunner>();
        Object.DontDestroyOnLoad(runner.gameObject);
    }
}

public class DevAutoHostRunner : MonoBehaviour
{
    IEnumerator Start()
    {
        // Give the boot scene a moment so NetworkManager is fully initialized before hosting.
        yield return new WaitForSecondsRealtime(0.5f);

        float deadline = Time.realtimeSinceStartup + 30f;
        while (Time.realtimeSinceStartup < deadline)
        {
            // Re-checked each iteration so turning dev mode off during this wait is honored.
            if (!GameLoop.devMode)
                yield break;

            var nm = NetworkManager.Singleton;
            if (nm != null)
            {
                if (nm.IsListening || nm.IsServer || nm.IsClient)
                    yield break;

                if (MatchOptions.Current.IsBotMatch)
                {
                    DevMppmAutoJoin.DisableAutoJoin();
                    OfflineTransport.Configure(nm);
                }
                else
                {
                    DevMppmAutoJoin.EnableLocalAutoJoin();
                    OfflineTransport.Restore(nm);
                    DevMppmAutoJoin.ConfigureLoopbackTransport(nm);
                }
                Debug.Log("[DevAutoHost] Starting host...");
                if (!nm.StartHost())
                {
                    DevMppmAutoJoin.DisableAutoJoin();
                    Debug.LogError("[DevAutoHost] StartHost() failed.");
                }
                yield break;
            }
            yield return null;
        }
    }
}
#endif
