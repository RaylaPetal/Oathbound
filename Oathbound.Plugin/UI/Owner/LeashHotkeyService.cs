using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using FFXIVClientStructs.FFXIV.Client.UI;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.UI;

/// The Owner's leash hotkey: sends the Leash panel's own leash / unleash to the Sub selected in the header.
/// The key isn't swallowed; the game still sees it.
public sealed class LeashHotkeyService
{
    private readonly Plugin plugin;
    private readonly LeashHotkeyLogic logic = new();

    public LeashHotkeyService(Plugin plugin) => this.plugin = plugin;

    /// Waiting for the next key pressed to bind.
    public bool Capturing { get; private set; }
    /// Why the last capture didn't bind, until the next one starts.
    public string? CaptureError { get; private set; }

    public void BeginCapture()
    {
        Capturing = true;
        CaptureError = null;
    }

    public void CancelCapture() => Capturing = false;

    public void Clear()
    {
        plugin.Configuration.LeashHotkey = VirtualKey.NO_KEY;
        plugin.Configuration.Save();
    }

    public void Tick()
    {
        var config = plugin.Configuration;
        if (Capturing)
            Capture(config);
        var key = config.LeashHotkey;
        // Still ticked with the key up while capturing or unbound, so a Hold leash already on gets its unleash.
        var down = !Capturing && key != VirtualKey.NO_KEY && Plugin.KeyState[key];
        var selected = config.ActivePairing is { Direction: PairingDirection.OwnerSide } active ? active : null;
        var leashed = down && selected is not null && plugin.OwnerStatusEstimates.For(selected) is { Leashed: true };
        logic.Tick(down, IsTyping(), Plugin.ClientState.IsLoggedIn, Environment.TickCount64, config.LeashHotkeyMode,
            selected?.Id, leashed, Send);
    }

    // Mouse buttons are what clicked the bind button, so they're never bound.
    private static readonly VirtualKey[] NotBindable =
        [VirtualKey.LBUTTON, VirtualKey.RBUTTON, VirtualKey.MBUTTON, VirtualKey.XBUTTON1, VirtualKey.XBUTTON2];

    private void Capture(PluginConfig config)
    {
        var pressed = Plugin.KeyState.GetValidVirtualKeys().FirstOrDefault(k => !NotBindable.Contains(k) && Plugin.KeyState[k]);
        if (pressed == VirtualKey.NO_KEY)
            return;
        Capturing = false;
        if (pressed == VirtualKey.ESCAPE)
            return;
        if (pressed == config.PanicHotkey)
        {
            CaptureError = $"{pressed.GetFancyName()} is your panic hotkey, so it can't also be the leash hotkey.";
            return;
        }
        config.LeashHotkey = pressed;
        config.Save();
        logic.Prime(true);
    }

    private static unsafe bool IsTyping()
    {
        if (ImGui.GetIO().WantTextInput)
            return true;
        var atk = RaptureAtkModule.Instance();
        return atk != null && atk->IsTextInputActive();
    }

    private bool Send(LeashHotkeyAction action, Guid? pairingId)
    {
        var config = plugin.Configuration;
        var pairing = pairingId is { } id ? config.Pairings.FirstOrDefault(p => p.Id == id) : null;
        var command = action == LeashHotkeyAction.Leash ? OwnerMoodleOverride.ForSend(config, ControlWords.Leash, null) : ControlWords.Unleash;
        var spec = new SendSpec("leashHotkey", action == LeashHotkeyAction.Leash ? "Leash" : "Unleash") { Command = command, Pairing = pairing };
        var gate = pairing is null ? new SendGateResult(false, SendReadiness.NoSubReason) : SendGate.Evaluate(plugin, spec);
        if (!gate.Enabled)
        {
            SendNotice.Failed($"Leash hotkey: {gate.Tooltip}", "Leash hotkey: can't send right now.");
            return false;
        }
        // Never the picker: a key press can't wait on a window.
        plugin.SendCommand(pairing!, action == LeashHotkeyAction.Leash ? LeashPickerWindow.InsertRemembered(config, pairing!, command) : command);
        return true;
    }
}
