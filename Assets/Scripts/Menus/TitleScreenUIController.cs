using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

[RequireComponent(typeof(UIDocument))]
public class TitleScreenUIController : MonoBehaviour
{
    private const float RoadNodeWidth = 190f;
    private const float RoadPadding = 30f;
    private const float PlateGap = 10f;
    private const float StageGap = 20f;
    private const float SlotAnimationStartScale = 0.88f;
    private const int SlotAnimationMilliseconds = 340;
    private const float SlotDragThreshold = 12f;
    private const float SpinDragThreshold = 10f;
    private const float SpinHoldSeconds = 0.1f;
    private const float BurstSeconds = 0.7f;
    private const float RaysDegreesPerSecond = 9f;
    private const long CountUpDelayMilliseconds = 350;
    private const long ProgressHoldMilliseconds = 500;
    private const float ProgressHoldSlop = 12f;

    private static int shownTrophies = -1;
    private static int shownBucks = -1;

    [SerializeField]
    private UnitDatabase allUnits;

    [SerializeField]
    private HomeCrewStage crewStage;

    private UIDocument document;
    private VisualElement root;
    private VisualElement settingsModal;
    private VisualElement creditsModal;
    private VisualElement modeModal;
    private VisualElement crewModal;
    private UnitInfoPopup info;
    private Button slotInfo;
    private VisualElement roadModal;
    private VisualElement activeModal;
    private SettingsPanelBinder settings;
    private Button playButton;
    private Button friendlyButton;
    private Button tutorialButton;
    private Button charactersButton;
    private Button trophyButton;
    private Button modeButton;
    private Button settingsButton;
    private Button settingsCreditsButton;
    private Button creditsButton;
    private Button quitButton;
    private Button settingsCloseButton;
    private Button creditsCloseButton;
    private Button modeCloseButton;
    private Button crewCloseButton;
    private Button roadCloseButton;
    private Button modeEliminationButton;
    private Button modeKingButton;
    private Button modeEscortButton;
    private Toggle fogToggle;
    private Button modalReturnButton;
    private Button[] clickSoundButtons;
    private Label trophyCount;
    private Label trophyNext;
    private VisualElement trophyNextChip;
    private Label bucksCount;
    private VisualElement trophyFill;
    private VisualElement trophyNextPortrait;
    private VisualElement crewPlates;
    private VisualElement modeIcon;
    private VisualElement modeFogIcon;
    private VisualElement screenElement;
    private VisualElement homeTop;
    private VisualElement homeSide;
    private VisualElement homeBottom;
    private Label modeName;
    private Label modeDetail;
    private VisualElement crewSlots;
    private ScrollView crewRoster;
    private readonly UnitStripScroller stripScroller = new();
    private Label roadTotal;
    private ScrollView roadScroll;
    private VisualElement roadTrack;
    private VisualElement roadFill;
    private VisualElement roadNodes;
    private VisualElement unlockOverlay;
    private VisualElement unlockBurst;
    private VisualElement unlockRays;
    private VisualElement unlockPortrait;
    private Label unlockName;
    private Label unlockClass;
    private Label unlockEyebrow;
    private Button unlockContinueButton;

    private readonly List<Button> slotButtons = new();
    private readonly Dictionary<int, ValueAnimation<float>> slotAnimations = new();
    private readonly Dictionary<int, Button> rosterCards = new();
    private readonly List<Button> plateButtons = new();
    private IVisualElementScheduledItem plateTracker;
    private IVisualElementScheduledItem trophyTicker;
    private IVisualElementScheduledItem bucksTicker;
    private bool holdCounters;
    private readonly Queue<TrophyMilestone> pendingUnlocks = new();
    private IVisualElementScheduledItem unlockTicker;
    private float unlockCardTime = -1f;
    private float raysAngle;
    private int[] crew;
    private int activeSlot;
    private int heldSlot = -1;
    private int swapTarget = -1;
    private int dragSlot = -1;
    private int dragPointer = PointerId.invalidPointerId;
    private Vector2 dragOrigin;
    private Vector2 dragGrabOffset;
    private VisualElement dragGhost;
    private bool suppressSlotSelect;
    private int spinSlot = -1;
    private int spinPointer = PointerId.invalidPointerId;
    private float spinOriginX;
    private float spinLastX;
    private float spinLastTime;
    private float spinVelocity;
    private bool spinning;
    private bool suppressPlateClick;
    private bool callbacksRegistered;

    private IReadOnlyList<UnitData> Catalog => allUnits != null ? allUnits.units : null;

    private void OnEnable()
    {
        TutorialSession.End();
        BattleSession.End();
        MatchOptions.SetCurrent(MatchOptions.Default);

        document = GetComponent<UIDocument>();
        root = document != null ? document.rootVisualElement : null;
        if (root == null)
        {
            Debug.LogError("[TitleScreenUIController] UIDocument has no visual tree.");
            return;
        }

        CacheElements();
        info = new UnitInfoPopup(root, crewModal.Q(className: "home-crew-panel"));
        slotInfo = RequireElement<Button>("slot-info");
        slotInfo.clicked += InspectSlot;
        crew = PlayerProfile.GetCrew(Catalog);
        BuildCrewEditor();
        ConsoleUiNavigation.ConfigureButtons(root);
        MobileDisplay.ConfigureScreen(document);
        RegisterCallbacks();
        settings.ShowStoredSettings();
        CloseModal(false);
        foreach (TrophyMilestone unlock in PlayerProfile.TakeUnrevealedUnlocks())
            pendingUnlocks.Enqueue(unlock);
        holdCounters = pendingUnlocks.Count > 0;
        RefreshHome();
        root.schedule.Execute(() => playButton?.Focus());
        plateTracker = root.schedule.Execute(PositionPlates).Every(100);
        if (pendingUnlocks.Count > 0)
            root.schedule.Execute(ShowNextUnlock).ExecuteLater(450);
    }

    private void OnDisable()
    {
        info?.Dispose();
        if (slotInfo != null)
            slotInfo.clicked -= InspectSlot;
        UnregisterCallbacks();
        MobileDisplay.ForgetScreen(document);
        GameSettings.Flush();
        unlockTicker?.Pause();
        unlockTicker = null;
        plateTracker?.Pause();
        plateTracker = null;
        pendingUnlocks.Clear();
        activeModal = null;
        modalReturnButton = null;
    }

    private void CacheElements()
    {
        settingsModal = RequireElement<VisualElement>("settings-modal");
        creditsModal = RequireElement<VisualElement>("credits-modal");
        modeModal = RequireElement<VisualElement>("mode-modal");
        crewModal = RequireElement<VisualElement>("crew-modal");
        roadModal = RequireElement<VisualElement>("road-modal");
        settings = new SettingsPanelBinder(settingsModal, nameof(TitleScreenUIController));
        playButton = RequireElement<Button>("play-button");
        friendlyButton = RequireElement<Button>("friendly-button");
        tutorialButton = RequireElement<Button>("tutorial-button");
        charactersButton = RequireElement<Button>("characters-button");
        trophyButton = RequireElement<Button>("trophy-button");
        modeButton = RequireElement<Button>("mode-button");
        settingsButton = RequireElement<Button>("settings-button");
        settingsCreditsButton = RequireElement<Button>("settings-credits-button");
        creditsButton = RequireElement<Button>("credits-button");
        quitButton = RequireElement<Button>("quit-button");
        settingsCloseButton = RequireElement<Button>("settings-close-button");
        creditsCloseButton = RequireElement<Button>("credits-close-button");
        modeCloseButton = RequireElement<Button>("mode-close-button");
        crewCloseButton = RequireElement<Button>("crew-close-button");
        roadCloseButton = RequireElement<Button>("road-close-button");
        modeEliminationButton = RequireElement<Button>("mode-elimination");
        modeKingButton = RequireElement<Button>("mode-king");
        modeEscortButton = RequireElement<Button>("mode-escort");
        fogToggle = RequireElement<Toggle>("fog-toggle");
        trophyCount = RequireElement<Label>("trophy-count");
        trophyNext = RequireElement<Label>("trophy-next");
        trophyNextChip = RequireElement<VisualElement>("trophy-next-chip");
        bucksCount = RequireElement<Label>("bucks-count");
        trophyFill = RequireElement<VisualElement>("trophy-fill");
        trophyNextPortrait = RequireElement<VisualElement>("trophy-next-portrait");
        crewPlates = RequireElement<VisualElement>("crew-plates");
        modeIcon = RequireElement<VisualElement>("mode-icon");
        modeFogIcon = RequireElement<VisualElement>("mode-fog-icon");
        screenElement = RequireElement<VisualElement>("screen");
        homeTop = root.Q<VisualElement>(className: "home-top");
        homeSide = root.Q<VisualElement>(className: "home-side");
        homeBottom = root.Q<VisualElement>(className: "home-bottom");
        modeName = RequireElement<Label>("mode-name");
        modeDetail = RequireElement<Label>("mode-detail");
        crewSlots = RequireElement<VisualElement>("crew-slots");
        crewRoster = RequireElement<ScrollView>("crew-roster");
        roadTotal = RequireElement<Label>("road-total");
        roadScroll = RequireElement<ScrollView>("road-scroll");
        roadTrack = RequireElement<VisualElement>("road-track");
        roadFill = RequireElement<VisualElement>("road-fill");
        roadNodes = RequireElement<VisualElement>("road-nodes");
        unlockOverlay = RequireElement<VisualElement>("unlock-overlay");
        unlockBurst = RequireElement<VisualElement>("unlock-burst");
        unlockRays = RequireElement<VisualElement>("unlock-rays");
        unlockPortrait = RequireElement<VisualElement>("unlock-portrait");
        unlockName = RequireElement<Label>("unlock-name");
        unlockClass = RequireElement<Label>("unlock-class");
        unlockEyebrow = RequireElement<Label>("unlock-eyebrow");
        unlockContinueButton = RequireElement<Button>("unlock-continue-button");
        clickSoundButtons = new[]
        {
            playButton,
            friendlyButton,
            tutorialButton,
            charactersButton,
            trophyButton,
            modeButton,
            settingsButton,
            settingsCreditsButton,
            creditsButton,
            quitButton,
            settingsCloseButton,
            creditsCloseButton,
            modeCloseButton,
            crewCloseButton,
            roadCloseButton,
            modeEliminationButton,
            modeKingButton,
            modeEscortButton,
            unlockContinueButton,
        };
    }

    private T RequireElement<T>(string elementName)
        where T : VisualElement
    {
        T element = root.Q<T>(elementName);
        if (element == null)
        {
            Debug.LogError(
                $"[TitleScreenUIController] Missing required {typeof(T).Name} '{elementName}'."
            );
        }
        return element;
    }

    private void RegisterCallbacks()
    {
        if (callbacksRegistered)
            return;

        foreach (Button button in clickSoundButtons)
        {
            if (button != null)
                button.clicked += PlayClick;
        }

        settings.Bind();
        Subscribe(playButton, StartBattle);
        Subscribe(friendlyButton, StartFriendlyBattle);
        Subscribe(tutorialButton, StartTutorial);
        Subscribe(charactersButton, OpenCharacters);
        Subscribe(trophyButton, OpenRoad);
        Subscribe(modeButton, OpenMode);
        Subscribe(settingsButton, OpenSettings);
        Subscribe(settingsCreditsButton, OpenCreditsFromSettings);
        Subscribe(creditsButton, OpenCredits);
        Subscribe(quitButton, QuitGame);
        Subscribe(settingsCloseButton, CloseModalFromButton);
        Subscribe(creditsCloseButton, CloseModalFromButton);
        Subscribe(modeCloseButton, CloseModalFromButton);
        Subscribe(crewCloseButton, CloseModalFromButton);
        Subscribe(roadCloseButton, CloseModalFromButton);
        Subscribe(modeEliminationButton, SelectElimination);
        Subscribe(modeKingButton, SelectKingOfTheHill);
        Subscribe(modeEscortButton, SelectEscort);
        Subscribe(unlockContinueButton, ContinueUnlock);
        fogToggle?.RegisterValueChangedCallback(OnFogChanged);
        PlayerProfile.Changed += RefreshHome;

        crewRoster?.AddManipulator(stripScroller);
        roadScroll?.RegisterCallback<WheelEvent>(OnRoadWheel, TrickleDown.TrickleDown);
        root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        root.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
        callbacksRegistered = true;
    }

    private void UnregisterCallbacks()
    {
        if (!callbacksRegistered)
            return;

        foreach (Button button in clickSoundButtons)
        {
            if (button != null)
                button.clicked -= PlayClick;
        }

        settings.Unbind();
        Unsubscribe(playButton, StartBattle);
        Unsubscribe(friendlyButton, StartFriendlyBattle);
        Unsubscribe(tutorialButton, StartTutorial);
        Unsubscribe(charactersButton, OpenCharacters);
        Unsubscribe(trophyButton, OpenRoad);
        Unsubscribe(modeButton, OpenMode);
        Unsubscribe(settingsButton, OpenSettings);
        Unsubscribe(settingsCreditsButton, OpenCreditsFromSettings);
        Unsubscribe(creditsButton, OpenCredits);
        Unsubscribe(quitButton, QuitGame);
        Unsubscribe(settingsCloseButton, CloseModalFromButton);
        Unsubscribe(creditsCloseButton, CloseModalFromButton);
        Unsubscribe(modeCloseButton, CloseModalFromButton);
        Unsubscribe(crewCloseButton, CloseModalFromButton);
        Unsubscribe(roadCloseButton, CloseModalFromButton);
        Unsubscribe(modeEliminationButton, SelectElimination);
        Unsubscribe(modeKingButton, SelectKingOfTheHill);
        Unsubscribe(modeEscortButton, SelectEscort);
        Unsubscribe(unlockContinueButton, ContinueUnlock);
        fogToggle?.UnregisterValueChangedCallback(OnFogChanged);
        PlayerProfile.Changed -= RefreshHome;

        crewRoster?.RemoveManipulator(stripScroller);
        roadScroll?.UnregisterCallback<WheelEvent>(OnRoadWheel, TrickleDown.TrickleDown);
        root.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        root.UnregisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
        callbacksRegistered = false;
    }

    private static void Subscribe(Button button, System.Action action)
    {
        if (button != null)
            button.clicked += action;
    }

    private static void Unsubscribe(Button button, System.Action action)
    {
        if (button != null)
            button.clicked -= action;
    }

    private void PlayClick()
    {
        AudioManager.Instance?.PlayButtonClick();
    }

    // === HOME ===

    private void RefreshHome()
    {
        if (root == null)
            return;

        int trophies = PlayerProfile.Trophies;
        int shownForBar = RefreshCounters(trophies, PlayerProfile.Bucks);
        if (roadTotal != null)
            roadTotal.text = CurrencyTicker.Format(trophies);

        bool hasNext = PlayerProfile.TryGetNextMilestone(out TrophyMilestone next);
        int previousThreshold = PreviousThreshold(next);
        float progress = hasNext
            ? Mathf.InverseLerp(previousThreshold, next.Trophies, shownForBar)
            : 1f;
        if (trophyFill != null)
            trophyFill.style.width = Length.Percent(progress * 100f);
        if (trophyNext != null)
            trophyNext.text = hasNext ? CurrencyTicker.Format(next.Trophies) : string.Empty;
        trophyNextChip?.EnableInClassList("hidden", !hasNext);
        if (hasNext)
            ShowReward(trophyNextPortrait, next);
        trophyNextPortrait?.EnableInClassList("hidden", !hasNext);

        RefreshCrewStage();
        RefreshMode();
    }

    private int RefreshCounters(int trophies, int bucks)
    {
        int fromTrophies = shownTrophies < 0 ? trophies : shownTrophies;
        int fromBucks = shownBucks < 0 ? bucks : shownBucks;
        if (holdCounters)
        {
            CurrencyTicker.Run(trophyCount, fromTrophies, fromTrophies);
            CurrencyTicker.Run(bucksCount, fromBucks, fromBucks);
            return fromTrophies;
        }

        trophyTicker?.Pause();
        bucksTicker?.Pause();
        trophyTicker = CurrencyTicker.Run(trophyCount, fromTrophies, trophies, CountUpDelayMilliseconds);
        bucksTicker = CurrencyTicker.Run(bucksCount, fromBucks, bucks, CountUpDelayMilliseconds);
        shownTrophies = trophies;
        shownBucks = bucks;
        return trophies;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetShownCounts()
    {
        shownTrophies = -1;
        shownBucks = -1;
    }

    private static int PreviousThreshold(TrophyMilestone next)
    {
        int previous = 0;
        foreach (TrophyMilestone milestone in PlayerProfile.Road)
        {
            if (milestone.Trophies >= next.Trophies)
                break;
            previous = milestone.Trophies;
        }
        return previous;
    }

    private void RefreshCrewStage()
    {
        int[] saved = PlayerProfile.GetCrew(Catalog);
        crewStage?.Show(saved, Catalog);
        if (crewPlates == null || crewPlates.childCount == saved.Length)
            return;

        crewPlates.Clear();
        plateButtons.Clear();
        for (int slot = 0; slot < saved.Length; slot++)
        {
            int slotIndex = slot;
            Button plate = new() { name = $"crew-plate-{slot}", tooltip = "Edit crew" };
            plate.clicked += () => ClickPlate(slotIndex);
            plate.AddToClassList("home-plate");
            plate.RegisterCallback<PointerDownEvent>(evt => PressPlate(slotIndex, evt), TrickleDown.TrickleDown);
            plate.RegisterCallback<PointerMoveEvent>(evt => DragPlate(slotIndex, evt), TrickleDown.TrickleDown);
            plate.RegisterCallback<PointerUpEvent>(evt => ReleasePlate(slotIndex, evt), TrickleDown.TrickleDown);
            plate.RegisterCallback<PointerCaptureOutEvent>(_ => EndPlateSpin());
            plate.style.visibility = Visibility.Hidden;
            crewPlates.Add(plate);
            plateButtons.Add(plate);
        }
        ConsoleUiNavigation.ConfigureButtons(crewPlates);
        root.schedule.Execute(PositionPlates);
    }

    private void ClickPlate(int slot)
    {
        if (suppressPlateClick)
            return;
        PlayClick();
        OpenCrewAt(slot);
    }

    private void PressPlate(int slot, PointerDownEvent evt)
    {
        if (!evt.isPrimary || evt.button != 0)
            return;
        EndPlateSpin();
        spinSlot = slot;
        spinPointer = evt.pointerId;
        spinOriginX = spinLastX = evt.position.x;
        spinLastTime = Time.unscaledTime;
        spinVelocity = 0f;
    }

    private void DragPlate(int slot, PointerMoveEvent evt)
    {
        if (slot != spinSlot || evt.pointerId != spinPointer)
            return;

        if (!spinning)
        {
            if (Mathf.Abs(evt.position.x - spinOriginX) < SpinDragThreshold)
                return;
            spinning = true;
            crewStage?.BeginSpin(slot);
        }
        float delta = evt.position.x - spinLastX;
        float elapsed = Time.unscaledTime - spinLastTime;
        spinLastX = evt.position.x;
        spinLastTime = Time.unscaledTime;
        if (elapsed > 0f)
            spinVelocity = Mathf.Lerp(spinVelocity, delta / elapsed, 0.55f);
        crewStage?.SpinBy(slot, delta);
    }

    private void ReleasePlate(int slot, PointerUpEvent evt)
    {
        if (slot != spinSlot || evt.pointerId != spinPointer)
            return;
        if (spinning)
        {
            suppressPlateClick = true;
            root.schedule.Execute(() => suppressPlateClick = false);
            if (Time.unscaledTime - spinLastTime > SpinHoldSeconds)
                spinVelocity = 0f;
        }
        EndPlateSpin();
    }

    private void EndPlateSpin()
    {
        if (spinning)
            crewStage?.EndSpin(spinSlot, spinVelocity);
        spinning = false;
        spinSlot = -1;
        spinPointer = PointerId.invalidPointerId;
    }

    private void PositionPlates()
    {
        Camera cam = crewStage != null ? crewStage.StageCamera : null;
        if (root?.panel == null || cam == null)
            return;

        FitStageToFreeArea();

        int count = plateButtons.Count;
        float[] centers = new float[count];
        for (int slot = 0; slot < count; slot++)
            centers[slot] = crewStage.TryGetFootPosition(slot, out Vector3 foot)
                ? RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, foot, cam).x
                : float.NaN;

        for (int slot = 0; slot < count; slot++)
        {
            Button plate = plateButtons[slot];
            if (!crewStage.TryGetFootPosition(slot, out Vector3 foot))
            {
                plate.style.visibility = Visibility.Hidden;
                continue;
            }
            Vector2 point = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, foot, cam);
            float bottom = point.y + PlateGap;
            float top = bottom;
            float halfWidth = 0f;
            if (crewStage.TryGetFigureBounds(slot, out Bounds figure))
            {
                foreach (Vector3 corner in Corners(figure))
                {
                    Vector2 projected = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, corner, cam);
                    top = Mathf.Min(top, projected.y);
                    halfWidth = Mathf.Max(halfWidth, Mathf.Abs(projected.x - point.x));
                }
            }
            halfWidth = Mathf.Min(halfWidth, HalfGapToNeighbour(centers, slot));
            plate.style.left = point.x;
            plate.style.top = top;
            plate.style.width = halfWidth * 2f;
            plate.style.height = bottom - top;
            plate.style.visibility = Visibility.Visible;
        }
    }

    private void FitStageToFreeArea()
    {
        if (screenElement == null)
            return;

        Rect panel = root.worldBound;
        Rect bounds = screenElement.worldBound;
        if (panel.width <= 0f || panel.height <= 0f || bounds.width <= 0f)
            return;

        IResolvedStyle padding = screenElement.resolvedStyle;
        float left = bounds.xMin + padding.paddingLeft;
        float right = bounds.xMax - padding.paddingRight;
        float top = homeTop != null ? homeTop.worldBound.yMax : bounds.yMin + padding.paddingTop;
        if (homeSide != null)
            left = Mathf.Max(left, homeSide.worldBound.xMax);
        right = Mathf.Min(right, panel.xMin + panel.xMax - left);
        float bottom = (homeBottom != null ? homeBottom.worldBound.yMin : bounds.yMax - padding.paddingBottom) - StageGap;
        if (right - left <= 1f || bottom - top <= 1f)
            return;

        crewStage.SetFreeArea(new Rect(
            (left - panel.xMin) / panel.width,
            1f - (bottom - panel.yMin) / panel.height,
            (right - left) / panel.width,
            (bottom - top) / panel.height
        ));
    }

    private static float HalfGapToNeighbour(float[] centers, int slot)
    {
        float half = float.MaxValue;
        foreach (int neighbour in new[] { slot - 1, slot + 1 })
        {
            if (neighbour >= 0 && neighbour < centers.Length && !float.IsNaN(centers[neighbour]))
                half = Mathf.Min(half, Mathf.Abs(centers[neighbour] - centers[slot]) * 0.5f);
        }
        return half;
    }

    private static IEnumerable<Vector3> Corners(Bounds bounds)
    {
        for (int corner = 0; corner < 8; corner++)
            yield return new Vector3(
                (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
    }

    private void RefreshMode()
    {
        GameMode mode = PlayerProfile.GameMode;
        bool fog = PlayerProfile.FogOfWar;
        if (modeName != null)
            modeName.text = new MatchOptions { gameMode = mode }.GameModeDisplayName;
        if (modeDetail != null)
            modeDetail.text = fog ? "Fog of war" : "Full visibility";
        modeFogIcon?.EnableInClassList("home-mode__fog--off", !fog);
        if (modeIcon != null)
        {
            modeIcon.EnableInClassList("toy-icon--elimination", mode == GameMode.Elimination);
            modeIcon.EnableInClassList("toy-icon--hill", mode == GameMode.KingOfTheHill);
            modeIcon.EnableInClassList("toy-icon--escort", mode == GameMode.EscortThePresident);
        }
        modeEliminationButton?.EnableInClassList("button--selected", mode == GameMode.Elimination);
        modeKingButton?.EnableInClassList("button--selected", mode == GameMode.KingOfTheHill);
        modeEscortButton?.EnableInClassList("button--selected", mode == GameMode.EscortThePresident);
        RefreshModeLock(modeEliminationButton, PlayerProfile.ModeThreshold(GameMode.Elimination), PlayerProfile.IsModeUnlocked(GameMode.Elimination));
        RefreshModeLock(modeKingButton, PlayerProfile.ModeThreshold(GameMode.KingOfTheHill), PlayerProfile.IsModeUnlocked(GameMode.KingOfTheHill));
        RefreshModeLock(modeEscortButton, PlayerProfile.ModeThreshold(GameMode.EscortThePresident), PlayerProfile.IsModeUnlocked(GameMode.EscortThePresident));
        fogToggle?.SetValueWithoutNotify(fog);
        fogToggle?.SetEnabled(PlayerProfile.IsFogUnlocked(mode));
        RefreshModeLock(fogToggle?.parent, PlayerProfile.FogThreshold(mode), PlayerProfile.IsFogUnlocked(mode));
    }

    private static void RefreshModeLock(VisualElement owner, int threshold, bool unlocked)
    {
        if (owner == null)
            return;
        if (owner is Button button)
            button.SetEnabled(unlocked);
        owner.Q<VisualElement>(className: "home-unit__lock")?.RemoveFromHierarchy();
        if (!unlocked && threshold >= 0)
            owner.Add(BuildLockBadge(threshold));
    }

    private UnitData UnitAt(int unitIndex)
    {
        IReadOnlyList<UnitData> catalog = Catalog;
        return catalog != null && unitIndex >= 0 && unitIndex < catalog.Count
            ? catalog[unitIndex]
            : null;
    }

    private string UnitName(int unitIndex)
    {
        UnitData data = UnitAt(unitIndex);
        return data != null ? data.unitName : "Unit";
    }

    private static void SetPortrait(VisualElement element, UnitData data)
    {
        if (element == null)
            return;
        foreach (VisualElement icon in element.Query<VisualElement>(className: "home-reward-icon").ToList())
            icon.RemoveFromHierarchy();
        element.style.backgroundImage =
            data != null && data.unitSprite != null
                ? new StyleBackground(data.unitSprite)
                : new StyleBackground(StyleKeyword.None);
    }

    private void ShowReward(VisualElement element, TrophyMilestone milestone)
    {
        if (element == null)
            return;
        if (milestone.Reward == RoadReward.Unit)
        {
            SetPortrait(element, UnitAt(milestone.UnitIndex));
            return;
        }

        SetPortrait(element, null);
        element.Add(RewardIcon(ModeIconClass(milestone.Mode), "home-reward-icon"));
        if (milestone.Reward == RoadReward.Fog)
            element.Add(RewardIcon("toy-icon--fog", "home-reward-icon", "home-reward-icon--badge"));
    }

    private static VisualElement RewardIcon(params string[] classes)
    {
        VisualElement icon = new() { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("toy-icon");
        foreach (string className in classes)
            icon.AddToClassList(className);
        return icon;
    }

    private static string ModeIconClass(GameMode mode) =>
        mode switch
        {
            GameMode.KingOfTheHill => "toy-icon--hill",
            GameMode.EscortThePresident => "toy-icon--escort",
            _ => "toy-icon--elimination",
        };

    private static string ModeName(GameMode mode) => new MatchOptions { gameMode = mode }.GameModeDisplayName;

    private string RewardName(TrophyMilestone milestone) =>
        milestone.Reward switch
        {
            RoadReward.Mode => ModeName(milestone.Mode),
            RoadReward.Fog => $"{ModeName(milestone.Mode)} fog",
            _ => UnitName(milestone.UnitIndex),
        };

    // === MATCH LAUNCH ===

    private void StartBattle()
    {
        if (Catalog == null)
        {
            Debug.LogError("[TitleScreenUIController] No unit catalog assigned; cannot start a battle.");
            return;
        }
        BattleSession.Begin(Catalog);
        SceneManager.LoadScene("JoinGame");
    }

    private void StartFriendlyBattle()
    {
        BattleSession.End();
        MatchOptions.SetCurrent(MatchOptions.Default);
        SceneManager.LoadScene("JoinGame");
    }

    // The tutorial needs the join scene's NetworkManager, so it routes through there and starts its own loopback host.
    private void StartTutorial()
    {
        BattleSession.End();
        TutorialSession.Begin();
        MatchOptions.SetCurrent(TutorialSession.BuildMatchOptions());
        SceneManager.LoadScene("JoinGame");
    }

    private void OpenCharacters()
    {
        SceneManager.LoadScene("Characters");
    }

    // === MODE ===

    private void OpenMode()
    {
        RefreshMode();
        Button selected = PlayerProfile.GameMode switch
        {
            GameMode.KingOfTheHill => modeKingButton,
            GameMode.EscortThePresident => modeEscortButton,
            _ => modeEliminationButton,
        };
        ShowModal(modeModal, selected, modeButton);
    }

    private void SelectElimination() => PlayerProfile.GameMode = GameMode.Elimination;

    private void SelectKingOfTheHill() => PlayerProfile.GameMode = GameMode.KingOfTheHill;

    private void SelectEscort() => PlayerProfile.GameMode = GameMode.EscortThePresident;

    private void OnFogChanged(ChangeEvent<bool> evt)
    {
        PlayerProfile.FogOfWar = evt.newValue;
    }

    // === CREW ===

    private void BuildCrewEditor()
    {
        if (crewSlots == null || crewRoster == null || crew == null)
            return;

        EndSlotDrag();
        heldSlot = -1;
        swapTarget = -1;
        crewSlots.Clear();
        slotButtons.Clear();
        for (int slot = 0; slot < crew.Length; slot++)
        {
            int slotIndex = slot;
            Button button = new(() => SelectSlot(slotIndex)) { name = $"crew-slot-{slot}" };
            button.AddToClassList("button");
            button.AddToClassList("home-slot");
            button.EnableInClassList("home-slot--last", slot == crew.Length - 1);
            VisualElement portrait = new() { name = "portrait", pickingMode = PickingMode.Ignore };
            portrait.AddToClassList("home-slot__portrait");
            portrait.Add(BuildSwapIcon());
            Label name = new() { name = "name", pickingMode = PickingMode.Ignore };
            name.AddToClassList("toy-button__label");
            name.AddToClassList("home-slot__name");
            button.Add(portrait);
            button.Add(name);
            button.clicked += PlayClick;
            button.RegisterCallback<PointerDownEvent>(evt => PressSlot(slotIndex, evt), TrickleDown.TrickleDown);
            button.RegisterCallback<PointerMoveEvent>(evt => DragSlot(slotIndex, evt), TrickleDown.TrickleDown);
            button.RegisterCallback<PointerUpEvent>(evt => ReleaseSlot(slotIndex, evt), TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCaptureOutEvent>(_ => DropSlot(-1));
            button.RegisterCallback<FocusInEvent>(_ => AimHeldSlot(slotIndex));
            crewSlots.Add(button);
            slotButtons.Add(button);
        }

        crewRoster.Clear();
        rosterCards.Clear();
        IReadOnlyList<UnitData> catalog = Catalog;
        for (int unitIndex = 0; catalog != null && unitIndex < catalog.Count; unitIndex++)
        {
            UnitData data = catalog[unitIndex];
            if (data == null || !data.IsRosterEligible)
                continue;

            int captured = unitIndex;
            bool unlocked = PlayerProfile.IsUnlocked(unitIndex);
            Button button = new() { name = $"crew-unit-{unitIndex}" };
            button.AddToClassList("button");
            button.AddToClassList("home-unit");
            button.EnableInClassList("home-unit--locked", !unlocked);
            button.clicked += () => InspectCandidate(captured);
            VisualElement portrait = new() { pickingMode = PickingMode.Ignore };
            portrait.AddToClassList("home-unit__portrait");
            SetPortrait(portrait, data);
            if (!unlocked)
                portrait.Add(BuildLockBadge(PlayerProfile.UnlockThreshold(unitIndex)));
            Label name = new(data.unitName) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("toy-button__label");
            name.AddToClassList("home-unit__name");
            Label unitClass = new(data.unitClass.ToString()) { pickingMode = PickingMode.Ignore };
            unitClass.AddToClassList("home-unit__class");
            button.Add(portrait);
            button.Add(name);
            button.Add(unitClass);
            button.clicked += PlayClick;
            rosterCards[unitIndex] = button;
            crewRoster.Add(button);
        }
        RefreshCrewEditor();
    }

    private static VisualElement BuildSwapIcon()
    {
        VisualElement center = new() { pickingMode = PickingMode.Ignore };
        center.AddToClassList("home-crew-center");
        VisualElement icon = new() { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("toy-icon");
        icon.AddToClassList("toy-icon--swap");
        center.Add(icon);
        return center;
    }

    private static VisualElement BuildLockBadge(int trophies)
    {
        VisualElement badge = new() { pickingMode = PickingMode.Ignore };
        badge.AddToClassList("home-unit__lock");
        VisualElement icon = new() { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("toy-icon");
        icon.AddToClassList("toy-icon--trophy");
        Label label = new(trophies.ToString()) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("home-unit__lock-label");
        badge.Add(icon);
        badge.Add(label);
        return badge;
    }

    private void RefreshCrewEditor()
    {
        for (int slot = 0; slot < slotButtons.Count && slot < crew.Length; slot++)
        {
            Button button = slotButtons[slot];
            UnitData data = UnitAt(crew[slot]);
            SetPortrait(button.Q<VisualElement>("portrait"), data);
            button.Q<Label>("name").text = data != null ? data.unitName : "Empty";
            button.EnableInClassList("button--selected", slot == activeSlot);
            button.EnableInClassList("home-slot--swap", slot == swapTarget);
            button.EnableInClassList("home-slot--held", slot == heldSlot);
            button.EnableInClassList("home-slot--dragging", dragGhost != null && slot == dragSlot);
        }

        foreach (KeyValuePair<int, Button> entry in rosterCards)
            entry.Value.EnableInClassList("hidden", System.Array.IndexOf(crew, entry.Key) >= 0);
    }

    private void OpenCrewAt(int slot)
    {
        crew = PlayerProfile.GetCrew(Catalog);
        activeSlot = Mathf.Clamp(slot, 0, crew.Length - 1);
        BuildCrewEditor();
        ConsoleUiNavigation.ConfigureButtons(crewModal);
        ShowModal(crewModal, slotButtons.Count > activeSlot ? slotButtons[activeSlot] : crewCloseButton, plateButtons[activeSlot]);
    }

    private void InspectSlot()
    {
        CancelHeldSlot();
        info.Open(UnitAt(crew[activeSlot]), slotInfo);
    }

    private void InspectCandidate(int index)
    {
        CancelHeldSlot();
        bool unlocked = PlayerProfile.IsSelectable(Catalog, index);
        string label = unlocked ? $"Replace {UnitAt(crew[activeSlot]).unitName}"
            : $"Unlock at {PlayerProfile.UnlockThreshold(index)} trophies";
        info.Open(UnitAt(index), rosterCards[index], label, unlocked ? () => AssignUnit(index) : null);
    }

    private void SelectSlot(int slot)
    {
        if (suppressSlotSelect)
            return;

        if (heldSlot >= 0)
        {
            int held = heldSlot;
            heldSlot = -1;
            swapTarget = -1;
            if (slot != held)
                SwapSlots(held, slot, PortraitPosition(held));
            else
                RefreshCrewEditor();
            return;
        }

        if (slot == activeSlot && !ConsoleUiNavigation.IsEnabled)
        {
            info.Open(UnitAt(crew[slot]), slotButtons[slot]);
            return;
        }
        if (ConsoleUiNavigation.IsEnabled && slot == activeSlot)
            heldSlot = slot;
        activeSlot = slot;
        RefreshCrewEditor();
    }

    private bool CancelHeldSlot()
    {
        if (heldSlot < 0)
            return false;
        heldSlot = -1;
        swapTarget = -1;
        RefreshCrewEditor();
        return true;
    }

    private void AimHeldSlot(int slot)
    {
        if (heldSlot < 0)
            return;
        swapTarget = slot == heldSlot ? -1 : slot;
        RefreshCrewEditor();
    }

    private void PressSlot(int slot, PointerDownEvent evt)
    {
        if (!evt.isPrimary || evt.button != 0 || heldSlot >= 0)
            return;
        EndSlotDrag();
        dragSlot = slot;
        dragPointer = evt.pointerId;
        dragOrigin = evt.position;
    }

    private void DragSlot(int slot, PointerMoveEvent evt)
    {
        if (slot != dragSlot || evt.pointerId != dragPointer)
            return;

        Vector2 pointer = evt.position;
        if (dragGhost == null)
        {
            if (Vector2.Distance(pointer, dragOrigin) < SlotDragThreshold)
                return;
            LiftSlot(slot);
        }
        Vector2 local = crewModal.WorldToLocal(pointer + dragGrabOffset);
        dragGhost.style.left = local.x;
        dragGhost.style.top = local.y;

        int target = -1;
        for (int other = 0; other < slotButtons.Count; other++)
        {
            if (other != slot && slotButtons[other].worldBound.Contains(pointer))
                target = other;
        }
        if (target != swapTarget)
        {
            swapTarget = target;
            RefreshCrewEditor();
        }
    }

    private void LiftSlot(int slot)
    {
        VisualElement portrait = slotButtons[slot].Q<VisualElement>("portrait");
        Rect bounds = portrait.worldBound;
        dragGrabOffset = bounds.position - dragOrigin;
        dragGhost = new VisualElement { pickingMode = PickingMode.Ignore };
        dragGhost.AddToClassList("home-slot-ghost");
        dragGhost.style.width = bounds.width;
        dragGhost.style.height = bounds.height;
        dragGhost.style.backgroundImage = new StyleBackground(portrait.resolvedStyle.backgroundImage);
        crewModal.Add(dragGhost);
        slotButtons[slot].CapturePointer(dragPointer);
        RefreshCrewEditor();
    }

    private void ReleaseSlot(int slot, PointerUpEvent evt)
    {
        if (slot != dragSlot || evt.pointerId != dragPointer)
            return;
        if (dragGhost != null)
        {
            suppressSlotSelect = true;
            root.schedule.Execute(() => suppressSlotSelect = false);
        }
        DropSlot(swapTarget);
    }

    private void DropSlot(int target)
    {
        if (dragSlot < 0)
            return;

        int from = dragSlot;
        bool lifted = dragGhost != null;
        Vector2 dropped = lifted ? dragGhost.worldBound.position : Vector2.zero;
        EndSlotDrag();
        if (!lifted)
            return;
        if (target >= 0)
            SwapSlots(from, target, dropped);
        else
            AnimateSlot(from, dropped - PortraitPosition(from));
    }

    private void EndSlotDrag()
    {
        dragGhost?.RemoveFromHierarchy();
        dragGhost = null;
        dragSlot = -1;
        dragPointer = PointerId.invalidPointerId;
        swapTarget = -1;
        if (crew != null)
            RefreshCrewEditor();
    }

    private void SwapSlots(int from, int to, Vector2 fromShownAt)
    {
        Vector2 fromAt = PortraitPosition(from);
        Vector2 toAt = PortraitPosition(to);
        (crew[from], crew[to]) = (crew[to], crew[from]);
        PlayerProfile.SetCrew(crew);
        RefreshCrewEditor();
        AnimateSlot(to, fromShownAt - toAt);
        AnimateSlot(from, toAt - fromAt);
    }

    private Vector2 PortraitPosition(int slot)
    {
        return slotButtons[slot].Q<VisualElement>("portrait").layout.position
            + slotButtons[slot].worldBound.position;
    }

    private void AssignUnit(int unitIndex)
    {
        if (crew == null || !PlayerProfile.IsSelectable(Catalog, unitIndex) || System.Array.IndexOf(crew, unitIndex) >= 0)
            return;

        crew[activeSlot] = unitIndex;
        PlayerProfile.SetCrew(crew);
        RefreshCrewEditor();
        slotButtons[activeSlot].Focus();
        AnimateSlot(activeSlot, Vector2.zero);
    }

    private void AnimateSlot(int slot, Vector2 fromOffset)
    {
        if (slot < 0 || slot >= slotButtons.Count)
            return;

        Button button = slotButtons[slot];
        VisualElement[] parts = { button.Q<VisualElement>("portrait"), button.Q<Label>("name") };
        if (slotAnimations.TryGetValue(slot, out ValueAnimation<float> running) && running.isRunning)
            running.Stop();
        slotAnimations[slot] = button.experimental.animation
            .Start(0f, 1f, SlotAnimationMilliseconds, (_, progress) =>
            {
                Vector2 offset = fromOffset * (1f - progress);
                Translate translate = new(offset.x, offset.y);
                Scale scale = new(Vector2.one * Mathf.LerpUnclamped(SlotAnimationStartScale, 1f, progress));
                foreach (VisualElement part in parts)
                {
                    part.style.translate = translate;
                    part.style.scale = scale;
                }
            })
            .Ease(Easing.OutBack)
            .KeepAlive();
    }

    // === TROPHY ROAD ===

    private void OpenRoad()
    {
        BuildRoad();
        ShowModal(roadModal, roadCloseButton, trophyButton);
        root.schedule.Execute(ScrollRoadToPlayer).ExecuteLater(30);
    }

    private void OnRoadWheel(WheelEvent evt)
    {
        evt.StopImmediatePropagation();
        Scroller scroller = roadScroll.horizontalScroller;
        scroller.value = Mathf.Clamp(
            scroller.value - evt.delta.x * roadScroll.mouseWheelScrollSize,
            scroller.lowValue,
            scroller.highValue);
    }

    private void BuildRoad()
    {
        if (roadNodes == null || roadTrack == null)
            return;

        roadNodes.Clear();
        int best = PlayerProfile.BestTrophies;
        int trophies = PlayerProfile.Trophies;
        bool nextMarked = false;

        roadNodes.Add(BuildStarterNode());
        foreach (TrophyMilestone milestone in PlayerProfile.Road)
        {
            bool reached = best >= milestone.Trophies;
            bool isNext = !reached && !nextMarked;
            nextMarked |= isNext;
            roadNodes.Add(BuildMilestoneNode(milestone, reached, isNext));
        }

        int nodeCount = PlayerProfile.Road.Count + 1;
        roadTrack.style.width = RoadPadding * 2f + RoadNodeWidth * nodeCount;
        float playerX = RoadPositionFor(trophies);
        if (roadFill != null)
            roadFill.style.width = playerX;

        VisualElement marker = new() { name = "road-you", pickingMode = PickingMode.Ignore };
        marker.AddToClassList("home-road-you");
        marker.style.left = playerX;
        roadNodes.Add(marker);
    }

    private static float NodeCenter(int nodeIndex)
    {
        return RoadPadding + RoadNodeWidth * nodeIndex + RoadNodeWidth * 0.5f;
    }

    private static float RoadPositionFor(int trophies)
    {
        IReadOnlyList<TrophyMilestone> road = PlayerProfile.Road;
        int previous = 0;
        for (int index = 0; index < road.Count; index++)
        {
            int threshold = road[index].Trophies;
            if (trophies < threshold)
            {
                float t = Mathf.InverseLerp(previous, threshold, trophies);
                return Mathf.Lerp(NodeCenter(index), NodeCenter(index + 1), t);
            }
            previous = threshold;
        }
        return NodeCenter(road.Count);
    }

    private VisualElement BuildStarterNode()
    {
        VisualElement node = NewNode(true, false);
        VisualElement card = node.Q<VisualElement>("card");
        VisualElement grid = new() { pickingMode = PickingMode.Ignore };
        grid.AddToClassList("home-road-node__starters");
        for (int unitIndex = 0; unitIndex < PlayerProfile.StarterUnitCount; unitIndex++)
        {
            VisualElement portrait = new() { pickingMode = PickingMode.Ignore };
            portrait.AddToClassList("home-road-node__starter");
            SetPortrait(portrait, UnitAt(unitIndex));
            grid.Add(portrait);
        }
        card.Add(grid);
        card.Add(NodeName("Starting crew"));
        node.Add(Threshold(0));
        AllowProgressJump(card, 0);
        return node;
    }

    private VisualElement BuildMilestoneNode(TrophyMilestone milestone, bool reached, bool isNext)
    {
        VisualElement node = NewNode(reached, isNext);
        VisualElement card = node.Q<VisualElement>("card");
        VisualElement portrait = new() { pickingMode = PickingMode.Ignore };
        portrait.AddToClassList("home-road-node__portrait");
        ShowReward(portrait, milestone);
        card.Add(portrait);
        card.Add(NodeName(RewardName(milestone)));
        node.Add(Threshold(milestone.Trophies));
        AllowProgressJump(card, milestone.Trophies);
        return node;
    }

    private void AllowProgressJump(VisualElement card, int trophies)
    {
        card.pickingMode = PickingMode.Position;
        IVisualElementScheduledItem hold = null;
        Vector3 pressedAt = Vector3.zero;
        void Cancel() => hold?.Pause();
        card.RegisterCallback<PointerDownEvent>(evt =>
        {
            Cancel();
            pressedAt = evt.position;
            hold = card.schedule.Execute(() => JumpToProgress(trophies));
            hold.ExecuteLater(ProgressHoldMilliseconds);
        });
        card.RegisterCallback<PointerMoveEvent>(evt =>
        {
            if ((evt.position - pressedAt).sqrMagnitude > ProgressHoldSlop * ProgressHoldSlop)
                Cancel();
        });
        card.RegisterCallback<PointerUpEvent>(_ => Cancel());
        card.RegisterCallback<PointerLeaveEvent>(_ => Cancel());
        card.RegisterCallback<PointerCancelEvent>(_ => Cancel());
        card.RegisterCallback<PointerCaptureOutEvent>(_ => Cancel());
    }

    private void JumpToProgress(int trophies)
    {
        PlayClick();
        PlayerProfile.SetProgress(trophies);
        foreach (TrophyMilestone unlock in PlayerProfile.TakeUnrevealedUnlocks())
            pendingUnlocks.Enqueue(unlock);
        if (pendingUnlocks.Count > 0)
        {
            holdCounters = true;
            ShowNextUnlock();
            return;
        }

        crew = PlayerProfile.GetCrew(Catalog);
        BuildCrewEditor();
        RefreshHome();
        BuildRoad();
        ScrollRoadToPlayer();
    }

    private static VisualElement NewNode(bool reached, bool isNext)
    {
        VisualElement node = new() { pickingMode = PickingMode.Ignore };
        node.AddToClassList("home-road-node");
        node.EnableInClassList("home-road-node--reached", reached);
        node.EnableInClassList("home-road-node--locked", !reached);
        node.EnableInClassList("home-road-node--next", isNext);
        VisualElement card = new() { name = "card", pickingMode = PickingMode.Ignore };
        card.AddToClassList("home-road-node__card");
        VisualElement pin = new() { pickingMode = PickingMode.Ignore };
        pin.AddToClassList("home-road-node__pin");
        node.Add(card);
        node.Add(pin);
        return node;
    }

    private static Label NodeName(string text)
    {
        Label label = new(text) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("home-road-node__name");
        return label;
    }

    private static VisualElement Threshold(int trophies)
    {
        VisualElement row = new() { pickingMode = PickingMode.Ignore };
        row.AddToClassList("home-road-node__threshold");
        VisualElement icon = new() { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("toy-icon");
        icon.AddToClassList("toy-icon--trophy");
        Label label = new(trophies.ToString()) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("home-road-node__threshold-label");
        row.Add(icon);
        row.Add(label);
        return row;
    }

    private void ScrollRoadToPlayer()
    {
        if (roadScroll == null)
            return;
        float viewport = roadScroll.contentViewport.layout.width;
        float target = RoadPositionFor(PlayerProfile.Trophies) - viewport * 0.5f;
        roadScroll.scrollOffset = new Vector2(Mathf.Max(0f, target), 0f);
    }

    // === UNLOCK REVEAL ===

    private void ShowNextUnlock()
    {
        if (unlockOverlay == null || pendingUnlocks.Count == 0)
            return;

        CloseModal(false);
        TrophyMilestone unlock = pendingUnlocks.Dequeue();
        ShowReward(unlockPortrait, unlock);
        UnitData data = unlock.Reward == RoadReward.Unit ? UnitAt(unlock.UnitIndex) : null;
        if (unlockEyebrow != null)
            unlockEyebrow.text = unlock.Reward switch
            {
                RoadReward.Mode => "New mode unlocked",
                RoadReward.Fog => "Fog of war unlocked",
                _ => "New unit unlocked",
            };
        if (unlockName != null)
            unlockName.text = unlock.Reward == RoadReward.Unit
                ? data != null ? data.unitName : "New unit"
                : ModeName(unlock.Mode);
        if (unlockClass != null)
            unlockClass.text = unlock.Reward switch
            {
                RoadReward.Mode => "Full visibility",
                RoadReward.Fog => "Fog of war",
                _ => data != null ? data.unitClass.ToString() : string.Empty,
            };

        unlockOverlay.RemoveFromClassList("hidden");
        unlockOverlay.BringToFront();
        unlockContinueButton?.SetEnabled(false);
        unlockCardTime = -1f;
        if (unlockBurst != null)
            unlockBurst.style.opacity = 0f;

        root.schedule.Execute(() => unlockOverlay.AddToClassList("home-unlock--open")).ExecuteLater(16);
        root.schedule.Execute(() =>
        {
            unlockOverlay.AddToClassList("home-unlock--stage-card");
            unlockCardTime = Time.unscaledTime;
            AudioManager.Instance?.PlayButtonClick();
        }).ExecuteLater(260);
        root.schedule.Execute(() => unlockOverlay.AddToClassList("home-unlock--stage-name")).ExecuteLater(720);
        root.schedule.Execute(() =>
        {
            unlockOverlay.AddToClassList("home-unlock--stage-done");
            unlockContinueButton?.SetEnabled(true);
            unlockContinueButton?.Focus();
        }).ExecuteLater(1100);

        unlockTicker?.Pause();
        unlockTicker = root.schedule.Execute(TickUnlock).Every(16);
    }

    private void TickUnlock()
    {
        raysAngle = (raysAngle + RaysDegreesPerSecond * 0.016f) % 360f;
        if (unlockRays != null)
            unlockRays.style.rotate = new Rotate(raysAngle);

        if (unlockBurst == null || unlockCardTime < 0f)
            return;
        float t = Mathf.Clamp01((Time.unscaledTime - unlockCardTime) / BurstSeconds);
        float eased = 1f - Mathf.Pow(1f - t, 3f);
        float scale = Mathf.Lerp(0.2f, 1.6f, eased);
        unlockBurst.style.scale = new Scale(new Vector2(scale, scale));
        unlockBurst.style.opacity = 1f - t;
    }

    private void ContinueUnlock()
    {
        if (unlockOverlay == null)
            return;

        unlockOverlay.RemoveFromClassList("home-unlock--stage-card");
        unlockOverlay.RemoveFromClassList("home-unlock--stage-name");
        unlockOverlay.RemoveFromClassList("home-unlock--stage-done");
        unlockOverlay.RemoveFromClassList("home-unlock--open");
        unlockContinueButton?.SetEnabled(false);
        unlockCardTime = -1f;

        if (pendingUnlocks.Count > 0)
        {
            root.schedule.Execute(ShowNextUnlock).ExecuteLater(280);
            return;
        }

        root.schedule.Execute(() =>
        {
            unlockTicker?.Pause();
            unlockTicker = null;
            unlockOverlay.AddToClassList("hidden");
            crew = PlayerProfile.GetCrew(Catalog);
            BuildCrewEditor();
            holdCounters = false;
            RefreshHome();
            playButton?.Focus();
        }).ExecuteLater(260);
    }

    private bool UnlockShowing => unlockOverlay != null && !unlockOverlay.ClassListContains("hidden");

    // === MODALS ===

    private void OpenSettings()
    {
        settings.ShowStoredSettings();
        ShowModal(settingsModal, settings.FirstControl, settingsButton);
    }

    private void OpenCredits()
    {
        ShowModal(creditsModal, creditsCloseButton, creditsButton);
    }

    private void OpenCreditsFromSettings()
    {
        ShowModal(creditsModal, creditsCloseButton, settingsButton);
    }

    private void ShowModal(VisualElement modal, VisualElement initialFocus, Button returnButton)
    {
        if (modal == null)
            return;

        CloseModal(false);
        activeModal = modal;
        modalReturnButton = returnButton;
        activeModal.RemoveFromClassList("hidden");
        activeModal.BringToFront();
        root.schedule.Execute(() => initialFocus?.Focus());
    }

    private void CloseModalFromButton()
    {
        CloseModal(true);
    }

    private void CloseModal(bool restoreFocus)
    {
        if (settingsModal != null && activeModal == settingsModal)
            GameSettings.Flush();

        settingsModal?.AddToClassList("hidden");
        creditsModal?.AddToClassList("hidden");
        modeModal?.AddToClassList("hidden");
        crewModal?.AddToClassList("hidden");
        roadModal?.AddToClassList("hidden");

        Button returnButton = modalReturnButton;
        activeModal = null;
        modalReturnButton = null;
        if (restoreFocus)
            root?.schedule.Execute(() => returnButton?.Focus());
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (info.IsOpen || evt.keyCode != KeyCode.Escape)
            return;

        if (UnlockShowing)
        {
            if (unlockContinueButton != null && unlockContinueButton.enabledSelf)
                ContinueUnlock();
            evt.StopImmediatePropagation();
            return;
        }

        if (activeModal == null)
            return;

        if (CancelHeldSlot())
        {
            evt.StopImmediatePropagation();
            return;
        }

        CloseModal(true);
        evt.StopImmediatePropagation();
    }

    private void OnGeometryChanged(GeometryChangedEvent evt) =>
        MobileDisplay.ApplyMenuBreakpoints(root, evt.newRect.width, evt.newRect.height);

    private void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
        Application.Quit();
    }
}
