using UnityEngine;

public static class GameSettingsLifetime
{
    // Order matters: the mixer's subscription must be cleared together with the event it was placed on.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        GameSettings.ClearRuntimeState();
        AudioManager.ClearRuntimeState();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        GameSettings.EnsureLoaded();
    }
}
