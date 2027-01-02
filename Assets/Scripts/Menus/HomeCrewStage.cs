using System.Collections.Generic;
using UnityEngine;

public class HomeCrewStage : MonoBehaviour
{
    [SerializeField]
    private Camera stageCamera;

    [SerializeField]
    [Tooltip("Distance from the camera to the lineup, in world units.")]
    private float depth = 11f;

    [SerializeField]
    [Tooltip("Widest gap between neighbouring units at natural size.")]
    private float spacing = 2.9f;

    [SerializeField]
    [Tooltip("Gap one unit needs at natural size; the lineup scales to whatever gap the free area allows.")]
    private float minSpacing = 2f;

    [SerializeField]
    [Tooltip("Share of a free area the lineup may fill, on each axis.")]
    private float freeAreaFill = 0.97f;

    [SerializeField]
    [Tooltip("Tallest the lineup may stand, as a share of the screen's height.")]
    private float maxScreenHeight = 0.4f;

    [SerializeField]
    [Tooltip("Share of the free area's height kept under the feet for the front edge of the bases.")]
    private float baseInset = 0.08f;

    [SerializeField]
    [Tooltip("How far the outer units stand behind the inner ones.")]
    private float arcDepth = 0.9f;

    [SerializeField]
    [Tooltip("Degrees each unit turns toward the middle per seat away from it.")]
    private float inwardYaw = 9f;

    [SerializeField]
    private float idleBobHeight = 0.05f;

    [SerializeField]
    private float idleBobSpeed = 1.6f;

    [SerializeField]
    private float spinDegreesPerPixel = 0.6f;

    [SerializeField]
    [Tooltip("Fastest a released unit may keep turning, in degrees per second.")]
    private float maxSpinSpeed = 1080f;

    [SerializeField]
    [Tooltip("How quickly a released spin loses speed, per second.")]
    private float spinDamping = 2.2f;

    [SerializeField]
    [Tooltip("Seconds a unit holds its angle after it stops turning before it faces front again.")]
    private float spinReturnDelay = 0.5f;

    [SerializeField]
    [Tooltip("Smoothing time of the turn back to the front, in seconds.")]
    private float spinReturnTime = 0.35f;

    private const float SpinRestSpeed = 10f;

    private readonly List<Spin> spins = new();
    private readonly List<Transform> slots = new();
    private readonly List<float> groundOffsets = new();
    private readonly List<Bounds> figureBounds = new();
    private int[] shownCrew;
    private Vector2Int fittedScreen;
    private float fittedScale = 1f;
    private float naturalHeight;
    private Rect freeArea;
    private bool hasFreeArea;

    public int SlotCount => slots.Count;
    public Camera StageCamera => Camera;

    private Camera Camera => stageCamera != null ? stageCamera : Camera.main;

    public void Show(IReadOnlyList<int> crew, IReadOnlyList<UnitData> catalog)
    {
        if (crew == null || catalog == null || SameCrew(crew))
            return;

        Clear();
        shownCrew = new int[crew.Count];
        for (int slot = 0; slot < crew.Count; slot++)
        {
            shownCrew[slot] = crew[slot];
            UnitData data = crew[slot] >= 0 && crew[slot] < catalog.Count ? catalog[crew[slot]] : null;
            slots.Add(BuildSlot(slot, data));
            spins.Add(new Spin());
            groundOffsets.Add(0f);
            figureBounds.Add(default);
        }
        naturalHeight = 0f;
        foreach (Transform slot in slots)
            naturalHeight = Mathf.Max(naturalHeight, RendererBounds(slot).size.y);
        fittedScreen = Vector2Int.zero;
        Fit();
    }

    // Viewport rect has its origin bottom left: the area the screen's chrome leaves open.
    public void SetFreeArea(Rect viewport)
    {
        if (!(viewport.width > 0f && viewport.height > 0f))
            return;
        if (hasFreeArea && SameArea(freeArea, viewport))
            return;
        freeArea = viewport;
        hasFreeArea = true;
        Fit();
    }

    public void BeginSpin(int slot)
    {
        if (slot < 0 || slot >= spins.Count)
            return;
        spins[slot].Held = true;
        spins[slot].Velocity = 0f;
        spins[slot].RestTime = 0f;
    }

    // Dragging right turns the near side of the figure to the right.
    public void SpinBy(int slot, float deltaPixels)
    {
        if (slot < 0 || slot >= spins.Count)
            return;
        spins[slot].Yaw = Mathf.Repeat(spins[slot].Yaw - deltaPixels * spinDegreesPerPixel, 360f);
    }

    public void EndSpin(int slot, float pixelsPerSecond)
    {
        if (slot < 0 || slot >= spins.Count)
            return;
        spins[slot].Held = false;
        spins[slot].Velocity = Mathf.Clamp(-pixelsPerSecond * spinDegreesPerPixel, -maxSpinSpeed, maxSpinSpeed);
    }

    private void AdvanceSpin(Spin spin)
    {
        if (spin.Held)
            return;
        if (spin.RestTime >= spinReturnDelay)
        {
            spin.Yaw = Mathf.SmoothDampAngle(spin.Yaw, 0f, ref spin.Velocity, spinReturnTime);
            return;
        }
        if (Mathf.Abs(spin.Velocity) < SpinRestSpeed)
            spin.RestTime += Time.deltaTime;
        spin.Yaw = Mathf.Repeat(spin.Yaw + spin.Velocity * Time.deltaTime, 360f);
        spin.Velocity *= Mathf.Exp(-spinDamping * Time.deltaTime);
    }

    private sealed class Spin
    {
        public float Yaw;
        public float Velocity;
        public float RestTime;
        public bool Held;
    }

    private static bool SameArea(Rect a, Rect b) =>
        Mathf.Abs(a.xMin - b.xMin) < 0.002f
        && Mathf.Abs(a.yMin - b.yMin) < 0.002f
        && Mathf.Abs(a.width - b.width) < 0.002f
        && Mathf.Abs(a.height - b.height) < 0.002f;

    public void Clear()
    {
        foreach (Transform slot in slots)
        {
            if (slot == null)
                continue;
            if (Application.isPlaying)
                Destroy(slot.gameObject);
            else
                DestroyImmediate(slot.gameObject);
        }
        slots.Clear();
        spins.Clear();
        groundOffsets.Clear();
        figureBounds.Clear();
        shownCrew = null;
    }

    public bool TryGetFootPosition(int slot, out Vector3 world)
    {
        world = default;
        if (slot < 0 || slot >= slots.Count || slots[slot] == null)
            return false;
        world = slots[slot].position;
        return true;
    }

    public bool TryGetFigureBounds(int slot, out Bounds bounds)
    {
        bounds = default;
        if (slot < 0 || slot >= figureBounds.Count || figureBounds[slot].size == Vector3.zero)
            return false;
        bounds = figureBounds[slot];
        return true;
    }

    private bool SameCrew(IReadOnlyList<int> crew)
    {
        if (shownCrew == null || shownCrew.Length != crew.Count)
            return false;
        for (int slot = 0; slot < crew.Count; slot++)
        {
            if (shownCrew[slot] != crew[slot])
                return false;
        }
        return true;
    }

    private Transform BuildSlot(int slot, UnitData data)
    {
        GameObject holder = new($"Crew_{slot}_{(data != null ? data.unitName : "Empty")}");
        holder.transform.SetParent(transform, false);
        holder.SetActive(false);
        if (data != null && data.unitModel != null)
        {
            GameObject model = Instantiate(data.unitModel, holder.transform);
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            CharacterCarousel.StripForDisplay(model);
            holder.SetActive(true);
            UnitCosmetics.Apply(model, PlayerProfile.GetUnitLevel(data));
        }
        holder.SetActive(true);
        return holder.transform;
    }

    private void LateUpdate()
    {
        if (slots.Count == 0)
            return;

        if (fittedScreen.x != Screen.width || fittedScreen.y != Screen.height)
            Fit();

        for (int slot = 0; slot < slots.Count; slot++)
        {
            if (slots[slot] == null || slots[slot].childCount == 0)
                continue;
            float bob = Mathf.Sin(Time.time * idleBobSpeed + slot * 1.3f) * idleBobHeight;
            AdvanceSpin(spins[slot]);
            slots[slot].GetChild(0).SetLocalPositionAndRotation(
                new Vector3(0f, groundOffsets[slot] + bob, 0f),
                Quaternion.Euler(0f, spins[slot].Yaw, 0f)
            );
        }
    }

    private void Fit()
    {
        Camera cam = Camera;
        if (cam == null || slots.Count == 0 || !hasFreeArea)
            return;

        fittedScreen = new Vector2Int(Screen.width, Screen.height);
        float viewHeight = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float viewWidth = viewHeight * cam.aspect;
        float fitSpacing = viewWidth * freeArea.width * freeAreaFill / slots.Count;
        fittedScale = fitSpacing / minSpacing;
        float standingHeight = Mathf.Min(freeArea.height * freeAreaFill, maxScreenHeight);
        if (naturalHeight > 0f)
            fittedScale = Mathf.Min(fittedScale, viewHeight * standingHeight / naturalHeight);
        fitSpacing = Mathf.Min(fitSpacing, spacing * fittedScale);

        float usedHeight = naturalHeight * fittedScale / viewHeight;
        float feet = freeArea.yMin + Mathf.Max(freeArea.height * baseInset, (freeArea.height - usedHeight) * 0.5f);
        Vector3 anchor = cam.ViewportToWorldPoint(new Vector3(freeArea.center.x, feet, depth));
        Vector3 right = cam.transform.right;
        Vector3 away = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
        float middle = (slots.Count - 1) * 0.5f;

        for (int slot = 0; slot < slots.Count; slot++)
        {
            Transform holder = slots[slot];
            if (holder == null)
                continue;
            float offset = slot - middle;
            float lateral = middle > 0f ? Mathf.Abs(offset) / middle : 0f;
            holder.position =
                anchor + right * (offset * fitSpacing) + away * (lateral * lateral * arcDepth * fittedScale);
            holder.rotation =
                Quaternion.LookRotation(-away, Vector3.up) * Quaternion.Euler(0f, offset * inwardYaw, 0f);
            holder.localScale = Vector3.one * fittedScale;
            groundOffsets[slot] = GroundOffset(holder);
            if (holder.childCount > 0)
                holder.GetChild(0).localPosition = new Vector3(0f, groundOffsets[slot], 0f);
            figureBounds[slot] = RendererBounds(holder);
        }
    }

    private static Bounds RendererBounds(Transform holder)
    {
        Bounds bounds = default;
        bool found = false;
        foreach (Renderer renderer in holder.GetComponentsInChildren<Renderer>(false))
        {
            if (!renderer.enabled || renderer is ParticleSystemRenderer)
                continue;
            if (found)
                bounds.Encapsulate(renderer.bounds);
            else
                bounds = renderer.bounds;
            found = true;
        }
        return bounds;
    }

    private static float GroundOffset(Transform holder)
    {
        if (holder.childCount == 0)
            return 0f;

        Transform model = holder.GetChild(0);
        model.localPosition = Vector3.zero;
        float lowest = float.MaxValue;
        bool found = false;
        Mesh baked = null;
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(false))
        {
            if (!renderer.enabled)
                continue;
            Mesh mesh;
            if (renderer is SkinnedMeshRenderer skinned)
            {
                baked ??= new Mesh();
                skinned.BakeMesh(baked, true);
                mesh = baked;
            }
            else
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                mesh = filter != null ? filter.sharedMesh : null;
            }
            if (mesh == null)
                continue;
            if (!mesh.isReadable)
            {
                lowest = Mathf.Min(lowest, renderer.bounds.min.y);
                found = true;
                continue;
            }
            Matrix4x4 toWorld = renderer.transform.localToWorldMatrix;
            foreach (Vector3 vertex in mesh.vertices)
            {
                float y = toWorld.MultiplyPoint3x4(vertex).y;
                if (y < lowest)
                {
                    lowest = y;
                    found = true;
                }
            }
        }
        if (baked != null)
        {
            if (Application.isPlaying)
                Destroy(baked);
            else
                DestroyImmediate(baked);
        }
        if (!found)
            return 0f;
        return (holder.position.y - lowest) / Mathf.Max(holder.lossyScale.y, 0.0001f);
    }

    private void OnDestroy()
    {
        Clear();
    }
}
