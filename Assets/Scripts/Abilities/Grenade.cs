using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public partial class Grenade : Ability
{
    float abilityTime = 1;

    private const float ArcApexHeight = 2.5f;

    private const float TumbleDegrees = 520f;

    [SerializeField]
    private float damage = 80f;
    public GameObject grenadePrefab;
    public GameObject grenadeExplosionPrefab;

    public override AbilityPathKind BuildPlannedPath(
        Vector3 targetSquare,
        UnitData data,
        List<Vector3> points
    )
    {
        return AbilityTrajectory.BuildLob(
            transform.position,
            GetThrowTarget(targetSquare),
            ArcApexHeight,
            points
        )
            ? AbilityPathKind.Lob
            : AbilityPathKind.None;
    }

    private Vector3 GetThrowTarget(Vector3 abilitySquare)
    {
        return abilitySquare + Helper.heightOffset(transform);
    }

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 3)
    {
        GameObject grenade = NetworkHelper.Spawn(
            grenadePrefab,
            transform.position,
            Quaternion.identity
        );
        Vector3 startPosition = grenade.transform.position;
        Vector3 targetPosition = GetThrowTarget(abilitySquare);

        Vector3 flight = targetPosition - startPosition;
        flight.y = 0f;
        Vector3 tumbleAxis =
            flight.sqrMagnitude > 0.0001f
                ? Vector3.Cross(Vector3.up, flight.normalized)
                : Vector3.right;
        Quaternion thrownFrom = grenade.transform.rotation;

        float elapsed = 0f;

        while (elapsed < abilityTime)
        {
            elapsed += Time.deltaTime;
            float progress = elapsed / abilityTime;

            grenade.transform.position = AbilityTrajectory.SampleLob(
                startPosition,
                targetPosition,
                ArcApexHeight,
                progress
            );
            grenade.transform.rotation =
                Quaternion.AngleAxis(progress * TumbleDegrees, tumbleAxis) * thrownFrom;

            yield return null;
        }
        grenade.transform.position = targetPosition;

        Blast.Explode(
            targetPosition,
            AreaRadius * GameLoop.cellSize,
            GameLoop.GetEnemyTeam(gameObject.tag),
            ShieldRush.GetEnemyShieldMask(gameObject),
            damage,
            () =>
            {
                CameraEffects.Instance.CameraShakeClientRpc();
                ExplosionFxClientRpc(targetPosition, AreaRadius);
                GameLoop.Instance?.RecordReplayFx(
                    ReplayFxCue.GrenadeExplosion,
                    gameObject,
                    targetPosition,
                    targetPosition,
                    AreaRadius
                );
                GameObject explosionEffect = NetworkHelper.Spawn(
                    grenadeExplosionPrefab,
                    targetPosition,
                    Quaternion.identity
                );
                NetworkHelper.Instance.Despawn(
                    explosionEffect,
                    explosionEffect.GetComponent<ParticleSystem>().main.duration
                );
            }
        );
        NetworkHelper.Instance.Despawn(grenade);
    }

    [ClientRpc]
    private void ExplosionFxClientRpc(Vector3 explosionPosition, float areaRadius) =>
        PlayExplosionFx(explosionPosition, areaRadius);

    public static void PlayExplosionFx(Vector3 explosionPosition, float areaRadius)
    {
        float blast = areaRadius * GameLoop.cellSize;
        Color alarm = new(1f, 0.77f, 0f);

        ImpactShockwave.Spawn(explosionPosition, alarm, blast, 0.55f);

        DebrisBurst.Spawn(explosionPosition, alarm, blast * 0.55f, 24);
    }
}
