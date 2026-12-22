using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Driven from the replicated StunState so a peer that fog reveals mid-stun joins at the right point. Drawn on
// the body renderers because the floor under a unit is covered by its base plate.
public sealed class StunPulse : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    private static readonly Color StunColor = new(0.62f, 0.22f, 1f, 1f);

    private const float StartPulsesPerSecond = 4f;
    private const float EndPulsesPerSecond = 9f;

    private const float PeakTint = 0.72f;

    // The body mesh carries several materials and a renderer-wide block would flatten every submesh, so each
    // slot is tinted from and restored to its own.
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
    private StunState stun;
    private float phase;

    public bool IsPulsing => stun.Active;

    public static StunPulse Attach(GameObject unit)
    {
        if (unit == null)
            return null;
        if (!unit.TryGetComponent(out StunPulse pulse))
            pulse = unit.AddComponent<StunPulse>();
        return pulse;
    }

    public void SetStun(StunState state)
    {
        bool wasPulsing = stun.Active;
        stun = state;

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
        if (!stun.Active)
            return;

        phase += Time.deltaTime * Mathf.Lerp(StartPulsesPerSecond, EndPulsesPerSecond, ResolveProgress());
        Draw();
    }

    private void OnDisable()
    {
        stun = default;
        Clear();
    }

    private float ResolveProgress()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null ? stun.ProgressAt(manager.ServerTime.Time) : 0f;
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
            propertyBlock.SetColor(BaseColorId, Color.Lerp(slot.BaseColor, StunColor, tint));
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
            if (!DiveRecoveryPulse.IsCharacterRenderer(candidate))
                continue;

            Material[] materials = candidate.sharedMaterials;
            for (int index = 0; index < materials.Length; index++)
                slots.Add(new BodySlot(candidate, index, materials[index]));
        }

        bodySlots = slots.ToArray();
        propertyBlock ??= new MaterialPropertyBlock();
    }
}
