using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class DashRush : Ability
{
    private const float RushSpeedCellsPerSecond = 4.5f;

    public const int AllySpeedBoostRadiusCells = 1;

    public const float AllySpeedBoostMultiplier = 1.5f;

    public const float KnockbackStunSeconds = 0.6f;

    // Fraction of a cell; below one so a fast charge cannot skip past contact between frames.
    private const float CollisionRadiusCells = 0.75f;

    public override AbilityPathKind BuildPlannedPath(
        Vector3 targetSquare,
        UnitData data,
        List<Vector3> points
    )
    {
        points.Clear();
        if (
            !TryResolveRush(
                targetSquare,
                data,
                out Vector2Int startCell,
                out Vector2Int destinationCell,
                out _
            )
        )
        {
            return AbilityPathKind.None;
        }

        return AbilityTrajectory.BuildGroundRun(
            GameLoop.gridCoordToWorld(startCell),
            GameLoop.gridCoordToWorld(destinationCell),
            points
        )
            ? AbilityPathKind.Ground
            : AbilityPathKind.None;
    }

    public override bool TryGetCasterDestination(
        Vector3 targetSquare,
        UnitData data,
        out Vector2Int destinationCell
    )
    {
        return TryResolveRush(targetSquare, data, out _, out destinationCell, out _);
    }

    // Shared with the planning preview so it is cut short by the same wall as the rush.
    private bool TryResolveRush(
        Vector3 targetSquare,
        UnitData data,
        out Vector2Int startCell,
        out Vector2Int destinationCell,
        out Vector2Int direction
    )
    {
        startCell = GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(gameObject));
        destinationCell = startCell;
        direction = Vector2Int.zero;
        if (data == null || data.abilityFixedDistance <= 0)
            return false;

        if (
            !GridSystem.TryGetAdjacentDirection(
                startCell,
                GridSystem.ConvertToGridCoords(targetSquare),
                out direction
            )
        )
        {
            return false;
        }

        destinationCell = GridSystem.GetDirectionalDestination(
            startCell,
            direction,
            data.abilityFixedDistance,
            GameLoop.wallLayout
        );
        return true;
    }

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 0)
    {
        if (!IsServer)
            yield break;

        Movement movement = GetComponent<Movement>();
        Shooting shooting = GetComponent<Shooting>();
        UnitData data = movement != null ? movement.unitData : null;
        if (movement == null || shooting == null)
            yield break;

        if (
            !TryResolveRush(
                abilitySquare,
                data,
                out Vector2Int startCell,
                out Vector2Int destinationCell,
                out Vector2Int direction
            )
        )
        {
            yield break;
        }

        Vector3 heightOffset = Helper.heightOffset(transform);
        Vector3 startPosition = GameLoop.gridCoordToWorld(startCell) + heightOffset;
        Vector3 destinationPosition = GameLoop.gridCoordToWorld(destinationCell) + heightOffset;

        movement.PauseMovement();
        shooting.PauseShooting();
        movement.moving = true;
        transform.position = startPosition;

        List<GameObject> enemiesOnTheLine = FindEnemiesOnLine(startCell, destinationCell, direction);
        ApplyAllySpeedBoost(startCell);

        Vector3 facingTarget =
            startPosition + new Vector3(direction.x, 0f, direction.y) * GameLoop.cellSize;
        yield return StartCoroutine(movement.RotateToFaceTarget(facingTarget, data.rotationSpeed));

        float distance = Vector3.Distance(startPosition, destinationPosition);
        float rushDuration =
            distance > 0f ? distance / (RushSpeedCellsPerSecond * GameLoop.cellSize) : 0f;
        float elapsed = 0f;
        while (elapsed < rushDuration)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(
                startPosition,
                destinationPosition,
                Mathf.Clamp01(elapsed / rushDuration)
            );
            ShoveEnemiesOnContact(enemiesOnTheLine, direction);
            yield return null;
        }
        transform.position = destinationPosition;
        // The charge can cover the last stretch inside a single frame at this speed, so anyone the
        // loop never sampled close enough to is resolved here rather than being run straight through.
        ShoveEnemiesOnContact(enemiesOnTheLine, direction);
        movement.PauseMovement();
        movement.moving = false;
        movement.transitionToShooting(onlyIfWeaponsStillFree: true);
    }

    // Resolved once before the charge moves: occupancy is read off live transforms, and shoved units leave their cells.
    private List<GameObject> FindEnemiesOnLine(
        Vector2Int startCell,
        Vector2Int destinationCell,
        Vector2Int direction
    )
    {
        Unit casterIdentity = GetComponent<Unit>();
        if (casterIdentity == null)
            return new List<GameObject>();

        List<Vector2Int> sweptCells = GetSweptCells(startCell, destinationCell, direction);
        if (sweptCells.Count == 0)
            return new List<GameObject>();

        int enemyTeamIndex = GameLoop.GetEnemyTeamIndex(casterIdentity.TeamIndex);
        return FindUnitsOnCells(sweptCells, GameLoop.GetTeamUnits(enemyTeamIndex));
    }

    private void ApplyAllySpeedBoost(Vector2Int startCell)
    {
        Unit casterIdentity = GetComponent<Unit>();
        if (!IsServer || casterIdentity == null)
            return;

        float startsAt = Time.time;
        foreach (
            GameObject ally in FindUnitsOnCells(
                GridSystem.GetSquareFootprint(startCell, AllySpeedBoostRadiusCells),
                GameLoop.GetTeamUnits(casterIdentity.TeamIndex)
            )
        )
        {
            if (ally == gameObject)
                continue;

            ally.GetComponent<Movement>()
                ?.TryApplyMoveSpeedBoostForRound(AllySpeedBoostMultiplier, startsAt);
        }
    }

    // Shoves run on GameLoop, not Ramrod: the round waits on each shove's booking, and Ramrod dying mid-charge would otherwise strand it.
    private void ShoveEnemiesOnContact(List<GameObject> enemiesOnTheLine, Vector2Int direction)
    {
        float contactRange = CollisionRadiusCells * GameLoop.cellSize;
        for (int index = enemiesOnTheLine.Count - 1; index >= 0; index--)
        {
            GameObject enemy = enemiesOnTheLine[index];
            if (enemy == null || !enemy.activeInHierarchy || !IsLivingUnit(enemy))
            {
                enemiesOnTheLine.RemoveAt(index);
                continue;
            }

            // Flat distance: height offset varies by model.
            Vector3 separation = enemy.transform.position - transform.position;
            separation.y = 0f;
            if (separation.magnitude > contactRange)
                continue;

            enemiesOnTheLine.RemoveAt(index);
            MonoBehaviour host = GameLoop.Instance != null ? GameLoop.Instance : this;
            host.StartCoroutine(AbilityKnockback.ShoveOffPath(enemy, direction, KnockbackStunSeconds));
        }
    }

    // In order, excluding the start cell and including the destination.
    public static List<Vector2Int> GetSweptCells(
        Vector2Int startCell,
        Vector2Int destinationCell,
        Vector2Int direction
    )
    {
        List<Vector2Int> cells = new();
        direction = new Vector2Int(Mathf.Clamp(direction.x, -1, 1), Mathf.Clamp(direction.y, -1, 1));
        if (direction == Vector2Int.zero || startCell == destinationCell)
            return cells;

        Vector2Int cursor = startCell;
        int maxSteps = GridSystem.ColumnCount + GridSystem.RowCount;
        for (int step = 0; step < maxSteps && cursor != destinationCell; step++)
        {
            cursor += direction;
            cells.Add(cursor);
        }
        return cells;
    }

    // Team-blind; matches AbilityKnockback's occupancy check (activeInHierarchy plus Health.IsAlive, cells read off live transforms).
    public static List<GameObject> FindUnitsOnCells(
        IReadOnlyCollection<Vector2Int> cells,
        IEnumerable<GameObject> candidateUnits
    )
    {
        List<GameObject> found = new();
        if (candidateUnits == null || cells == null || cells.Count == 0)
            return found;

        HashSet<Vector2Int> cellSet = cells as HashSet<Vector2Int> ?? new HashSet<Vector2Int>(cells);
        foreach (GameObject candidate in candidateUnits)
        {
            if (candidate == null || !candidate.activeInHierarchy || !IsLivingUnit(candidate))
                continue;

            Vector2Int candidateCell = GridSystem.ConvertToGridCoords(
                GridSystem.GetNearestGridCell(candidate)
            );
            if (cellSet.Contains(candidateCell))
                found.Add(candidate);
        }
        return found;
    }

    private static bool IsLivingUnit(GameObject unit)
    {
        Health health = unit.GetComponent<Health>();
        return health != null ? health.IsAlive : unit.activeSelf;
    }
}
