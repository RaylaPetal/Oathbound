namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.8.2", "2026-12-23", "Moodles that stay and more than one reaction",
        [
            new("Fixed",
            [
                "Moodles your Owner put on you, and the ones your outfit, restraints or cage add, no longer disappear when you teleport or enter a house. Oathbound now puts them back after each loading screen. A moodle whose own timer ran out stays off.",
                "Making a new reaction no longer replaces the one you already had. You can have as many reactions as you like again. Reactions already lost this way have to be made again.",
                "Your Owner can now always take off restraints your reactions put on you: Unlock restraints always shows in their Sub Control window, and it works even when you have Restraints turned off.",
            ]),
        ]);
}
