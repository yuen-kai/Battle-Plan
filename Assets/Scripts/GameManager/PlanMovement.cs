using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

public partial class PlanMovement : MonoBehaviour
{
    private List<GameObject> teamCharacters = new();

    // All living local-team units; during a dodge window the non-alerted ones still reserve their cells.
    private List<GameObject> reservationUnits = new();
    public GameObject selectedUnit;
    private bool useUnitCards;
    private int planningRangeOverride = -1;

    public PathsDict plans = new();
    public List<Vector3> currentPlan = new();

    private GameObject planVisualsFolder;
    private Dictionary<GameObject, PathRibbon> planVisuals = new();
    private readonly RouteLaneMap laneMap = new();

    public PathRibbon currentRibbon;

    private GameObject moveOverlay;

    private System.Action<PathsDict, int> planningCallback;
    private System.Action<int> planningUnlockCallback;
    private bool planningActive;
    private bool planningInitialized;
    private bool planningSubmitted;
    private bool planningLockPending;
    private bool planningUnlockPending;
    private bool lockInAvailable;

    // Unlike the commit chip there is no lock/unlock protocol: the server takes a dive once and closes the window.
    private bool dodgeCommitAvailable;
    private int planningSessionVersion;
    private int planningRoundToken = -1;
    private int planningCommitVersion;
    private double planningEndTime;
    private PathsDict potentialCameraGesturePlans;
    private GameObject potentialCameraGestureSelection;

    [SerializeField]
    private GameObject moveOverlayCellPrefab;

    private static float cellSize => GameLoop.cellSize;

    // The sandbox and replay branches command both crews from one planning session.
    private static bool DualControl => SandboxSession.IsActive || GameLoop.BranchControlActive;

    private static int LocalTeamIndex =>
        GameLoop.Instance != null ? GameLoop.Instance.LocalTeamIndex : -1;

    private static int TeamOf(GameObject unit)
    {
        Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
        return identity != null ? identity.TeamIndex : -1;
    }

    // A second finger can arrive after single-finger edits; the camera gesture restores this snapshot so
    // that work never becomes an order.
    public void BeginPotentialCameraGesture()
    {
        if (!CanEditPlan || potentialCameraGesturePlans != null)
            return;

        potentialCameraGesturePlans = ClonePlans(plans);
        potentialCameraGestureSelection = selectedUnit;
    }

    public void RestorePotentialCameraGesture()
    {
        if (potentialCameraGesturePlans == null)
            return;

        PathSelection.Instance?.CancelCurrentDrag();
        if (!CanEditPlan)
        {
            FinishPotentialCameraGesture();
            return;
        }

        plans = potentialCameraGesturePlans;
        selectedUnit = potentialCameraGestureSelection;
        potentialCameraGesturePlans = null;
        potentialCameraGestureSelection = null;
        currentPlan =
            selectedUnit != null && plans.TryGetValue(selectedUnit, out (bool, List<Vector3>) plan)
                ? plan.Item2
                : new List<Vector3>();

        GameHUDController.Instance?.ClearTargetFeedback();
        if (selectedUnit != null)
        {
            ApplySelectedUnitModeVisuals();
        }
        else
        {
            Destroy(moveOverlay);
            moveOverlay = null;
            RefreshAllRibbons();
            RefreshAbilityIndicators();
        }
        RefreshUnitCards();
    }

    public void FinishPotentialCameraGesture()
    {
        potentialCameraGesturePlans = null;
        potentialCameraGestureSelection = null;
    }

    private static PathsDict ClonePlans(PathsDict source)
    {
        PathsDict clone = new();
        if (source == null)
            return clone;

        foreach (KeyValuePair<GameObject, (bool, List<Vector3>)> entry in source)
        {
            clone[entry.Key] = (
                entry.Value.Item1,
                entry.Value.Item2 != null ? new List<Vector3>(entry.Value.Item2) : null
            );
        }
        return clone;
    }

    public static PlanMovement Instance { get; private set; }

    // Read by the commit chip's deferred teardown, which must not close a session that opened while it waited.
    public bool IsPlanningSessionOpen => planningActive;

    public bool IsRoundPlanningOpen => planningActive && planningInitialized && useUnitCards;
    public bool CanEditPlan => planningActive && planningInitialized && !planningSubmitted;
    public bool CanUnlockPlan => IsCommitAcknowledged && !HasPlanningDeadlineElapsed();

    // The server stops honouring unlock requests at the planning deadline, so this alone does not mean Unlock is offered.
    private bool IsCommitAcknowledged =>
        planningActive
        && planningInitialized
        && planningSubmitted
        && !planningLockPending
        && !planningUnlockPending
        && lockInAvailable;

    // Includes in-progress routes; read by the dodge shield preview since a dive cancels the diver's ability.
    public bool HasMovementOrderFor(GameObject unit) =>
        unit != null
        && plans.TryGetValue(unit, out (bool, List<Vector3>) plan)
        && GameLoop.IsValidDodgeMovementPlan(plan.Item1, plan.Item2);

    private GameObject HighlightedUnit => CanEditPlan ? selectedUnit : null;

    void Awake()
    {
        Instance = this;
    }

    void OnEnable()
    {
        Instance = this;
    }

    void OnDisable()
    {
        EndPlanningSession();
        if (Instance == this)
            Instance = null;
    }

    public IEnumerator StartPlanning(
        System.Action<PathsDict, int> callback,
        double endTime,
        List<GameObject> units = null,
        int range = -1,
        bool allowLockIn = false,
        System.Action<int> unlockCallback = null,
        int planningRound = -1
    )
    {
        if (planningActive || planningInitialized)
            EndPlanningSession();
        selectedUnit = null;
        currentPlan = new List<Vector3>();
        int sessionVersion = ++planningSessionVersion;

        planningCallback = callback;
        planningActive = true;
        planningInitialized = false;
        planningSubmitted = false;
        planningLockPending = false;
        planningUnlockPending = false;
        lockInAvailable = allowLockIn && units == null;
        dodgeCommitAvailable = units != null && DualControl;
        planningUnlockCallback = unlockCallback;
        planningRoundToken = planningRound;
        planningCommitVersion = 0;
        planningEndTime = endTime;
        useUnitCards = units == null;
        planningRangeOverride = range;
        GameHUDController.Instance?.HidePlanningCommit();
        teamCharacters = units ?? PopulateTeamCharacters();
        reservationUnits = units == null ? teamCharacters : PopulateTeamCharacters();
        while (
            sessionVersion == planningSessionVersion
            &&
            planningActive
            && units == null
            && teamCharacters.Count < ExpectedTeamCharacterCount
            && NetworkManager.Singleton != null
            && NetworkManager.Singleton.IsListening
            && NetworkManager.Singleton.ServerTime.Time < endTime
        )
        {
            // Unit spawns and TeamIndex NetworkVariables can arrive just after the phase RPC.
            yield return null;
            if (!TryRefreshTeamCharactersForSession(sessionVersion))
                yield break;
        }

        if (!planningActive || sessionVersion != planningSessionVersion)
            yield break;

        InitializeVisuals();
        planningInitialized = true;
        ApplySeededPlans(units == null);
        GameHUDController.Instance?.ClearTargetFeedback();
        RefreshUnitCards();
        if (lockInAvailable)
            GameHUDController.Instance?.ShowPlanningCommitReady();
        else if (dodgeCommitAvailable)
            GameHUDController.Instance?.ShowDodgeCommitReady();
        else
            GameHUDController.Instance?.HidePlanningCommit();

        NetworkManager networkManager = NetworkManager.Singleton;
        float timer;
        while (
            sessionVersion == planningSessionVersion
            &&
            planningActive
            && networkManager != null
            && (timer = (float)(endTime - networkManager.ServerTime.Time)) > 0
        )
        {
            GameHUDController.Instance?.SetTimer(timer, units != null);
            if (!CanEditPlan || SandboxSession.IsBoardEditLive || ReplayViewer.IsViewing)
            {
                // Board-edit mode spends the same drag on moving units, and can still be on during a dodge drag.
                PathSelection.Instance?.CancelCurrentDrag();
            }
            else if (selectedUnit == null)
            {
                if (Mouse.PrimaryPointerDown)
                    PathSelection.Instance?.TryStartPath();
            }
            else if (!plans[selectedUnit].Item1)
            {
                PathSelection.Instance.MovementSelection(range);
            }
            else
            {
                AbilitySelection();
            }

            if (ShouldCommitTutorialDodgeNow())
                SubmitCurrentPlan(sessionVersion);

            yield return null;
        }

        if (!planningActive || sessionVersion != planningSessionVersion)
            yield break;

        // The phase outlives the order deadline while the server collects late submissions, so zero the timer here.
        GameHUDController.Instance?.SetTimer(0f);
        if (networkManager == null || !networkManager.IsListening)
        {
            EndPlanningSession();
            yield break;
        }

        if (!planningSubmitted)
            SubmitCurrentPlan(sessionVersion);
        else if (IsCommitAcknowledged)
            // The server rejects unlocks past the deadline.
            GameHUDController.Instance?.ShowPlanningCommitLocked();
    }

    private PathsDict seededPlans;

    public void SeedNextPlanning(PathsDict orders)
    {
        seededPlans = orders;
    }

    private void ApplySeededPlans(bool roundPlanning)
    {
        PathsDict seed = roundPlanning ? seededPlans : SandboxSession.TakeLoadedDives();
#if UNITY_EDITOR
        if (roundPlanning && seed == null)
            seed = SandboxLauncher.TakeComboOrders();
#endif
        if (roundPlanning && seed == null)
            seed = SandboxSession.TakeLoadedOrders();
        seededPlans = null;
        if (seed == null)
            return;

        foreach (GameObject unit in teamCharacters)
        {
            if (unit == null || !seed.TryGetValue(unit, out (bool, List<Vector3>) order))
                continue;
            plans[unit] = (order.Item1, new List<Vector3>(order.Item2));
            if (!order.Item1)
                EnsureRibbon(unit);
        }
        RefreshAllRibbons();
        RefreshAbilityIndicators();
        RefreshUnitCards();
    }

    private static int ExpectedTeamCharacterCount
    {
        get
        {
            if (!DualControl)
                return GameLoop.UnitsPerTeamThisMatch;

            int total = 0;
            for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
                total += GameLoop.UnitsForTeamThisMatch(teamIndex);
            return total;
        }
    }

    public bool TryLockIn()
    {
        if (Mouse.CameraGestureActive || !CanEditPlan)
            return false;

        if (TutorialSession.IsActive && TutorialDirector.Current?.ReadyToCommit != true)
            return false;

        if (dodgeCommitAvailable)
        {
            SubmitCurrentPlan(planningSessionVersion);
            return true;
        }

        if (!lockInAvailable)
            return false;

        List<GameObject> unaimedAbilityUnits = plans
            .Where(entry =>
            {
                if (!entry.Value.Item1)
                    return false;
                UnitData data = entry.Key?.GetComponent<Movement>()?.unitData;
                return data != null
                    && data.selectAbilitySquare
                    && (entry.Value.Item2 == null || entry.Value.Item2.Count < 2);
            })
            .Select(entry => entry.Key)
            .ToList();
        foreach (GameObject unit in unaimedAbilityUnits)
        {
            plans[unit] = (false, new List<Vector3> { GridSystem.GetNearestGridCell(unit) });
            ClearAbilityIndicator(unit);
        }
        if (unaimedAbilityUnits.Count > 0)
        {
            PathSelection.Instance?.CancelCurrentDrag();
            GameHUDController.Instance?.ClearTargetFeedback();
            ResetVisualPlan();
            ApplySelectedUnitModeVisuals();
            RefreshUnitCards();
        }

        SubmitCurrentPlan(planningSessionVersion);
        return true;
    }

    public bool TryUnlock()
    {
        if (Mouse.CameraGestureActive || !CanUnlockPlan)
            return false;

        if (planningUnlockCallback == null)
            return false;

        planningUnlockPending = true;
        PathSelection.Instance?.CancelCurrentDrag();
        GameHUDController.Instance?.ShowPlanningCommitUnlocking();
        planningUnlockCallback.Invoke(planningCommitVersion);
        return true;
    }

    public void NotifyPlanningCommitAccepted(int planningRound, int commitVersion)
    {
        if (
            !IsCurrentPlanningCommit(planningRound, commitVersion)
            || !planningSubmitted
            || !planningLockPending
        )
        {
            return;
        }

        planningLockPending = false;
        // A deadline auto-submit is acknowledged after unlocking has closed.
        if (HasPlanningDeadlineElapsed())
            GameHUDController.Instance?.ShowPlanningCommitLocked();
        else
            GameHUDController.Instance?.ShowPlanningCommitWaiting();
    }

    public void NotifyPlanningCommitRetracted(int planningRound, int commitVersion)
    {
        if (
            !IsCurrentPlanningCommit(planningRound, commitVersion)
            || !planningSubmitted
            || !planningUnlockPending
        )
        {
            return;
        }

        planningSubmitted = false;
        planningLockPending = false;
        planningUnlockPending = false;
        if (HasPlanningDeadlineElapsed())
        {
            SubmitCurrentPlan(planningSessionVersion);
            return;
        }

        GameHUDController.Instance?.SetCardsInteractable(true);
        GameHUDController.Instance?.ShowPlanningCommitReady();
        RestoreEditablePlanningVisuals();
    }

    public void NotifyPlanningCommitFinalized(int planningRound)
    {
        if (
            !planningActive
            || !lockInAvailable
            || planningRound != planningRoundToken
        )
        {
            return;
        }

        planningSubmitted = true;
        planningLockPending = false;
        planningUnlockPending = false;
        lockInAvailable = false;
        PathSelection.Instance?.CancelCurrentDrag();
        ShowCommittedPlanningVisuals();
        GameHUDController.Instance?.SetCardsInteractable(false);
        GameHUDController.Instance?.ShowPlanningCommitLocked();
    }

    private bool IsCurrentPlanningCommit(int planningRound, int commitVersion)
    {
        return planningActive
            && lockInAvailable
            && planningRound == planningRoundToken
            && commitVersion == planningCommitVersion;
    }

    private bool HasPlanningDeadlineElapsed()
    {
        NetworkManager networkManager = NetworkManager.Singleton;
        return networkManager != null
            && networkManager.IsListening
            && HasPlanningDeadlineElapsed(networkManager.ServerTime.Time, planningEndTime);
    }

    public static bool HasPlanningDeadlineElapsed(double serverTime, double endTime)
    {
        return serverTime >= endTime;
    }

    public void EndPlanningSession(bool hideCommit = true)
    {
        planningSessionVersion++;
        planningActive = false;
        planningInitialized = false;
        planningSubmitted = true;
        planningLockPending = false;
        planningUnlockPending = false;
        planningCallback = null;
        planningUnlockCallback = null;
        lockInAvailable = false;
        dodgeCommitAvailable = false;
        planningRoundToken = -1;
        planningEndTime = 0d;
        FinishPotentialCameraGesture();
        PathSelection.Instance?.CancelCurrentDrag();
        ClearVisuals();
        GameHUDController.Instance?.SetTimer(0f);
        if (hideCommit)
            GameHUDController.Instance?.HidePlanningCommit();
    }

    private float? tutorialDodgeCommitAt;

    // A finished tutorial dodge stays on the board for a moment after release; redrawing it restarts the wait.
    private bool ShouldCommitTutorialDodgeNow()
    {
        if (
            !TutorialSession.IsActive
            || useUnitCards
            || planningSubmitted
            || TutorialDirector.Current?.ReadyToCommit != true
        )
        {
            tutorialDodgeCommitAt = null;
            return false;
        }
        // Only an actual gameplay-pointer release commits. A camera gesture suppresses the pointer
        // and must not look like the release of the route it cancelled.
        if (Mouse.PrimaryPointerUp && selectedUnit != null)
            tutorialDodgeCommitAt ??= Time.time + TutorialDirector.PlayerDodgeDelaySeconds;

        return !Mouse.PrimaryPointerHeld && Time.time >= tutorialDodgeCommitAt;
    }

    private void SubmitCurrentPlan(int sessionVersion)
    {
        if (
            sessionVersion != planningSessionVersion
            || !planningActive
            || planningSubmitted
        )
            return;

        // Routes may rest on a team-mate's destination; settle them before sending.
        PathSelection.Instance?.CancelCurrentDrag();
        TrimAllRoutesToFreeCells();

        SandboxSession.BoardEditActive = false;

        bool showCommitState = lockInAvailable;
        PathsDict submittedPlans = SplitOutOpponentPlans(plans);
        System.Action<PathsDict, int> callback = planningCallback;
        planningSubmitted = true;
        planningLockPending = showCommitState;
        planningUnlockPending = false;
        planningCommitVersion++;
        if (showCommitState)
        {
            ShowCommittedPlanningVisuals();
            GameHUDController.Instance?.SetCardsInteractable(false);
            GameHUDController.Instance?.ShowPlanningCommitSending();
        }
        else
        {
            planningActive = false;
            planningInitialized = false;
            planningCallback = null;
            ClearVisuals();
            GameHUDController.Instance?.SetTimer(0f);
            if (dodgeCommitAvailable)
                GameHUDController.Instance?.HidePlanningCommit();
        }

        NetworkManager networkManager = NetworkManager.Singleton;
        if (networkManager == null || !networkManager.IsListening)
        {
            if (showCommitState)
            {
                planningSubmitted = false;
                planningLockPending = false;
                GameHUDController.Instance?.SetCardsInteractable(true);
                GameHUDController.Instance?.ShowPlanningCommitReady();
                RestoreEditablePlanningVisuals();
            }
            else
            {
                GameHUDController.Instance?.HidePlanningCommit();
            }
            return;
        }
        callback?.Invoke(submittedPlans, planningCommitVersion);
    }

    // Submit paths only accept the sender's own team, so the host reads the opponent's half back server-side.
    private PathsDict SplitOutOpponentPlans(PathsDict allPlans)
    {
        if (!DualControl)
            return allPlans;

        int localTeamIndex = LocalTeamIndex;
        PathsDict ownPlans = new();
        PathsDict opponentPlans = new();
        foreach (KeyValuePair<GameObject, (bool, List<Vector3>)> entry in allPlans)
        {
            if (TeamOf(entry.Key) == localTeamIndex)
                ownPlans[entry.Key] = entry.Value;
            else
                opponentPlans[entry.Key] = entry.Value;
        }

        if (useUnitCards)
            SandboxSession.SetPendingEnemyPlan(opponentPlans);
        else
            SandboxSession.SetPendingEnemyDodge(opponentPlans);
        return ownPlans;
    }

    private void ShowCommittedPlanningVisuals()
    {
        if (moveOverlay != null)
        {
            moveOverlay.SetActive(false);
            Destroy(moveOverlay);
            moveOverlay = null;
        }
        RefreshAllRibbons();
        RefreshAbilityIndicators();
    }

    private void RestoreEditablePlanningVisuals()
    {
        if (!CanEditPlan)
            return;

        if (selectedUnit != null)
            ApplySelectedUnitModeVisuals();
        else
            RefreshAbilityIndicators();
        RefreshUnitCards();
    }
}
