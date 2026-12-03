namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.6.2", "2026-12-03", "Collar fix",
        [
            new("Fixed",
            [
                "Subs: + New in the Collar section did nothing once you had a collar. It opens a new collar again.",
            ]),
        ]);
}
