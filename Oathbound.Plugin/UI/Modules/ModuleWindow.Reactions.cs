using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;
using static Oathbound.Plugin.UI.Layout;

namespace Oathbound.Plugin.UI;

/// The Reactions module. Available to both roles; nothing here involves a paired peer.
public sealed partial class ModuleWindow
{
    private ReactionRule? reactionDraft;
    private string? reactionError;
    private string reactionEmoteSearch = "";
    private string reactionGestureSearch = "";
    private string reactionModSearch = "";
    private IReadOnlyList<MoodlesStatus>? reactionMoodles;
    private Dictionary<string, string>? reactionModList;

    private static readonly string[] ReactionTriggerNames = ["Emote used on me", "Chat phrase after my trigger word"];
    private static readonly string[] ReactionDirectionNames = ["Any direction", "In front of me", "Behind me"];
    /// In GestureFacing order.
    private static readonly string[] GestureFacingNames = ["Who set it off", "My current target", "No one"];

    private static List<(uint Id, string Name, string Command)>? emoteRows;

    /// Cached once.
    private static List<(uint Id, string Name, string Command)> EmoteRows => emoteRows ??=
        Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Emote>()
            .Where(e => e.RowId > 0 && e.Name.ExtractText().Length > 0)
            .Select(e => (e.RowId, Name: e.Name.ExtractText(), Command: e.TextCommand.ValueNullable?.Command.ExtractText() ?? ""))
            .Where(e => e.Command.Length > 0)
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string EmoteLabel(uint id) =>
        EmoteRows.FirstOrDefault(e => e.Id == id) is { Name: not null } row && row.Id != 0 ? $"{row.Name} ({row.Command})" : "(no emote chosen)";

    private void DrawReactionsModule()
    {
        var config = plugin.Configuration;
        var reactions = plugin.ReactionService;
        IconGlyph.WrappedDisabled("Make your character react when someone emotes at you or says a phrase. Runs only on your client.");

        if (plugin.RuntimeState.ReactionsSuspended)
        {
            using (Section.Begin("reactionsSuspended"))
            {
                Status.Line(StatusKind.Caution, "Reactions are paused because panic was triggered. Nothing below will fire until you resume them.");
                if (ImGui.Button("Resume reactions"))
                    plugin.RuntimeState.ReactionsSuspended = false;
            }
        }

        if (reactions.ActiveMods.Count > 0)
        {
            using (Section.Begin("reactionActiveMods", "Mods turned on by reactions"))
            {
                foreach (var mod in reactions.ActiveMods.ToList())
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(mod.Name.Length > 0 ? mod.Name : mod.Directory);
                    ContinueRowOrWrap(ButtonWidth("Turn off"));
                    if (ImGui.Button($"Turn off##reactionMod{mod.ReactionId}"))
                        reactions.TurnOff(mod);
                }
            }
        }

        var items = config.Reactions.Select(r => new ListDetailItem($"reaction:{r.Id}", ReactionLabel(r), null, r.Enabled ? null : "paused",
            Tooltip: ReactionSummary(r))).ToList();
        if (reactionList.Selected == NewReactionKey)
            items.Add(new ListDetailItem(NewReactionKey, "New reaction"));

        using (Section.Begin("reactionList", "Your reactions"))
        {
            reactionList.Draw("reactions", items,
                () =>
                {
                    var newReaction = ImGui.Button("+ New##reaction");
                    TutorialService.Anchor(TutorialAnchors.ReactionNew);
                    if (!newReaction)
                        return;
                    reactionDraft = new ReactionRule();
                    reactionError = null;
                    reactionList.Select(NewReactionKey);
                },
                item => DrawReactionDetail(config, item),
                () => reactionDraft is { } d && (reactionList.Selected == NewReactionKey
                    ? d.HasAnyAction || d.Name.Trim().Length > 0
                    : config.Reactions.FirstOrDefault(r => r.Id == d.Id) is { } saved && JsonSerializer.Serialize(saved) != JsonSerializer.Serialize(d)),
                item =>
                {
                    reactionDraft = null;
                    reactionError = null;
                    if (config.Reactions.FirstOrDefault(r => $"reaction:{r.Id}" == item?.Key) is { } rule)
                        StartReactionEdit(rule);
                },
                "No reactions yet. Use + New to make one.");
        }
    }

    private readonly ListDetail reactionList = new();
    private const string NewReactionKey = "new:reaction";

    private void DrawReactionDetail(PluginConfig config, ListDetailItem? item)
    {
        if (item is null)
        {
            IconGlyph.WrappedDisabled("Choose a reaction, or use + New to make one.");
            return;
        }
        if (item.Key == NewReactionKey)
        {
            // On the "+ New" click frame the old selection's detail still draws and reloads its copy as the draft;
            // never let that copy stand in for the new reaction, or Add overwrites the saved one.
            if (reactionDraft is null || config.Reactions.Any(r => r.Id == reactionDraft.Id))
                reactionDraft = new ReactionRule();
            DrawReactionEditor(reactionDraft);
            return;
        }
        if (config.Reactions.FirstOrDefault(r => $"reaction:{r.Id}" == item.Key) is not { } rule)
            return;

        ImGui.PushID(rule.Id);
        ImGui.TextColored(Theme.AccentHover, ReactionLabel(rule));
        var enabled = rule.Enabled;
        if (ImGui.Checkbox("On##reactionEnabled", ref enabled))
        {
            rule.Enabled = enabled;
            config.Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(enabled ? "Enabled - click to pause this reaction" : "Paused - click to enable");
        ImGui.SameLine();
        if (ConfirmDelete.Button("delete", ReactionLabel(rule)))
        {
            config.Reactions.Remove(rule);
            config.Save();
            reactionDraft = null;
            reactionList.Deleted();
            ImGui.PopID();
            return;
        }
        IconGlyph.WrappedDisabled(ReactionSummary(rule) + LastFiredText(rule));
        // Save and Cancel end the edit; reopen it so the detail pane always shows the editor.
        if (reactionDraft?.Id != rule.Id)
            StartReactionEdit(rule);
        if (reactionDraft is { } draft)
            DrawReactionEditor(draft);
        ImGui.PopID();
    }

    private void StartReactionEdit(ReactionRule rule)
    {
        // Edited as a copy, so Cancel leaves the saved reaction untouched.
        reactionDraft = JsonSerializer.Deserialize<ReactionRule>(JsonSerializer.Serialize(rule));
        reactionError = null;
    }

    private string LastFiredText(ReactionRule rule)
    {
        if (plugin.ReactionService.LastFired(rule.Id) is not { } ticks)
            return "";
        var ago = TimeSpan.FromMilliseconds(Environment.TickCount64 - ticks);
        return ago.TotalMinutes < 1 ? $" - fired {(int)ago.TotalSeconds}s ago" : ago.TotalHours < 1 ? $" - fired {(int)ago.TotalMinutes}m ago" : $" - fired {(int)ago.TotalHours}h ago";
    }

    private static string ReactionLabel(ReactionRule rule) =>
        rule.Name.Trim().Length > 0 ? rule.Name.Trim()
        : rule.TriggerKind == ReactionTriggerKind.Emote ? EmoteLabel(rule.EmoteId)
        : rule.ChatPhrase.Trim().Length > 0 ? $"\"{rule.ChatPhrase.Trim()}\"" : "(no phrase set)";

    private string ReactionSummary(ReactionRule rule)
    {
        var when = rule.TriggerKind == ReactionTriggerKind.Emote
            ? $"When {(rule.AllowAnyone ? "anyone" : "a paired player")} uses {EmoteLabel(rule.EmoteId)} on me" +
              (rule.Direction == ReactionDirection.Any ? "" : rule.Direction == ReactionDirection.Behind ? " from behind" : " from the front")
            : $"When {(rule.AllowAnyone ? "anyone" : "a paired player")} says \"{plugin.Configuration.TriggerPhrase.Trim()} {rule.ChatPhrase.Trim()}\"";

        var actions = new List<string>();
        if (rule.Gesture is { } g) actions.Add($"play {g.DisplayName}{rule.Facing switch { GestureFacing.TriggerSource => " (at who set it off)", GestureFacing.NoOne => " (no facing)", _ => "" }}");
        if (rule.ItemId is > 0) actions.Add($"wear {(rule.ItemLabel.Length > 0 ? rule.ItemLabel : "an item")}");
        if (!string.IsNullOrWhiteSpace(rule.ModDirectory)) actions.Add($"turn on {(rule.ModName.Length > 0 ? rule.ModName : rule.ModDirectory)}");
        if (rule.MoodleId is not null) actions.Add($"apply {MoodlesTextFormat.StripMarkup(rule.MoodleLabel)}");
        if (rule.HasRestraint) actions.Add($"put on {ReactionRestraintName(rule) ?? $"{rule.RestraintLabel} (missing)"}");
        if (!string.IsNullOrWhiteSpace(rule.ChatMessage)) actions.Add($"say \"{rule.ChatMessage.Trim()}\"");
        return $"{when}: {(actions.Count == 0 ? "no action" : string.Join(", ", actions))} (cooldown {rule.EffectiveCooldownSeconds}s)";
    }

    private void DrawReactionEditor(ReactionRule draft)
    {
        var config = plugin.Configuration;
        var isNew = config.Reactions.All(r => r.Id != draft.Id);
        using var editor = Section.Begin("reactionEditor", isNew ? "New reaction" : "Edit reaction");

        var name = draft.Name;
        ItemWidth(260);
        if (ImGui.InputTextWithHint("Name (optional)##reaction", "Shown in the list", ref name, 64))
            draft.Name = name;

        Section.SubHeading("When");
        var kind = (int)draft.TriggerKind;
        ItemWidth(260);
        if (ImGui.Combo("Trigger##reaction", ref kind, ReactionTriggerNames, ReactionTriggerNames.Length))
            draft.TriggerKind = (ReactionTriggerKind)kind;

        if (draft.TriggerKind == ReactionTriggerKind.Emote)
        {
            if (DrawEmoteCombo("Emote##reactionTrigger", draft.EmoteId, ref reactionEmoteSearch, out var picked))
                draft.EmoteId = picked.Id;
            IconGlyph.HelpMarker("Fires when another player uses this emote while they have you targeted.");

            var direction = (int)draft.Direction;
            ItemWidth(260);
            if (ImGui.Combo("From##reactionDirection", ref direction, ReactionDirectionNames, ReactionDirectionNames.Length))
                draft.Direction = (ReactionDirection)direction;
            IconGlyph.HelpMarker("Where the other player has to stand, relative to the way you face.");
        }
        else
        {
            var trigger = config.TriggerPhrase.Trim();
            if (trigger.Length == 0)
            {
                Status.Line(StatusKind.Caution, "You don't have a trigger word yet - set one in Settings > Identity & Pairing first.");
                DrawOpenSettingsButton("Open Settings##reactionTrigger", SettingsTab.Identity);
            }
            var phrase = draft.ChatPhrase;
            ItemWidth(260);
            if (ImGui.InputTextWithHint("Phrase##reaction", "e.g. kneel", ref phrase, 64))
                draft.ChatPhrase = phrase;
            IconGlyph.HelpMarker("Fires when someone's message starts with your trigger word and this phrase.");
            if (trigger.Length > 0 && phrase.Trim().Length > 0)
                IconGlyph.WrappedDisabled($"Someone has to say: {trigger} {phrase.Trim()}");
        }

        Section.SubHeading("Who can trigger it");
        var anyone = draft.AllowAnyone ? 1 : 0;
        if (ImGui.RadioButton("Only people I'm paired with##reactionWho", ref anyone, 0))
            draft.AllowAnyone = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("Anyone##reactionWho", ref anyone, 1))
            draft.AllowAnyone = true;
        IconGlyph.HelpMarker("Paired means anyone you own or who owns you. With Anyone, strangers can set this reaction off too.");

        Section.SubHeading("Then (pick at least one)");
        DrawReactionGesture(draft);
        DrawGatedReactionAction(DependencyId.Glamourer, () => DrawReactionItem(draft));
        DrawGatedReactionAction(DependencyId.Penumbra, () => DrawReactionMod(draft));
        DrawGatedReactionAction(DependencyId.Moodles, () => DrawReactionMoodle(draft));
        DrawReactionRestraint(draft);
        DrawReactionChat(draft);

        Section.SubHeading("Cooldown");
        var cooldown = draft.CooldownSeconds;
        ItemWidth(160);
        if (ImGui.SliderInt("seconds##reactionCooldown", ref cooldown, ReactionRule.MinimumCooldownSeconds, 300))
            draft.CooldownSeconds = cooldown;
        IconGlyph.HelpMarker("The reaction won't fire again until this much time has passed since it last did.");
        if (!string.IsNullOrWhiteSpace(draft.ChatMessage) && draft.CooldownSeconds < ReactionRule.MinimumChatCooldownSeconds)
            IconGlyph.WrappedDisabled($"Reactions that reply in chat wait at least {ReactionRule.MinimumChatCooldownSeconds}s.");

        ImGui.Spacing();
        if (reactionError is { } error)
            Status.Line(StatusKind.Error, error);

        if (ImGui.Button(isNew ? "Add reaction" : "Save reaction"))
        {
            reactionError = ValidateReaction(draft);
            if (reactionError is null)
            {
                var index = config.Reactions.FindIndex(r => r.Id == draft.Id);
                if (index >= 0) config.Reactions[index] = draft;
                else config.Reactions.Add(draft);
                config.Save();
                reactionDraft = null;
                reactionList.Select($"reaction:{draft.Id}");
            }
        }
        ContinueRowOrWrap(ButtonWidth("Cancel"));
        if (ImGui.Button("Cancel##reaction"))
        {
            reactionDraft = null;
            reactionError = null;
            if (isNew)
                reactionList.Select(null);
        }
        ContinueRowOrWrap(ButtonWidth("Test actions"));
        using (ImRaii.Disabled(!draft.HasAnyAction))
        {
            if (ImGui.Button("Test actions##reaction"))
                plugin.ReactionService.Fire(draft, Plugin.TargetManager.Target);
        }
        IconGlyph.HelpMarker("Runs this reaction on yourself now. A chat message is really sent. Your current target stands in for who set it off.");
    }

    /// Null when the draft can be saved.
    private string? ValidateReaction(ReactionRule draft)
    {
        if (draft.TriggerKind == ReactionTriggerKind.Emote && draft.EmoteId == 0)
            return "Choose the emote that triggers this reaction.";
        if (draft.TriggerKind == ReactionTriggerKind.ChatPhrase)
        {
            var phrase = draft.ChatPhrase.Trim();
            if (phrase.Length == 0)
                return "Type the phrase that triggers this reaction.";
            if (PhraseCollision(phrase) is { } word)
                return $"\"{word}\" is already one of your command words, so it would also run that command. Pick a different phrase.";
        }
        if (!draft.HasAnyAction)
            return "Pick at least one thing to happen.";
        return null;
    }

    /// Those words are read as commands by the same trigger word, so a reaction must never share one.
    private string? PhraseCollision(string phrase)
    {
        var config = plugin.Configuration;
        var words = new List<string>();
        words.AddRange(config.Aliases.Titles.Select(a => a.Alias));
        words.AddRange(config.Aliases.Outfits.Select(a => a.Alias));
        words.AddRange(config.Aliases.Gestures.Select(a => a.Alias));
        words.AddRange(config.Aliases.Moodles.Select(a => a.Alias));
        words.AddRange(config.Aliases.CustomTriggers.Select(a => a.Alias));
        words.AddRange(config.RestraintMapping.Devices.Values.Select(d => d.Name));
        words.AddRange(config.RestraintMapping.ConfiguredMods.Select(m => m.Alias));

        var first = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        foreach (var candidate in new[] { phrase, first })
        {
            if (IsReserved(candidate))
                return candidate;
            if (words.Any(w => w.Trim().Length > 0 && string.Equals(w.Trim(), candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return null;
    }

    /// Each plugin-backed action is gated on its own plugin; the rest stay usable.
    private void DrawGatedReactionAction(DependencyId required, Action draw)
    {
        var blocked = DependencyGates.FeatureBlockedReason(plugin, required);
        using (ImRaii.Disabled(blocked is not null))
            draw();
        if (blocked is not null)
            Status.Line(StatusKind.Error, blocked);
    }

    private void DrawReactionGesture(ReactionRule draft)
    {
        using var _ = ImRaii.PushId("reactionGesture");
        ImGui.TextUnformatted("Play a gesture");
        var current = draft.Gesture is { } g ? g.DisplayName : "None";
        ItemWidth(260);
        if (ImGui.BeginCombo("##gesture", current))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##search", "Filter emotes...", ref reactionGestureSearch, 32);
            if (ImGui.Selectable("None", draft.Gesture is null))
                draft.Gesture = null;
            foreach (var row in FilterEmotes(reactionGestureSearch))
            {
                var command = row.Command.TrimStart('/');
                if (ImGui.Selectable($"{row.Name} ({row.Command})##{row.Id}", draft.Gesture?.SlashCommand == command))
                    draft.Gesture = new GestureTrigger { Kind = GestureTriggerKind.SlashCommand, SlashCommand = command };
            }
            ImGui.EndCombo();
        }

        var catalog = plugin.Configuration.GestureMapping.LocalCatalog;
        if (catalog.Count > 0 && DependencyGates.FeatureBlockedReason(plugin, DependencyId.Penumbra) is null)
        {
            ContinueRowOrWrap(ButtonWidth("From my animations..."));
            if (ImGui.Button("From my animations..."))
            {
                plugin.AnimationPickerWindow.Open(entry =>
                {
                    if (reactionDraft is not { } d || entry.Trigger is null) return;
                    // A modded animation needs its mod on to play, so picking one fills in both.
                    d.Gesture = entry.Trigger;
                    d.ModDirectory = entry.ModDirectory;
                    d.ModName = entry.ModName;
                    d.ModSelections = entry.GroupSelections.ToDictionary(x => x.Key, x => x.Value.ToList());
                });
            }
            IconGlyph.HelpMarker("Plays this animation, turning its mod on, when the reaction fires.");
        }

        if (draft.Gesture is not null)
        {
            var facing = (int)draft.Facing;
            ItemWidth(260);
            if (ImGui.Combo("Face##reactionFacing", ref facing, GestureFacingNames, GestureFacingNames.Length))
                draft.Facing = (GestureFacing)facing;
            IconGlyph.HelpMarker("Who the gesture is aimed at. \"Who set it off\" aims at the player who used the emote or said the phrase, or at no one if they aren't nearby. \"No one\" keeps you facing the way you are. Your own target is put back afterwards.");
        }
    }

    private void DrawReactionItem(ReactionRule draft)
    {
        using var _ = ImRaii.PushId("reactionItem");
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Put on an item");
        ImGui.SameLine();
        IconGlyph.WrappedDisabled(draft.ItemId is > 0 ? $"{draft.ItemLabel} ({draft.ItemSlot})" : "None");
        if (ImGui.Button("Choose item..."))
        {
            plugin.ItemPickerWindow.Open((itemId, itemName) =>
            {
                if (reactionDraft is not { } d || GlamourerIpc.GetItemSlot(itemId) is not { } slot) return;
                d.ItemId = itemId;
                d.ItemSlot = slot;
                d.ItemLabel = itemName;
            });
        }
        if (draft.ItemId is > 0)
        {
            ContinueRowOrWrap(ButtonWidth("Clear"));
            if (ImGui.Button("Clear"))
            {
                draft.ItemId = null;
                draft.ItemSlot = null;
                draft.ItemLabel = "";
            }
        }
        IconGlyph.HelpMarker("Put on with Glamourer and not locked. Skipped if something else holds that slot.");
    }

    private void DrawReactionMod(ReactionRule draft)
    {
        using var _ = ImRaii.PushId("reactionMod");
        ImGui.TextUnformatted("Turn on a mod");
        var current = string.IsNullOrWhiteSpace(draft.ModDirectory) ? "None" : draft.ModName.Length > 0 ? draft.ModName : draft.ModDirectory!;
        ItemWidth(260);
        if (ImGui.BeginCombo("##mod", current))
        {
            reactionModList ??= plugin.PenumbraIpc.TryGetModList() ?? new Dictionary<string, string>();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##search", "Filter mods...", ref reactionModSearch, 64);
            if (ImGui.Selectable("None", string.IsNullOrWhiteSpace(draft.ModDirectory)))
            {
                draft.ModDirectory = null;
                draft.ModName = "";
                draft.ModSelections = new();
            }
            if (reactionModList.Count == 0)
                ImGui.TextDisabled("Penumbra isn't available.");
            var search = reactionModSearch.Trim();
            foreach (var (directory, modName) in reactionModList
                         .Where(m => search.Length == 0 || m.Value.Contains(search, StringComparison.OrdinalIgnoreCase) || m.Key.Contains(search, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase).Take(200))
            {
                if (ImGui.Selectable($"{modName}##{directory}", draft.ModDirectory == directory))
                {
                    draft.ModDirectory = directory;
                    draft.ModName = modName;
                    draft.ModSelections = CurrentModOptions(directory);
                }
            }
            ImGui.EndCombo();
        }
        else
            reactionModList = null; // re-read the mod list next time the combo opens

        if (!string.IsNullOrWhiteSpace(draft.ModDirectory))
        {
            ContinueRowOrWrap(ButtonWidth("Capture current options"));
            if (ImGui.Button("Capture current options"))
                draft.ModSelections = CurrentModOptions(draft.ModDirectory!);
            var chosen = draft.ModSelections.Where(g => g.Value.Count > 0).Select(g => $"{g.Key}: {string.Join(", ", g.Value)}").ToList();
            IconGlyph.WrappedDisabled(chosen.Count == 0 ? "Options: the mod's defaults." : $"Options: {string.Join("; ", chosen)}");
        }
        IconGlyph.HelpMarker("Stays on until you turn it off in the list above, or panic. Set its options in Penumbra, then click Capture current options.");
    }

    private Dictionary<string, List<string>> CurrentModOptions(string directory)
    {
        if (plugin.PenumbraIpc.TryGetLocalPlayerCollectionId() is not { } collection)
            return new();
        var (_, selections) = plugin.PenumbraIpc.TryGetCurrentSettings(collection, directory);
        return selections?.ToDictionary(x => x.Key, x => x.Value.ToList()) ?? new();
    }

    private void DrawReactionMoodle(ReactionRule draft)
    {
        using var _ = ImRaii.PushId("reactionMoodle");
        ImGui.TextUnformatted("Apply a moodle");
        var current = draft.MoodleId is null ? "None" : MoodlesTextFormat.StripMarkup(draft.MoodleLabel);
        ItemWidth(260);
        if (ImGui.BeginCombo("##moodle", current))
        {
            reactionMoodles ??= plugin.MoodlesIpc.GetOwnStatuses() is { Status: MoodlesScanStatus.Success } result ? result.Statuses : [];
            if (ImGui.Selectable("None", draft.MoodleId is null))
            {
                draft.MoodleId = null;
                draft.MoodleLabel = "";
            }
            if (reactionMoodles.Count == 0)
                ImGui.TextDisabled("Moodles isn't available, or you have no statuses.");
            foreach (var status in reactionMoodles.OrderBy(s => MoodlesTextFormat.StripMarkup(s.Name), StringComparer.OrdinalIgnoreCase))
            {
                if (ImGui.Selectable($"{MoodlesTextFormat.StripMarkup(status.Name)}##{status.Id}", draft.MoodleId == status.Id))
                {
                    draft.MoodleId = status.Id;
                    draft.MoodleLabel = status.Name;
                }
            }
            ImGui.EndCombo();
        }
        else
            reactionMoodles = null;
        IconGlyph.HelpMarker("One of your own Moodles statuses. It lasts as long as you set it to in Moodles.");
    }

    /// Null when the reaction's restraint no longer exists (or it has none).
    private string? ReactionRestraintName(ReactionRule rule) =>
        ReactionRestraintChoices().FirstOrDefault(c => c.Kind == rule.RestraintKind && c.Id == rule.RestraintId).Name;

    /// A configured mod restraint without an item or rules can't be put on, so it isn't offered.
    private IEnumerable<(OwnRestraintKind Kind, string Id, string Name)> ReactionRestraintChoices()
    {
        var mapping = plugin.Configuration.RestraintMapping;
        foreach (var device in mapping.Devices.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            yield return (OwnRestraintKind.Device, device.Id, device.Name.Trim().Length > 0 ? device.Name.Trim() : "(unnamed restraint)");
        foreach (var mod in mapping.ConfiguredMods.Where(m => m.ItemId is not null && m.Rules.Count > 0)
                     .OrderBy(m => m.Alias.Trim().Length > 0 ? m.Alias : m.Name, StringComparer.OrdinalIgnoreCase))
            yield return (OwnRestraintKind.ConfiguredMod, mod.CatalogId, mod.Alias.Trim().Length > 0 ? mod.Alias.Trim() : mod.Name);
    }

    private void DrawReactionRestraint(ReactionRule draft)
    {
        using var _ = ImRaii.PushId("reactionRestraint");
        ImGui.TextUnformatted("Put on a restraint");
        var choices = ReactionRestraintChoices().ToList();
        var name = ReactionRestraintName(draft);
        var current = !draft.HasRestraint ? "None" : name ?? $"{draft.RestraintLabel} (missing)";
        ItemWidth(260);
        if (ImGui.BeginCombo("##restraint", current))
        {
            if (ImGui.Selectable("None", !draft.HasRestraint))
            {
                draft.RestraintKind = null;
                draft.RestraintId = "";
                draft.RestraintLabel = "";
            }
            if (choices.Count == 0)
                ImGui.TextDisabled("You have no restraints yet - make one in Restraints.");
            foreach (var choice in choices)
            {
                if (ImGui.Selectable($"{choice.Name}##{choice.Kind}{choice.Id}", draft.RestraintKind == choice.Kind && draft.RestraintId == choice.Id))
                {
                    draft.RestraintKind = choice.Kind;
                    draft.RestraintId = choice.Id;
                    draft.RestraintLabel = choice.Name;
                }
            }
            ImGui.EndCombo();
        }
        IconGlyph.HelpMarker("One of your own restraints, with its gear and all its restrictions, put on unlocked. It stays on until you take it off or panic. If you're already wearing it, nothing changes.");
        if (draft.HasRestraint && name is null)
            Status.Line(StatusKind.Caution, $"\"{draft.RestraintLabel}\" isn't one of your restraints any more, so nothing will be put on.");
        if (draft.HasRestraint && !plugin.Configuration.TosAcknowledged)
        {
            Status.Line(StatusKind.Caution, "Restraints are only put on once you accept the automation-risk acknowledgement in Settings.");
            DrawOpenSettingsButton("Open Settings##reactionRestraintTos", SettingsTab.Tos);
        }
    }

    private static void DrawReactionChat(ReactionRule draft)
    {
        using var _ = ImRaii.PushId("reactionChat");
        ImGui.TextUnformatted("Reply in chat");
        var text = draft.ChatMessage;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##chat", "e.g. /s Thank you! or /em blushes", ref text, 400))
            draft.ChatMessage = text;
        IconGlyph.HelpMarker("Sent automatically, exactly as if you typed it - start with /s, /p, /em and so on to pick the channel. This is an automatic chat reply, the kind of automation game rules frown on most; see the README.");
    }

    private static IEnumerable<(uint Id, string Name, string Command)> FilterEmotes(string search)
    {
        var s = search.Trim();
        return EmoteRows.Where(e => s.Length == 0 || e.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || e.Command.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    private static bool DrawEmoteCombo(string label, uint selected, ref string search, out (uint Id, string Name, string Command) picked)
    {
        picked = default;
        var changed = false;
        ItemWidth(260);
        if (ImGui.BeginCombo(label, selected == 0 ? "Choose an emote..." : EmoteLabel(selected)))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##search", "Filter emotes...", ref search, 32);
            foreach (var row in FilterEmotes(search))
            {
                if (ImGui.Selectable($"{row.Name} ({row.Command})##{row.Id}", row.Id == selected))
                {
                    picked = row;
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        return changed;
    }
}
