using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Lesson = TutorialSession.Lesson;

public class TutorialDirector : MonoBehaviour
{
    public enum Cue { None, DrawRoute, LockIn, SelectUnit, UseAbility, PickTarget, Dodge, DismissLesson }

    public const string AutoShootLesson = "Units shoot automatically";
    public const string EnemyDodgedLesson = "You forced the enemy into view";
    public static string ClosingLesson => $"Real matches are {RosterRules.UnitsPerPlayer} v {RosterRules.UnitsPerPlayer}";

    public static TutorialDirector Current { get; private set; }
    public Cue ActiveCue { get; private set; }
    public bool ReadyToCommit => PlanCue() == Cue.LockIn;

    public const float EnemyDodgeDelaySeconds = 1.5f;
    public const float PlayerDodgeDelaySeconds = 1.5f;
    public const float DodgeLessonLeadInSeconds = 1.5f;

    private const float HandDelaySeconds = 1.5f;
    private float showHandAt;
    private Lesson? displayedLesson;
    private List<Vector3> route;
    private bool popupOpen;
    private bool explainedFire;
    private float? pausedSpeed;

    private static GameObject Soldier
    {
        get
        {
            GameObject[] crew = GameLoop.GetTeamUnits(GameLoop.HostTeamIndex);
            return crew.Length > TutorialSession.SoldierSlot ? crew[TutorialSession.SoldierSlot] : null;
        }
    }

    private void OnEnable() => Current = this;

    private void OnDisable()
    {
        Resume();
        GameHUDController.Instance?.TutorialGuide?.Hide();
        if (Current == this)
            Current = null;
    }

    private void Update()
    {
        GameHUDController hud = GameHUDController.Instance;
        if (!TutorialSession.IsActive || hud == null)
            return;

        Lesson lesson = TutorialSession.Current;
        if (displayedLesson != lesson)
        {
            displayedLesson = lesson;
            hud.SuppressTimer(true);
            hud.ShowExitMatch("Exit tutorial", LeaveTutorial);
            string title = lesson switch
            {
                Lesson.Battling => "Battling",
                Lesson.UsingAbilities => "Using Abilities",
                _ => "Dodging Abilities",
            };
            hud.SetTutorialTitle($"LESSON {(int)lesson + 1} / 3", title);
            route = lesson == Lesson.Battling
                ? Route(new(7, 1), new(6, 1), new(6, 2), new(6, 3))
                : Route(new(9, 1), new(8, 1), new(7, 1));
        }

        Cue cue = Cue.None;
        if (popupOpen)
            cue = Cue.DismissLesson;
        else if (PlanMovement.Instance?.CanEditPlan == true)
        {
            cue = PlanCue();
            if (GameLoop.currentPhase == GameLoop.Phase.Dodging)
                cue = cue == Cue.LockIn ? Cue.None : Cue.Dodge;
        }

        if (ActiveCue != cue)
        {
            ActiveCue = cue;
            hud.TutorialGuide.Hide();
            showHandAt = Time.unscaledTime + HandDelaySeconds;
            hud.SetCoachPrompt(cue switch
            {
                Cue.DrawRoute => "Move your soldier to join the fight!",
                Cue.SelectUnit => "Tap your Soldier to select it.",
                Cue.UseAbility => "Tap your Soldier to use its ability",
                Cue.PickTarget => "Aim just to the right of the enemy.",
                Cue.LockIn => "Lock in your plan.",
                Cue.Dodge => "Dodge the ability!",
                _ => string.Empty,
            });
        }

        if (Time.unscaledTime < showHandAt)
            return;

        TutorialGuide guide = hud.TutorialGuide;
        switch (cue)
        {
            case Cue.DrawRoute:
            case Cue.Dodge:
                guide.ShowDrag(route);
                break;
            case Cue.LockIn:
                guide.ShowTap(hud.LockInButton);
                break;
            case Cue.SelectUnit:
            case Cue.UseAbility:
                guide.ShowTap(GridSystem.GetNearestGridCell(Soldier));
                break;
            case Cue.PickTarget:
                guide.ShowTap(GameLoop.gridCoordToWorld(TutorialSession.GrenadeTarget));
                break;
            case Cue.DismissLesson:
                guide.ShowTap(hud.LessonDismissButton);
                break;
            default:
                guide.Hide();
                break;
        }
    }

    private Cue PlanCue()
    {
        GameObject soldier = Soldier;
        PlanMovement planner = PlanMovement.Instance;
        if (soldier == null || planner?.plans == null)
            return Cue.None;

        // A unit has no plan entry until it is first selected.
        bool planned = planner.plans.TryGetValue(soldier, out var plan);
        List<Vector3> cells = plan.Item2;
        if (TutorialSession.Current == Lesson.UsingAbilities)
        {
            if (planned && plan.Item1 && cells.Count >= 2
                && GridSystem.ConvertToGridCoords(cells[1]) == TutorialSession.GrenadeTarget)
                return Cue.LockIn;
            if (planner.selectedUnit != soldier)
                return Cue.SelectUnit;
            return plan.Item1 ? Cue.PickTarget : Cue.UseAbility;
        }

        if (planned && !plan.Item1 && cells.Count > 1 && route != null
            && GridSystem.ConvertToGridCoords(cells[^1]) == GridSystem.ConvertToGridCoords(route[^1]))
            return Cue.LockIn;
        return Cue.DrawRoute;
    }

    private void LeaveTutorial()
    {
        Resume();
        GameHUDController.Instance?.TutorialGuide?.Hide();
        GameHUDController.Instance?.SetLessonPopup(string.Empty);
        GameLoop.Instance?.ExitToMainMenu();
    }

    public bool PauseBeforeShot(GameObject shooter)
    {
        if (explainedFire || TutorialSession.Current != Lesson.Battling || shooter != Soldier)
            return false;

        explainedFire = true;
        pausedSpeed = Time.timeScale;
        Time.timeScale = 0f;
        ShowPopup(AutoShootLesson, "Got it", TutorialLessonFigure.Kind.AutoFire);
        return true;
    }

    private void Resume()
    {
        if (pausedSpeed.HasValue)
            Time.timeScale = pausedSpeed.Value;
        pausedSpeed = null;
        popupOpen = false;
    }

    private void ShowPopup(string text, string button, TutorialLessonFigure.Kind figure)
    {
        popupOpen = true;
        GameHUDController.Instance.SetLessonPopup(text, button, Resume, figure);
    }

    public IEnumerator EndLesson()
    {
        switch (TutorialSession.Current)
        {
            case Lesson.Battling:
                ShowPopup("Battling complete", "Next lesson", TutorialLessonFigure.Kind.None);
                break;
            case Lesson.UsingAbilities:
                ShowPopup(EnemyDodgedLesson, "Next lesson", TutorialLessonFigure.Kind.ForcedDodge);
                break;
            case Lesson.DodgingAbilities:
                ShowPopup(ClosingLesson, "Finish", TutorialLessonFigure.Kind.FullCrews);
                break;
        }
        while (popupOpen)
            yield return null;
        if (TutorialSession.Current == Lesson.DodgingAbilities)
            GameLoop.Instance.FinishTutorial();
    }

    private static List<Vector3> Route(params Vector2Int[] cells)
    {
        List<Vector3> path = new(cells.Length);
        foreach (Vector2Int cell in cells)
            path.Add(GameLoop.gridCoordToWorld(cell));
        return path;
    }

    public PathsDict CreateEnemyPlan()
    {
        GameObject enemy = GameLoop.GetTeamUnits(GameLoop.OpponentTeamIndex)[0];
        PathsDict plans = new();
        plans[enemy] = TutorialSession.Current == Lesson.DodgingAbilities
            ? (true, Route(new(9, 5), new(9, 1)))
            : (false, new List<Vector3> { GridSystem.GetNearestGridCell(enemy) });
        return plans;
    }

    public PathsDict CreateEnemyDodge(IReadOnlyCollection<GameObject> alerted)
    {
        PathsDict dives = new();
        foreach (GameObject enemy in alerted)
            dives[enemy] = (false, Route(new(7, 6), new(6, 6), new(5, 6)));
        return dives;
    }
}
