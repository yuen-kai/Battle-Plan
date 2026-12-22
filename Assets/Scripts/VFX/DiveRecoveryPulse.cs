using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Local-only; driven from the replicated DiveRecoveryState so a peer revealed midway joins at the right rate.
// Only _BaseColor is driven: it round-trips exactly through property blocks, where _EmissionColor does not.
public sealed class DiveRecoveryPulse : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    private static readonly Color RecoveryColor = new(1f, 0.52f, 0.12f, 1f);

    private const float DownPulsesPerSecond = 1.3f;
    private const float RecoveredPulsesPerSecond = 3.6f;

    private const float PeakTint = 0.72f;

    // Per material slot: a block set on the whole renderer would flatten every submesh to the first material's colour.
    private readonly struct BodySlot
    {
        public readonly Renderer Renderer;
        public readonly int MaterialIndex;
        public readonly Color BaseColor;

        public BodySlot(Renderer renderer, int materialIndex, Material material)
        {
            Renderer = renderer;
            MaterialIndex = materialIndex;
            BaseColor =
                material != null && material.HasProperty(BaseColorId)
                    ? material.GetColor(BaseColorId)
                    : Color.white;
        }
    }

    private BodySlot[] bodySlots;
    private MaterialPropertyBlock propertyBlock;
    private DiveRecoveryState recovery;
    private float phase;

    public bool IsPulsing => recovery.Active;

    public static DiveRecoveryPulse Attach(GameObject unit)
    {
        if (unit == null)
            return null;
        if (!unit.TryGetComponent(out DiveRecoveryPulse pulse))
            pulse = unit.AddComponent<DiveRecoveryPulse>();
        return pulse;
    }

    public void SetRecovery(DiveRecoveryState state)
    {
        bool wasPulsing = recovery.Active;
        recovery = state;

        if (!state.Active)
        {
            if (wasPulsing)
                Clear();
            return;
        }

        if (!wasPulsing)
        {
            phase = 0.5f;
        }

        EnsureBodyRenderers();
        Draw();
    }

    private void Update()
    {
        if (!recovery.Active)
            return;

        phase += Time.deltaTime * Mathf.Lerp(
            DownPulsesPerSecond,
            RecoveredPulsesPerSecond,
            ResolveProgress()
        );
        Draw();
    }

    private void OnDisable()
    {
        recovery = default;
        Clear();
    }

    private float ResolveProgress()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null ? recovery.ProgressAt(manager.ServerTime.Time) : 0f;
    }

    private void Draw()
    {
        if (bodySlots == null)
            return;

        float tint = PeakTint * (0.5f - 0.5f * Mathf.Cos(phase * 2f * Mathf.PI));

        foreach (BodySlot slot in bodySlots)
        {
            if (slot.Renderer == null)
                continue;

            slot.Renderer.GetPropertyBlock(propertyBlock, slot.MaterialIndex);
            propertyBlock.SetColor(BaseColorId, Color.Lerp(slot.BaseColor, RecoveryColor, tint));
            slot.Renderer.SetPropertyBlock(propertyBlock, slot.MaterialIndex);
        }
    }

    private void Clear()
    {
        if (bodySlots == null)
            return;

        foreach (BodySlot slot in bodySlots)
        {
            if (slot.Renderer != null)
                slot.Renderer.SetPropertyBlock(null, slot.MaterialIndex);
        }
    }

    private void EnsureBodyRenderers()
    {
        if (bodySlots != null)
            return;

        List<BodySlot> slots = new();
        foreach (Renderer candidate in GetComponentsInChildren<Renderer>(includeInactive: true))
        {
            if (!IsCharacterRenderer(candidate))
                continue;

            Material[] materials = candidate.sharedMaterials;
            for (int index = 0; index < materials.Length; index++)
                slots.Add(new BodySlot(candidate, index, materials[index]));
        }

        bodySlots = slots.ToArray();
        propertyBlock ??= new MaterialPropertyBlock();
    }

    // Excludes BattlePlan/ effect renderers, which drive their own property blocks that clearing the tint would wipe.
    public static bool IsCharacterRenderer(Renderer candidate)
    {
        if (candidate == null || candidate is LineRenderer)
            return false;

        Material material = candidate.sharedMaterial;
        if (material == null || material.shader == null)
            return false;

        return !material.shader.name.StartsWith(
            "BattlePlan/",
            System.StringComparison.Ordinal
        );
    }
}
