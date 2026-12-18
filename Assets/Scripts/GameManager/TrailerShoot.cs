#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Enters Play, stands up a bot match, films every TrailerStudio beat, writes a report and exits Play.
public static class TrailerShoot
{
    const string AutoRunKey = "BattlePlan.TrailerShoot.AutoRun";
    const string TagKey = "BattlePlan.TrailerShoot.Tag";
    const string OnlyKey = "BattlePlan.TrailerShoot.Only";
    const string MapKey = "BattlePlan.TrailerShoot.Map";
    const string ModeKey = "BattlePlan.TrailerShoot.Mode";
    const string HostCrewKey = "BattlePlan.TrailerShoot.HostCrew";
    const string BotCrewKey = "BattlePlan.TrailerShoot.BotCrew";
    const string ScaleKey = "BattlePlan.TrailerShoot.Scale";
    const string ReportPath = "Captures/Trailer/shoot-report.txt";

    // Stored in SessionState because entering Play reloads the domain.
    public static string Tag
    {
        get => UnityEditor.SessionState.GetString(TagKey, "r1");
        set => UnityEditor.SessionState.SetString(TagKey, value);
    }

    // Empty films the whole shot list.
    public static string[] Only
    {
        get
        {
            string packed = UnityEditor.SessionState.GetString(OnlyKey, "");
            return string.IsNullOrEmpty(packed)
                ? System.Array.Empty<string>()
                : packed.Split(',');
        }
        set =>
            UnityEditor.SessionState.SetString(
                OnlyKey,
                value == null ? "" : string.Join(",", value)
            );
    }

    // 2 films at 4K.
    public static int Scale
    {
        get => Mathf.Clamp(UnityEditor.SessionState.GetInt(ScaleKey, 1), 1, 2);
        set => UnityEditor.SessionState.SetInt(ScaleKey, Mathf.Clamp(value, 1, 2));
    }

    public static MapId Map
    {
        get => (MapId)UnityEditor.SessionState.GetInt(MapKey, (int)MatchOptions.Default.mapId);
        set => UnityEditor.SessionState.SetInt(MapKey, (int)value);
    }

    public static GameMode Mode
    {
        get => (GameMode)UnityEditor.SessionState.GetInt(ModeKey, (int)GameMode.KingOfTheHill);
        set => UnityEditor.SessionState.SetInt(ModeKey, (int)value);
    }

    // Catalogue indices; null fields the default dev crews. A beat can only stage a unit already fielded.
    public static int[] HostCrew
    {
        get => Unpack(HostCrewKey);
        set => Pack(HostCrewKey, value);
    }

    public static int[] BotCrew
    {
        get => Unpack(BotCrewKey);
        set => Pack(BotCrewKey, value);
    }

    static int[] Unpack(string key)
    {
        string packed = UnityEditor.SessionState.GetString(key, "");
        if (string.IsNullOrEmpty(packed))
            return null;

        string[] parts = packed.Split(',');
        int[] crew = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            crew[i] = int.Parse(parts[i]);
        return crew;
    }

    static void Pack(string key, int[] crew) =>
        UnityEditor.SessionState.SetString(
            key,
            crew == null ? "" : string.Join(",", crew)
        );

    // For driving a shoot from outside the editor.
    public static void Shoot(string tag, params string[] beats)
    {
        Tag = tag;
        Only = beats;
        RunFromMenu();
    }

    public static void ShootOn(string tag, MapId map, params string[] beats)
    {
        Map = map;
        Shoot(tag, beats);
    }

    public static void ShootBig(string tag, MapId map, int scale, params string[] beats)
    {
        Scale = scale;
        ShootOn(tag, map, beats);
    }

    public static void ShootMatch(
        string tag,
        MapId map,
        GameMode mode,
        int[] hostCrew,
        int[] botCrew,
        params string[] beats
    )
    {
        Mode = mode;
        HostCrew = hostCrew;
        BotCrew = botCrew;
        ShootOn(tag, map, beats);
    }

    public static void Run()
    {
        if (TrailerShootRunner.Instance != null)
            return;

        GameObject runner = new("TrailerShootRunner");
        Object.DontDestroyOnLoad(runner);
        runner.AddComponent<TrailerShootRunner>();
    }

    [UnityEditor.MenuItem("Battle Plan/Shoot Trailer")]
    public static void RunFromMenu()
    {
        if (Application.isPlaying)
        {
            Run();
            return;
        }
        UnityEditor.SessionState.SetBool(AutoRunKey, true);
        UnityEditor.EditorApplication.EnterPlaymode();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoRunAfterEnterPlay()
    {
        if (!Unity.Multiplayer.PlayMode.CurrentPlayer.IsMainEditor)
            return;
        if (!UnityEditor.SessionState.GetBool(AutoRunKey, false))
            return;

        UnityEditor.SessionState.EraseBool(AutoRunKey);
        Run();
    }

    internal static void WriteReport(string body)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
        File.WriteAllText(ReportPath, body);
    }
}

public sealed class TrailerShootRunner : MonoBehaviour
{
    public static TrailerShootRunner Instance { get; private set; }

    readonly StringBuilder report = new();

    void Awake() => Instance = this;

    IEnumerator Start()
    {
        report.AppendLine("=== Trailer shoot ===");

        yield return Bootstrap();
        yield return Shoot();

        report.AppendLine(
            TrailerStudio.Finished && string.IsNullOrEmpty(TrailerStudio.LastError)
                ? $"RESULT: PASS ({TrailerStudio.FramesWritten} frames -> {TrailerStudio.LastRunDir})"
                : $"RESULT: FAIL ({TrailerStudio.LastError})"
        );

        string body = report.ToString();
        TrailerShoot.WriteReport(body);
        Debug.Log("[Trailer] " + body);

        UnityEditor.EditorApplication.isPlaying = false;
    }

    IEnumerator Bootstrap()
    {
        if (NetworkManager.Singleton == null)
        {
            SceneManager.LoadScene("JoinGame", LoadSceneMode.Single);
            yield return WaitFor(() => NetworkManager.Singleton != null, 30f, "NetworkManager");
        }

        CoverVariant.devForcedVariant = 0;

        // Dev mode stands the match up without a menu and advances rounds on submit; production spawns
        // replace its clustered deployment.
        GameLoop.devUseProductionSpawns = true;
        GameLoop.devMode = true;

        GameLoop.devHostRosterOverride = TrailerShoot.HostCrew;
        GameLoop.devOpponentRosterOverride = TrailerShoot.BotCrew;

        // GameLoop drives Time.timeScale from this once execution starts, overriding the capture rig.
        GameLoop.devSpeedMultiplier = 1f;
        DevMppmAutoJoin.DisableAutoJoin();
        MatchOptions options = MatchOptions.Default;

        options.gameMode = TrailerShoot.Mode;

        // Leg one's escort is otherwise random, which would flip which end each crew starts on.
        EscortSeries.End();
        if (options.gameMode == GameMode.EscortThePresident)
            EscortSeries.Begin(GameLoop.HostTeamIndex);
        options.opponentType = OpponentType.AI;
        // Fog is set per beat inside the rig.
        options.fogOfWar = false;
        options.mapId = TrailerShoot.Map;
        MatchOptions.SetCurrent(options);
        GameLoop.ResetMatchState();
        DevInput.StartHost();

        yield return WaitFor(
            () =>
                GameLoop.Instance != null
                && GameLoop.currentPhase == GameLoop.Phase.Planning
                && GameLoop.GetTeamUnits(0).Length == RosterRules.UnitsPerPlayer
                && GameLoop.GetTeamUnits(1).Length == RosterRules.UnitsPerPlayer,
            90f,
            "bot match in planning with both crews spawned"
        );
    }

    IEnumerator Shoot()
    {
        if (GameLoop.Instance == null)
        {
            report.AppendLine("no live match; nothing filmed");
            yield break;
        }

        int scale = TrailerShoot.Scale;
        TrailerStudio.FrameWidth = 1920 * scale;
        TrailerStudio.FrameHeight = 1080 * scale;

        if (TrailerShoot.Only != null && TrailerShoot.Only.Length > 0)
            TrailerStudio.Capture(TrailerShoot.Tag, TrailerShoot.Only);
        else
            TrailerStudio.CaptureAll(TrailerShoot.Tag);

        // Dev-mode planning waits indefinitely, so only the rig's completion flag needs polling.
        while (!TrailerStudio.Finished)
            yield return null;

        foreach (string line in TrailerStudio.Log)
            report.AppendLine("  " + line);
    }

    IEnumerator WaitFor(System.Func<bool> condition, float timeoutSeconds, string what)
    {
        float deadline = Time.realtimeSinceStartup + timeoutSeconds;
        while (!condition() && Time.realtimeSinceStartup < deadline)
            yield return null;

        report.AppendLine(condition() ? $"  ok: {what}" : $"  TIMEOUT: {what}");
    }
}
#endif
