using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class ArcSurge : Ability
{
    private const int MaxTargets = 99;

    public const float StunSeconds = 1.5f;

    public const float InnerRingDamage = 130f;

    public const float OuterRingDamage = 70f;

    private const float WallDamageMultiplier = 0.6f;

    [SerializeField]
    private float outerRingCells = 1f;

    private const float RadiusToleranceCells = 0.01f;

    private const float ChargeSeconds = .5f;

    private const float RecoverySeconds = 1f;

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 4f)
    {
        if (!IsServer)
            yield break;

        BeginInterruptibleAbilityAction();
        ShowChargeClientRpc(NetworkObjectId, transform.position, HandOrigin(), AreaRadius);
        GameLoop.Instance?.RecordReplayFx(
            ReplayFxCue.ArcCharge,
            gameObject,
            transform.position,
            HandOrigin(),
            AreaRadius
        );

        yield return new WaitForSeconds(ChargeSeconds);

        Vector3 center = transform.position;
        List<GameObject> targets = ResolveTargets(center, AreaRadius, out List<BlockedStrike> blocked);
        ApplyZap(targets, center, AreaRadius);
        foreach (BlockedStrike strike in blocked)
            GameLoop.Instance?.ReportShieldBlockedDamage(strike.ShieldOwner, strike.Point);

        Vector3[] strikes = StrikePoints(targets, blocked);
        foreach (Vector3 strike in strikes)
            GameLoop.Instance?.RecordReplayFx(ReplayFxCue.ArcStrike, gameObject, transform.position, strike);
        GameLoop.Instance?.RecordReplayFx(
            ReplayFxCue.ArcZap,
            gameObject,
            transform.position,
            HandOrigin(),
            AreaRadius
        );
        ShowZapClientRpc(transform.position, HandOrigin(), strikes, AreaRadius);

        yield return new WaitForSeconds(RecoverySeconds);
        CompleteInterruptibleAbilityAction();
    }

    public readonly struct BlockedStrike
    {
        public readonly Vector3 Point;
        public readonly GameObject ShieldOwner;

        public BlockedStrike(Vector3 point, GameObject shieldOwner)
        {
            Point = point;
            ShieldOwner = shieldOwner;
        }
    }

    public List<GameObject> ResolveTargets(Vector3 center, float radiusCells)
    {
        return ResolveTargets(center, radiusCells, out _);
    }

    public List<GameObject> ResolveTargets(
        Vector3 center,
        float radiusCells,
        out List<BlockedStrike> blocked
    )
    {
        blocked = new List<BlockedStrike>();
        string enemyTeam = GameLoop.GetEnemyTeam(gameObject.tag);
        float radius = radiusCells * GameLoop.cellSize;

        Physics.SyncTransforms();

        Collider[] candidates = Physics.OverlapSphere(
            center,
            radius + GameLoop.cellSize,
            LayerMask.GetMask(enemyTeam)
        );

        List<GameObject> reachable = new();
        HashSet<GameObject> resolvedUnits = new();
        foreach (Collider candidate in candidates)
        {
            Unit identity = candidate.GetComponentInParent<Unit>();
            GameObject target = identity != null ? identity.gameObject : candidate.gameObject;
            if (!resolvedUnits.Add(target))
                continue;

            if (!IsWithinCells(center, target.transform.position, radiusCells))
                continue;

            Vector3 targetPoint = candidate.bounds.center;
            Vector3 directionToCandidate = (targetPoint - center).normalized;
            float distanceToCandidate = Vector3.Distance(center, targetPoint);
            if (
                Physics.Raycast(
                    center,
                    directionToCandidate,
                    out RaycastHit shieldHit,
                    distanceToCandidate,
                    ShieldRush.GetEnemyShieldMask(gameObject)
                )
            )
            {
                if (ShieldRush.TryGetShieldOwner(shieldHit.collider, out GameObject shieldOwner))
                    blocked.Add(new BlockedStrike(shieldHit.point, shieldOwner));
                continue;
            }

            reachable.Add(target);
        }

        reachable.Sort(
            (a, b) =>
                HorizontalDistanceSquared(center, a.transform.position)
                    .CompareTo(HorizontalDistanceSquared(center, b.transform.position))
        );

        if (reachable.Count > MaxTargets)
            reachable.RemoveRange(MaxTargets, reachable.Count - MaxTargets);

        return reachable;
    }

    public float DamageAt(Vector3 center, Vector3 targetPosition, float radiusCells)
    {
        return RingDamage(center, targetPosition, radiusCells) * DamageMultiplier(center, targetPosition);
    }

    public static float DamageMultiplier(Vector3 center, Vector3 targetPosition)
    {
        center.y = targetPosition.y = 1f;
        return Physics.Linecast(center, targetPosition, LayerMask.GetMask("Walls"))
            ? WallDamageMultiplier
            : 1f;
    }

    public float RingDamage(Vector3 center, Vector3 targetPosition, float radiusCells)
    {
        float fullDamageCells = Mathf.Max(0f, radiusCells - outerRingCells);
        return IsWithinCells(center, targetPosition, fullDamageCells)
            ? InnerRingDamage
            : OuterRingDamage;
    }

    private static bool IsWithinCells(Vector3 center, Vector3 position, float radiusCells)
    {
        float radius = (radiusCells + RadiusToleranceCells) * GameLoop.cellSize;
        return HorizontalDistanceSquared(center, position) <= radius * radius;
    }

    private static float HorizontalDistanceSquared(Vector3 from, Vector3 to)
    {
        float x = to.x - from.x;
        float z = to.z - from.z;
        return x * x + z * z;
    }

    public void ApplyZap(List<GameObject> targets, Vector3 center, float radiusCells)
    {
        if (targets == null)
            return;

        foreach (GameObject target in targets)
        {
            if (target == null)
                continue;

            float zapDamage = DamageAt(center, target.transform.position, radiusCells);
            target.GetComponent<Health>()?.TakeDamage(zapDamage);
            target.GetComponent<Unit>()?.ApplyStun(StunSeconds);
        }
    }

    private static readonly string[] HandAnchorPaths =
    {
        "Body/Anchors/LeftHand",
        "Body/Anchors/RightHand",
    };

    private const float HandHeightFallback = 1.02f;

    private const float StrikeHeightFallback = 0.95f;

    private const float BoltIntensity = 2.2f;

    private const float BoltLifetime = 0.34f;
    private const int SurgeBursts = 5;
    private const float BurstSeconds = 0.16f;

    private const float ArcStaggerSeconds = 0.04f;

    private const float DischargeIntensity = 1.1f;

    private const float CoreShare = 0.3f;
    private const float CorePunch = 0.6f;

    private const float ShockwaveSeconds = 0.5f;

    private const float CameraPunch = 1.15f;

    [ClientRpc]
    private void ShowChargeClientRpc(
        ulong casterId,
        Vector3 casterPosition,
        Vector3 focus,
        float areaRadius
    ) => PlayChargeFx(casterId, casterPosition, focus, areaRadius);

    public static void PlayChargeFx(ulong casterId, Vector3 casterPosition, Vector3 focus, float areaRadius)
    {
        ArcSurgeVFX.SpawnCharge(
            casterId,
            casterPosition,
            focus,
            BoltColor(),
            ChargeSeconds,
            areaRadius * GameLoop.cellSize
        );
    }

    [ClientRpc]
    private void CancelChargeClientRpc(ulong casterId)
    {
        ArcSurgeVFX.CancelCharge(casterId);
    }

    [ClientRpc]
    private void ShowZapClientRpc(
        Vector3 casterPosition,
        Vector3 origin,
        Vector3[] strikePoints,
        float areaRadius
    ) => PlayZapFx(casterPosition, origin, strikePoints, areaRadius, true);

    public static void PlayZapFx(
        Vector3 casterPosition,
        Vector3 origin,
        Vector3[] strikePoints,
        float areaRadius,
        bool punchCamera
    )
    {
        Color bolt = BoltColor();
        float blast = areaRadius * GameLoop.cellSize;

        ArcSurgeVFX.SpawnDischarge(casterPosition, bolt, blast, DischargeIntensity);

        ImpactShockwave.Spawn(
            casterPosition,
            LightningBolt.ElectricBlue,
            blast,
            ShockwaveSeconds,
            withLightPop: true,
            groundDust: 0f
        );
        ImpactCore.Spawn(origin, bolt, GameLoop.cellSize * CoreShare, CorePunch);
        if (punchCamera)
            ImpactCamera.Punch(casterPosition, CameraPunch);

        ArcSurgeVFX.SpawnArcs(
            origin,
            strikePoints,
            bolt,
            BoltLifetime,
            ArcStaggerSeconds,
            SurgeBursts,
            BurstSeconds,
            StunSeconds
        );
    }

    private static Color BoltColor()
    {
        return AbilityJuice.Hot(LightningBolt.ElectricBlue, BoltIntensity);
    }

    protected override void OnAbilityInterrupted()
    {
        if (IsServer && IsSpawned)
        {
            CancelChargeClientRpc(NetworkObjectId);
            GameLoop.Instance?.RecordReplayFx(
                ReplayFxCue.ArcCancel,
                gameObject,
                transform.position,
                transform.position
            );
        }
    }

    private Vector3 HandOrigin()
    {
        foreach (string anchorPath in HandAnchorPaths)
        {
            Transform hand = transform.Find(anchorPath);
            if (hand != null)
                return hand.position;
        }
        return transform.position + Vector3.up * HandHeightFallback;
    }

    private static Vector3[] StrikePoints(
        List<GameObject> targets,
        List<BlockedStrike> blocked = null
    )
    {
        if (targets == null && blocked == null)
            return System.Array.Empty<Vector3>();

        List<Vector3> points = new((targets?.Count ?? 0) + (blocked?.Count ?? 0));
        foreach (GameObject target in targets ?? new List<GameObject>())
        {
            if (target == null)
                continue;

            points.Add(
                target.TryGetComponent(out Collider body)
                    ? body.bounds.center
                    : target.transform.position + Vector3.up * StrikeHeightFallback
            );
        }

        if (blocked != null)
        {
            foreach (BlockedStrike strike in blocked)
                points.Add(strike.Point);
        }
        return points.ToArray();
    }
}
