using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Relay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace Oathbound.Plugin.UI;

/// Send-only console of every category's full command list. Docked to CollarWindow's right edge every frame,
/// and closes when it does.
public sealed class SubControlWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private readonly CollarWindow collarWindow;

    private string animationSearch = "";
    private string restraintsSearch = "";

    public SubControlWindow(Plugin plugin, CollarWindow collarWindow) : base("Sub Control###CollarSubControlWindow")
    {
        this.plugin = plugin;
        this.collarWindow = collarWindow;
        // Position is glued every frame, so a drag affordance would only snap back.
        Flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse;
        // Room for a restraint row's Send, a readable label and the full Timed lock picker.
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(540, 260), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
    }

    public void Dispose() { }

    /// ImGuiCond.Always wins any stray drag. Setting IsOpen here takes effect next frame - an accepted one-frame lag.
    public override void PreDraw()
    {
        Theme.PushWindowStyle();
        if (!collarWindow.IsOpen)
        {
            IsOpen = false;
            return;
        }

        ImGui.SetNextWindowPos(collarWindow.LastPosition + new Vector2(collarWindow.LastSize.X, 0f), ImGuiCond.Always);
    }

    public override void PostDraw() => Theme.PopWindowStyle();

    public override void Draw()
    {
        var isOwnerMode = plugin.Configuration.ResolveActiveDirection() == PairingDirection.OwnerSide;
        if (!isOwnerMode)
        {
            IconGlyph.WrappedDisabled("Sub Control is for Owners - open it while paired as Owner.");
            return;
        }

        var pairing = plugin.Configuration.GetActivePairing();
        estimate = pairing is { Direction: PairingDirection.OwnerSide } ? plugin.OwnerStatusEstimates.ForBanner(pairing) : null;
        collarLocked = pairing is null || plugin.OwnerCollarStatus.For(pairing) is not { } collar || collar.State != CollarStatusReporter.Unlocked;
        if (SendReadiness.For(plugin).BlockedReason is { } reason)
            Status.Line(StatusKind.Caution, reason);
        else
            OwnerStatusView.Draw(plugin, includeRestraints: false);
        ImGui.Spacing();

        var categorized = QuickAccessMenu.CategorizedAll(plugin.Configuration.QuickCommands);
        foreach (var (label, commands) in categorized)
        {
            switch (label)
            {
                case "Animation":
                    DrawSearchableCategory(label, commands, ref animationSearch, MatchesGestureFilter);
                    break;
                case "Restraints":
                    DrawSearchableCategory(label, commands, ref restraintsSearch, null);
                    break;
                case "Moodles":
                    DrawCategory(label, commands, MoodlesTextFormat.StripMarkup);
                    break;
                default:
                    DrawCategory(label, commands, null);
                    break;
            }
        }

        DrawCollarSection();
        DrawToyControlSection();
        DrawRulebookSection();
        DrawCageSection();
        DrawTeleportRow();
    }

    /// This frame's estimate of what's on the Sub; null when nothing was sent.
    private OwnerStatusEstimate? estimate;
    /// Unknown counts as locked, so collar unlock is never hidden when it might be needed.
    private bool collarLocked;

    /// The unlock-style commands, each shown only while the estimate says its category has something on.
    private static readonly Dictionary<string, Func<OwnerStatusEstimate, bool>> Releases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["title clear"] = e => e.LastTitle is not null,
        ["outfit unlock"] = e => e.LastOutfit is not null && e.LastOutfitLocked,
        [$"gesture {CommandComposer.StopGestureWord}"] = e => e.LastAnimation is not null,
        [ControlWords.Unleash] = e => e.Leashed,
        ["moodle clear"] = e => e.Moodles.Count > 0,
        ["restraint unlock"] = e => e.Restraints.Count > 0,
    };

    private static readonly Vector4 ReleaseTint = Theme.Caution;

    /// Releases that apply right now, and everything else.
    private (List<QuickCommand> Releases, List<QuickCommand> Others) SplitReleases(List<QuickCommand> commands)
    {
        var releases = commands.Where(c => Releases.ContainsKey(c.Command)).ToList();
        // Unlock restraints always shows: the Sub's own reactions put on restraints the estimate never hears about.
        var active = releases.Where(c => c.Command.Equals("restraint unlock", StringComparison.OrdinalIgnoreCase)
            || estimate is { } e && Releases[c.Command](e)).ToList();
        return (active, commands.Except(releases).ToList());
    }

    private void DrawReleaseRow(string label, string command) =>
        DrawSendRow(label, command, tint: ReleaseTint);

    /// A collapsing header with the count as a small badge on its right edge instead of "(n)" in the title.
    private static bool CategoryHeader(string label, int? count = null)
    {
        var open = ImGui.CollapsingHeader($"{label}###subControlCategory_{label}");
        if (count is { } n)
        {
            var text = n.ToString();
            var textSize = ImGui.CalcTextSize(text);
            var padding = new Vector2(Layout.Scaled(7f), Layout.Scaled(1f));
            var max = ImGui.GetItemRectMax();
            var min = ImGui.GetItemRectMin();
            var pillMax = new Vector2(max.X - Layout.Scaled(8f), min.Y + (max.Y - min.Y + textSize.Y) / 2 + padding.Y);
            var pillMin = pillMax - textSize - padding * 2;
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(Theme.Accent with { W = 0.45f }), (pillMax.Y - pillMin.Y) / 2);
            draw.AddText(pillMin + padding, ImGui.GetColorU32(ImGuiCol.Text), text);
        }
        if (open)
            ImGui.Spacing();
        return open;
    }

    /// Only does anything once the Sub has accepted a rulebook; their client ignores it otherwise.
    private void DrawRulebookSection()
    {
        if (!CategoryHeader("Rulebook"))
            return;

        DrawSendRow("Draw a reward", Rulebook.CardPiles.DrawCommand(Rulebook.CardPile.Reward));
        DrawSendRow("Draw a punishment", Rulebook.CardPiles.DrawCommand(Rulebook.CardPile.Punishment));
        DrawSendRow("+1 point", $"{Rulebook.ConsequenceValidator.LedgerWord} +1");
        DrawSendRow("-1 point", $"{Rulebook.ConsequenceValidator.LedgerWord} -1");
    }

    private static bool MatchesGestureFilter(QuickCommand cmd, string filter) =>
        (cmd.GestureModName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)
        || (cmd.GestureGroupName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false);

    private void DrawCategory(string label, List<QuickCommand> all, Func<string, string>? displayLabel)
    {
        var (releases, commands) = SplitReleases(all);
        if (releases.Count + commands.Count == 0)
            return;
        if (!CategoryHeader(label, releases.Count + commands.Count))
            return;

        foreach (var cmd in releases)
            DrawReleaseRow(cmd.Label, cmd.Command);
        foreach (var cmd in commands)
            DrawSendRow(displayLabel?.Invoke(cmd.Label) ?? cmd.Label, OwnerMoodleOverride.ForSend(plugin.Configuration, cmd));
    }

    /// Animation and Restraints get their own search, separate from the module windows'.
    private void DrawSearchableCategory(string label, List<QuickCommand> all, ref string search, Func<QuickCommand, string, bool>? extraMatch)
    {
        var (releases, commands) = SplitReleases(all);
        if (releases.Count + commands.Count == 0)
            return;
        if (!CategoryHeader(label, releases.Count + commands.Count))
            return;

        // Each restraint the estimate has on, then unlock-all, above the search.
        if (label == "Restraints" && estimate is { } current)
            foreach (var restraint in current.Restraints.ToList())
                DrawReleaseRow($"Unlock {restraint.Reference} ({LockText(restraint)})", $"restraint unlock {restraint.Reference}");
        foreach (var cmd in releases)
            DrawReleaseRow(cmd.Label, cmd.Command);

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint($"##subControlSearch_{label}", $"Search {label}...", ref search, 128);

        var filter = search.Trim();
        var visible = filter.Length == 0
            ? commands
            : commands.Where(c => c.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) || (extraMatch?.Invoke(c, filter) ?? false)).ToList();

        if (visible.Count == 0)
            IconGlyph.WrappedDisabled("No commands match this search.");
        else if (label == "Animation")
            DrawAnimationRows(visible, filter.Length > 0);
        else
        {
            foreach (var cmd in visible)
            {
                // Shares QuickCommand.LockSeconds with the module row.
                var hasLock = OwnerLockOption.Accepts(cmd.Command);
                DrawSendRow(cmd.Label, OwnerMoodleOverride.ForSend(plugin.Configuration, cmd),
                    trailing: hasLock ? () => OwnerLockOption.DrawStacked($"subControl_{cmd.Label}_{cmd.Command}", cmd, plugin.Configuration) : null);
            }
        }
    }

    private static string LockText(EstimatedRestraint restraint) =>
        (restraint.ExpiresAtUtc is { } until ? $"unlocks {TimeText.Until(until)}" : "locked")
        + (restraint.HasKey ? ", key" : "");

    /// Grouped per mod like the Animation module, in the Sub's manifest order. Searching opens every matching mod.
    private void DrawAnimationRows(List<QuickCommand> visible, bool searching)
    {
        // Fixed actions (Stop animation) aren't animations, so they go above the per-mod groups.
        var fixedCommands = QuickAccessMenu.FixedActions.Where(a => a.Category == "Animation").Select(a => a.Command).ToHashSet();
        foreach (var cmd in visible.Where(c => fixedCommands.Contains(c.Command)))
            DrawSendRow(cmd.Label, cmd.Command);

        foreach (var mod in visible.Where(c => !fixedCommands.Contains(c.Command)).GroupBy(c => c.GestureModName ?? "Other").OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (searching)
                ImGui.SetNextItemOpen(true);
            if (!ImGui.TreeNodeEx($"{mod.Key} ({mod.Count()})##subControlAnimMod_{mod.Key}"))
                continue;

            var rows = mod.OrderBy(c => c.GestureGroupOrder).ThenBy(c => c.GestureOptionOrder)
                .Select(c => (Cmd: c, Entry: ModuleWindow.AutoLabeledGesture(plugin.Configuration, c)))
                .ToList();

            // A big mod gets its own search box.
            var expandVariants = searching;
            if (rows.Count > ModSearchThreshold)
            {
                var modFilter = modSearches.GetValueOrDefault(mod.Key, "");
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputTextWithHint($"##subControlAnimModSearch_{mod.Key}", $"Search {mod.Key}...", ref modFilter, 128))
                    modSearches[mod.Key] = modFilter;
                var trimmed = modFilter.Trim();
                if (trimmed.Length > 0)
                    rows = rows.Where(r => r.Cmd.Label.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                        || (r.Cmd.GestureGroupName?.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
                if (rows.Count == 0)
                    IconGlyph.WrappedDisabled("No animations in this mod match.");
                expandVariants |= trimmed.Length > 0;
            }

            // Pose variants of one animation fold together. Renamed/manual entries stay their own rows.
            foreach (var variants in rows.GroupBy(r => r.Entry?.AnimationName ?? $"\u0001{r.Cmd.Label}\u0001{r.Cmd.Command}"))
            {
                var list = variants.ToList();
                if (list.Count == 1)
                {
                    var (cmd, entry) = list[0];
                    var shortLabel = entry is null ? cmd.Label : $"{entry.AnimationName} — {entry.Trigger!.Label}";
                    DrawSendRow(shortLabel, OwnerMoodleOverride.ForSend(plugin.Configuration, cmd), fullLabel: cmd.Label);
                    continue;
                }

                if (expandVariants)
                    ImGui.SetNextItemOpen(true);
                var heading = Layout.Ellipsize($"{variants.Key} ({list.Count})", ImGui.GetContentRegionAvail().X - ImGui.GetTreeNodeToLabelSpacing(), out _);
                if (!ImGui.TreeNodeEx($"{heading}##subControlAnimVariants_{mod.Key}_{variants.Key}"))
                    continue;
                foreach (var (cmd, entry) in list)
                    DrawSendRow(entry!.Trigger!.Label, OwnerMoodleOverride.ForSend(plugin.Configuration, cmd), fullLabel: cmd.Label);
                ImGui.TreePop();
            }
            ImGui.TreePop();
        }
    }

    private const int ModSearchThreshold = 15;
    private readonly Dictionary<string, string> modSearches = new();

    private void DrawCollarSection()
    {
        if (!CategoryHeader("Collar"))
            return;

        if (collarLocked)
            DrawReleaseRow("Collar unlock", "collar unlock");
        var pairing = plugin.Configuration.GetActivePairing() is { Direction: PairingDirection.OwnerSide } p ? p : null;
        if (pairing?.PeerCollars is { Count: > 0 })
            DrawSendRow("Collar lock", CollarPicker.LockCommand(pairing),
                trailing: () => CollarPicker.Draw(plugin, pairing, "subControl", Layout.Scaled(180)));
        else
            DrawSendRow("Collar lock", pairing is null ? "collar lock" : CollarPicker.LockCommand(pairing));
    }

    /// Discrete, one-shot commands only - no intensity/duration control.
    private void DrawToyControlSection()
    {
        if (!CategoryHeader("Toy Control"))
            return;

        ToyStatusView.DrawOwner(plugin.OwnerToyStatus.ForActivePairing, plugin.OwnerToyStatus.MarkForActivePairing, plugin.Configuration.GetActivePairing()?.PeerName ?? "your Sub");
        if (estimate?.LastToy is not null)
            DrawReleaseRow("Stop", ToyControlCommand.BuildStopCommand());
        foreach (var (label, command) in ToyControlQuickRows())
            DrawSendRow(label, command);
    }

    private IEnumerable<(string Label, string Command)> ToyControlQuickRows()
    {
        foreach (var name in ToyControlCommand.BuiltInPatternNames)
            yield return (char.ToUpperInvariant(name[0]) + name[1..], ToyControlCommand.BuildPatternCommand(name));
        foreach (var pattern in plugin.Configuration.ToyPatterns)
            yield return (pattern.Name, ToyControlCommand.BuildCustomSequenceCommand(pattern.Steps, pattern.Loop));
    }

    /// Saved cages with their own lock settings; those are edited in the Cage module.
    private void DrawCageSection()
    {
        var cages = plugin.Configuration.SavedCages;
        if (!CategoryHeader("Cage", cages.Count))
            return;

        foreach (var cage in cages.ToList())
        {
            var lockText = cage.LockSeconds is { } s ? $"for {TimeText.Duration(s)}" : "until you open it";
            DrawSpecRow(new SendSpec($"subControlCage_{cage.Id}", $"Cage: {cage.Name}")
            {
                Help = $"Cage your Sub in \"{cage.Name}\" ({cage.PlaceLabel}) {lockText}. If they aren't there, it waits for them.",
                Custom = SendNotice.Cage(() => CageSendAction.TrySend(plugin, cage)),
            });
        }
        DrawSpecRow(new SendSpec("subControlCageOpen", "Open cage")
        {
            Help = "Let your Sub out, or call off a cage still waiting for them.",
            Custom = SendNotice.Cage(() => CageSendAction.TryOpen(plugin)),
        }, tint: ReleaseTint);
    }

    /// Teleport has no static command text; resolved live via TeleportSendAction.
    private void DrawTeleportRow()
    {
        if (!CategoryHeader("Teleport"))
            return;
        DrawSpecRow(new SendSpec("subControlTeleport", "Teleport Sub to me")
        {
            Help = "Teleport your paired Sub to your current position.",
            Custom = SendNotice.Teleport(plugin),
        });
    }

    /// The label is shortened to fit; hovering shows the full label and the exact text that would be sent.
    /// `trailing` draws extra controls (the lock settings) on the lines below the label, inside the tile.
    private void DrawSendRow(string label, string command, string? fullLabel = null, Action? trailing = null, Vector4? tint = null) =>
        DrawSpecRow(new SendSpec($"subControl_{label}_{command}", label) { Command = command }, fullLabel, trailing, tint);

    private void DrawSpecRow(SendSpec spec, string? fullLabel = null, Action? trailing = null, Vector4? tint = null)
    {
        var gate = SendGate.Evaluate(plugin, spec);
        if (DrawRow(spec.Id, spec.Label, $"{fullLabel ?? spec.Label}\n\n{gate.Tooltip}", gate.Enabled, trailing, tint))
            SendGate.Run(plugin, spec);
    }

    private static float SendButtonSize => ImGui.GetFrameHeight();

    /// One command as a rounded tile: label on the left, `trailing` below it, Send on the right. Returns true
    /// when Send was clicked. The background goes on a lower draw channel so it can be sized after the contents.
    /// `tint` colors the tile and its Send button, for the unlock rows.
    private static bool DrawRow(string id, string label, string tooltip, bool enabled, Action? trailing = null, Vector4? tint = null)
    {
        var pad = Layout.Scaled(8f);
        var margin = Layout.Scaled(4f);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);

        ImGui.PushID(id);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(start + new Vector2(pad, margin));
        ImGui.AlignTextToFramePadding();
        var labelRoom = width - pad * 2 - SendButtonSize - ImGui.GetStyle().ItemSpacing.X;
        ImGui.TextUnformatted(Layout.Ellipsize(label, labelRoom, out _));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);

        if (trailing is not null)
        {
            // Darker than the tile, so the fields don't vanish into it.
            using var fields = ImRaii.PushColor(ImGuiCol.FrameBg, Theme.CardBg)
                .Push(ImGuiCol.FrameBgHovered, Theme.SectionBg)
                .Push(ImGuiCol.FrameBgActive, Theme.SectionBg)
                .Push(ImGuiCol.Button, Theme.Accent with { W = 0.35f })
                .Push(ImGuiCol.ButtonHovered, Theme.Accent with { W = 0.6f })
                .Push(ImGuiCol.ButtonActive, Theme.Accent with { W = 0.8f });
            ImGui.Indent(pad);
            trailing();
            ImGui.Unindent(pad);
        }
        ImGui.EndGroup();

        var min = start;
        var max = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + margin);

        // Drawn after the contents so it can sit in the middle of the tile, however many lines they took.
        ImGui.SetCursorScreenPos(new Vector2(max.X - pad - SendButtonSize, (min.Y + max.Y - SendButtonSize) / 2));
        bool clicked;
        using (ImRaii.Disabled(!enabled))
        using (tint is { } tinted
                   ? ImRaii.PushColor(ImGuiCol.Button, tinted with { W = 0.8f }).Push(ImGuiCol.ButtonHovered, tinted).Push(ImGuiCol.ButtonActive, tinted)
                   : Theme.PushPrimaryButton())
            clicked = IconGlyph.CenteredButton("send", FontAwesomeIcon.PaperPlane, SendButtonSize, new Vector4(1f, 1f, 1f, 1f));
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(tooltip);
        ImGui.PopID();

        draw.ChannelsSetCurrent(0);
        var hovered = ImGui.IsMouseHoveringRect(min, max) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        var background = tint is { } t ? t with { W = hovered ? 0.3f : 0.18f } : hovered ? Theme.TileBgHover : Theme.TileBg;
        draw.AddRectFilled(min, max, ImGui.GetColorU32(background), Theme.TileRounding);
        draw.ChannelsMerge();
        // Moves past the bottom margin, leaving the usual item spacing as the gap to the next tile.
        ImGui.SetCursorScreenPos(new Vector2(start.X, max.Y));
        ImGui.Dummy(Vector2.Zero);
        return clicked;
    }
}
