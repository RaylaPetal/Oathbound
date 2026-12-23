using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glamourer.Api.Enums;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Safety;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.UI;
using Oathbound.Plugin.Relay;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace Oathbound.Plugin.Commands;

/// The peer's role in the pairing that just ended, so the header can say "your Sub" or "your Owner".
public readonly record struct PeerUnpairedNotice(PluginRole PeerRole);

/// The rulebook's reserved Owner command words, gated by the rulebook itself.
public interface IRulebookCommandSink
{
    LocalTestResult DeckDraw(string rest, PairingState? sourcePairing);
    LocalTestResult Ledger(string rest, PairingState? sourcePairing);
    LocalTestResult Ladder(string rest, PairingState? sourcePairing);
}

/// Runs what a paired peer sends over the live relay channel (collar/relay-messaging): commands from an Owner go
/// through the Sub's normal dispatch, and notices to their handlers. The only game chat it reads is dice roll lines.
public sealed class ChatCommandListener : IDisposable
{
    private const string CatalogPermissionDeniedKeyword = "collarcatalogdenied";
    private const string LeashOffNoticeKeyword = CommandComposer.LeashOffNoticeKeyword;

    /// First tokens that route to the Owner's override grammar; Sub aliases can't use them.
    public static readonly string[] ReservedCategoryWords = ["title", "outfit", "gesture", "collar", "moodle", "restraint", "toy", "customtrigger", "teleport", "cage",
        Rulebook.ConsequenceValidator.DeckWord, Rulebook.ConsequenceValidator.LedgerWord];

    /// Set once by Plugin; the rulebook service is built after this listener.
    public IRulebookCommandSink? RulebookSink { get; set; }

    /// Set once by Plugin.
    public CageService? Cage { get; set; }

    /// Set once by Plugin: whether a plugin or app a command needs answers right now.
    public Func<DependencyId, bool> DependencyReady { get; set; } = static _ => true;

    /// Set once by Plugin. Sub side: answers each receipt-asking Owner command.
    public CommandReceiptSender? Receipts { get; set; }

    /// Set once by Plugin. Owner side: reads the Sub's apply receipts.
    public OwnerReceiptTracker? OwnerReceipts { get; set; }

    /// Set once by Plugin.
    public OwnerSafewordAlerts? SafewordAlerts { get; set; }

    /// A paired Owner's command applied on this client.
    public event Action? CommandApplied;

    /// Set once by Plugin.
    public Games.GamesService? Games { get; set; }

    /// A rulebook or oath decision from the Sub of an Owner-side pairing, with the text after the keyword.
    public event Action<PairingState, string>? DecisionReceived;

    /// A verified grant-leave notice from the Owner of this Sub-side pairing.
    public event Action<PairingState>? GrantLeaveReceived;

    /// An Owner on an older plugin asked for this Sub's catalog; it is answered through the mailbox.
    public event Action<PairingState>? CatalogRequestReceived;

    private readonly PluginConfig config;
    private readonly PeerMessenger messenger;
    private readonly TitleCommand title;
    private readonly OutfitCommand outfit;
    private readonly GestureCommand gesture;
    private readonly FollowCommand follow;
    private readonly CollarCommand collar;
    private readonly MoodlesCommand moodles;
    private readonly RestraintCommand restraints;
    private readonly ToyControlCommand toyControl;
    private readonly CustomTriggerCommand customTriggers;
    private readonly TeleportCommand teleport;
    private readonly LeashOffNotifier leashOffNotifier;
    private readonly OwnerStatusEstimateTracker estimates;

    private readonly Dictionary<Guid, PeerUnpairedNotice> peerUnpairedNotices = new();
    public IReadOnlyDictionary<Guid, PeerUnpairedNotice> PeerUnpairedNotices => peerUnpairedNotices;
    public event Action? PeerUnpairedNoticeChanged;

    public void DismissPeerUnpairedNotice(Guid pairingId)
    {
        if (peerUnpairedNotices.Remove(pairingId))
            PeerUnpairedNoticeChanged?.Invoke();
    }

    /// The peer ended this pairing (seen from the relay); the header says so until dismissed.
    public void NotePeerUnpaired(PairingState pairing)
    {
        var peerRole = pairing.Direction == PairingDirection.OwnerSide ? PluginRole.Sub : PluginRole.Owner;
        peerUnpairedNotices[pairing.Id] = new PeerUnpairedNotice(peerRole);
        PeerUnpairedNoticeChanged?.Invoke();
    }

    public ChatCommandListener(PluginConfig config, PeerMessenger messenger, TitleCommand title, OutfitCommand outfit, GestureCommand gesture, FollowCommand follow, CollarCommand collar, MoodlesCommand moodles, RestraintCommand restraints, ToyControlCommand toyControl, CustomTriggerCommand customTriggers, TeleportCommand teleport, LeashOffNotifier leashOffNotifier, OwnerStatusEstimateTracker estimates)
    {
        this.config = config;
        this.messenger = messenger;
        this.title = title;
        this.outfit = outfit;
        this.gesture = gesture;
        this.follow = follow;
        this.collar = collar;
        this.moodles = moodles;
        this.restraints = restraints;
        this.toyControl = toyControl;
        this.customTriggers = customTriggers;
        this.teleport = teleport;
        this.leashOffNotifier = leashOffNotifier;
        this.estimates = estimates;

        messenger.FrameAccepted += OnFrame;
        Plugin.ChatGui.ChatMessage += OnChatMessage;
    }

    public void Dispose()
    {
        messenger.FrameAccepted -= OnFrame;
        Plugin.ChatGui.ChatMessage -= OnChatMessage;
    }

    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message)
    {
        if (Games is { } games && global::Oathbound.Plugin.Games.RollReader.TryRead(message, out var roll))
            games.OnRollLine(roll);
    }

    private void OnFrame(PairingState pairing, PeerMessagePlaintext message, long seq)
    {
        var text = message.Text.Trim();
        if (message.Kind == PeerMessagePlaintext.NoticeKind)
        {
            if (!(TryHandleCatalogRequestMessage(text, pairing)
                || TryHandleCatalogPermissionDeniedMessage(text, pairing)
                || TryHandleLeashOffNoticeMessage(text, pairing)
                || TryHandleStruggleNoticeMessage(text, pairing)
                || TryHandleSafewordNoticeMessage(text, pairing)
                || TryHandleGrantLeaveMessage(text, pairing)
                || TryHandlePresenceMessage(text, pairing)
                || TryHandleReceiptMessage(text, pairing)
                || TryHandleDecisionMessage(text, pairing)
                || TryHandleGameMessage(text, pairing)))
                Plugin.Log.Information("A notice from a paired peer wasn't recognized; their version may be newer.");
            return;
        }

        // Only a Sub-side pairing takes commands.
        if (pairing.Direction != PairingDirection.SubSide)
            return;
        var asksReceipt = message.AsksReceipt;
        if (text.Length == 0)
        {
            if (asksReceipt)
                Receipts?.Add(pairing, seq, RefusalCode.Unsupported);
            return;
        }

        var who = pairing.PeerName ?? "Your Owner";
        if (message.Character is not { } sender || !pairing.IsConfirmedCharacter(sender.Name, sender.World))
        {
            var from = message.Character is { } c ? $"{c.Name}@{c.World}" : "a character";
            Plugin.Log.Information($"Command ignored: sent from {from}, which isn't a confirmed character of that Owner.");
            OathboundChat.Print(Sentence($"{who}'s command didn't apply: it was sent from {from}, which you haven't confirmed as theirs"));
            if (asksReceipt)
                Receipts?.Add(pairing, seq, RefusalCode.Unconfirmed);
            return;
        }
        who = sender.Name;

        LocalTestResult outcome;
        try
        {
            outcome = ResolveFromPairing(text, pairing);
            Plugin.Log.Information($"Command dispatch: {outcome.Message}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"Failed to apply \"{text}\" from a paired Owner.");
            outcome = LocalTestResult.Fail(ex.Message, $"sent \"{text}\", but it failed on your side", RefusalCode.Failed);
        }

        if (asksReceipt)
            Receipts?.Add(pairing, seq, outcome.Success ? null : outcome.ReceiptCode);

        if (outcome.Success)
            CommandApplied?.Invoke();

        OathboundChat.Print(Sentence(outcome.Feedback is { } feedback
            ? $"{who} {feedback}"
            : outcome.Success ? $"{who}: {outcome.Message}" : $"{who}'s command didn't apply: {outcome.Message}"));
    }

    /// Only from the Sub of an Owner-side pairing; OwnerReceiptTracker checks each seq against what it sent.
    private bool TryHandleReceiptMessage(string text, PairingState from)
    {
        if (!text.StartsWith(CommandComposer.ReceiptNoticeKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        if (from is { IsPaired: true, Direction: PairingDirection.OwnerSide } ownerPairing)
            OwnerReceipts?.OnReceipt(ownerPairing, text[CommandComposer.ReceiptNoticeKeyword.Length..]);
        else
            Plugin.Log.Warning("Receipt ignored: it came on a pairing where this install isn't the Owner.");
        return true;
    }

    /// The Sub's rulebook or oath decision; only from the Sub of an Owner-side pairing.
    private bool TryHandleDecisionMessage(string text, PairingState from)
    {
        if (!text.StartsWith(CommandComposer.DecisionNoticeKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        if (from is { IsPaired: true, Direction: PairingDirection.OwnerSide } ownerPairing)
            DecisionReceived?.Invoke(ownerPairing, text[CommandComposer.DecisionNoticeKeyword.Length..].Trim());
        else
            Plugin.Log.Warning("Decision notice ignored: it came on a pairing where this install isn't the Owner.");
        return true;
    }

    /// Ends with exactly one sentence mark.
    private static string Sentence(string text)
    {
        var trimmed = text.TrimEnd();
        return trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?') ? trimmed : trimmed + ".";
    }

    /// Only an Owner from before mailbox receipts sends this; the request id is never fetched, the mailbox answers it.
    private bool TryHandleCatalogRequestMessage(string text, PairingState from)
    {
        if (!text.StartsWith(CommandComposer.CatalogRequestKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        if (from.Direction == PairingDirection.SubSide)
            CatalogRequestReceived?.Invoke(from);
        return true;
    }

    /// Recognized so it isn't reported as unknown; this version never sends a catalog request to be denied.
    private static bool TryHandleCatalogPermissionDeniedMessage(string text, PairingState from) =>
        text.StartsWith(CatalogPermissionDeniedKeyword, StringComparison.OrdinalIgnoreCase);

    /// Either side of a pairing; GamesService checks it against the invite or session.
    private bool TryHandleGameMessage(string text, PairingState from)
    {
        if (Games is not { } games || !text.StartsWith(global::Oathbound.Plugin.Games.GamesService.Keyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        return games.HandleFrame(from, text);
    }

    /// The Owner's "Grant leave" press, from the Owner of this Sub-side pairing.
    private bool TryHandleGrantLeaveMessage(string text, PairingState from)
    {
        if (!text.Equals(CommandComposer.GrantLeaveKeyword, StringComparison.OrdinalIgnoreCase))
            return false;
        if (from.Direction == PairingDirection.SubSide)
            GrantLeaveReceived?.Invoke(from);
        return true;
    }

    /// A presence rule's Owner-written message, from this Owner's Sub; shown as an Oathbound line.
    private bool TryHandlePresenceMessage(string text, PairingState from)
    {
        if (!text.StartsWith(CommandComposer.PresenceMessageKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        var said = text[CommandComposer.PresenceMessageKeyword.Length..].Trim();
        if (said.Length > 0 && from.Direction == PairingDirection.OwnerSide)
            OathboundChat.Print($"{from.PeerName}: {said}");
        return true;
    }

    /// Only from the Sub of an Owner-side pairing.
    private bool TryHandleStruggleNoticeMessage(string text, PairingState from)
    {
        if (!text.StartsWith(CommandComposer.StruggleNoticeKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        var (word, restraint) = SplitFirstToken(text[CommandComposer.StruggleNoticeKeyword.Length..].Trim());
        var usedKey = word.Equals(CommandComposer.StruggleKeyWord, StringComparison.OrdinalIgnoreCase);
        if (!usedKey && !word.Equals(CommandComposer.StruggleFreeWord, StringComparison.OrdinalIgnoreCase))
            return true;
        if (restraint.Length == 0 || from is not { IsPaired: true, Direction: PairingDirection.OwnerSide } ownerPairing)
            return true;
        estimates.MarkUnrestrained(ownerPairing.Id, restraint);
        var what = restraint;
        Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title = usedKey ? "Key used" : "Struggled free",
            Content = usedKey ? $"{ownerPairing.PeerName} used the key on {what}." : $"{ownerPairing.PeerName} struggled free of {what}.",
            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Warning,
        });
        return true;
    }

    /// `collarsafeword panic <at>`, only from the Sub of an Owner-side pairing.
    private bool TryHandleSafewordNoticeMessage(string text, PairingState from)
    {
        if (!text.StartsWith(CommandComposer.SafewordNoticeKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;
        var (moodWord, rest) = SplitFirstToken(text[CommandComposer.SafewordNoticeKeyword.Length..].Trim());
        if (!CommandComposer.IsSafewordWord(moodWord) || !long.TryParse(SplitFirstToken(rest).First, out var at) || at <= 0)
            return true;
        if (from is not { IsPaired: true, Direction: PairingDirection.OwnerSide } ownerPairing)
            return true;
        SafewordAlerts?.Accept(ownerPairing, at);
        return true;
    }

    /// Runs a rulebook consequence through the same dispatch as a command from `pairing`, so every permission check
    /// applies. Re-checks the allowlist here too, so nothing outside it can run even from a tampered config.
    public LocalTestResult RunRulebookCommand(string commandText, PairingState pairing)
    {
        if (Rulebook.ConsequenceValidator.Check(commandText) is { } refused)
            return LocalTestResult.Fail(refused);
        try
        {
            return ResolveFromPairing(commandText.Trim(), pairing);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "A rulebook consequence threw.");
            return LocalTestResult.Fail($"Threw an exception: {ex.Message}");
        }
    }

    /// An outfit applied while this runs counts as that pairing's Owner's, which a Keep it on oath holds the Sub to,
    /// and a restraint lock it sets is theirs, so a struggle escape is reported to them.
    private LocalTestResult ResolveFromPairing(string commandText, PairingState sourcePairing)
    {
        outfit.CommandSourcePairingId = sourcePairing.Id;
        restraints.PendingLockPairingId = sourcePairing.Id;
        try
        {
            return Resolve(commandText, sourcePairing);
        }
        finally
        {
            outfit.CommandSourcePairingId = null;
            restraints.PendingLockPairingId = null;
            restraints.PendingStruggle = default;
        }
    }

    /// Only from the Sub of an Owner-side pairing. The Owner is told only if their estimate still showed the Sub leashed.
    private bool TryHandleLeashOffNoticeMessage(string text, PairingState from)
    {
        if (!text.StartsWith(LeashOffNoticeKeyword + " ", StringComparison.OrdinalIgnoreCase))
            return false;

        var (word, rest) = SplitFirstToken(text[LeashOffNoticeKeyword.Length..].Trim());
        var on = word.Equals(CommandComposer.LeashOnWord, StringComparison.OrdinalIgnoreCase);
        var paused = word.Equals(CommandComposer.LeashPausedWord, StringComparison.OrdinalIgnoreCase);
        var teleportFailed = word.Equals(CommandComposer.TeleportFailedWord, StringComparison.OrdinalIgnoreCase);
        if (!on && !paused && !teleportFailed && !word.Equals(CommandComposer.LeashOffWord, StringComparison.OrdinalIgnoreCase))
            return true;
        if (from is not { IsPaired: true, Direction: PairingDirection.OwnerSide } ownerPairing)
            return true;

        if (paused || teleportFailed)
        {
            // Neither changes the estimate: a paused leash is still on.
            var code = TeleportRefusalExtensions.FromNoticeWord(SplitFirstToken(rest).First);
            Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = paused ? "Leash paused" : "Teleport didn't happen",
                Content = paused
                    ? $"{ownerPairing.PeerName}'s leash is paused: {code.ToOwnerText()}"
                    : $"Couldn't bring {ownerPairing.PeerName} to you: {code.ToOwnerText()}",
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
            });
            return true;
        }

        if (on)
        {
            estimates.MarkLeashed(ownerPairing.Id);
            Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = "Leashed",
                Content = $"Your presence rule leashed {ownerPairing.PeerName} to you.",
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
            });
            return true;
        }

        var reason = LeashEndExtensions.FromNoticeWord(SplitFirstToken(rest).First);
        if (!estimates.MarkUnleashed(ownerPairing.Id))
            return true;
        Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title = "Leash came off",
            Content = $"{ownerPairing.PeerName}'s leash came off: {reason.ToOwnerText()}",
            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
        });
        return true;
    }

    private static bool TryParseRole(string token, out PluginRole role)
    {
        switch (token.ToLowerInvariant())
        {
            case "sub":
                role = PluginRole.Sub;
                return true;
            case "owner":
                role = PluginRole.Owner;
                return true;
            default:
                role = default;
                return false;
        }
    }

    /// Reserved category words go to the override grammar, anything else to the Sub's aliases.
    private LocalTestResult Resolve(string commandText, PairingState? sourcePairing)
    {
        var (firstToken, rest) = SplitFirstToken(commandText);
        var permissions = config.Permissions;

        switch (firstToken.ToLowerInvariant())
        {
            // `lockfor:` comes off first; a malformed one is left in place, so the verb isn't recognized.
            case "title":
                return permissions.Title
                    ? HandleForceTitle(LockTimerOption.StripSeconds(rest, out var titleSeconds), LockExpiry(titleSeconds), sourcePairing)
                    : LocalTestResult.Fail("Title permission is not enabled.", "tried to change your title - Title is turned off", code: RefusalCode.Permission);
            case "outfit":
                return permissions.Outfit
                    ? HandleForceOutfit(MoodleOption.Strip(LockTimerOption.StripSeconds(rest, out var outfitSeconds), out var outfitMoodle), outfitMoodle, LockExpiry(outfitSeconds), outfitSeconds is not null)
                    : LocalTestResult.Fail("Outfit permission is not enabled.", "tried to change your outfit - Outfit is turned off", code: RefusalCode.Permission);
            case "gesture":
                return permissions.Gesture && config.TosAcknowledged ? HandleForceGesture(rest, sourcePairing) : LocalTestResult.Fail("Gesture permission or the automation-risk acknowledgement is not enabled.", "tried to play an animation on you - Gesture or the automation acknowledgement is off", code: RefusalCode.Permission);
            case "collar":
                return permissions.Collar ? HandleForceCollar(rest, sourcePairing) : LocalTestResult.Fail("Collar permission is not enabled.", "tried to use your collar - Collar is turned off", code: RefusalCode.Permission);
            case "moodle":
                return permissions.Moodles
                    ? HandleForceMoodle(LockTimerOption.StripSeconds(rest, out var moodleSeconds), moodleSeconds, sourcePairing)
                    : LocalTestResult.Fail("Moodles permission is not enabled.", "tried to change your moodles - Moodles is turned off", code: RefusalCode.Permission);
            case "restraint":
                // `lockfor:` comes off first, then the trailing `moodle:`. Unlock only ever removes, and the Sub's own
                // reactions can put restraints on without this permission, so it skips both checks.
                return permissions.Restraints && config.TosAcknowledged || IsRestraintUnlock(rest)
                    ? HandleForceRestraint(MoodleOption.Strip(LockTimerOption.Strip(rest, out var restraintLock), out var restraintMoodle), restraintMoodle, restraintLock)
                    : LocalTestResult.Fail("Restraints permission or the automation-risk acknowledgement is not enabled.", "tried to restrain you - Restraints or the automation acknowledgement is off", code: RefusalCode.Permission);
            case "toy":
                return permissions.ToyControl && config.ToyControlAcknowledged ? HandleForceToy(rest) : LocalTestResult.Fail("Toy control permission or its dedicated acknowledgement is not enabled.", "tried to control your toy - Toy control or its acknowledgement is off", code: RefusalCode.Permission);
            case "customtrigger":
                // No outer gate: each bundled action checks its own permission.
                return HandleForceCustomTrigger(LockTimerOption.Strip(rest, out var customTriggerLock), customTriggerLock, sourcePairing);
            case ControlWords.Leash when SplitFirstToken(rest) is { First: var leashWord } && leashWord.Equals(CommandComposer.LeashTravelWord, StringComparison.OrdinalIgnoreCase):
                // Bare `leash [options]` falls through to ResolveAlias.
                if (permissions.Follow)
                    return HandleLeashTravel(SplitFirstToken(rest).Remainder, sourcePairing);
                if (follow.LeashedPairingId != sourcePairing?.Id)
                    NotifyNotLeashed(sourcePairing);
                else if (sourcePairing is not null)
                    follow.ReportTravelRefused(sourcePairing.Id, TeleportRefusal.Permission);
                return LocalTestResult.Fail("Follow permission is not enabled.", "tried to pull you along on the leash - Follow is turned off", code: RefusalCode.Permission);
            case "teleport":
                // No outer gate: TeleportCommand owns every guard, each with its own reportable reason.
                return HandleForceTeleport(rest, sourcePairing);
            case "cage":
                // CageService owns the permission check, so `cage open` from the holding Owner always works.
                return Cage is { } cage ? cage.Handle(rest, sourcePairing) : NotUnderstood("Cages aren't available.");
            case "revert":
                // No outer gate: each category below checks its own permission.
                return HandleForceRevert(rest);
            case Rulebook.ConsequenceValidator.DeckWord:
                return RulebookSink is { } deckSink ? deckSink.DeckDraw(rest, sourcePairing) : LocalTestResult.Fail("Rulebooks aren't available.", "sent a rulebook command, but rulebooks aren't available", code: RefusalCode.Other);
            case Rulebook.ConsequenceValidator.LedgerWord:
                return RulebookSink is { } ledgerSink ? ledgerSink.Ledger(rest, sourcePairing) : LocalTestResult.Fail("Rulebooks aren't available.", "sent a rulebook command, but rulebooks aren't available", code: RefusalCode.Other);
            case Rulebook.ConsequenceValidator.LadderWord:
                return RulebookSink is { } ladderSink ? ladderSink.Ladder(rest, sourcePairing) : LocalTestResult.Fail("Rulebooks aren't available.", "sent a rulebook command, but rulebooks aren't available", code: RefusalCode.Other);
        }

        return ResolveAlias(commandText, sourcePairing);
    }

    /// Reverts everything the Owner can command, per the Sub's permissions. Never touches the collar or any pairing.
    private LocalTestResult HandleForceRevert(string rest)
    {
        if (!rest.Equals("all", StringComparison.OrdinalIgnoreCase))
            return NotUnderstood($"Unrecognized \"revert\" override \"{rest}\" - expected \"all\".");

        var permissions = config.Permissions;
        var done = new List<string>();
        var failed = new List<string>();
        void Step(string name, bool allowed, Action action)
        {
            if (!allowed) return;
            try
            {
                action();
                done.Add(name);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, $"revert all: {name} step failed - continuing.");
                failed.Add(name);
            }
        }

        // Restraints first: releasing their slots can hand a slot back to the outfit, which the next step clears.
        Step("restraints", permissions.Restraints, () => restraints.ForceUnlock());
        // The outfit before the strips: a strip on top gets the outfit's earlier piece, so one write puts it back.
        Step("outfit", permissions.Outfit, () =>
        {
            outfit.RevertToBase();
            outfit.ReleaseStrips();
        });
        Step("title", permissions.Title, title.ForceClear);
        Step("leash", permissions.Follow, () => follow.Release(LeashEnd.OwnerRevertAll));
        Step("animation", permissions.Gesture, gesture.ResetActiveTemporary);
        Step("toy", permissions.ToyControl, () => toyControl.ForceStop());
        Step("teleport", permissions.Teleport && teleport.IsInProgress, () => teleport.Stop("Owner sent Revert all"));
        // Last, so the releases above have already dropped their own holds.
        Step("moodles", permissions.Moodles, () =>
        {
            moodles.EndAllLocks();
            moodles.Ledger.ClearAllExceptCollar();
        });
        // A later "revert custom triggers" must not undo something applied after this.
        customTriggers.ForgetEffects();

        if (done.Count == 0 && failed.Count == 0)
            return LocalTestResult.Fail("Revert all did nothing - every category it covers has its permission turned off.", "tried to revert everything on you, but none of those permissions are on", code: RefusalCode.Permission);
        var summary = $"Reverted {string.Join(", ", done)} (collar and pairing untouched).";
        return failed.Count == 0
            ? LocalTestResult.Ok(summary, $"reverted your {string.Join(", ", done)} (your collar stays on)")
            : LocalTestResult.Fail($"{summary} Failed: {string.Join(", ", failed)}.", $"reverted your {string.Join(", ", done)}, but {string.Join(", ", failed)} failed", code: RefusalCode.Failed);
    }

    /// Clamped like a restraint timer, counted from now.
    private static DateTime? LockExpiry(int? seconds) =>
        RestraintLock.FromSeconds(seconds).Duration is { } duration ? DateTime.UtcNow + duration : null;

    private LocalTestResult HandleForceTitle(string rest, DateTime? expiresAtUtc, PairingState? sourcePairing)
    {
        if (rest.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            title.ForceClear();
            return LocalTestResult.Ok("Title cleared.", "cleared your title");
        }

        const string createPrefix = "create ";
        if (rest.StartsWith(createPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var text = StripQuotes(rest[createPrefix.Length..].Trim());
            if (text.Length > 0)
            {
                title.ForceApply(text, expiresAtUtc, sourcePairing?.Id);
                return LocalTestResult.Ok($"Title \"{text}\" applied{Until(expiresAtUtc)}.", $"set your title to \"{text}\"{Until(expiresAtUtc)}");
            }
            return NotUnderstood("\"title create\" was given no text.");
        }

        const string stylePrefix = "style ";
        if (rest.StartsWith(stylePrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (TitleCommand.TryParseStyleCommand(rest[stylePrefix.Length..], out var text, out var isPrefix, out var color, out var glow))
            {
                title.ForceApply(text, isPrefix, color, glow, expiresAtUtc, sourcePairing?.Id);
                return LocalTestResult.Ok($"Title \"{text}\" applied with style{Until(expiresAtUtc)}.", $"set your title to \"{text}\"{Until(expiresAtUtc)}");
            }
            return NotUnderstood("\"title style\" was malformed - expected \"style \\\"<text>\\\" prefix:<0|1> color:<r>,<g>,<b> [glow:<r>,<g>,<b>]\".");
        }

        return NotUnderstood($"Unrecognized \"title\" override \"{rest}\" - expected \"create <text>\", \"style \\\"<text>\\\" prefix:<0|1> color:<r>,<g>,<b>\", or \"clear\".");
    }

    private static string Until(DateTime? expiresAtUtc) =>
        expiresAtUtc is { } end ? $", locked for {RestraintLock.Format(end - DateTime.UtcNow)}" : "";

    private LocalTestResult HandleForceOutfit(string rest, string? moodleOverride, DateTime? expiresAtUtc, bool hadLockTimer)
    {
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length > 0 && (words[0].Equals("strip", StringComparison.OrdinalIgnoreCase) || words[0].Equals("dress", StringComparison.OrdinalIgnoreCase)))
            return HandleOutfitStripOrDress(words, moodleOverride is not null || hadLockTimer);

        if (rest.Equals("unlock", StringComparison.OrdinalIgnoreCase))
        {
            return outfit.ForceUnlock()
                ? LocalTestResult.Ok("Outfit released (locks and attached moodle).", "released your outfit")
                : LocalTestResult.Fail("Outfit unlock did nothing - no lock or attached moodle was held.", "tried to release your outfit, but nothing was locked", code: RefusalCode.Other);
        }

        // `outfit wear <name>`: like `lock`, but nothing gets locked.
        const string wearPrefix = "wear ";
        if (rest.StartsWith(wearPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = StripQuotes(rest[wearPrefix.Length..].Trim());
            if (name.Length == 0)
                return NotUnderstood("\"outfit wear\" was given no design name.");
            var (worn, wearReason) = outfit.ForceApply(name, moodleOverride, lockOutfit: false, expiresAtUtc);
            return worn
                ? LocalTestResult.Ok($"Outfit \"{name}\" applied ({(expiresAtUtc is null ? "not locked" : Until(expiresAtUtc).TrimStart(',', ' '))})." + (wearReason is null ? "" : $" {wearReason}"), $"dressed you in {name}{Until(expiresAtUtc)}")
                : LocalTestResult.Fail($"Outfit \"{name}\" not applied: {wearReason}", $"tried to dress you in {name} - {wearReason}", code: FailedOr(DependencyId.Glamourer));
        }

        const string lockPrefix = "lock ";
        if (rest.StartsWith(lockPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = StripQuotes(rest[lockPrefix.Length..].Trim());
            if (name.Length > 0)
            {
                var (success, reason) = outfit.ForceApply(name, moodleOverride, expiresAtUtc: expiresAtUtc);
                return success
                    ? LocalTestResult.Ok($"Outfit \"{name}\" applied and locked{Until(expiresAtUtc)}." + (reason is null ? "" : $" {reason}"), $"locked your outfit: {name}{Until(expiresAtUtc)}")
                    : LocalTestResult.Fail($"Outfit \"{name}\" not applied: {reason}", $"tried to lock your outfit {name} - {reason}", code: FailedOr(DependencyId.Glamourer));
            }
            return NotUnderstood("\"outfit lock\" was given no design name.");
        }

        return NotUnderstood($"Unrecognized \"outfit\" override \"{rest}\" - expected \"lock <design name>\", \"wear <design name>\", \"strip <slot>\", \"dress <slot|all>\" or \"unlock\".");
    }

    /// `strip <slot>` / `dress <slot|all>`; there is deliberately no `strip all`.
    private LocalTestResult HandleOutfitStripOrDress(string[] words, bool hadOptions)
    {
        var verb = words[0].ToLowerInvariant();
        if (hadOptions || words.Length != 2)
            return NotUnderstood($"\"outfit {verb}\" takes exactly one slot and no options.");

        if (verb == "dress")
        {
            ApiEquipSlot? target = null;
            if (!words[1].Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                if (!GearSlots.TryParseWireWord(words[1], out var parsed))
                    return NotUnderstood($"\"outfit dress\" was given an unknown slot \"{words[1]}\".");
                target = parsed;
            }
            var what = target is { } one ? $"your {GearSlots.SlotName(one)}" : "you";
            return outfit.Dress(target)
                ? LocalTestResult.Ok($"Dressed {(target is { } d ? GearSlots.SlotName(d) : "every stripped slot")}.", $"dressed {what} again")
                : LocalTestResult.Fail("Dress did nothing - no matching slot was stripped.", $"tried to dress {what}, but nothing was stripped", code: RefusalCode.Other);
        }

        if (!GearSlots.TryParseWireWord(words[1], out var slot))
            return NotUnderstood($"\"outfit strip\" was given an unknown slot \"{words[1]}\".");
        var name = GearSlots.SlotName(slot);
        var (result, detail) = outfit.Strip(slot);
        return result switch
        {
            StripResult.Stripped => LocalTestResult.Ok($"Stripped {name}.", $"took off your {name}"),
            StripResult.AlreadyStripped => LocalTestResult.Fail($"Strip {name} did nothing - it is already stripped.", $"tried to take off your {name}, but it's already off", code: RefusalCode.Other),
            StripResult.AlreadyEmpty => LocalTestResult.Fail($"Strip {name} did nothing - nothing is worn there.", $"tried to take off your {name}, but nothing is worn there", code: RefusalCode.Other),
            StripResult.HeldBy => LocalTestResult.Fail($"Strip {name} refused - the slot is locked by {detail}.", $"tried to take off your {name}, but your {SlotHolderLabel(detail)} holds it", code: RefusalCode.Other),
            StripResult.Unavailable => LocalTestResult.Fail($"Strip {name} failed - Glamourer is not available.", $"tried to take off your {name}, but Glamourer isn't available", code: FailedOr(DependencyId.Glamourer)),
            _ => LocalTestResult.Fail($"Strip {name} failed: {detail}", $"tried to take off your {name}, but it failed", code: RefusalCode.Failed),
        };
    }

    private static string SlotHolderLabel(string? owner) => owner switch
    {
        CollarCommand.Owner => "collar",
        Oathbound.Plugin.Games.StripService.PenaltyOwner => "game penalty",
        RestraintCommand.SlotLockOwner => "restraint",
        _ => "lock",
    };

    private LocalTestResult HandleForceGesture(string rest, PairingState? sourcePairing)
    {
        var name = LockTimerOption.StripSeconds(rest, out var holdSeconds).Trim();
        if (name.Length == 0)
            return NotUnderstood("\"gesture\" was given no name.");
        // Reserved, so no animation called "stop" can be sent by name.
        if (name.Equals(CommandComposer.StopGestureWord, StringComparison.OrdinalIgnoreCase))
            return gesture.Stop() ? LocalTestResult.Ok("Animation stopped.", "stopped your animation") : LocalTestResult.Ok("No animation was playing.", "tried to stop your animation, but none was playing");

        var result = gesture.ForceApplyDetailed(name, sourcePairing?.Id, holdSeconds);
        var held = holdSeconds is { } s ? $", held for {RestraintLock.Format(TimeSpan.FromSeconds(Math.Clamp(s, GestureCommand.MinHoldSeconds, GestureCommand.MaxHoldSeconds)))}" : "";
        return result.Status switch
        {
            GestureCommand.ApplyStatus.Success => LocalTestResult.Ok($"Gesture \"{result.DisplayName ?? name}\" queued for playback{held}.", $"made you play {result.DisplayName ?? name}{held}"),
            GestureCommand.ApplyStatus.Missing => LocalTestResult.Fail($"Gesture \"{name}\" is missing or stale in the Sub's current animation catalog. Re-import and edit the Owner quick command.", $"tried to make you play {name} - it isn't in your animation list", code: RefusalCode.Failed),
            GestureCommand.ApplyStatus.Ambiguous => LocalTestResult.Fail($"Gesture \"{name}\" matches more than one animation; choose a more specific selector.", $"tried to make you play {name} - it matches more than one of your animations", code: RefusalCode.Failed),
            GestureCommand.ApplyStatus.Malformed => NotUnderstood($"Gesture selector \"{name}\" is malformed."),
            GestureCommand.ApplyStatus.CollectionUnavailable => LocalTestResult.Fail("Gesture failed because the Sub's effective Penumbra collection is unavailable.", $"tried to make you play {name} - your Penumbra collection isn't available", code: RefusalCode.Unavailable),
            GestureCommand.ApplyStatus.TemporarySettingsFailed => LocalTestResult.Fail($"Gesture \"{result.DisplayName ?? name}\" failed while applying temporary Penumbra settings ({result.PenumbraError?.ToString() ?? "unknown"}).", $"tried to make you play {result.DisplayName ?? name}, but Penumbra couldn't apply it{PenumbraRefusalReason(result.PenumbraError)}", code: FailedOr(DependencyId.Penumbra)),
            GestureCommand.ApplyStatus.RedrawFailed => LocalTestResult.Fail($"Gesture \"{result.DisplayName ?? name}\" failed while redrawing; temporary settings were rolled back.", $"tried to make you play {result.DisplayName ?? name}, but the redraw failed", code: FailedOr(DependencyId.Penumbra)),
            _ => LocalTestResult.Fail($"Gesture \"{name}\" failed.", $"tried to make you play {name}, but it failed", code: FailedOr(DependencyId.Penumbra)),
        };
    }

    private LocalTestResult HandleForceCollar(string rest, PairingState? sourcePairing)
    {
        if (sourcePairing is null)
            return LocalTestResult.Fail("No pairing to attribute this command to.", code: RefusalCode.Other);

        if (rest.Equals("unlock", StringComparison.OrdinalIgnoreCase))
        {
            return collar.ForceUnlock(sourcePairing.Id)
                ? LocalTestResult.Ok("Collar unlocked.", "unlocked your collar")
                : LocalTestResult.Fail("Collar unlock failed - nothing was locked by this pairing.", "tried to unlock your collar, but they hadn't locked it", code: RefusalCode.Other);
        }

        var (verb, presetId) = SplitFirstToken(rest);
        if (verb.Equals("lock", StringComparison.OrdinalIgnoreCase))
        {
            presetId = presetId.Trim();
            // Always supersedes whichever pairing owned the collar before.
            var result = collar.ForceApply(sourcePairing.Id, presetId.Length == 0 ? null : presetId);
            var name = collar.CurrentPreset?.Name ?? "collar";
            return result switch
            {
                CollarApplyResult.Applied => LocalTestResult.Ok($"Collar \"{name}\" applied and locked.", $"locked your {name} on"),
                CollarApplyResult.NotAllowed => LocalTestResult.Fail("Collar apply refused - that collar doesn't exist or isn't one this Owner may use.", "tried to lock a collar on you that isn't one of theirs", code: RefusalCode.Unknown),
                CollarApplyResult.NoCollar => LocalTestResult.Fail("Collar apply failed - no collar set up for this Owner.", "tried to lock your collar on, but no collar is set up for them", code: RefusalCode.Other),
                _ => LocalTestResult.Fail("Collar apply failed - a collar slot couldn't be locked.", "tried to lock your collar on, but it couldn't be put on", code: RefusalCode.Failed),
            };
        }

        return NotUnderstood($"Unrecognized \"collar\" override \"{rest}\" - expected \"lock\" or \"unlock\".");
    }

    /// `lockSeconds` set locks the moodle for that long; a custom one is only locked when it has a timer.
    private LocalTestResult HandleForceMoodle(string rest, int? lockSeconds, PairingState? sourcePairing)
    {
        var expiresAtUtc = LockExpiry(lockSeconds);
        var (verb, payload) = SplitFirstToken(rest);
        if (verb.Equals(CustomMoodle.CustomWord, StringComparison.OrdinalIgnoreCase))
        {
            if (!moodles.CustomAllowed)
                return LocalTestResult.Fail("\"Allow moodles my Owner writes\" is not enabled.", "tried to give you a moodle they wrote - \"Allow moodles my Owner writes\" is off", code: RefusalCode.Permission);
            if (!CustomMoodle.TryDecode(payload, out var custom))
                return NotUnderstood("The custom moodle was malformed or over its limits.");
            // Moodles matches the applier against friends/party as Name@World.
            var applier = sourcePairing is { PeerName: { } name, PeerWorld: { } world } ? $"{name}@{world}" : "Owner";
            var applied = moodles.ApplyCustom(custom, applier, locked: lockSeconds is not null, expiresAtUtc, sourcePairing?.Id);
            return applied.Success ? applied : applied with { Code = FailedOr(DependencyId.Moodles) };
        }
        // `remove <id>` takes off a custom moodle; `remove "<name>"` (below) one from the Sub's library or a locked one.
        if (lockSeconds is null && verb.Equals(CustomMoodle.RemoveWord, StringComparison.OrdinalIgnoreCase) && CustomMoodle.TryDecodeId(payload, out _))
        {
            if (!moodles.CustomAllowed)
                return LocalTestResult.Fail("\"Allow moodles my Owner writes\" is not enabled.", "tried to remove a moodle they wrote - \"Allow moodles my Owner writes\" is off", code: RefusalCode.Permission);
            return CustomMoodle.TryDecodeId(payload, out var id) && moodles.RemoveCustom(id)
                ? LocalTestResult.Ok("Custom moodle removed.", "removed a moodle they wrote")
                : LocalTestResult.Fail("The custom moodle couldn't be removed.", "tried to remove a moodle they wrote, but it couldn't be removed", code: FailedOr(DependencyId.Moodles));
        }

        if (rest.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            return moodles.ForceClear()
                ? LocalTestResult.Ok("Moodle cleared.", "cleared your moodles")
                : LocalTestResult.Fail("Moodle clear failed - Moodles may be unavailable.", "tried to clear your moodles - Moodles may be unavailable", code: FailedOr(DependencyId.Moodles));
        }

        const string applyPrefix = "apply ";
        if (rest.StartsWith(applyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = rest[applyPrefix.Length..].Trim();
            if (name.Length > 0)
            {
                return moodles.ForceApply(name, expiresAtUtc, sourcePairing?.Id)
                    ? LocalTestResult.Ok($"Moodle \"{name}\" applied{Until(expiresAtUtc)}.", $"gave you the moodle {StripQuotes(name)}{Until(expiresAtUtc)}")
                    : LocalTestResult.Fail($"No Moodles status named \"{name}\" (or the apply failed).", $"tried to give you the moodle {StripQuotes(name)} - you don't have it, or it failed", code: FailedOr(DependencyId.Moodles));
            }
            return NotUnderstood("\"moodle apply\" was given no status name.");
        }

        const string removePrefix = "remove ";
        if (lockSeconds is null && rest.StartsWith(removePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = rest[removePrefix.Length..].Trim();
            return moodles.Remove(name)
                ? LocalTestResult.Ok($"Moodle {name} removed.", $"removed your moodle {StripQuotes(name)}")
                : LocalTestResult.Fail($"No locked moodle or Moodles status named {name}.", $"tried to remove your moodle {StripQuotes(name)}, but you don't have it", code: FailedOr(DependencyId.Moodles));
        }

        return NotUnderstood($"Unrecognized \"moodle\" override \"{rest}\" - expected \"apply <status name>\", \"remove <status name>\" or \"clear\".");
    }

    /// A refused apply never uses the redraw request, so it's cleared here rather than left for the next apply.
    /// Checked on the text HandleForceRestraint sees, so the bypass can never reach one of its apply forms.
    private static bool IsRestraintUnlock(string rest)
    {
        var stripped = MoodleOption.Strip(LockTimerOption.Strip(rest, out _), out _);
        return stripped.Equals("unlock", StringComparison.OrdinalIgnoreCase)
            || stripped.StartsWith("unlock ", StringComparison.OrdinalIgnoreCase);
    }

    private LocalTestResult HandleForceRestraint(string rest, string? moodleOverride, RestraintLock restraintLock)
    {
        restraints.PendingRedraw = RestraintCommand.HasRedrawToken(rest);
        try { return HandleForceRestraintCore(rest, moodleOverride, restraintLock); }
        finally { restraints.PendingRedraw = false; }
    }

    private LocalTestResult HandleForceRestraintCore(string rest, string? moodleOverride, RestraintLock restraintLock)
    {
        restraints.PendingStruggle = RestraintStruggle.FromCommand(rest);
        if (rest.Equals("unlock", StringComparison.OrdinalIgnoreCase))
        {
            return restraints.ForceUnlock()
                ? LocalTestResult.Ok("Restraints unlocked.", "unlocked your restraints")
                : LocalTestResult.Fail("Restraint unlock failed - nothing was force-locked.", "tried to unlock your restraints, but nothing was locked", code: RefusalCode.Other);
        }

        const string unlockPrefix = "unlock ";
        if (rest.StartsWith(unlockPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // Unlock carries no lock options; refusing them keeps a malformed command from unlocking.
            if (restraintLock.IsTimed || restraintLock.Key is not null)
                return NotUnderstood("\"restraint unlock\" doesn't take lock options.");
            return restraints.UnlockByReference(rest[unlockPrefix.Length..], restraints.PendingLockPairingId);
        }

        const string timerPrefix = "timer ";
        if (rest.StartsWith(timerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // No lock option on this form; refusing one keeps a timed command from being misread.
            if (restraintLock.IsTimed)
                return NotUnderstood("\"restraint timer\" doesn't take a lockfor: option.");
            return RestraintCommand.TryParseTimerAdjust(rest[timerPrefix.Length..], out var delta)
                ? restraints.AdjustTimedLock(delta)
                : NotUnderstood("\"restraint timer\" expects +<seconds> or -<seconds>, 60 to 604800.");
        }

        const string lockPrefix = "lock ";
        if (rest.StartsWith(lockPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = rest[lockPrefix.Length..];
            if (RestraintCommand.TryParseLockCommand(remainder, out var name, out var rules) && name.Length > 0)
            {
                var applied = rules is { Count: > 0 } ? restraints.ForceApply(name, rules, moodleOverride, restraintLock) : restraints.ForceApply(name, moodleOverride, restraintLock);
                return applied
                    ? LocalTestResult.Ok($"Restraint device \"{name}\" applied.", $"locked you in {name}")
                    : LocalTestResult.Fail($"No restraint device named \"{name}\" (or the apply failed).", $"tried to lock you in {name} - you don't have it, or it failed", code: RestraintCode());
            }
            return NotUnderstood("\"restraint lock\" was given no device name.");
        }

        const string catalogPrefix = "catalog ";
        if (rest.StartsWith(catalogPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!RestraintCommand.TryParseCatalogCommand(rest[catalogPrefix.Length..], out var id, out var label, out var itemId, out var rules))
                return NotUnderstood("The catalog restraint command was malformed.");
            return restraints.ForceApplyCatalog(id, itemId, rules, moodleOverride, restraintLock, label)
                ? LocalTestResult.Ok("Shared restraint applied.", $"locked you in {label}")
                : LocalTestResult.Fail(restraints.LastFailureReason ?? "The shared restraint could not be applied.", $"tried to lock you in {label} - {restraints.LastFailureReason ?? "it couldn't be applied"}", code: RestraintCode());
        }

        const string wearPrefix = "wear ";
        if (rest.StartsWith(wearPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = rest[wearPrefix.Length..];
            if (RestraintCommand.TryParseWearCommand(remainder, out var slot, out var itemId, out var label, out var rules))
            {
                return restraints.ForceApplyAdHoc(slot, itemId, label, rules, moodleOverride, restraintLock)
                    ? LocalTestResult.Ok($"Ad-hoc restraint device \"{label}\" applied.", $"locked you in {label}")
                    : LocalTestResult.Fail($"Ad-hoc restraint device \"{label}\" failed to apply.", $"tried to lock you in {label}, but it failed", code: RestraintCode());
            }
            return NotUnderstood("\"restraint wear\" was malformed - expected \"wear <slot> <itemId> \\\"<label>\\\" rules:...\".");
        }

        return NotUnderstood($"Unrecognized \"restraint\" override \"{rest}\" - expected \"catalog <id> \\\"<label>\\\" rules:...\", \"disable <id>\", \"wear <slot> <itemId> \\\"<label>\\\" rules:...\", \"timer +|-<seconds>\", or \"unlock\" (an apply form may be preceded by \"lockfor:<seconds>\").");
    }

    private LocalTestResult HandleForceToy(string rest)
    {
        if (rest.Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            return toyControl.ForceStop()
                ? LocalTestResult.Ok("Toy stopped.", "stopped your toy")
                : LocalTestResult.Fail("Toy stop failed.", "tried to stop your toy, but it failed", code: FailedOr(DependencyId.Intiface));
        }

        const string patternPrefix = "pattern:";
        if (rest.StartsWith(patternPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = rest[patternPrefix.Length..].Trim();
            return toyControl.ForceApplyPattern(name)
                ? LocalTestResult.Ok($"Toy pattern \"{name}\" started.", $"started the {name} pattern on your toy")
                : LocalTestResult.Fail($"Unrecognized toy pattern \"{name}\", or no toy is connected.", $"tried to start the {name} pattern - you don't have it, or no toy is connected", code: FailedOr(DependencyId.Intiface));
        }

        const string vibratePrefix = "vibrate ";
        if (rest.StartsWith(vibratePrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (ToyControlCommand.TryParseVibrateCommand(rest[vibratePrefix.Length..], out var intensity, out var duration))
            {
                return toyControl.ForceApplyVibrate(intensity, duration)
                    ? LocalTestResult.Ok($"Toy vibrating at {intensity}%.", $"set your toy vibrating at {intensity}%")
                    : LocalTestResult.Fail("Toy vibrate failed - no toy is connected.", "tried to vibrate your toy - no toy is connected", code: FailedOr(DependencyId.Intiface));
            }
            return NotUnderstood("\"toy vibrate\" was malformed - expected \"intensity:<0-100> [duration:<seconds>|duration:permanent]\".");
        }

        const string sequencePrefix = "sequence ";
        if (rest.StartsWith(sequencePrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (ToyControlCommand.TryParseCustomSequenceCommand(rest[sequencePrefix.Length..], out var steps, out var loop))
            {
                return toyControl.ForceApplyCustomSequence(steps, loop)
                    ? LocalTestResult.Ok($"Toy playing a {steps.Count}-step custom sequence.", $"started a {steps.Count}-step pattern on your toy")
                    : LocalTestResult.Fail("Toy sequence failed - no toy is connected.", "tried to play a pattern on your toy - no toy is connected", code: FailedOr(DependencyId.Intiface));
            }
            return NotUnderstood("\"toy sequence\" was malformed - expected \"steps:<intensity>=<ms>,... [loop:true]\".");
        }

        return NotUnderstood($"Unrecognized \"toy\" override \"{rest}\" - expected \"vibrate intensity:<0-100> [duration:<seconds>|duration:permanent]\", \"pattern:<weak|medium|strong|pulse|a custom pattern name>\", \"sequence steps:<intensity>=<ms>,... [loop:true]\", or \"stop\".");
    }

    private LocalTestResult HandleForceCustomTrigger(string rest, RestraintLock restraintLock, PairingState? sourcePairing)
    {
        // An older Sub rejects this sub-verb, so it fails closed.
        if (rest.Trim().Equals("revert", StringComparison.OrdinalIgnoreCase))
            return customTriggers.RevertEffects();

        const string castPrefix = "cast ";
        if (rest.StartsWith(castPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = rest[castPrefix.Length..];
            if (CustomTriggerCommand.TryParseCastCommand(remainder, out var label, out var actions))
            {
                var result = customTriggers.Apply(actions, restraintLock, sourcePairing?.Id);
                return result.Success
                    ? LocalTestResult.Ok($"Custom trigger \"{label}\": {result.Message}", $"cast \"{label}\" on you - {result.Message}")
                    : LocalTestResult.Fail($"Custom trigger \"{label}\": {result.Message}", $"tried to cast \"{label}\" on you - {result.Message}", code: RefusalCode.Other);
            }
            return NotUnderstood("\"customtrigger cast\" was malformed - expected \"cast \\\"<label>\\\" title=...;outfit=...;gesture=...;moodle=...;restraint=...;chat=<rest of line>\" (chat, if present, must be last).");
        }

        return NotUnderstood($"Unrecognized \"customtrigger\" override \"{rest}\" - expected \"[lockfor:<seconds>] cast \\\"<label>\\\" ...\".");
    }

    private LocalTestResult HandleForceTeleport(string rest, PairingState? sourcePairing)
    {
        if (!TeleportTarget.TryParse(rest, out var destination))
            return NotUnderstood($"Unrecognized \"teleport\" payload \"{rest}\" - expected \"world:\\\"<name>\\\" terr:<id> inst:<n> ward:<n> sub:<0|1> pos:<x>,<y>,<z>\" (your Owner may be on an older Oathbound build).");

        var (success, reason, code) = teleport.Apply(destination, sourcePairing, JourneyOrigin.Owner);
        if (!success && sourcePairing is { IsPaired: true, Direction: PairingDirection.SubSide })
            leashOffNotifier.NotifyTeleportRefused(sourcePairing, code);
        return success
            ? LocalTestResult.Ok($"On the way to your Owner on \"{destination.World}\".", $"is bringing you to them on {destination.World}")
            : LocalTestResult.Fail(reason ?? "Teleport failed.", $"tried to bring you to them - {reason ?? "the teleport failed"}", code: code.ToRefusalCode());
    }

    /// Only acts while leashed to the sender; Teleport's guards apply and a refusal pauses the leash.
    private LocalTestResult HandleLeashTravel(string payload, PairingState? sourcePairing)
    {
        if (!TeleportTarget.TryParse(payload, out var destination))
            return NotUnderstood($"Unrecognized \"leash travel\" payload \"{payload}\".");

        var wasLeashedToSender = sourcePairing is not null && follow.LeashedPairingId == sourcePairing.Id;
        var (success, reason) = follow.TravelTo(destination, sourcePairing);
        // The sender's client still thinks this Sub is leashed to them. A leash that did belong to them already sent its own notice.
        if (!success && !wasLeashedToSender)
            NotifyNotLeashed(sourcePairing);
        return success
            ? LocalTestResult.Ok($"Leash travel: following your Owner to \"{destination.World}\".", $"is pulling you along on the leash to {destination.World}")
            : LocalTestResult.Fail(reason ?? "Leash travel failed.", $"tried to pull you along on the leash - {reason ?? "it failed"}", code: RefusalCode.Other);
    }

    private void NotifyLeashRefused(PairingState? sourcePairing)
    {
        if (sourcePairing is { IsPaired: true, Direction: PairingDirection.SubSide })
            leashOffNotifier.NotifyRefused(sourcePairing);
    }

    private void NotifyNotLeashed(PairingState? sourcePairing)
    {
        if (sourcePairing is { IsPaired: true, Direction: PairingDirection.SubSide })
            leashOffNotifier.NotifyNotLeashed(sourcePairing);
    }

    private static (string First, string Remainder) SplitFirstToken(string text)
    {
        var trimmed = text.Trim();
        var spaceIndex = trimmed.IndexOf(' ');
        return spaceIndex < 0 ? (trimmed, "") : (trimmed[..spaceIndex], trimmed[(spaceIndex + 1)..].Trim());
    }

    private static string StripQuotes(string text) => text.Trim('"', '\'');

    /// A command the Sub's version can't read: malformed, or newer than this build.
    private static LocalTestResult NotUnderstood(string message) =>
        LocalTestResult.Fail(message, "sent a command your version of Oathbound doesn't understand", RefusalCode.Unsupported);

    /// A failed apply whose plugin doesn't answer is reported as unavailable rather than failed.
    private RefusalCode FailedOr(DependencyId needs) => DependencyReady(needs) ? RefusalCode.Failed : RefusalCode.Unavailable;

    /// Follows "Penumbra couldn't apply it"; the Sub's own text only, the Owner's refusal stays generic.
    private static string PenumbraRefusalReason(Penumbra.Api.Enums.PenumbraApiEc? error) => error switch
    {
        Penumbra.Api.Enums.PenumbraApiEc.OptionMissing or Penumbra.Api.Enums.PenumbraApiEc.OptionGroupMissing
            => " - the mod changed since your last scan, so rescan your animations",
        Penumbra.Api.Enums.PenumbraApiEc.TemporarySettingDisallowed => " - another plugin is holding that mod's settings",
        Penumbra.Api.Enums.PenumbraApiEc.ModMissing => " - that mod is no longer installed",
        _ => "",
    };

    private RefusalCode RestraintCode() =>
        restraints.LastFailureCode != RefusalCode.Failed ? restraints.LastFailureCode
        : DependencyReady(DependencyId.Glamourer) && DependencyReady(DependencyId.Penumbra) ? RefusalCode.Failed : RefusalCode.Unavailable;

    private static LocalTestResult WithFeedback(LocalTestResult result, string done, string tried) =>
        result with { Feedback = $"{(result.Success ? done : tried)} - {result.Message}" };

    private LocalTestResult ResolveAlias(string alias, PairingState? sourcePairing)
    {
        var aliases = config.Aliases;
        var permissions = config.Permissions;

        // Fixed words every client understands, checked before the Sub's aliases so none can shadow them.
        if (Matches(alias, ControlWords.ClearTitle))
        {
            if (!permissions.Title)
                return LocalTestResult.Fail("Title permission is not enabled.", "tried to change your title - Title is turned off", code: RefusalCode.Permission);
            title.Clear();
            return LocalTestResult.Ok($"\"{alias}\" matched clear-title.", "cleared your title");
        }

        if (Matches(alias, ControlWords.Unlock))
        {
            if (!permissions.Outfit)
                return LocalTestResult.Fail("Outfit permission is not enabled.", "tried to change your outfit - Outfit is turned off", code: RefusalCode.Permission);
            outfit.Unlock();
            return LocalTestResult.Ok($"\"{alias}\" matched unlock-outfit.", "unlocked your outfit");
        }

        // `leash [style:..] [duty:pause] [length:N] [moodle:"..."]`: stripped from the end, moodle first.
        var leashRest = LeashLookOption.Strip(DutyPauseOption.Strip(LengthOption.Strip(MoodleOption.Strip(alias, out var leashMoodle), out var leashLength), out var leashDutyPause), out var leashLook);
        if (Matches(leashRest, ControlWords.Leash))
        {
            // A refused leash is reported back so the Owner's client doesn't show one that never engaged.
            if (!permissions.Follow)
            {
                NotifyLeashRefused(sourcePairing);
                return LocalTestResult.Fail("Follow permission is not enabled.", "tried to leash you - Follow is turned off", code: RefusalCode.Permission);
            }
            if (follow.Engage(sourcePairing, leashLength ?? LengthOption.DefaultYalms, leashMoodle, leashDutyPause, leashLook))
                return LocalTestResult.Ok($"\"{alias}\" matched leash-engage ({follow.EffectiveLength:0} yalms).", $"leashed you ({follow.EffectiveLength:0} yalms)");
            NotifyLeashRefused(sourcePairing);
            return LocalTestResult.Fail("Leash engage failed - movement lock is unavailable, or no Owner to follow.", "tried to leash you, but the leash couldn't engage", code: RefusalCode.Failed);
        }

        if (Matches(alias, ControlWords.Unleash))
        {
            if (!permissions.Follow)
                return LocalTestResult.Fail("Follow permission is not enabled.", "tried to take your leash off - Follow is turned off", code: RefusalCode.Permission);
            // An unleash from a different Owner still releases the leash; the holding Owner is told.
            follow.Release(sourcePairing is not null && follow.LeashedPairingId == sourcePairing.Id ? LeashEnd.OwnerUnleash : LeashEnd.Other);
            return LocalTestResult.Ok($"\"{alias}\" matched leash-release.", "took your leash off");
        }

        if (Matches(alias, ControlWords.ClearMoodle))
        {
            if (!permissions.Moodles)
                return LocalTestResult.Fail("Moodles permission is not enabled.", "tried to change your moodles - Moodles is turned off", code: RefusalCode.Permission);
            return moodles.Clear()
                ? LocalTestResult.Ok($"\"{alias}\" matched clear-moodle.", "cleared your moodles")
                : LocalTestResult.Fail($"\"{alias}\" matched clear-moodle, but Moodles may be unavailable.", "tried to clear your moodles - Moodles may be unavailable", code: FailedOr(DependencyId.Moodles));
        }

        var titleAlias = aliases.Titles.FirstOrDefault(a => Matches(alias, a.Alias));
        if (titleAlias is not null)
        {
            if (!permissions.Title)
                return LocalTestResult.Fail("Title permission is not enabled.", "tried to change your title - Title is turned off", code: RefusalCode.Permission);
            title.Apply(titleAlias);
            return LocalTestResult.Ok($"Alias \"{alias}\" matched a title.", $"changed your title (\"{alias}\")");
        }

        var outfitAlias = aliases.Outfits.FirstOrDefault(a => Matches(alias, a.Alias));
        if (outfitAlias is not null)
        {
            if (!permissions.Outfit)
                return LocalTestResult.Fail("Outfit permission is not enabled.", "tried to change your outfit - Outfit is turned off", code: RefusalCode.Permission);
            var (outfitApplied, outfitReason) = outfit.Apply(outfitAlias);
            return outfitApplied
                ? LocalTestResult.Ok($"Alias \"{alias}\" matched an outfit." + (outfitReason is null ? "" : $" {outfitReason}"), $"changed your outfit (\"{alias}\")")
                : LocalTestResult.Fail($"Alias \"{alias}\" matched an outfit, but it wasn't applied: {outfitReason}", $"tried to change your outfit (\"{alias}\") - {outfitReason}", code: FailedOr(DependencyId.Glamourer));
        }

        var gestureAlias = aliases.Gestures.FirstOrDefault(a => Matches(alias, a.Alias));
        if (gestureAlias is not null)
        {
            if (!(permissions.Gesture && config.TosAcknowledged))
                return LocalTestResult.Fail("Gesture permission or the automation-risk acknowledgement is not enabled.", "tried to play an animation on you - Gesture or the automation acknowledgement is off", code: RefusalCode.Permission);
            return gesture.Apply(gestureAlias, sourcePairing?.Id)
                ? LocalTestResult.Ok($"Alias \"{alias}\" matched a gesture.", $"made you play \"{alias}\"")
                : LocalTestResult.Fail($"Alias \"{alias}\" matched a gesture, but it failed to play.", $"tried to make you play \"{alias}\", but it failed", code: FailedOr(DependencyId.Penumbra));
        }

        if (restraints.MatchesWord(alias))
        {
            if (!(permissions.Restraints && config.TosAcknowledged))
                return LocalTestResult.Fail("Restraints permission or the automation-risk acknowledgement is not enabled.", "tried to restrain you - Restraints or the automation acknowledgement is off", code: RefusalCode.Permission);
            return restraints.ToggleByWord(alias)
                ? LocalTestResult.Ok($"\"{alias}\" matched a restraint (toggled).", $"toggled your restraint \"{alias}\"")
                : LocalTestResult.Fail($"\"{alias}\" matched a restraint, but it wasn't toggled: {restraints.LastFailureReason ?? "the apply failed"}.", $"tried to toggle your restraint \"{alias}\" - {restraints.LastFailureReason ?? "the apply failed"}", code: RestraintCode());
        }

        var moodleAlias = aliases.Moodles.FirstOrDefault(a => Matches(alias, a.Alias));
        if (moodleAlias is not null)
        {
            if (!permissions.Moodles)
                return LocalTestResult.Fail("Moodles permission is not enabled.", "tried to change your moodles - Moodles is turned off", code: RefusalCode.Permission);
            return moodles.Apply(moodleAlias)
                ? LocalTestResult.Ok($"Alias \"{alias}\" matched a Moodle.", $"gave you the moodle \"{alias}\"")
                : LocalTestResult.Fail($"Alias \"{alias}\" matched a Moodle, but it failed to apply.", $"tried to give you the moodle \"{alias}\", but it failed", code: FailedOr(DependencyId.Moodles));
        }

        // No permission gate: each bundled action checks its own.
        var customTrigger = aliases.CustomTriggers.FirstOrDefault(t => Matches(alias, t.Alias));
        if (customTrigger is not null)
            return WithFeedback(customTriggers.Apply(customTrigger.Actions, sourcePairingId: sourcePairing?.Id), $"used \"{alias}\" on you", $"tried \"{alias}\" on you");

        return new LocalTestResult(false, $"No matching alias or reserved-word command for \"{alias}\".", $"sent \"{alias}\", which isn't one of your aliases or commands", Unmatched: true);
    }

    private static bool Matches(string received, string configured) =>
        !string.IsNullOrWhiteSpace(configured) && string.Equals(received, configured.Trim(), StringComparison.OrdinalIgnoreCase);
}
