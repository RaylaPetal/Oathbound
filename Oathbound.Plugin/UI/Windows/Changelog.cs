namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.6.1", "2026-12-03", "One leash permission",
        [
            new("Changed",
            [
                "Leash types no longer need their own permissions: the Follow / Leash permission covers Chain, Nipple chain, Plug and Handcuffs alike.",
            ]),
            new("Fixed",
            [
                "Owners: the leash type choices wrap onto a second line in a narrow window instead of being cut off.",
            ]),
            new("Good to know",
            [
                "A Sub still on 0.3.6.0 keeps that version's per-type switches. Types they haven't turned on stay greyed out for you until they update.",
                "A Nipple chain or Plug leash still shows to synced players as a chain unless the Sub turns on \"Show intimate leashes to others\".",
            ]),
        ]);
}
