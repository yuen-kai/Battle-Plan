using UnityEngine;
using UnityEngine.UIElements;

public static class CurrencyTicker
{
    public const string PopClass = "toy-currency__value--pop";
    private const long PopMilliseconds = 170;

    public static string Format(int value) => value.ToString("N0");

    public static IVisualElementScheduledItem Run(
        Label label,
        int from,
        int to,
        long delayMilliseconds = 0,
        float seconds = 0.8f
    )
    {
        if (label == null)
            return null;

        label.text = Format(from);
        if (from == to)
            return null;

        float startTime = -1f;
        IVisualElementScheduledItem ticker = null;
        ticker = label.schedule
            .Execute(() =>
            {
                if (startTime < 0f)
                    startTime = Time.unscaledTime;
                float t = Mathf.Clamp01((Time.unscaledTime - startTime) / seconds);
                float eased = 1f - Mathf.Pow(1f - t, 3f);
                label.text = Format(Mathf.RoundToInt(Mathf.Lerp(from, to, eased)));
                if (t < 1f)
                    return;
                ticker.Pause();
                Pop(label);
            })
            .Every(16)
            .StartingIn(delayMilliseconds);
        return ticker;
    }

    public static void Pop(VisualElement element)
    {
        if (element == null)
            return;
        element.AddToClassList(PopClass);
        element.schedule.Execute(() => element.RemoveFromClassList(PopClass)).StartingIn(PopMilliseconds);
    }
}
