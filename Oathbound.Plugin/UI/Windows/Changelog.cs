namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.8.0", "2026-12-16", "Restraint reactions and a leash hotkey",
        [
            new("New",
            [
                "Reactions > Put on a restraint: a reaction can now put on one of your own restraints, with its gear and all its restrictions. It goes on unlocked and stays until you take it off or use your safeword; if you're already wearing it, nothing changes. It needs the automation acknowledgement in Settings.",
                "Follow / Leash > Leash hotkey: bind a key to leash the Sub selected at the top. In Press mode one press leashes and the next unleashes; in Hold mode they're leashed only while you hold the key. It sends the same leash as the button, with the leash you last chose for them, and ignores the key while you're typing.",
            ]),
        ]);
}
