using System.Collections;
using Unity.Netcode;
using UnityEngine;

public class TripleVolley : Ability
{
    private const float FanSpreadDegrees = 12f;
    private const float RecoverySeconds = 1.1f;

    public const float VolleyDamage = 40f;

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 0)
    {
        if (!IsServer)
            yield break;

        Movement movement = GetComponent<Movement>();
        Shooting shooting = GetComponent<Shooting>();
        UnitData data = movement != null ? movement.unitData : null;
        if (movement == null || shooting == null || data == null)
            yield break;

        Vector2Int casterCell = GridSystem.ConvertToGridCoords(
            GridSystem.GetNearestGridCell(gameObject)
        );
        if (
            !GridSystem.TryGetAdjacentDirection(
                casterCell,
                GridSystem.ConvertToGridCoords(abilitySquare),
                out Vector2Int direction
            )
        )
        {
            Debug.LogWarning(
                $"[TripleVolley] {name} could not resolve a volley direction from {abilitySquare} "
                    + $"(caster at {casterCell}); aborting the ability. Check this unit's UnitData "
                    + "has selectAbilityDirection and abilityFixedDistance set."
            );
            yield break;
        }

        BeginInterruptibleAbilityAction();

        Vector3 direction3D = new(direction.x, 0f, direction.y);
        Vector3 facingTarget = transform.position + direction3D * GameLoop.cellSize;
        yield return movement.RotateToFaceTarget(facingTarget, data.rotationSpeed);

        Vector3[] fanDirections = ComputeFanDirections(direction3D);
        Vector3 origin = transform.position;
        foreach (Vector3 fanDirection in fanDirections)
        {
            CreateVolleyProjectile(origin, fanDirection, data, authoritative: true);
            GameLoop.Instance?.RecordReplayShot(
                gameObject,
                origin,
                fanDirection,
                data.bulletRange * GameLoop.cellSize,
                data.bulletSpeed * GameLoop.cellSize,
                pierces: true,
                volley: true
            );
        }

        FireVolleyClientRpc(origin, fanDirections[0], fanDirections[1], fanDirections[2]);
        GetComponent<AnimationHandler>()?.TriggerAnimation("Shoot");

        yield return new WaitForSeconds(RecoverySeconds);
        CompleteInterruptibleAbilityAction();
    }

    [ClientRpc]
    private void FireVolleyClientRpc(
        Vector3 origin,
        Vector3 leftDirection,
        Vector3 centerDirection,
        Vector3 rightDirection
    )
    {
        if (IsServer)
            return;

        Movement movement = GetComponent<Movement>();
        UnitData data = movement != null ? movement.unitData : null;
        if (data == null)
            return;

        CreateVolleyProjectile(origin, leftDirection, data, authoritative: false);
        CreateVolleyProjectile(origin, centerDirection, data, authoritative: false);
        CreateVolleyProjectile(origin, rightDirection, data, authoritative: false);
        GetComponent<AnimationHandler>()?.TriggerAnimation("Shoot");
    }

    private void CreateVolleyProjectile(
        Vector3 origin,
        Vector3 direction,
        UnitData data,
        bool authoritative
    )
    {
        int teamIndex = GetComponent<Unit>()?.TeamIndex ?? -1;
        GameObject projectilePrefab = data.GetAbilityProjectilePrefab(teamIndex);
        if (projectilePrefab == null)
        {
            Debug.LogWarning($"[TripleVolley] {name} has no projectile prefab for its team.");
            return;
        }

        GameObject projectile = Instantiate(
            projectilePrefab,
            origin,
            Quaternion.LookRotation(direction)
        );

        Bullet bullet = projectile.GetComponent<Bullet>();
        if (bullet == null)
        {
            Debug.LogWarning(
                $"[TripleVolley] Projectile prefab {projectilePrefab.name} has no Bullet component."
            );
            Destroy(projectile);
            return;
        }

        string enemyTeam = GameLoop.GetTeamName(GameLoop.GetEnemyTeamIndex(teamIndex));
        bullet.Initialize(
            direction * data.bulletSpeed * GameLoop.cellSize,
            VolleyDamage,
            data.backstabMultiplier,
            data.bulletRange * GameLoop.cellSize,
            data.backstabAngle,
            enemyTeam,
            authoritative,
            shotPierces: true
        );
    }

    public static Vector3[] ComputeFanDirections(Vector3 baseDirection)
    {
        Vector3 flatDirection = new(baseDirection.x, 0f, baseDirection.z);
        if (flatDirection.sqrMagnitude <= Mathf.Epsilon)
            return new[] { Vector3.zero, Vector3.zero, Vector3.zero };

        flatDirection.Normalize();
        return new[]
        {
            Quaternion.AngleAxis(-FanSpreadDegrees, Vector3.up) * flatDirection,
            flatDirection,
            Quaternion.AngleAxis(FanSpreadDegrees, Vector3.up) * flatDirection,
        };
    }
}
