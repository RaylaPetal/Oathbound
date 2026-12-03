using System;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.Commands;

/// The optional `style:<type>.<metal>.<handle>` on `leash`, right before any duty option. A malformed value or an
/// unknown word is left in place so the command is refused.
public static class LeashLookOption
{
    private const string Token = "style:";

    /// Look is null when there's none or it's invalid.
    public static string Strip(string text, out LeashLook? look)
    {
        look = null;
        var trimmed = text.TrimEnd();
        var start = trimmed.LastIndexOf(Token, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || (start > 0 && !char.IsWhiteSpace(trimmed[start - 1])))
            return text;

        var value = trimmed[(start + Token.Length)..];
        if (value.Contains(' ') || LeashLook.TryParse(value.ToLowerInvariant()) is not { } parsed)
            return text;

        look = parsed;
        return trimmed[..start].TrimEnd();
    }

    /// Goes before duty/length/moodle, which are stripped from the end first.
    public static string Insert(string leashCommand, LeashLook look)
    {
        var rest = leashCommand.TrimStart();
        var word = rest.Split(' ', 2)[0];
        var tail = rest.Length > word.Length ? rest[word.Length..] : "";
        return $"{word} {Token}{look.Format()}{tail}";
    }
}
