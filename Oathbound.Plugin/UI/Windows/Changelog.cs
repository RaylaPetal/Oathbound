namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.8.3", "2026-12-23", "Moodles that stay through teleports",
        [
            new("Fixed",
            [
                "Moodles your Owner wrote for you in the Moodles tab no longer disappear when you teleport or enter a house. Oathbound puts them back after the loading screen with the time they had left.",
                "Every moodle Oathbound put on you is now watched for a little longer after each loading screen, so one Moodles drops a few seconds late still comes back.",
            ]),
        ]);
}
