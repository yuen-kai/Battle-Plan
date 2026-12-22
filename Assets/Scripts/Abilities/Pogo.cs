using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public partial class Pogo : Ability
{
    float abilityTime = 1;

    private const float ArcApexHeight = 5f;

    public override AbilityPathKind BuildPlannedPath(
        Vector3 targetSquare,
        UnitData data,
        List<Vector3> points
    )
    {
        return AbilityTrajectory.BuildLob(
            transform.position,
            GetLandingPosition(targetSquare),
            ArcApexHeight,
            points
        )
            ? AbilityPathKind.Lob
            : AbilityPathKind.None;
    }

    public override bool TryGetCasterDestination(
        Vector3 targetSquare,
        UnitData data,
        out Vector2Int destinationCell
    )
    {
        destinationCell = GridSystem.ConvertToGridCoords(targetSquare);
        return true;
    }

    private Vector3 GetLandingPosition(Vector3 abilitySquare)
    {
        return abilitySquare + Helper.heightOffset(transform);
    }

    public override void ResetForRespawn()
    {
        base.ResetForRespawn();
        Collider unitCollider = GetComponent<Collider>();
        if (unitCollider != null)
            unitCollider.enabled = true;
    }

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 0)
    {
        Vector3 startPosition = transform.position;
        Vector3 targetPosition = GetLandingPosition(abilitySquare); //Has to be before collider is disabled

        transform.GetComponent<Movement>().PauseMovement();
        transform.GetComponent<Shooting>().PauseShooting();
        transform.GetComponent<Movement>().moving = true;
        transform.GetComponent<Collider>().enabled = false;

        float elapsed = 0f;

        while (elapsed < abilityTime)
        {
            elapsed += Time.deltaTime;
            float progress = elapsed / abilityTime;

            transform.position = AbilityTrajectory.SampleLob(
                startPosition,
                targetPosition,
                ArcApexHeight,
                progress
            );

            yield return null;
        }
        transform.position = targetPosition;

        LandingFxClientRpc(targetPosition);
        GameLoop.Instance?.RecordReplayFx(ReplayFxCue.PogoLanding, gameObject, targetPosition, targetPosition);
        CameraEffects.Instance?.CameraShakeClientRpc(0.25f, 0.035f);

        transform.GetComponent<Collider>().enabled = true;
        GameLoop.Instance?.HoldReturnFireWindow();
        transform.GetComponent<Movement>().transitionToShooting(onlyIfWeaponsStillFree: true);
    }

    [ClientRpc]
    private void LandingFxClientRpc(Vector3 landingPosition) =>
        PlayLandingFx(
            landingPosition,
            GameLoop.GetTeamColorForViewer(GetComponent<Unit>()?.TeamIndex ?? -1)
        );

    public static void PlayLandingFx(Vector3 landingPosition, Color teamColor)
    {
        ImpactShockwave.Spawn(
            landingPosition,
            teamColor,
            2.4f,
            0.42f,
            withLightPop: false,
            groundDust: 0.35f
        );

        Vector3 lateral = ViewerLateral();
        Vector3 towardViewer = Vector3.Cross(Vector3.up, lateral);

        Aftermath.Spawn(
            landingPosition + lateral * 0.8f - towardViewer * 0.15f,
            teamColor,
            0.75f,
            AftermathKind.Dust
        );
        Aftermath.Spawn(
            landingPosition - lateral * 0.7f + towardViewer * 0.4f,
            teamColor,
            0.6f,
            AftermathKind.Dust
        );
    }

    // Screen-right on the ground for the local viewer; the two crews view the board from opposite ends.
    private static Vector3 ViewerLateral()
    {
        Camera board = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        if (board == null)
            board = Camera.main;

        Vector3 right = board != null ? board.transform.right : Vector3.right;
        right.y = 0f;
        return right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right;
    }
}
