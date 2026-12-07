namespace Oathbound.Plugin.UI;

/// How much of the leash is modelled, from how many pixels a link covers on screen.
public enum LeashDetail
{
    Full,
    Reduced,
    Strokes,
    Line,
}

public static class LeashDetails
{
    /// Below each mark the next coarser level is used.
    public const float ReducedBelow = 14f;
    public const float StrokesBelow = 7f;
    public const float LineBelow = 5f;
    /// A finer level comes back only this far above its mark, so a camera parked at a mark doesn't flicker.
    public const float Gap = 1.5f;

    private static float Mark(int level) => level switch
    {
        0 => ReducedBelow,
        1 => StrokesBelow,
        _ => LineBelow,
    };

    /// `pixels` <= 0 (off screen) keeps the current level.
    public static LeashDetail Next(LeashDetail current, float pixels)
    {
        if (pixels <= 0f) return current;
        var level = (int)current;
        while (level < (int)LeashDetail.Line && pixels < Mark(level)) level++;
        while (level > 0 && pixels > Mark(level - 1) + Gap) level--;
        return (LeashDetail)level;
    }
}
