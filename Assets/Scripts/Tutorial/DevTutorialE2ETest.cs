#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

public static class DevTutorialE2ETest
{
    private const string AutoRunKey = "BattlePlan.TutorialE2E.AutoRun";

    // Exiting Play reloads the domain and clears the console, so the report is parked in SessionState.
    public const string LastReportKey = "BattlePlan.TutorialE2E.LastReport";

    public static string LastReport => UnityEditor.SessionState.GetString(LastReportKey, string.Empty);

    public static bool IsDone =>
        DevTutorialE2ETestRunner.Instance != null && DevTutorialE2ETestRunner.Instance.Done;
    public static bool Passed => IsDone && DevTutorialE2ETestRunner.Instance.FailCount == 0;
    public static string Report =>
        DevTutorialE2ETestRunner.Instance == null
            ? "<tutorial E2E not started>"
            : DevTutorialE2ETestRunner.Instance.BuildReport();

    public static void Run(bool stopWhenDone = false)
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[TUT-E2E] Enter Play mode first.");
            return;
        }
        if (DevTutorialE2ETestRunner.Instance != null)
        {
            if (!DevTutorialE2ETestRunner.Instance.Done)
                return;
            Object.Destroy(DevTutorialE2ETestRunner.Instance.gameObject);
        }

        GameObject runner = new("DevTutorialE2ETestRunner");
        Object.DontDestroyOnLoad(runner);
        runner.AddComponent<DevTutorialE2ETestRunner>().StopWhenDone = stopWhenDone;
    }

    [UnityEditor.MenuItem("Battle Plan/Run Tutorial Sandbox Test")]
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
    private static void AutoRunAfterEnterPlay()
    {
        if (!Unity.Multiplayer.PlayMode.CurrentPlayer.IsMainEditor)
            return;
        if (!UnityEditor.SessionState.GetBool(AutoRunKey, false))
            return;

        UnityEditor.SessionState.EraseBool(AutoRunKey);
        Run(true);
    }
}

public sealed class DevTutorialE2ETestRunner : MonoBehaviour
{
    public static DevTutorialE2ETestRunner Instance { get; private set; }
    public bool Done { get; private set; }
    public bool StopWhenDone { get; set; }
    public int PassCount { get; private set; }
    public int FailCount { get; private set; }

    private readonly List<string> reportLines = new();
    private readonly HashSet<string> observedLessons = new();
    private bool timedOut;

    private void Awake()
    {
        Instance = this;
    }

    private IEnumerator Start()
    {
        yield return RunSuite();
        Done = true;
        string report = BuildReport();
        UnityEditor.SessionState.SetString(DevTutorialE2ETest.LastReportKey, report);
        Debug.Log("[TUT-E2E] " + report);

        if (StopWhenDone)
            UnityEditor.EditorApplication.isPlaying = false;
    }

    // GameLoop only writes timeScale at the top of each round, so re-applying it here holds for the execution.
    private const float ExecutionFastForward = 3f;

    private void Update()
    {
        string lesson = LessonText();
        if (!string.IsNullOrEmpty(lesson))
            observedLessons.Add(lesson);

        if (
            GameLoop.currentPhase == GameLoop.Phase.Executing
            && Time.timeScale > 0f && Time.timeScale < ExecutionFastForward
        )
            Time.timeScale = ExecutionFastForward;
    }

    public string BuildReport()
    {
        StringBuilder report = new();
        report.AppendLine("=== Tutorial sandbox end-to-end test ===");
        foreach (string line in reportLines)
            report.AppendLine(line);
        report.AppendLine(
            Done
                ? $"RESULT: {(FailCount == 0 ? "PASS" : "FAIL")} ({PassCount} passed, {FailCount} failed)"
                : $"RESULT: running ({PassCount} passed, {FailCount} failed)"
        );
        return report.ToString();
    }

    private void Check(bool condition, string message, string detail = null)
    {
        if (condition)
        {
            PassCount++;
            reportLines.Add($"  PASS  {message}");
            return;
        }

        FailCount++;
        reportLines.Add($"  FAIL  {message}{(detail == null ? string.Empty : $" [{detail}]")}");
    }

    private IEnumerator WaitFor(System.Func<bool> predicate, float timeoutSeconds, string label)
    {
        float deadline = Time.realtimeSinceStartup + timeoutSeconds;
        while (!predicate() && Time.realtimeSinceStartup < deadline)
            yield return null;

        timedOut = !predicate();
        if (timedOut)
            reportLines.Add($"  ....  timed out waiting for {label}");
    }

    private static VisualElement HudRoot()
    {
        UIDocument document =
            GameHUDController.Instance != null
                ? GameHUDController.Instance.GetComponent<UIDocument>()
                : null;
        return document != null ? document.rootVisualElement : null;
    }

    private static string CoachText()
    {
        return HudRoot()?.Q<Label>("coach-prompt-label")?.text ?? string.Empty;
    }

    private static TutorialDirector.Cue Cue()
    {
        return TutorialDirector.Current != null
            ? TutorialDirector.Current.ActiveCue
            : TutorialDirector.Cue.None;
    }

    private static bool GuideVisible()
    {
        VisualElement guide = HudRoot()?.Q<VisualElement>("tutorial-guide");
        return guide != null && !guide.ClassListContains("hidden");
    }

    private static bool Showing(TutorialDirector.Cue cue)
    {
        return Cue() == cue && GuideVisible();
    }

    private static string LessonText()
    {
        return HudRoot()?.Q<Label>("lesson-popup-label")?.text ?? string.Empty;
    }

    private static bool LessonCardVisible()
    {
        VisualElement card = HudRoot()?.Q<VisualElement>("lesson-popup");
        return card != null && !card.ClassListContains("hidden");
    }

    private static string LessonDismissLabel()
    {
        return HudRoot()?.Q<Button>("lesson-popup-button")?.text ?? string.Empty;
    }

    private static bool DismissLesson()
    {
        Button button = HudRoot()?.Q<Button>("lesson-popup-button");
        if (button == null)
            return false;

        using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
        {
            submit.target = button;
            button.SendEvent(submit);
        }
        return true;
    }

    private static GameObject Unit(int teamIndex)
    {
        return GameLoop.GetTeamUnits(teamIndex).FirstOrDefault();
    }

    private static Vector2Int Cell(GameObject unit)
    {
        return GridSystem.ConvertToGridCoords(unit.transform.position);
    }

    private static bool Alive(GameObject unit)
    {
        return unit != null && unit.GetComponent<Health>()?.IsAlive == true;
    }

    private static void SetMovementPlan(GameObject unit, params Vector2Int[] cells)
    {
        List<Vector3> path = new() { GameLoop.gridCoordToWorld(Cell(unit)) };
        path.AddRange(cells.Select(GameLoop.gridCoordToWorld));
        PlanMovement.Instance.plans[unit] = (false, path);
    }

    private static void SetAbilityPlan(GameObject unit, Vector2Int target)
    {
        PlanMovement.Instance.plans[unit] = (
            true,
            new List<Vector3>
            {
                GameLoop.gridCoordToWorld(Cell(unit)),
                GameLoop.gridCoordToWorld(target),
            }
        );
    }

    private static bool SubmitDive()
    {
        PlanMovement planner = PlanMovement.Instance;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo version = typeof(PlanMovement).GetField("planningSessionVersion", flags);
        MethodInfo submit = typeof(PlanMovement).GetMethod("SubmitCurrentPlan", flags);
        if (planner == null || version == null || submit == null)
            return false;

        submit.Invoke(planner, new object[] { version.GetValue(planner) });
        return true;
    }

    private IEnumerator WaitForPhase(GameLoop.Phase phase, float timeoutSeconds)
    {
        yield return WaitFor(
            () => GameLoop.currentPhase == phase,
            timeoutSeconds,
            $"phase {phase}"
        );
    }

    private IEnumerator RunSuite()
    {
        // === Launch from the title screen ===
        SceneManager.LoadScene("Title Screen", LoadSceneMode.Single);
        yield return WaitFor(
            () => Object.FindFirstObjectByType<TitleScreenUIController>() != null,
            30f,
            "title screen"
        );
        if (timedOut)
        {
            Check(false, "title screen loaded");
            yield break;
        }

        TitleScreenUIController title = Object.FindFirstObjectByType<TitleScreenUIController>();
        VisualElement titleRoot = title.GetComponent<UIDocument>()?.rootVisualElement;
        Button tutorialButton = titleRoot?.Q<Button>("tutorial-button");
        Check(tutorialButton != null, "title screen exposes a tutorial button");
        Check(
            tutorialButton?.Q<Label>()?.text == "Tutorial",
            "tutorial button is labelled for the player"
        );
        if (tutorialButton == null)
            yield break;

        typeof(TitleScreenUIController)
            .GetMethod("StartTutorial", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.Invoke(title, null);

        yield return WaitFor(
            () =>
                GameLoop.Instance != null
                && GameLoop.currentPhase == GameLoop.Phase.Planning
                && GameLoop.GetTeamUnits(GameLoop.HostTeamIndex).Length == 2
                && GameLoop.GetTeamUnits(GameLoop.OpponentTeamIndex).Length == 1,
            120f,
            "tutorial match reaching planning"
        );
        Check(!timedOut, "tutorial reached planning with two allies and one enemy");
        if (timedOut)
            yield break;

        // === Board and chrome ===
        GameObject player = GameLoop.GetTeamUnits(GameLoop.HostTeamIndex)[1];
        GameObject enemy = Unit(GameLoop.OpponentTeamIndex);
        GameLoop loop = GameLoop.Instance;

        Check(
            NetworkManager.Singleton.ConnectedClients.Count == 1,
            "sandbox runs as a single-client host"
        );
        Check(loop.Options.IsBotMatch, "sandbox uses the AI match path");
        Check(!loop.FogOfWarEnabled, "fog is off so the lesson stays visible");
        Check(
            Cell(player) == new Vector2Int(7, 1) && Cell(enemy) == new Vector2Int(8, 4),
            "crews spawned on the scripted cells",
            $"player {Cell(player)} enemy {Cell(enemy)}"
        );
        Check(
            string.IsNullOrEmpty(HudRoot()?.Q<Label>("timer-label")?.text),
            "planning countdown is hidden while the student reads"
        );
        Check(
            HudRoot()
                ?.Q<VisualElement>("unit-cards")
                ?.Children()
                .Count(card => !card.ClassListContains("hidden")) == 2,
            "both allies have cards"
        );

        // === Lesson one: draw a route, then lock in ===
        // Cues are pushed from the director's own Update, so cue assertions wait a beat rather than sampling the flip frame.
        yield return WaitFor(
            () => Showing(TutorialDirector.Cue.DrawRoute),
            5f,
            "the opening gesture"
        );
        Check(!timedOut, "opens by demonstrating a route drag", Cue().ToString());
        Check(
            HudRoot()?.Q<VisualElement>("tutorial-hand") != null,
            "the demonstration is performed by the ghost hand"
        );
        Check(CoachText() == "Move your soldier to join the fight!", "the opening objective is visible");
        SetMovementPlan(player, new(6, 1), new(6, 2), new(6, 3));
        yield return WaitFor(() => Cue() == TutorialDirector.Cue.LockIn, 5f, "the lock-in prompt");
        Check(!timedOut && !GuideVisible(), "the prompt appears before the hand");
        yield return WaitFor(() => Showing(TutorialDirector.Cue.LockIn), 5f, "the lock-in tap");
        Check(!timedOut, "a drawn route moves the hand to the lock-in", Cue().ToString());

        Check(PlanMovement.Instance.TryLockIn(), "orders submitted");
        yield return WaitForPhase(GameLoop.Phase.Executing, 60f);
        Check(!timedOut, "round one executed");
        if (timedOut)
            yield break;

        yield return WaitFor(
            () => observedLessons.Contains(TutorialDirector.AutoShootLesson),
            15f,
            "the automatic fire lesson"
        );
        Check(!timedOut, "automatic fire is explained on the lesson card while it happens");
        Check(
            HudRoot()?.Q<VisualElement>("lesson-popup-figure")?.ClassListContains("hidden") == false,
            "the lesson card shows its diagram"
        );
        Check(Time.timeScale == 0f, "simulation pauses before the first Soldier shot");
        Check(LessonDismissLabel() == "Got it", "the card is dismissed by the player, not a clock");

        Check(DismissLesson(), "the lesson card can be dismissed");
        yield return null;
        Check(!LessonCardVisible(), "dismissing clears the lesson card");

        yield return WaitFor(() => LessonDismissLabel() == "Next lesson" && LessonCardVisible(), 90f, "battle complete");
        Check(DismissLesson(), "advance to the grenade scenario");

        // === Lesson two: the ability, and watching the opponent step clear ===
        yield return WaitForPhase(GameLoop.Phase.Planning, 90f);
        Check(!timedOut, "round two reached planning");
        if (timedOut)
            yield break;

        yield return WaitFor(
            () => Showing(TutorialDirector.Cue.SelectUnit),
            5f,
            "the Soldier selection tap"
        );
        Check(
            !timedOut && GameHUDController.Instance.TutorialGuide.Current == TutorialGuide.Gesture.TapBoard,
            "the hand points to the Soldier on the board"
        );

        player = Unit(GameLoop.HostTeamIndex);
        enemy = Unit(GameLoop.OpponentTeamIndex);
        Check(GameLoop.wallLayout.SetEquals(new[] { new Vector2Int(7, 5) }), "grenade cover is isolated");
        Check(PlanMovement.Instance.TrySelectPlanningUnit(player), "the first tap selects the Soldier");
        yield return WaitFor(
            () => Showing(TutorialDirector.Cue.UseAbility),
            5f,
            "the Soldier ability tap"
        );
        Check(!timedOut, "a selected Soldier is prompted to use Grenade", Cue().ToString());
        Check(
            PlanMovement.Instance.TrySwitchToAbilityPlan(player),
            "tapping the selected Soldier arms Grenade"
        );
        yield return WaitFor(
            () => Showing(TutorialDirector.Cue.PickTarget),
            5f,
            "the target tap"
        );
        Check(!timedOut, "an armed ability moves the hand onto the target", Cue().ToString());

        SetAbilityPlan(player, TutorialSession.GrenadeTarget);
        yield return WaitFor(() => Showing(TutorialDirector.Cue.LockIn), 5f, "the lock-in tap");
        Check(!timedOut, "a targeted ability moves the hand to the lock-in", Cue().ToString());
        Check(PlanMovement.Instance.TryLockIn(), "ability orders submitted");

        yield return WaitFor(
            () =>
                GameLoop.currentPhase == GameLoop.Phase.Dodging
                || GameLoop.currentPhase == GameLoop.Phase.Executing,
            60f,
            "the ability round resolving"
        );
        Check(
            GameLoop.currentPhase == GameLoop.Phase.Dodging,
            "throwing at the opponent opened a dodge window for them",
            GameLoop.currentPhase.ToString()
        );

        yield return WaitForPhase(GameLoop.Phase.Executing, 60f);
        Check(!timedOut, "round two executed");
        if (timedOut)
            yield break;

        yield return WaitFor(
            () => observedLessons.Contains(TutorialDirector.EnemyDodgedLesson),
            15f,
            "the dodged-ability lesson"
        );
        Check(!timedOut, "the opponent's dodge is explained after the throw");

        Check(Cell(enemy) == new Vector2Int(5, 6), "the enemy dived out of cover");
        Check(DismissLesson(), "advance to the dodge scenario");
        yield return WaitForPhase(GameLoop.Phase.Dodging, 60f);
        player = Unit(GameLoop.HostTeamIndex);
        enemy = Unit(GameLoop.OpponentTeamIndex);
        Check(GameLoop.wallLayout.Contains(new Vector2Int(5, 6)), "the normal walls returned");
        Check(
            loop.dodgeAlerted?.ContainsKey(GameLoop.HostTeamIndex) == true,
            "the student's unit was alerted to dodge"
        );

        yield return WaitFor(
            () => Showing(TutorialDirector.Cue.Dodge),
            30f,
            "the dodge gesture"
        );
        Check(!timedOut, "the hand drags the unit clear inside the window", Cue().ToString());

        SetMovementPlan(player, new(8, 1), new(7, 1));
        Check(TutorialDirector.Current.ReadyToCommit, "the dive clears the blast");
        // A planner-written plan never gets the drag release that closes the window, so stand in for it.
        Check(SubmitDive(), "the dive was committed as a release would commit it");

        // === The sandbox closes itself once the last lesson has been read ===
        yield return WaitFor(
            () => LessonText() == TutorialDirector.ClosingLesson && LessonCardVisible(),
            120f,
            "the closing lesson"
        );
        Check(!timedOut, "the closing lesson is shown on the card");
        if (timedOut)
            yield break;

        Check(LessonDismissLabel() == "Finish", "the closing card offers to finish the tutorial");

        float held = Time.realtimeSinceStartup + 8f;
        while (Time.realtimeSinceStartup < held && !loop.LastMatchResult.HasValue)
            yield return null;
        Check(
            !loop.LastMatchResult.HasValue && LessonCardVisible(),
            "the closing card waits for the player instead of timing out"
        );

        Check(DismissLesson(), "the closing card can be dismissed");
        yield return WaitFor(
            () => loop.LastMatchResult.HasValue,
            30f,
            "the tutorial ending itself"
        );
        Check(!timedOut, "the tutorial ends once everything has been taught");
        Check(
            Alive(player) && Alive(enemy),
            "neither crew can be eliminated inside the sandbox",
            $"player {player.GetComponent<Health>()?.CurrentHealth} "
                + $"enemy {enemy.GetComponent<Health>()?.CurrentHealth}"
        );
        Check(
            loop.LastMatchResult?.Reason == MatchResultReason.TutorialComplete,
            "the sandbox reports its own completion rather than a win",
            loop.LastMatchResult?.Reason.ToString()
        );
        Check(
            HudRoot()?.Q<Label>("results-status")?.text == "Tutorial complete.",
            "the results overlay reads as a finished tutorial",
            HudRoot()?.Q<Label>("results-status")?.text
        );
        Check(TutorialSession.HasCompleted, "completion is remembered for next launch");

        // === Play again replays the tutorial, not a crew-selection screen ===
        Button playAgain = HudRoot()?.Q<Button>("play-again-button");
        Check(playAgain != null, "the results overlay offers to play again");
        if (playAgain == null)
            yield break;

        using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
        {
            submit.target = playAgain;
            playAgain.SendEvent(submit);
        }

        yield return WaitFor(
            () =>
                SceneManager.GetActiveScene().name == "Game"
                && GameLoop.Instance != null
                && GameLoop.currentPhase == GameLoop.Phase.Planning,
            90f,
            "the tutorial replaying"
        );
        Check(!timedOut, "play again restarts the tutorial rather than crew selection");
        if (timedOut)
            yield break;

        Check(TutorialSession.IsActive, "the replay runs as a sandbox again");
        Check(
            GameLoop.GetTeamUnits(GameLoop.HostTeamIndex).Length == 2
                && Cell(GameLoop.GetTeamUnits(GameLoop.HostTeamIndex)[1]) == new Vector2Int(7, 1),
            "the replay redeploys the opening board"
        );
        yield return WaitFor(
            () => Showing(TutorialDirector.Cue.DrawRoute),
            5f,
            "the replayed opening gesture"
        );
        Check(!timedOut, "the replay starts the script from the beginning", Cue().ToString());
    }
}
#endif
