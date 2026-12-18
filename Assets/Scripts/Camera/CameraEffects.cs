using System.Collections;
using Unity.Netcode;
using UnityEngine;

public class CameraEffects : NetworkBehaviour
{
    private const float StandardShakeIntensity = 0.1f;
    private const float MaxShakeStrength = 3f;

    public static CameraEffects Instance { get; private set; }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Debug.LogWarning("[CameraEffects] Multiple instances detected, destroying duplicate");
            Destroy(gameObject);
        }
    }

    public override void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        base.OnDestroy();
    }

    [ClientRpc]
    public void CameraShakeClientRpc(float shakeDuration = 0.5f, float shakeIntensity = 0.1f)
    {
        // The host runs this as a client too; every shake on the board goes through this RPC.
        if (IsServer)
            GameLoop.Instance?.RecordReplayFx(
                ReplayFxCue.CameraShake,
                null,
                Vector3.zero,
                Vector3.zero,
                shakeIntensity
            );
        StartCoroutine(CameraShake(shakeDuration, shakeIntensity));
    }

    // shakeDuration is how long callers wait on the coroutine; ImpactCamera owns the actual shake length.
    public IEnumerator CameraShake(float shakeDuration = 0.5f, float shakeIntensity = 0.1f)
    {
        PunchAtViewCentre(shakeIntensity);
        yield return new WaitForSecondsRealtime(Mathf.Clamp(shakeDuration, 0f, 1f));
    }

    // No impact position: callers that know where the hit landed should call ImpactCamera.Punch directly.
    public static void PunchAtViewCentre(float shakeIntensity)
    {
        Camera teamCamera = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        if (teamCamera == null)
        {
            Debug.LogWarning("[CameraEffects] No camera found, shake effect skipped");
            return;
        }

        Transform view = teamCamera.transform;
        Vector3 forward = view.forward;
        float toDeck = forward.y < -0.01f ? view.position.y / -forward.y : GameLoop.cellSize * 5f;

        ImpactCamera.Punch(
            view.position + forward * Mathf.Max(toDeck, GameLoop.cellSize),
            Mathf.Clamp(shakeIntensity / StandardShakeIntensity, 0f, MaxShakeStrength)
        );
    }

    [ClientRpc]
    public void FlashClientRpc(MessagePerspective perspective, float flashDuration = 0.2f)
    {
        if (GameHUDController.Instance != null)
        {
            GameHUDController.Instance.Flash(perspective, flashDuration);
            return;
        }

        Debug.LogWarning("[CameraEffects] UI Toolkit HUD is unavailable; flash skipped.");
    }
}
