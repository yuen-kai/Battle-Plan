using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Writes colour only, through MaterialPropertyBlocks on the model's renderers, so shared materials stay untouched.
// Never raises a surface above its rest peak: the crew's paint already sits at the bloom threshold.
public class HitFlash : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    // Materials whose brightest channel is below this are structure (outline, rim, gun) and are never written.
    const float StructureValue = 0.5f;

    // Absolute seconds, not fractions of the flash.
    const float SearSeconds = 0.05f;
    const float CoolSeconds = 0.07f;
    const float ReleaseSeconds = 0.1f;

    static readonly Color EmberColor = new(1f, 0.26f, 0.055f, 1f);

    static readonly Color BruiseColor = new(0.2f, 0.09f, 0.1f, 1f);

    static readonly Color StampColor = new(1f, 0.965f, 0.878f, 1f);

    const float BruiseBlend = 0.12f;

    const float BruiseGain = 0.86f;

    [Tooltip("Albedo gain at the hottest frame, before each slot's own ceiling clamps it.")]
    public float flashIntensity = 2.6f;

    // Per material slot: a block on the whole renderer would flatten every submesh to one colour.
    readonly struct BodySlot
    {
        public readonly Renderer Renderer;
        public readonly int MaterialIndex;
        public readonly Color BaseColor;
        public readonly Color BaseEmission;

        // The slot's rest peak: the one gain guaranteed not to bloom.
        public readonly float Ceiling;

        public readonly bool Surface;

        public BodySlot(Renderer bodyRenderer, int materialIndex, Material material)
        {
            Renderer = bodyRenderer;
            MaterialIndex = materialIndex;
            BaseColor =
                material != null && material.HasProperty(BaseColorId)
                    ? material.GetColor(BaseColorId)
                    : Color.white;
            BaseEmission =
                material != null && material.HasProperty(EmissionColorId)
                    ? material.GetColor(EmissionColorId)
                    : Color.black;
            Ceiling = Mathf.Max(BaseColor.r, Mathf.Max(BaseColor.g, BaseColor.b));
            Surface = Ceiling >= StructureValue;
        }
    }

    BodySlot[] slots;
    MaterialPropertyBlock propertyBlock;
    Coroutine flashRoutine;
    float damageForce;
    bool damageRamp;
    bool tinted;

    void Awake()
    {
        List<Transform> parts = new();
        List<Renderer> found = new();
        HitBody.Collect(transform, parts, found);

        if (found.Count == 0)
        {
            // Not a unit: fall back to character renderers.
            foreach (Renderer candidate in GetComponentsInChildren<Renderer>(includeInactive: false))
            {
                if (DiveRecoveryPulse.IsCharacterRenderer(candidate))
                    found.Add(candidate);
            }
        }

        List<BodySlot> built = new();
        foreach (Renderer bodyRenderer in found)
        {
            Material[] materials = bodyRenderer.sharedMaterials;
            for (int index = 0; index < materials.Length; index++)
                built.Add(new BodySlot(bodyRenderer, index, materials[index]));
        }

        slots = built.ToArray();
        propertyBlock = new MaterialPropertyBlock();
    }

    public static void FlashTarget(
        GameObject target,
        float duration = 0.12f,
        float intensityMultiplier = 1f
    )
    {
        if (target == null || !target.activeInHierarchy)
            return;
        if (!target.TryGetComponent(out HitFlash hitFlash))
            hitFlash = target.AddComponent<HitFlash>();
        hitFlash.Flash(duration, intensityMultiplier);
    }

    // force: damage as a fraction of maximum health.
    public static void FlashDamage(GameObject target, float force)
    {
        force = Mathf.Clamp01(force);
        if (target == null || !target.activeInHierarchy)
            return;
        if (!target.TryGetComponent(out HitFlash hitFlash))
            hitFlash = target.AddComponent<HitFlash>();
        hitFlash.damageForce = force;
        hitFlash.Begin(0.24f + 0.18f * force, 1f, damage: true);
    }

    public void Flash(float duration = 0.12f, float intensityMultiplier = 1f)
    {
        if (damageRamp && flashRoutine != null)
            return;
        Begin(duration, intensityMultiplier, damage: false);
    }

    void Begin(float duration, float intensityMultiplier, bool damage)
    {
        if (!isActiveAndEnabled || slots == null)
            return;

        if (flashRoutine != null)
            StopCoroutine(flashRoutine);
        damageRamp = damage;
        flashRoutine = StartCoroutine(
            FlashRoutine(Mathf.Max(0.02f, duration), Mathf.Max(0f, intensityMultiplier))
        );
    }

    IEnumerator FlashRoutine(float duration, float intensityMultiplier)
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            Apply(elapsed, duration, intensityMultiplier);
            elapsed += Time.deltaTime;
            yield return null;
        }
        ClearFlash();
        damageRamp = false;
        flashRoutine = null;
    }

    void Apply(float elapsed, float duration, float intensityMultiplier)
    {
        Color hue;
        float gain;
        float blend;

        if (!damageRamp)
        {
            hue = StampColor;
            float progress = Mathf.Clamp01(elapsed / duration);
            gain = Mathf.Lerp(flashIntensity * intensityMultiplier, 1f, progress * progress);
            blend = Mathf.Lerp(0.72f, 0f, progress);
        }
        else
        {
            float searBlend = 0.06f + 0.28f * damageForce;
            float coolEnd = SearSeconds + CoolSeconds;
            float holdEnd = Mathf.Max(coolEnd + 0.03f, duration - ReleaseSeconds);

            if (elapsed < SearSeconds)
            {
                hue = EmberColor;
                blend = searBlend;
                gain = 1f - 0.02f * Mathf.Clamp01(elapsed / SearSeconds);
            }
            else if (elapsed < coolEnd)
            {
                float cooling = Mathf.Pow((elapsed - SearSeconds) / CoolSeconds, 0.8f);
                hue = Color.Lerp(EmberColor, BruiseColor, cooling);
                blend = Mathf.Lerp(searBlend, BruiseBlend, cooling);
                gain = Mathf.Lerp(0.98f, BruiseGain, cooling);
            }
            else if (elapsed < holdEnd)
            {
                float held = Mathf.InverseLerp(coolEnd, holdEnd, elapsed);
                hue = BruiseColor;
                blend = BruiseBlend;
                gain = BruiseGain + 0.035f * held * held;
            }
            else
            {
                float releasing = Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Clamp01((elapsed - holdEnd) / Mathf.Max(0.0001f, duration - holdEnd))
                );
                hue = BruiseColor;
                blend = BruiseBlend * (1f - releasing);
                gain = Mathf.Lerp(BruiseGain + 0.035f, 1f, releasing);
            }
        }

        foreach (BodySlot slot in slots)
        {
            if (slot.Renderer == null || !slot.Surface)
                continue;

            Color tint = Color.Lerp(slot.BaseColor, hue, blend) * gain;
            float peak = Mathf.Max(tint.r, Mathf.Max(tint.g, tint.b));
            if (peak > slot.Ceiling)
                tint *= slot.Ceiling / peak;
            tint.a = slot.BaseColor.a;

            // Emission only ever scales down; it could otherwise push a capped albedo over the bloom knee.
            slot.Renderer.GetPropertyBlock(propertyBlock, slot.MaterialIndex);
            propertyBlock.SetColor(BaseColorId, tint);
            propertyBlock.SetColor(EmissionColorId, slot.BaseEmission * Mathf.Min(1f, gain));
            slot.Renderer.SetPropertyBlock(propertyBlock, slot.MaterialIndex);
        }
        tinted = true;
    }

    void OnDisable()
    {
        if (flashRoutine != null)
        {
            StopCoroutine(flashRoutine);
            flashRoutine = null;
        }
        damageRamp = false;
        ClearFlash();
    }

    void ClearFlash()
    {
        if (!tinted || slots == null)
            return;
        tinted = false;
        foreach (BodySlot slot in slots)
        {
            if (slot.Renderer != null && slot.Surface)
                slot.Renderer.SetPropertyBlock(null, slot.MaterialIndex);
        }
    }
}
