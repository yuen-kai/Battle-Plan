using System.Collections.Generic;
using UnityEngine;

public partial class PlanMovement
{
    // Roster slot rather than teamCharacters index: the sandbox puts both crews in that list and units can die mid-match.
    private GameObject FindCardUnit(int cardIndex, bool enemyStrip)
    {
        int localTeamIndex = LocalTeamIndex;
        if (cardIndex < 0 || localTeamIndex < 0)
            return null;

        int teamIndex = enemyStrip
            ? GameLoop.TeamCount - 1 - localTeamIndex
            : localTeamIndex;

        foreach (GameObject unit in teamCharacters)
        {
            Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
            if (identity != null && identity.TeamIndex == teamIndex && identity.RosterSlot == cardIndex)
                return unit;
        }
        return null;
    }

    public void SwitchToUnit(int unitIndex)
    {
        SelectUnit(unitIndex);
    }

    public bool TryActivateUnitCard(int unitIndex) => TryActivateUnitCard(unitIndex, false);

    // Sandbox only.
    public bool TryActivateEnemyUnitCard(int cardIndex)
    {
        return DualControl && TryActivateUnitCard(cardIndex, true);
    }

    private bool TryActivateUnitCard(int cardIndex, bool enemyStrip)
    {
        if (Mouse.CameraGestureActive || !CanEditPlan || !useUnitCards || ReplayViewer.IsViewing)
            return false;

        GameObject unit = FindCardUnit(cardIndex, enemyStrip);
        if (!IsPlanningUnitAvailable(unit))
            return false;

        bool abilityMode =
            plans.TryGetValue(unit, out (bool, List<Vector3>) plan) && plan.Item1;
        if (abilityMode)
            return TrySetSelectionMode(unit, false);

        bool hadRoute = (plan.Item2?.Count ?? 0) > 1;

        // Select before the attempt: selecting afterwards would wipe the message explaining why the ability did not fire.
        if (selectedUnit != unit)
            SwitchToUnit(unit);

        if (!TrySetSelectionMode(unit, true))
            return false;

        if (hadRoute)
        {
            string abilityName =
                unit.GetComponent<Movement>()?.unitData?.abilityName ?? "This ability";
            GameHUDController.Instance?.SetTargetFeedback(
                $"{abilityName} replaces this unit's route.",
                false
            );
        }
        return true;
    }

    public void SelectUnit(int unitIndex)
    {
        if (Mouse.CameraGestureActive || !CanEditPlan || !useUnitCards)
            return;

        GameObject unit = FindCardUnit(unitIndex, false);
        if (IsPlanningUnitAvailable(unit))
            SwitchToUnit(unit);
    }

    public void SetSelectionMode(int unitIndex, bool abilityMode)
    {
        if (Mouse.CameraGestureActive || !CanEditPlan || !useUnitCards)
            return;

        TrySetSelectionMode(FindCardUnit(unitIndex, false), abilityMode);
    }

    public void NotifyUnitPlacementChanged(GameObject unit)
    {
        if (unit == null || !plans.ContainsKey(unit))
            return;

        plans[unit] = (false, new List<Vector3> { GridSystem.GetNearestGridCell(unit) });
        ClearAbilityIndicator(unit);
        if (unit == selectedUnit)
        {
            currentPlan = plans[unit].Item2;
            ResetVisualPlan();
            ApplySelectedUnitModeVisuals();
        }
        RefreshAllRibbons();
        RefreshAbilityIndicators();
    }

    private bool TrySetSelectionMode(GameObject unit, bool abilityMode)
    {
        if (abilityMode && TutorialSession.IsActive && TutorialSession.Current != TutorialSession.Lesson.UsingAbilities)
            return false;

        if (!CanEditPlan || !IsPlanningUnitAvailable(unit))
            return false;

        if (abilityMode)
        {
            Unit identity = unit.GetComponent<Unit>();
            if (unit.GetComponent<Ability>() == null || identity == null)
            {
                GameHUDController.Instance?.SetTargetFeedback(
                    "This unit can move only.",
                    true
                );
                return false;
            }
            if (!identity.CanUseAbility)
            {
                int rounds = identity.AbilityCooldownRoundsRemaining;
                string roundText = rounds == 1 ? "round" : "rounds";
                GameHUDController.Instance?.SetTargetFeedback(
                    $"{unit.GetComponent<Movement>()?.unitData?.abilityName ?? "Ability"} recharges in {rounds} {roundText}.",
                    true
                );
                return false;
            }
        }

        if (selectedUnit != unit)
            SwitchToUnit(unit);

        if (!plans.ContainsKey(unit))
        {
            plans[unit] = (false, new List<Vector3> { GridSystem.GetNearestGridCell(unit) });
        }

        if (plans[unit].Item1 != abilityMode)
        {
            PathSelection.Instance?.CancelCurrentDrag();
            plans[unit] = (abilityMode, new List<Vector3> { GridSystem.GetNearestGridCell(unit) });
            ClearAbilityIndicator(unit);
            ResetVisualPlan();
        }

        GameHUDController.Instance?.ClearTargetFeedback();
        ApplySelectedUnitModeVisuals();
        RefreshUnitCards();
        return true;
    }

    public void SwitchToUnit(GameObject newSelectedUnit, int range = -1)
    {
        if (!CanEditPlan)
            return;
        if (newSelectedUnit != null && !IsPlanningUnitAvailable(newSelectedUnit))
            return;

        GameObject previousUnit = selectedUnit;
        selectedUnit = newSelectedUnit;
        GameHUDController.Instance?.ClearTargetFeedback();
        if (selectedUnit == null)
        {
            Destroy(moveOverlay);
            RefreshAllRibbons();
            RefreshAbilityIndicators();
            RefreshUnitCards();
            return;
        }
        if (previousUnit != selectedUnit)
            PathSelection.Instance?.CancelCurrentDrag();

        if (!plans.ContainsKey(selectedUnit))
        {
            plans[selectedUnit] = (
                false,
                new List<Vector3> { GridSystem.GetNearestGridCell(selectedUnit) }
            );
            ResetVisualPlan();
        }

        ApplySelectedUnitModeVisuals(range);
        RefreshUnitCards();
    }

    private void ApplySelectedUnitModeVisuals(int range = -1)
    {
        if (selectedUnit == null || !plans.ContainsKey(selectedUnit))
            return;

        UnitData unitData = selectedUnit.GetComponent<Movement>().unitData;
        bool abilityMode = plans[selectedUnit].Item1;
        int movementRange =
            range != -1
                ? range
                : (planningRangeOverride != -1 ? planningRangeOverride : unitData.moveDist);
        if (abilityMode && unitData.selectAbilityDirection)
            DisplayAbilityDirections();
        else if (abilityMode && !unitData.selectAbilitySquare)
        {
            // Self-cast abilities have no target square to highlight.
            Destroy(moveOverlay);
            moveOverlay = null;
        }
        else
            // The same overlay prefab draws both modes, so the tint is picked here.
            DisplayMoveRange(
                abilityMode ? unitData.abilitySquareRange : movementRange,
                abilityMode ? TeamPalette.AbilityRange : TeamPalette.MoveRange,
                !abilityMode || unitData.CanTargetOwnCell
            );

        currentPlan = plans[selectedUnit].Item2;
        RefreshAllRibbons();
        RefreshAbilityIndicators();
    }

    private void RefreshUnitCards()
    {
        if (!useUnitCards || GameLoop.Instance == null)
            return;

        foreach (GameObject unit in teamCharacters)
        {
            Unit identity = unit != null ? unit.GetComponent<Unit>() : null;
            if (identity == null || identity.RosterSlot < 0)
                continue;

            bool selected = unit == selectedUnit;
            bool abilityMode =
                plans.TryGetValue(unit, out (bool, List<Vector3>) plan) && plan.Item1;
            if (identity.TeamIndex == LocalTeamIndex)
                GameHUDController.Instance?.SetCardPlanningState(identity.RosterSlot, selected, abilityMode);
            else if (DualControl)
                GameHUDController.Instance?.SetEnemyCardPlanningState(identity.RosterSlot, selected, abilityMode);
        }
    }
}
