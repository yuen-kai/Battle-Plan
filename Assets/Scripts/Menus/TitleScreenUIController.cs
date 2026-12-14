using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// The home screen. Crew, mode and fog are picked here ahead of time and kept in
/// <see cref="PlayerProfile"/>, so Battle goes straight to a random board against a random bot crew.
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class TitleScreenUIController : MonoBehaviour
{
    private const float RoadNodeWidth = 190f;
    private const float RoadPadding = 30f;
    private const float BurstSeconds = 0.7f;
    private const float RaysDegreesPerSecond = 9f;
    private const long CountUpDelayMilliseconds = 350;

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
    private VisualElement roadModal;
    private VisualElement activeModal;
    private SettingsPanelBinder settings;
    private Button playButton;
    private Button friendlyButton;
    private Button tutorialButton;
    private Button charactersButton;
    private Button crewButton;
    private Button trophyButton;
    private Button modeButton;
    private Button settingsButton;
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
    private Label modeName;
    private Label modeDetail;
    private VisualElement crewSlots;
    private VisualElement crewRoster;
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
    private Button unlockContinueButton;

    private readonly List<Button> slotButtons = new();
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
        crewButton = RequireElement<Button>("crew-button");
        trophyButton = RequireElement<Button>("trophy-button");
        modeButton = RequireElement<Button>("mode-button");
        settingsButton = RequireElement<Button>("settings-button");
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
        modeName = RequireElement<Label>("mode-name");
        modeDetail = RequireElement<Label>("mode-detail");
        crewSlots = RequireElement<VisualElement>("crew-slots");
        crewRoster = RequireElement<VisualElement>("crew-roster");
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
        unlockContinueButton = RequireElement<Button>("unlock-continue-button");
        clickSoundButtons = new[]
        {
            playButton,
            friendlyButton,
            tutorialButton,
            charactersButton,
            crewButton,
            trophyButton,
            modeButton,
            settingsButton,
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
        Subscribe(crewButton, OpenCrew);
        Subscribe(trophyButton, OpenRoad);
        Subscribe(modeButton, OpenMode);
        Subscribe(settingsButton, OpenSettings);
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
        Unsubscribe(crewButton, OpenCrew);
        Unsubscribe(trophyButton, OpenRoad);
        Unsubscribe(modeButton, OpenMode);
        Unsubscribe(settingsButton, OpenSettings);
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
        SetPortrait(trophyNextPortrait, hasNext ? UnitAt(next.UnitIndex) : null);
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
        if (crewPlates == null)
            return;

        crewPlates.Clear();
        plateButtons.Clear();
        for (int slot = 0; slot < saved.Length; slot++)
        {
            int slotIndex = slot;
            UnitData data = UnitAt(saved[slot]);
            Button plate = new(() => OpenCrewAt(slotIndex)) { name = $"crew-plate-{slot}", tooltip = "Edit crew" };
            plate.AddToClassList("home-plate");
            Label index = new($"Slot {slot + 1}") { pickingMode = PickingMode.Ignore };
            index.AddToClassList("home-plate__slot");
            Label name = new(data != null ? data.unitName : "Empty") { pickingMode = PickingMode.Ignore };
            name.AddToClassList("home-plate__name");
            plate.Add(index);
            plate.Add(name);
            plate.clicked += PlayClick;
            plate.style.visibility = Visibility.Hidden;
            crewPlates.Add(plate);
            plateButtons.Add(plate);
        }
        ConsoleUiNavigation.ConfigureButtons(crewPlates);
        root.schedule.Execute(PositionPlates);
    }

    private void PositionPlates()
    {
        Camera cam = crewStage != null ? crewStage.StageCamera : null;
        if (root?.panel == null || cam == null)
            return;

        for (int slot = 0; slot < plateButtons.Count; slot++)
        {
            Button plate = plateButtons[slot];
            if (!crewStage.TryGetFootPosition(slot, out Vector3 foot))
            {
                plate.style.visibility = Visibility.Hidden;
                continue;
            }
            Vector2 point = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, foot, cam);
            plate.style.left = point.x;
            plate.style.top = point.y + 10f;
            plate.style.visibility = Visibility.Visible;
        }
    }

    private void RefreshMode()
    {
        GameMode mode = PlayerProfile.GameMode;
        bool fog = PlayerProfile.FogOfWar;
        if (modeName != null)
            modeName.text = new MatchOptions { gameMode = mode }.GameModeDisplayName;
        if (modeDetail != null)
            modeDetail.text = fog ? "Fog of war on" : "Fog of war off";
        if (modeIcon != null)
        {
            modeIcon.EnableInClassList("toy-icon--elimination", mode == GameMode.Elimination);
            modeIcon.EnableInClassList("toy-icon--hill", mode == GameMode.KingOfTheHill);
            modeIcon.EnableInClassList("toy-icon--escort", mode == GameMode.EscortThePresident);
        }
        modeEliminationButton?.EnableInClassList("button--selected", mode == GameMode.Elimination);
        modeKingButton?.EnableInClassList("button--selected", mode == GameMode.KingOfTheHill);
        modeEscortButton?.EnableInClassList("button--selected", mode == GameMode.EscortThePresident);
        fogToggle?.SetValueWithoutNotify(fog);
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
        element.style.backgroundImage =
            data != null && data.unitSprite != null
                ? new StyleBackground(data.unitSprite)
                : new StyleBackground(StyleKeyword.None);
    }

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

    /// <summary>
    /// The tutorial still needs the join scene's NetworkManager, so it routes through there and
    /// creates its own loopback host on arrival instead of showing the lobby.
    /// </summary>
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

        crewSlots.Clear();
        slotButtons.Clear();
        for (int slot = 0; slot < crew.Length; slot++)
        {
            int slotIndex = slot;
            Button button = new(() => SelectSlot(slotIndex)) { name = $"crew-slot-{slot}" };
            button.AddToClassList("button");
            button.AddToClassList("home-slot");
            button.EnableInClassList("home-slot--last", slot == crew.Length - 1);
            Label index = new($"Slot {slot + 1}") { pickingMode = PickingMode.Ignore };
            index.AddToClassList("toy-button__label");
            index.AddToClassList("home-slot__index");
            VisualElement portrait = new() { name = "portrait", pickingMode = PickingMode.Ignore };
            portrait.AddToClassList("home-slot__portrait");
            Label name = new() { name = "name", pickingMode = PickingMode.Ignore };
            name.AddToClassList("toy-button__label");
            name.AddToClassList("home-slot__name");
            button.Add(index);
            button.Add(portrait);
            button.Add(name);
            button.clicked += PlayClick;
            crewSlots.Add(button);
            slotButtons.Add(button);
        }

        crewRoster.Clear();
        IReadOnlyList<UnitData> catalog = Catalog;
        for (int unitIndex = 0; catalog != null && unitIndex < catalog.Count; unitIndex++)
        {
            UnitData data = catalog[unitIndex];
            if (data == null || !data.IsRosterEligible)
                continue;

            int captured = unitIndex;
            bool unlocked = PlayerProfile.IsUnlocked(unitIndex);
            Button button = new(() => AssignUnit(captured)) { name = $"crew-unit-{unitIndex}" };
            button.AddToClassList("button");
            button.AddToClassList("home-unit");
            button.EnableInClassList("home-unit--locked", !unlocked);
            button.SetEnabled(unlocked);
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
            if (unlocked)
                button.clicked += PlayClick;
            crewRoster.Add(button);
        }
        RefreshCrewEditor();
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
        }
    }

    private void OpenCrew()
    {
        OpenCrewAt(0);
    }

    private void OpenCrewAt(int slot)
    {
        crew = PlayerProfile.GetCrew(Catalog);
        activeSlot = Mathf.Clamp(slot, 0, crew.Length - 1);
        BuildCrewEditor();
        ConsoleUiNavigation.ConfigureButtons(crewModal);
        ShowModal(crewModal, slotButtons.Count > activeSlot ? slotButtons[activeSlot] : crewCloseButton, crewButton);
    }

    private void SelectSlot(int slot)
    {
        activeSlot = slot;
        RefreshCrewEditor();
    }

    private void AssignUnit(int unitIndex)
    {
        if (crew == null || !PlayerProfile.IsSelectable(Catalog, unitIndex))
            return;

        int existing = System.Array.IndexOf(crew, unitIndex);
        if (existing >= 0)
            crew[existing] = crew[activeSlot];
        crew[activeSlot] = unitIndex;
        activeSlot = (activeSlot + 1) % crew.Length;
        PlayerProfile.SetCrew(crew);
        RefreshCrewEditor();
    }

    // === TROPHY ROAD ===

    private void OpenRoad()
    {
        BuildRoad();
        ShowModal(roadModal, roadCloseButton, trophyButton);
        root.schedule.Execute(ScrollRoadToPlayer).ExecuteLater(30);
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
        return node;
    }

    private VisualElement BuildMilestoneNode(TrophyMilestone milestone, bool reached, bool isNext)
    {
        VisualElement node = NewNode(reached, isNext);
        VisualElement card = node.Q<VisualElement>("card");
        VisualElement portrait = new() { pickingMode = PickingMode.Ignore };
        portrait.AddToClassList("home-road-node__portrait");
        SetPortrait(portrait, UnitAt(milestone.UnitIndex));
        card.Add(portrait);
        card.Add(NodeName(UnitName(milestone.UnitIndex)));
        node.Add(Threshold(milestone.Trophies));
        return node;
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
        UnitData data = UnitAt(unlock.UnitIndex);
        SetPortrait(unlockPortrait, data);
        if (unlockName != null)
            unlockName.text = data != null ? data.unitName : "New unit";
        if (unlockClass != null)
            unlockClass.text = data != null ? data.unitClass.ToString() : string.Empty;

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
        if (evt.keyCode != KeyCode.Escape)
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

        CloseModal(true);
        evt.StopImmediatePropagation();
    }

    private void OnGeometryChanged(GeometryChangedEvent evt)
    {
        float width = evt.newRect.width;
        float height = evt.newRect.height;
        root.EnableInClassList("compact", width < 1500f);
        root.EnableInClassList("narrow", width < 1000f);
        root.EnableInClassList("phone", width < 680f);
        root.EnableInClassList("short", height < 800f);
    }

    private void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
        Application.Quit();
    }
}
