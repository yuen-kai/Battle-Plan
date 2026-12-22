using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// Replicated as a NetworkVariable rather than a ClientRpc so a unit leaving fog or a late joiner arrives in the server's current pose.
// Hand-authored rigs split clips across character and gun layers, so names that are not states fall back to LegacyStates.
public class AnimationHandler : NetworkBehaviour
{
    // Character clip over gun clip. Only Sniper has the full set; the other legacy rigs no-op.
    private static readonly Dictionary<string, (string Person, string Gun)> LegacyStates = new()
    {
        { "Idle", ("Person Idle", "Gun Idle") },
        { "Moving", ("Person Walking", "Gun Still") },
        { "Aiming", ("Person Aiming", "Gun Still") },
        { "Shoot", ("Person Shoot", "Gun Shoot") },
    };

    private const float BlendSeconds = 0.12f;

    private const int GunLayer = 1;

    private readonly NetworkVariable<FixedString32Bytes> replicatedState =
        new(writePerm: NetworkVariableWritePermission.Server);

    private Animator animator;
    private bool resolved;

    // The state to fall back to once a one-shot finishes.
    private string held = "Idle";

    // Resolved on demand: these prefabs are also animated outside a match (carousel, portraits) without being spawned.
    private Animator Rig
    {
        get
        {
            if (!resolved)
            {
                animator = ResolveAnimator();
                resolved = true;
            }
            return animator;
        }
    }

    public override void OnNetworkSpawn()
    {
        replicatedState.OnValueChanged += OnStateReplicated;

        // A late-spawning client must start in the server's last pose, not the controller's rest pose.
        if (!IsServer && !replicatedState.Value.IsEmpty)
            Enter(replicatedState.Value.ToString());
    }

    public override void OnNetworkDespawn()
    {
        replicatedState.OnValueChanged -= OnStateReplicated;
    }

    private void OnStateReplicated(FixedString32Bytes previous, FixedString32Bytes current)
    {
        if (!IsServer)
            Enter(current.ToString());
    }

    // The rig lives on an imported model child. Prefer an enabled Animator with a Controller: placeholder Animators without one spam errors.
    private Animator ResolveAnimator()
    {
        foreach (Animator candidate in GetComponentsInChildren<Animator>(true))
        {
            if (candidate.enabled && candidate.runtimeAnimatorController != null)
                return candidate;
        }
        return null;
    }

    public void PlayAnimation(string animationName)
    {
        held = animationName;
        Enter(animationName);
        Publish(animationName);
        if (IsServer && IsSpawned)
            GameLoop.Instance?.RecordReplayAnimation(gameObject, animationName, false);
    }

    public string HeldState => held;

    public void TriggerAnimation(string animationName, float delay = 1f)
    {
        Enter(animationName);
        Publish(animationName);
        if (IsServer && IsSpawned)
            GameLoop.Instance?.RecordReplayAnimation(gameObject, animationName, true);
        StartCoroutine(PlayAnimationWithDelay(held, delay));
    }

    // One client only: the dodge weave shown everywhere would tell the shooter which units were targeted.
    [ClientRpc]
    public void PlayPrivateAnimationClientRpc(FixedString32Bytes animationName, ClientRpcParams to = default)
    {
        Enter(animationName.ToString());
    }

    private void Publish(string animationName)
    {
        if (IsSpawned && IsServer)
            replicatedState.Value = new FixedString32Bytes(animationName);
    }

    private HitReactionDriver diveBody;
    private Movement movement;
    private Unit unit;
    private bool recovering;

    private void Update()
    {
        if (!recovering || diveBody == null)
            return;

        float progress = movement.DiveRecoveryProgress ?? unit.StunProgress ?? 1f;
        diveBody.SampleRecovery(Rig, progress);
    }

    private void Enter(string animationName)
    {
        if (animationName is "Dive" or "DiveRecovery")
            diveBody = HitBody.DriverFor(gameObject);
        recovering = animationName == "DiveRecovery";
        if (recovering)
        {
            movement ??= GetComponent<Movement>();
            unit ??= GetComponent<Unit>();
        }
        diveBody?.SetDiveState(animationName);
        EnterState(Rig, animationName);
    }

    // Works on any rig, including display copies that no longer carry this component.
    public static void EnterState(Animator rig, string animationName)
    {
        if (rig == null || string.IsNullOrEmpty(animationName))
            return;

        if (animationName == "Dive")
            animationName = "Aiming";

        if (Blend(rig, animationName, 0))
            return;

        if (!LegacyStates.TryGetValue(animationName, out (string Person, string Gun) legacy))
            return;

        Blend(rig, legacy.Person, 0);
        Blend(rig, legacy.Gun, GunLayer);
    }

    private static bool Blend(Animator rig, string state, int layer)
    {
        if (layer >= rig.layerCount || !rig.HasState(layer, Animator.StringToHash(state)))
            return false;

        rig.CrossFadeInFixedTime(state, BlendSeconds, layer);
        return true;
    }

    IEnumerator PlayAnimationWithDelay(string animationName, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (held == animationName)
            Enter(animationName);
    }
}
