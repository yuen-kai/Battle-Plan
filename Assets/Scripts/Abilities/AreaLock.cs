using System.Collections;
using Unity.Netcode;
using UnityEngine;

public class AreaLock : Ability
{
    public const float AbilityDamage = 130f;

    float abilityTime = 3;
    float rotationSpeed = 720f; // Degrees per second
    public GameObject superBulletBlue;
    public GameObject superBulletRed;
    float delayForDodge = 0.5f;

    static readonly Color LaserGlow = new(1f, 0.14f, 0.25f);
    public static Color LaserGlowColor => LaserGlow;
    private int laserReplayEvent = -1;

    private BeamVFX serverBeam;
    private BeamVFX clientBeam;

    public override AbilityLineOfFire LineOfFire => AbilityLineOfFire.Required;

    protected override void OnAbilityInterrupted()
    {
        base.OnAbilityInterrupted();
        GameLoop.Instance?.EndReplayFx(laserReplayEvent);
        laserReplayEvent = -1;
    }

    public override void ResetForRespawn()
    {
        base.ResetForRespawn();
        foreach (BeamVFX beam in GetComponentsInChildren<BeamVFX>(includeInactive: true))
        {
            beam.gameObject.SetActive(false);
            Destroy(beam.gameObject);
        }
        serverBeam = null;
        clientBeam = null;
    }

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 0)
    {
        GameLoop.Instance?.ForceRevealToEnemyTeams(
            gameObject,
            delayForDodge + abilityTime + 1.5f
        );

        transform.GetComponent<Movement>().PauseMovement();
        transform.GetComponent<Movement>().moving = false;

        transform.GetComponent<Shooting>().PauseShooting();

        yield return new WaitForSeconds(delayForDodge);

        Vector3 startPosition = transform.position =
            GridSystem.GetNearestGridCell(transform.position) + Helper.heightOffset(transform);
        Vector3 targetPosition = abilitySquare + Helper.heightOffset(transform);

        Vector3 beamEnd = ComputeBeamEnd(startPosition, targetPosition);
        serverBeam = BeamVFX.Create(transform, startPosition, beamEnd, LaserGlow);
        serverBeam.Pulse();
        ShowLaserClientRpc(startPosition, beamEnd);
        laserReplayEvent =
            GameLoop.Instance != null
                ? GameLoop.Instance.RecordReplayFx(ReplayFxCue.LaserBeam, gameObject, startPosition, beamEnd)
                : -1;

        yield return StartCoroutine(
            transform.GetComponent<Movement>().RotateToFaceTarget(targetPosition, rotationSpeed)
        );

        float elapsed = 0f;
        while (elapsed < abilityTime && !CheckForCrossingTarget(startPosition, targetPosition))
        {
            elapsed += Time.deltaTime;
            Vector3 currentEnd = ComputeBeamEnd(startPosition, targetPosition);
            if ((currentEnd - beamEnd).sqrMagnitude > 0.0001f)
            {
                beamEnd = currentEnd;
                MoveBeamEnd(startPosition, beamEnd);
            }
            yield return null;
        }
        if (elapsed >= abilityTime)
        {
            StartCoroutine(cleanup());
        }
    }

    private Vector3 ComputeBeamEnd(Vector3 start, Vector3 end)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 finalEnd = end + direction * 50f;
        if (
            Physics.Raycast(
                start,
                direction,
                out RaycastHit hit,
                Mathf.Infinity,
                LayerMask.GetMask("Walls") | ShieldRush.GetEnemyShieldMask(gameObject)
            )
        )
        {
            finalEnd = hit.point;
        }
        return finalEnd;
    }

    private void MoveBeamEnd(Vector3 start, Vector3 end)
    {
        serverBeam?.SetPositions(start, end);
        MoveLaserEndClientRpc(start, end);
        if (GameLoop.Instance == null)
            return;
        GameLoop.Instance.EndReplayFx(laserReplayEvent);
        laserReplayEvent = GameLoop.Instance.RecordReplayFx(ReplayFxCue.LaserBeam, gameObject, start, end);
    }

    [ClientRpc]
    private void MoveLaserEndClientRpc(Vector3 start, Vector3 end)
    {
        if (IsServer || clientBeam == null)
            return;
        clientBeam.SetPositions(start, end);
    }

    [ClientRpc]
    private void ShowLaserClientRpc(Vector3 start, Vector3 end)
    {
        if (IsServer)
            return; // host already renders the server beam

        if (clientBeam != null)
            Destroy(clientBeam.gameObject);
        clientBeam = BeamVFX.Create(transform, start, end, LaserGlow);
        clientBeam.Pulse();
    }

    [ClientRpc]
    private void HideLaserClientRpc()
    {
        if (clientBeam != null)
        {
            StartCoroutine(clientBeam.FadeOut(0.2f));
            clientBeam = null;
        }
    }

    private bool CheckForCrossingTarget(Vector3 start, Vector3 end)
    {
        string enemyTeam = GameLoop.GetEnemyTeam(gameObject.tag);

        Vector3 direction = (end - start).normalized;

        if (
            Physics.Raycast(
                start,
                direction,
                out RaycastHit hit,
                Mathf.Infinity,
                LayerMask.GetMask("Walls", enemyTeam) | ShieldRush.GetEnemyShieldMask(gameObject)
            )
        )
        {
            GameObject target = hit.collider.gameObject;
            if (target.tag == enemyTeam)
            {
                if (
                    GameLoop.Instance != null
                    && GameLoop.Instance.DoesWorldSegmentCrossActiveSmoke(
                        start,
                        target.transform.position
                    )
                )
                {
                    return false;
                }

                FireSuperDamageBullet(target);
                return true;
            }
        }
        return false;
    }

    private void FireSuperDamageBullet(GameObject target)
    {
        Vector3 direction = (target.transform.position - transform.position).normalized;
        float bulletSpeed = direction.magnitude * 40f;

        StartCoroutine(AnimateLaserRush(bulletSpeed, target));
    }

    IEnumerator cleanup()
    {
        if (serverBeam != null)
        {
            StartCoroutine(serverBeam.FadeOut(0.2f));
            serverBeam = null;
        }
        HideLaserClientRpc();
        GameLoop.Instance?.EndReplayFx(laserReplayEvent);
        laserReplayEvent = -1;
        transform.GetComponent<Shooting>().stillShooting = false;
        yield return new WaitForSeconds(1f);
        if (transform.GetComponent<Shooting>().allowShooting)
        {
            transform.GetComponent<Shooting>().StartShooting();
        }
    }

    private IEnumerator AnimateLaserRush(float speed, GameObject target)
    {
        if (serverBeam == null)
            yield break;

        Vector3 startPos = transform.position;
        Vector3 endPos = target.transform.position;
        float distance = Vector3.Distance(startPos, endPos);
        float rushDuration = distance / (speed * GameLoop.cellSize);

        serverBeam.SetPositions(startPos, endPos);
        StartRushClientRpc(rushDuration, startPos, endPos);
        GameLoop.Instance?.RecordReplayFx(ReplayFxCue.LaserRush, gameObject, startPos, endPos, rushDuration);

        yield return StartCoroutine(serverBeam.Rush(rushDuration));

        // HitFlash fires on every peer via Health's NetworkVariable callback when the damage replicates.
        ImpactFxClientRpc(endPos);
        ImpactShockwave.Spawn(endPos, LaserGlow, 3f);
        GameLoop.Instance?.RecordReplayFx(ReplayFxCue.LaserImpact, gameObject, endPos, endPos);
        CameraEffects.Instance?.CameraShakeClientRpc();

        target.GetComponent<Health>()?.TakeDamage(AbilityDamage);

        StartCoroutine(cleanup());
    }

    [ClientRpc]
    private void StartRushClientRpc(float rushDuration, Vector3 startPos, Vector3 endPos)
    {
        if (IsServer || clientBeam == null)
            return;
        clientBeam.SetPositions(startPos, endPos);
        StartCoroutine(clientBeam.Rush(rushDuration));
    }

    [ClientRpc]
    private void ImpactFxClientRpc(Vector3 impactPoint)
    {
        if (IsServer)
            return; // host spawns its shockwave directly in AnimateLaserRush
        ImpactShockwave.Spawn(impactPoint, LaserGlow, 3f);
    }
}
