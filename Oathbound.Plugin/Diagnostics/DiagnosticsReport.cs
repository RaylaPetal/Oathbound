using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;

namespace Oathbound.Plugin.Diagnostics;

/// The text "Copy report" puts on the clipboard. Redacted here, at copy time: the on-screen list is the user's own.
public static partial class DiagnosticsReport
{
    public static string Build(Plugin plugin, IEnumerable<DiagnosticsEntry> entries)
    {
        var config = plugin.Configuration;
        var redact = Redactor(config);
        var paired = config.Pairings.Where(p => p.IsPaired).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("Oathbound diagnostic report");
        sb.AppendLine($"Made: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine($"Plugin: {typeof(Plugin).Assembly.GetName().Version}");
        sb.AppendLine($"Dalamud: {typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version}");
        sb.AppendLine($"Role: {config.Role}");
        sb.AppendLine($"Pairings: {paired.Count} ({paired.Count(p => p.Direction == PairingDirection.OwnerSide)} as Owner, " +
            $"{paired.Count(p => p.Direction == PairingDirection.SubSide)} as Sub)");
        sb.AppendLine("Dependencies:");
        foreach (var dependency in DependencyStatusService.All)
            sb.AppendLine($"  {dependency.Name}: {DependencyStatusService.Describe(plugin.DependencyStatus.Get(dependency.Id))}");
        sb.AppendLine();
        sb.AppendLine("Recent events (newest first):");
        foreach (var entry in entries)
            sb.AppendLine($"{entry.Utc:HH:mm:ss} {Short(entry.Level)} {redact(entry.Message)}");
        return sb.ToString();
    }

    public static string Short(Serilog.Events.LogEventLevel level) => level switch
    {
        Serilog.Events.LogEventLevel.Fatal => "FTL",
        Serilog.Events.LogEventLevel.Error => "ERR",
        Serilog.Events.LogEventLevel.Warning => "WRN",
        _ => "INF",
    };

    /// Names the config knows become "you" / "partner N", longest first so a full name wins over a part of it.
    /// Codes and long ids go whatever they are. A name the config doesn't know isn't caught; the tab says so.
    private static Func<string, string> Redactor(PluginConfig config)
    {
        var replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? text, string with)
        {
            if (!string.IsNullOrWhiteSpace(text) && text.Trim().Length >= 3)
                replacements.TryAdd(text.Trim(), with);
        }

        foreach (var mine in config.MyCharacters)
        {
            Add(mine.Name, "you");
            Add(mine.World, "your world");
        }
        if (Plugin.ObjectTable.LocalPlayer is { } me)
            Add(me.Name.TextValue, "you");

        var partner = 0;
        foreach (var pairing in config.Pairings)
        {
            partner++;
            var label = $"partner {partner}";
            Add(pairing.PeerName, label);
            Add(pairing.PeerWorld, $"{label}'s world");
            foreach (var character in pairing.PeerCharacters)
            {
                Add(character.Name, label);
                Add(character.World, $"{label}'s world");
            }
        }

        var ordered = replacements.OrderByDescending(r => r.Key.Length).ToList();
        return message =>
        {
            foreach (var (name, with) in ordered)
                message = Regex.Replace(message, $@"(?<![\p{{L}}']){Regex.Escape(name)}(?![\p{{L}}'])", with, RegexOptions.IgnoreCase);
            message = PairingCode().Replace(message, "[code]");
            return LongToken().Replace(message, "[id]");
        };
    }

    /// Pairing and recovery codes: Crockford base32 in dash-separated groups.
    [GeneratedRegex(@"\b[0-9A-HJKMNP-TV-Z]{4,}(?:-[0-9A-HJKMNP-TV-Z]{4,}){2,}\b")]
    private static partial Regex PairingCode();

    /// Key, device and pair ids: long hex, or long base64url runs. No '/', so game file paths survive.
    [GeneratedRegex(@"\b[0-9a-fA-F]{16,}\b|\b[A-Za-z0-9_-]{40,}={0,2}")]
    private static partial Regex LongToken();
}
