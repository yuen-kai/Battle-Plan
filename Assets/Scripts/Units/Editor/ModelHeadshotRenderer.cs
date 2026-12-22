using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// Zero-valued fields resolve to Default, so callers can pass default or override single fields.
[Serializable]
public struct HeadshotFraming
{
    // Measured down from the top; stops a prop that reaches the floor from turning a portrait into a full-body shot.
    public float MaxHeightFraction;

    // Fraction of the subject's measured size.
    public float Margin;

    // Degrees off dead-on front.
    public float Yaw;

    public static readonly HeadshotFraming Default = new()
    {
        MaxHeightFraction = 0.7f,
        Margin = 0.04f,
        Yaw = 22f,
    };

    internal HeadshotFraming Resolved()
    {
        return new HeadshotFraming
        {
            MaxHeightFraction = MaxHeightFraction > 0f ? MaxHeightFraction : Default.MaxHeightFraction,
            Margin = Margin > 0f ? Margin : Default.Margin,
            Yaw = Mathf.Abs(Yaw) > 0f ? Yaw : Default.Yaw,
        };
    }
}

// Editor-only and stateless: every temporary object is created and torn down inside one call. Crops are
// measured from rendered alpha because a skinned renderer's bounds are the bind pose's conservative box.
public static class ModelHeadshotRenderer
{
    public const int DefaultWidth = 640;
    public const int DefaultHeight = 480;
    public const int DefaultResolution = 512;

    private const int ProbeHeight = 256;

    // Rows across the model's whole height.
    private const int ProfileHeight = 384;

    // Fraction of model height a row must clear the body's median front to count as held gear.
    private const float BodySurfaceTolerance = 0.02f;

    // Fraction of model height below the lowest held-gear row where the crop lands.
    private const float GearClearance = 0.02f;

    // Fraction of the model's height.
    private const float MinCropFraction = 0.35f;

    private const byte SubjectAlpha = 8;

    // Far below the world so a temp instance never overlaps anything a scene camera sees.
    private static readonly Vector3 IsolatedOrigin = new(0f, -8000f, 0f);

    // The caller owns and must destroy the returned texture.
    public static Texture2D RenderHeadshot(
        GameObject modelRoot,
        int resolution = DefaultResolution,
        HeadshotFraming framing = default
    )
    {
        return RenderHeadshot(modelRoot, resolution, resolution, framing);
    }

    public static Texture2D RenderHeadshot(
        GameObject modelRoot,
        int width,
        int height,
        HeadshotFraming framing = default
    )
    {
        if (modelRoot == null)
            throw new ArgumentNullException(nameof(modelRoot));
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        HeadshotFraming resolved = framing.Resolved();

        GameObject instance = null;
        GameObject rigRoot = null;
        Camera camera = null;
        RenderTexture renderTexture = null;
        RenderTexture previousActive = RenderTexture.active;

        try
        {
            instance = UnityEngine.Object.Instantiate(modelRoot);
            instance.hideFlags = HideFlags.HideAndDontSave;
            instance.name = modelRoot.name + "_HeadshotTemp";
            // Framing assumes the model's local axes (facing +Z) line up with world axes.
            instance.transform.SetPositionAndRotation(IsolatedOrigin, Quaternion.identity);

            Bounds bounds = ComputeWorldBounds(instance, IsolatedOrigin);

            rigRoot = new GameObject("ModelHeadshotRig") { hideFlags = HideFlags.HideAndDontSave };
            rigRoot.transform.position = IsolatedOrigin;

            camera = BuildCamera(rigRoot.transform, bounds, resolved.Yaw);
            BuildLights(rigRoot.transform, bounds.center);
            FrameSubject(camera, bounds, resolved);

            renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "ModelHeadshotTarget",
                antiAliasing = 1,
            };
            renderTexture.Create();
            camera.targetTexture = renderTexture;
            camera.ResetAspect();
            camera.Render();

            RenderTexture.active = renderTexture;
            Texture2D texture = new(width, height, TextureFormat.RGBA32, mipChain: false)
            {
                name = modelRoot.name + "_Headshot",
            };
            texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, recalculateMipMaps: false);
            texture.Apply(updateMipmaps: false);
            return texture;
        }
        finally
        {
            RenderTexture.active = previousActive;

            if (camera != null)
                camera.targetTexture = null;
            if (renderTexture != null)
            {
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
            if (rigRoot != null)
                UnityEngine.Object.DestroyImmediate(rigRoot);
            if (instance != null)
                UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    // assetPath is project-relative under Assets/; returns it.
    public static string RenderAndSaveHeadshot(
        GameObject modelRoot,
        string assetPath,
        int resolution = DefaultResolution,
        HeadshotFraming framing = default
    )
    {
        return RenderAndSaveHeadshot(modelRoot, assetPath, resolution, resolution, framing);
    }

    public static string RenderAndSaveHeadshot(
        GameObject modelRoot,
        string assetPath,
        int width,
        int height,
        HeadshotFraming framing = default
    )
    {
        if (string.IsNullOrEmpty(assetPath))
            throw new ArgumentException("assetPath must be a non-empty Assets/-relative path.", nameof(assetPath));

        Texture2D texture = RenderHeadshot(modelRoot, width, height, framing);
        try
        {
            byte[] png = ImageConversion.EncodeToPNG(texture);

            string directory = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllBytes(assetPath, png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            ApplyPortraitImporterSettings(assetPath);

            return assetPath;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    // Mirrors the importer settings of the Assets/Images/Portraits sprites.
    private static void ApplyPortraitImporterSettings(string assetPath)
    {
        TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
            return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.sRGBTexture = true;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.Compressed;
        importer.crunchedCompression = false;

        importer.SaveAndReimport();
    }

    // Disabled and geometry-less renderers are skipped because the camera skips them too.
    private static Bounds ComputeWorldBounds(GameObject root, Vector3 fallbackCenter)
    {
        Bounds bounds = default;
        bool any = false;

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;
            if (renderer.bounds.size.sqrMagnitude <= 0f)
                continue;

            if (any)
                bounds.Encapsulate(renderer.bounds);
            else
                (bounds, any) = (renderer.bounds, true);
        }

        return any ? bounds : new Bounds(fallbackCenter, Vector3.one);
    }

    private static void FrameSubject(Camera camera, Bounds bounds, HeadshotFraming framing)
    {
        float distance = StandoffDistance(bounds);
        float sliceBottom = FindHeldGearBottom(camera, bounds, framing.MaxHeightFraction, distance);
        float halfSlice = Mathf.Max((bounds.max.y - sliceBottom) * 0.5f, 0.01f);
        float halfSpan = Mathf.Max(
            0.5f * Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z),
            halfSlice * 0.25f
        );
        Vector3 sliceCenter = new(bounds.center.x, bounds.max.y - halfSlice, bounds.center.z);

        camera.orthographicSize = halfSlice;
        AimAt(camera, sliceCenter, distance);

        int probeWidth = Mathf.Clamp(Mathf.CeilToInt(ProbeHeight * halfSpan / halfSlice), 16, 4096);
        RectInt subject = MeasureSilhouette(CapturePixels(camera, probeWidth, ProbeHeight), probeWidth, ProbeHeight);

        float offsetX = 0f;
        float offsetY = 0f;
        float halfHeight = halfSlice;

        if (subject.width > 0 && subject.height > 0)
        {
            float perPixel = 2f * halfSlice / ProbeHeight;
            offsetX = (subject.x + subject.width * 0.5f - probeWidth * 0.5f) * perPixel;
            offsetY = (subject.y + subject.height * 0.5f - ProbeHeight * 0.5f) * perPixel;
            halfHeight = subject.height * 0.5f * perPixel;
        }

        camera.orthographicSize = halfHeight * (1f + Mathf.Max(framing.Margin, 0f));
        AimAt(camera, sliceCenter + camera.transform.right * offsetX + Vector3.up * offsetY, distance);
    }

    // World Y of the lowest row standing clear of the body's median front in a side profile, clamped between
    // MinCropFraction and capFraction of the model's height.
    private static float FindHeldGearBottom(Camera camera, Bounds bounds, float capFraction, float distance)
    {
        float perPixel = bounds.size.y / ProfileHeight;
        float floorY = bounds.max.y - bounds.size.y * MinCropFraction;
        float capY = bounds.max.y - bounds.size.y * Mathf.Clamp(capFraction, MinCropFraction, 1f);
        if (perPixel <= 0f)
            return capY;

        Quaternion portraitRotation = camera.transform.rotation;
        int profileWidth = Mathf.Clamp(Mathf.CeilToInt(ProfileHeight * bounds.size.z / bounds.size.y), 8, 4096);

        try
        {
            // Looking down -X with world +Z to the right, so a pixel column is a depth and a pixel
            // row is a height.
            camera.transform.rotation = Quaternion.LookRotation(Vector3.left, Vector3.up);
            camera.orthographicSize = bounds.extents.y;
            AimAt(camera, bounds.center, distance);

            Color32[] pixels = CapturePixels(camera, profileWidth, ProfileHeight);
            int[] front = new int[ProfileHeight];
            int occupied = 0;

            for (int row = 0; row < ProfileHeight; row++)
            {
                front[row] = -1;
                int offset = row * profileWidth;
                for (int column = profileWidth - 1; column >= 0; column--)
                {
                    if (pixels[offset + column].a < SubjectAlpha)
                        continue;

                    front[row] = column;
                    occupied++;
                    break;
                }
            }

            if (occupied == 0)
                return capY;

            int[] surface = new int[occupied];
            for (int row = 0, next = 0; row < ProfileHeight; row++)
            {
                if (front[row] >= 0)
                    surface[next++] = front[row];
            }
            Array.Sort(surface);
            int bodySurface = surface[occupied / 2];
            int gearSurface = bodySurface + Mathf.CeilToInt(ProfileHeight * BodySurfaceTolerance);

            int capRow = Mathf.Clamp(Mathf.FloorToInt((capY - bounds.min.y) / perPixel), 0, ProfileHeight - 1);
            for (int row = capRow; row < ProfileHeight; row++)
            {
                if (front[row] <= gearSurface)
                    continue;

                float gearBottom = bounds.min.y + row * perPixel - bounds.size.y * GearClearance;
                return Mathf.Clamp(gearBottom, capY, floorY);
            }

            return capY;
        }
        finally
        {
            camera.transform.rotation = portraitRotation;
        }
    }

    private static RectInt MeasureSilhouette(Color32[] pixels, int width, int height)
    {
        int minX = width;
        int minY = height;
        int maxX = -1;
        int maxY = -1;

        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                if (pixels[row + x].a < SubjectAlpha)
                    continue;

                if (x < minX)
                    minX = x;
                if (x > maxX)
                    maxX = x;
                if (y < minY)
                    minY = y;
                if (y > maxY)
                    maxY = y;
            }
        }

        return maxX < minX ? default : new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    // Rows run bottom-up, matching Texture2D.GetPixels32.
    private static Color32[] CapturePixels(Camera camera, int width, int height)
    {
        RenderTexture probe = null;
        Texture2D readback = null;
        RenderTexture previousActive = RenderTexture.active;

        try
        {
            probe = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "ModelHeadshotProbe",
                antiAliasing = 1,
            };
            probe.Create();
            camera.targetTexture = probe;
            camera.ResetAspect();
            camera.Render();

            RenderTexture.active = probe;
            readback = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false);
            readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, recalculateMipMaps: false);
            readback.Apply(updateMipmaps: false);
            return readback.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previousActive;
            camera.targetTexture = null;

            if (readback != null)
                UnityEngine.Object.DestroyImmediate(readback);
            if (probe != null)
            {
                probe.Release();
                UnityEngine.Object.DestroyImmediate(probe);
            }
        }
    }

    private static void AimAt(Camera camera, Vector3 target, float distance)
    {
        camera.transform.position = target - camera.transform.forward * distance;
    }

    // Irrelevant to orthographic framing; only has to keep the whole model between the clip planes.
    private static float StandoffDistance(Bounds bounds)
    {
        return Mathf.Max(bounds.size.magnitude, 1f) * 2f;
    }

    // Characters face +Z, so the camera sits on +Z looking back.
    private static Camera BuildCamera(Transform rig, Bounds bounds, float yaw)
    {
        GameObject cameraObject = new("ModelHeadshotCamera") { hideFlags = HideFlags.HideAndDontSave };
        cameraObject.transform.SetParent(rig, worldPositionStays: false);
        cameraObject.transform.rotation = Quaternion.LookRotation(
            Quaternion.Euler(0f, yaw, 0f) * Vector3.back,
            Vector3.up
        );

        Camera camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = StandoffDistance(bounds) * 2f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        // Transparent clear: portraits composite into UI as alpha-cut sprites.
        camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        camera.cullingMask = ~0;
        camera.allowHDR = false;
        camera.allowMSAA = false;

        // Opt out of URP's global Volume stack so the open scene's post effects never reach a portrait.
        UniversalAdditionalCameraData cameraData = cameraObject.AddComponent<UniversalAdditionalCameraData>();
        cameraData.renderType = CameraRenderType.Base;
        cameraData.renderPostProcessing = false;
        cameraData.renderShadows = false;
        cameraData.antialiasing = AntialiasingMode.None;

        return camera;
    }

    // Directional lights rather than RenderSettings.ambient so the open scene's lighting is never mutated.
    private static void BuildLights(Transform rig, Vector3 center)
    {
        GameObject keyObject = new("ModelHeadshotKeyLight") { hideFlags = HideFlags.HideAndDontSave };
        keyObject.transform.SetParent(rig, worldPositionStays: false);
        keyObject.transform.position = center;
        keyObject.transform.rotation = Quaternion.Euler(35f, -150f, 0f);
        Light key = keyObject.AddComponent<Light>();
        key.type = LightType.Directional;
        key.color = Color.white;
        key.intensity = 1.3f;
        key.shadows = LightShadows.None;

        GameObject fillObject = new("ModelHeadshotFillLight") { hideFlags = HideFlags.HideAndDontSave };
        fillObject.transform.SetParent(rig, worldPositionStays: false);
        fillObject.transform.position = center;
        fillObject.transform.rotation = Quaternion.Euler(20f, 150f, 0f);
        Light fill = fillObject.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.color = Color.white;
        fill.intensity = 0.6f;
        fill.shadows = LightShadows.None;
    }
}
