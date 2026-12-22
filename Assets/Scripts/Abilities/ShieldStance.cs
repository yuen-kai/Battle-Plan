using System.Collections;
using Unity.Netcode;
using UnityEngine;

// While raised, the shield is pinned in world space where it was raised and no longer follows the caster. It stays parented so its footprint keeps the caster's scale.
public class ShieldStance : Ability
{
    public const float AbilityDurationSeconds = ShieldRush.AbilityDurationSeconds;

    private Transform shieldTransform;
    private bool shieldFootprintExpanded;
    private Vector3 loweredLocalPosition;
    private Quaternion loweredLocalRotation;
    private bool capturedLoweredTransform;

    // NetworkVariables rather than ClientRpc so shield state survives fog NetworkHide/NetworkShow.
    private NetworkVariable<bool> shieldActive = new(false);
    private NetworkVariable<Vector2Int> shieldDirection = new(Vector2Int.zero);
    private NetworkVariable<Vector3> shieldAnchor = new(Vector3.zero);

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        shieldTransform = transform.Find("Shield");
        CaptureLoweredTransform();
        EnsureExpandedShieldFootprint();
        shieldActive.OnValueChanged += OnShieldStateChanged;
        shieldDirection.OnValueChanged += OnShieldStateChanged;
        shieldAnchor.OnValueChanged += OnShieldStateChanged;
        ApplyShieldState(shieldActive.Value);
    }

    public override void OnNetworkDespawn()
    {
        shieldActive.OnValueChanged -= OnShieldStateChanged;
        shieldDirection.OnValueChanged -= OnShieldStateChanged;
        shieldAnchor.OnValueChanged -= OnShieldStateChanged;
        base.OnNetworkDespawn();
    }

    public override void ResetForRespawn()
    {
        base.ResetForRespawn();
        if (IsServer)
            shieldActive.Value = false;
        ApplyShieldState(false);
    }

    public override IEnumerator ExecuteAbility(Vector3 abilitySquare, float AreaRadius = 0)
    {
        if (!IsServer)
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
            // Unreachable with a sanitized plan; fall back to the current facing.
            direction = NearestCardinal(transform.forward);
            Debug.LogWarning(
                $"[ShieldStance] {name} could not resolve a shield direction from {abilitySquare} "
                    + $"(caster at {casterCell}); falling back to its current facing {direction}. "
                    + "Check this unit's UnitData has selectAbilityDirection and abilityFixedDistance set."
            );
        }

        Vector3 raisedCell = GridSystem.GetNearestGridCell(gameObject);
        shieldAnchor.Value = new Vector3(raisedCell.x, transform.position.y, raisedCell.z);
        shieldDirection.Value = direction;
        shieldActive.Value = true;
        yield return new WaitForSeconds(AbilityDurationSeconds);
        shieldActive.Value = false;
    }

    private void OnShieldStateChanged<T>(T previousValue, T newValue)
    {
        ApplyShieldState(shieldActive.Value);
    }

    private void ApplyShieldState(bool active)
    {
        if (shieldTransform == null)
            shieldTransform = transform.Find("Shield");
        CaptureLoweredTransform();
        EnsureExpandedShieldFootprint();
        if (shieldTransform == null)
            return;

        Unit identity = GetComponent<Unit>();
        ShieldRush.TryApplyCollisionLayer(shieldTransform, identity != null ? identity.TeamIndex : -1);

        PoseShield(
            shieldTransform,
            loweredLocalPosition,
            loweredLocalRotation,
            shieldDirection.Value,
            active,
            shieldAnchor.Value
        );
    }

    public bool IsShieldRaised => shieldActive.Value;
    public Vector2Int ShieldDirection => shieldDirection.Value;
    public Vector3 ShieldAnchor => shieldAnchor.Value;

    // Works on the live caster or a replay copy. anchor is the caster's world position on the cell where the shield went up.
    public static void PoseShield(
        Transform shieldTransform,
        Vector3 loweredLocalPosition,
        Quaternion loweredLocalRotation,
        Vector2Int direction,
        bool active,
        Vector3 anchor
    )
    {
        if (shieldTransform == null)
            return;

        if (active && direction != Vector2Int.zero)
        {
            // The lock lives on the shield: Ability disables this component on non-server peers, so clients would never run it here.
            FixedWorldFacing facing = shieldTransform.GetComponent<FixedWorldFacing>();
            if (facing == null)
                facing = shieldTransform.gameObject.AddComponent<FixedWorldFacing>();

            Vector3 worldDirection = new(direction.x, 0f, direction.y);
            facing.worldForward = worldDirection;
            facing.pinsWorldPosition = true;
            facing.worldPosition = anchor
                + Quaternion.LookRotation(worldDirection, Vector3.up)
                    * ScaledLoweredOffset(shieldTransform, loweredLocalPosition);
            facing.Apply();
        }
        else
        {
            FixedWorldFacing facing = shieldTransform.GetComponent<FixedWorldFacing>();
            if (facing != null)
                facing.pinsWorldPosition = false;
            shieldTransform.localRotation = loweredLocalRotation;
            shieldTransform.localPosition = loweredLocalPosition;
        }

        shieldTransform.gameObject.SetActive(active);
    }

    // Works on every peer: the lowered transform and footprint expansion are captured at spawn, before this component disables itself off the server.
    public bool TryGetRaisedSlab(Vector3 abilitySquare, out RaisedSlab slab)
    {
        slab = default;
        if (shieldTransform == null)
            shieldTransform = transform.Find("Shield");
        CaptureLoweredTransform();
        EnsureExpandedShieldFootprint();
        if (shieldTransform == null || shieldTransform.parent == null)
            return false;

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
            return false;
        }

        Mesh mesh = shieldTransform.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh == null)
            return false;

        Quaternion rotation = Quaternion.LookRotation(
            new Vector3(direction.x, 0f, direction.y),
            Vector3.up
        );
        slab = new RaisedSlab(
            mesh,
            shieldTransform.parent.position + rotation * ScaledLoweredOffset(shieldTransform, loweredLocalPosition),
            rotation,
            Vector3.Scale(shieldTransform.parent.lossyScale, shieldTransform.localScale)
        );
        return true;
    }

    public readonly struct RaisedSlab
    {
        public readonly Mesh Mesh;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly Vector3 Scale;

        public RaisedSlab(Mesh mesh, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Mesh = mesh;
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }
    }

    private static Vector3 ScaledLoweredOffset(Transform shieldTransform, Vector3 loweredLocalPosition)
    {
        Vector3 parentScale = shieldTransform.parent != null
            ? shieldTransform.parent.lossyScale
            : Vector3.one;
        return new Vector3(
            loweredLocalPosition.x * parentScale.x,
            loweredLocalPosition.y * parentScale.y,
            loweredLocalPosition.z * parentScale.z
        );
    }

    private static Vector2Int NearestCardinal(Vector3 worldForward)
    {
        if (Mathf.Abs(worldForward.x) > Mathf.Abs(worldForward.z))
            return worldForward.x >= 0f ? Vector2Int.right : Vector2Int.left;
        return worldForward.z >= 0f ? Vector2Int.up : Vector2Int.down;
    }

    private void CaptureLoweredTransform()
    {
        if (capturedLoweredTransform || shieldTransform == null)
            return;
        loweredLocalPosition = shieldTransform.localPosition;
        loweredLocalRotation = shieldTransform.localRotation;
        capturedLoweredTransform = true;
    }

    private void EnsureExpandedShieldFootprint()
    {
        if (!shieldFootprintExpanded && ShieldRush.TryExpandShieldFootprint(shieldTransform))
            shieldFootprintExpanded = true;
        ShieldMesh.Apply(shieldTransform);
    }
}
