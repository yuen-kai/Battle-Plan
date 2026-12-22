using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

[RequireComponent(typeof(UIDocument))]
public class GameHUDController : MonoBehaviour
{
    public static GameHUDController Instance { get; private set; }
    private static readonly string[] PlanningCommitStateClasses =
    {
        "planning-commit--ready",
        "planning-commit--sending",
        "planning-commit--waiting",
        "planning-commit--unlocking",
        "planning-commit--locked",
    };

    [SerializeField]
    private VisualTreeAsset unitCardTemplate;

    [SerializeField]
    private Camera boardCamera;

    [SerializeField]
    private AudioClip victorySting;

    [SerializeField]
    private AudioClip defeatSting;

    // Below this the bars would leave no usable board, so the fit is abandoned.
    private const float MinBoardViewportShare = 0.35f;

    private readonly UnitCardElement[] cards = new UnitCardElement[RosterRules.UnitsPerPlayer];
    private readonly UnitCardElement[] enemyCards =
        new UnitCardElement[RosterRules.UnitsPerPlayer];
    private bool cardsInteractable;
    private UIDocument document;
    private VisualElement root;
    private VisualElement screen;
    private VisualElement flash;
    private VisualElement cardsContainer;
    private VisualElement enemyCardsContainer;
    private VisualElement hudDock;
    private VisualElement hudDockRow;
    private VisualElement hudTop;
    private VisualElement enemyStatusStrip;
    private VisualElement phaseNotch;
    private VisualElement hillStatusReadout;
    private VisualElement escortStatusReadout;
    private VisualElement escortAlert;
    private VisualElement deploymentOverlay;
    private VisualElement resultsOverlay;
    private VisualElement resultsPanel;
    private VisualElement resultsDivider;
    private Label resultsDecider;
    private Label resultsHeadline;
    private MatchVerdictScreen matchVerdict;
    private Coroutine matchVerdictCoroutine;
    private Label phaseLabel;
    private Label timerLabel;
    private Label boardCountdown;
    private float dodgeStartSeconds;
    private Label hillStatusLabel;
    private Label escortStatusKey;
    private Label escortStatusLabel;
    private Label escortAlertLabel;
    private Label escortAlertDetail;
    private Coroutine escortAlertCoroutine;
    private VisualElement escortBriefingOverlay;
    private EscortRoleBriefing escortBriefing;
    private Coroutine escortBriefingCoroutine;
    private Coroutine deploymentHandoffCoroutine;
    private Label deploymentStatus;
    private VisualElement matchIntro;
    private Label matchIntroOpponent;
    private IVisualElementScheduledItem matchIntroStep;
    private Label resultsStatus;
    private VisualElement resultsTrophies;
    private VisualElement resultsBucks;
    private Label targetFeedbackLabel;
    private VisualElement coachPrompt;
    private Label coachPromptLabel;
    private VisualElement lessonPopup;
    private Label lessonPopupLabel;
    private Button lessonPopupButton;
    private Action lessonDismissAction;
    private TutorialLessonFigure lessonFigure;
    private TutorialGuide tutorialGuide;
    private VisualElement planningCommit;
    private Label planningCommitStatus;
    private Button lockInButton;
    private VisualElement replayBar;
    private Button replayPrevButton;
    private Button replayNextButton;
    private Slider replayScrubber;
    private Action<int> replayStepAction;
    private Action<float> replayScrubAction;
    private Button[] replayLayerButtons;
    private Action<ReplayPlanLayer> replayLayerAction;
    private Button watchReplayButton;
    private Action watchReplayAction;
    private Button playAgainButton;
    private Button mainMenuButton;
    private VisualElement reportReveal;
    private VisualElement reportBoardElement;
    private VisualElement reportOrders;
    private Label reportEmpty;
    private Label reportRoundLabel;
    private Label reportSummary;
    private Button reportPrevButton;
    private Button reportNextButton;
    private BattleReportBoard reportBoard;
    private BattleReport activeReport;
    private int reportRoundIndex;
    private int reportLocalTeamIndex;
    private Button exitMatchButton;
    private Button settingsButton;
    private VisualElement settingsOverlay;
    private VisualElement settingsPanel;
    private Button settingsCloseButton;
    private SettingsPanelBinder settings;
    private VisualElement activeOverlay;
    private VisualElement rejoinNotice;
    private Label rejoinNoticeTitle;
    private Label rejoinNoticeStatus;
    private Action playAgainAction;
    private Action mainMenuAction;
    private Action exitMatchAction;
    private Coroutine flashCoroutine;
    private Coroutine rejoinNoticeCoroutine;
    private bool callbacksRegistered;
    private bool timerSuppressed;

    public string HillStatusText => hillStatusLabel?.text ?? string.Empty;
    public string EscortAlertText => escortAlertLabel?.text ?? string.Empty;
    public string EscortBriefingRoleText => escortBriefing?.RoleText ?? string.Empty;
    public bool EscortBriefingVisible => escortBriefingCoroutine != null;
    public string EscortAlertDetailText => escortAlertDetail?.text ?? string.Empty;
    public string EscortStatusText =>
        $"{escortStatusKey?.text ?? string.Empty} · {escortStatusLabel?.text ?? string.Empty}";
    public string RejoinNoticeText => rejoinNoticeStatus?.text ?? string.Empty;
    public TutorialGuide TutorialGuide => tutorialGuide;
    public VisualElement LockInButton => lockInButton;
    public VisualElement LessonDismissButton => lessonPopupButton;
    public bool LessonPopupVisible => lessonPopup != null && !lessonPopup.ClassListContains("hidden");

    private void OnEnable()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("[GameHUDController] Multiple active HUD controllers were found.");
            enabled = false;
            return;
        }
        Instance = this;

        document = GetComponent<UIDocument>();
        root = document != null ? document.rootVisualElement : null;
        if (root == null)
        {
            Debug.LogError("[GameHUDController] UIDocument has no visual tree.");
            Instance = null;
            return;
        }

        root.pickingMode = PickingMode.Ignore;
        if (boardCamera == null)
            boardCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        CacheElements();
        RegisterCallbacks();
        BuildCards();
        ConsoleUiNavigation.ConfigureButtons(root);
        MobileDisplay.ConfigureScreen(document, ApplySafeAreaInsets);
        HideResults();
        CloseSettingsOverlay(false);
        ClearTargetFeedback();
        HideRejoinNotice();
        HidePlanningCommit();
        ShowDeployment();
        SetCardsInteractable(false);
        SetMatchSummary(MatchOptions.Current);
    }

    private void OnDisable()
    {
        UnregisterCallbacks();
        MobileDisplay.ForgetScreen(document);
        // A level chosen mid-match survives leaving it, even if the sheet never got closed.
        GameSettings.Flush();
        ReleaseBoardViewport();
        if (flashCoroutine != null)
        {
            StopCoroutine(flashCoroutine);
            flashCoroutine = null;
        }
        if (rejoinNoticeCoroutine != null)
        {
            StopCoroutine(rejoinNoticeCoroutine);
            rejoinNoticeCoroutine = null;
        }
        HideEscortRoleBriefing();
        HideMatchIntro();
        escortBriefing?.Dispose();
        escortBriefing = null;
        tutorialGuide?.Dispose();
        tutorialGuide = null;
        lessonFigure?.Dispose();
        lessonFigure = null;
        HideResults();
        matchVerdict?.Dispose();
        matchVerdict = null;
        flash?.RemoveFromClassList("hud-flash--active");

        foreach (UnitCardElement card in cards)
            card?.Dispose();
        foreach (UnitCardElement card in enemyCards)
            card?.Dispose();
        Array.Clear(cards, 0, cards.Length);
        Array.Clear(enemyCards, 0, enemyCards.Length);
        playAgainAction = null;
        mainMenuAction = null;
        exitMatchAction = null;
        activeOverlay = null;

        if (Instance == this)
            Instance = null;
    }

    private void CacheElements()
    {
        screen = RequireElement<VisualElement>("screen");
        flash = RequireElement<VisualElement>("hud-flash");
        cardsContainer = RequireElement<VisualElement>("unit-cards");
        enemyCardsContainer = RequireElement<VisualElement>("enemy-unit-cards");
        hudDock = RequireElement<VisualElement>("hud-dock");
        hudDockRow = RequireElement<VisualElement>("hud-dock-row");
        hudTop = RequireElement<VisualElement>("hud-top");
        enemyStatusStrip = RequireElement<VisualElement>("enemy-status-strip");
        phaseNotch = RequireElement<VisualElement>("phase-notch");
        deploymentOverlay = RequireElement<VisualElement>("deployment-overlay");
        resultsOverlay = RequireElement<VisualElement>("results-overlay");
        resultsPanel = RequireElement<VisualElement>("results-panel");
        resultsDivider = RequireElement<VisualElement>("results-divider");
        matchVerdict = new MatchVerdictScreen(resultsOverlay);
        if (!matchVerdict.IsUsable)
            Debug.LogError("[GameHUDController] The match verdict screen is missing parts.");
        phaseLabel = RequireElement<Label>("phase-label");
        timerLabel = RequireElement<Label>("timer-label");
        boardCountdown = RequireElement<Label>("board-countdown");
        hillStatusReadout = RequireElement<VisualElement>("hill-status-readout");
        hillStatusLabel = RequireElement<Label>("hill-status-label");
        escortStatusReadout = RequireElement<VisualElement>("escort-status-readout");
        escortStatusKey = RequireElement<Label>("escort-status-key");
        escortStatusLabel = RequireElement<Label>("escort-status-label");
        escortAlert = RequireElement<VisualElement>("escort-alert");
        escortAlertLabel = RequireElement<Label>("escort-alert-label");
        escortAlertDetail = RequireElement<Label>("escort-alert-detail");
        escortBriefingOverlay = RequireElement<VisualElement>("escort-briefing");
        escortBriefing = new EscortRoleBriefing(escortBriefingOverlay);
        if (!escortBriefing.IsUsable)
            Debug.LogError("[GameHUDController] The escort leg briefing is missing parts.");
        rejoinNotice = RequireElement<VisualElement>("rejoin-notice");
        rejoinNoticeTitle = RequireElement<Label>("rejoin-notice-title");
        rejoinNoticeStatus = RequireElement<Label>("rejoin-notice-status");
        deploymentStatus = RequireElement<Label>("deployment-status");
        matchIntro = RequireElement<VisualElement>("match-intro");
        matchIntroOpponent = RequireElement<Label>("match-intro-opponent");
        resultsDecider = RequireElement<Label>("results-decider");
        resultsHeadline = RequireElement<Label>("results-headline");
        resultsStatus = RequireElement<Label>("results-status");
        resultsTrophies = RequireElement<VisualElement>("results-trophies");
        resultsBucks = RequireElement<VisualElement>("results-bucks");
        playAgainButton = RequireElement<Button>("play-again-button");
        mainMenuButton = RequireElement<Button>("main-menu-button");
        reportReveal = RequireElement<VisualElement>("report-reveal");
        reportBoardElement = RequireElement<VisualElement>("report-board");
        reportOrders = RequireElement<VisualElement>("report-orders");
        reportEmpty = RequireElement<Label>("report-empty");
        reportRoundLabel = RequireElement<Label>("report-round-label");
        reportSummary = RequireElement<Label>("report-summary");
        reportPrevButton = RequireElement<Button>("report-prev-button");
        reportNextButton = RequireElement<Button>("report-next-button");
        reportBoard = new BattleReportBoard(reportBoardElement);
        targetFeedbackLabel = root.Q<Label>("target-feedback-label");
        coachPrompt = root.Q<VisualElement>("coach-prompt");
        coachPromptLabel = root.Q<Label>("coach-prompt-label");
        lessonPopup = root.Q<VisualElement>("lesson-popup");
        lessonPopupLabel = root.Q<Label>("lesson-popup-label");
        lessonPopupButton = root.Q<Button>("lesson-popup-button");
        lessonFigure = new TutorialLessonFigure(root.Q<VisualElement>("lesson-popup-figure"));
        tutorialGuide = new TutorialGuide(RequireElement<VisualElement>("tutorial-guide"), boardCamera);
        planningCommit = root.Q<VisualElement>("planning-commit");
        planningCommitStatus = root.Q<Label>("planning-commit-status");
        lockInButton = root.Q<Button>("lock-in-button");
        replayBar = root.Q<VisualElement>("replay-bar");
        replayPrevButton = root.Q<Button>("replay-prev-button");
        replayNextButton = root.Q<Button>("replay-next-button");
        replayScrubber = root.Q<Slider>("replay-scrubber");
        replayLayerButtons = new[]
        {
            root.Q<Button>("replay-layer-mine"),
            root.Q<Button>("replay-layer-enemy"),
            root.Q<Button>("replay-layer-both"),
        };
        watchReplayButton = root.Q<Button>("watch-replay-button");
        exitMatchButton = root.Q<Button>("exit-match-button");
        settingsButton = root.Q<Button>("settings-button");
        settingsOverlay = RequireElement<VisualElement>("settings-overlay");
        settingsPanel = RequireElement<VisualElement>("settings-panel");
        settingsCloseButton = RequireElement<Button>("settings-close-button");
        settings = new SettingsPanelBinder(settingsOverlay, nameof(GameHUDController));
    }

    private T RequireElement<T>(string elementName)
        where T : VisualElement
    {
        T element = root.Q<T>(elementName);
        if (element == null)
        {
            Debug.LogError(
                $"[GameHUDController] Missing required {typeof(T).Name} '{elementName}'."
            );
        }
        return element;
    }

    private void RegisterCallbacks()
    {
        if (callbacksRegistered)
            return;
        if (playAgainButton != null)
            playAgainButton.clicked += OnPlayAgainClicked;
        if (mainMenuButton != null)
            mainMenuButton.clicked += OnMainMenuClicked;
        if (reportPrevButton != null)
            reportPrevButton.clicked += OnReportPreviousClicked;
        if (reportNextButton != null)
            reportNextButton.clicked += OnReportNextClicked;
        resultsPanel?.RegisterCallback<KeyDownEvent>(OnResultsKeyDown);
        if (exitMatchButton != null)
            exitMatchButton.clicked += OnExitMatchClicked;
        if (settingsButton != null)
            settingsButton.clicked += ShowSettingsOverlay;
        if (settingsCloseButton != null)
            settingsCloseButton.clicked += HideSettingsOverlay;
        settings.Bind();
        if (lockInButton != null)
            lockInButton.clicked += OnLockInClicked;
        if (replayPrevButton != null)
            replayPrevButton.clicked += OnReplayPreviousClicked;
        if (replayNextButton != null)
            replayNextButton.clicked += OnReplayNextClicked;
        replayScrubber?.RegisterValueChangedCallback(OnReplayScrubbed);
        for (int i = 0; i < replayLayerButtons.Length; i++)
        {
            if (replayLayerButtons[i] != null)
                replayLayerButtons[i].clickable.clickedWithEventInfo += OnReplayLayerClicked;
        }
        if (watchReplayButton != null)
            watchReplayButton.clicked += OnWatchReplayClicked;
        cardsContainer?.contentContainer.RegisterCallback<GeometryChangedEvent>(
            OnCrewGeometryChanged
        );
        if (lessonPopupButton != null)
            lessonPopupButton.clicked += OnLessonDismissClicked;
        root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        // The bars resize on breakpoint or card changes, which the root's geometry event does not report.
        enemyStatusStrip?.RegisterCallback<GeometryChangedEvent>(OnChromeGeometryChanged);
        hudDock?.RegisterCallback<GeometryChangedEvent>(OnChromeGeometryChanged);
        root.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
        root.RegisterCallback<NavigationCancelEvent>(
            OnNavigationCancel,
            TrickleDown.TrickleDown
        );
        root.RegisterCallback<FocusInEvent>(OnFocusIn, TrickleDown.TrickleDown);
        callbacksRegistered = true;
    }

    private void UnregisterCallbacks()
    {
        if (!callbacksRegistered)
            return;
        if (playAgainButton != null)
            playAgainButton.clicked -= OnPlayAgainClicked;
        if (mainMenuButton != null)
            mainMenuButton.clicked -= OnMainMenuClicked;
        if (reportPrevButton != null)
            reportPrevButton.clicked -= OnReportPreviousClicked;
        if (reportNextButton != null)
            reportNextButton.clicked -= OnReportNextClicked;
        resultsPanel?.UnregisterCallback<KeyDownEvent>(OnResultsKeyDown);
        if (exitMatchButton != null)
            exitMatchButton.clicked -= OnExitMatchClicked;
        if (settingsButton != null)
            settingsButton.clicked -= ShowSettingsOverlay;
        if (settingsCloseButton != null)
            settingsCloseButton.clicked -= HideSettingsOverlay;
        settings.Unbind();
        if (lockInButton != null)
            lockInButton.clicked -= OnLockInClicked;
        if (replayPrevButton != null)
            replayPrevButton.clicked -= OnReplayPreviousClicked;
        if (replayNextButton != null)
            replayNextButton.clicked -= OnReplayNextClicked;
        replayScrubber?.UnregisterValueChangedCallback(OnReplayScrubbed);
        for (int i = 0; i < replayLayerButtons.Length; i++)
        {
            if (replayLayerButtons[i] != null)
                replayLayerButtons[i].clickable.clickedWithEventInfo -= OnReplayLayerClicked;
        }
        if (watchReplayButton != null)
            watchReplayButton.clicked -= OnWatchReplayClicked;
        cardsContainer?.contentContainer.UnregisterCallback<GeometryChangedEvent>(
            OnCrewGeometryChanged
        );
        if (lessonPopupButton != null)
            lessonPopupButton.clicked -= OnLessonDismissClicked;
        root.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        enemyStatusStrip?.UnregisterCallback<GeometryChangedEvent>(OnChromeGeometryChanged);
        hudDock?.UnregisterCallback<GeometryChangedEvent>(OnChromeGeometryChanged);
        root.UnregisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
        root.UnregisterCallback<NavigationCancelEvent>(
            OnNavigationCancel,
            TrickleDown.TrickleDown
        );
        root.UnregisterCallback<FocusInEvent>(OnFocusIn, TrickleDown.TrickleDown);
        callbacksRegistered = false;
    }

    private void BuildCards()
    {
        if (cardsContainer == null || enemyCardsContainer == null)
            return;

        cardsContainer.Clear();
        enemyCardsContainer.Clear();
        if (unitCardTemplate == null)
        {
            Debug.LogError(
                "[GameHUDController] Unit card template is not assigned; using fallback UI."
            );
        }
        for (int i = 0; i < cards.Length; i++)
        {
            VisualElement host =
                unitCardTemplate != null ? unitCardTemplate.Instantiate() : new VisualElement();
            host.name = $"unit-card-{i}";
            host.AddToClassList("unit-card-host");
            if (i == cards.Length - 1)
                host.AddToClassList("unit-card-host--last");
            cardsContainer.Add(host);
            cards[i] = new UnitCardElement(host, i);
        }

        for (int i = 0; i < enemyCards.Length; i++)
        {
            VisualElement host =
                unitCardTemplate != null ? unitCardTemplate.Instantiate() : new VisualElement();
            host.name = $"enemy-unit-card-{i}";
            host.AddToClassList("unit-card-host");
            host.AddToClassList("enemy-unit-card-host");
            if (i == enemyCards.Length - 1)
                host.AddToClassList("enemy-unit-card-host--last");
            enemyCardsContainer.Add(host);
            enemyCards[i] = new UnitCardElement(host, i, true);
        }
    }

    public void ConfigureCard(
        int cardIndex,
        UnitData data,
        bool hasAbility,
        int cooldownRoundsRemaining
    )
    {
        if (!TryGetCard(cardIndex, out UnitCardElement card))
            return;

        card.Configure(
            data,
            hasAbility,
            cooldownRoundsRemaining,
            () => PlanMovement.Instance?.TryActivateUnitCard(cardIndex)
        );
    }

    public void SetEnemyCardStatus(
        int cardIndex,
        UnitData data,
        bool hasAbility,
        int cooldownRoundsRemaining,
        float currentHealth,
        float maxHealth,
        bool alive,
        bool animate = false
    )
    {
        if (!TryGetEnemyCard(cardIndex, out UnitCardElement card))
            return;

        card.ConfigureEnemy(
            data,
            hasAbility,
            cooldownRoundsRemaining,
            currentHealth,
            maxHealth,
            alive,
            animate
        );
    }

    public void SetCardHealth(
        int cardIndex,
        float currentHealth,
        float maxHealth,
        bool alive,
        bool animate
    )
    {
        if (TryGetCard(cardIndex, out UnitCardElement card))
            card.SetHealth(currentHealth, maxHealth, alive, animate);
    }

    // Until ClearReplayCardHealth hands the cards back.
    public void SetReplayCardHealth(
        bool friendly,
        int cardIndex,
        float currentHealth,
        float maxHealth,
        bool alive,
        bool animate
    )
    {
        UnitCardElement card = null;
        bool found = friendly
            ? TryGetCard(cardIndex, out card)
            : TryGetEnemyCard(cardIndex, out card);
        if (found)
            card.ShowReplayHealth(currentHealth, maxHealth, alive, animate);
    }

    public void ClearReplayCardHealth()
    {
        foreach (UnitCardElement card in cards)
            card?.ClearReplayHealth();
        foreach (UnitCardElement card in enemyCards)
            card?.ClearReplayHealth();
    }

    public void SetCardsInteractable(bool interactable)
    {
        cardsInteractable = interactable;
        foreach (UnitCardElement card in cards)
            card?.SetInteractable(interactable);
        foreach (UnitCardElement card in enemyCards)
            card?.SetInteractable(interactable);

        ClearTargetFeedback();
    }

    public void ShowPlanningCommitReady()
    {
        SetPlanningCommitState("READY", "Lock in", true, "Lock current orders");
    }

    public void ShowPlanningCommitSending()
    {
        SetPlanningCommitState("SENDING", "Locking…", false, "Sending orders");
    }

    public void ShowPlanningCommitWaiting()
    {
        SetPlanningCommitState("WAITING", "Unlock", true, "Unlock to edit orders");
    }

    public void ShowPlanningCommitUnlocking()
    {
        SetPlanningCommitState("UNLOCKING", "Unlocking…", false, "Unlocking orders");
    }

    public void ShowPlanningCommitLocked()
    {
        SetPlanningCommitState("LOCKED", "Locked", false, "Orders are final");
    }

    public void ShowDodgeCommitReady()
    {
        SetPlanningCommitState("DODGE", "Confirm dive", true, "Commit this dodge and run the round");
    }

    public void HidePlanningCommit()
    {
        planningCommit?.AddToClassList("hidden");
        lockInButton?.SetEnabled(false);
    }

    private void SetPlanningCommitState(
        string status,
        string buttonText,
        bool buttonEnabled,
        string tooltip
    )
    {
        if (planningCommit != null)
        {
            foreach (string existingClass in PlanningCommitStateClasses)
                planningCommit.RemoveFromClassList(existingClass);

            string nextStateClass = status switch
            {
                "READY" or "DODGE" => "planning-commit--ready",
                "SENDING" => "planning-commit--sending",
                "WAITING" => "planning-commit--waiting",
                "UNLOCKING" => "planning-commit--unlocking",
                "LOCKED" => "planning-commit--locked",
                _ => string.Empty,
            };
            if (!string.IsNullOrEmpty(nextStateClass))
                planningCommit.AddToClassList(nextStateClass);
        }
        if (planningCommitStatus != null)
            planningCommitStatus.text = status;
        if (lockInButton != null)
        {
            lockInButton.text = buttonText;
            lockInButton.tooltip = tooltip;
            lockInButton.SetEnabled(buttonEnabled);
        }
        planningCommit?.RemoveFromClassList("hidden");
    }

    private void OnLockInClicked()
    {
        PlanMovement planner = PlanMovement.Instance;
        if (planner == null)
            return;

        if (planner.CanUnlockPlan)
            planner.TryUnlock();
        else
            planner.TryLockIn();
    }

    public void SetTargetFeedback(string message, bool isError = true)
    {
        if (targetFeedbackLabel == null)
            return;

        bool visible = !string.IsNullOrWhiteSpace(message);
        targetFeedbackLabel.text = visible ? message : string.Empty;
        targetFeedbackLabel.EnableInClassList("hidden", !visible);
        targetFeedbackLabel.EnableInClassList("target-feedback--visible", visible);
        targetFeedbackLabel.EnableInClassList("target-feedback--error", visible && isError);
        targetFeedbackLabel.EnableInClassList("target-feedback--success", visible && !isError);
        targetFeedbackLabel.EnableInClassList("label--danger", visible && isError);
    }

    public void ClearTargetFeedback()
    {
        SetTargetFeedback(string.Empty, false);
    }

    public void SetTutorialTitle(string progress, string title)
    {
        phaseLabel.style.display = DisplayStyle.None;
        Label counter = phaseNotch.Q<Label>("lesson-progress");
        Label heading = phaseNotch.Q<Label>("lesson-title");
        counter.text = progress;
        heading.text = title;
        counter.RemoveFromClassList("hidden");
        heading.RemoveFromClassList("hidden");
    }

    public void SetCoachPrompt(string message)
    {
        if (coachPrompt == null || coachPromptLabel == null)
            return;

        bool visible = !string.IsNullOrWhiteSpace(message);
        coachPromptLabel.text = visible ? message : string.Empty;
        coachPrompt.EnableInClassList("hidden", !visible);
        coachPrompt.EnableInClassList("coach-prompt--visible", visible);
    }

    public void SetLessonPopup(
        string message,
        string dismissLabel = "Got it",
        Action onDismiss = null,
        TutorialLessonFigure.Kind figure = TutorialLessonFigure.Kind.None
    )
    {
        if (lessonPopup == null || lessonPopupLabel == null)
            return;

        bool visible = !string.IsNullOrWhiteSpace(message);
        lessonDismissAction = visible ? onDismiss : null;
        lessonPopupLabel.text = visible ? message : string.Empty;
        lessonFigure?.Show(visible ? figure : TutorialLessonFigure.Kind.None);
        lessonPopup.EnableInClassList("hidden", !visible);
        lessonPopup.EnableInClassList("lesson-popup--visible", visible);
        if (lessonPopupButton != null)
            lessonPopupButton.text = dismissLabel;
    }

    private void OnLessonDismissClicked()
    {
        Action dismiss = lessonDismissAction;
        SetLessonPopup(string.Empty);
        dismiss?.Invoke();
    }

    // The planner pushes values every frame, so suppression lives here rather than at the source.
    public void SuppressTimer(bool suppressed)
    {
        if (timerSuppressed == suppressed)
            return;

        if (suppressed)
            SetTimer(0f);
        timerSuppressed = suppressed;
    }

    public void SetFieldedCardCount(int fieldedCount, int enemyFieldedCount = -1)
    {
        int enemyCount = enemyFieldedCount < 0 ? fieldedCount : enemyFieldedCount;
        for (int i = 0; i < cards.Length; i++)
            cards[i]?.Root?.EnableInClassList("hidden", i >= fieldedCount);
        for (int i = 0; i < enemyCards.Length; i++)
            enemyCards[i]?.Root?.EnableInClassList("hidden", i >= enemyCount);
    }

    public VisualElement GetCardElement(int cardIndex)
    {
        return TryGetCard(cardIndex, out UnitCardElement card) ? card.Root : null;
    }

    public void SetCardDisabled(int cardIndex, bool disabled)
    {
        if (TryGetCard(cardIndex, out UnitCardElement card))
            card.SetDisabled(disabled);
    }

    public void SetCardAbilityCooldown(int cardIndex, int remainingRounds)
    {
        if (TryGetCard(cardIndex, out UnitCardElement card))
            card.SetAbilityCooldown(remainingRounds);
    }

    public void SetCardPlanningState(int cardIndex, bool selected, bool abilityMode)
    {
        if (TryGetCard(cardIndex, out UnitCardElement card))
            card.SetPlanningState(selected, abilityMode);
    }

    public void SetEnemyCardPlanningState(int cardIndex, bool selected, bool abilityMode)
    {
        if (TryGetEnemyCard(cardIndex, out UnitCardElement card))
            card.SetPlanningState(selected, abilityMode);
    }

    public void ClearCardPlanningStates()
    {
        foreach (UnitCardElement card in cards)
            card?.SetPlanningState(false, false);
        foreach (UnitCardElement card in enemyCards)
            card?.SetPlanningState(false, false);
    }

    // === SANDBOX DOCK (dev tool) ===

    public VisualElement Root => root;

    public VisualElement CardsStrip => cardsContainer;

    public VisualElement EnemyCardsStrip => enemyCardsContainer;

    public void EnableSandboxEnemyCardPresses()
    {
        for (int cardIndex = 0; cardIndex < enemyCards.Length; cardIndex++)
        {
            int slot = cardIndex;
            enemyCards[cardIndex]?.EnableSandboxCommand(
                () => PlanMovement.Instance?.TryActivateEnemyUnitCard(slot)
            );
            // A card that was a readout when the round opened missed the phase's interactable request.
            enemyCards[cardIndex]?.SetInteractable(cardsInteractable);
        }
    }

    public void SetSandboxCrewControls(bool enemyStrip, int fieldedCount, Action<int> onOpenSlot)
    {
        UnitCardElement[] strip = enemyStrip ? enemyCards : cards;
        for (int cardIndex = 0; cardIndex < strip.Length; cardIndex++)
        {
            int slot = cardIndex;
            strip[cardIndex]?.SetSandboxSlotAction(
                cardIndex < fieldedCount ? () => onOpenSlot(slot) : null
            );
        }
    }

    public void SetPhase(string message, MessagePerspective perspective)
    {
        if (phaseLabel == null)
            return;

        if (message == GameLoop.ThreatenedDodgeGuidance && screen.ClassListContains("mobile-match"))
        {
            message = "Dodging";
            perspective = MessagePerspective.Neutral;
        }
        phaseLabel.text = message ?? string.Empty;
        phaseLabel.EnableInClassList(
            "phase-label--friendly",
            perspective == MessagePerspective.Friendly
        );
        phaseLabel.EnableInClassList("phase-label--enemy", perspective == MessagePerspective.Enemy);
        phaseLabel.EnableInClassList(
            "phase-label--neutral",
            perspective == MessagePerspective.Neutral
        );
    }

    public void SetTimer(float seconds, bool dodging = false)
    {
        if (timerLabel == null || timerSuppressed)
            return;

        int displayedSeconds = Mathf.Max(0, Mathf.CeilToInt(seconds));
        timerLabel.text = displayedSeconds > 0 ? displayedSeconds.ToString() : string.Empty;
        bool urgent = displayedSeconds > 0 && displayedSeconds <= 5;
        phaseNotch.EnableInClassList("phase-notch--urgent", urgent);
        bool dodgeActive = dodging && displayedSeconds > 0;
        if (!dodgeActive)
            dodgeStartSeconds = 0f;
        else if (dodgeStartSeconds == 0f)
            dodgeStartSeconds = seconds;

        bool announce = dodgeActive && dodgeStartSeconds - seconds < 0.6f;
        boardCountdown.text = announce ? "DODGE" : (dodgeActive || urgent ? timerLabel.text : string.Empty);
        boardCountdown.EnableInClassList("board-countdown--dodge", dodgeActive);
        boardCountdown.EnableInClassList("board-countdown--announce", announce);
        boardCountdown.EnableInClassList(
            "board-countdown--pulse",
            !dodgeActive && urgent && displayedSeconds - seconds < 0.25f
        );
    }

    public void Flash(MessagePerspective perspective, float duration = 0.2f)
    {
        if (flash == null)
            return;

        Color color =
            perspective == MessagePerspective.Friendly
                ? TeamPalette.FlashFriendly
                : (
                    perspective == MessagePerspective.Enemy
                        ? TeamPalette.FlashEnemy
                        : TeamPalette.FlashNeutral
                );
        flash.style.backgroundColor = color;

        if (flashCoroutine != null)
            StopCoroutine(flashCoroutine);
        flashCoroutine = StartCoroutine(FlashRoutine(Mathf.Max(0.01f, duration)));
    }

    private IEnumerator FlashRoutine(float duration)
    {
        flash.AddToClassList("hud-flash--active");
        yield return new WaitForSecondsRealtime(duration);
        flash.RemoveFromClassList("hud-flash--active");
        flashCoroutine = null;
    }

    public void SetMatchSummary(MatchOptions options)
    {
        options = options.Sanitized();
        bool showHillStatus = options.IsKingOfTheHill;
        root?.EnableInClassList("koth", showHillStatus);
        hillStatusReadout?.AddToClassList("hidden");
        if (showHillStatus && hillStatusLabel != null)
        {
            SetHillControl(
                GameLoop.Instance != null ? GameLoop.Instance.HillControl : HillControlState.Empty
            );
        }

        bool showEscortStatus = options.IsEscort;
        root?.EnableInClassList("escort", showEscortStatus);
        if (!showEscortStatus)
        {
            escortStatusReadout?.AddToClassList("hidden");
            HideEscortAlert();
            HideEscortRoleBriefing();
            return;
        }

        SetEscortState(
            GameLoop.Instance != null ? GameLoop.Instance.EscortStatus : EscortState.Empty,
            GameLoop.Instance != null ? GameLoop.Instance.LocalTeamIndex : -1
        );
    }

    // Retires the deployment overlay here; the first phase message only arrives after the briefing.
    public void ShowEscortRoleBriefing(
        EscortRole role,
        int legNumber,
        bool coinFlip,
        float seconds,
        float coverSeconds
    )
    {
        if (escortBriefing == null || !escortBriefing.IsUsable)
            return;

        if (escortBriefingCoroutine != null)
            StopCoroutine(escortBriefingCoroutine);
        if (deploymentHandoffCoroutine != null)
            StopCoroutine(deploymentHandoffCoroutine);

        deploymentHandoffCoroutine = StartCoroutine(RetireDeploymentBehindBriefing());
        escortBriefingCoroutine = StartCoroutine(
            RunEscortRoleBriefing(role, legNumber, coinFlip, seconds, coverSeconds)
        );
    }

    private IEnumerator RunEscortRoleBriefing(
        EscortRole role,
        int legNumber,
        bool coinFlip,
        float seconds,
        float coverSeconds
    )
    {
        yield return escortBriefing.Play(role, legNumber, coinFlip, seconds, coverSeconds);
        escortBriefingCoroutine = null;
    }

    // Waits until the briefing is opaque, or the board shows through its fade-in.
    private IEnumerator RetireDeploymentBehindBriefing()
    {
        yield return new WaitForSecondsRealtime(EscortRoleBriefing.EntrySeconds);
        HideDeployment();
        deploymentHandoffCoroutine = null;
    }

    public void HideEscortRoleBriefing()
    {
        if (escortBriefingCoroutine != null)
        {
            StopCoroutine(escortBriefingCoroutine);
            escortBriefingCoroutine = null;
        }
        if (deploymentHandoffCoroutine != null)
        {
            StopCoroutine(deploymentHandoffCoroutine);
            deploymentHandoffCoroutine = null;
        }
        escortBriefing?.Hide();
    }

    public void ShowEscortClockCall(string message, float seconds = 2.6f)
    {
        ShowEscortAlert(message, null, false, seconds);
        Flash(MessagePerspective.Neutral, 0.35f);
    }

    // The caller flashes; this does not.
    public void ShowEscortLegVerdict(string headline, string score, float seconds)
    {
        ShowEscortAlert(headline, score, true, seconds);
    }

    // Real seconds, so dev fast-forward cannot skip it.
    private void ShowEscortAlert(
        string headline,
        string detail,
        bool verdict,
        float seconds
    )
    {
        if (escortAlert == null || escortAlertLabel == null)
            return;

        escortAlertLabel.text = headline ?? string.Empty;
        bool hasDetail = !string.IsNullOrWhiteSpace(detail);
        if (escortAlertDetail != null)
        {
            escortAlertDetail.text = hasDetail ? detail : string.Empty;
            escortAlertDetail.EnableInClassList("hidden", !hasDetail);
        }

        escortAlert.EnableInClassList("escort-alert--verdict", verdict);
        escortAlert.RemoveFromClassList("hidden");
        escortAlert.AddToClassList("escort-alert--visible");
        escortAlert.BringToFront();

        if (escortAlertCoroutine != null)
            StopCoroutine(escortAlertCoroutine);
        escortAlertCoroutine = StartCoroutine(HideEscortAlertAfter(Mathf.Max(0.1f, seconds)));
    }

    public void HideEscortAlert()
    {
        if (escortAlertCoroutine != null)
        {
            StopCoroutine(escortAlertCoroutine);
            escortAlertCoroutine = null;
        }
        escortAlert?.RemoveFromClassList("escort-alert--visible");
        escortAlert?.AddToClassList("hidden");
    }

    private IEnumerator HideEscortAlertAfter(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        escortAlert?.RemoveFromClassList("escort-alert--visible");
        // Held one transition past the fade so the layout class cannot cut it short; the handle clears after, so a call landing in this window can still cancel it.
        yield return new WaitForSecondsRealtime(0.25f);
        escortAlert?.AddToClassList("hidden");
        escortAlertCoroutine = null;
    }

    public void SetEscortState(EscortState state, int localTeamIndex)
    {
        if (escortStatusReadout == null || escortStatusLabel == null || escortStatusKey == null)
            return;

        bool running = state.IsRunning && localTeamIndex >= 0;
        escortStatusReadout.EnableInClassList("hidden", !running);
        if (!running)
            return;

        bool localEscorts = EscortSeries.IsEscortingTeam(state.LegNumber, localTeamIndex);
        bool enemyEscorts = EscortSeries.IsEscortingTeam(
            state.LegNumber,
            GameLoop.GetEnemyTeamIndex(localTeamIndex)
        );
        string role = EscortSeries.RoleFor(state.LegNumber, localTeamIndex) switch
        {
            EscortRole.Protect => "You protect",
            EscortRole.Defend => "You defend",
            _ => "Both protect",
        };
        escortStatusKey.text =
            $"Leg {Mathf.Clamp(state.LegNumber, 1, EscortSeries.DeciderLeg)}"
            + $"/{EscortSeries.DeciderLeg} · {role}";

        int rounds = state.RoundsRemaining;
        escortStatusLabel.text =
            $"{state.LegWinsFor(localTeamIndex)}–"
            + $"{state.LegWinsFor(GameLoop.GetEnemyTeamIndex(localTeamIndex))} · "
            + (rounds == 1 ? "1 round left" : $"{rounds} rounds left");

        bool decider = localEscorts && enemyEscorts;
        bool hostEscorts = EscortSeries.IsEscortingTeam(
            state.LegNumber,
            GameLoop.HostTeamIndex
        );
        escortStatusLabel.EnableInClassList("hill-status--contested", decider);
        escortStatusLabel.EnableInClassList("hill-status--blue", !decider && hostEscorts);
        escortStatusLabel.EnableInClassList("hill-status--red", !decider && !hostEscorts);
    }

    public void SetHillControl(HillControlState state)
    {
        if (hillStatusLabel == null)
            return;

        bool controlled = state.Status == HillControlStatus.Controlled;
        bool localControlled =
            controlled && GameLoop.IsTeamFriendlyToLocalPlayer(state.ControllingTeamIndex);

        hillStatusLabel.EnableInClassList("hill-status--blue", localControlled);
        hillStatusLabel.EnableInClassList("hill-status--red", controlled && !localControlled);
        hillStatusLabel.EnableInClassList(
            "hill-status--contested",
            state.Status == HillControlStatus.Contested
        );

        bool compact = MobileDisplay.IsHandheld;
        string streak =
            $"{Mathf.Clamp(state.Streak, 0, GameLoop.HillControlRoundsToWin)}/"
            + GameLoop.HillControlRoundsToWin;
        hillStatusLabel.text = state.Status switch
        {
            HillControlStatus.Contested => compact ? "Contested" : "Contested · streak reset",
            HillControlStatus.Controlled => compact
                ? $"{(localControlled ? "You" : "Enemy")} · {streak}"
                : $"{(localControlled ? "Your" : "Enemy")} control · {streak}",
            _ => compact
                ? "0/" + GameLoop.HillControlRoundsToWin
                : "No control · 0/" + GameLoop.HillControlRoundsToWin,
        };
    }

    public void ShowRejoinNotice(string headline, float secondsRemaining)
    {
        if (rejoinNotice == null)
            return;

        if (rejoinNoticeTitle != null)
            rejoinNoticeTitle.text = string.IsNullOrWhiteSpace(headline)
                ? "Opponent dropped"
                : headline;
        rejoinNotice.RemoveFromClassList("hidden");
        SetRejoinCountdown(secondsRemaining);

        if (rejoinNoticeCoroutine != null)
            StopCoroutine(rejoinNoticeCoroutine);
        rejoinNoticeCoroutine = StartCoroutine(RejoinNoticeCountdown(secondsRemaining));
    }

    public void HideRejoinNotice()
    {
        if (rejoinNoticeCoroutine != null)
        {
            StopCoroutine(rejoinNoticeCoroutine);
            rejoinNoticeCoroutine = null;
        }

        rejoinNotice?.AddToClassList("hidden");
    }

    public static string FormatRejoinCountdown(float secondsRemaining)
    {
        int seconds = Mathf.Max(0, Mathf.CeilToInt(secondsRemaining));
        return seconds > 0 ? $"Rejoin window · {seconds}s" : "Rejoin window closed";
    }

    private void SetRejoinCountdown(float secondsRemaining)
    {
        if (rejoinNoticeStatus != null)
            rejoinNoticeStatus.text = FormatRejoinCountdown(secondsRemaining);
    }

    private IEnumerator RejoinNoticeCountdown(float secondsRemaining)
    {
        // Unscaled: the server's rejoin window is wall-clock, and dev fast-forward must not desync the readout.
        while (secondsRemaining > 0f)
        {
            yield return null;
            secondsRemaining -= Time.unscaledDeltaTime;
            SetRejoinCountdown(secondsRemaining);
        }

        SetRejoinCountdown(0f);
        rejoinNoticeCoroutine = null;
    }

    public void ShowDeployment(string status = null)
    {
        if (deploymentStatus != null)
        {
            deploymentStatus.text = string.IsNullOrWhiteSpace(status)
                ? "Preparing the battlefield and both crews."
                : status;
        }
        deploymentOverlay?.RemoveFromClassList("hidden");
        deploymentOverlay?.BringToFront();
        ActivateOverlay(deploymentOverlay, deploymentOverlay);
    }

    public void HideDeployment()
    {
        bool wasDeploying = deploymentOverlay != null && !deploymentOverlay.ClassListContains("hidden");
        deploymentOverlay?.AddToClassList("hidden");
        ClearActiveOverlay(deploymentOverlay, null);
        if (wasDeploying)
            PlayMatchIntro();
    }

    private const long MatchIntroEnterMilliseconds = 120;
    private const long MatchIntroHoldMilliseconds = 2500;
    private const long MatchIntroExitMilliseconds = 500;

    private void PlayMatchIntro()
    {
        MatchOptions options = GameLoop.Instance != null ? GameLoop.Instance.Options : MatchOptions.Current;
        if (
            matchIntro == null
            || options.IsEscort
            || TutorialSession.IsActive
            || SandboxSession.IsActive
            || ReplayCopySession.IsActive
        )
            return;

        HideMatchIntro();
        if (matchIntroOpponent != null)
            matchIntroOpponent.text = options.IsBotMatch ? "Bot" : "Opponent";
        matchIntro.RemoveFromClassList("hidden");
        matchIntro.RegisterCallback<GeometryChangedEvent>(OnMatchIntroLaidOut);
    }

    private void OnMatchIntroLaidOut(GeometryChangedEvent evt)
    {
        matchIntro.UnregisterCallback<GeometryChangedEvent>(OnMatchIntroLaidOut);
        matchIntroStep = matchIntro.schedule
            .Execute(() =>
            {
                matchIntro.AddToClassList("match-intro--in");
                matchIntroStep = matchIntro.schedule
                    .Execute(() =>
                    {
                        matchIntro.RemoveFromClassList("match-intro--in");
                        matchIntroStep = matchIntro.schedule
                            .Execute(HideMatchIntro)
                            .StartingIn(MatchIntroExitMilliseconds);
                    })
                    .StartingIn(MatchIntroHoldMilliseconds);
            })
            .StartingIn(MatchIntroEnterMilliseconds);
    }

    private void HideMatchIntro()
    {
        matchIntroStep?.Pause();
        matchIntroStep = null;
        matchIntro?.UnregisterCallback<GeometryChangedEvent>(OnMatchIntroLaidOut);
        matchIntro?.RemoveFromClassList("match-intro--in");
        matchIntro?.AddToClassList("hidden");
    }

    public void ShowResults(
        MatchResult result,
        int localTeamIndex,
        Action onPlayAgain,
        Action onMainMenu
    )
    {
        ShowVerdict(
            ResolveVerdictTone(result, localTeamIndex),
            result.GetDeciderLabel(),
            result.GetHeadlineForTeam(localTeamIndex),
            result.GetReasonForTeam(localTeamIndex),
            onPlayAgain,
            onMainMenu
        );
    }

    private const long RewardTickDelayMilliseconds = 900;

    public void ShowTrophyChange(int? change)
    {
        ShowReward(resultsTrophies, change, PlayerProfile.Trophies);
    }

    public void ShowBucksEarned(int? earned)
    {
        ShowReward(resultsBucks, earned, PlayerProfile.Bucks);
    }

    private static void ShowReward(VisualElement chip, int? change, int total)
    {
        if (chip == null)
            return;
        chip.EnableInClassList("hidden", !change.HasValue);
        if (!change.HasValue)
            return;

        int delta = change.Value;
        chip.EnableInClassList("results-reward--gain", delta > 0);
        chip.EnableInClassList("results-reward--loss", delta < 0);

        Label deltaLabel = chip.Q<Label>(className: "results-reward__delta");
        if (deltaLabel != null)
        {
            deltaLabel.text = delta > 0 ? $"+{delta}" : delta < 0 ? $"\u2212{-delta}" : "0";
            deltaLabel.RemoveFromClassList("results-reward__delta--shown");
            deltaLabel.schedule
                .Execute(() => deltaLabel.AddToClassList("results-reward__delta--shown"))
                .StartingIn(RewardTickDelayMilliseconds - 200);
        }

        CurrencyTicker.Run(
            chip.Q<Label>(className: "results-reward__value"),
            total - delta,
            total,
            RewardTickDelayMilliseconds
        );
    }

    public void ShowResults(string status, Action onPlayAgain, Action onMainMenu)
    {
        ShowVerdict(
            MatchVerdictTone.Neutral,
            "Match complete",
            "Complete",
            status ?? "Match complete",
            onPlayAgain,
            onMainMenu
        );
    }

    private static MatchVerdictTone ResolveVerdictTone(MatchResult result, int localTeamIndex)
    {
        bool decided =
            result.IsValid
            && result.HasWinner
            && result.Reason != MatchResultReason.TutorialComplete;
        if (!decided)
            return MatchVerdictTone.Neutral;

        return result.WinningTeamIndex == localTeamIndex
            ? MatchVerdictTone.Victory
            : MatchVerdictTone.Defeat;
    }

    // Copy is set here so it reads correctly even if MatchVerdictScreen is unusable.
    private void ShowVerdict(
        MatchVerdictTone tone,
        string decider,
        string headline,
        string reason,
        Action onPlayAgain,
        Action onMainMenu
    )
    {
        if (resultsDecider != null)
            resultsDecider.text = decider;
        if (resultsHeadline != null)
            resultsHeadline.text = headline;
        if (resultsStatus != null)
            resultsStatus.text = reason;
        resultsStatus?.EnableInClassList("hidden", string.IsNullOrWhiteSpace(reason));
        resultsOverlay?.EnableInClassList(
            "results-overlay--victory",
            tone == MatchVerdictTone.Victory
        );
        resultsOverlay?.EnableInClassList(
            "results-overlay--defeat",
            tone == MatchVerdictTone.Defeat
        );

        playAgainAction = onPlayAgain;
        mainMenuAction = onMainMenu;
        // A match can also end mid-phase from a forfeit or disconnect, so the commit cluster is hidden here.
        HidePlanningCommit();
        SetResultButtonsEnabled(true, true);
        CloseSettingsOverlay(false);
        HideDeployment();
        HideEscortAlert();
        HideEscortRoleBriefing();
        resultsOverlay?.RemoveFromClassList("hidden");
        resultsOverlay?.BringToFront();
        ActivateOverlay(resultsOverlay, playAgainButton);
        AudioManager.PlayEffect(
            tone switch
            {
                MatchVerdictTone.Victory => victorySting,
                MatchVerdictTone.Defeat => defeatSting,
                _ => null,
            }
        );
        PlayMatchVerdict(tone);
    }

    private void PlayMatchVerdict(MatchVerdictTone tone)
    {
        if (matchVerdictCoroutine != null)
        {
            StopCoroutine(matchVerdictCoroutine);
            matchVerdictCoroutine = null;
        }
        if (matchVerdict == null || !matchVerdict.IsUsable || !isActiveAndEnabled)
            return;

        matchVerdictCoroutine = StartCoroutine(RunMatchVerdict(tone));
    }

    private IEnumerator RunMatchVerdict(MatchVerdictTone tone)
    {
        yield return matchVerdict.Play(tone);
        matchVerdictCoroutine = null;
    }

    // === BATTLE REPORT REVEAL ===

    public void SetBattleReport(BattleReport report, int localTeamIndex)
    {
        activeReport = report != null && report.HasContent ? report : null;
        reportLocalTeamIndex = localTeamIndex;
        reportRoundIndex = activeReport != null ? activeReport.rounds.Count - 1 : 0;

        bool hasReport = activeReport != null;
        reportReveal?.EnableInClassList("hidden", !hasReport);
        reportEmpty?.EnableInClassList("hidden", hasReport);
        resultsDivider?.RemoveFromClassList("hidden");
        RenderReportRound();
    }

    private void OnReportPreviousClicked() => StepReportRound(-1);

    private void OnReportNextClicked() => StepReportRound(1);

    private void StepReportRound(int delta)
    {
        if (activeReport == null)
            return;

        int next = Mathf.Clamp(reportRoundIndex + delta, 0, activeReport.rounds.Count - 1);
        if (next == reportRoundIndex)
            return;

        reportRoundIndex = next;
        RenderReportRound();
    }

    private void OnResultsKeyDown(KeyDownEvent evt)
    {
        if (activeReport == null)
            return;

        if (evt.keyCode == KeyCode.LeftArrow)
            StepReportRound(-1);
        else if (evt.keyCode == KeyCode.RightArrow)
            StepReportRound(1);
        else
            return;

        evt.StopPropagation();
    }

    private void RenderReportRound()
    {
        if (activeReport == null)
        {
            reportBoard?.SetRound(null, null, reportLocalTeamIndex);
            reportOrders?.Clear();
            if (reportRoundLabel != null)
                reportRoundLabel.text = string.Empty;
            if (reportSummary != null)
                reportSummary.text = string.Empty;
            return;
        }

        BattleReportRound round = activeReport.rounds[reportRoundIndex];
        reportBoard?.SetRound(activeReport, round, reportLocalTeamIndex);

        if (reportRoundLabel != null)
        {
            reportRoundLabel.text =
                $"Round {round.roundNumber} of {activeReport.rounds[^1].roundNumber}";
        }

        reportPrevButton?.SetEnabled(reportRoundIndex > 0);
        reportNextButton?.SetEnabled(reportRoundIndex < activeReport.rounds.Count - 1);

        if (reportSummary != null)
            reportSummary.text = BuildRoundSummary(round);

        BuildOrderRows(round);
    }

    private string BuildRoundSummary(BattleReportRound round)
    {
        int friendlyLosses = 0;
        int enemyLosses = 0;
        foreach (BattleReportEntry entry in round.entries)
        {
            if (!entry.diedThisRound)
                continue;
            if (entry.teamIndex == reportLocalTeamIndex)
                friendlyLosses++;
            else
                enemyLosses++;
        }

        string losses = (friendlyLosses, enemyLosses) switch
        {
            (0, 0) => "No one was eliminated.",
            (0, _) => Pluralize(enemyLosses, "enemy unit", "enemy units") + " eliminated.",
            (_, 0) => "You lost " + Pluralize(friendlyLosses, "unit", "units") + ".",
            _ =>
                $"You lost {Pluralize(friendlyLosses, "unit", "units")}; "
                + $"{Pluralize(enemyLosses, "enemy unit", "enemy units")} eliminated.",
        };

        if (activeReport.gameMode != GameMode.KingOfTheHill)
            return losses;

        string hill;
        if (round.hillContested)
            hill = "The hill was contested.";
        else if (round.hillControllerTeamIndex == GameLoop.NoHillController)
            hill = "The hill was empty.";
        else
        {
            string holder = round.hillControllerTeamIndex == reportLocalTeamIndex ? "You" : "They";
            hill =
                $"{holder} held the hill "
                + $"({round.hillStreak}/{GameLoop.HillControlRoundsToWin}).";
        }

        return $"{losses} {hill}";
    }

    private static string Pluralize(int count, string singular, string plural)
    {
        return count == 1 ? $"1 {singular}" : $"{count} {plural}";
    }

    private void BuildOrderRows(BattleReportRound round)
    {
        if (reportOrders == null)
            return;

        reportOrders.Clear();
        AddOrderTeamSection(round, reportLocalTeamIndex, "Your crew");
        AddOrderTeamSection(round, GetEnemyReportTeamIndex(), "Their crew");
    }

    private int GetEnemyReportTeamIndex()
    {
        return reportLocalTeamIndex == GameLoop.HostTeamIndex
            ? GameLoop.OpponentTeamIndex
            : GameLoop.HostTeamIndex;
    }

    private void AddOrderTeamSection(BattleReportRound round, int teamIndex, string heading)
    {
        Label headingLabel = new(heading) { pickingMode = PickingMode.Ignore };
        headingLabel.AddToClassList("report-team-heading");
        reportOrders.Add(headingLabel);

        foreach (BattleReportEntry entry in round.entries)
        {
            if (entry.teamIndex != teamIndex)
                continue;
            reportOrders.Add(BuildOrderRow(entry));
        }
    }

    private VisualElement BuildOrderRow(BattleReportEntry entry)
    {
        bool friendly = entry.teamIndex == reportLocalTeamIndex;
        bool gone = entry.order == BattleReportOrder.Eliminated;

        VisualElement row = new() { pickingMode = PickingMode.Ignore };
        row.AddToClassList("report-order-row");
        row.EnableInClassList("report-order-row--enemy", !friendly);
        row.EnableInClassList("report-order-row--dead", entry.diedThisRound);
        row.EnableInClassList("report-order-row--gone", gone);

        Label badge = new((entry.rosterSlot + 1).ToString()) { pickingMode = PickingMode.Ignore };
        badge.AddToClassList("report-order-row__badge");
        row.Add(badge);

        Label name = new(ResolveUnitName(entry)) { pickingMode = PickingMode.Ignore };
        name.AddToClassList("report-order-row__name");
        row.Add(name);

        Label order = new(DescribeOrder(entry)) { pickingMode = PickingMode.Ignore };
        order.AddToClassList("report-order-row__order");
        row.Add(order);

        Label state = new(DescribeState(entry)) { pickingMode = PickingMode.Ignore };
        state.AddToClassList("report-order-row__state");
        row.Add(state);

        return row;
    }

    private string ResolveUnitName(BattleReportEntry entry)
    {
        if (
            activeReport == null
            || !activeReport.TryGetCrewMember(
                entry.teamIndex,
                entry.rosterSlot,
                out BattleReportCrewMember member
            )
        )
        {
            return $"Unit {entry.rosterSlot + 1}";
        }

        UnitDatabase catalog = GameLoop.Instance != null ? GameLoop.Instance.allUnits : null;
        if (
            catalog?.units == null
            || member.catalogIndex < 0
            || member.catalogIndex >= catalog.units.Count
            || catalog.units[member.catalogIndex] == null
        )
        {
            return $"Unit {entry.rosterSlot + 1}";
        }

        return catalog.units[member.catalogIndex].unitName;
    }

    private static string DescribeOrder(BattleReportEntry entry)
    {
        switch (entry.order)
        {
            case BattleReportOrder.Eliminated:
                return "Already eliminated";
            case BattleReportOrder.Ability:
                return entry.hasAbilityTarget
                    ? $"Ability on ({entry.abilityTarget.x}, {entry.abilityTarget.y})"
                    : "Ability";
            case BattleReportOrder.Dodge:
                return $"Dodged to ({entry.endCell.x}, {entry.endCell.y})";
            case BattleReportOrder.Move:
                int steps = Mathf.Max(0, (entry.path?.Count ?? 1) - 1);
                return $"Moved {Pluralize(steps, "cell", "cells")} "
                    + $"to ({entry.endCell.x}, {entry.endCell.y})";
            default:
                return $"Held ({entry.startCell.x}, {entry.startCell.y})";
        }
    }

    private string DescribeState(BattleReportEntry entry)
    {
        if (entry.order == BattleReportOrder.Eliminated)
            return string.Empty;
        if (entry.diedThisRound)
            return "Eliminated";

        if (
            activeReport != null
            && activeReport.TryGetCrewMember(
                entry.teamIndex,
                entry.rosterSlot,
                out BattleReportCrewMember member
            )
            && member.maxHealth > 0
        )
        {
            return $"{entry.healthAtRoundEnd}/{member.maxHealth} HP";
        }

        return $"{entry.healthAtRoundEnd} HP";
    }

    public void HideResults()
    {
        if (matchVerdictCoroutine != null)
        {
            StopCoroutine(matchVerdictCoroutine);
            matchVerdictCoroutine = null;
        }
        resultsOverlay?.AddToClassList("hidden");
        resultsOverlay?.RemoveFromClassList("results-overlay--victory");
        resultsOverlay?.RemoveFromClassList("results-overlay--defeat");
        matchVerdict?.Hide();
        ClearActiveOverlay(resultsOverlay, null);
        playAgainAction = null;
        mainMenuAction = null;
    }

    public void SetResultButtonsEnabled(bool playAgainEnabled, bool mainMenuEnabled)
    {
        if (playAgainEnabled)
            playAgainButton?.SetEnabled(true);
        if (mainMenuEnabled)
            mainMenuButton?.SetEnabled(true);

        VisualElement focused = root?.focusController?.focusedElement as VisualElement;
        if (
            !playAgainEnabled
            && focused == playAgainButton
        )
        {
            (mainMenuEnabled ? mainMenuButton : resultsPanel)?.Focus();
        }
        else if (!mainMenuEnabled && focused == mainMenuButton)
        {
            (playAgainEnabled ? playAgainButton : resultsPanel)?.Focus();
        }

        playAgainButton?.SetEnabled(playAgainEnabled);
        mainMenuButton?.SetEnabled(mainMenuEnabled);
    }

    private void OnPlayAgainClicked()
    {
        Action action = playAgainAction;
        SetResultButtonsEnabled(false, true);
        action?.Invoke();
    }

    private void OnMainMenuClicked()
    {
        Action action = mainMenuAction;
        SetResultButtonsEnabled(false, false);
        action?.Invoke();
    }

    public void ShowExitMatch(string label, Action onExit)
    {
        exitMatchAction = onExit;
        if (exitMatchButton == null)
            return;

        if (!string.IsNullOrEmpty(label))
            exitMatchButton.text = label;
        exitMatchButton.SetEnabled(true);
        exitMatchButton.RemoveFromClassList("hidden");
    }

    public void HideExitMatch()
    {
        exitMatchAction = null;
        exitMatchButton?.AddToClassList("hidden");
    }

    private void OnExitMatchClicked()
    {
        Action action = exitMatchAction;
        // Stops a second press landing during the shutdown the first one starts.
        exitMatchButton?.SetEnabled(false);
        action?.Invoke();
    }

    // The match is not paused and nothing is re-sent on close.
    private void ShowSettingsOverlay()
    {
        if (settingsOverlay == null || IsShowing(resultsOverlay))
            return;

        settings.ShowStoredSettings();
        settingsOverlay.RemoveFromClassList("hidden");
        settingsOverlay.BringToFront();
        ActivateOverlay(settingsOverlay, settings.FirstControl);
    }

    private void HideSettingsOverlay()
    {
        CloseSettingsOverlay(true);
    }

    // Card interactability is left alone: only the dock's own flag is restored, so a card the match disabled stays disabled.
    private void CloseSettingsOverlay(bool restoreFocus)
    {
        // Volume writes stream in while a slider is dragged, so the disk write waits for the exit.
        if (IsShowing(settingsOverlay))
            GameSettings.Flush();

        settingsOverlay?.AddToClassList("hidden");
        ClearActiveOverlay(settingsOverlay, restoreFocus ? settingsButton : null);
    }

    public void SetReplayBar(bool canStepBack, bool canStepForward, bool canScrub, float progress)
    {
        replayPrevButton?.SetEnabled(canStepBack);
        replayNextButton?.SetEnabled(canStepForward);
        replayScrubber?.SetEnabled(canScrub);
        replayScrubber?.SetValueWithoutNotify(Mathf.Clamp01(progress));
    }

    public void SetReplayHandlers(Action<int> step, Action<float> scrub)
    {
        replayStepAction = step;
        replayScrubAction = scrub;
    }

    private void OnCrewGeometryChanged(GeometryChangedEvent evt) => MatchReplayBarToCrew();

    private void MatchReplayBarToCrew()
    {
        if (replayBar == null || cardsContainer == null)
            return;

        if (root.ClassListContains(MobileDisplay.HandheldClass))
        {
            SetWidth(replayBar, StyleKeyword.Null);
            return;
        }

        Rect strip = cardsContainer.worldBound;
        float crewRight = strip.xMin;
        foreach (VisualElement card in cardsContainer.Children())
        {
            if (card.resolvedStyle.display != DisplayStyle.None)
                crewRight = Mathf.Max(crewRight, card.worldBound.xMax);
        }

        float width = Mathf.Min(crewRight - strip.xMin, strip.width);
        replayBar.style.width = width > 0f ? width : StyleKeyword.Auto;
    }

    public void SetReplayLayerHandler(Action<ReplayPlanLayer> choose) => replayLayerAction = choose;

    public void SetReplayLayer(ReplayPlanLayer selected, bool interactable)
    {
        for (int i = 0; i < replayLayerButtons.Length; i++)
        {
            Button button = replayLayerButtons[i];
            if (button == null)
                continue;
            button.SetEnabled(interactable);
            button.EnableInClassList("replay-layer--selected", i == (int)selected);
        }
    }

    private void OnReplayLayerClicked(EventBase evt)
    {
        int index = System.Array.IndexOf(replayLayerButtons, evt.currentTarget as Button);
        if (index >= 0)
            replayLayerAction?.Invoke((ReplayPlanLayer)index);
    }

    public void SetWatchReplayHandler(Action watch) => watchReplayAction = watch;

    public void SetWatchReplayAvailable(bool available) =>
        watchReplayButton?.EnableInClassList("hidden", !available);

    private void OnWatchReplayClicked() => watchReplayAction?.Invoke();

    public void HideResultsForReplay()
    {
        if (resultsOverlay == null)
            return;
        resultsOverlay.AddToClassList("hidden");
        ClearActiveOverlay(resultsOverlay, null);
    }

    public void ReturnToResults()
    {
        if (resultsOverlay == null)
            return;
        resultsOverlay.RemoveFromClassList("hidden");
        resultsOverlay.BringToFront();
        ActivateOverlay(resultsOverlay, watchReplayButton);
    }

    private void OnReplayPreviousClicked() => replayStepAction?.Invoke(-1);

    private void OnReplayNextClicked() => replayStepAction?.Invoke(1);

    private void OnReplayScrubbed(ChangeEvent<float> evt) => replayScrubAction?.Invoke(evt.newValue);

    private static bool IsShowing(VisualElement overlay)
    {
        return overlay != null && !overlay.ClassListContains("hidden");
    }

    private void ActivateOverlay(VisualElement overlay, VisualElement focusTarget)
    {
        if (overlay == null)
            return;

        activeOverlay = overlay;
        hudDock?.SetEnabled(false);
        root?.schedule.Execute(() =>
        {
            if (
                !isActiveAndEnabled
                || activeOverlay != overlay
                || overlay.panel == null
                || overlay.ClassListContains("hidden")
            )
            {
                return;
            }

            ResolveOverlayFocusTarget(overlay, focusTarget)?.Focus();
        });
    }

    private void ClearActiveOverlay(VisualElement overlay, VisualElement restoreFocusTarget)
    {
        if (activeOverlay != overlay)
            return;

        activeOverlay = null;
        hudDock?.SetEnabled(true);
        if (restoreFocusTarget == null)
            return;

        root?.schedule.Execute(() =>
        {
            if (
                !isActiveAndEnabled
                || activeOverlay != null
                || restoreFocusTarget.panel == null
                || !restoreFocusTarget.enabledInHierarchy
                || !restoreFocusTarget.canGrabFocus
            )
            {
                return;
            }

            restoreFocusTarget.Focus();
        });
    }

    private VisualElement ResolveOverlayFocusTarget(
        VisualElement overlay,
        VisualElement preferredTarget
    )
    {
        if (CanGrabFocus(preferredTarget))
            return preferredTarget;

        if (overlay == resultsOverlay)
        {
            if (CanGrabFocus(playAgainButton))
                return playAgainButton;
            if (CanGrabFocus(mainMenuButton))
                return mainMenuButton;
            if (CanGrabFocus(resultsPanel))
                return resultsPanel;
        }
        else if (overlay == settingsOverlay)
        {
            if (CanGrabFocus(settings?.FirstControl))
                return settings.FirstControl;
            if (CanGrabFocus(settingsCloseButton))
                return settingsCloseButton;
            if (CanGrabFocus(settingsPanel))
                return settingsPanel;
        }

        return CanGrabFocus(overlay) ? overlay : null;
    }

    private static bool CanGrabFocus(VisualElement element)
    {
        return element != null
            && element.panel != null
            && element.enabledInHierarchy
            && element.canGrabFocus;
    }

    // Dropdown lists are built outside the sheet, so the focus guard must let them through.
    private static bool IsInRuntimeDropdown(VisualElement element)
    {
        for (VisualElement current = element; current != null; current = current.parent)
        {
            if (current.ClassListContains("unity-base-dropdown"))
                return true;
        }

        return false;
    }

    private void OnFocusIn(FocusInEvent evt)
    {
        VisualElement focused = evt.target as VisualElement;
        if (
            activeOverlay == null
            || activeOverlay.ClassListContains("hidden")
            || focused == null
            || focused == activeOverlay
            || activeOverlay.Contains(focused)
            || IsInRuntimeDropdown(focused)
        )
        {
            return;
        }

        evt.StopImmediatePropagation();
        VisualElement overlay = activeOverlay;
        root?.schedule.Execute(() =>
        {
            if (activeOverlay != overlay || overlay.ClassListContains("hidden"))
                return;

            VisualElement target =
                ResolveOverlayFocusTarget(overlay, null);
            target?.Focus();
        });
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (evt.keyCode != KeyCode.Escape || !TryDismissOpenSheet(true))
            return;

        evt.StopImmediatePropagation();
    }

    private void OnNavigationCancel(NavigationCancelEvent evt)
    {
        if (!TryDismissOpenSheet(true))
            return;

        evt.StopImmediatePropagation();
    }

    // Focus is dropped rather than restored so no keypress reaches a closed sheet. Card interactability stays the match's to set.
    public void DismissOpenSheets()
    {
        VisualElement focused = root?.focusController?.focusedElement as VisualElement;
        bool focusWasInASheet =
            focused != null && settingsOverlay != null && settingsOverlay.Contains(focused);

        if (!TryDismissOpenSheet(false))
            return;

        if (focusWasInASheet)
            focused.Blur();
    }

    // Reports whether anything was open, so Escape and cancel otherwise reach the match.
    private bool TryDismissOpenSheet(bool restoreFocus)
    {
        if (IsShowing(settingsOverlay))
        {
            CloseSettingsOverlay(restoreFocus);
            return true;
        }

        return false;
    }

    public static bool IsPointerOverUI(Vector2 screenPosition)
    {
        if (Instance?.root?.panel == null)
            return false;

        Vector2 topLeftScreenPosition = new(screenPosition.x, Screen.height - screenPosition.y);
        Vector2 panelPosition = RuntimePanelUtils.ScreenToPanel(
            Instance.root.panel,
            topLeftScreenPosition
        );
        VisualElement picked = Instance.root.panel.Pick(panelPosition);
        return picked != null && picked != Instance.root && picked != Instance.screen;
    }

    private bool TryGetCard(int cardIndex, out UnitCardElement card)
    {
        if (cardIndex < 0 || cardIndex >= cards.Length)
        {
            Debug.LogWarning($"[GameHUDController] Card index {cardIndex} is out of range.");
            card = null;
            return false;
        }

        card = cards[cardIndex];
        return card != null;
    }

    private bool TryGetEnemyCard(int cardIndex, out UnitCardElement card)
    {
        if (cardIndex < 0 || cardIndex >= enemyCards.Length)
        {
            Debug.LogWarning($"[GameHUDController] Enemy card index {cardIndex} is out of range.");
            card = null;
            return false;
        }

        card = enemyCards[cardIndex];
        return card != null;
    }

    private void OnGeometryChanged(GeometryChangedEvent evt)
    {
        MobileDisplay.ApplyHudBreakpoints(root, evt.newRect.width, evt.newRect.height);
        FitBoardViewport();
    }

    private void OnChromeGeometryChanged(GeometryChangedEvent evt) => FitBoardViewport();

    // Insets the bars' contents, not the bars: FitBoardViewport hands the camera only the band between them, and nothing else paints the screen edge.
    private void ApplySafeAreaInsets(Vector4 insets)
    {
        bool handheld = root.ClassListContains(MobileDisplay.HandheldClass);
        bool mobileMatch = handheld && !SandboxSession.IsActive;
        screen.EnableInClassList("mobile-match", mobileMatch);
        VisualElement phaseParent = mobileMatch ? hudDockRow : enemyStatusStrip;
        if (phaseNotch.parent != phaseParent)
        {
            if (mobileMatch)
                hudDockRow.Insert(0, phaseNotch);
            else
                enemyStatusStrip.Add(phaseNotch);
            MatchReplayBarToCrew();
        }

        if (hudDockRow != null)
        {
            hudDockRow.style.marginLeft = handheld ? 0f : insets.x;
            hudDockRow.style.marginTop = handheld ? insets.y : 0f;
            hudDockRow.style.marginRight = insets.z;
            hudDockRow.style.marginBottom = insets.w;
        }

        if (enemyCardsContainer != null)
        {
            enemyCardsContainer.style.marginLeft = insets.x;
            enemyCardsContainer.style.marginTop = insets.y;
            enemyCardsContainer.style.marginRight = handheld ? 0f : insets.z;
        }

        if (hudTop != null)
        {
            hudTop.style.marginLeft = insets.x;
            hudTop.style.marginTop = handheld && !mobileMatch ? 0f : insets.y;
            hudTop.style.marginRight = handheld ? 0f : insets.z;
        }

        if (boardCountdown != null)
            boardCountdown.style.marginTop = handheld ? insets.y : 0f;
        if (coachPrompt != null)
            coachPrompt.style.marginTop = handheld ? insets.y : StyleKeyword.Null;
        if (lessonPopup != null)
        {
            lessonPopup.style.marginTop = handheld ? insets.y : StyleKeyword.Null;
            lessonPopup.style.marginBottom = handheld ? insets.w : StyleKeyword.Null;
        }

        if (targetFeedbackLabel != null)
        {
            targetFeedbackLabel.style.marginBottom = handheld
                ? new StyleLength(insets.w)
                : new StyleLength(StyleKeyword.Null);
        }

        FitBoardViewport();
    }

    // Shrinks the camera viewport to the band between the bars, measured from live layout. The phase tab and target-feedback bar stay outside it, since the camera does not clear what it does not draw.
    private void FitBoardViewport()
    {
        if (boardCamera == null || root == null)
            return;

        Rect panel = root.worldBound;
        if (!(panel.width > 0f && panel.height > 0f))
            return;

        bool handheld = root.ClassListContains(MobileDisplay.HandheldClass);
        SpanBoardOverlays(handheld);
        Rect fitted = handheld ? BandBetweenColumns(panel.width) : BandBetweenBars(panel.height);
        if (fitted.width < MinBoardViewportShare || fitted.height < MinBoardViewportShare)
            return;

        if (boardCamera.rect != fitted)
        {
            boardCamera.rect = fitted;
            GameLoop.Instance?.RefitBoardCamera();
        }
    }

    private Rect BandBetweenBars(float panelHeight)
    {
        float top = BandFraction(BarEdge(enemyStatusStrip, true), panelHeight);
        float bottom = BandFraction(panelHeight - BarEdge(hudDock, false), panelHeight);
        return new Rect(0f, bottom, 1f, 1f - top - bottom);
    }

    private Rect BandBetweenColumns(float panelWidth)
    {
        float left = BandFraction(ColumnEdge(enemyStatusStrip, true), panelWidth);
        float right = BandFraction(panelWidth - ColumnEdge(hudDock, false), panelWidth);
        return new Rect(left, 0f, 1f - left - right, 1f);
    }

    // Only live layout knows the board width on a phone, so these overlays are spanned to centre over it.
    private void SpanBoardOverlays(bool handheld)
    {
        float span =
            handheld && hudDock != null && enemyStatusStrip != null
                ? hudDock.worldBound.xMin - enemyStatusStrip.worldBound.xMax
                : float.NaN;
        StyleLength width =
            span > 0f ? new StyleLength(span) : new StyleLength(StyleKeyword.Null);
        SetWidth(phaseNotch, phaseNotch.parent == hudDockRow ? StyleKeyword.Null : width);
        SetWidth(boardCountdown, width);
        SetWidth(coachPrompt, width);
        SetWidth(lessonPopup, width);
    }

    private static void SetWidth(VisualElement element, StyleLength width)
    {
        if (element != null && element.style.width != width)
            element.style.width = width;
    }

    // Panel space runs down from the top: the top bar contributes its lower edge, the dock its upper edge.
    private static float BarEdge(VisualElement bar, bool useLowerEdge)
    {
        if (bar == null || bar.resolvedStyle.display == DisplayStyle.None)
            return float.NaN;
        Rect bounds = bar.worldBound;
        return useLowerEdge ? bounds.yMax : bounds.yMin;
    }

    private static float ColumnEdge(VisualElement column, bool useRightEdge)
    {
        if (column == null || column.resolvedStyle.display == DisplayStyle.None)
            return float.NaN;
        Rect bounds = column.worldBound;
        return useRightEdge ? bounds.xMax : bounds.xMin;
    }

    private static float BandFraction(float band, float panelSize)
    {
        if (float.IsNaN(band))
            return 0f;
        return Mathf.Clamp(band / panelSize, 0f, 1f);
    }

    private void ReleaseBoardViewport()
    {
        if (boardCamera != null)
            boardCamera.rect = new Rect(0f, 0f, 1f, 1f);
    }
}
