using System;
using System.Collections.Generic;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// The Owner's leash hotkey: what each key press or release sends, in Press and Hold mode.
public class LeashHotkeyTests
{
    private static readonly Guid SubA = Guid.NewGuid(), SubB = Guid.NewGuid();

    private sealed class Driver(LeashHotkeyMode mode)
    {
        private readonly LeashHotkeyLogic logic = new();
        public readonly List<(LeashHotkeyAction Action, Guid? Pairing, long At)> Sent = new();
        public long Now = 10_000;
        public Guid? Selected = SubA;
        public bool Leashed;
        public bool Typing;
        public bool LoggedIn = true;
        public bool Blocked;

        public void Frame(bool down, long advanceMs = 16)
        {
            Now += advanceMs;
            logic.Tick(down, Typing, LoggedIn, Now, mode, Selected, Leashed, (action, pairing) =>
            {
                if (Blocked || pairing is null)
                    return false;
                Sent.Add((action, pairing, Now));
                if (pairing == Selected)
                    Leashed = action == LeashHotkeyAction.Leash;
                return true;
            });
        }

        public void Tap(long holdMs = 100)
        {
            Frame(true);
            Frame(true, holdMs);
            Frame(false);
        }

        /// Frames with the key up, so a queued release gets its chance.
        public void Wait(long ms)
        {
            for (var t = 0L; t < ms; t += 100)
                Frame(false, 100);
        }
    }

    [Fact]
    public void A_config_saved_before_the_hotkey_has_none_bound()
    {
        var config = Newtonsoft.Json.JsonConvert.DeserializeObject<PluginConfig>("{\"PanicHotkey\":0}")!;
        Assert.Equal(Dalamud.Game.ClientState.Keys.VirtualKey.NO_KEY, config.LeashHotkey);
        Assert.Equal(LeashHotkeyMode.Press, config.LeashHotkeyMode);
    }

    [Fact]
    public void Press_leashes_then_unleashes()
    {
        var d = new Driver(LeashHotkeyMode.Press);
        d.Tap();
        d.Wait(1500);
        d.Tap();

        Assert.Equal([LeashHotkeyAction.Leash, LeashHotkeyAction.Unleash], d.Sent.ConvertAll(s => s.Action));
    }

    [Fact]
    public void Press_follows_the_estimate_when_already_leashed()
    {
        var d = new Driver(LeashHotkeyMode.Press) { Leashed = true };
        d.Tap();
        Assert.Equal(LeashHotkeyAction.Unleash, Assert.Single(d.Sent).Action);
    }

    [Fact]
    public void A_held_key_counts_once_in_Press_mode()
    {
        var d = new Driver(LeashHotkeyMode.Press);
        d.Frame(true);
        for (var i = 0; i < 300; i++)
            d.Frame(true);
        Assert.Single(d.Sent);
    }

    [Fact]
    public void Hold_leashes_on_press_and_unleashes_on_release()
    {
        var d = new Driver(LeashHotkeyMode.Hold);
        d.Frame(true);
        d.Frame(true, 3000);
        d.Frame(false);

        Assert.Equal([LeashHotkeyAction.Leash, LeashHotkeyAction.Unleash], d.Sent.ConvertAll(s => s.Action));
    }

    [Fact]
    public void A_blocked_hold_sends_no_release()
    {
        var d = new Driver(LeashHotkeyMode.Hold) { Blocked = true };
        d.Frame(true);
        d.Blocked = false;
        d.Frame(true, 3000);
        d.Frame(false);
        d.Wait(2000);

        Assert.Empty(d.Sent);
    }

    [Fact]
    public void The_release_goes_to_the_Sub_the_press_leashed()
    {
        var d = new Driver(LeashHotkeyMode.Hold);
        d.Frame(true);
        d.Selected = SubB;
        d.Frame(true, 3000);
        d.Frame(false);

        Assert.Equal([(LeashHotkeyAction.Leash, SubA), (LeashHotkeyAction.Unleash, SubA)],
            d.Sent.ConvertAll(s => (s.Action, s.Pairing)));
    }

    [Fact]
    public void Typing_sends_nothing()
    {
        var d = new Driver(LeashHotkeyMode.Press) { Typing = true };
        d.Tap();
        d.Wait(1500);
        d.Tap();
        Assert.Empty(d.Sent);
    }

    [Fact]
    public void Not_logged_in_sends_nothing()
    {
        var d = new Driver(LeashHotkeyMode.Hold) { LoggedIn = false };
        d.Tap();
        Assert.Empty(d.Sent);
    }

    [Fact]
    public void No_Sub_selected_sends_nothing()
    {
        var d = new Driver(LeashHotkeyMode.Press) { Selected = null };
        d.Tap();
        Assert.Empty(d.Sent);
    }

    [Fact]
    public void A_quick_double_tap_sends_once()
    {
        var d = new Driver(LeashHotkeyMode.Press);
        d.Tap(50);
        d.Tap(50);
        Assert.Single(d.Sent);
    }

    [Fact]
    public void A_very_short_hold_unleashes_a_second_after_the_leash()
    {
        var d = new Driver(LeashHotkeyMode.Hold);
        d.Tap(250);
        Assert.Single(d.Sent);
        d.Wait(1500);

        Assert.Equal([LeashHotkeyAction.Leash, LeashHotkeyAction.Unleash], d.Sent.ConvertAll(s => s.Action));
        var gap = d.Sent[1].At - d.Sent[0].At;
        Assert.InRange(gap, LeashHotkeyLogic.MinIntervalMs, LeashHotkeyLogic.MinIntervalMs + 100);
    }

    [Fact]
    public void A_hold_release_is_sent_even_while_typing()
    {
        var d = new Driver(LeashHotkeyMode.Hold);
        d.Frame(true);
        d.Typing = true;
        d.Frame(true, 2000);
        d.Frame(false);
        Assert.Equal(LeashHotkeyAction.Unleash, d.Sent[^1].Action);
    }
}
