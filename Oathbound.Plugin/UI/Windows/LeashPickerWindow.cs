using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.UI;

/// Owner side: "Which leash?" - the type and colours a leash is sent with. Opens from any Leash send (through
/// SendGate) while "Ask every time" is on for that Sub; otherwise the leash chosen in the Follow / Leash module goes out.
public sealed class LeashPickerWindow : Window
{
    private static readonly LeashType[] Types = [LeashType.Chain, LeashType.Nipples, LeashType.Plug, LeashType.Cuffs];

    private readonly Plugin plugin;
    private PairingState? pairing;
    private string pendingCommand = "";
    private LeashType type;
    private string metal = "steel";
    private string handle = LeashPalette.DefaultHandle;
    private bool ask = true;

    public LeashPickerWindow(Plugin plugin) : base("Which leash?###OathboundLeashPicker",
        ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
    }

    /// True when a leash send was taken over: the picker opened, or the remembered look was added and sent.
    public static bool Intercept(Plugin plugin, PairingState? target, string command)
    {
        if (target is not { Direction: PairingDirection.OwnerSide } pairing || !IsPlainLeash(command))
            return false;
        if (pairing.AskLeashLook)
        {
            plugin.LeashPickerWindow.Open(pairing, command);
            return true;
        }
        if (pairing.PeerLeashTypes is null)
            return false;
        plugin.SendCommand(pairing, InsertRemembered(plugin.Configuration, pairing, command));
        return true;
    }

    /// The leash with the look last chosen for this Sub, without asking.
    /// An older Sub only gets a bare leash; a remembered type they no longer allow falls back to the Chain.
    internal static string InsertRemembered(PluginConfig config, PairingState pairing, string command) =>
        pairing.PeerLeashTypes is null || !IsPlainLeash(command) ? command : LeashLookOption.Insert(command, ToSend(config, pairing));

    /// `leash` with its own options, but not leash travel and not one that already names a look.
    private static bool IsPlainLeash(string command)
    {
        var words = command.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals(ControlWords.Leash, StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = words.Length > 1 ? words[1] : "";
        return !rest.StartsWith(CommandComposer.LeashTravelWord, StringComparison.OrdinalIgnoreCase)
            && !rest.Contains("style:", StringComparison.OrdinalIgnoreCase);
    }

    /// Only an older Sub limits the types: one without types gets the chain, and 0.3.6.0 gated each type separately.
    internal static string? UnavailableReason(PairingState pairing, LeashType type) =>
        pairing.PeerLeashTypes is null
            ? type == LeashType.Chain ? null : $"{pairing.PeerName}'s version of Oathbound only shows the chain."
            : pairing.PeerAllowsLeash(type) ? null : $"{pairing.PeerName} needs to update Oathbound for the {LeashPalette.TypeLabel(type).ToLowerInvariant()} leash.";

    internal static LeashLook ToSend(PluginConfig config, PairingState pairing) =>
        Remembered(config, pairing) is var look && pairing.PeerAllowsLeash(look.Type) ? look : look with { Type = LeashType.Chain };

    internal static LeashLook Remembered(PluginConfig config, PairingState pairing) =>
        (pairing.LastLeashLook is { } saved ? LeashLook.TryParse(saved) : null)
        ?? new LeashLook(LeashType.Chain, config.DefaultLeashMetal, config.DefaultLeashHandle);

    private void Open(PairingState target, string command)
    {
        pairing = target;
        pendingCommand = command;
        var look = Remembered(plugin.Configuration, target);
        type = target.PeerAllowsLeash(look.Type) ? look.Type : LeashType.Chain;
        metal = look.Metal;
        handle = look.Handle;
        ask = target.AskLeashLook;
        IsOpen = true;
    }

    public override void Draw()
    {
        if (pairing is not { IsPaired: true } target)
        {
            IsOpen = false;
            return;
        }
        var supportsTypes = target.PeerLeashTypes is not null;

        Section.SubHeading("Type");
        for (var i = 0; i < Types.Length; i++)
        {
            var t = Types[i];
            if (i % 2 == 1) ImGui.SameLine();
            var reason = UnavailableReason(target, t);
            var allowed = reason is null;
            using (ImRaii.Disabled(!allowed))
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Accent, t == type))
            {
                if (ImGui.Button($"{LeashPalette.TypeLabel(t)}##leashType", new Vector2(Layout.Scaled(130), 0)))
                    type = t;
            }
            if (!allowed && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(reason);
        }
        if (!supportsTypes)
            Status.Line(StatusKind.Info, $"{target.PeerName}'s version of Oathbound only shows the chain - it's sent as a plain leash.");

        using (ImRaii.Disabled(!supportsTypes))
        {
            Section.SubHeading("Metal");
            Swatches("metal", LeashPalette.PickerMetals, LeashPalette.Metals, ref metal, LeashPalette.MetalLabel);
            Section.SubHeading("Handle");
            Swatches("handle", LeashPalette.Handles.Keys, LeashPalette.Handles, ref handle, LeashPalette.MetalLabel);
        }

        ImGui.Spacing();
        ImGui.Checkbox("Ask every time", ref ask);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off: Leash sends this choice for this Sub straight away. Change it, or turn this back on, in the Follow / Leash module.");
        ImGui.SameLine(Layout.Scaled(200));
        if (ImGui.Button("Equip", new Vector2(Layout.Scaled(80), 0)))
            Equip(target, supportsTypes);
    }

    private void Equip(PairingState target, bool supportsTypes)
    {
        var look = new LeashLook(type, metal, handle);
        target.LastLeashLook = look.Format();
        target.AskLeashLook = ask;
        plugin.Configuration.Save();
        var command = supportsTypes ? LeashLookOption.Insert(pendingCommand, look) : pendingCommand;
        if (plugin.SendCommand(target, command).Failure is { } failure)
            SendNotice.Failed(OwnerSendFeedback.Explain(failure), "The leash couldn't be sent.");
        IsOpen = false;
    }

    /// One radio per type, wrapping onto the next line when the row runs out of room. Returns the clicked type.
    internal static LeashType? TypeRadios(string id, LeashType selected, Func<LeashType, string?>? disabledReason = null)
    {
        LeashType? clicked = null;
        var available = ImGui.GetContentRegionAvail().X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var used = 0f;
        foreach (var type in Types)
        {
            var label = LeashPalette.TypeLabel(type);
            var width = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;
            if (used > 0f && used + spacing + width <= available)
            {
                ImGui.SameLine();
                used += spacing + width;
            }
            else used = width;
            var reason = disabledReason?.Invoke(type);
            using (ImRaii.Disabled(reason is not null))
                if (ImGui.RadioButton($"{label}##{id}{type}", selected == type))
                    clicked = type;
            if (reason is not null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(reason);
        }
        return clicked;
    }

    /// True when the selection changed.
    internal static bool Swatches(string id, IEnumerable<string> words, IReadOnlyDictionary<string, Vector3> colors, ref string selected, Func<string, string> label)
    {
        var changed = false;
        var size = ImGui.GetFrameHeight();
        var first = true;
        foreach (var word in words)
        {
            if (!first) ImGui.SameLine();
            first = false;
            var color = colors[word];
            var start = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##{id}{word}", new Vector2(size)) && selected != word)
            {
                selected = word;
                changed = true;
            }
            var center = start + new Vector2(size / 2f);
            var draw = ImGui.GetWindowDrawList();
            draw.AddCircleFilled(center, size * 0.38f, ImGui.GetColorU32(new Vector4(color, 1f)));
            if (word == selected)
                draw.AddCircle(center, size * 0.48f, ImGui.GetColorU32(Theme.AccentHover), 0, 2f);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(label(word));
        }
        return changed;
    }
}
