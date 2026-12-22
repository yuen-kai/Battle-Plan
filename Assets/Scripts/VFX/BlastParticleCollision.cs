using UnityEngine;

// Unity's built-in particle material is shared engine-wide, so it cannot take blast-shadow clipping; shields stop these bursts physically instead.
// Collides with shield layers only: adding the deck or walls would change every burst, not just shielded ones.
[RequireComponent(typeof(ParticleSystem))]
public sealed class BlastParticleCollision : MonoBehaviour
{
    [SerializeField]
    private float dampen = 0.68f;

    [SerializeField]
    private float bounce = 0.22f;

    [SerializeField]
    private float lifetimeLoss = 0.35f;

    private void Awake()
    {
        ParticleSystem.CollisionModule collision = GetComponent<ParticleSystem>().collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.collidesWith = BlastShadow.ShieldMask;
        collision.dampen = dampen;
        collision.bounce = bounce;
        collision.lifetimeLoss = lifetimeLoss;
    }
}
