#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

// Docks inside the HUD's visual tree so GameHUDController.IsPointerOverUI covers it and the game's stylesheets apply.
public sealed class SandboxPanel
{
    private const string LayoutPath = "Assets/UI/Game/SandboxPanel.uxml";
    private const string StylePath = "Assets/UI/Game/SandboxPanel.uss";

    private static bool layoutReported;

    private readonly VisualElement layer;
    private readonly VisualElement body;
    private readonly Button collapseButton;
    private readonly Button moveButton;
    private readonly Button wallsButton;
    private readonly Button clearWallsButton;
    private readonly Label ownCount;
    private readonly Label enemyCount;
    private readonly Toggle fog;
    private readonly Toggle ownImmortal;
    private readonly Toggle enemyImmortal;
    private readonly Label hint;
    private readonly Label quickCount;
    private readonly Button teamBlue;
    private readonly Button teamRed;
    private readonly VisualElement quickGrid;
    private readonly VisualElement picker;
    private readonly VisualElement pickerPanel;
    private readonly VisualElement pickerGrid;
    private readonly Label pickerTitle;

    private Button ownAddSlot;
    private Button enemyAddSlot;
    private Action<int> pickedAction;
    private bool collapsed;
    private int quickAddTeamIndex = GameLoop.HostTeamIndex;
    private string appliedSignature;

    private SandboxPanel(VisualElement layer)
    {
        this.layer = layer;
        body = layer.Q<VisualElement>("sandbox-body");
        collapseButton = layer.Q<Button>("sandbox-collapse");
        moveButton = layer.Q<Button>("sandbox-move");
        wallsButton = layer.Q<Button>("sandbox-walls");
        clearWallsButton = layer.Q<Button>("sandbox-clear-walls");
        ownCount = layer.Q<Label>("sandbox-own-count");
        enemyCount = layer.Q<Label>("sandbox-enemy-count");
        fog = layer.Q<Toggle>("sandbox-fog");
        ownImmortal = layer.Q<Toggle>("sandbox-own-immortal");
        enemyImmortal = layer.Q<Toggle>("sandbox-enemy-immortal");
        hint = layer.Q<Label>("sandbox-hint");
        quickCount = layer.Q<Label>("sandbox-quick-count");
        teamBlue = layer.Q<Button>("sandbox-team-blue");
        teamRed = layer.Q<Button>("sandbox-team-red");
        quickGrid = layer.Q<VisualElement>("sandbox-quick-grid");
        picker = layer.Q<VisualElement>("sandbox-picker");
        pickerPanel = layer.Q<VisualElement>("sandbox-picker-panel");
        pickerGrid = layer.Q<VisualElement>("sandbox-picker-grid");
        pickerTitle = layer.Q<Label>("sandbox-picker-title");

        collapseButton.clicked += ToggleCollapsed;
        moveButton.clicked += () => ToggleBoardEdit(false);
        wallsButton.clicked += () => ToggleBoardEdit(true);
        clearWallsButton.clicked += ClearWalls;
        layer.Q<Button>("sandbox-set-map").clicked += OpenMapPicker;
        layer.Q<Button>("sandbox-reset").clicked += () => Rebuild();
        layer.Q<Button>("sandbox-clear").clicked += ClearCrews;
        layer.Q<Button>("sandbox-recharge").clicked += () =>
            GameLoop.Instance?.SandboxClearAbilityCooldowns();
        layer.Q<Button>("sandbox-copy").clicked += CopyRound;
        layer.Q<Button>("sandbox-load").clicked += LoadRound;
        layer.Q<Button>("sandbox-picker-close").clicked += ClosePicker;
        teamBlue.clicked += () => SetQuickAddTeam(GameLoop.HostTeamIndex);
        teamRed.clicked += () => SetQuickAddTeam(GameLoop.OpponentTeamIndex);
        fog.RegisterValueChangedCallback(evt => SetFog(evt.newValue));
        ownImmortal.RegisterValueChangedCallback(evt => SetImmortal(OwnTeamIndex, evt.newValue));
        enemyImmortal.RegisterValueChangedCallback(evt =>
            SetImmortal(EnemyTeamIndex, evt.newValue)
        );
        picker.RegisterCallback<KeyDownEvent>(OnPickerKeyDown);
    }

    public static SandboxPanel TryCreate()
    {
        if (GameHUDController.Instance?.Root == null || GameLoop.Instance == null)
            return null;

        VisualTreeAsset layout = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
            LayoutPath
        );
        if (layout == null)
        {
            // Creation is retried every frame until the HUD exists, so a missing asset is said once
            // rather than once per frame for the rest of the session.
            if (!layoutReported)
                Debug.LogError($"[Sandbox] No panel layout at {LayoutPath}.");
            layoutReported = true;
            return null;
        }

        // Instantiate wraps the tree in a container of its own, which would otherwise size itself to
        // its content and collapse the full-bleed layer inside it.
        VisualElement layer = layout.Instantiate();
        layer.style.position = Position.Absolute;
        layer.style.left = 0;
        layer.style.right = 0;
        layer.style.top = 0;
        layer.style.bottom = 0;
        layer.pickingMode = PickingMode.Ignore;
        StyleSheet style = UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
        if (style != null)
            layer.styleSheets.Add(style);

        SandboxPanel panel = new(layer);
        panel.Attach();
        return panel;
    }

    public void Dispose()
    {
        ownAddSlot?.RemoveFromHierarchy();
        enemyAddSlot?.RemoveFromHierarchy();
        ownAddSlot = null;
        enemyAddSlot = null;
        layer.RemoveFromHierarchy();
    }

    // The HUD rebuilds its tree whenever the Game scene is re-enabled, so attachment is checked rather than assumed.
    public void Tick()
    {
        if (GameHUDController.Instance?.Root == null)
            return;

        if (layer.parent == null || ownAddSlot?.parent == null || enemyAddSlot?.parent == null)
            Attach();

        string signature = BuildSignature();
        if (signature == appliedSignature)
            return;

        appliedSignature = signature;
        Refresh();
    }

    private void Attach()
    {
        GameHUDController hud = GameHUDController.Instance;
        if (layer.parent != hud.Root)
        {
            layer.RemoveFromHierarchy();
            hud.Root.Add(layer);
        }

        hud.EnableSandboxEnemyCardPresses();
        ownAddSlot = AttachAddSlot(ownAddSlot, hud.CardsStrip, OwnTeamIndex);
        enemyAddSlot = AttachAddSlot(enemyAddSlot, hud.EnemyCardsStrip, EnemyTeamIndex);
        EnsureQuickAddGrid();
        appliedSignature = null;
    }

    private Button AttachAddSlot(Button existing, VisualElement strip, int teamIndex)
    {
        if (strip == null)
            return existing;

        Button slot = existing;
        if (slot == null)
        {
            slot = new Button(() => OpenPicker($"{CrewName(teamIndex)} · new unit", catalogIndex =>
            {
                SandboxSession.TryAddUnit(teamIndex, catalogIndex);
                Rebuild();
            }))
            {
                text = "+ Add",
                tooltip = "Field another unit on this side",
                name = $"sandbox-add-slot-{teamIndex}",
            };
            slot.AddToClassList("sandbox-add-slot");
        }
        if (slot.parent != strip)
        {
            slot.RemoveFromHierarchy();
            strip.Add(slot);
        }
        return slot;
    }

    private void Refresh()
    {
        GameHUDController hud = GameHUDController.Instance;
        SandboxCrew own = SandboxSession.Crew(OwnTeamIndex);
        SandboxCrew enemy = SandboxSession.Crew(EnemyTeamIndex);

        ownCount.text = $"{own.Count} / {SandboxSession.MaxUnitsPerTeam}";
        enemyCount.text = $"{enemy.Count} / {SandboxSession.MaxUnitsPerTeam}";
        fog.SetValueWithoutNotify(SandboxSession.FogOfWar);
        ownImmortal.SetValueWithoutNotify(own.immortal);
        enemyImmortal.SetValueWithoutNotify(enemy.immortal);

        bool editingWalls = SandboxSession.BoardEditActive && SandboxSession.WallEditActive;
        bool movingUnits = SandboxSession.BoardEditActive && !SandboxSession.WallEditActive;
        bool fogging = SandboxSession.FogOfWar;
        moveButton.EnableInClassList("sandbox-button--armed", movingUnits);
        moveButton.text = movingUnits ? "Moving units" : "Move units";
        wallsButton.EnableInClassList("sandbox-button--armed", editingWalls);
        wallsButton.text = editingWalls ? "Editing walls" : "Edit walls";
        clearWallsButton.SetEnabled(SandboxSession.Walls.Any());
        hint.text = movingUnits
            ? "Drag any unit to an empty square, between rounds. Turn this off to give orders again."
            : editingWalls
                ? "Tap an empty square to raise cover there, or tap cover to clear it, between "
                    + "rounds. Turn this off to give orders again."
            : fogging
                ? "Fog hides each crew from the other, so a unit you cannot see is a unit you "
                    + "cannot order. Turn fog off to plan the far side."
                : "Tap a unit on either side to give it a route or an ability, then lock in to run "
                    + "the round. Unplanned units hold. Swap or drop a unit on its own card.";

        ownAddSlot?.SetEnabled(own.Count < SandboxSession.MaxUnitsPerTeam);
        enemyAddSlot?.SetEnabled(enemy.Count < SandboxSession.MaxUnitsPerTeam);
        RefreshQuickAdd();

        hud.SetSandboxCrewControls(false, own.Count, slot => OpenSlotMenu(OwnTeamIndex, slot));
        hud.SetSandboxCrewControls(true, enemy.Count, slot => OpenSlotMenu(EnemyTeamIndex, slot));
    }

    private void SetQuickAddTeam(int teamIndex)
    {
        if (quickAddTeamIndex == teamIndex)
            return;
        quickAddTeamIndex = teamIndex;
        RefreshQuickAdd();
    }

    private void EnsureQuickAddGrid()
    {
        if (quickGrid == null || quickGrid.childCount > 0)
            return;

        List<UnitData> catalog = GameLoop.Instance?.allUnits?.units;
        if (catalog == null)
            return;

        for (int catalogIndex = 0; catalogIndex < catalog.Count; catalogIndex++)
        {
            UnitData unit = catalog[catalogIndex];
            if (unit == null || unit.unitModel == null)
                continue;
            int index = catalogIndex;
            quickGrid.Add(BuildPick(unit, () => QuickAddUnit(index)));
        }
    }

    private void RefreshQuickAdd()
    {
        EnsureQuickAddGrid();
        SandboxCrew crew = SandboxSession.Crew(quickAddTeamIndex);
        bool room = crew.Count < SandboxSession.MaxUnitsPerTeam;
        quickCount.text = $"{crew.Count} / {SandboxSession.MaxUnitsPerTeam}";
        teamBlue.EnableInClassList(
            "sandbox-team--selected",
            quickAddTeamIndex == GameLoop.HostTeamIndex
        );
        teamRed.EnableInClassList(
            "sandbox-team--selected",
            quickAddTeamIndex == GameLoop.OpponentTeamIndex
        );
        foreach (VisualElement child in quickGrid.Children())
            child.SetEnabled(room);
    }

    private void QuickAddUnit(int catalogIndex)
    {
        if (!SandboxSession.TryAddUnit(quickAddTeamIndex, catalogIndex))
        {
            GameHUDController.Instance?.SetTargetFeedback(
                SandboxSession.Crew(quickAddTeamIndex).Count >= SandboxSession.MaxUnitsPerTeam
                    ? "That crew is full."
                    : "No free square left for another unit.",
                true
            );
            return;
        }
        Rebuild();
    }

    private void OpenSlotMenu(int teamIndex, int slot)
    {
        SandboxCrew crew = SandboxSession.Crew(teamIndex);
        if (!crew.HasSlot(slot))
            return;

        OpenPicker(
            $"{CrewName(teamIndex)} · slot {slot + 1}",
            catalogIndex =>
            {
                SandboxSession.ReplaceUnit(teamIndex, slot, catalogIndex);
                Rebuild();
            },
            crew.Count > 1 ? () => RemoveUnit(teamIndex, slot) : null
        );
    }

    // Compared so the cards are not rebound every frame, which would re-close the picker under the pointer.
    private string BuildSignature()
    {
        SandboxCrew own = SandboxSession.Crew(OwnTeamIndex);
        SandboxCrew enemy = SandboxSession.Crew(EnemyTeamIndex);
        return $"{own.Count}:{own.immortal}:{enemy.Count}:{enemy.immortal}:"
            + $"{SandboxSession.FogOfWar}:{SandboxSession.BoardEditActive}:{SandboxSession.WallEditActive}:"
            + $"{SandboxSession.Walls.Any()}:{GameLoop.currentPhase}";
    }

    private void RemoveUnit(int teamIndex, int slot)
    {
        if (!SandboxSession.RemoveUnit(teamIndex, slot))
        {
            GameHUDController.Instance?.SetTargetFeedback(
                "A side needs at least one unit on it.",
                true
            );
            return;
        }
        Rebuild();
    }

    private void ClearCrews()
    {
        SandboxSession.ResetAllCrews();
        Rebuild();
    }

    private void ClearWalls()
    {
        SandboxSession.ClearWalls();
        Rebuild();
    }

    private void SetMap(MapDefinition map)
    {
        SandboxSession.SetMapWalls(map);
        Rebuild();
    }

    private void Rebuild()
    {
        SandboxLauncher.SaveSetup();
        GameLoop.Instance?.RequestSandboxRebuild();
        appliedSignature = null;
    }

    private void SetImmortal(int teamIndex, bool immortal)
    {
        SandboxSession.Crew(teamIndex).immortal = immortal;
        SandboxLauncher.SaveSetup();
        appliedSignature = null;
    }

    // Fog is match-wide, so it applies to the running round rather than waiting for a rebuild.
    private void SetFog(bool enabled)
    {
        SandboxSession.FogOfWar = enabled;
        SandboxLauncher.SaveSetup();
        GameLoop.Instance?.SetFogOfWarEnabled(enabled);
        appliedSignature = null;
    }

    private void CopyRound()
    {
        string summary = SandboxRoundSummary.Build();
        GUIUtility.systemCopyBuffer = summary;
        Debug.Log(summary);
        GameHUDController.Instance?.SetTargetFeedback("Round copied to the clipboard.", false);
    }

    private void LoadRound()
    {
        if (!SandboxRoundSummary.TryLoad(GUIUtility.systemCopyBuffer, out string error))
        {
            GameHUDController.Instance?.SetTargetFeedback(error);
            return;
        }

        GameLoop.Instance?.SetFogOfWarEnabled(SandboxSession.FogOfWar);
        Rebuild();
        GameHUDController.Instance?.SetTargetFeedback("Round loaded from the clipboard.", false);
    }

    private void ToggleBoardEdit(bool walls)
    {
        bool armed = SandboxSession.BoardEditActive && SandboxSession.WallEditActive == walls;
        SandboxSession.BoardEditActive = !armed;
        SandboxSession.WallEditActive = walls;
        appliedSignature = null;
    }

    private void ToggleCollapsed()
    {
        collapsed = !collapsed;
        body.EnableInClassList("hidden", collapsed);
        collapseButton.text = collapsed ? "+" : "–";
    }

    private void OpenPicker(string title, Action<int> onPicked, Action onRemove = null)
    {
        List<UnitData> catalog = GameLoop.Instance?.allUnits?.units;
        if (catalog == null)
            return;

        pickedAction = onPicked;
        pickerTitle.text = title;
        pickerGrid.Clear();
        if (onRemove != null)
            pickerGrid.Add(BuildRemoveTile(onRemove));
        for (int catalogIndex = 0; catalogIndex < catalog.Count; catalogIndex++)
        {
            UnitData unit = catalog[catalogIndex];
            if (unit == null || unit.unitModel == null)
                continue;
            int index = catalogIndex;
            pickerGrid.Add(BuildPick(unit, () =>
            {
                Action<int> picked = pickedAction;
                ClosePicker();
                picked?.Invoke(index);
            }));
        }

        picker.RemoveFromClassList("hidden");
        pickerPanel.Focus();
    }

    private void OpenMapPicker()
    {
        pickedAction = null;
        pickerTitle.text = "Choose a map";
        pickerGrid.Clear();
        foreach (MapDefinition map in MapCatalog.All)
            pickerGrid.Add(BuildMapPick(map));

        picker.RemoveFromClassList("hidden");
        pickerPanel.Focus();
    }

    private VisualElement BuildMapPick(MapDefinition map)
    {
        Button pick = new(() =>
        {
            ClosePicker();
            SetMap(map);
        })
        {
            tooltip = map.Caption,
        };
        pick.AddToClassList("sandbox-pick");
        pick.AddToClassList("sandbox-pick--map");
        pick.EnableInClassList("sandbox-pick--current", SandboxSession.WallsMatch(map));

        VisualElement layout = new();
        layout.AddToClassList("sandbox-pick__layout");
        for (int row = map.RowCount - 1; row >= 0; row--)
        {
            VisualElement cells = new();
            cells.AddToClassList("sandbox-pick__layout-row");
            for (int column = 0; column < map.ColumnCount; column++)
            {
                VisualElement cell = new();
                cell.AddToClassList("sandbox-pick__layout-cell");
                cell.EnableInClassList(
                    "sandbox-pick__layout-cell--wall",
                    map.Walls.Contains(new Vector2Int(column, row))
                );
                cells.Add(cell);
            }
            layout.Add(cells);
        }
        pick.Add(layout);

        Label name = new(map.DisplayName);
        name.AddToClassList("sandbox-pick__name");
        pick.Add(name);
        return pick;
    }

    private VisualElement BuildRemoveTile(Action onRemove)
    {
        Button remove = new(() =>
        {
            ClosePicker();
            onRemove();
        })
        {
            tooltip = "Take this unit off the board",
        };
        remove.AddToClassList("sandbox-pick");
        remove.AddToClassList("sandbox-pick--remove");

        Label glyph = new("×");
        glyph.AddToClassList("sandbox-pick__glyph");
        remove.Add(glyph);

        Label name = new("Remove");
        name.AddToClassList("sandbox-pick__name");
        remove.Add(name);
        return remove;
    }

    private VisualElement BuildPick(UnitData unit, Action onPicked)
    {
        Button pick = new(onPicked)
        {
            tooltip = string.IsNullOrWhiteSpace(unit.abilityName)
                ? "No ability"
                : unit.abilityName,
        };
        pick.AddToClassList("sandbox-pick");

        VisualElement portrait = new();
        portrait.AddToClassList("sandbox-pick__portrait");
        if (unit.unitSprite != null)
            portrait.style.backgroundImage = new StyleBackground(unit.unitSprite);
        pick.Add(portrait);

        Label name = new(unit.unitName);
        name.AddToClassList("sandbox-pick__name");
        pick.Add(name);
        return pick;
    }

    private void ClosePicker()
    {
        pickedAction = null;
        picker.AddToClassList("hidden");
    }

    private void OnPickerKeyDown(KeyDownEvent evt)
    {
        if (evt.keyCode != KeyCode.Escape)
            return;
        ClosePicker();
        evt.StopPropagation();
    }

    private static int OwnTeamIndex
    {
        get
        {
            int localTeamIndex =
                GameLoop.Instance != null ? GameLoop.Instance.LocalTeamIndex : -1;
            return localTeamIndex >= 0 ? localTeamIndex : GameLoop.HostTeamIndex;
        }
    }

    private static int EnemyTeamIndex => GameLoop.TeamCount - 1 - OwnTeamIndex;

    private static string CrewName(int teamIndex) =>
        teamIndex == OwnTeamIndex ? "Your crew" : "Enemy crew";
}
#endif
