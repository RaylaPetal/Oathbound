namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.6.3", "2026-12-03", "Leash fittings",
        [
            new("New",
            [
                "Follow / Leash > Leash line > Draw over game windows: keeps the leash, drawn cuffs and cage bounds on top of game windows and hotbars instead of under them. Off by default; walls still hide them.",
                "Follow / Leash > Leash line > Nipple clamps: Out, Height and Spread sliders to fit the drawn clamps to any body. Only changes what you see.",
            ]),
            new("Fixed",
            [
                "Nipple chain leash: the clamps sat low and out on the ribs. They now sit on the nipples, follow bust size (and breast physics on IVCS bodies), and stay on through leaning, kneeling and lying emotes.",
                "Nipple clamps look level from every camera angle instead of skewing when seen up close.",
                "Plug leash: the base now sits between the buttocks (on the body's own bone on IVCS bodies) and tilts with the hips.",
            ]),
        ]);
}
