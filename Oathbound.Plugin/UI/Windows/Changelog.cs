namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.8.1", "2026-12-17", "Blindfolds that come back",
        [
            new("Fixed",
            [
                "Status icons and blindfolds no longer stay off for the whole session when they fail to start (which could happen when the plugin updated or reloaded while you were logged in). They now try again a few times, and if one of the two fails, the other still works. Before, a Blindfolded restraint was refused for the rest of the session.",
                "Diagnostic reports now say where an error happened, so problems are easier to track down.",
            ]),
        ]);
}
