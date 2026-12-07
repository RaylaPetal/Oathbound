using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Glamourer.Api.Enums;
using static Oathbound.Plugin.UI.Layout;

namespace Oathbound.Plugin.UI;

public sealed partial class ModuleWindow
{
    private string newOutfitAlias = "";
    private int newOutfitDesignIndex;
    private AttachedMoodleRef? newOutfitMoodle;

    private bool newOutfitLocked = true;

    private readonly ListDetail outfitList = new();
    private bool creatingOutfitAlias;
    private const string NewOutfitKey = "new:outfit";

    private void DrawWardrobeModule()
    {
        var config = plugin.Configuration;
        IconGlyph.WrappedDisabled("Design folders and scanning live in the Sync module. Define your outfit aliases below.");

        using (Section.Begin("outfitFixed", "Fixed words"))
        {
            DrawFixedWord("Unlock outfit", ControlWords.Unlock);
            IconGlyph.HelpMarker("The word your Owner sends to unlock your outfit. Releases the current outfit's locks and its attached moodle - your look stays as it is. It can't be renamed.");
        }

        var outfits = config.Aliases.Outfits;
        var items = outfits.Select((o, i) => new ListDetailItem($"alias:{i}", o.Alias, o.Locked ? "locked" : null)).ToList();
        if (creatingOutfitAlias)
            items.Add(new ListDetailItem(NewOutfitKey, "New outfit alias"));

        using (Section.Begin("outfitAliases", "Your outfit aliases"))
        {
            outfitList.Draw("outfits", items, DrawOutfitToolbar, item => DrawOutfitDetail(config, item),
                () => outfitList.Selected == NewOutfitKey && newOutfitAlias.Trim().Length > 0,
                item =>
                {
                    if (item?.Key != NewOutfitKey)
                        creatingOutfitAlias = false;
                },
                "No outfit aliases yet. Use + New to add one.");
        }
    }

    private void DrawOutfitToolbar()
    {
        if (!ImGui.Button("+ New##outfitAlias"))
            return;
        creatingOutfitAlias = true;
        newOutfitAlias = "";
        newOutfitMoodle = null;
        newOutfitLocked = true;
        outfitList.Select(NewOutfitKey);
    }

    private void DrawOutfitDetail(PluginConfig config, ListDetailItem? item)
    {
        var designs = config.WardrobeMapping.LocalDesigns.Values.ToList();
        var designNames = designs.Select(d => d.Name).ToArray();
        if (item is null)
        {
            IconGlyph.WrappedDisabled("Choose an outfit alias, or use + New to add one.");
            return;
        }

        if (item.Key == NewOutfitKey)
        {
            DrawOutfitAddForm(config, designs, designNames);
            return;
        }

        var outfits = config.Aliases.Outfits;
        if (!int.TryParse(item.Key["alias:".Length..], out var index) || index >= outfits.Count)
            return;
        var o = outfits[index];
        ImGui.PushID($"outfitAlias_{index}");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.AccentHover, o.Alias);
        ImGui.SameLine();
        if (ConfirmDelete.Button("delete", o.Alias))
        {
            outfits.RemoveAt(index);
            config.Save();
            outfitList.Deleted();
            ImGui.PopID();
            return;
        }

        if (DrawDeferredTextInput("Alias##outfitAliasEdit", (o, "alias"), o.Alias, 32, out var aliasBuffer) && aliasBuffer.Trim().Length > 0 && !IsReserved(aliasBuffer))
        {
            o.Alias = aliasBuffer.Trim();
            config.Save();
        }
        IconGlyph.HelpMarker("Short word your Owner sends to apply this outfit.");

        var designIndex = designs.FindIndex(d => d.DesignId == o.DesignId);
        if (designs.Count > 0 && ImGui.Combo("Design##outfitAliasEdit", ref designIndex, designNames, designNames.Length) && designIndex >= 0)
        {
            o.DesignId = designs[designIndex].DesignId;
            o.DesignName = designs[designIndex].Name;
            config.Save();
        }
        if (designIndex < 0)
            IconGlyph.WrappedDisabled($"Design: {o.DesignName} (not in the latest scan)");

        var locked = o.Locked;
        if (ImGui.Checkbox("Lock##outfitAliasEdit", ref locked))
        {
            o.Locked = locked;
            config.Save();
        }
        IconGlyph.HelpMarker("Locks the design's slots so only an unlock can change them.");

        if (DrawAttachedMoodlePicker($"outfitAlias_{index}", o.AttachedMoodle, config, out var aliasMoodle))
        {
            o.AttachedMoodle = aliasMoodle;
            config.Save();
        }
        ImGui.PopID();
    }

    private void DrawOutfitAddForm(PluginConfig config, List<WardrobeDesignEntry> designs, string[] designNames)
    {
        if (designs.Count == 0)
        {
            DrawGoToSyncTabPrompt("No scanned designs yet.");
            return;
        }

        using (Section.Begin("outfitAdd", "Add an outfit alias"))
        {
            newOutfitDesignIndex = Math.Clamp(newOutfitDesignIndex, 0, designNames.Length - 1);
            ImGui.InputText("Alias##newOutfit", ref newOutfitAlias, 32);
            IconGlyph.HelpMarker("Short word your Owner sends to apply this outfit.");
            ImGui.Combo("Design##newOutfit", ref newOutfitDesignIndex, designNames, designNames.Length);
            IconGlyph.HelpMarker("The Glamourer design this alias applies. Rescan if it's missing.");
            if (DrawAttachedMoodlePicker("newOutfit", newOutfitMoodle, config, out var pickedOutfitMoodle, width: null))
                newOutfitMoodle = pickedOutfitMoodle;
            ImGui.Checkbox("Lock##newOutfit", ref newOutfitLocked);
            IconGlyph.HelpMarker("Locks the design's slots so only an unlock can change them.");
            DrawReservedWordWarning(newOutfitAlias);
            if (ImGui.Button("Add outfit alias") && newOutfitAlias.Trim().Length > 0 && !IsReserved(newOutfitAlias))
            {
                var design = designs[newOutfitDesignIndex];
                config.Aliases.Outfits.Add(new OutfitAliasDefinition
                {
                    Alias = newOutfitAlias.Trim(),
                    DesignId = design.DesignId,
                    DesignName = design.Name,
                    Locked = newOutfitLocked,
                    AttachedMoodle = newOutfitMoodle,
                });
                config.Save();
                newOutfitAlias = "";
                newOutfitMoodle = null;
                creatingOutfitAlias = false;
                outfitList.Select($"alias:{config.Aliases.Outfits.Count - 1}");
            }
        }
    }

    private void DrawOutfitQuickSection(bool canSend)
    {
        DrawOutfitQuickSectionBody(canSend);
    }

    private void DrawOutfitQuickSectionBody(bool canSend)
    {
        var quick = plugin.Configuration.QuickCommands.Outfits;
        DrawCommandRow("outfitQuickFixed", canSend, new RowCommand("Unlock outfit", "outfit unlock", FixedActionIds.UnlockOutfit, "Lets your Sub change outfits again."));
        DrawOutfitStripSection(canSend);

        if (quick.Count == 0)
        {
            DrawGoToSyncTabPrompt("No outfits imported yet.");
            return;
        }

        using var _ = Section.Begin("outfitQuickList", "Your Sub's outfits");
        DrawSavedQuickListDetail("outfitQuick", quick, canSend,
            cmd => new ListDetailItem("", cmd.Label, OwnerLockOption.IsOutfitNotLocked(cmd) ? "not locked" : null),
            "No outfits imported yet.");
    }

    private const string OutfitStripNeedsUpdate = "Your Sub's Oathbound needs an update to strip pieces.";

    /// One piece at a time only: there is deliberately no button that strips every slot.
    private void DrawOutfitStripSection(bool canSend)
    {
        using var _ = Section.Begin("outfitStrip", "Strip pieces");
        var pairing = plugin.Configuration.GetActivePairing() is { Direction: PairingDirection.OwnerSide, IsPaired: true } p ? p : null;
        var supported = pairing?.PeerOutfitStrip == true;
        if (pairing is not null && !supported)
        {
            Status.Line(StatusKind.Caution, OutfitStripNeedsUpdate);
            return;
        }
        var blocked = !canSend ? SendReadiness.NoSubReason : null;
        var stripped = (pairing is null ? null : plugin.OwnerStatusEstimates.ForBanner(pairing)?.StrippedSlots)
            ?? new HashSet<ApiEquipSlot>();

        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var labelWidth = GearSlots.Strippable.Max(s => ImGui.CalcTextSize(StripSlotLabel(s)).X);
        var rowWidth = labelWidth + spacing + ActionsWidth("Strip") + spacing + ImGui.CalcTextSize(StripOffTag).X;
        var startX = ImGui.GetCursorPosX();
        var fullWidth = ImGui.GetContentRegionAvail().X;
        var columnGap = Scaled(24);
        // Gear on the left, accessories on the right, like the game's character panel; one column when narrow.
        var twoColumns = fullWidth >= rowWidth * 2 + columnGap;
        var half = GearSlots.Strippable.Count / 2;

        if (twoColumns)
        {
            for (var i = 0; i < half; i++)
            {
                DrawStripRow(GearSlots.Strippable[i], startX, labelWidth, stripped, blocked);
                ImGui.SameLine(startX + rowWidth + columnGap);
                DrawStripRow(GearSlots.Strippable[i + half], startX + rowWidth + columnGap, labelWidth, stripped, blocked);
            }
        }
        else
        {
            foreach (var slot in GearSlots.Strippable)
                DrawStripRow(slot, startX, labelWidth, stripped, blocked);
        }

        ImGui.Spacing();
        var count = stripped.Count;
        var dressAllWidth = ActionsWidth("Dress all");
        if (count > 0)
        {
            ImGui.AlignTextToFramePadding();
            Status.Inline(StatusKind.Info, count == 1 ? "1 piece off" : $"{count} pieces off");
            ImGui.SameLine();
        }
        // Always available: the estimate can miss a piece the Sub put back on (or didn't) themselves.
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), startX + fullWidth - dressAllWidth));
        SendButton.Draw(plugin, new SendSpec("outfitDressAll", "Dress all")
        {
            Command = plugin.CommandComposer.OutfitDress(null),
            Help = "Puts back every piece you took off.",
            BlockedReason = blocked,
        });
    }

    private const string StripOffTag = "off";

    private static string StripSlotLabel(ApiEquipSlot slot)
    {
        var name = GearSlots.SlotName(slot);
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// One button per slot, following the estimate: Strip while the piece is on, Dress once it's off.
    private void DrawStripRow(ApiEquipSlot slot, float x, float labelWidth, IReadOnlySet<ApiEquipSlot> stripped, string? blocked)
    {
        var name = GearSlots.SlotName(slot);
        var word = GearSlots.WireWord(slot);
        var isStripped = stripped.Contains(slot);
        ImGui.SetCursorPosX(x);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(StripSlotLabel(slot));
        ImGui.SameLine(x + labelWidth + ImGui.GetStyle().ItemSpacing.X);
        var spec = isStripped
            ? new SendSpec($"outfitDress_{word}", "Dress")
            {
                Command = plugin.CommandComposer.OutfitDress(slot),
                Help = $"Puts back what your Sub wore on {name} before you took it off.",
                BlockedReason = blocked,
            }
            : new SendSpec($"outfitStrip_{word}", "Strip")
            {
                Command = plugin.CommandComposer.OutfitStrip(slot),
                Help = $"Takes off your Sub's {name} and keeps it off until you dress them, unlock or revert.",
                BlockedReason = blocked,
            };
        SendButton.Draw(plugin, spec);
        if (isStripped)
        {
            ImGui.SameLine();
            Status.Inline(StatusKind.Info, StripOffTag);
        }
    }
}
