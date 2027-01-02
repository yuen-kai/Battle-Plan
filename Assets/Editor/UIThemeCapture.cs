using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

// Renders each screen's UI to PNG without Play mode. Controllers don't run in edit mode, so each shot stages its runtime content by hand.
public static class UIThemeCapture
{
    private const string DesktopDirectory = "Captures/OverwatchPass";

    // iPhone 13 landscape: native pixels, reported density and safe-area insets (left/top/right/bottom).
    private static readonly Device IPhone = new()
    {
        Name = "iPhone",
        Screen = new(2532, 1170),
        Dpi = 460f,
        Insets = new(141f, 0f, 141f, 63f),
    };

    public struct Device
    {
        public string Name;
        public Vector2Int Screen;
        public float Dpi;
        public Vector4 Insets;
    }

    private static Device device = IPhone;

    private static string OutputDirectory = DesktopDirectory;
    private static int Width = 1920;
    private static int Height = 1080;
    private static bool handheld;

    private const int SettleFrames = 12;

    private const int SafeAreaFrame = 3;

    private sealed class Shot
    {
        public string Name;
        public string ScenePath;
        public Action<VisualElement> Stage;

        // Stepped once per editor update; the read-back waits until Hold real seconds have passed.
        public Func<VisualElement, IEnumerator> Drive;
        public float Hold;
    }

    private static readonly List<Shot> Shots = new()
    {
        new Shot { Name = "01-title", ScenePath = "Assets/Scenes/Title Screen.unity" },
        new Shot { Name = "02-join", ScenePath = "Assets/Scenes/JoinGame.unity", Stage = StageJoin },
        new Shot
        {
            Name = "03-roster",
            ScenePath = "Assets/Scenes/HomeScreen.unity",
            Stage = StageRoster,
        },
        new Shot
        {
            Name = "04-characters",
            ScenePath = "Assets/Scenes/Characters.unity",
            Stage = StageCharacters,
        },
        new Shot { Name = "05-hud", ScenePath = "Assets/Scenes/Game.unity", Stage = StageHud },
        new Shot
        {
            Name = "06-results",
            ScenePath = "Assets/Scenes/Game.unity",
            Stage = StageResults,
        },
        new Shot
        {
            Name = "06b-results-strike",
            ScenePath = "Assets/Scenes/Game.unity",
            Stage = StageResults,
            Drive = DriveVictoryStrike,
            Hold = 0.55f,
        },
        new Shot
        {
            Name = "06c-results-defeat",
            ScenePath = "Assets/Scenes/Game.unity",
            Stage = StageDefeat,
            Drive = DriveDefeatStrike,
            Hold = 0.72f,
        },
        new Shot
        {
            Name = "07-title-settings",
            ScenePath = "Assets/Scenes/Title Screen.unity",
            Stage = StageTitleSettings,
        },
        new Shot
        {
            Name = "08-title-unit-info",
            ScenePath = "Assets/Scenes/Title Screen.unity",
            Stage = StageTitleUnitInfo,
        },
        new Shot
        {
            Name = "09-characters-unit-info",
            ScenePath = "Assets/Scenes/Characters.unity",
            Stage = StageUnitInfo,
        },
    };

    // Runtime panels only paint on editor ticks, never while a menu command is on the stack, so the run is spread across EditorApplication updates.
    private static List<Shot> queue;
    private static int shotIndex;
    private static int framesWaited;
    private static UIDocument activeDocument;
    private static IEnumerator driver;
    private static bool driveStarted;
    private static MatchVerdictScreen drivenVerdict;
    private static double holdUntil;
    private static PanelSettings authoredPanel;
    private static PanelSettings capturePanel;
    private static RenderTexture uiTarget;
    private static System.Text.StringBuilder report;

    [MenuItem("Battle Plan/Capture UI Theme Screenshots")]
    public static void CaptureAll()
    {
        Capture(null);
    }

    [MenuItem("Battle Plan/Capture UI Theme Screenshots (iPhone)")]
    public static void CaptureAllIPhone()
    {
        CaptureIPhone(null);
    }

    public static void Capture(string shotName)
    {
        Run(shotName, false);
    }

    public static void CaptureIPhone(string shotName) => CaptureDevice(shotName, IPhone);

    public static void CaptureDevice(string shotName, Device target)
    {
        device = target;
        Run(shotName, true);
    }

    private static void Run(string shotName, bool asIPhone)
    {
        handheld = asIPhone;
        OutputDirectory = asIPhone ? "Captures/" + device.Name : DesktopDirectory;
        Width = asIPhone ? device.Screen.x : 1920;
        Height = asIPhone ? device.Screen.y : 1080;
        Directory.CreateDirectory(OutputDirectory);
        report = new System.Text.StringBuilder();
        queue = shotName == null ? Shots : Shots.FindAll(shot => shot.Name == shotName);
        shotIndex = -1;
        framesWaited = 0;
        PushRenderScale();
        File.WriteAllText(Path.Combine(OutputDirectory, "capture-report.txt"), "running\n");
        EditorApplication.update -= Step;
        EditorApplication.update += Step;
    }

    // URP's 2x render scale breaks Camera.Render() into a texture, so it is pinned to 1 for the run and restored after.
    private static float pushedRenderScale = -1f;

    private static System.Reflection.PropertyInfo RenderScaleProperty(out object pipeline)
    {
        pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
        return pipeline?.GetType().GetProperty("renderScale");
    }

    private static void PushRenderScale()
    {
        System.Reflection.PropertyInfo property = RenderScaleProperty(out object pipeline);
        if (property == null || !property.CanWrite)
            return;
        pushedRenderScale = (float)property.GetValue(pipeline);
        property.SetValue(pipeline, 1f);
    }

    private static void PopRenderScale()
    {
        if (pushedRenderScale < 0f)
            return;
        System.Reflection.PropertyInfo property = RenderScaleProperty(out object pipeline);
        property?.SetValue(pipeline, pushedRenderScale);
        pushedRenderScale = -1f;
    }

    private static void Step()
    {
        if (activeDocument == null)
        {
            shotIndex++;
            if (shotIndex >= queue.Count)
            {
                EditorApplication.update -= Step;
                PopRenderScale();
                report.AppendLine("done");
                File.WriteAllText(
                    Path.Combine(OutputDirectory, "capture-report.txt"),
                    report.ToString()
                );
                Debug.Log("[UIThemeCapture]\n" + report);
                return;
            }

            try
            {
                Begin(queue[shotIndex]);
            }
            catch (Exception e)
            {
                report.AppendLine($"{queue[shotIndex].Name}: SETUP FAILED {e.Message}");
                Release();
            }
            framesWaited = 0;
            return;
        }

        framesWaited++;
        if (handheld && framesWaited == SafeAreaFrame)
            StageSafeArea(activeDocument.rootVisualElement);
        if (framesWaited < SettleFrames)
        {
            activeDocument.rootVisualElement?.MarkDirtyRepaint();
            return;
        }

        // Starts only after layout settles; its clock is real seconds.
        Shot driven = queue[shotIndex];
        if (driven.Drive != null && !driveStarted)
        {
            driveStarted = true;
            driver = driven.Drive(activeDocument.rootVisualElement);
            holdUntil = EditorApplication.timeSinceStartup + driven.Hold;
        }
        if (driver != null)
        {
            driver.MoveNext();
            if (EditorApplication.timeSinceStartup < holdUntil)
            {
                activeDocument.rootVisualElement?.MarkDirtyRepaint();
                return;
            }
        }

        try
        {
            Finish(queue[shotIndex]);
        }
        catch (Exception e)
        {
            report.AppendLine($"{queue[shotIndex].Name}: CAPTURE FAILED {e.Message}");
        }
        Release();
    }

    private static void Begin(Shot shot)
    {
        EditorSceneManager.OpenScene(shot.ScenePath, OpenSceneMode.Single);

        UIDocument[] documents = UnityEngine.Object.FindObjectsByType<UIDocument>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
        if (documents.Length == 0)
            throw new InvalidOperationException("no UIDocument in " + shot.ScenePath);

        activeDocument = documents[0];
        authoredPanel = activeDocument.panelSettings;

        uiTarget = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        uiTarget.Create();

        capturePanel = UnityEngine.Object.Instantiate(authoredPanel);
        capturePanel.name = "UIThemeCapturePanel";
        capturePanel.targetTexture = uiTarget;
        capturePanel.clearColor = true;
        capturePanel.colorClearValue = new Color(0f, 0f, 0f, 0f);
        activeDocument.panelSettings = capturePanel;

        // Controllers apply breakpoint classes from a GeometryChangedEvent that never fires here; 1920x1080 is the desktop layout.
        VisualElement root = activeDocument.rootVisualElement;
        shot.Stage?.Invoke(root);
        if (handheld)
            StageHandheld(root);
    }

    // The reference resolution keeps the screen's aspect, so the panel size is known without a layout pass.
    private static Vector2Int HandheldPanel() =>
        MobileDisplay.PanelReferenceResolution(
            DeviceType.Handheld,
            device.Screen,
            device.Dpi,
            authoredPanel.referenceResolution
        );

    private static void StageHandheld(VisualElement root)
    {
        Vector2Int panel = HandheldPanel();
        capturePanel.referenceResolution = panel;
        root.AddToClassList(MobileDisplay.HandheldClass);
        MobileDisplay.ApplyBreakpoints(root, panel.x, panel.y, root.Q("hud-dock") != null);
    }

    // Waits one styling pass: absolute positioning is only known once stylesheets resolve.
    private static void StageSafeArea(VisualElement root)
    {
        ForceRender();
        Vector4 insets = device.Insets * (HandheldPanel().x / (float)device.Screen.x);
        if (root.Q("hud-dock") != null)
        {
            Margin(root.Q("hud-dock-row"), 0f, insets.y, insets.z, insets.w);
            Margin(root.Q("enemy-unit-cards"), insets.x, insets.y, 0f, 0f);
            Margin(root.Q("hud-top"), insets.x, 0f, 0f, 0f);
            VisualElement feedback = root.Q("target-feedback");
            if (feedback != null)
                feedback.style.marginBottom = insets.w;
            ForceRender();
            float boardWidth = root.Q("hud-dock").worldBound.xMin - root.Q("enemy-status-strip").worldBound.xMax;
            foreach (string name in new[] { "phase-notch", "coach-prompt", "lesson-popup" })
            {
                VisualElement overlay = root.Q(name);
                if (overlay != null)
                    overlay.style.width = boardWidth;
            }
            return;
        }

        MobileDisplay.ApplyScreenPadding(root, insets);
    }

    private static void Margin(VisualElement element, float left, float top, float right, float bottom)
    {
        if (element == null)
            return;
        element.style.marginLeft = left;
        element.style.marginTop = top;
        element.style.marginRight = right;
        element.style.marginBottom = bottom;
    }

    // Offscreen panels are never drawn outside Play mode, so the internal layout and render passes are invoked via reflection.
    private static void ForceRender()
    {
        Type utility = typeof(PanelSettings).Assembly.GetType(
            "UnityEngine.UIElements.UIElementsRuntimeUtility"
        );
        if (utility == null)
            return;

        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;

        utility.GetMethod("UpdatePanels", flags)?.Invoke(null, null);

        object panel = activeDocument?.rootVisualElement?.panel;
        if (panel != null)
        {
            utility.GetMethod("RenderPanel", flags)?.Invoke(null, new[] { panel, (object)true });
            utility.GetMethod("RepaintPanel", flags)?.Invoke(null, new[] { panel });
        }

        utility.GetMethod("RenderOffscreenPanels", flags)?.Invoke(null, null);
    }

    private static void Finish(Shot shot)
    {
        // Twice: the first pass resolves layout, the second paints.
        ForceRender();
        ForceRender();

        Texture2D ui = ReadBack(uiTarget);
        Texture2D background = RenderSceneCamera();
        Texture2D composite = Composite(background, ui);

        string path = Path.Combine(OutputDirectory, shot.Name + ".png");
        File.WriteAllBytes(path, composite.EncodeToPNG());
        report.AppendLine($"{shot.Name}: wrote {path} (ui coverage {Coverage(ui):P0})");

        UnityEngine.Object.DestroyImmediate(ui);
        UnityEngine.Object.DestroyImmediate(composite);
        if (background != null)
            UnityEngine.Object.DestroyImmediate(background);
    }

    // Fraction of the frame the panel painted; zero means it never rendered.
    private static float Coverage(Texture2D ui)
    {
        Color[] pixels = ui.GetPixels();
        int painted = 0;
        for (int i = 0; i < pixels.Length; i += 37)
        {
            if (pixels[i].a > 0.02f)
                painted++;
        }
        return painted / (float)((pixels.Length + 36) / 37);
    }

    private static void Release()
    {
        if (activeDocument != null && authoredPanel != null)
            activeDocument.panelSettings = authoredPanel;
        if (capturePanel != null)
            UnityEngine.Object.DestroyImmediate(capturePanel);
        if (uiTarget != null)
        {
            uiTarget.Release();
            UnityEngine.Object.DestroyImmediate(uiTarget);
        }
        drivenVerdict?.Dispose();
        drivenVerdict = null;
        driver = null;
        driveStarted = false;
        holdUntil = 0d;
        activeDocument = null;
        authoredPanel = null;
        capturePanel = null;
        uiTarget = null;
    }

    private static Texture2D ReadBack(RenderTexture source)
    {
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = source;
        Texture2D result = new(source.width, source.height, TextureFormat.RGBA32, false);
        result.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
        result.Apply();
        RenderTexture.active = previous;
        return result;
    }

    private static Texture2D RenderSceneCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            Camera[] all = UnityEngine.Object.FindObjectsByType<Camera>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None
            );
            if (all.Length == 0)
                return null;
            camera = all[0];
        }

        RenderTexture target = new(Width, Height, 24, RenderTextureFormat.ARGB32);
        target.Create();
        RenderTexture previousTarget = camera.targetTexture;
        Rect previousRect = camera.rect;
        camera.rect = new Rect(0f, 0f, 1f, 1f);
        // Otherwise the camera keeps the Game view's aspect.
        camera.aspect = Width / (float)Height;
        camera.targetTexture = target;
        camera.Render();
        camera.targetTexture = previousTarget;
        camera.rect = previousRect;
        camera.ResetAspect();

        Texture2D result = ReadBack(target);
        target.Release();
        UnityEngine.Object.DestroyImmediate(target);
        return result;
    }

    private static Texture2D Composite(Texture2D background, Texture2D ui)
    {
        Texture2D result = new(ui.width, ui.height, TextureFormat.RGB24, false);
        Color[] top = ui.GetPixels();
        Color[] under =
            background != null
                ? background.GetPixels()
                : new Color[top.Length];
        for (int i = 0; i < top.Length; i++)
        {
            float a = Mathf.Clamp01(top[i].a);
            Color blended = new(
                top[i].r * a + under[i].r * (1f - a),
                top[i].g * a + under[i].g * (1f - a),
                top[i].b * a + under[i].b * (1f - a),
                1f
            );
            top[i] = blended;
        }
        result.SetPixels(top);
        result.Apply();
        return result;
    }

    // ----------------------------------------------------------------- staging

    private static void Show(VisualElement root, string name) =>
        root.Q<VisualElement>(name)?.RemoveFromClassList("hidden");

    private static void Hide(VisualElement root, string name) =>
        root.Q<VisualElement>(name)?.AddToClassList("hidden");

    private static void SetText(VisualElement root, string name, string text)
    {
        Label label = root.Q<Label>(name);
        if (label != null)
            label.text = text;
    }

    private static List<Texture2D> LoadPortraits()
    {
        List<Texture2D> portraits = new();
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Images/Portraits" }))
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
                AssetDatabase.GUIDToAssetPath(guid)
            );
            if (texture != null)
                portraits.Add(texture);
        }
        portraits.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return portraits;
    }

    private static readonly string[] UnitNames =
    {
        "Soldier",
        "Ramrod",
        "Sniper",
        "Pogo Rider",
        "Commander",
    };

    private static readonly string[] AbilityNames =
    {
        "Grenade",
        "Shield Rush",
        "Area Lock",
        "Jump",
        "Smoke Screen",
    };

    private static readonly int[] MaxHealth = { 100, 140, 70, 90, 110 };

    private static void StageTitleUnitInfo(VisualElement root)
    {
        Show(root, "crew-modal");
        StageUnitInfo(root);
    }

    // A square stand-in for the clip, outlined so letterboxing and cropping show.
    private static void StageUnitInfo(VisualElement root)
    {
        UnitData unit = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/UnitStats/Farsight.asset");
        Texture2D clip = new(64, 64) { filterMode = FilterMode.Point };
        for (int i = 0; i < 64 * 64; i++)
        {
            int edge = Mathf.Min(i % 64, i / 64, 63 - i % 64, 63 - i / 64);
            clip.SetPixel(i % 64, i / 64, edge == 0 ? Color.red : new Color(0.7f, 0.76f, 0.78f));
        }
        clip.Apply();

        VisualElement overlay = root.Q("unit-info");
        overlay.style.display = DisplayStyle.Flex;
        overlay.Q("preview-frame").style.backgroundImage = clip;
        overlay.Q("preview-status").style.display = DisplayStyle.None;
        SetText(overlay, "clip-count", "1 / 2");
        SetText(overlay, "info-name", unit.unitName);
        SetText(overlay, "info-role", $"{unit.unitClass}  ·  {unit.weaponName}");
        SetText(overlay, "info-stats", "Health  100  ·  Move  3\nDamage  13  ·  Range  6");
        SetText(overlay, "info-ability", unit.abilityName);
        SetText(overlay, "info-cycle", UnitInfoPopup.AbilityCycle(unit));
        SetText(overlay, "info-description", unit.abilityDescription);
        overlay.Q<Button>("info-action").text = "Replace Pogo Rider";
    }

    private static void StageJoin(VisualElement root)
    {
        Show(root, "relay-code-panel");
        Show(root, "cancel-host-button");
        SetText(root, "relay-code-label", "BQ7HJN");
        SetText(root, "relay-status-label", "Waiting for an opponent to join.");
        SetText(root, "map-caption", "Concourse · 15 × 10 · two lanes and a contested middle");

        VisualElement mapRow = root.Q<VisualElement>("map-row");
        if (mapRow != null)
        {
            string[] boards = { "Concourse", "Foundry", "Terrace", "Switchyard" };
            for (int i = 0; i < boards.Length; i++)
            {
                Button option = new() { text = boards[i] };
                option.AddToClassList("button");
                option.AddToClassList("map-option");
                if (i == 0)
                    option.AddToClassList("button--selected");
                mapRow.Add(option);
            }
        }
    }

    private static void StageRoster(VisualElement root)
    {
        UnitDatabase database = AssetDatabase.LoadAssetAtPath<UnitDatabase>(
            "Assets/UnitStats/AllUnits.asset"
        );
        List<UnitData> units = new();
        if (database?.units != null)
        {
            for (int i = 0; i < database.units.Count; i++)
            {
                if (RosterRules.IsUnitEligible(database.units, i))
                    units.Add(database.units[i]);
            }
        }

        VisualElement filters = root.Q<VisualElement>("class-filters");
        if (filters != null)
        {
            List<string> labels = new() { "All" };
            foreach (UnitClass unitClass in (UnitClass[])Enum.GetValues(typeof(UnitClass)))
                labels.Add(unitClass.ToString());
            for (int i = 0; i < labels.Count; i++)
            {
                Button chip = new() { text = labels[i] };
                chip.AddToClassList("button");
                chip.AddToClassList("class-chip");
                if (i == 0)
                    chip.AddToClassList("button--selected");
                filters.Add(chip);
            }
        }

        int[] picks = { 4, 4, 1 };

        var options = root.Q<ScrollView>("roster-options");
        VisualTreeAsset optionTemplate = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
            "Assets/UI/Shared/Templates/UnitOption.uxml"
        );
        if (options != null && optionTemplate != null)
        {
            for (int i = 0; i < units.Count; i++)
            {
                TemplateContainer instance = optionTemplate.Instantiate();
                instance.AddToClassList("unit-cell");
                Button button = instance.Q<Button>("unit-option-button");
                SetText(instance, "unit-option-name", units[i].unitName);
                SetSprite(instance.Q<VisualElement>("unit-option-portrait"), units[i].unitSprite);

                int picked = 0;
                foreach (int pick in picks)
                {
                    if (pick == i)
                        picked++;
                }
                if (picked > 0)
                {
                    instance.AddToClassList("unit-option--selected");
                    button?.AddToClassList("unit-option--selected");
                    if (picked > 1)
                    {
                        Label status = instance.Q<Label>("unit-option-status");
                        status.text = $"\u00d7{picked}";
                        status.RemoveFromClassList("hidden");
                    }
                }
                options.Add(instance);
            }
        }

        VisualElement selected = root.Q<VisualElement>("selected-roster");
        VisualTreeAsset slotTemplate = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
            "Assets/UI/Shared/Templates/SelectedSlot.uxml"
        );
        if (selected != null && slotTemplate != null)
        {
            for (int i = 0; i < RosterRules.UnitsPerPlayer; i++)
            {
                TemplateContainer instance = slotTemplate.Instantiate();
                Button button = instance.Q<Button>("selected-slot-button");
                SetText(instance, "selected-slot-index", (i + 1).ToString());
                if (i < picks.Length && picks[i] < units.Count)
                {
                    UnitData data = units[picks[i]];
                    button?.AddToClassList("selected-slot--filled");
                    SetText(instance, "selected-slot-name", data.unitName);
                    SetText(instance, "selected-slot-detail", data.abilityName);
                    SetSprite(instance.Q<VisualElement>("selected-slot-portrait"), data.unitSprite);
                }
                selected.Add(instance);
            }
        }

        SetText(root, "selection-status", $"{picks.Length} / {RosterRules.UnitsPerPlayer} selected");
    }

    private static void SetSprite(VisualElement element, Sprite sprite)
    {
        if (element != null && sprite != null)
            element.style.backgroundImage = new StyleBackground(sprite);
    }

    private static void StageCharacters(VisualElement root)
    {
        VisualElement filters = root.Q<VisualElement>("class-filters");
        if (filters != null)
        {
            string[] classes = { "All", "Assault", "Breacher", "Marksman", "Support" };
            for (int i = 0; i < classes.Length; i++)
            {
                Button filter = new() { text = classes[i] };
                filter.AddToClassList("class-filter");
                if (i == 1)
                    filter.AddToClassList("button--selected");
                filters.Add(filter);
            }
        }

        VisualElement dots = root.Q<VisualElement>("carousel-dots");
        if (dots != null)
        {
            for (int i = 0; i < 5; i++)
            {
                VisualElement dot = new();
                dot.AddToClassList("carousel-dot");
                if (i == 1)
                    dot.AddToClassList("carousel-dot--current");
                dots.Add(dot);
            }
        }
    }

    private static void StageHud(VisualElement root)
    {
        Hide(root, "deployment-overlay");
        Show(root, "planning-commit");
        Show(root, "hill-status-readout");
        root.Q<VisualElement>("screen")?.AddToClassList("koth");

        Label phase = root.Q<Label>("phase-label");
        if (phase != null)
        {
            phase.text = "Plan your orders";
            phase.AddToClassList("phase-label--friendly");
        }
        SetText(root, "timer-label", "0:18");

        Label hill = root.Q<Label>("hill-status-label");
        if (hill != null)
        {
            hill.text = "Blue holds · 2/3";
            hill.AddToClassList("hill-status--blue");
        }

        Label feedback = root.Q<Label>("target-feedback-label");
        if (feedback != null)
        {
            feedback.text = "Area Lock will cover the east lane on execution.";
            feedback.RemoveFromClassList("hidden");
            feedback.AddToClassList("target-feedback--success");
        }

        SetText(root, "planning-commit-status", "READY");
        root.Q<VisualElement>("planning-commit")?.AddToClassList("planning-commit--ready");

        FillCards(root.Q<ScrollView>("unit-cards"), false);
        FillCards(root.Q<ScrollView>("enemy-unit-cards"), true);
    }

    private static void FillCards(ScrollView container, bool enemy)
    {
        VisualTreeAsset template = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
            "Assets/UI/Shared/Templates/UnitCard.uxml"
        );
        if (container == null || template == null)
            return;

        List<Texture2D> portraits = LoadPortraits();
        float[] fractions = { 0.72f, 1f, 0.34f, 0.9f, 0f };

        int count = Mathf.Min(UnitNames.Length, RosterRules.UnitsPerPlayer);
        for (int i = 0; i < count; i++)
        {
            VisualElement host = new();
            host.AddToClassList("unit-card-host");
            if (enemy)
                host.AddToClassList("enemy-unit-card-host");
            if (i == count - 1)
                host.AddToClassList(enemy ? "enemy-unit-card-host--last" : "unit-card-host--last");

            TemplateContainer instance = template.Instantiate();
            instance.style.flexGrow = 1f;
            VisualElement card = instance.Q<VisualElement>("unit-card-root");
            card.AddToClassList(enemy ? "unit-card--enemy" : "unit-card--friendly");

            bool eliminated = i == 4;
            if (enemy)
            {
                if (i == 1)
                    card.AddToClassList("unit-card--enemy-active");
                if (eliminated)
                    card.AddToClassList("unit-card--enemy-eliminated");
            }
            else
            {
                if (i == 0)
                    card.AddToClassList("unit-card--selected");
                if (i == 2)
                    card.AddToClassList("unit-card--ability");
                if (eliminated)
                    card.AddToClassList("unit-card--disabled");
            }

            SetText(instance, "unit-card-name", UnitNames[i]);

            // Only enemy cards carry health at runtime.
            if (enemy)
            {
                instance.Q<VisualElement>("unit-card-health").RemoveFromClassList("hidden");
                float fraction = fractions[i];
                VisualElement fill = instance.Q<VisualElement>("unit-card-health-fill");
                fill.style.width = new Length(fraction * 100f, LengthUnit.Percent);
                fill.AddToClassList(
                    "unit-card__health-fill--" + TeamPalette.HealthClassSuffix(fraction)
                );
                SetText(
                    instance,
                    "unit-card-health-value",
                    $"{Mathf.RoundToInt(fraction * MaxHealth[i])} / {MaxHealth[i]}"
                );
            }

            SetText(
                instance,
                "unit-card-ability",
                enemy ? AbilityNames[i] + " ready" : AbilityNames[i]
            );
            if (eliminated)
                SetText(instance, "unit-card-state", "ELIMINATED");
            if (portraits.Count > 0)
                instance.Q<VisualElement>("unit-card-portrait").style.backgroundImage =
                    new StyleBackground(portraits[i % portraits.Count]);

            VisualElement flip = instance.Q<VisualElement>("unit-card-flip-indicator");
            if (enemy)
            {
                flip.AddToClassList("hidden");
            }
            else if (i == 1)
            {
                flip.AddToClassList("unit-card__flip-indicator--cooldown");
                card.AddToClassList("unit-card--ability-cooldown");
                Label cooldown = instance.Q<Label>("unit-card-cooldown");
                cooldown.text = "2";
                cooldown.RemoveFromClassList("hidden");
            }

            host.Add(instance);
            container.Add(host);
        }
    }

    private static void StageResults(VisualElement root)
    {
        StageHud(root);
        // Mirrors the dock state ShowResults sets at runtime.
        Hide(root, "planning-commit");
        Hide(root, "target-feedback-label");
        SetText(root, "phase-label", "Match complete");
        SetText(root, "timer-label", string.Empty);
        Show(root, "results-overlay");
        SetText(root, "results-decider", "King of the hill");
        SetText(root, "results-headline", "Victory");
        SetText(root, "results-status", "You held the hill for 3 consecutive rounds.");
        root.Q<VisualElement>("results-overlay")?.AddToClassList("results-overlay--victory");
    }

    private static void StageDefeat(VisualElement root)
    {
        StageResults(root);
        SetText(root, "results-decider", "Elimination");
        SetText(root, "results-headline", "Defeat");
        SetText(root, "results-status", "Your crew is down.");
        VisualElement overlay = root.Q<VisualElement>("results-overlay");
        overlay?.RemoveFromClassList("results-overlay--victory");
        overlay?.AddToClassList("results-overlay--defeat");
    }

    private static IEnumerator DriveVictoryStrike(VisualElement root) =>
        DriveVerdict(root, MatchVerdictTone.Victory);

    private static IEnumerator DriveDefeatStrike(VisualElement root) =>
        DriveVerdict(root, MatchVerdictTone.Defeat);

    private static IEnumerator DriveVerdict(VisualElement root, MatchVerdictTone tone)
    {
        VisualElement overlay = root.Q<VisualElement>("results-overlay");
        if (overlay == null)
            return null;

        drivenVerdict = new MatchVerdictScreen(overlay);
        return drivenVerdict.IsUsable ? drivenVerdict.Play(tone) : null;
    }

    private static void StageTitleSettings(VisualElement root)
    {
        Show(root, "settings-modal");
    }
}
