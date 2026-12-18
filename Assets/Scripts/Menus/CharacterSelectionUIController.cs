using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

[RequireComponent(typeof(UIDocument))]
public class CharacterSelectionUIController : NetworkBehaviour
{
    private const int UnitsPerPlayer = RosterRules.UnitsPerPlayer;
    private const float RosterWheelStep = 60f;

    [SerializeField]
    private UnitDatabase allUnits;

    [SerializeField]
    private VisualTreeAsset unitOptionTemplate;

    [SerializeField]
    private VisualTreeAsset selectedSlotTemplate;

    private readonly NetworkVariable<MatchOptions> replicatedOptions = new(MatchOptions.Default);
    private readonly NetworkVariable<int> confirmedHumanCount = new(0);
    private readonly Dictionary<ulong, int[]> teamSelections = new();
    private readonly int[] selectedUnits = CreateEmptyRoster();
    private readonly List<UnitOptionView> optionViews = new();
    private readonly List<SelectedSlotView> slotViews = new();
    private readonly List<ClassFilterView> filterViews = new();

    private UIDocument document;
    private VisualElement root;
    private ScrollView rosterOptions;
    private VisualElement classFilters;
    private VisualElement selectedRoster;
    private Button confirmButton;
    private Label selectionStatus;
    private Label modeSummary;
    private Label opponentSummary;
    private Label fogSummary;
    private VisualElement mapPreview;
    private Label mapCaption;
    private Texture2D previewTexture;
    private MapDefinition shownMap;
    private GameMode shownGameMode;
    private bool escortMode;
    private bool localSelectionSubmitted;
    private bool sceneLoadRequested;
    private bool uiCallbacksRegistered;
    private bool networkCallbacksRegistered;
    private bool disconnectRecoveryStarted;
    private VisualElement deployCurtain;
    private Coroutine deployCurtainCoroutine;
    private VisualElement modelStage;
    private bool stageFramed;

    /// <summary>
    /// How long the curtain takes to cover this screen, and how long the server holds off the load
    /// after asking for it. The hold is the longer of the two so a client a little way down the
    /// wire still finishes fading before the scene is pulled out from under it.
    /// </summary>
    private const float DeployCurtainSeconds = 0.18f;
    private const float DeployCurtainHoldSeconds = 0.34f;
    private string localStatusOverride;
    private UnitClass? activeClassFilter;

    private static int[] CreateEmptyRoster()
    {
        int[] roster = new int[UnitsPerPlayer];
        Array.Fill(roster, -1);
        return roster;
    }

    private void OnEnable()
    {
        document = GetComponent<UIDocument>();
        root = document != null ? document.rootVisualElement : null;
        if (root == null)
        {
            Debug.LogError("[CharacterSelectionUIController] UIDocument has no visual tree.");
            return;
        }

        CacheElements();
        RegisterUiCallbacks();
        BuildRosterOptions();
        BuildClassFilters();
        ApplyClassFilter(null);
        BuildSelectedSlots();
        ConsoleUiNavigation.ConfigureButtons(root);
        MobileDisplay.ConfigureScreen(document);
        UpdateSummary(IsSpawned ? replicatedOptions.Value : MatchOptions.Current);
        UpdateSelectionState();
        root.schedule.Execute(FocusFirstEnabledRosterOption);
    }

    private void OnDisable()
    {
        UnregisterUiCallbacks();
        MobileDisplay.ForgetScreen(document);
        DisposeGeneratedViews();
        ReleasePreviewTexture();
        shownMap = null;
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        RegisterNetworkCallbacks();
        localSelectionSubmitted = false;
        localStatusOverride = null;
        sceneLoadRequested = false;
        disconnectRecoveryStarted = false;

        if (IsServer)
        {
            teamSelections.Clear();
            confirmedHumanCount.Value = 0;
            replicatedOptions.Value = MatchOptions.Current.Sanitized();
        }
        NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;

        MatchOptions.SetCurrent(replicatedOptions.Value);
        UpdateSummary(replicatedOptions.Value);
        UpdateSelectionState();
        if (
            IsServer
            && !replicatedOptions.Value.Sanitized().IsBotMatch
            && NetworkManager.ConnectedClients.Count < 2
        )
        {
            BeginDisconnectRecovery("The other player disconnected.");
            return;
        }
        SubmitSavedCrew();
    }

    private void SubmitSavedCrew()
    {
        int[] crew = PlayerProfile.GetCrew(allUnits?.units);
        Array.Copy(crew, selectedUnits, selectedUnits.Length);
        UpdateSelectionState();
        root?.schedule.Execute(ConfirmSelection);
    }

    public override void OnNetworkDespawn()
    {
        if (NetworkManager != null)
            NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        UnregisterNetworkCallbacks();
        teamSelections.Clear();
        sceneLoadRequested = false;
        base.OnNetworkDespawn();
    }

    private void CacheElements()
    {
        rosterOptions = RequireElement<ScrollView>("roster-options");
        classFilters = RequireElement<VisualElement>("class-filters");
        selectedRoster = RequireElement<VisualElement>("selected-roster");
        confirmButton = RequireElement<Button>("confirm-selection-button");
        selectionStatus = RequireElement<Label>("selection-status");
        modeSummary = RequireElement<Label>("mode-summary");
        opponentSummary = RequireElement<Label>("opponent-summary");
        fogSummary = RequireElement<Label>("fog-summary");
        mapPreview = RequireElement<VisualElement>("map-preview");
        mapCaption = RequireElement<Label>("map-caption");
        deployCurtain = RequireElement<VisualElement>("deploy-curtain");
        modelStage = root.Q<VisualElement>(className: "roster-model-stage");
        // A screen that came back — a rejected crew, a dropped seat — must not still be behind the
        // curtain the last attempt raised.
        if (deployCurtain != null)
            deployCurtain.style.opacity = 0f;
    }

    private T RequireElement<T>(string elementName)
        where T : VisualElement
    {
        T element = root.Q<T>(elementName);
        if (element == null)
        {
            Debug.LogError(
                $"[CharacterSelectionUIController] Missing required {typeof(T).Name} '{elementName}'."
            );
        }
        return element;
    }

    private void RegisterUiCallbacks()
    {
        if (uiCallbacksRegistered)
            return;

        if (confirmButton != null)
            confirmButton.clicked += ConfirmSelection;
        if (rosterOptions != null)
        {
            rosterOptions.RegisterCallback<WheelEvent>(
                OnRosterOptionsWheel,
                TrickleDown.TrickleDown
            );
        }
        root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        modelStage?.RegisterCallback<GeometryChangedEvent>(OnStageGeometryChanged);
        uiCallbacksRegistered = true;
    }

    private void UnregisterUiCallbacks()
    {
        if (!uiCallbacksRegistered)
            return;

        if (confirmButton != null)
            confirmButton.clicked -= ConfirmSelection;
        if (rosterOptions != null)
        {
            rosterOptions.UnregisterCallback<WheelEvent>(
                OnRosterOptionsWheel,
                TrickleDown.TrickleDown
            );
        }
        root.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        modelStage?.UnregisterCallback<GeometryChangedEvent>(OnStageGeometryChanged);
        ReleaseStageFrame();
        uiCallbacksRegistered = false;
    }

    private void RegisterNetworkCallbacks()
    {
        if (networkCallbacksRegistered)
            return;
        replicatedOptions.OnValueChanged += OnOptionsChanged;
        confirmedHumanCount.OnValueChanged += OnConfirmedCountChanged;
        networkCallbacksRegistered = true;
    }

    private void UnregisterNetworkCallbacks()
    {
        if (!networkCallbacksRegistered)
            return;
        replicatedOptions.OnValueChanged -= OnOptionsChanged;
        confirmedHumanCount.OnValueChanged -= OnConfirmedCountChanged;
        networkCallbacksRegistered = false;
    }

    private void BuildRosterOptions()
    {
        foreach (UnitOptionView view in optionViews)
            view.Dispose();
        optionViews.Clear();
        rosterOptions?.Clear();

        if (rosterOptions == null)
            return;
        if (allUnits?.units == null || allUnits.units.Count == 0)
        {
            SetStatus("No units are available.", true);
            return;
        }
        RosterValidationResult catalogValidation = RosterRules.ValidateCatalog(allUnits.units);
        if (!catalogValidation.IsValid)
        {
            SetStatus(RosterRules.GetUserMessage(catalogValidation), true);
            return;
        }

        for (int i = 0; i < allUnits.units.Count; i++)
        {
            int unitIndex = i;
            if (!RosterRules.IsUnitEligible(allUnits.units, unitIndex))
                continue;
            UnitData data = allUnits.units[i];
            UnitOptionView view = CreateUnitOptionView(data, i);
            view.ClickAction = () => SelectUnit(unitIndex);
            view.Button.clicked += view.ClickAction;
            optionViews.Add(view);
            rosterOptions.Add(view.Root);
        }
    }

    private UnitOptionView CreateUnitOptionView(UnitData data, int index)
    {
        VisualElement viewRoot;
        Button button;
        if (unitOptionTemplate != null)
        {
            viewRoot = unitOptionTemplate.Instantiate();
            button = viewRoot.Q<Button>("unit-option-button");
        }
        else
        {
            button = BuildFallbackUnitOption();
            viewRoot = button;
        }

        if (button == null)
        {
            Debug.LogError(
                "[CharacterSelectionUIController] UnitOption template is missing 'unit-option-button'."
            );
            button = BuildFallbackUnitOption();
            viewRoot = button;
        }

        VisualElement portrait = button.Q<VisualElement>("unit-option-portrait");
        Label unitName = button.Q<Label>("unit-option-name");
        Label optionStatus = button.Q<Label>("unit-option-status");
        if (optionStatus == null)
        {
            optionStatus = new Label { name = "unit-option-status" };
            optionStatus.AddToClassList("unit-option__status");
            button.Add(optionStatus);
        }

        viewRoot.AddToClassList("unit-cell");
        button.name = $"unit-option-{index}";
        button.tooltip = data != null ? $"Add {data.unitName} to the crew" : "Add unit";
        if (unitName != null)
            unitName.text = data != null ? data.unitName : "Unknown unit";
        SetBackgroundImage(portrait, data != null ? data.unitSprite : null);

        return new UnitOptionView(viewRoot, button, data, optionStatus, index);
    }

    private static Button BuildFallbackUnitOption()
    {
        Button button = new() { name = "unit-option-button" };
        button.AddToClassList("unit-option");

        VisualElement portrait = new() { name = "unit-option-portrait" };
        portrait.AddToClassList("unit-option__portrait");
        portrait.pickingMode = PickingMode.Ignore;

        VisualElement copy = new();
        copy.AddToClassList("unit-option__copy");
        copy.pickingMode = PickingMode.Ignore;

        Label unitName = new("Unit") { name = "unit-option-name" };
        unitName.AddToClassList("unit-option__name");

        copy.Add(unitName);
        button.Add(portrait);
        button.Add(copy);
        return button;
    }

    private void OnRosterOptionsWheel(WheelEvent evt)
    {
        float span = rosterOptions.verticalScroller.highValue;
        if (span <= 0f || Mathf.Approximately(evt.delta.y, 0f))
            return;

        Vector2 offset = rosterOptions.scrollOffset;
        float scrolled = Mathf.Clamp(offset.y + evt.delta.y * RosterWheelStep, 0f, span);
        if (Mathf.Approximately(scrolled, offset.y))
            return;

        rosterOptions.scrollOffset = new Vector2(offset.x, scrolled);
        evt.StopPropagation();
    }

    private void BuildClassFilters()
    {
        foreach (ClassFilterView view in filterViews)
            view.Dispose();
        filterViews.Clear();
        classFilters?.Clear();

        if (classFilters == null || optionViews.Count == 0)
            return;

        AddClassFilter(null, "All");
        foreach (UnitClass unitClass in (UnitClass[])Enum.GetValues(typeof(UnitClass)))
        {
            if (optionViews.Exists(view => Matches(view, unitClass)))
                AddClassFilter(unitClass, unitClass.ToString());
        }
    }

    private void AddClassFilter(UnitClass? unitClass, string label)
    {
        Button button = new()
        {
            text = label,
            name = unitClass == null ? "class-filter-all" : $"class-filter-{unitClass.Value}",
            tooltip = unitClass == null ? "Show every unit" : $"Show only {label} units",
        };
        button.AddToClassList("button");
        button.AddToClassList("class-chip");

        ClassFilterView view = new(button, unitClass);
        view.ClickAction = () => ApplyClassFilter(unitClass);
        button.clicked += view.ClickAction;

        filterViews.Add(view);
        classFilters.Add(button);
    }

    private void ApplyClassFilter(UnitClass? unitClass)
    {
        activeClassFilter = unitClass;

        foreach (ClassFilterView view in filterViews)
            view.SetActive(view.UnitClass == activeClassFilter);

        foreach (UnitOptionView view in optionViews)
            view.SetVisible(activeClassFilter == null || Matches(view, activeClassFilter.Value));

        if (rosterOptions != null)
            rosterOptions.scrollOffset = new Vector2(rosterOptions.scrollOffset.x, 0f);
    }

    private static bool Matches(UnitOptionView view, UnitClass unitClass)
    {
        return view.Data != null && view.Data.unitClass == unitClass;
    }

    private void BuildSelectedSlots()
    {
        foreach (SelectedSlotView view in slotViews)
            view.Dispose();
        slotViews.Clear();
        selectedRoster?.Clear();

        if (selectedRoster == null)
            return;

        for (int i = 0; i < UnitsPerPlayer; i++)
        {
            int slotIndex = i;
            SelectedSlotView view = CreateSelectedSlotView(i);
            view.ClickAction = () => ClearSlot(slotIndex);
            view.Button.clicked += view.ClickAction;
            slotViews.Add(view);
            selectedRoster.Add(view.Root);
        }
    }

    private SelectedSlotView CreateSelectedSlotView(int index)
    {
        VisualElement viewRoot;
        Button button;
        if (selectedSlotTemplate != null)
        {
            viewRoot = selectedSlotTemplate.Instantiate();
            button = viewRoot.Q<Button>("selected-slot-button");
        }
        else
        {
            button = BuildFallbackSelectedSlot();
            viewRoot = button;
        }

        if (button == null)
        {
            Debug.LogError(
                "[CharacterSelectionUIController] SelectedSlot template is missing 'selected-slot-button'."
            );
            button = BuildFallbackSelectedSlot();
            viewRoot = button;
        }

        button.name = $"selected-slot-{index}";
        Label indexLabel = button.Q<Label>("selected-slot-index");
        if (indexLabel != null)
            indexLabel.text = (index + 1).ToString();

        return new SelectedSlotView(
            viewRoot,
            button,
            button.Q<VisualElement>("selected-slot-portrait"),
            button.Q<Label>("selected-slot-name"),
            button.Q<Label>("selected-slot-detail")
        );
    }

    private static Button BuildFallbackSelectedSlot()
    {
        Button button = new() { name = "selected-slot-button" };
        button.AddToClassList("selected-slot");

        Label index = new("1") { name = "selected-slot-index" };
        index.AddToClassList("selected-slot__index");
        VisualElement portrait = new() { name = "selected-slot-portrait" };
        portrait.AddToClassList("selected-slot__portrait");
        VisualElement copy = new();
        copy.AddToClassList("selected-slot__copy");
        Label unitName = new("Open slot") { name = "selected-slot-name" };
        unitName.AddToClassList("selected-slot__name");
        Label detail = new("Choose a unit") { name = "selected-slot-detail" };
        detail.AddToClassList("selected-slot__detail");

        copy.Add(unitName);
        copy.Add(detail);
        button.Add(index);
        button.Add(portrait);
        button.Add(copy);
        return button;
    }

    private void DisposeGeneratedViews()
    {
        foreach (UnitOptionView view in optionViews)
            view.Dispose();
        foreach (SelectedSlotView view in slotViews)
            view.Dispose();
        foreach (ClassFilterView view in filterViews)
            view.Dispose();
        optionViews.Clear();
        slotViews.Clear();
        filterViews.Clear();
    }

    private void SelectUnit(int unitIndex)
    {
        if (localSelectionSubmitted)
            return;

        if (allUnits?.units == null || unitIndex < 0 || unitIndex >= allUnits.units.Count)
        {
            localStatusOverride =
                "That unit is no longer available. Choose another unit.";
            UpdateSelectionState();
            return;
        }

        if (!RosterRules.IsUnitEligible(allUnits.units, unitIndex))
        {
            localStatusOverride =
                "That unit is unavailable for deployment. Choose another unit.";
            UpdateSelectionState();
            return;
        }

        int emptySlot = Array.IndexOf(selectedUnits, -1);
        if (emptySlot < 0)
        {
            localStatusOverride = "Crew full. Remove a unit before choosing another.";
            UpdateSelectionState();
            return;
        }

        localStatusOverride = null;
        selectedUnits[emptySlot] = unitIndex;
        UpdateSelectionState();
        if (Array.IndexOf(selectedUnits, -1) < 0)
            confirmButton?.Focus();
    }

    private void ClearSlot(int slotIndex)
    {
        if (
            localSelectionSubmitted
            || slotIndex < 0
            || slotIndex >= selectedUnits.Length
            || selectedUnits[slotIndex] < 0
        )
        {
            return;
        }

        localStatusOverride = null;
        selectedUnits[slotIndex] = -1;
        UpdateSelectionState();
        root?.schedule.Execute(FocusFirstEnabledRosterOption);
    }

    private void FocusFirstEnabledRosterOption()
    {
        optionViews.FirstOrDefault(view => view.CanReceiveFocus && view.Visible)?.Button?.Focus();
    }

    private void UpdateSelectionState()
    {
        bool selectionComplete = selectedUnits.All(index => index >= 0);
        RosterValidationResult validation = selectionComplete
            ? RosterRules.Validate(selectedUnits, allUnits?.units)
            : RosterValidationResult.Invalid(RosterValidationReason.IncorrectUnitCount);
        bool selectionValid = selectionComplete && validation.IsValid;
        bool canEdit = !localSelectionSubmitted && !sceneLoadRequested;

        foreach (UnitOptionView view in optionViews)
        {
            int pickedCount = selectedUnits.Count(index => index == view.UnitIndex);
            bool eligible = RosterRules.IsUnitEligible(allUnits?.units, view.UnitIndex);
            view.Configure(pickedCount, eligible, canEdit && !selectionComplete && eligible);
        }

        for (int i = 0; i < slotViews.Count && i < selectedUnits.Length; i++)
        {
            int unitIndex = selectedUnits[i];
            bool filled =
                allUnits?.units != null && unitIndex >= 0 && unitIndex < allUnits.units.Count;
            UnitData data = filled ? allUnits.units[unitIndex] : null;
            slotViews[i]
                .Configure(
                    data,
                    filled,
                    canEdit,
                    escortMode && i == EscortSeries.PresidentRosterSlot
                );
        }

        if (confirmButton != null)
        {
            confirmButton.SetEnabled(IsSpawned && IsClient && selectionValid && canEdit);
        }
        UpdateStatusText();
    }

    private void ConfirmSelection()
    {
        if (localSelectionSubmitted || !IsSpawned || !IsClient)
            return;

        RosterValidationResult validation = RosterRules.Validate(
            selectedUnits,
            allUnits?.units
        );
        if (!validation.IsValid)
        {
            localStatusOverride = RosterRules.GetUserMessage(validation);
            UpdateSelectionState();
            return;
        }

        localSelectionSubmitted = true;
        localStatusOverride = null;
        UpdateSelectionState();
        ConfirmSelectionServerRpc((int[])selectedUnits.Clone());
    }

    [ServerRpc(RequireOwnership = false)]
    private void ConfirmSelectionServerRpc(
        int[] submittedUnits,
        ServerRpcParams rpcParams = default
    )
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (NetworkManager == null || !NetworkManager.ConnectedClients.ContainsKey(sender))
        {
            return;
        }

        if (sceneLoadRequested)
        {
            RejectSelection(
                sender,
                $"That crew is not valid. Choose {UnitsPerPlayer} units again."
            );
            return;
        }

        RosterValidationResult validation = RosterRules.Validate(
            submittedUnits,
            allUnits?.units
        );
        if (!validation.IsValid)
        {
            RejectSelection(sender, RosterRules.GetUserMessage(validation));
            return;
        }

        MatchOptions options = replicatedOptions.Value.Sanitized();
        if (options.IsBotMatch && sender != NetworkManager.ServerClientId)
        {
            RejectSelection(sender, "Only the host selects a crew in an AI match.");
            return;
        }

        teamSelections[sender] = (int[])submittedUnits.Clone();
        confirmedHumanCount.Value = teamSelections.Count;

        int expectedHumans = options.IsBotMatch ? 1 : 2;
        if (teamSelections.Count >= expectedHumans)
            FinalizeTeams(options);
    }

    private void RejectSelection(ulong clientId, string reason)
    {
        if (NetworkManager == null || !NetworkManager.ConnectedClients.ContainsKey(clientId))
        {
            return;
        }
        SelectionRejectedClientRpc(reason, NetworkHelper.ToClient(clientId));
    }

    [ClientRpc]
    private void SelectionRejectedClientRpc(
        string reason,
        ClientRpcParams clientRpcParams = default
    )
    {
        localSelectionSubmitted = false;
        localStatusOverride = reason;
        UpdateSelectionState();
        confirmButton?.Focus();
    }

    private void FinalizeTeams(MatchOptions options)
    {
        if (sceneLoadRequested || NetworkManager == null)
            return;

        ulong hostId = NetworkManager.ServerClientId;
        if (!teamSelections.TryGetValue(hostId, out int[] hostRoster))
            return;
        if (!RevalidateStoredSelection(hostId, hostRoster))
            return;

        int[] opponentRoster;
        ulong opponentId;
        if (options.IsBotMatch)
        {
            int[] botRoster = RosterRules.BuildRandomRoster(allUnits?.units, new System.Random());
            RosterValidationResult botValidation = RosterRules.Validate(
                botRoster,
                allUnits?.units
            );
            if (!botValidation.IsValid)
            {
                DeploymentFailedClientRpc(
                    $"The AI crew could not be created. {RosterRules.GetUserMessage(botValidation)}"
                );
                return;
            }
            opponentId = GameLoop.BotParticipantId;
            opponentRoster = botRoster;
        }
        else
        {
            opponentId = teamSelections
                .Keys.Where(clientId => clientId != hostId)
                .OrderBy(clientId => clientId)
                .FirstOrDefault();
            if (opponentId == hostId || !teamSelections.TryGetValue(opponentId, out opponentRoster))
            {
                return;
            }
            if (!RevalidateStoredSelection(opponentId, opponentRoster))
                return;
        }

        sceneLoadRequested = true;
        GameLoop.ResetMatchState();
        // A finished escort series stays on the statics so the scene load between its legs can
        // carry the score across. This is the other kind of scene load — a new match — so the
        // series is closed here and the next one opens on leg 1 with a fresh coin.
        EscortSeries.End();
        GameLoop.ConfigureTeam(GameLoop.HostTeamIndex, hostId, hostRoster);
        GameLoop.ConfigureTeam(GameLoop.OpponentTeamIndex, opponentId, opponentRoster);

        // Both screens are taken down before the scene is, rather than the load cutting straight
        // from a bright crew screen to the match's near-black deploy card.
        ShowDeployCurtainClientRpc();
        StartCoroutine(LoadGameBehindCurtain());
    }

    /// <summary>
    /// Waits for the curtain to have covered every seat, then hands over. Aborts if the match fell
    /// apart while it was waiting — a seat dropping during the hold puts this screen into its own
    /// recovery, and loading the board on top of that would strand it there.
    /// </summary>
    private IEnumerator LoadGameBehindCurtain()
    {
        yield return new WaitForSecondsRealtime(DeployCurtainHoldSeconds);

        if (disconnectRecoveryStarted || NetworkManager == null || !IsServer || !IsSpawned)
            yield break;

        NetworkManager.SceneManager.LoadScene("Game", LoadSceneMode.Single);
    }

    [ClientRpc]
    private void ShowDeployCurtainClientRpc(ClientRpcParams clientRpcParams = default)
    {
        if (deployCurtain == null)
            return;

        if (deployCurtainCoroutine != null)
            StopCoroutine(deployCurtainCoroutine);
        deployCurtain.BringToFront();
        deployCurtainCoroutine = StartCoroutine(RaiseDeployCurtain());
    }

    /// <summary>
    /// Real seconds, and read rather than accumulated: the server is holding the load open against
    /// a wall clock, so this has to finish on the same one.
    /// </summary>
    private IEnumerator RaiseDeployCurtain()
    {
        float startedAt = Time.realtimeSinceStartup;
        for (
            float elapsed = 0f;
            elapsed < DeployCurtainSeconds;
            elapsed = Time.realtimeSinceStartup - startedAt
        )
        {
            float progress = Mathf.Clamp01(elapsed / DeployCurtainSeconds);
            deployCurtain.style.opacity = 1f - (1f - progress) * (1f - progress) * (1f - progress);
            yield return null;
        }

        deployCurtain.style.opacity = 1f;
        deployCurtainCoroutine = null;
    }

    private bool RevalidateStoredSelection(ulong clientId, int[] roster)
    {
        RosterValidationResult validation = RosterRules.Validate(roster, allUnits?.units);
        if (validation.IsValid)
            return true;

        teamSelections.Remove(clientId);
        confirmedHumanCount.Value = teamSelections.Count;
        RejectSelection(clientId, RosterRules.GetUserMessage(validation));
        return false;
    }

    [ClientRpc]
    private void DeploymentFailedClientRpc(string reason, ClientRpcParams clientRpcParams = default)
    {
        localSelectionSubmitted = false;
        localStatusOverride = reason;
        UpdateSelectionState();
    }

    private void OnClientDisconnected(ulong clientId)
    {
        if (NetworkManager == null || disconnectRecoveryStarted)
            return;

        if (!IsServer)
        {
            BeginDisconnectRecovery("The host disconnected.");
            return;
        }

        teamSelections.Remove(clientId);
        confirmedHumanCount.Value = teamSelections.Count;
        if (
            replicatedOptions.Value.Sanitized().IsBotMatch
            || clientId == NetworkManager.ServerClientId
        )
        {
            return;
        }

        BeginDisconnectRecovery("The other player disconnected.");
    }

    private void BeginDisconnectRecovery(string reason)
    {
        if (disconnectRecoveryStarted)
            return;

        disconnectRecoveryStarted = true;
        sceneLoadRequested = true;
        localStatusOverride = $"{reason} Returning to match setup...";
        UpdateSelectionState();
        StartCoroutine(ReturnToJoinGameAfterShutdown());
    }

    private IEnumerator ReturnToJoinGameAfterShutdown()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress)
            manager.Shutdown();

        while (manager != null && (manager.IsListening || manager.ShutdownInProgress))
        {
            yield return null;
        }

        MatchOptions.Reset();
        GameLoop.ResetMatchState();
        SceneManager.LoadScene("JoinGame");
    }

    private void OnOptionsChanged(MatchOptions previousValue, MatchOptions newValue)
    {
        MatchOptions.SetCurrent(newValue);
        UpdateSummary(newValue);
        UpdateStatusText();
    }

    private void OnConfirmedCountChanged(int previousValue, int newValue)
    {
        UpdateStatusText();
    }

    private void UpdateSummary(MatchOptions options)
    {
        options = options.Sanitized();
        escortMode = options.IsEscort;
        if (modeSummary != null)
            modeSummary.text = options.GameModeDisplayName;
        if (opponentSummary != null)
            opponentSummary.text = options.IsBotMatch ? "AI" : "Player";
        if (fogSummary != null)
            fogSummary.text = options.fogOfWar ? "Fog on" : "Fog off";
        UpdateMapPanel(options.Map, options.gameMode);
    }

    /// <summary>
    /// Draws the board the lobby actually chose, set up the way the chosen mode will set it up.
    /// The UXML carries a baked thumbnail so the screen is never blank while this runs, but
    /// leaving it in place would show Concourse's cover on every map.
    ///
    /// The mode is part of the cache key because it changes the picture: Escort deploys one crew
    /// forward of its back rank, and only King of the Hill paints the pad.
    /// </summary>
    private void UpdateMapPanel(MapDefinition map, GameMode gameMode)
    {
        if (mapCaption != null)
            mapCaption.text =
                $"{map.DisplayName} · {map.PlayableCells.width} × {map.PlayableCells.height}";

        if (mapPreview == null || (map == shownMap && gameMode == shownGameMode))
            return;

        Texture2D next = MapPreviewImage.CreateTexture(map, gameMode);
        mapPreview.style.backgroundImage = new StyleBackground(next);
        ReleasePreviewTexture();
        previewTexture = next;
        shownMap = map;
        shownGameMode = gameMode;
    }

    private void ReleasePreviewTexture()
    {
        if (previewTexture == null)
            return;
        Destroy(previewTexture);
        previewTexture = null;
    }

    private void UpdateStatusText()
    {
        if (selectionStatus == null)
            return;

        if (!string.IsNullOrEmpty(localStatusOverride))
        {
            SetStatus(localStatusOverride, true);
            return;
        }

        if (!IsSpawned)
        {
            SetStatus("Connecting to match...", false);
            return;
        }

        if (!localSelectionSubmitted)
        {
            int selectedCount = selectedUnits.Count(index => index >= 0);
            SetStatus($"{selectedCount} / {UnitsPerPlayer} selected", false);
            return;
        }

        int expected = MatchOptions.Current.IsBotMatch ? 1 : 2;
        int confirmed = confirmedHumanCount.Value;
        SetStatus(
            confirmed >= expected
                ? "Deploying..."
                : $"Waiting for players ({confirmed} / {expected})",
            false
        );
    }

    private void SetStatus(string message, bool isError)
    {
        if (selectionStatus == null)
            return;
        selectionStatus.text = message;
        selectionStatus.EnableInClassList("label--danger", isError);
    }

    private static void SetBackgroundImage(VisualElement element, Sprite sprite)
    {
        if (element == null)
            return;
        if (sprite != null)
            element.style.backgroundImage = new StyleBackground(sprite);
        else
            element.style.backgroundImage = StyleKeyword.None;
    }

    private void OnGeometryChanged(GeometryChangedEvent evt) =>
        MobileDisplay.ApplyMenuBreakpoints(root, evt.newRect.width, evt.newRect.height);

    private void OnStageGeometryChanged(GeometryChangedEvent evt) => FrameStage();

    /// <summary>
    /// The posed crews in this scene are placed for the desktop camera. On a phone the stage hole
    /// moves — a band over the console upright, a column beside it on its side — so the camera is
    /// given a lens that frames them inside whatever the hole covers.
    /// </summary>
    private void FrameStage()
    {
        if (modelStage == null || root?.panel == null)
            return;

        Rect panel = root.worldBound;
        Rect area = modelStage.worldBound;
        if (
            !root.ClassListContains(MobileDisplay.HandheldClass)
            || area.width <= 1f
            || area.height <= 1f
            || panel.width <= 0f
            || panel.height <= 0f
            || !TryGetStagedBounds(out Bounds subject)
        )
        {
            ReleaseStageFrame();
            return;
        }

        CharacterCarousel.FrameCamera(
            Camera.main,
            subject,
            new Rect(
                (area.xMin - panel.xMin) / panel.width,
                1f - (area.yMax - panel.yMin) / panel.height,
                area.width / panel.width,
                area.height / panel.height
            )
        );
        stageFramed = true;
    }

    private void ReleaseStageFrame()
    {
        if (!stageFramed)
            return;
        stageFramed = false;
        Camera cam = Camera.main;
        if (cam != null)
            cam.ResetProjectionMatrix();
    }

    private bool TryGetStagedBounds(out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (GameObject sceneRoot in gameObject.scene.GetRootGameObjects())
        {
            foreach (Renderer renderer in sceneRoot.GetComponentsInChildren<Renderer>(false))
            {
                if (!renderer.enabled)
                    continue;
                if (found)
                    bounds.Encapsulate(renderer.bounds);
                else
                    bounds = renderer.bounds;
                found = true;
            }
        }
        return found;
    }

    private sealed class UnitOptionView : IDisposable
    {
        public VisualElement Root { get; }
        public Button Button { get; }
        public UnitData Data { get; }
        public int UnitIndex { get; }
        public bool CanReceiveFocus { get; private set; }
        public bool Visible { get; private set; } = true;
        public Action ClickAction { get; set; }

        private readonly Label optionStatus;

        public UnitOptionView(
            VisualElement root,
            Button button,
            UnitData data,
            Label optionStatus,
            int unitIndex
        )
        {
            Root = root;
            Button = button;
            Data = data;
            this.optionStatus = optionStatus;
            UnitIndex = unitIndex;
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            Root.EnableInClassList("hidden", !visible);
        }

        public void Configure(int pickedCount, bool eligible, bool canChoose)
        {
            bool selected = pickedCount > 0;
            Root.EnableInClassList("unit-option--selected", selected);
            Root.EnableInClassList("unit-option--unavailable", !eligible);
            Button.EnableInClassList("unit-option--selected", selected);
            Button.EnableInClassList("unit-option--unavailable", !eligible);
            CanReceiveFocus = canChoose;
            Button.SetEnabled(canChoose);

            if (optionStatus != null)
            {
                // Stack count only: one copy is already announced by the tile inverting.
                optionStatus.text = !eligible ? "Unavailable" : $"\u00d7{pickedCount}";
                optionStatus.EnableInClassList("hidden", eligible && pickedCount < 2);
            }

            string unitName =
                Data != null && !string.IsNullOrWhiteSpace(Data.unitName) ? Data.unitName : "unit";
            Button.tooltip = !eligible
                ? $"{unitName} is unavailable for deployment"
                : (
                    canChoose
                        ? (selected ? $"Add another {unitName} to the crew" : $"Add {unitName} to the crew")
                        : "Crew selection is locked"
                );
        }

        public void Dispose()
        {
            if (Button != null && ClickAction != null)
                Button.clicked -= ClickAction;
            ClickAction = null;
        }
    }

    private sealed class SelectedSlotView : IDisposable
    {
        public VisualElement Root { get; }
        public Button Button { get; }
        public Action ClickAction { get; set; }

        private readonly VisualElement portrait;
        private readonly Label unitName;
        private readonly Label detail;

        public SelectedSlotView(
            VisualElement root,
            Button button,
            VisualElement portrait,
            Label unitName,
            Label detail
        )
        {
            Root = root;
            Button = button;
            this.portrait = portrait;
            this.unitName = unitName;
            this.detail = detail;
        }

        public void Configure(UnitData data, bool filled, bool canEdit, bool isPresidentSlot)
        {
            Button.EnableInClassList("selected-slot--filled", filled);
            Button.EnableInClassList("selected-slot--president", isPresidentSlot);
            Button.SetEnabled(filled && canEdit);
            Button.tooltip = isPresidentSlot
                ? "The president takes this slot in the legs your crew escorts"
                : (
                    filled && data != null
                        ? $"Remove {data.unitName} from the crew"
                        : "Open crew slot"
                );
            if (unitName != null)
                unitName.text = filled && data != null ? data.unitName : "Open slot";
            if (detail != null)
            {
                detail.text = isPresidentSlot ? "President stands in here"
                    : filled && data != null && !string.IsNullOrWhiteSpace(data.abilityName)
                        ? data.abilityName
                    : "Choose a unit";
            }
            SetBackgroundImage(portrait, filled && data != null ? data.unitSprite : null);
        }

        public void Dispose()
        {
            if (Button != null && ClickAction != null)
                Button.clicked -= ClickAction;
            ClickAction = null;
        }
    }

    private sealed class ClassFilterView : IDisposable
    {
        public Button Button { get; }
        public UnitClass? UnitClass { get; }
        public Action ClickAction { get; set; }

        public ClassFilterView(Button button, UnitClass? unitClass)
        {
            Button = button;
            UnitClass = unitClass;
        }

        public void SetActive(bool active)
        {
            Button.EnableInClassList("button--selected", active);
        }

        public void Dispose()
        {
            if (Button != null && ClickAction != null)
                Button.clicked -= ClickAction;
            ClickAction = null;
        }
    }
}
