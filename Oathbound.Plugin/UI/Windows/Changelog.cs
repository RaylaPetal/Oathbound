namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.5.0", "2026-11-28", "Diagnostics and catalog fixes",
        [
            new("New",
            [
                "Settings has a Diagnostics tab: what Oathbound did this session, newest first, with a \"Problems only\" filter. \"Copy report\" copies it for the developer, with your and your partners' character names, worlds, codes and ids replaced.",
                "Owners with more than one Sub: each Sub's animations, restraints and other shared commands are kept apart, and the lists show the active Sub's plus your own. Switching the active Sub switches them.",
                "Owners: the Animation and Restraints modules list your own commands, restraint rules and oaths that use something your Sub no longer shares, so you can fix them before sending fails.",
            ]),
            new("Fixed",
            [
                "Animations from a newly installed mod with more than one option group failed with \"Penumbra couldn't apply it\" until the Sub opened the mod in Penumbra. They play now, with the mod's defaults for groups the Sub hasn't set. Reactions saved from such a mod work again too.",
                "Two of a Sub's animations with the same name (the same mod installed twice) could be refused as matching more than one animation.",
                "A catalog file always updates the Sub who exported it, whichever Sub is active, and a file from someone you aren't paired with is refused.",
                "An older automatic catalog can no longer replace a newer one you imported from a file, so newly shared animations no longer disappear for a while.",
            ]),
            new("Good to know",
            [
                "Subs: when Penumbra refuses an animation, your own message now says why, for example that the mod changed since your last scan.",
                "Subs: animations in a mod group whose name repeats in the same mod can't be reached through Penumbra. They're marked in your list and not shared; rename the group in Penumbra and rescan.",
                "Each Sub's catalog is sent once more after updating, so Owners get the new version's catalog.",
            ]),
        ]);
}
