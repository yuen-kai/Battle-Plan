using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The saved crew standing on the home screen. Models are built the way
/// <see cref="CharacterCarousel"/> builds them — instanced in a deactivated holder and stripped of
/// behaviour — then laid out in a shallow arc that is refit whenever the window changes shape.
/// A screen that covers parts of the stage hands over the viewport rectangle it leaves open, and
/// the lineup is fitted inside that instead of around the fixed anchor.
/// </summary>
public class HomeCrewStage : MonoBehaviour
{
    [SerializeField]
    private Camera stageCamera;

    [SerializeField]
    [Tooltip("Where the middle of the lineup's feet sits on screen, in viewport coordinates.")]
    private Vector2 viewportAnchor = new(0.56f, 0.27f);

    [SerializeField]
    [Tooltip("Distance from the camera to the lineup, in world units.")]
    private float depth = 11f;

    [SerializeField]
    [Tooltip("Gap between neighbouring units when the window is wide enough.")]
    private float spacing = 2.9f;

    [SerializeField]
    [Tooltip("Share of the window's width the lineup may take before it shrinks.")]
    private float maxViewportWidth = 0.62f;

    [SerializeField]
    [Tooltip("Tightest gap between neighbours inside a free area before the lineup shrinks instead.")]
    private float minSpacing = 1.7f;

    [SerializeField]
    [Tooltip("Share of a free area the lineup may fill, on each axis.")]
    private float freeAreaFill = 0.9f;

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
            groundOffsets.Add(0f);
            figureBounds.Add(default);
        }
        naturalHeight = 0f;
        foreach (Transform slot in slots)
            naturalHeight = Mathf.Max(naturalHeight, RendererBounds(slot).size.y);
        fittedScreen = Vector2Int.zero;
        Fit();
    }

    /// <summary>
    /// Fits the lineup inside a viewport rectangle (origin bottom left) the screen's chrome leaves
    /// open: feet on its lower edge, centred across it, shrunk until the tallest unit fits under its
    /// upper edge.
    /// </summary>
    public void SetFreeArea(Rect viewport)
    {
        if (viewport.width <= 0f || viewport.height <= 0f)
            return;
        if (hasFreeArea && SameArea(freeArea, viewport))
            return;
        freeArea = viewport;
        hasFreeArea = true;
        Fit();
    }

    public void ClearFreeArea()
    {
        if (!hasFreeArea)
            return;
        hasFreeArea = false;
        Fit();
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
        groundOffsets.Clear();
        figureBounds.Clear();
        shownCrew = null;
    }

    /// <summary>The point under a unit's feet, for pinning its name plate.</summary>
    public bool TryGetFootPosition(int slot, out Vector3 world)
    {
        world = default;
        if (slot < 0 || slot >= slots.Count || slots[slot] == null)
            return false;
        world = slots[slot].position;
        return true;
    }

    /// <summary>The world-space box around a standing unit, for sizing its tap area.</summary>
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
            slots[slot].GetChild(0).localPosition = new Vector3(0f, groundOffsets[slot] + bob, 0f);
        }
    }

    private void Fit()
    {
        Camera cam = Camera;
        if (cam == null || slots.Count == 0)
            return;

        fittedScreen = new Vector2Int(Screen.width, Screen.height);
        float viewHeight = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float viewWidth = viewHeight * cam.aspect;
        float fitSpacing;
        Vector2 anchorPoint;
        if (hasFreeArea)
        {
            fitSpacing = Mathf.Min(spacing, viewWidth * freeArea.width * freeAreaFill / slots.Count);
            fittedScale = Mathf.Clamp01(fitSpacing / Mathf.Min(minSpacing, spacing));
            if (naturalHeight > 0f)
                fittedScale = Mathf.Min(fittedScale, viewHeight * freeArea.height * freeAreaFill / naturalHeight);
            fitSpacing = Mathf.Min(fitSpacing, spacing * fittedScale);
            anchorPoint = new Vector2(freeArea.center.x, freeArea.yMin);
        }
        else
        {
            fitSpacing = Mathf.Min(spacing, viewWidth * maxViewportWidth / slots.Count);
            fittedScale = Mathf.Clamp01(fitSpacing / spacing);
            anchorPoint = viewportAnchor;
        }

        Vector3 anchor = cam.ViewportToWorldPoint(new Vector3(anchorPoint.x, anchorPoint.y, depth));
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
            if (!renderer.enabled)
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
