namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.6.0", "2026-12-03", "Collars and leash types",
        [
            new("New",
            [
                "Subs: the Collar section holds as many collars as you like, each with its own name, neck item, dyes, ring and moodle. Choose which Owners may use each one, and which collar each Owner puts on by default.",
                "Owners: pick which of your Sub's collars to lock from the Collar section, Sub Control or Quick Access. The banners on both sides name the collar being worn.",
                "The leash is drawn as a metal chain running to a handle in the Owner's hand. Prefer the old look? Set Style to Line in the Follow / Leash module.",
                "Leash types: Chain (from the collar), Nipple chain, Plug and Handcuffs, each in the metal and handle colours the Owner picks. The Owner checks one under Leash options and Leash puts that one on; you both see the same leash.",
                "Owners: if your Sub is already leashed when you pick another type, \"Put this one on now\" swaps it without taking the leash off. Turn on \"Ask every time\" to choose in a Which leash? window at each leash instead.",
            ]),
            new("Your consent",
            [
                "Nipple chain, Plug and Handcuffs each need their own permission, indented under the leash permission and off until you turn them on. A leash of a type you haven't allowed is refused, and your Owner is told.",
                "Turning a type off while you're wearing it shows that leash to you as a chain.",
                "Synced players with Oathbound and SimpleHeels see your leash's type and colours, but a Nipple chain or Plug leash shows to them as a chain from your collar unless you turn on \"Show intimate leashes to others\".",
            ]),
            new("Good to know",
            [
                "Your existing collar becomes your first collar, named \"Collar\" and usable by all your Owners. A locked collar stays locked.",
                "The leash colour is now the Owner's choice: each viewer keeps their own brightness and opacity. A custom colour you'd set becomes your default metal as an Owner.",
                "Partners on an older version: a Sub who hasn't updated gets a plain chain leash and their one collar, and an Owner who hasn't updated locks your default collar.",
            ]),
        ]);
}
