using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Fits the shared UI panel to the device it is running on.
/// <para>
/// A desktop panel is measured against its authored 1920x1080 reference. A phone is instead given
/// a panel whose short side is fixed, in either orientation, so the same layout comes out the same on every phone whatever its
/// pixel count, density or browser: a native build, a mobile web page that only reports CSS pixels
/// and the Editor driving Unity Remote all land on one canvas. A tablet is measured by density.
/// Every handheld panel carries the <c>handheld</c> class, which is where the stylesheets give
/// text and touch targets their phone sizes, plus one of <c>handheld-portrait</c> or
/// <c>handheld-landscape</c> for the shape the screen actually has. Registered screens are also
/// told how much of each edge a display cutout or a home indicator covers, in panel units, so
/// their content can stay clear of it.
/// </para>
/// </summary>
public static class MobileDisplay
{
    public const string HandheldClass = "handheld";
    public const string PortraitClass = "handheld-portrait";
    public const string LandscapeClass = "handheld-landscape";
    public const string LandscapePreferenceKey = "BattlePlan.Display.Landscape";

    /// <summary>The short side every phone is laid out in, roughly 0.65pt per unit.</summary>
    public const float PhonePanelShortSide = 600f;

    /// <summary>A handheld whose short side is at least this long is laid out as a tablet.</summary>
    public const float TabletShortSideInches = 3.6f;

    public const float DensityIndependentDpi = 160f;

    /// <summary>Used when a tablet does not report its density.</summary>
    public const float FallbackHandheldScale = 2.5f;

    public const float MinHandheldScale = 1f;
    public const float MaxHandheldScale = 4f;

    private static readonly List<Registration> registrations = new();
    private static readonly Dictionary<PanelSettings, Vector2Int> authoredReferences = new();
    private static Driver driver;
    private static bool restoreHooked;

#if UNITY_EDITOR
    /// <summary>Lays the Editor out as a phone without Unity Remote, so a sized Game view can stand in for one.</summary>
    public static bool EditorSimulateHandheld;
#endif

    /// <summary>Raised once every registered screen has been re-fitted to a flip between portrait and landscape.</summary>
    public static event Action LayoutChanged;

    public static bool IsHandheldDevice(DeviceType deviceType) =>
        deviceType == DeviceType.Handheld;

    public static bool IsHandheld => IsHandheldDevice(CurrentDeviceType(out _));

    public static bool IsLandscapeShape(Vector2Int screenPixels) => screenPixels.x > screenPixels.y;

    /// <summary>
    /// What layout and the board camera follow: the shape the screen has now, not the preference,
    /// which only asks the device to rotate.
    /// </summary>
    public static bool IsLandscapeLayout =>
        IsHandheld && IsLandscapeShape(new Vector2Int(Screen.width, Screen.height));

    public static string OrientationClass(DeviceType deviceType, Vector2Int screenPixels)
    {
        if (!IsHandheldDevice(deviceType))
            return null;
        return IsLandscapeShape(screenPixels) ? LandscapeClass : PortraitClass;
    }

    public static bool PrefersLandscape => PlayerPrefs.GetInt(LandscapePreferenceKey, 0) != 0;

    public static void ToggleOrientation()
    {
        bool landscape = !PrefersLandscape;
        PlayerPrefs.SetInt(LandscapePreferenceKey, landscape ? 1 : 0);
        PlayerPrefs.Save();
        LockOrientation(landscape);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ApplySavedOrientation()
    {
        if (IsHandheld)
            LockOrientation(PrefersLandscape);
    }

    /// <summary>The Game view cannot rotate, so in the Editor the preference is only stored.</summary>
    private static void LockOrientation(bool landscape)
    {
#if !UNITY_EDITOR
        Screen.autorotateToPortrait = !landscape;
        Screen.autorotateToPortraitUpsideDown = false;
        Screen.autorotateToLandscapeLeft = landscape;
        Screen.autorotateToLandscapeRight = landscape;
        Screen.orientation = landscape ? ScreenOrientation.LandscapeLeft : ScreenOrientation.Portrait;
#endif
    }

    public static float HandheldPanelScale(float screenDpi)
    {
        if (float.IsNaN(screenDpi) || screenDpi <= 1f)
            return FallbackHandheldScale;

        return Mathf.Clamp(
            screenDpi / DensityIndependentDpi,
            MinHandheldScale,
            MaxHandheldScale
        );
    }

    public static bool IsTablet(Vector2Int screenPixels, float screenDpi) =>
        screenDpi > 1f
        && !float.IsNaN(screenDpi)
        && Mathf.Min(screenPixels.x, screenPixels.y) / screenDpi >= TabletShortSideInches;

    public static Vector2Int PanelReferenceResolution(
        DeviceType deviceType,
        Vector2Int screenPixels,
        float screenDpi,
        Vector2Int authoredReference
    )
    {
        if (
            !IsHandheldDevice(deviceType)
            || screenPixels.x <= 0
            || screenPixels.y <= 0
            || authoredReference.x <= 0
        )
            return authoredReference;

        float shortPixels = Mathf.Min(screenPixels.x, screenPixels.y);
        float longPixels = Mathf.Max(screenPixels.x, screenPixels.y);
        float shortSide = IsTablet(screenPixels, screenDpi)
            ? shortPixels / HandheldPanelScale(screenDpi)
            : PhonePanelShortSide;
        float longLimit = Mathf.Max(authoredReference.x, authoredReference.y);
        shortSide = Mathf.Min(shortSide, longLimit * shortPixels / longPixels);
        int shortUnits = Mathf.Max(1, Mathf.RoundToInt(shortSide));
        int longUnits = Mathf.Max(1, Mathf.RoundToInt(shortSide * longPixels / shortPixels));
        return screenPixels.x >= screenPixels.y
            ? new Vector2Int(longUnits, shortUnits)
            : new Vector2Int(shortUnits, longUnits);
    }

    public static void ApplyMenuBreakpoints(VisualElement root, float width, float height) =>
        ApplyBreakpoints(root, width, height, 1500f, 1000f, 680f, 800f);

    public static void ApplyHudBreakpoints(VisualElement root, float width, float height) =>
        ApplyBreakpoints(root, width, height, 1700f, 1280f, 1120f, 960f);

    public static void ApplyBreakpoints(VisualElement root, float width, float height, bool hud)
    {
        if (hud)
            ApplyHudBreakpoints(root, width, height);
        else
            ApplyMenuBreakpoints(root, width, height);
    }

    private static void ApplyBreakpoints(
        VisualElement root,
        float width,
        float height,
        float compact,
        float narrow,
        float phone,
        float shortHeight
    )
    {
        root.EnableInClassList("compact", width < compact);
        root.EnableInClassList("narrow", width < narrow);
        root.EnableInClassList("phone", width < phone);
        root.EnableInClassList("short", height < shortHeight);
    }

    /// <summary>
    /// Left, top, right and bottom screen pixels that lie outside the safe area. Unity reports the
    /// safe area from the bottom left, while UI insets are read from the top, so the vertical pair
    /// is flipped here rather than at each call site.
    /// </summary>
    public static Vector4 SafeAreaInsetPixels(Rect safeArea, Vector2 screenPixels)
    {
        if (
            screenPixels.x <= 0f
            || screenPixels.y <= 0f
            || safeArea.width <= 0f
            || safeArea.height <= 0f
        )
            return Vector4.zero;

        return new Vector4(
            Mathf.Max(0f, safeArea.xMin),
            Mathf.Max(0f, screenPixels.y - safeArea.yMax),
            Mathf.Max(0f, screenPixels.x - safeArea.xMax),
            Mathf.Max(0f, safeArea.yMin)
        );
    }

    /// <summary>
    /// Scales the panel for this device and pads its screen element clear of any cutout. Screens
    /// whose chrome must keep bleeding to the display edge pass their own inset handler instead.
    /// </summary>
    public static void ConfigureScreen(UIDocument document) => ConfigureScreen(document, null);

    public static void ConfigureScreen(UIDocument document, Action<Vector4> applyPanelInsets)
    {
        if (document == null)
            return;

        Registration registration = Find(document);
        if (registration == null)
        {
            registration = new Registration { Document = document };
            registrations.Add(registration);
        }
        registration.ApplyPanelInsets = applyPanelInsets;

        EnsureDriver();
        Apply(registration);

        // The panel's scale is not known until it has laid out once, so the insets are measured
        // again on the first geometry pass rather than against an unresolved layout.
        document.rootVisualElement?.schedule.Execute(() => Apply(registration));
    }

    public static void ForgetScreen(UIDocument document)
    {
        Registration registration = Find(document);
        if (registration != null)
            registrations.Remove(registration);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        registrations.Clear();
        authoredReferences.Clear();
        driver = null;
        restoreHooked = false;
        LayoutChanged = null;
    }

    private static Registration Find(UIDocument document)
    {
        foreach (Registration registration in registrations)
        {
            if (registration.Document == document)
                return registration;
        }
        return null;
    }

    private static void ApplyAll()
    {
        for (int index = registrations.Count - 1; index >= 0; index--)
        {
            if (registrations[index].Document == null)
                registrations.RemoveAt(index);
            else
                Apply(registrations[index]);
        }
    }

    private static void Apply(Registration registration)
    {
        UIDocument document = registration.Document;
        VisualElement root = document != null ? document.rootVisualElement : null;
        if (root == null)
            return;

        DeviceType deviceType = CurrentDeviceType(out float screenDpi);
        string orientationClass = OrientationClass(
            deviceType,
            new Vector2Int(Screen.width, Screen.height)
        );
        root.EnableInClassList(HandheldClass, IsHandheldDevice(deviceType));
        root.EnableInClassList(PortraitClass, orientationClass == PortraitClass);
        root.EnableInClassList(LandscapeClass, orientationClass == LandscapeClass);
        ApplyPanelScale(document.panelSettings, deviceType, screenDpi);

        Vector4 insets = PanelInsets(root.panel);
        if (registration.ApplyPanelInsets != null)
            registration.ApplyPanelInsets(insets);
        else
            ApplyScreenPadding(root, insets);
    }

    /// <summary>
    /// Unity Remote streams the Game view to a phone but reports the Editor's own device and the
    /// monitor's density, so while it is connected the Editor lays out as the phone it is showing.
    /// </summary>
    private static DeviceType CurrentDeviceType(out float screenDpi)
    {
#if UNITY_EDITOR
        if (EditorSimulateHandheld || UnityEditor.EditorApplication.isRemoteConnected)
        {
            screenDpi = 0f;
            return DeviceType.Handheld;
        }
#endif
        screenDpi = Screen.dpi;
        return SystemInfo.deviceType;
    }

    private static void ApplyPanelScale(
        PanelSettings panelSettings,
        DeviceType deviceType,
        float screenDpi
    )
    {
        if (panelSettings == null)
            return;

        if (!authoredReferences.TryGetValue(panelSettings, out Vector2Int authored))
        {
            authored = panelSettings.referenceResolution;
            authoredReferences[panelSettings] = authored;
            HookAuthoredReferenceRestore();
        }

        Vector2Int wanted = PanelReferenceResolution(
            deviceType,
            new Vector2Int(Screen.width, Screen.height),
            screenDpi,
            authored
        );
        if (panelSettings.referenceResolution != wanted)
            panelSettings.referenceResolution = wanted;
    }

    private static Vector4 PanelInsets(IPanel panel)
    {
        Vector2 screenPixels = new(Screen.width, Screen.height);
        Vector4 pixels = SafeAreaInsetPixels(Screen.safeArea, screenPixels);
        if (panel == null || pixels == Vector4.zero)
            return Vector4.zero;

        float panelWidth = panel.visualTree.layout.width;
        if (float.IsNaN(panelWidth) || panelWidth <= 0f)
            return Vector4.zero;

        return pixels / (screenPixels.x / panelWidth);
    }

    /// <summary>
    /// Pads the screen element rather than the document root. A background paints a padding box, so
    /// the screen's opaque ground still reaches the display edge while its content moves inside the
    /// cutout; padding the root would pull that ground inwards and leave a band the camera behind
    /// it does not necessarily clear. Absolutely positioned chrome is laid out against the padding
    /// box and ignores that padding, so it takes the inset as margins instead; decoration and modal
    /// shades, which are meant to cover the whole display, are left alone.
    /// </summary>
    public static void ApplyScreenPadding(VisualElement root, Vector4 insets)
    {
        VisualElement screen = root.Q("screen") ?? root;
        screen.style.paddingLeft = insets.x;
        screen.style.paddingTop = insets.y;
        screen.style.paddingRight = insets.z;
        screen.style.paddingBottom = insets.w;

        foreach (VisualElement child in screen.Children())
        {
            if (!IsAbsoluteChrome(child))
                continue;
            child.style.marginLeft = insets.x;
            child.style.marginTop = insets.y;
            child.style.marginRight = insets.z;
            child.style.marginBottom = insets.w;
        }
    }

    private static bool IsAbsoluteChrome(VisualElement element) =>
        element.resolvedStyle.position == Position.Absolute
        && element.pickingMode == PickingMode.Position
        && !element.ClassListContains("modal-shade");

    /// <summary>
    /// The reference resolution lives on a shared asset, so a handheld run inside the Editor's
    /// device simulator would otherwise leave its phone-sized value written into the project.
    /// </summary>
    private static void HookAuthoredReferenceRestore()
    {
        if (restoreHooked)
            return;

        restoreHooked = true;
        Application.quitting += RestoreAuthoredReferences;
    }

    private static void RestoreAuthoredReferences()
    {
        Application.quitting -= RestoreAuthoredReferences;
        restoreHooked = false;
        foreach (KeyValuePair<PanelSettings, Vector2Int> entry in authoredReferences)
        {
            if (entry.Key != null)
                entry.Key.referenceResolution = entry.Value;
        }
        authoredReferences.Clear();
    }

    private static void EnsureDriver()
    {
        if (driver != null || !Application.isPlaying)
            return;

        GameObject host = new("MobileDisplayDriver") { hideFlags = HideFlags.HideAndDontSave };
        driver = host.AddComponent<Driver>();
    }

    private sealed class Registration
    {
        public UIDocument Document;
        public Action<Vector4> ApplyPanelInsets;
    }

    /// <summary>
    /// Re-fits every registered screen when the display resizes or rotates, or Unity Remote connects,
    /// and announces a flip between portrait and landscape once it has.
    /// </summary>
    private sealed class Driver : MonoBehaviour
    {
        private Vector2Int screenPixels;
        private Rect safeArea;
        private ScreenOrientation orientation;
        private DeviceType deviceType;
        private bool landscapeLayout;

        private void Awake()
        {
            landscapeLayout = IsLandscapeLayout;
        }

        private void Update()
        {
            Vector2Int pixels = new(Screen.width, Screen.height);
            DeviceType currentType = CurrentDeviceType(out _);
            if (
                pixels == screenPixels
                && Screen.safeArea == safeArea
                && Screen.orientation == orientation
                && currentType == deviceType
            )
                return;

            screenPixels = pixels;
            safeArea = Screen.safeArea;
            orientation = Screen.orientation;
            deviceType = currentType;
            ApplyAll();

            bool landscape = IsHandheldDevice(currentType) && IsLandscapeShape(pixels);
            if (landscape == landscapeLayout)
                return;
            landscapeLayout = landscape;
            LayoutChanged?.Invoke();
        }
    }
}
