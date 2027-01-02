using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Screen = UnityEngine.Device.Screen;
using SystemInfo = UnityEngine.Device.SystemInfo;

// Desktop panels use the 1920x1080 reference; phones fix the short side and tablets scale by density.
// Handheld panels get the `handheld` USS class, and registered screens receive cutout insets in panel units.
public static class MobileDisplay
{
    public const string HandheldClass = "handheld";

    public const float PhonePanelShortSide = 600f;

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
    private const string PhonePreviewMenu = "Battle Plan/Phone Preview";
    private const float NotchedAspect = 1.9f;

    /// <summary>Lays the Editor out as a phone without Unity Remote, so a sized Game view can stand in for one.</summary>
    public static bool EditorSimulateHandheld;

    [UnityEditor.InitializeOnLoadMethod]
    private static void RestorePhonePreview()
    {
        EditorSimulateHandheld = UnityEditor.SessionState.GetBool(PhonePreviewMenu, false);
    }

    [UnityEditor.MenuItem(PhonePreviewMenu)]
    private static void TogglePhonePreview()
    {
        EditorSimulateHandheld = !EditorSimulateHandheld;
        UnityEditor.SessionState.SetBool(PhonePreviewMenu, EditorSimulateHandheld);
        UnityEditor.Menu.SetChecked(PhonePreviewMenu, EditorSimulateHandheld);
    }

    [UnityEditor.MenuItem(PhonePreviewMenu, true)]
    private static bool ValidatePhonePreview()
    {
        UnityEditor.Menu.SetChecked(PhonePreviewMenu, EditorSimulateHandheld);
        return true;
    }
#endif

    public static bool IsHandheldDevice(DeviceType deviceType) =>
        deviceType == DeviceType.Handheld;

    public static bool IsHandheld => IsHandheldDevice(CurrentDeviceType(out _));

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
        ApplyBreakpoints(
            root,
            width,
            height,
            1700f,
            1280f,
            root.ClassListContains(HandheldClass) ? 1000f : 1120f,
            960f
        );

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

    // Left, top, right, bottom pixels outside the safe area. Unity reports it from the bottom left, so the vertical pair is flipped here.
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

    // Screens whose chrome must bleed to the display edge pass their own inset handler instead.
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
            document.rootVisualElement?.RegisterCallback<GeometryChangedEvent, Registration>(
                OnScreenLayout, registration
            );
        }
        registration.ApplyPanelInsets = applyPanelInsets;

        EnsureDriver();
        Apply(registration);
    }

    private static void OnScreenLayout(GeometryChangedEvent evt, Registration registration)
    {
        if (evt.oldRect.size != evt.newRect.size)
            Apply(registration);
    }

    public static void ForgetScreen(UIDocument document)
    {
        Registration registration = Find(document);
        if (registration != null)
        {
            document.rootVisualElement?.UnregisterCallback<GeometryChangedEvent, Registration>(
                OnScreenLayout
            );
            registrations.Remove(registration);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        registrations.Clear();
        authoredReferences.Clear();
        driver = null;
        restoreHooked = false;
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
        root.EnableInClassList(HandheldClass, IsHandheldDevice(deviceType));
        ApplyPanelScale(document.panelSettings, deviceType, screenDpi);

        Vector4 insets = PanelInsets(root.panel);
        if (registration.ApplyPanelInsets != null)
            registration.ApplyPanelInsets(insets);
        else
            ApplyScreenPadding(root, insets);

        VisualElement screen = root.Q("screen") ?? root;
        foreach (VisualElement child in screen.Children())
        {
            if (!child.ClassListContains("modal-shade"))
                continue;

            float side = child.ClassListContains("results-overlay") ? 96f : 0f;
            child.style.paddingLeft = ModalPadding(insets.x, side);
            child.style.paddingRight = ModalPadding(insets.z, side);
            child.style.paddingTop = ModalPadding(insets.y);
            child.style.paddingBottom = ModalPadding(insets.w);
        }
    }

    private static StyleLength ModalPadding(float inset, float minimum = 0f) =>
        inset > 0f ? new StyleLength(Mathf.Max(inset + 12f, minimum)) : StyleKeyword.Null;

    // Unity Remote reports the Editor's own device and monitor density, so while connected the Editor lays out as the phone.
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
#if UNITY_EDITOR
        // A plain Game view has neither a notch nor a home indicator; 16:9 phones have neither too.
        if (
            EditorSimulateHandheld
            && pixels == Vector4.zero
            && screenPixels.x >= NotchedAspect * screenPixels.y
            && !UnityEditor.EditorApplication.isRemoteConnected
            && !IsHandheldDevice(SystemInfo.deviceType)
        )
            pixels = new Vector4(0.12f, 0f, 0.12f, 0.05f) * screenPixels.y;
#endif
        if (panel == null || pixels == Vector4.zero)
            return Vector4.zero;

        float panelWidth = panel.visualTree.layout.width;
        if (float.IsNaN(panelWidth) || panelWidth <= 0f)
            return Vector4.zero;

        return pixels / (screenPixels.x / panelWidth);
    }

    // Pads the screen element, not the root, so its background still reaches the display edge.
    // Absolutely positioned chrome ignores padding and takes the inset as margins; full-display shades are left alone.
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
        && !element.ClassListContains("modal-shade")
        && !element.ClassListContains("home-unlock")
        && !element.ClassListContains("unit-info");

    // The reference resolution lives on a shared asset, so the device simulator would otherwise write its phone value into the project.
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

    private sealed class Driver : MonoBehaviour
    {
        private Vector2Int screenPixels;
        private Rect safeArea;
        private ScreenOrientation orientation;
        private DeviceType deviceType;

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
        }
    }
}
