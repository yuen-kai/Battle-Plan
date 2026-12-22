using System.Collections.Generic;
using UnityEngine;

// Runtime sources must go through PlayEffect, PlayEffectAt or Register*Source to follow the volume settings.
public class AudioManager : MonoBehaviour
{
    public AudioSource musicSource;
    public AudioSource SFXSource;

    public AudioClip buttonClick;

    private const float CrossfadeSeconds = 0.3f;

    private static AudioManager instance;

    // Static so authored levels survive the scene loads that rebuild the manager.
    private static readonly List<MixedSource> mixedSources = new();

    // Survives scene loads so menu screens share one continuous play head.
    private static GameObject backingTrackHost;
    private static AudioSource backingTrack;
    private static MixedSource backingMix;

    // Static because the manager that starts a crossfade is destroyed by the load that caused it.
    private static AudioClip queuedClip;
    private static bool queuedLoop;
    private static float queuedVolume;
    private static bool fadingOut;

    // Each scene has its own AudioManager instance, so this resolves on demand.
    public static AudioManager Instance
    {
        get
        {
            if (instance == null)
                instance = FindAnyObjectByType<AudioManager>();
            return instance;
        }
    }

    private void Awake()
    {
        instance = this;
        GameSettings.EnsureLoaded();
        EnsureSubscribed();
        CollectSources();
        ApplyToTrackedSources(GameSettings.Current);
    }

    private void Update()
    {
        AdvanceCrossfade(Time.unscaledDeltaTime);
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    // Drops state a Play session with no domain reload would inherit.
    public static void ClearRuntimeState()
    {
        GameSettings.Changed -= ApplyToTrackedSources;
        mixedSources.Clear();
        instance = null;

        GameObject host = backingTrackHost;
        backingTrackHost = null;
        backingTrack = null;
        backingMix = null;
        queuedClip = null;
        queuedLoop = false;
        queuedVolume = 1f;
        fadingOut = false;

        if (host != null)
            Discard(host);
    }

    public void PlayButtonClick()
    {
        PlaySfx(buttonClick);
    }

    // The effects source already carries the effects level; volumeScale is only this shot's relative weight.
    public void PlaySfx(AudioClip clip, float volumeScale = 1f)
    {
        if (clip == null)
            return;

        if (SFXSource == null)
        {
            PlayDetached(clip, transform.position, 0f, volumeScale);
            return;
        }

        SFXSource.PlayOneShot(clip, Mathf.Clamp01(volumeScale));
    }

    public static void PlayEffect(AudioClip clip, float volumeScale = 1f)
    {
        AudioManager manager = Instance;
        if (manager != null)
            manager.PlaySfx(clip, volumeScale);
        else
            PlayDetached(clip, Vector3.zero, 0f, volumeScale);
    }

    // Use instead of AudioSource.PlayClipAtPoint, whose source cannot be scaled afterwards.
    public static void PlayEffectAt(AudioClip clip, Vector3 position, float volumeScale = 1f)
    {
        PlayDetached(clip, position, 1f, volumeScale);
    }

    // Call before anything scales the source: its current volume is taken as the authored level. Safe to repeat.
    public static void RegisterEffectsSource(AudioSource source)
    {
        if (source != null)
            Track(source, false, source.volume);
    }

    public static void RegisterEffectsSource(AudioSource source, float authoredVolume)
    {
        if (source != null)
            Track(source, false, authoredVolume);
    }

    public static void RegisterMusicSource(AudioSource source)
    {
        if (source != null)
            Track(source, true, source.volume);
    }

    // Only for authored scene audio; runtime sources default to the effects level.
    public static bool IsBackingTrack(AudioSource source)
    {
        return source.loop || (source.playOnAwake && source.clip != null);
    }

    // Scene sources have no mixer group, so levels are applied per source; the scene's backing track moves onto the persistent source.
    private void CollectSources()
    {
        AudioSource[] sources = FindSources();
        AudioSource authoredEffects = SFXSource;
        AudioSource authoredTrack = PickBackingTrack(sources, authoredEffects);

        if (authoredTrack != null)
            AdoptBackingTrack(authoredTrack);

        foreach (AudioSource source in sources)
        {
            if (
                source == null
                || ReferenceEquals(source, authoredTrack)
                || ReferenceEquals(source, backingTrack)
            )
                continue;

            bool isMusic = !ReferenceEquals(source, authoredEffects) && IsBackingTrack(source);
            Track(source, isMusic, source.volume);

            if (!isMusic && SFXSource == null)
                SFXSource = source;
        }

        if (backingTrack != null)
            musicSource = backingTrack;

        if (SFXSource == null)
            SFXSource = CreateEffectsSource();
    }

    // The inspector reference wins over the search because matches spawn looping combat audio that is not music.
    private AudioSource PickBackingTrack(AudioSource[] sources, AudioSource authoredEffects)
    {
        if (musicSource != null && !ReferenceEquals(musicSource, backingTrack))
            return musicSource.clip != null ? musicSource : null;

        foreach (AudioSource source in sources)
        {
            if (
                source == null
                || ReferenceEquals(source, authoredEffects)
                || ReferenceEquals(source, backingTrack)
            )
                continue;

            if (source.clip != null && IsBackingTrack(source))
                return source;
        }

        return null;
    }

    private static void AdoptBackingTrack(AudioSource authored)
    {
        AudioClip clip = authored.clip;
        bool loop = authored.loop;
        float authoredVolume = authored.volume;

        authored.Stop();
        authored.clip = null;
        Discard(authored);

        EnsureBackingTrack();

        if (ReferenceEquals(backingTrack.clip, clip))
        {
            backingTrack.loop = loop;
            queuedClip = null;
            fadingOut = false;

            if (!backingTrack.isPlaying)
                backingTrack.Play();

            return;
        }

        queuedClip = clip;
        queuedLoop = loop;
        queuedVolume = authoredVolume;

        if (backingTrack.clip == null)
            StartQueuedClip();
        else
            fadingOut = true;
    }

    private static void EnsureBackingTrack()
    {
        if (backingTrack != null)
            return;

        backingTrackHost = new GameObject("Persistent Music");
        if (Application.isPlaying)
            DontDestroyOnLoad(backingTrackHost);

        backingTrack = backingTrackHost.AddComponent<AudioSource>();
        backingTrack.playOnAwake = false;
        backingTrack.spatialBlend = 0f;

        backingMix = new MixedSource(backingTrack, true, 1f) { gain = 0f };
        mixedSources.Add(backingMix);
        Apply(backingMix, GameSettings.Current);
    }

    private static void StartQueuedClip()
    {
        backingTrack.Stop();
        backingTrack.clip = queuedClip;
        backingTrack.loop = queuedLoop;
        backingMix.authoredVolume = queuedVolume;
        backingMix.gain = 0f;
        Apply(backingMix, GameSettings.Current);
        backingTrack.Play();
        queuedClip = null;
    }

    // Step is clamped so the long frame of a scene load cannot swallow the whole fade.
    private static void AdvanceCrossfade(float deltaTime)
    {
        if (backingMix == null || backingTrack == null)
            return;

        float step = Mathf.Min(deltaTime, 0.05f) / CrossfadeSeconds;

        if (fadingOut)
        {
            backingMix.gain = Mathf.MoveTowards(backingMix.gain, 0f, step);
            Apply(backingMix, GameSettings.Current);

            if (backingMix.gain > 0f)
                return;

            fadingOut = false;
            if (queuedClip != null)
                StartQueuedClip();

            return;
        }

        if (backingMix.gain < 1f)
        {
            backingMix.gain = Mathf.MoveTowards(backingMix.gain, 1f, step);
            Apply(backingMix, GameSettings.Current);
        }
    }

    private AudioSource CreateEffectsSource()
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        Track(source, false, source.volume);
        return source;
    }

    private static void EnsureSubscribed()
    {
        GameSettings.Changed -= ApplyToTrackedSources;
        GameSettings.Changed += ApplyToTrackedSources;
    }

    private static void Track(AudioSource source, bool isMusic, float authoredVolume)
    {
        EnsureSubscribed();

        MixedSource mixed = Tracked(source);
        if (mixed == null)
        {
            mixed = new MixedSource(source, isMusic, authoredVolume);
            mixedSources.Add(mixed);
        }

        Apply(mixed, GameSettings.Current);
    }

    // Also prunes destroyed sources.
    private static MixedSource Tracked(AudioSource source)
    {
        MixedSource found = null;
        for (int i = mixedSources.Count - 1; i >= 0; i--)
        {
            MixedSource mixed = mixedSources[i];
            if (mixed.source == null)
            {
                mixedSources.RemoveAt(i);
                continue;
            }

            if (ReferenceEquals(mixed.source, source))
                found = mixed;
        }

        return found;
    }

    private static void ApplyToTrackedSources(GameSettings settings)
    {
        if (instance != null)
            AdoptStrangers();

        for (int i = mixedSources.Count - 1; i >= 0; i--)
        {
            MixedSource mixed = mixedSources[i];
            if (mixed.source == null)
            {
                mixedSources.RemoveAt(i);
                continue;
            }

            Apply(mixed, settings);
        }
    }

    // Callers guard on a woken instance so editor scenes are never swept.
    private static void AdoptStrangers()
    {
        foreach (AudioSource source in FindSources())
        {
            if (Tracked(source) == null)
                mixedSources.Add(new MixedSource(source, false, source.volume));
        }
    }

    private static AudioSource[] FindSources()
    {
        return FindObjectsByType<AudioSource>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
    }

    private static void Apply(MixedSource mixed, GameSettings settings)
    {
        mixed.source.volume =
            mixed.authoredVolume
            * mixed.gain
            * (mixed.isMusic ? settings.musicVolume : settings.sfxVolume);
    }

    // Resets run outside Play mode, so destruction cannot be deferred.
    private static void Discard(Object doomed)
    {
        if (Application.isPlaying)
            Destroy(doomed);
        else
            DestroyImmediate(doomed);
    }

    private static void PlayDetached(
        AudioClip clip,
        Vector3 position,
        float spatialBlend,
        float volumeScale
    )
    {
        if (clip == null)
            return;

        GameObject host = new($"Effect {clip.name}");
        host.transform.position = position;

        AudioSource source = host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.clip = clip;
        source.spatialBlend = spatialBlend;
        Track(source, false, Mathf.Clamp01(volumeScale));
        source.Play();
        Destroy(host, clip.length + 0.1f);
    }

    // gain is the crossfade weight, kept apart from authoredVolume so fades and the volume slider compose.
    private sealed class MixedSource
    {
        public readonly AudioSource source;
        public readonly bool isMusic;
        public float authoredVolume;
        public float gain = 1f;

        public MixedSource(AudioSource source, bool isMusic, float authoredVolume)
        {
            this.source = source;
            this.isMusic = isMusic;
            this.authoredVolume = authoredVolume;
        }
    }
}
