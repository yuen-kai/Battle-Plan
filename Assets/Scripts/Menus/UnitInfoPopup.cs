using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;

public sealed class UnitInfoPopup : IDisposable
{
    private readonly VisualElement overlay;
    private readonly VisualElement content;
    private readonly VisualElement frame;
    private readonly Label status;
    private readonly Button close;
    private readonly Button action;
    private readonly Button previous;
    private readonly Button next;
    private Button source;
    private Action apply;
    private UnitData unit;
    private VideoPlayer player;
    private RenderTexture texture;
    private int index;
    private Vector2 touchStart;

    public bool IsOpen => unit != null;

    public UnitInfoPopup(VisualElement root, VisualElement content)
    {
        this.content = content;
        overlay = root.Q("unit-info");
        frame = overlay.Q("preview-frame");
        status = overlay.Q<Label>("preview-status");
        close = overlay.Q<Button>("info-close");
        action = overlay.Q<Button>("info-action");
        previous = overlay.Q<Button>("clip-prev");
        next = overlay.Q<Button>("clip-next");
        close.clicked += Close;
        action.clicked += Apply;
        previous.clicked += Previous;
        next.clicked += Next;
        overlay.RegisterCallback<ClickEvent>(OnBackdrop);
        overlay.RegisterCallback<KeyDownEvent>(OnKey);
        overlay.RegisterCallback<NavigationCancelEvent>(OnCancel);
        frame.RegisterCallback<PointerDownEvent>(OnDown);
        frame.RegisterCallback<PointerUpEvent>(OnUp);
    }

    public void Open(UnitData data, Button origin, string label = null, Action edit = null)
    {
        if (data == null || IsOpen)
            return;

        unit = data;
        overlay.Q<ScrollView>().scrollOffset = Vector2.zero;
        source = origin;
        apply = edit;
        overlay.Q<Label>("info-name").text = data.unitName;
        overlay.Q<Label>("info-role").text = string.IsNullOrWhiteSpace(data.weaponName)
            ? data.unitClass.ToString() : $"{data.unitClass}  ·  {data.weaponName}";
        overlay.Q<Label>("info-stats").text =
            $"Health  {data.maxHealth:0.#}  ·  Move  {data.moveDist}\nDamage  {data.damage}  ·  Range  {data.targetRange:0.#}";
        bool ability = !string.IsNullOrWhiteSpace(data.abilityName);
        overlay.Q<Label>("info-ability").text = ability ? data.abilityName : "No ability";
        overlay.Q<Label>("info-description").text = ability ? data.abilityDescription : data.playStyle;
        overlay.Q<Label>("info-cycle").text = AbilityCycle(data);
        action.text = label;
        action.style.display = label == null ? DisplayStyle.None : DisplayStyle.Flex;
        action.SetEnabled(edit != null);
        content.SetEnabled(false);
        overlay.style.display = DisplayStyle.Flex;
        overlay.Q("clip-controls").style.display = data.previews is { Length: > 1 }
            ? DisplayStyle.Flex : DisplayStyle.None;
        Play(0);
        (edit != null ? action : close).Focus();
    }

    public static string AbilityCycle(UnitData data)
    {
        if (data == null || string.IsNullOrWhiteSpace(data.abilityName))
            return string.Empty;
        return data.abilityCooldownRounds <= 1
            ? "Every other round" : $"Every {data.abilityCooldownRounds + 1} rounds";
    }

    private void Play(int position)
    {
        Stop();
        index = position;
        if (unit.previews == null || unit.previews.Length == 0 || unit.previews[index] == null)
        {
            ShowPlaceholder();
            return;
        }

        overlay.Q<Label>("clip-count").text = $"{index + 1} / {unit.previews.Length}";
        VideoClip clip = unit.previews[index];
        texture = new RenderTexture((int)clip.width, (int)clip.height, 0);
        texture.Create();
        player = new GameObject("Unit preview").AddComponent<VideoPlayer>();
        player.playOnAwake = false;
        player.audioOutputMode = VideoAudioOutputMode.None;
        player.isLooping = true;
        player.renderMode = VideoRenderMode.RenderTexture;
        player.targetTexture = texture;
        player.clip = clip;
        player.errorReceived += OnError;
        player.prepareCompleted += OnPrepared;
        status.style.display = DisplayStyle.None;
        player.Prepare();
    }

    private void OnPrepared(VideoPlayer video)
    {
        if (video != player)
            return;
        frame.style.backgroundImage = Background.FromRenderTexture(texture);
        video.Play();
    }

    private void OnError(VideoPlayer video, string message)
    {
        if (video != player)
            return;
        Debug.LogWarning($"Preview for {unit.unitName}: {message}");
        Stop();
        ShowPlaceholder();
    }

    private void ShowPlaceholder()
    {
        frame.style.backgroundImage = new StyleBackground(unit.unitSprite);
        status.style.display = DisplayStyle.Flex;
    }

    private void Stop()
    {
        frame.style.backgroundImage = StyleKeyword.None;
        if (player != null)
        {
            player.prepareCompleted -= OnPrepared;
            player.errorReceived -= OnError;
            player.Stop();
            player.targetTexture = null;
            UnityEngine.Object.Destroy(player.gameObject);
            player = null;
        }
        if (texture != null)
        {
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
    }

    private void Previous() => Step(-1);
    private void Next() => Step(1);

    private void Step(int delta)
    {
        if (unit?.previews is { Length: > 1 } clips)
            Play((index + delta + clips.Length) % clips.Length);
    }

    private void OnDown(PointerDownEvent evt) => touchStart = evt.position;

    private void OnUp(PointerUpEvent evt)
    {
        Vector2 delta = (Vector2)evt.position - touchStart;
        if (Mathf.Abs(delta.x) > Mathf.Max(32, Mathf.Abs(delta.y)))
            Step(delta.x < 0 ? 1 : -1);
    }

    private void OnBackdrop(ClickEvent evt)
    {
        if (evt.target == overlay)
            Close();
    }

    private void OnKey(KeyDownEvent evt)
    {
        switch (evt.keyCode)
        {
            case KeyCode.Escape: Close(); break;
            case KeyCode.LeftArrow: Previous(); break;
            case KeyCode.RightArrow: Next(); break;
            default: return;
        }
        evt.StopPropagation();
    }

    private void OnCancel(NavigationCancelEvent evt)
    {
        evt.StopPropagation();
        Close();
    }

    private void Apply()
    {
        Action edit = apply;
        Close();
        edit?.Invoke();
    }

    private void Close()
    {
        if (!IsOpen)
            return;
        Stop();
        overlay.style.display = DisplayStyle.None;
        content.SetEnabled(true);
        source?.Focus();
        unit = null;
        source = null;
        apply = null;
    }

    public void Dispose()
    {
        Close();
        close.clicked -= Close;
        action.clicked -= Apply;
        previous.clicked -= Previous;
        next.clicked -= Next;
        overlay.UnregisterCallback<ClickEvent>(OnBackdrop);
        overlay.UnregisterCallback<KeyDownEvent>(OnKey);
        overlay.UnregisterCallback<NavigationCancelEvent>(OnCancel);
        frame.UnregisterCallback<PointerDownEvent>(OnDown);
        frame.UnregisterCallback<PointerUpEvent>(OnUp);
    }
}
