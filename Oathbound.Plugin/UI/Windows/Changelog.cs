namespace Oathbound.Plugin.UI;

public sealed record ChangelogSection(string Heading, string[] Items);

public sealed record ChangelogEntry(string Version, string Date, string Title, ChangelogSection[] Sections);

/// Only the current release's notes; replace them with every release. The window opens once per update, and only
/// when Latest is for the version being loaded.
public static class Changelog
{
    public static readonly ChangelogEntry Latest =
        new("0.3.7.0", "2026-12-10", "Strip pieces and a real leash",
        [
            new("New",
            [
                "Outfit > Strip pieces: take your Sub's gear off one piece at a time - head, body, hands, legs, feet, earrings, necklace, bracelets or either ring. A stripped piece stays off until you press Dress (or Dress all), unlock or revert their outfit, or they use their safeword or unpair. There's no button that strips everything at once.",
                "Stripping works over a locked outfit: the outfit's piece is set aside and comes back when you dress that slot. Putting on a new outfit dresses only the slots it changes.",
                "Your Sub sees \"Taken off by your Owner\" with the stripped pieces in their header, and your module shows which pieces are off.",
                "Stripping and dressing can't be rulebook consequences. A Sub on an older version can't be stripped; the module says they need to update.",
                "The leash now hangs and moves like a real one: it swings, settles when you stop, rests on the ground and follows stairs and slopes, and keeps out of both bodies. It only lets out as much slack as the distance needs - the rest stays in your hand - and appears already at rest instead of dropping in.",
                "Each chain link is shaded as it turns toward the light, and a soft shadow lies on the ground under the leash up close. A hitching post's rope moves the same way.",
                "Follow / Leash > Leash line > 3D leash (experimental): with Penumbra installed, shows the (at most four) leashes nearest you as a 3D model that follows the leash. Off by default and only on your screen - nothing is sent and no character is changed. While it's on, someone else's Zazel minion near you may show as a leash too. If anything goes wrong it turns itself off for the session and the leash is drawn as before.",
            ]),
        ]);
}
