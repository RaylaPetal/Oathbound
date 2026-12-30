namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.9.0", "2026-12-30", "A hand on the leash",
        [
            new("New",
            [
                "The Owner's hand now closes around the leash's handle, and the handle hangs from the fist instead of under an open hand.",
                "When you leash or unleash a Sub you're standing next to, your free hand reaches to where the leash attaches and carries its end there, or away.",
                "A Sub on a taut collar or nipple-chain leash leans a little toward their Owner.",
                "Each of the three has its own switch under Leash line > Poses in the Follow / Leash module. They only change how the two of you are drawn on your own screens: nothing is sent, and nobody is moved or turned.",
            ]),
            new("Changed",
            [
                "Chain links are smaller.",
                "3D leash (experimental): it now has a leather strap, a ring and a clip at the Sub's end, rounder links, and metal shaded like the game's own.",
            ]),
        ]);
}
