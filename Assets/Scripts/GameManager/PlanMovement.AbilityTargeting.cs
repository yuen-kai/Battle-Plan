using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum AbilityTargetValidationReason : byte
{
    Valid,
    NoTargetCell,
    TargetNotRequired,
    AbilityUnavailable,
    OutOfBounds,
    DirectionNotAdjacent,
    OutOfRange,
    WallBlocked,
    AimedAtOwnCell,
}

public partial class PlanMovement
{
    // Ability plans are stored as (true, [startCell, targetSquare]).
    void AbilitySelection()
    {
        Movement movement = selectedUnit != null ? selectedUnit.GetComponent<Movement>() : null;
        UnitData unitData = movement != null ? movement.unitData : null;
        if (!Mouse.PrimaryPointerDown)
            return;
        if (GameHUDController.IsPointerOverUI(Mouse.PointerPosition))
            return;
        if (selectedUnit == null || unitData == null)
        {
            ShowInvalidTargetFeedback(AbilityTargetValidationReason.AbilityUnavailable);
            return;
        }

        // A press on a team-mate goes straight to the route drag, which selects that unit and keeps the gesture live.
        GameObject pointedUnit = DualControl
            ? Mouse.GetUnitUnderMouse()
            : Mouse.GetFriendlyUnitUnderMouse();
        if (
            pointedUnit != null
            && pointedUnit != selectedUnit
            && PathSelection.Instance?.TryStartPath() == true
        )
        {
            return;
        }

        if (pointedUnit != null && TrySelectPlanningUnit(pointedUnit))
        {
            if (plans.TryGetValue(selectedUnit, out (bool, List<Vector3>) picked) && !picked.Item1)
                PathSelection.Instance?.BeginRouteDrag();
            return;
        }

        Vector3? clicked = Mouse.GetGridCellUnderMouse();
        if (clicked == null)
        {
            ShowInvalidTargetFeedback(AbilityTargetValidationReason.NoTargetCell);
            return;
        }

        Vector3 square = clicked.Value;
        Vector3 start = GridSystem.GetNearestGridCell(selectedUnit);
        Vector2Int startCell = GridSystem.ConvertToGridCoords(start);
        Vector2Int selectedCell = GridSystem.ConvertToGridCoords(square);
        AbilityTargetValidationReason validation = ValidateAbilityTarget(
            unitData,
            startCell,
            selectedCell,
            GameLoop.gridBounds.Contains(new Vector2(square.x, square.z)),
            GameLoop.wallLayout.Contains(selectedCell)
        );

        if (validation == AbilityTargetValidationReason.TargetNotRequired)
        {
            GameHUDController.Instance?.SetTargetFeedback(
                GetAbilityTargetFeedback(validation),
                false
            );
            return;
        }

        if (validation != AbilityTargetValidationReason.Valid)
        {
            bool canStartMovement =
                validation == AbilityTargetValidationReason.DirectionNotAdjacent
                || validation == AbilityTargetValidationReason.OutOfRange;
            if (
                canStartMovement
                && selectedCell != startCell
                && PathSelection.Instance?.TryStartPath() == true
            )
            {
                GameHUDController.Instance?.ClearTargetFeedback();
                return;
            }
            // An unused empty press puts the ability down; TryStartPath may already have done so.
            if (selectedUnit == null || FindPlanningUnitAtCell(square) == null)
            {
                if (selectedUnit != null)
                    SwitchToUnit(null);
                return;
            }
            ShowInvalidTargetFeedback(validation);
            return;
        }

        plans[selectedUnit] = (true, new List<Vector3> { start, square });
        currentPlan = plans[selectedUnit].Item2;
        RefreshAbilityIndicators();
        // A caster-carrying ability frees its start square and takes its target, so routes must be redrawn.
        RefreshAllRibbons();
        GameHUDController.Instance?.SetTargetFeedback("Target locked.", false);
    }

    public static AbilityTargetValidationReason ValidateAbilityTarget(
        UnitData unitData,
        Vector2Int startCell,
        Vector2Int targetCell,
        bool isInBounds,
        bool isWall
    )
    {
        if (unitData == null)
            return AbilityTargetValidationReason.AbilityUnavailable;
        if (!unitData.selectAbilitySquare)
            return AbilityTargetValidationReason.TargetNotRequired;
        if (!isInBounds)
            return AbilityTargetValidationReason.OutOfBounds;

        if (unitData.selectAbilityDirection)
        {
            return unitData.abilityFixedDistance > 0
                && GridSystem.TryGetAdjacentDirection(startCell, targetCell, out _)
                ? AbilityTargetValidationReason.Valid
                : AbilityTargetValidationReason.DirectionNotAdjacent;
        }

        if (!unitData.CanTargetOwnCell && targetCell == startCell)
            return AbilityTargetValidationReason.AimedAtOwnCell;

        int manhattanCells =
            Mathf.Abs(targetCell.x - startCell.x) + Mathf.Abs(targetCell.y - startCell.y);
        if (manhattanCells > unitData.abilitySquareRange)
            return AbilityTargetValidationReason.OutOfRange;
        if (!unitData.responseDistLine && isWall)
            return AbilityTargetValidationReason.WallBlocked;
        return AbilityTargetValidationReason.Valid;
    }

    public static string GetAbilityTargetFeedback(AbilityTargetValidationReason reason)
    {
        return reason switch
        {
            AbilityTargetValidationReason.NoTargetCell =>
                "Choose a highlighted target cell.",
            AbilityTargetValidationReason.TargetNotRequired =>
                "This ability activates on its caster.",
            AbilityTargetValidationReason.AbilityUnavailable =>
                "This unit has no targetable ability.",
            AbilityTargetValidationReason.OutOfBounds =>
                "Choose a target inside the battlefield.",
            AbilityTargetValidationReason.DirectionNotAdjacent =>
                "Choose one of the eight adjacent direction cells.",
            AbilityTargetValidationReason.OutOfRange =>
                "Target is outside this ability's range.",
            AbilityTargetValidationReason.WallBlocked =>
                "That ability cannot target a wall cell.",
            AbilityTargetValidationReason.AimedAtOwnCell =>
                "Aim away from the square you are standing on.",
            _ => string.Empty,
        };
    }

    private static void ShowInvalidTargetFeedback(AbilityTargetValidationReason reason)
    {
        GameHUDController.Instance?.SetTargetFeedback(GetAbilityTargetFeedback(reason), true);
    }

    private Dictionary<GameObject, GameObject> abilityVisuals = new();

    private const float AbilityDiscAlphaScale = 0.55f;

    private static readonly List<Vector3> abilityPathPoints = new();

    private static Color GetAbilityPreviewColor(int rosterSlot, bool selected)
    {
        return PlanPathStyle.GetRouteColor(rosterSlot, selected);
    }

    private const float AbilityIndicatorHeight = 0.26f;

    private readonly Dictionary<GameObject, AbilityActivationAura> abilityAuras = new();

    private void RefreshAbilityAuras()
    {
        foreach (GameObject unit in abilityAuras.Keys.ToList())
        {
            if (!ShowsAbilityAura(unit))
                ReleaseAbilityAura(unit);
        }

        if (planVisualsFolder == null)
            return;

        foreach (GameObject unit in plans.Keys)
        {
            if (!ShowsAbilityAura(unit))
                continue;
            if (abilityAuras.TryGetValue(unit, out AbilityActivationAura aura) && aura != null)
                continue;

            abilityAuras[unit] = AbilityActivationAura.Preview(
                unit.transform,
                GameLoop.GetTeamColorForViewer(TeamOf(unit)),
                planVisualsFolder.transform
            );
        }
    }

    // A caster without a chosen target only shows its aura while it is selected.
    private bool ShowsAbilityAura(GameObject unit)
    {
        if (!useUnitCards || !IsPlanningUnitAvailable(unit)
            || !plans.TryGetValue(unit, out (bool abilityMode, List<Vector3> squares) order) || !order.abilityMode)
            return false;

        UnitData unitData = unit.GetComponent<Movement>()?.unitData;
        bool targetChosen = order.squares?.Count >= 2 || (unitData != null && !unitData.selectAbilitySquare);
        return targetChosen || unit == HighlightedUnit;
    }

    private void ReleaseAbilityAura(GameObject unit)
    {
        if (abilityAuras.Remove(unit, out AbilityActivationAura aura) && aura != null)
            aura.Release();
    }

    private void RefreshAbilityIndicators()
    {
        RefreshAbilityAuras();
        ClearAbilityIndicators();
        foreach (KeyValuePair<GameObject, (bool, List<Vector3>)> entry in plans)
        {
            GameObject unit = entry.Key;
            (bool abilityMode, List<Vector3> plan) = entry.Value;
            if (!abilityMode || plan == null || plan.Count < 1 || !IsPlanningUnitAvailable(unit))
                continue;

            Movement movement = unit.GetComponent<Movement>();
            UnitData unitData = movement != null ? movement.unitData : null;
            if (unitData == null)
                continue;

            bool selfCast = !unitData.selectAbilitySquare;
            if (selfCast)
            {
                if (unitData.abilityRadius <= 0f)
                    continue;
            }
            else if (plan.Count < 2)
            {
                continue;
            }

            // Mirrors GameLoop's square resolution so the preview centres where the ability resolves.
            Vector3 square = selfCast || plan.Count < 2 ? plan[0] : plan[^1];

            abilityVisuals[unit] = BuildAbilityIndicator(
                unit,
                plan[0],
                square,
                unitData,
                unit == HighlightedUnit
            );
        }
    }

    GameObject BuildAbilityIndicator(
        GameObject unit,
        Vector3 start,
        Vector3 square,
        UnitData unitData,
        bool selected
    ) =>
        BuildAbilityPreview(
            planVisualsFolder != null ? planVisualsFolder.transform : null,
            unit,
            start,
            square,
            unitData,
            GetRosterSlot(unit),
            selected
        );

    // Public so tooling can draw the shipping telegraph without a planning screen behind it.
    public static GameObject BuildAbilityPreview(
        Transform parent,
        GameObject unit,
        Vector3 start,
        Vector3 square,
        UnitData unitData,
        int rosterSlot,
        bool selected
    )
    {
        GameObject host = new($"AbilityPlan_{rosterSlot}");
        host.transform.SetParent(parent, false);
        Color color = GetAbilityPreviewColor(rosterSlot, selected);

        Vector3? abilityPathEnd = ShowAbilityPathPreview(host, unit, square, unitData, color);

        // Must read the picked square before the directional resolution below rewrites it.
        ShieldStancePreview.Create(unit, square, color, host.transform);

        if (unit.GetComponent<Smoke>() != null)
        {
            CreateSquareFootprintIndicator(host, square, Smoke.FootprintRadius, color);
            return host;
        }

        if (unit.GetComponent<SuppressingFire>() != null)
        {
            SuppressingFire.CreateConePreview(
                host.transform,
                unit.transform.position,
                SuppressingFire.ResolveBarrageDirection(unit.transform.position, square),
                color,
                unitData.bulletRange
            );
            return host;
        }

        if (
            unitData.selectAbilityDirection
            && GridSystem.TryGetAdjacentDirection(
                GridSystem.ConvertToGridCoords(start),
                GridSystem.ConvertToGridCoords(square),
                out Vector2Int abilityDirection
            )
        )
        {
            Vector2Int startCoords = GridSystem.ConvertToGridCoords(start);
            Vector2Int destination = GridSystem.GetDirectionalDestination(
                startCoords,
                abilityDirection,
                unitData.abilityFixedDistance,
                GameLoop.wallLayout
            );
            // A wall against the caster resolves travel to the caster's own cell; keep the picked cell instead.
            if (destination != startCoords)
            {
                square = GameLoop.gridCoordToWorld(destination);
                if (unit.TryGetComponent<DashRush>(out _))
                    ShowShoveArrows(host, unit, startCoords, destination, abilityDirection, color);
            }
        }

        if (unitData.responseDistLine && abilityPathEnd == null)
        {
            Vector3 casterPos = unit.transform.position;
            Vector3 end = GameLoop.ResolveLineAbilityEndpoint(unit, square);
            if (end == casterPos)
                return host;

            LineRenderer lr = host.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = color;
            lr.startWidth = lr.endWidth = 0.12f;
            lr.positionCount = 2;
            lr.SetPosition(0, casterPos);
            lr.SetPosition(1, end);
        }
        else if (unitData.abilityRadius > 0f)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(marker.GetComponent<Collider>());
            marker.transform.parent = host.transform;
            float diameter = 2f * unitData.abilityRadius * cellSize;
            Vector3 markerPosition = abilityPathEnd ?? square;
            markerPosition.y = square.y + AbilityIndicatorHeight;
            marker.transform.position = markerPosition;
            marker.transform.localScale = new Vector3(diameter, 0.05f, diameter);
            Color discColor = color;
            discColor.a *= AbilityDiscAlphaScale;
            Renderer rend = marker.GetComponent<Renderer>();
            rend.material = new Material(Shader.Find("Sprites/Default"));
            rend.material.color = discColor;
        }
        else
        {
            CreateSquareFootprintIndicator(host, square, 0, color);
        }

        return host;
    }

    private static void ShowShoveArrows(
        GameObject host,
        GameObject caster,
        Vector2Int start,
        Vector2Int end,
        Vector2Int direction,
        Color color
    )
    {
        GameLoop loop = GameLoop.Instance;
        if (loop == null || !loop.IsSpawned)
            return;

        int team = TeamOf(caster);
        HashSet<Vector2Int> occupied = new();
        HashSet<Vector2Int> enemies = new();
        foreach (var obj in loop.NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            if (!obj.TryGetComponent<Unit>(out var unit) || !IsPlanningUnitAvailable(obj.gameObject))
                continue;
            bool enemy = unit.TeamIndex != team;
            if (enemy && loop.IsServer && !loop.CanTeamObserveUnit(team, obj.gameObject))
                continue;

            Vector2Int cell = GridSystem.ConvertToGridCoords(obj.transform.position);
            occupied.Add(cell);
            if (enemy)
                enemies.Add(cell);
        }

        foreach (Vector2Int cell in DashRush.GetSweptCells(start, end, direction))
        {
            if (!enemies.Contains(cell))
                continue;

            occupied.Remove(cell);
            if (!AbilityKnockback.TryGetLandingCell(cell, direction, occupied, out var landing))
            {
                occupied.Add(cell);
                continue;
            }
            occupied.Add(landing);
            Vector3 from = GameLoop.gridCoordToWorld(cell) + Vector3.up * AbilityIndicatorHeight;
            Vector3 tip = GameLoop.gridCoordToWorld(landing) + Vector3.up * AbilityIndicatorHeight;
            Vector3 forward = (tip - from).normalized * cellSize;
            Vector3 wing = Vector3.Cross(Vector3.up, forward) * 0.18f;
            Vector3 neck = tip - forward * 0.24f;
            GameObject arrow = new("ShovePreview");
            arrow.transform.SetParent(host.transform, false);
            LineRenderer line = arrow.AddComponent<LineRenderer>();
            line.sharedMaterial = ShoveMaterial;
            line.startColor = line.endColor = color;
            line.startWidth = line.endWidth = cellSize * 0.08f;
            line.positionCount = 5;
            line.SetPositions(new[] { from + forward * 0.25f, tip, neck + wing, tip, neck - wing });
        }
    }

    private static Material shoveMaterial;
    private static Material ShoveMaterial =>
        shoveMaterial != null ? shoveMaterial : shoveMaterial = new Material(Shader.Find("Sprites/Default"));

    static Vector3? ShowAbilityPathPreview(
        GameObject host,
        GameObject unit,
        Vector3 selectedSquare,
        UnitData unitData,
        Color color
    )
    {
        Ability ability = unit.GetComponent<Ability>();
        if (ability == null)
            return null;

        AbilityPathKind kind = ability.BuildPlannedPath(
            selectedSquare,
            unitData,
            abilityPathPoints
        );
        if (kind == AbilityPathKind.None || abilityPathPoints.Count < 2)
            return null;

        AbilityPathIndicator
            .Create(host.transform, "AbilityPath")
            .Show(abilityPathPoints, kind, color);

        return abilityPathPoints[^1];
    }

    static void CreateSquareFootprintIndicator(
        GameObject host,
        Vector3 square,
        int radius,
        Color previewColor
    )
    {
        Vector2Int center = GridSystem.ConvertToGridCoords(
            GridSystem.GetNearestGridCell(square)
        );
        Material previewMaterial = new(Shader.Find("Sprites/Default"));
        float halfCell = cellSize * 0.46f;
        float lineWidth = Mathf.Max(0.04f, cellSize * 0.04f);

        foreach (Vector2Int cell in GridSystem.GetBoardSquareFootprint(center, radius))
        {
            GameObject cellOutline = new($"AbilityTargetCell_{cell.x}_{cell.y}");
            cellOutline.transform.SetParent(host.transform, true);

            Vector3 cellCenter =
                GameLoop.gridCoordToWorld(cell) + new Vector3(0, AbilityIndicatorHeight, 0);
            LineRenderer outline = cellOutline.AddComponent<LineRenderer>();
            outline.material = previewMaterial;
            outline.startColor = outline.endColor = previewColor;
            outline.startWidth = outline.endWidth = lineWidth;
            outline.positionCount = 5;
            outline.SetPositions(
                new[]
                {
                    cellCenter + new Vector3(-halfCell, 0, -halfCell),
                    cellCenter + new Vector3(-halfCell, 0, halfCell),
                    cellCenter + new Vector3(halfCell, 0, halfCell),
                    cellCenter + new Vector3(halfCell, 0, -halfCell),
                    cellCenter + new Vector3(-halfCell, 0, -halfCell),
                }
            );
        }
    }

    void ClearAbilityIndicator(GameObject unit)
    {
        if (unit == null || !abilityVisuals.TryGetValue(unit, out GameObject indicator))
            return;

        DestroyAbilityIndicator(indicator);
        abilityVisuals.Remove(unit);
    }

    void ClearAbilityIndicators()
    {
        foreach (GameObject indicator in abilityVisuals.Values)
            DestroyAbilityIndicator(indicator);
        abilityVisuals.Clear();
    }

    private void DestroyAbilityIndicator(GameObject indicator)
    {
        if (indicator == null)
            return;

        // Destroy is deferred; hide the private planning preview before the phase can advance.
        indicator.SetActive(false);
        Destroy(indicator);
    }
}
