using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

// Purely local and visual. Call on every peer when damage is applied.
public static class DamagePopup
{
    // Callers pass the networked root (y 0) or a point over the head; both resolve to this body centre.
    private const float BodyCentreHeight = 0.9f;

    // Only worldPosition's ground column is used.
    public static void Spawn(
        Vector3 worldPosition,
        float amount,
        DamageTone tone = DamageTone.Normal,
        bool crit = false
    )
    {
        if (amount <= 0f)
            return;

        Vector3 anchoredAt = new(worldPosition.x, BodyCentreHeight, worldPosition.z);

        GameObject root = new("DamageNumber");
        root.transform.position = anchoredAt;
        root.AddComponent<DamagePopupLabel>().Build(anchoredAt, amount, tone, crit);
    }
}

// World space so render-texture cameras see it; faces the camera plane and climbs along the camera's up axis.
public sealed class DamagePopupLabel : MonoBehaviour
{
    // Build the OswaldCaps-Bold TMP font asset into a Resources folder at this path; until then the fallback is used.
    private const string FontResourcePath = "Fonts/OswaldCaps-Bold SDF";

    // Ships inside TextMeshPro's own resources, so it always resolves.
    private const string FallbackFontResourcePath = "Fonts & Materials/LiberationSans SDF";

    // TMP lays out world-space glyphs at 0.1 units per point. Only an opening guess; the size is corrected against the produced glyphs.
    private const float WorldUnitsPerPoint = 0.1f;
    private const float CapHeightPerEm = 0.69f;

    private const float TargetDigitAdvancePerCap = 0.7f;
    private const float MinCondense = 0.8f;
    private const float DefaultCondense = 0.86f;

    // Tracking, carried in ems so it survives a face with a different design size.
    private const float TightenEm = -0.0407f;
    private const float DefaultTighten = -3.5f;

    // Face dilate stays at zero: it shares the outline's divisor, so raising it thins the stroke.
    private const float OutlineWidth = 0.64f;

    private const float ShadowOffset = 0.22f;
    private const float ShadowDilate = 0.62f;
    private const float ShadowAlpha = 0.95f;

    // How far the stroke and shadow reach past the glyph box, in cap heights. Only the frame clamp uses this.
    private const float StrokeReachPerCap = 0.08f;

    // Lifts along the view axis, not up the screen, so it clears the unit's bulk without moving on screen.
    private const float CameraLead = 1.25f;

    // Frame kept clear outside the number's own half-extent, as a fraction of the viewport.
    private const float ViewportMargin = 0.014f;

    private const float Life = 0.4f;
    private const float GrowSeconds = 0.06f;
    private const float SettleSeconds = 0.06f;
    private const float OvershootScale = 1.3f;
    private const float RestScale = 0.94f;
    private const float FadeSeconds = 0.11f;

    private const float RiseEase = 0.65f;

    private const float RollDegrees = 5f;
    private const float RollSeconds = 0.14f;

    private const float ShakeSeconds = 0.13f;
    private const float ShakeCyclesPerSecond = 18f;
    private const float ShakeOffset = 0.06f;

    private const float BoardPitchDegrees = 73f;

    // Renders after the ability's transparents so settling smoke never covers it.
    private const int DigitQueue = 3404;

    private static readonly Color StrokeInk = Rgb(7, 6, 4);
    private static readonly Color ShadowInk = Rgb(3, 2, 2);

    private static readonly int FaceColorId = Shader.PropertyToID("_FaceColor");
    private static readonly int FaceDilateId = Shader.PropertyToID("_FaceDilate");
    private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");
    private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");
    private static readonly int OutlineSoftnessId = Shader.PropertyToID("_OutlineSoftness");
    private static readonly int UnderlayColorId = Shader.PropertyToID("_UnderlayColor");
    private static readonly int UnderlayOffsetXId = Shader.PropertyToID("_UnderlayOffsetX");
    private static readonly int UnderlayOffsetYId = Shader.PropertyToID("_UnderlayOffsetY");
    private static readonly int UnderlayDilateId = Shader.PropertyToID("_UnderlayDilate");
    private static readonly int UnderlaySoftnessId = Shader.PropertyToID("_UnderlaySoftness");

    private sealed class Tone
    {
        /// <summary>Digit cap height as a fraction of a board cell.</summary>
        public float CapCells;

        // Travel along the camera's up axis over the whole life, in world cells.
        public float RiseCells;

        public float ShakeDegrees;

        // TMP's face colour is not HDR, so it is gamma-corrected on the way in: a drive of d arrives as d^2.2.
        public float Drive;

        public Color FillTop;
        public Color FillBottom;
    }

    private static readonly Tone NormalLook = new()
    {
        CapCells = 0.24f,
        RiseCells = 0.64f,
        ShakeDegrees = 0f,
        Drive = 1.4f,
        FillTop = Rgb(255, 234, 58),
        FillBottom = Rgb(255, 212, 14),
    };

    private static readonly Tone HeavyLook = new()
    {
        CapCells = 0.28f,
        RiseCells = 0.7f,
        ShakeDegrees = 0f,
        Drive = 1.48f,
        FillTop = Rgb(255, 248, 36),
        FillBottom = Rgb(255, 230, 2),
    };

    private static readonly Tone CriticalLook = new()
    {
        CapCells = 0.32f,
        RiseCells = 0.76f,
        ShakeDegrees = 5.5f,
        Drive = 1.56f,
        FillTop = Rgb(255, 255, 16),
        FillBottom = Rgb(255, 245, 0),
    };

    private const float CritDrive = 1.9f;

    private const float CritShakeDegrees = 5.5f;

    private static readonly Color CritFillTop = Rgb(255, 92, 66);
    private static readonly Color CritFillBottom = Rgb(255, 44, 30);

    private static TMP_FontAsset resolvedFont;
    private static Camera[] cameraScratch = new Camera[4];

    private TextMeshPro label;
    private Material faceMaterial;
    private Camera viewCamera;
    private Tone tone;
    private Vector3 origin;
    private Vector3 lead;
    private Vector3 driftUp;
    private Vector3 driftRight;
    private float rise;
    private float halfWidth;
    private float halfHeight;
    private float condense = DefaultCondense;
    private float rollSign;
    private float elapsed;
    private bool hasFace;
    private bool hasOutline;
    private bool hasShadow;

    public void Build(Vector3 spawnPosition, float amount, DamageTone requested, bool crit)
    {
        tone = LookFor(requested, crit);
        origin = spawnPosition;

        // Axes are taken once at the hit so the number does not swim when the camera punches.
        Quaternion view = ViewRotation();
        driftUp = view * Vector3.up;
        driftRight = view * Vector3.right;
        lead = view * Vector3.back * CameraLead;

        rollSign = RollSign(spawnPosition);
        rise = tone.RiseCells * GameLoop.cellSize;

        float cap = tone.CapCells * GameLoop.cellSize;
        BuildDigits(amount, cap);
        Rect ink = MeasureInk(cap);
        PlaceDigits(ink);

        float reach = StrokeReachPerCap * cap;
        halfWidth = ink.width * condense * 0.5f + reach;
        halfHeight = ink.height * 0.5f + reach;

        Advance(0f);
    }

    private void LateUpdate()
    {
        elapsed += Time.deltaTime;
        if (elapsed >= Life)
        {
            Destroy(gameObject);
            return;
        }

        Advance(elapsed);
    }

    private void OnDestroy()
    {
        if (faceMaterial != null)
            Destroy(faceMaterial);
        faceMaterial = null;
    }

    // Digits sit on their own child so the horizontal squeeze never reaches the scaled and rolled transform.
    private void BuildDigits(float amount, float cap)
    {
        GameObject digits = new("Digits", typeof(RectTransform));
        digits.transform.SetParent(transform, false);

        label = digits.AddComponent<TextMeshPro>();

        TMP_FontAsset font = ResolveFont();
        if (font != null)
            label.font = font;

        TMP_FontAsset inUse = label.font;
        condense = CondenseFor(inUse);

        label.text = Mathf.Max(1, Mathf.RoundToInt(amount)).ToString(CultureInfo.InvariantCulture);
        label.fontSize = cap / (WorldUnitsPerPoint * CapPerEm(inUse));
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.characterSpacing = TightenFor(inUse);
        label.rectTransform.sizeDelta = new Vector2(24f, 8f);
        label.rectTransform.localScale = new Vector3(condense, 1f, 1f);

        // TMP converts its own vertex colours out of sRGB, so these stay authored in sRGB.
        label.enableVertexGradient = true;
        label.colorGradient = new VertexGradient(
            tone.FillTop,
            tone.FillTop,
            tone.FillBottom,
            tone.FillBottom
        );

        BuildFace();

        label.ForceMeshUpdate();
        FitCapHeight(cap);
    }

    // Instanced so the stroke, shadow and fade never reach the shared TMP material.
    private void BuildFace()
    {
        Material source = label.fontSharedMaterial;
        if (source == null)
            return;

        Material instance = new(source) { name = "DamageNumber (Instance)" };

        hasFace = instance.HasProperty(FaceColorId);
        hasOutline = instance.HasProperty(OutlineColorId);
        hasShadow = instance.HasProperty(UnderlayColorId);

        if (instance.HasProperty(FaceDilateId))
            instance.SetFloat(FaceDilateId, 0f);
        if (instance.HasProperty(OutlineWidthId))
            instance.SetFloat(OutlineWidthId, OutlineWidth);
        if (instance.HasProperty(OutlineSoftnessId))
            instance.SetFloat(OutlineSoftnessId, 0f);

        if (hasShadow)
        {
            instance.EnableKeyword("UNDERLAY_ON");
            instance.SetFloat(UnderlayOffsetXId, ShadowOffset);
            instance.SetFloat(UnderlayOffsetYId, -ShadowOffset);
            instance.SetFloat(UnderlayDilateId, ShadowDilate);
            instance.SetFloat(UnderlaySoftnessId, 0f);
        }

        instance.renderQueue = DigitQueue;

        // Assigned only once fully configured: TMP reserves quad room for the stroke and shadow when the material arrives.
        faceMaterial = instance;
        label.fontSharedMaterial = instance;
    }

    // Corrects the point size against the produced glyphs; everything scales linearly with it, so one pass is exact.
    private void FitCapHeight(float cap)
    {
        Rect ink = MeasuredInk();
        if (ink.height <= 0.0001f)
            return;

        label.fontSize = Mathf.Clamp(label.fontSize * (cap / ink.height), 1f, 400f);
        label.ForceMeshUpdate();
    }

    private Rect MeasureInk(float cap)
    {
        Rect ink = MeasuredInk();
        if (ink.height > 0.0001f && ink.width > 0.0001f)
            return ink;

        // Nothing legible came back (missing atlas or no digits), so fall back to unsqueezed two-digit proportions.
        float width = cap * 1.5f;
        return Rect.MinMaxRect(-width * 0.5f, 0f, width * 0.5f, cap);
    }

    /// <summary>Union of the glyphs' own boxes, in the label's own units.</summary>
    private Rect MeasuredInk()
    {
        TMP_TextInfo info = label != null ? label.textInfo : null;
        if (info == null || info.characterCount <= 0 || info.characterInfo == null)
            return default;

        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        bool any = false;

        int count = Mathf.Min(info.characterCount, info.characterInfo.Length);
        for (int i = 0; i < count; i++)
        {
            TMP_CharacterInfo character = info.characterInfo[i];
            if (!character.isVisible)
                continue;

            any = true;
            Rect glyph = GlyphInk(character);
            minX = Mathf.Min(minX, glyph.xMin);
            minY = Mathf.Min(minY, glyph.yMin);
            maxX = Mathf.Max(maxX, glyph.xMax);
            maxY = Mathf.Max(maxY, glyph.yMax);
        }

        return any ? Rect.MinMaxRect(minX, minY, maxX, maxY) : default;
    }

    // A quad is inflated by the material's stroke and shadow padding, so ink comes from glyph metrics; the bold dilation is the quad-to-metrics difference.
    private static Rect GlyphInk(TMP_CharacterInfo character)
    {
        Rect quad = Rect.MinMaxRect(
            character.bottomLeft.x,
            character.bottomLeft.y,
            character.topRight.x,
            character.topRight.y
        );

        Glyph glyph = character.alternativeGlyph ?? character.textElement?.glyph;
        if (glyph == null || character.scale <= 0f)
            return quad;

        float metricWidth = glyph.metrics.width * character.scale;
        float metricHeight = glyph.metrics.height * character.scale;
        if (metricWidth <= 0f || metricHeight <= 0f)
            return quad;

        float padding = Mathf.Max(0f, (quad.height - metricHeight) * 0.5f);
        float weight = Mathf.Max(0f, (quad.width - metricWidth) * 0.5f - padding);

        // The quad grows across but not down for that weight, so the atlas lands on a slightly shorter box; worth about five percent of the cap.
        float grown = quad.height + weight * 2f;
        float squeeze = grown > 0.0001f ? quad.height / grown : 1f;
        float inkWidth = metricWidth + weight * 2f;
        float inkHeight = (metricHeight + weight * 2f) * squeeze;

        Vector2 centre = quad.center;
        return Rect.MinMaxRect(
            centre.x - inkWidth * 0.5f,
            centre.y - inkHeight * 0.5f,
            centre.x + inkWidth * 0.5f,
            centre.y + inkHeight * 0.5f
        );
    }

    // TMP centres on advance width and baseline, neither of which is where digits sit, so the ink is centred instead.
    private void PlaceDigits(Rect ink)
    {
        if (label == null)
            return;

        Vector2 centre = ink.center;
        label.rectTransform.localPosition = new Vector3(-centre.x * condense, -centre.y, 0f);
    }

    private void Advance(float time)
    {
        float span = Mathf.Clamp01(time / Life);
        Vector3 position = origin + lead + driftUp * (rise * Mathf.Pow(span, RiseEase));

        float settling = 1f - Mathf.Clamp01(time / RollSeconds);
        float roll = rollSign * RollDegrees * settling * settling;
        if (tone.ShakeDegrees > 0f && time < ShakeSeconds)
        {
            float decay = 1f - time / ShakeSeconds;
            float wave = Mathf.Sin(time * ShakeCyclesPerSecond * Mathf.PI * 2f) * decay * decay;
            roll += tone.ShakeDegrees * wave;
            position += driftRight * (ShakeOffset * wave);
        }

        transform.SetPositionAndRotation(position, ViewRotation() * Quaternion.Euler(0f, 0f, roll));
        transform.localScale = Vector3.one * ScaleAt(time);
        ClampIntoFrame(ResolvedCamera());

        Paint(FadeAt(time));
    }

    // Corners are projected so roll and overshoot count; runs every frame because the number keeps climbing after placement.
    private void ClampIntoFrame(Camera view)
    {
        if (view == null || halfWidth <= 0f || halfHeight <= 0f)
            return;

        Vector3 centre = transform.position;
        Vector3 across = transform.right * (halfWidth * transform.localScale.x);
        Vector3 up = transform.up * (halfHeight * transform.localScale.y);

        Vector3 middle = view.WorldToViewportPoint(centre);
        if (middle.z <= 0.01f)
            return;

        Vector3 rising = view.WorldToViewportPoint(centre + across + up);
        Vector3 falling = view.WorldToViewportPoint(centre + across - up);
        float insideX = Inside(
            middle.x,
            Mathf.Max(Mathf.Abs(rising.x - middle.x), Mathf.Abs(falling.x - middle.x))
        );
        float insideY = Inside(
            middle.y,
            Mathf.Max(Mathf.Abs(rising.y - middle.y), Mathf.Abs(falling.y - middle.y))
        );
        if (Mathf.Abs(insideX - middle.x) < 0.0001f && Mathf.Abs(insideY - middle.y) < 0.0001f)
            return;

        // Sliding along the camera's right and up leaves depth untouched, so one perspective divide is exact.
        Vector3 cameraRight = view.transform.right;
        Vector3 cameraUp = view.transform.up;
        float perRight = view.WorldToViewportPoint(centre + cameraRight).x - middle.x;
        float perUp = view.WorldToViewportPoint(centre + cameraUp).y - middle.y;

        Vector3 shift = Vector3.zero;
        if (Mathf.Abs(perRight) > 0.000001f)
            shift += cameraRight * ((insideX - middle.x) / perRight);
        if (Mathf.Abs(perUp) > 0.000001f)
            shift += cameraUp * ((insideY - middle.y) / perUp);

        transform.position = centre + shift;
    }

    // A number too large to fit is centred rather than jammed to an edge.
    private static float Inside(float viewport, float halfExtent)
    {
        float low = halfExtent + ViewportMargin;
        float high = 1f - low;
        return low <= high ? Mathf.Clamp(viewport, low, high) : 0.5f;
    }

    private static float ScaleAt(float time)
    {
        if (time < GrowSeconds)
        {
            float growing = Mathf.Clamp01(time / GrowSeconds);
            return OvershootScale * (1f - (1f - growing) * (1f - growing));
        }

        if (time < GrowSeconds + SettleSeconds)
            return Mathf.Lerp(
                OvershootScale,
                1f,
                Mathf.SmoothStep(0f, 1f, (time - GrowSeconds) / SettleSeconds)
            );

        float settled = GrowSeconds + SettleSeconds;
        float held = Mathf.Clamp01((time - settled) / Mathf.Max(0.01f, Life - settled));
        return Mathf.Lerp(1f, RestScale, held);
    }

    private static float FadeAt(float time)
    {
        float leaving = Mathf.Clamp01((time - (Life - FadeSeconds)) / FadeSeconds);
        return 1f - Mathf.SmoothStep(0f, 1f, leaving);
    }

    private void Paint(float fade)
    {
        if (faceMaterial == null || !hasFace)
        {
            if (label != null)
                label.alpha = fade;
            return;
        }

        // The drive rides on the face colour because vertex colours are bytes and cannot exceed one.
        faceMaterial.SetColor(FaceColorId, new Color(tone.Drive, tone.Drive, tone.Drive, fade));

        if (hasOutline)
            faceMaterial.SetColor(OutlineColorId, StrokeInk.WithAlpha(fade));

        if (hasShadow)
            faceMaterial.SetColor(UnderlayColorId, ShadowInk.WithAlpha(ShadowAlpha * fade));
    }

    private static Tone LookFor(DamageTone requested, bool crit)
    {
        Tone look = requested switch
        {
            DamageTone.Heavy => HeavyLook,
            DamageTone.Critical => CriticalLook,
            _ => NormalLook,
        };
        return crit ? CritOf(look) : look;
    }

    private static Tone CritOf(Tone look)
    {
        return new Tone
        {
            CapCells = look.CapCells,
            RiseCells = look.RiseCells,
            ShakeDegrees = Mathf.Max(look.ShakeDegrees, CritShakeDegrees),
            Drive = CritDrive,
            FillTop = CritFillTop,
            FillBottom = CritFillBottom,
        };
    }

    // Hashed off the hit rather than the session random stream so a re-shot capture reproduces it.
    private static float RollSign(Vector3 position)
    {
        int hash =
            Mathf.RoundToInt(position.x * 8f) * 73856093
            ^ Mathf.RoundToInt(position.z * 8f) * 19349663;
        return (hash & 1) == 0 ? -1f : 1f;
    }

    private static TMP_FontAsset ResolveFont()
    {
        if (resolvedFont == null)
        {
            resolvedFont = Resources.Load<TMP_FontAsset>(FontResourcePath);
            if (resolvedFont == null)
                resolvedFont = Resources.Load<TMP_FontAsset>(FallbackFontResourcePath);
        }

        // A null is survivable: TextMeshPro keeps its own default face.
        return resolvedFont;
    }

    /// <summary>Cap height per em, from the face itself where it reports one.</summary>
    private static float CapPerEm(TMP_FontAsset font)
    {
        if (font == null)
            return CapHeightPerEm;

        float pointSize = font.faceInfo.pointSize;
        float capLine = font.faceInfo.capLine;
        return pointSize > 0f && capLine > 0f ? capLine / pointSize : CapHeightPerEm;
    }

    private static float TightenFor(TMP_FontAsset font)
    {
        float pointSize = font != null ? font.faceInfo.pointSize : 0f;
        return pointSize > 0f ? TightenEm * pointSize : DefaultTighten;
    }

    // Measured off the face; digits are tabular, so one advance against the cap describes the set.
    private static float CondenseFor(TMP_FontAsset font)
    {
        if (font == null || font.characterLookupTable == null)
            return DefaultCondense;

        float capLine = font.faceInfo.capLine;
        if (capLine <= 0f)
            return DefaultCondense;

        if (!font.characterLookupTable.TryGetValue('0', out TMP_Character zero) || zero == null)
            return DefaultCondense;

        float advance = zero.glyph != null ? zero.glyph.metrics.horizontalAdvance : 0f;
        if (advance <= 0f)
            return DefaultCondense;

        return Mathf.Clamp(TargetDigitAdvancePerCap * capLine / advance, MinCondense, 1f);
    }

    private Quaternion ViewRotation()
    {
        Camera view = ResolvedCamera();
        return view != null
            ? view.transform.rotation
            : Quaternion.Euler(BoardPitchDegrees, 0f, 0f);
    }

    private Camera ResolvedCamera()
    {
        if (viewCamera == null)
            viewCamera = PresentingCamera(gameObject.layer);
        return viewCamera;
    }

    // The capture rig films through a second, closer camera that draws over the board's own.
    private static Camera PresentingCamera(int layer)
    {
        Camera best = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        if (best == null)
            best = Camera.main;

        int count = Camera.allCamerasCount;
        if (count <= 0)
            return best;

        if (cameraScratch.Length < count)
            cameraScratch = new Camera[count];
        Camera.GetAllCameras(cameraScratch);

        for (int i = 0; i < count; i++)
        {
            Camera candidate = cameraScratch[i];
            if (candidate == null || candidate.cameraType != CameraType.Game)
                continue;
            if ((candidate.cullingMask & (1 << layer)) == 0)
                continue;
            if (best == null || candidate.depth > best.depth)
                best = candidate;
        }

        return best;
    }

    /// <summary>Authors a swatch in the sRGB values a palette is picked in.</summary>
    private static Color Rgb(int red, int green, int blue)
    {
        return new Color(red / 255f, green / 255f, blue / 255f, 1f);
    }
}
