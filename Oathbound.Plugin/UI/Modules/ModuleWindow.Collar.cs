using System;
using System.Collections.Generic;
using System.Linq;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Glamourer.Api.Enums;
using static Oathbound.Plugin.UI.Layout;

namespace Oathbound.Plugin.UI;

public sealed partial class ModuleWindow
{
    private const string NewCollarKey = "new";

    private readonly ListDetail collarList = new();
    private CollarPreset? collarDraft;
    private string? collarDraftKey;

    private void DrawCollarModule()
    {
        var config = plugin.Configuration;
        IconGlyph.WrappedDisabled("Make a collar for each Owner, or one for all of them. Each Owner locks on one they may use; their default goes on when you accept the pairing.");

        if (plugin.RuntimeState.CollarForceLocked && plugin.CollarCommand.CurrentPreset is { } locked)
            Status.Line(StatusKind.Info, $"\"{locked.Name}\" is locked on. Only that Owner's \"collar unlock\" or ending that pairing releases it. Your safeword leaves the collar on.");

        using (Section.Begin("collarPresets", "Collars"))
            DrawCollarPresetList(config);
        using (Section.Begin("collarDefaults", "Default collar per Owner"))
            DrawCollarDefaults(config);
    }

    private static string CollarKey(CollarPreset preset) => $"collar:{preset.Id}";

    private List<SubOwnerPairing> SubSidePairings() =>
        plugin.Configuration.Pairings.Where(p => p is { Direction: PairingDirection.SubSide, IsPaired: true })
            .Select(p => new SubOwnerPairing(p.Id, p.PeerName ?? "Owner")).ToList();

    private readonly record struct SubOwnerPairing(Guid Id, string Name);

    private void DrawCollarPresetList(PluginConfig config)
    {
        var items = config.Collars.Presets.Select(p => new ListDetailItem(CollarKey(p), p.Name,
            Badge: AccessBadge(p),
            Marker: plugin.CollarCommand.IsLockedPreset(p.Id) ? "locked" : null,
            Icon: FontAwesomeIcon.Lock)).ToList();
        if (collarDraftKey == NewCollarKey)
            items.Add(new ListDetailItem(NewCollarKey, collarDraft?.Name is { Length: > 0 } n ? n : "New collar", Icon: FontAwesomeIcon.Plus));

        collarList.Draw("collarList", items,
            () =>
            {
                if (ImGui.Button("+ New##collarPreset"))
                {
                    collarDraft = new CollarPreset();
                    collarDraftKey = NewCollarKey;
                    collarList.Select(NewCollarKey);
                }
            },
            item => DrawCollarDetail(config, item),
            () => collarDraftKey is { } key && CollarDraftDirty(config, key),
            item => LoadCollarDraft(config, item?.Key),
            "No collars yet - use + New to make one.");
    }

    private string? AccessBadge(CollarPreset preset)
    {
        if (preset.AllOwners)
            return null;
        var names = SubSidePairings().Where(p => preset.PairingIds.Contains(p.Id)).Select(p => p.Name).ToList();
        return names.Count == 0 ? "no Owner" : string.Join(", ", names);
    }

    private void LoadCollarDraft(PluginConfig config, string? key)
    {
        collarDraftKey = key;
        collarDraft = key is null ? null
            : key == NewCollarKey ? new CollarPreset()
            : config.Collars.Presets.FirstOrDefault(p => CollarKey(p) == key)?.Clone();
    }

    private CollarPreset? SavedCollar(PluginConfig config, string key) => config.Collars.Presets.FirstOrDefault(p => CollarKey(p) == key);

    private bool CollarDraftDirty(PluginConfig config, string key)
    {
        if (collarDraft is null)
            return false;
        if (key == NewCollarKey)
            return collarDraft.Name.Trim().Length > 0 || collarDraft.IsConfigured;
        return SavedCollar(config, key) is { } saved && !SameCollar(saved, collarDraft);
    }

    private static bool SameCollar(CollarPreset a, CollarPreset b) =>
        a.Name.Trim() == b.Name.Trim() && a.ItemId == b.ItemId && a.Stain == b.Stain && a.Stain2 == b.Stain2
        && a.RingItemId == b.RingItemId && a.RingStain == b.RingStain && a.RingStain2 == b.RingStain2
        && a.MoodleStatusId == b.MoodleStatusId && SameAccess(a, b);

    private static bool SameAccess(CollarPreset a, CollarPreset b) =>
        a.AllOwners == b.AllOwners && (a.AllOwners || a.PairingIds.ToHashSet().SetEquals(b.PairingIds));

    private void DrawCollarDetail(PluginConfig config, ListDetailItem? item)
    {
        if (item is null)
        {
            IconGlyph.WrappedDisabled("Choose a collar, or use + New to make one.");
            return;
        }
        // + New changes the selection mid-frame; drawing the old item now would load it over the new draft.
        if (item.Key != collarList.Selected)
            return;
        if (collarDraftKey != item.Key || collarDraft is null)
            LoadCollarDraft(config, item.Key);
        if (collarDraft is not { } draft)
            return;

        var saved = item.Key == NewCollarKey ? null : SavedCollar(config, item.Key);
        var locked = saved is not null && plugin.CollarCommand.IsLockedPreset(saved.Id);
        var key = item.Key;

        ImGui.TextColored(Theme.AccentHover, saved?.Name ?? "New collar");
        if (saved is not null && !locked && ConfirmDelete.Button($"delete_{key}", saved.Name))
        {
            plugin.CollarCommand.DeletePreset(saved.Id);
            collarDraft = null;
            collarDraftKey = null;
            collarList.Deleted();
            return;
        }
        if (locked)
            Status.Line(StatusKind.Info, "Locked on you - its pieces and moodle can't change until it's unlocked. Who may use it still can.");

        using (ImRaii.Disabled(locked))
        {
            Section.SubHeading("Name");
            ItemWidth(220);
            var name = draft.Name;
            if (ImGui.InputText($"##collarName{key}", ref name, 60))
                draft.Name = name;
            IconGlyph.HelpMarker("What your Owner sees when they pick a collar - for example their name.");
            if (draft.Name.Trim().Length > 0 && config.Collars.NameTaken(draft.Name, saved?.Id))
                Status.Line(StatusKind.Caution, "Another collar already has this name.");

            Section.SubHeading("Neck item");
            DrawCollarPiece(key + "neck", ApiEquipSlot.Neck, "Any Neck item - it doesn't need to be owned.",
                draft.ItemId, id => { draft.ItemId = id; if (id is null) draft.Stain = draft.Stain2 = 0; }, () => (draft.Stain, draft.Stain2), (a, b) => (draft.Stain, draft.Stain2) = (a, b));

            Section.SubHeading("Ring");
            DrawCollarPiece(key + "ring", ApiEquipSlot.LFinger, "Optional ring that locks with this collar. It doesn't need to be owned.",
                draft.RingItemId, id => { draft.RingItemId = id; if (id is null) draft.RingStain = draft.RingStain2 = 0; }, () => (draft.RingStain, draft.RingStain2), (a, b) => (draft.RingStain, draft.RingStain2) = (a, b));

            Section.SubHeading("Moodle");
            var current = Guid.TryParse(draft.MoodleStatusId, out var statusId) ? new AttachedMoodleRef { StatusId = statusId, StatusName = draft.MoodleStatusName ?? "" } : null;
            if (DrawAttachedMoodlePicker($"collarMoodle{key}", current, config, out var picked))
            {
                draft.MoodleStatusId = picked?.StatusId.ToString();
                draft.MoodleStatusName = picked?.StatusName;
            }
            IconGlyph.HelpMarker(config.UseBuiltinMoodles
                ? "Optional status shown while this collar is locked; Oathbound's Collared otherwise. Your safeword leaves it on."
                : "Optional status shown while this collar is locked. Your safeword leaves it on.");
        }

        Section.SubHeading("Who may use it");
        DrawCollarAccess(key, draft, locked ? config.CollarOwningPairingId : null);

        var invalid = draft.Name.Trim().Length == 0 ? "Give it a name."
            : config.Collars.NameTaken(draft.Name, saved?.Id) ? "Another collar already has this name."
            : !draft.IsConfigured ? "Choose a Neck item or a ring."
            : null;
        var dirty = CollarDraftDirty(config, key);
        DrawSaveBar(key, dirty, invalid,
            () =>
            {
                if (locked && saved is not null)
                {
                    plugin.CollarCommand.SetAccess(saved.Id, draft.AllOwners, draft.PairingIds);
                    LoadCollarDraft(config, key);
                    return;
                }
                var toSave = draft.Clone();
                if (!plugin.CollarCommand.SavePreset(toSave))
                    return;
                var savedKey = CollarKey(toSave);
                collarList.Select(savedKey);
                LoadCollarDraft(config, savedKey);
            },
            () =>
            {
                if (key == NewCollarKey)
                {
                    collarDraft = null;
                    collarDraftKey = null;
                    collarList.Deleted();
                }
                else
                    LoadCollarDraft(config, key);
            });
    }

    private void DrawCollarPiece(string id, ApiEquipSlot slot, string help, ulong? itemId, Action<ulong?> setItem,
        Func<(byte, byte)> getStains, Action<byte, byte> setStains)
    {
        var label = itemId is { } chosen ? GetItemName(chosen) : "(none chosen)";
        TextWithActions($"Item: {label}", ButtonWidth("Choose item...") + (itemId is null ? 0 : ButtonWidth("Clear") + ImGui.GetStyle().ItemSpacing.X));
        if (ImGui.Button($"Choose item...##{id}"))
            plugin.ItemPickerWindow.Open(slot, (chosenId, _) => setItem(chosenId));
        if (itemId is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button($"Clear##{id}"))
                setItem(null);
        }
        IconGlyph.HelpMarker(help);
        if (itemId is null)
            return;
        var (stain, stain2) = getStains();
        var changed = DyePicker.Draw($"Dye 1##{id}", ref stain, Scaled(170));
        changed |= DyePicker.Draw($"Dye 2##{id}", ref stain2, Scaled(170));
        if (changed)
            setStains(stain, stain2);
    }

    /// `owner` is the pairing that locked this collar; it can't be taken off the list while locked.
    private void DrawCollarAccess(string key, CollarPreset draft, Guid? owner)
    {
        var all = draft.AllOwners;
        if (ImGui.RadioButton($"Every Owner##{key}", all))
            draft.AllOwners = true;
        ImGui.SameLine();
        if (ImGui.RadioButton($"Only these Owners##{key}", !all))
        {
            draft.AllOwners = false;
            if (owner is { } lockedBy && !draft.PairingIds.Contains(lockedBy))
                draft.PairingIds.Add(lockedBy);
        }
        if (draft.AllOwners)
            return;

        var pairings = SubSidePairings();
        if (pairings.Count == 0)
            IconGlyph.WrappedDisabled("You have no Owners yet.");
        foreach (var pairing in pairings)
        {
            var on = draft.PairingIds.Contains(pairing.Id);
            using (ImRaii.Disabled(pairing.Id == owner))
            {
                if (ImGui.Checkbox($"{pairing.Name}##{key}{pairing.Id}", ref on))
                {
                    if (on) draft.PairingIds.Add(pairing.Id);
                    else draft.PairingIds.Remove(pairing.Id);
                }
            }
            if (pairing.Id == owner && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("They locked this collar on you.");
        }
        if (draft.PairingIds.Count == 0)
            Status.Line(StatusKind.Caution, "No Owner may use this collar.");
    }

    private void DrawCollarDefaults(PluginConfig config)
    {
        var pairings = config.Pairings.Where(p => p is { Direction: PairingDirection.SubSide, IsPaired: true }).ToList();
        if (pairings.Count == 0)
        {
            IconGlyph.WrappedDisabled("Once you have an Owner, choose here which collar their \"collar lock\" and your pairing put on.");
            return;
        }
        foreach (var pairing in pairings)
        {
            var usable = config.Collars.UsableBy(pairing.Id).ToList();
            var current = plugin.CollarCommand.DefaultFor(pairing.Id);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(pairing.PeerName ?? "Owner");
            ImGui.SameLine(Scaled(160));
            ItemWidth(220);
            using (ImRaii.Disabled(usable.Count == 0))
            {
                if (ImGui.BeginCombo($"##collarDefault{pairing.Id}", current?.Name ?? "(no collar they may use)"))
                {
                    foreach (var preset in usable)
                        if (ImGui.Selectable($"{preset.Name}##{preset.Id}", preset.Id == current?.Id))
                            plugin.CollarCommand.SetDefault(pairing, preset.Id);
                    ImGui.EndCombo();
                }
            }
        }
    }

    /// The collar applies at pairing acceptance or via `collar lock`; picking a collar only appears once the Sub's
    /// catalog offers collars.
    private void DrawCollarQuickSection(bool canSend)
    {
        var pairing = plugin.Configuration.GetActivePairing() is { Direction: PairingDirection.OwnerSide } p ? p : null;
        using (Section.Begin("collarQuick"))
        {
            if (pairing?.PeerCollars is { } collars)
            {
                if (!CollarPicker.Draw(plugin, pairing, "collarModule", Scaled(220)))
                    Status.Line(StatusKind.Caution, collars.Count == 0 ? "Your Sub hasn't made a collar you may use." : "Choose a collar.");
                ImGui.SameLine();
            }
            DrawCommandButtons(canSend,
                new RowCommand("Collar lock", pairing is null ? "collar lock" : CollarPicker.LockCommand(pairing), FixedActionIds.CollarLock, "Puts the chosen collar on your Sub and locks it."),
                new RowCommand("Collar unlock", "collar unlock", FixedActionIds.CollarUnlock, "Unlocks your Sub's collar. It stays on, just unlocked."));
        }
    }
}
