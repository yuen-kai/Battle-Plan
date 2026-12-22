using System.IO;
using UnityEditor;
using UnityEngine;

public static class MapPreviewGenerator
{
    public const string PreviewPath = "Assets/Images/MapPreview.png";
    public const int PreviewWidth = MapPreviewImage.PreviewWidth;
    public const int PreviewHeight = MapPreviewImage.PreviewHeight;

    private static MapDefinition BakedMap => MapCatalog.Fallback;

    private static GameMode BakedGameMode => MatchOptions.Default.gameMode;

    [MenuItem("Battle Plan/Regenerate Map Preview")]
    public static void Generate()
    {
        File.WriteAllBytes(PreviewPath, BuildPreviewPng());
        AssetDatabase.ImportAsset(PreviewPath, ImportAssetOptions.ForceUpdate);
        Debug.Log(
            $"[MapPreview] Regenerated {PreviewPath} for {BakedMap.DisplayName} "
                + $"in {BakedGameMode} at {RosterRules.UnitsPerPlayer} units per player."
        );
    }

    public static byte[] BuildPreviewPng() =>
        MapPreviewImage.EncodePng(BakedMap, BakedGameMode);
}
