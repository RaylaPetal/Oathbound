using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Glamourer.Api.Enums;
using static Oathbound.Plugin.UI.Layout;

namespace Oathbound.Plugin.UI;

public sealed partial class ModuleWindow
{
    private void DrawFollowLeashModule()
    {
        var config = plugin.Configuration;
        DrawFixedWordRow("leashFixed",
            new FixedWordInfo("Leash", ControlWords.Leash, "Puts on a leash of your Owner's chosen length. You move freely inside it and get pulled along."),
            new FixedWordInfo("Unleash", ControlWords.Unleash, "Takes the leash off and gives you full control back."));

        using (Section.Begin("leashLimit", "Leash length"))
        {
            var follow = config.Aliases.Follow;
            var maxLength = follow.MaxLeashLengthYalms;
            ItemWidth(200);
            if (ImGui.SliderInt("Longest leash I'll accept (yalms)##subLeashMax", ref maxLength, LengthOption.MinYalms, LengthOption.MaxYalms))
            {
                follow.MaxLeashLengthYalms = Math.Clamp(maxLength, LengthOption.MinYalms, LengthOption.MaxYalms);
                config.Save();
            }
            IconGlyph.HelpMarker("A longer leash from your Owner is shortened to this.");
        }

        using (Section.Begin("leashMoodle", "Attached moodle"))
        {
            var follow = config.Aliases.Follow;
            if (DrawAttachedMoodlePicker("leash", follow.AttachedMoodle, config, out var leashMoodle))
            {
                follow.AttachedMoodle = leashMoodle;
                config.Save();
            }
        }
    }

    /// Only changes what this client draws; the leash keeps working with its line hidden.
    /// Sharing has no switch, so it's at least always said plainly.
    private void DrawSharedStatusNote()
    {
        if (plugin.SimpleHeelsIpc.IsAvailable)
            IconGlyph.WrappedDisabled("SimpleHeels is installed, so your leash and status icons are visible to Oathbound players you're synced with, and theirs to you. This can't be turned off; uninstalling SimpleHeels stops it.");
        else
            IconGlyph.WrappedDisabled("With SimpleHeels installed, your leash and status icons would be visible to Oathbound players you're synced with, and theirs to you.");
    }

    private void DrawLeashLineSection(PluginConfig config, bool isOwner)
    {
        using var box = Section.Begin("leashAppearance", "Leash line");
        DrawSharedStatusNote();
        var shown = config.ShowLeashLine;
        var rows = new List<OptionRow>
        {
            new("Show", "Only changes what you see. Hiding it doesn't release the leash.", _ =>
            {
                var showLeash = config.ShowLeashLine;
                if (ImGui.Checkbox("Show leash line", ref showLeash))
                {
                    config.ShowLeashLine = showLeash;
                    config.Save();
                }
            }),
            new("Poses", "Shows the Owner's hand closed around the leash, their arm reaching to clip it on when they stand close, and the Sub leaning when it pulls. Only on your screen: nothing is sent, and nobody is moved or turned.", _ =>
            {
                using var disabled = ImRaii.Disabled(!shown);
                var closed = config.ClosedLeashHand;
                if (ImGui.Checkbox("Closed hand on the leash", ref closed))
                {
                    config.ClosedLeashHand = closed;
                    config.Save();
                }
                var reach = config.LeashReach;
                if (ImGui.Checkbox("Reach to clip the leash on", ref reach))
                {
                    config.LeashReach = reach;
                    config.Save();
                }
                var lean = config.LeashLean;
                if (ImGui.Checkbox("Lean when the leash pulls", ref lean))
                {
                    config.LeashLean = lean;
                    config.Save();
                }
                Status.Line(plugin.LeashPoser.Status);
            }),
            new("Style", "A chain held by a handle, or a plain line. Only changes what you see.", width =>
            {
                using var disabled = ImRaii.Disabled(!shown);
                var style = (int)config.LeashStyle;
                ImGui.SetNextItemWidth(Math.Min(width, Scaled(140)));
                if (ImGui.Combo("##leashStyle", ref style, "Chain\0Line\0"))
                {
                    config.LeashStyle = (LeashStyle)style;
                    config.Save();
                }
            }),
            new("3D leash", "Experimental. Shows the leashes nearest you as a 3D model in the world instead of a drawn line. Needs Penumbra. Only on your screen: nothing is sent and no one's character is changed.", _ =>
            {
                using var disabled = ImRaii.Disabled(!shown);
                var show3D = config.Show3DLeash;
                if (ImGui.Checkbox("3D leash (experimental)", ref show3D))
                {
                    config.Show3DLeash = show3D;
                    config.Save();
                }
                Status.Line(plugin.LeashModel.Status);
            }),
            new("Over windows", "Draws the leash on top of game windows and hotbars instead of under them. Walls still hide it. Also applies to drawn restraints and cage bounds.", _ =>
            {
                using var disabled = ImRaii.Disabled(!shown);
                var overUi = config.DrawOverGameUi;
                if (ImGui.Checkbox("Draw over game windows", ref overUi))
                {
                    config.DrawOverGameUi = overUi;
                    config.Save();
                }
            }),
        };
        if (!isOwner)
            rows.Add(new("Others see", "Synced players with Oathbound and SimpleHeels see your leash. Off, a nipple chain or plug leash shows to them as a chain from your collar.", _ =>
            {
                var showIntimate = config.ShowIntimateLeashesToOthers;
                if (ImGui.Checkbox("Show intimate leashes to others", ref showIntimate))
                {
                    config.ShowIntimateLeashesToOthers = showIntimate;
                    config.Save();
                }
            }));
        rows.Add(new("Reset", "Puts brightness and opacity back to full. The leash's colours are the ones your Owner chose.", _ =>
        {
            if (ImGui.Button("Reset##leashAppearance"))
            {
                config.LeashBrightness = 1f;
                config.LeashOpacity = 1f;
                config.Save();
            }
        }));
        rows.AddRange(
        [
            new("Brightness", "How bright the line is drawn.", width =>
            {
                using var disabled = ImRaii.Disabled(!shown);
                var brightness = (int)MathF.Round(config.LeashBrightness * 100f);
                ImGui.SetNextItemWidth(Math.Min(width, Scaled(280)));
                if (ImGui.SliderInt("##leashBrightness", ref brightness, (int)(PluginConfig.MinLeashBrightness * 100f), 100, "%d%%"))
                {
                    config.LeashBrightness = brightness / 100f;
                    config.Save();
                }
            }),
            new("Opacity", "How see-through the line is.", width =>
            {
                using var disabled = ImRaii.Disabled(!shown);
                var opacity = (int)MathF.Round(config.LeashOpacity * 100f);
                ImGui.SetNextItemWidth(Math.Min(width, Scaled(280)));
                if (ImGui.SliderInt("##leashOpacity", ref opacity, (int)(PluginConfig.MinLeashOpacity * 100f), 100, "%d%%"))
                {
                    config.LeashOpacity = opacity / 100f;
                    config.Save();
                }
            }),
            new("Nipple clamps", "Moves the drawn nipple clamps if they don't sit right on a body. Ctrl+click a slider to type a value. Only changes what you see, on every Sub.", width =>
            {
                ClampSlider("Out##clampOut", config.NippleClampOut, v => config.NippleClampOut = v);
                ClampSlider("Height##clampHeight", config.NippleClampHeight, v => config.NippleClampHeight = v);
                ClampSlider("Spread##clampSpread", config.NippleClampSpread, v => config.NippleClampSpread = v);
                if (ImGui.Button("Reset##clampAdjust"))
                {
                    config.NippleClampOut = config.NippleClampHeight = config.NippleClampSpread = 0;
                    config.Save();
                }

                void ClampSlider(string label, int current, Action<int> set)
                {
                    ImGui.SetNextItemWidth(Math.Min(width, Scaled(200)));
                    if (ImGui.SliderInt(label, ref current, -PluginConfig.MaxClampAdjust, PluginConfig.MaxClampAdjust))
                    {
                        set(current);
                        config.Save();
                    }
                }
            }),
        ]);
        DrawOptionRows("leashLineOptions", rows.ToArray());
#if DEBUG
        DrawDebugLeashTest();
#endif
    }

    /// With a Sub selected, edits the leash Leash sends to them; otherwise the defaults new Subs start from.
    private IEnumerable<OptionRow> OwnerLeashLookRows(PluginConfig config, bool canSend)
    {
        if (config.ActivePairing is not { Direction: PairingDirection.OwnerSide, IsPaired: true } pairing)
        {
            yield return new("Default metal", "The metal a new Sub's leash starts with.", _ =>
            {
                var metal = config.DefaultLeashMetal;
                if (LeashPickerWindow.Swatches("defMetal", LeashPalette.PickerMetals, LeashPalette.Metals, ref metal, LeashPalette.MetalLabel))
                {
                    config.DefaultLeashMetal = metal;
                    config.Save();
                }
            });
            yield return new("Default handle", "The handle colour a new Sub's leash starts with.", _ =>
            {
                var handle = config.DefaultLeashHandle;
                if (LeashPickerWindow.Swatches("defHandle", LeashPalette.Handles.Keys, LeashPalette.Handles, ref handle, LeashPalette.MetalLabel))
                {
                    config.DefaultLeashHandle = handle;
                    config.Save();
                }
            });
            yield break;
        }

        var supportsTypes = pairing.PeerLeashTypes is not null;
        yield return new("Leash", $"The leash Leash puts on {pairing.PeerName}.", _ =>
        {
            var look = LeashPickerWindow.Remembered(config, pairing);
            if (LeashPickerWindow.TypeRadios("ownerLeashType", look.Type, type => LeashPickerWindow.UnavailableReason(pairing, type)) is { } picked)
                SaveLeashLook(config, pairing, look with { Type = picked });
        });
        yield return new("Metal", "Your Sub sees the colours you pick.", _ =>
        {
            var look = LeashPickerWindow.Remembered(config, pairing);
            var metal = look.Metal;
            using (ImRaii.Disabled(!supportsTypes))
                if (LeashPickerWindow.Swatches("ownerMetal", LeashPalette.PickerMetals, LeashPalette.Metals, ref metal, LeashPalette.MetalLabel))
                    SaveLeashLook(config, pairing, look with { Metal = metal });
        });
        yield return new("Handle", "The handle in your hand.", _ =>
        {
            var look = LeashPickerWindow.Remembered(config, pairing);
            var handle = look.Handle;
            using (ImRaii.Disabled(!supportsTypes))
                if (LeashPickerWindow.Swatches("ownerHandle", LeashPalette.Handles.Keys, LeashPalette.Handles, ref handle, LeashPalette.MetalLabel))
                    SaveLeashLook(config, pairing, look with { Handle = handle });
        });
        // Leash sends the checked one; a Sub already leashed only changes over when it's sent again.
        if (supportsTypes && plugin.OwnerStatusEstimates.For(pairing) is { Leashed: true } estimate
            && estimate.LeashLook != LeashPickerWindow.ToSend(config, pairing))
            yield return new("", "", _ =>
            {
                Status.Line(StatusKind.Info, $"{pairing.PeerName} is still wearing the {LeashPalette.TypeLabel(estimate.LeashLook.Type).ToLowerInvariant()} leash.");
                SendButton.Draw(plugin, new SendSpec("leashSwap", "Put this one on now")
                {
                    Command = OwnerMoodleOverride.ForSend(config, ControlWords.Leash, null),
                    Pairing = pairing,
                    BlockedReason = canSend ? null : "Can't send right now.",
                });
            });
        yield return new("Which leash?", "On, Leash opens a picker each time. Off, it sends the leash chosen here.", _ =>
        {
            var ask = pairing.AskLeashLook;
            if (ImGui.Checkbox($"Ask every time for {pairing.PeerName}", ref ask))
            {
                pairing.AskLeashLook = ask;
                config.Save();
            }
        });
    }

    private static void SaveLeashLook(PluginConfig config, PairingState pairing, LeashLook look)
    {
        pairing.LastLeashLook = look.Format();
        config.Save();
    }

#if DEBUG
    /// Debug builds only: draws a leash from you to your target to check the visuals. It moves no one and sends nothing.
    private void DrawDebugLeashTest()
    {
        var renderer = plugin.DebugLeashRenderer;
        ImGui.TextDisabled("Debug");
        if (renderer.DebugTarget is null)
        {
            var target = Plugin.TargetManager.Target as Dalamud.Game.ClientState.Objects.Types.ICharacter;
            using (ImRaii.Disabled(target is null))
                if (ImGui.Button("Leash my target (visual test)"))
                {
                    renderer.DebugTarget = target!.GameObjectId;
                    renderer.DebugOwner = null;
                }
            ImGui.SameLine();
            using (ImRaii.Disabled(Plugin.ObjectTable.LocalPlayer is null))
                if (ImGui.Button("Leash myself (visual test)"))
                {
                    renderer.DebugTarget = Plugin.ObjectTable.LocalPlayer!.GameObjectId;
                    renderer.DebugOwner = target?.GameObjectId;
                }
            IconGlyph.HelpMarker("Leash myself: your target holds the leash, or your own hand with nothing targeted.");
        }
        else if (ImGui.Button("Stop leash test"))
        {
            renderer.DebugTarget = null;
            renderer.DebugOwner = null;
        }

        ImGui.SameLine();
        if (ImGui.Button("Log skeleton bones"))
        {
            var who = (renderer.DebugTarget is { } id ? Plugin.ObjectTable.SearchById(id) : Plugin.ObjectTable.LocalPlayer)
                as Dalamud.Game.ClientState.Objects.Types.ICharacter;
            if (who is not null)
                Plugin.Log.Information($"Skeleton bones of the leash test's Sub: {string.Join(", ", Oathbound.Plugin.Safety.BoneLocator.AllBoneNames(who))}");
        }
        IconGlyph.HelpMarker("Writes every bone of the leash test's Sub (or you) to the Dalamud log (/xllog).");

        var length = renderer.DebugLength;
        ImGui.SetNextItemWidth(Scaled(200));
        if (ImGui.SliderInt("Test leash length##debugLength", ref length, LengthOption.MinYalms, LengthOption.MaxYalms, "%d yalms"))
            renderer.DebugLength = length;

        IconGlyph.WrappedDisabled($"Leash: {renderer.DebugStatus}");
        IconGlyph.WrappedDisabled($"Drawing: {plugin.DebugWorldStrokes.DebugState}");
        var showBones = renderer.DebugShowBones;
        if (ImGui.Checkbox("Show fitting bones and ground", ref showBones))
            renderer.DebugShowBones = showBones;
        IconGlyph.HelpMarker("Ground marks under the leash: green where the ground was found, red where it was filled in.");
        var tuning = renderer.Tuning;
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Nipple reach##debugFit", ref tuning.NippleReach, 0f, 0.5f, "%.3f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Nipple reach (IVCS)##debugFit", ref tuning.NippleReachPhysics, 0f, 0.5f, "%.3f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Ring drop##debugFit", ref tuning.NippleRingDrop, 0f, 0.4f, "%.3f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Plug depth##debugFit", ref tuning.PlugDepth, 0f, 1.5f, "%.3f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Plug drop##debugFit", ref tuning.PlugDrop, -0.3f, 0.4f, "%.3f");

        var fistTuning = plugin.LeashPoser.Tuning;
        var bodyTuning = plugin.LeashPoser.Body;
        IconGlyph.WrappedDisabled($"Characters posed last frame: {plugin.LeashPoser.Count}");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Lean##debugBody", ref bodyTuning.MaxLean, 0f, 40f, "%.0f deg");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Head back##debugBody", ref bodyTuning.HeadBack, 0f, 1f, "%.2f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Reach stop##debugBody", ref bodyTuning.ReachStop, 0f, 0.3f, "%.2f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Knuckle curl##debugFist", ref fistTuning.KnuckleCurl, -120f, 120f, "%.0f deg");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Middle curl##debugFist", ref fistTuning.MiddleCurl, -140f, 140f, "%.0f deg");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Thumb roll##debugFist", ref fistTuning.ThumbRoll, -90f, 90f, "%.0f deg");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Thumb in##debugFist", ref fistTuning.ThumbIn, -90f, 90f, "%.0f deg");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Thumb bend##debugFist", ref fistTuning.ThumbBend, -120f, 120f, "%.0f deg");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Grip along##debugFist", ref fistTuning.GripAlong, 0f, 1.5f, "%.2f");
        ImGui.SetNextItemWidth(Scaled(200));
        ImGui.SliderFloat("Grip out##debugFist", ref fistTuning.GripOut, -0.5f, 1f, "%.2f");

        var look = renderer.DebugLook;
        if (LeashPickerWindow.TypeRadios("debugLeashType", look.Type) is { } picked)
            look = look with { Type = picked };
        var metal = look.Metal;
        var handle = look.Handle;
        if (LeashPickerWindow.Swatches("debugMetal", LeashPalette.Metals.Keys, LeashPalette.Metals, ref metal, LeashPalette.MetalLabel))
            look = look with { Metal = metal };
        if (LeashPickerWindow.Swatches("debugHandle", LeashPalette.Handles.Keys, LeashPalette.Handles, ref handle, LeashPalette.MetalLabel))
            look = look with { Handle = handle };
        renderer.DebugLook = look;
    }
#endif

    private bool tieOffTimed;
    private int tieOffMinutes = 10;

    /// Tie off sends a round cage at the Owner's spot; the leash stays engaged under it and pulls again on Untie.
    private void DrawHitchingPostSection(bool canSend)
    {
        if (plugin.Configuration.ActivePairing is not { Direction: PairingDirection.OwnerSide } pairing)
            return;
        using var box = Section.Begin("leashPost", "Hitching post");
        var name = pairing.PeerName ?? "your Sub";
        if (plugin.OwnerCageStatus.HoldingPost(pairing) is { } post)
        {
            IconGlyph.WrappedDisabled($"You tied {name} to a post at {post.PlaceLabel} ({post.Radius:0} yalms of rope).");
            SendButton.Draw(plugin, new SendSpec("leashUntie", "Untie") { Custom = SendNotice.Cage(() => CageSendAction.TryOpen(plugin)) });
            IconGlyph.HelpMarker("Opens the post. If they're still on your leash, it picks them up and pulls them after you again.");
            return;
        }

        if (plugin.OwnerCageStatus.RefusalFor(pairing) is { Post: true } refusedPost)
            Status.Line(StatusKind.Error, $"{name}'s client refused the post: {refusedPost.Code.ToOwnerText()}.");

        // A leash counts once it's in the estimate: applied, unanswered, or sent to a version that doesn't confirm.
        if (plugin.OwnerStatusEstimates.For(pairing) is not { Leashed: true } estimate)
        {
            var leashMark = plugin.OwnerStatusEstimates.ForBanner(pairing)?.MarkFor("follow");
            IconGlyph.WrappedDisabled(leashMark?.State == CommandConfirmation.Waiting
                ? $"Waiting for {name}'s client to confirm the leash before you can tie them off."
                : $"Leash {name} first, then tie them off here.");
            return;
        }

        IconGlyph.WrappedDisabled($"Ties {name} to a post where you stand, with {estimate.LeashLength:0} yalms of rope. It works like a cage: they can't leave or change their permissions until you untie them. Needs their Cage permission. Panic always frees them.");
        Layout.ItemWidth(120);
        var mode = tieOffTimed ? 1 : 0;
        if (ImGui.Combo("##tieOffLock", ref mode, TieOffLockModes, TieOffLockModes.Length))
            tieOffTimed = mode == 1;
        if (tieOffTimed)
        {
            ImGui.SameLine();
            Layout.ItemWidth(80);
            if (ImGui.InputInt("min##tieOffMinutes", ref tieOffMinutes, 5, 60))
                tieOffMinutes = Math.Clamp(tieOffMinutes, 1, 7 * 24 * 60);
        }
        ImGui.SameLine();
        SendButton.Draw(plugin, new SendSpec("leashTieOff", "Tie off here")
        {
            Custom = SendNotice.Cage(() => CageSendAction.TryTieOff(plugin, (int)MathF.Round(estimate.LeashLength), tieOffTimed ? tieOffMinutes * 60 : null)),
        });
    }

    private static readonly string[] TieOffLockModes = ["Until untied", "Timed"];

    private void DrawFollowQuickSectionBody(bool canSend)
    {
        var quick = plugin.Configuration.QuickCommands.Follow;

        // Custom follow words saved by an older version are listed so they can be removed.
        using (Section.Begin("followQuickCommands", "Commands"))
        {
            var quickConfig = plugin.Configuration.QuickCommands;
            DrawCommandButtons(canSend,
                new RowCommand("Leash", ControlWords.Leash, FixedActionIds.LeashDefault, "Sent with the options below."),
                new RowCommand("Unleash", ControlWords.Unleash, FixedActionIds.UnleashDefault));

            Section.SubHeading("Leash options");
            // Used wherever the Leash command is sent.
            var leashRows = new List<OptionRow>(OwnerLeashLookRows(plugin.Configuration, canSend));
            leashRows.AddRange([
                new OptionRow("Length", "How far your Sub can move from you, in yalms. They may have set a shorter limit.", width =>
                {
                    var leashLength = quickConfig.LeashLengthYalms;
                    ImGui.SetNextItemWidth(Math.Min(width, Scaled(280)));
                    if (ImGui.SliderInt("##ownerLeashLength", ref leashLength, LengthOption.MinYalms, LengthOption.MaxYalms, "%d yalms"))
                    {
                        quickConfig.LeashLengthYalms = Math.Clamp(leashLength, LengthOption.MinYalms, LengthOption.MaxYalms);
                        plugin.Configuration.Save();
                    }
                }),
                new OptionRow("Moodle", "Which moodle goes on your Sub with the leash. \"Sub's default\" uses their own pick.", width =>
                {
                    var leashMoodle = quickConfig.LeashMoodleOverride;
                    ImGui.SetNextItemWidth(Math.Min(width, Scaled(280)));
                    OwnerMoodleOverride.Draw("leash", plugin.Configuration, ref leashMoodle, bare: true);
                    if (leashMoodle != quickConfig.LeashMoodleOverride)
                    {
                        quickConfig.LeashMoodleOverride = leashMoodle;
                        plugin.Configuration.Save();
                    }
                }),
                new OptionRow("In duties", "While your Sub is in a duty, their leash pauses as if you were apart, and picks back up once they leave. Applies from the next time you send Leash.", _ =>
                {
                    var pauseInDuties = quickConfig.PauseLeashInDuties;
                    if (ImGui.Checkbox("Pause the leash##ownerPauseLeashInDuties", ref pauseInDuties))
                    {
                        quickConfig.PauseLeashInDuties = pauseInDuties;
                        plugin.Configuration.Save();
                    }
                }),
            ]);
            DrawOptionRows("ownerLeashOptions", leashRows.ToArray());
        }

        DrawLeashHotkeySection();
        DrawHitchingPostSection(canSend);

        if (quick.Count == 0)
            return;

        using var legacyBox = Section.Begin("followQuickLegacy", "Old custom follow words");
        IconGlyph.WrappedDisabled("Saved by an older version - your Sub's plugin now only understands leash / unleash, so these can be removed.");
        foreach (var cmd in quick.ToArray())
            DrawSavedQuickRow(cmd, quick, canSend);
    }

    private static readonly string[] LeashHotkeyModeNames = ["Press to leash, press again to unleash", "Leashed only while held"];

    private void DrawLeashHotkeySection()
    {
        var config = plugin.Configuration;
        var hotkey = plugin.LeashHotkey;
        using var box = Section.Begin("leashHotkey", "Leash hotkey");
        DrawOptionRows("leashHotkeyOptions",
            new OptionRow("Key", "Leashes or unleashes the Sub selected at the top, sending the same leash as the Leash button. The game still sees the key too.", _ =>
            {
                if (hotkey.Capturing)
                {
                    ImGui.AlignTextToFramePadding();
                    Status.Line(StatusKind.Info, "Press the key to use (Escape cancels)...");
                    ContinueRowOrWrap(ButtonWidth("Cancel"));
                    if (ImGui.Button("Cancel##leashHotkeyCapture"))
                        hotkey.CancelCapture();
                    return;
                }
                var bound = config.LeashHotkey != VirtualKey.NO_KEY;
                if (ImGui.Button($"{(bound ? config.LeashHotkey.GetFancyName() : "Not set")}##leashHotkeyBind"))
                    hotkey.BeginCapture();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Click, then press the key to use.");
                if (bound)
                {
                    ContinueRowOrWrap(ButtonWidth("Clear"));
                    if (ImGui.Button("Clear##leashHotkey"))
                        hotkey.Clear();
                }
                if (hotkey.CaptureError is { } error)
                    Status.Line(StatusKind.Error, error);
            }),
            new OptionRow("Mode", "Press toggles the leash; Hold keeps your Sub leashed only while you hold the key down.", width =>
            {
                var mode = (int)config.LeashHotkeyMode;
                ImGui.SetNextItemWidth(Math.Min(width, Scaled(280)));
                if (ImGui.Combo("##leashHotkeyMode", ref mode, LeashHotkeyModeNames, LeashHotkeyModeNames.Length))
                {
                    config.LeashHotkeyMode = (LeashHotkeyMode)mode;
                    config.Save();
                }
            }));
    }
}
