#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SandboxLauncher
{
    private const string AutoRunKey = "BattlePlan.Sandbox.AutoRun";
    private const string SetupKey = "BattlePlan.Sandbox.Setup";
    private const string FogKey = "BattlePlan.Sandbox.Fog";
    private static readonly string WallsKey = $"BattlePlan.Sandbox.Walls.{SandboxSession.BoardMapId}";

    private const string ComboKey = "BattlePlan.Sandbox.Shove";
    private static bool previewCombo;
    private static bool seedCombo;

    [UnityEditor.MenuItem("Battle Plan/Plays/Ram Charge + Area Lock")]
    public static void LaunchCombo()
    {
        UnityEditor.SessionState.SetBool(ComboKey, true);
        Launch();
    }

    public static bool IsRunning => Application.isPlaying && SandboxSession.IsActive;

    [UnityEditor.MenuItem("Battle Plan/Sandbox")]
    public static void Launch()
    {
        if (Application.isPlaying)
        {
            BeginSessionAndLoadJoinScene();
            return;
        }

        UnityEditor.SessionState.SetBool(AutoRunKey, true);
        UnityEditor.EditorApplication.EnterPlaymode();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoRunAfterEnterPlay()
    {
        if (!Unity.Multiplayer.PlayMode.CurrentPlayer.IsMainEditor)
            return;
        if (!UnityEditor.SessionState.GetBool(AutoRunKey, false))
            return;
        UnityEditor.SessionState.EraseBool(AutoRunKey);
        BeginSessionAndLoadJoinScene();
    }

    private static void BeginSessionAndLoadJoinScene()
    {
        if (SandboxLaunchRunner.Instance != null)
            Object.Destroy(SandboxLaunchRunner.Instance.gameObject);

        GameObject runner = new("SandboxLaunchRunner");
        Object.DontDestroyOnLoad(runner);
        runner.AddComponent<SandboxLaunchRunner>();
    }

    internal static void BeginSessionFromStoredSetup()
    {
        previewCombo = UnityEditor.SessionState.GetBool(ComboKey, false);
        UnityEditor.SessionState.EraseBool(ComboKey);
        seedCombo = previewCombo;
        if (previewCombo)
            SetUpCombo();
        else
            LoadSetup();
        SandboxSession.Begin();
    }

    public static void SetUpCombo()
    {
        var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<UnitDatabase>("Assets/UnitStats/AllUnits.asset");
        SandboxSession.FogOfWar = false;
        SandboxSession.ResetWalls();
        for (int team = 0; team < GameLoop.TeamCount; team++)
        {
            SandboxCrew crew = SandboxSession.Crew(team);
            crew.cells.Clear();
            crew.unitIndices.Clear();
            crew.immortal = false;
        }

        void Place(int team, string name, Vector2Int cell)
        {
            SandboxCrew crew = SandboxSession.Crew(team);
            int index = catalog.units.FindIndex(data => data != null && data.name == name);
            if (index < 0)
                throw new System.InvalidOperationException($"No {name} in the sandbox catalog.");
            crew.unitIndices.Add(index);
            crew.cells.Add(cell);
        }

        Place(GameLoop.HostTeamIndex, "Ramrod", new(2, 3));
        Place(GameLoop.HostTeamIndex, "Sniper", new(0, 4));
        Place(GameLoop.OpponentTeamIndex, "Soldier", new(4, 3));
    }

    public static PathsDict TakeComboOrders()
    {
        if (!seedCombo || !SandboxSession.IsActive)
            return null;

        seedCombo = false;
        PathsDict orders = new();
        foreach (GameObject unit in GameLoop.GetTeamUnits(GameLoop.HostTeamIndex))
        {
            Vector2Int cell = GridSystem.ConvertToGridCoords(unit.transform.position);
            orders[unit] = (true, new List<Vector3>
            {
                GameLoop.gridCoordToWorld(cell),
                GameLoop.gridCoordToWorld(cell + Vector2Int.right)
            });
        }
        return orders;
    }

    // Per team: unit:col:row,… |immortal
    public static void SaveSetup()
    {
        if (previewCombo)
            return;

        StringBuilder setup = new();
        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            SandboxCrew crew = SandboxSession.Crew(teamIndex);
            if (teamIndex > 0)
                setup.Append(';');
            for (int slot = 0; slot < crew.Count; slot++)
            {
                if (slot > 0)
                    setup.Append(',');
                setup.Append(crew.unitIndices[slot])
                    .Append(':')
                    .Append(crew.cells[slot].x)
                    .Append(':')
                    .Append(crew.cells[slot].y);
            }
            setup.Append('|').Append(crew.immortal ? '1' : '0');
        }
        UnityEditor.EditorPrefs.SetString(SetupKey, setup.ToString());
        UnityEditor.EditorPrefs.SetBool(FogKey, SandboxSession.FogOfWar);
        UnityEditor.EditorPrefs.SetString(WallsKey, EncodeWalls(SandboxSession.Walls));
    }

    // Walls load first: a unit stored on a square that is now cover is dropped by TryParseCrew.
    private static void LoadSetup()
    {
        SandboxSession.FogOfWar = UnityEditor.EditorPrefs.GetBool(FogKey, false);
        ApplyStoredWalls(
            UnityEditor.EditorPrefs.HasKey(WallsKey) ? UnityEditor.EditorPrefs.GetString(WallsKey) : null
        );

        string stored = UnityEditor.EditorPrefs.GetString(SetupKey, string.Empty);
        if (string.IsNullOrEmpty(stored))
            return;

        string[] teams = stored.Split(';');
        for (int teamIndex = 0; teamIndex < teams.Length && teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            if (!TryParseCrew(teams[teamIndex], out List<(int unit, Vector2Int cell)> units, out bool immortal))
                continue;

            SandboxCrew crew = SandboxSession.Crew(teamIndex);
            crew.unitIndices.Clear();
            crew.cells.Clear();
            crew.immortal = immortal;
            foreach ((int unit, Vector2Int cell) entry in units)
            {
                crew.unitIndices.Add(entry.unit);
                crew.cells.Add(entry.cell);
            }
        }
    }

    // col:row,…
    public static string EncodeWalls(IEnumerable<Vector2Int> walls)
    {
        return string.Join(
            ",",
            walls.OrderBy(cell => cell.y).ThenBy(cell => cell.x).Select(cell => $"{cell.x}:{cell.y}")
        );
    }

    // Null is a setup saved before walls were stored, which keeps the map's own cover.
    public static void ApplyStoredWalls(string encoded)
    {
        if (encoded == null)
        {
            SandboxSession.ResetWalls();
            return;
        }

        List<Vector2Int> cells = new();
        foreach (string entry in encoded.Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = entry.Split(':');
            if (
                parts.Length == 2
                && int.TryParse(parts[0], out int column)
                && int.TryParse(parts[1], out int row)
            )
            {
                cells.Add(new Vector2Int(column, row));
            }
        }
        SandboxSession.SetWalls(cells);
    }

    private static bool TryParseCrew(
        string encoded,
        out List<(int unit, Vector2Int cell)> units,
        out bool immortal
    )
    {
        units = new List<(int, Vector2Int)>();
        immortal = false;

        string[] halves = encoded.Split('|');
        immortal = halves.Length > 1 && halves[1] == "1";
        foreach (string entry in halves[0].Split(','))
        {
            string[] parts = entry.Split(':');
            if (
                parts.Length != 3
                || !int.TryParse(parts[0], out int unitIndex)
                || !int.TryParse(parts[1], out int column)
                || !int.TryParse(parts[2], out int row)
            )
            {
                continue;
            }

            Vector2Int cell = new(column, row);
            if (!SandboxSession.IsCellPlaceable(cell))
                continue;
            units.Add((unitIndex, cell));
            if (units.Count == SandboxSession.MaxUnitsPerTeam)
                break;
        }
        return units.Count > 0;
    }
}

internal sealed class SandboxLaunchRunner : MonoBehaviour
{
    private const float ShutdownTimeoutSeconds = 10f;

    public static SandboxLaunchRunner Instance { get; private set; }

    private void Awake() => Instance = this;

    private System.Collections.IEnumerator Start()
    {
        SandboxSession.End();

        NetworkManager networkManager = NetworkManager.Singleton;
        if (networkManager != null && networkManager.IsListening)
        {
            if (networkManager.IsServer)
                NetworkHelper.CleanupAllNetworkObjects();
            networkManager.Shutdown();
            MatchOptions.Reset();
            GameLoop.ResetMatchState();

            float deadline = Time.realtimeSinceStartup + ShutdownTimeoutSeconds;
            while (
                NetworkManager.Singleton != null
                && (NetworkManager.Singleton.IsListening || NetworkManager.Singleton.ShutdownInProgress)
            )
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    Debug.LogWarning(
                        "[Sandbox] Previous match did not shut down in time; launching anyway."
                    );
                    break;
                }
                yield return null;
            }
        }

        SandboxLauncher.BeginSessionFromStoredSetup();

        MatchOptions.SetCurrent(SandboxSession.BuildMatchOptions());
        SceneManager.LoadScene("JoinGame", LoadSceneMode.Single);

        Instance = null;
        Destroy(gameObject);
    }
}
#endif
