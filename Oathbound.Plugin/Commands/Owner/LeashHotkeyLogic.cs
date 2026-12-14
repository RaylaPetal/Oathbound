using System;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.Commands;

public enum LeashHotkeyAction { Leash, Unleash }

/// When the leash hotkey sends what, from one key's state per frame. Sending itself is the caller's: `send` gets the
/// action and the pairing (null when no Sub is selected) and returns whether it went out.
public sealed class LeashHotkeyLogic
{
    public const long MinIntervalMs = 1000;

    private bool wasDown;
    private long? lastSendMs;
    /// The Sub a Hold-mode press leashed, owed an unleash when the key comes up.
    private Guid? heldPairing;
    private bool releaseDue;

    public void Tick(bool keyDown, bool typing, bool loggedIn, long nowMs, LeashHotkeyMode mode, Guid? selected, bool selectedLeashed,
        Func<LeashHotkeyAction, Guid?, bool> send)
    {
        var pressed = keyDown && !wasDown;
        var released = !keyDown && wasDown;
        wasDown = keyDown;
        if (!loggedIn)
        {
            heldPairing = null;
            releaseDue = false;
            return;
        }

        if (released && heldPairing is not null)
            releaseDue = true;
        // A release owed is sent even while typing: a Hold must never leave the Sub leashed by accident.
        if (releaseDue)
        {
            if (!RateAllows(nowMs))
                return;
            send(LeashHotkeyAction.Unleash, heldPairing);
            lastSendMs = nowMs;
            heldPairing = null;
            releaseDue = false;
            return;
        }

        if (!pressed || typing || !RateAllows(nowMs))
            return;
        var action = mode == LeashHotkeyMode.Press && selectedLeashed ? LeashHotkeyAction.Unleash : LeashHotkeyAction.Leash;
        if (!send(action, selected))
            return;
        lastSendMs = nowMs;
        if (mode == LeashHotkeyMode.Hold)
            heldPairing = selected;
    }

    /// A key that's already down (the one just bound) only counts once it's been let go.
    public void Prime(bool keyDown) => wasDown = keyDown;

    private bool RateAllows(long nowMs) => lastSendMs is not { } last || nowMs - last >= MinIntervalMs;
}
