using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Server-only: moves units by Transform, replicated through each unit's NetworkTransform.
public static class AbilityKnockback
{
    private const float ShoveSlideSeconds = 0.3f;

    public static IEnumerator ShoveOffPath(GameObject unit, Vector2Int dashDirection, float stunSeconds)
    {
        if (unit == null)
            yield break;

        Unit identity = unit.GetComponent<Unit>();
        identity?.ApplyStun(stunSeconds + ShoveSlideSeconds);

        if (
            GameLoop.Instance != null
            && TryResolveDestination(unit, dashDirection, out Vector2Int destinationCell)
        )
        {
            GameLoop.Instance.RegisterUnitBeingShoved(unit, destinationCell);
            yield return SlideToCell(unit, destinationCell);
            GameLoop.Instance.UnregisterUnitBeingShoved(unit);
        }

        identity?.ApplyStun(stunSeconds);
    }

    private static bool TryResolveDestination(
        GameObject unit,
        Vector2Int dashDirection,
        out Vector2Int destinationCell
    )
    {
        return TryGetLandingCell(
            GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit)),
            dashDirection,
            CollectOccupiedCells(unit),
            out destinationCell
        );
    }

    public static bool TryGetLandingCell(
        Vector2Int currentCell,
        Vector2Int dashDirection,
        ISet<Vector2Int> occupiedCells,
        out Vector2Int destinationCell
    )
    {
        dashDirection = new Vector2Int(
            Mathf.Clamp(dashDirection.x, -1, 1),
            Mathf.Clamp(dashDirection.y, -1, 1)
        );
        Vector2Int perpendicularA = new(-dashDirection.y, dashDirection.x);
        Vector2Int perpendicularB = -perpendicularA;

        if (IsCellFree(currentCell + perpendicularA, occupiedCells))
        {
            destinationCell = currentCell + perpendicularA;
            return true;
        }
        if (IsCellFree(currentCell + perpendicularB, occupiedCells))
        {
            destinationCell = currentCell + perpendicularB;
            return true;
        }

        return GridSystem.TryFindDisplacementCell(
            currentCell,
            currentCell,
            occupiedCells,
            GameLoop.MaxDisplacementSteps,
            out destinationCell
        );
    }

    private static bool IsCellFree(Vector2Int cell, ISet<Vector2Int> occupiedCells)
    {
        return GridSystem.IsCellInBounds(cell)
            && !GameLoop.wallLayout.Contains(cell)
            && !occupiedCells.Contains(cell);
    }

    private static HashSet<Vector2Int> CollectOccupiedCells(GameObject excluding)
    {
        HashSet<Vector2Int> occupied = new();
        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            foreach (GameObject candidate in GameLoop.GetTeamUnits(teamIndex))
            {
                if (
                    candidate == null
                    || candidate == excluding
                    || !candidate.activeInHierarchy
                    || !IsLivingUnit(candidate)
                )
                {
                    continue;
                }

                occupied.Add(GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(candidate)));
            }
        }
        return occupied;
    }

    private static bool IsLivingUnit(GameObject unit)
    {
        Health health = unit.GetComponent<Health>();
        return health != null ? health.IsAlive : unit.activeSelf;
    }

    // Physics.SyncTransforms() is required: shooting acquires targets with collider casts that would otherwise see the pre-shove position this frame.
    private static IEnumerator SlideToCell(GameObject unit, Vector2Int cell)
    {
        Transform unitTransform = unit.transform;
        Vector3 from = unitTransform.position;
        Vector3 to = GameLoop.gridCoordToWorld(cell) + Helper.heightOffset(unitTransform);

        float elapsed = 0f;
        while (elapsed < ShoveSlideSeconds)
        {
            elapsed += Time.deltaTime;
            if (unitTransform == null)
                yield break;
            unitTransform.position = Vector3.Lerp(from, to, Mathf.Clamp01(elapsed / ShoveSlideSeconds));
            yield return null;
        }
        if (unitTransform != null)
            unitTransform.position = to;

        Physics.SyncTransforms();
    }
}
