using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Text.Json.Serialization;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using Glamourer.Api.Enums;
using Oathbound.Plugin.Relay;

namespace Oathbound.Plugin.Config;

public enum PluginRole
{
    Owner,
    Sub,

    /// Holds pairings in both directions at once.
    Switch,
}

/// Which side of a specific pairing this device is on, independent of its Role.
public enum PairingDirection
{
    OwnerSide,

    SubSide,
}

/// The peer is identified by its device key (PeerDeviceKeyId / PeerPublicKey*), which every frame between the two is
/// sealed for. `Paired` is only set after a fully verified pairing, never by relay state alone.
[Serializable]
public class PairingState
{
    /// Stable per-pairing id; peer name/world can change, this can't.
    public Guid Id { get; set; } = Guid.NewGuid();

    public PairingDirection Direction { get; set; }

    /// SHA-256 of both devices' sorted key ids (matches the Worker's computePairIdHash); cached.
    public string? PairIdHash { get; set; }

    /// Server-assigned on every (re)activation; signed envelopes must carry it so a stale pairing can't affect a newer one.
    public int PairEpoch { get; set; }

    /// Needed to verify that revocation/catalog envelopes came from the real peer.
    public string? PeerDeviceKeyId { get; set; }

    /// Captured at activation so later envelopes can be verified without the relay.
    public string? PeerPublicKeyX { get; set; }
    public string? PeerPublicKeyY { get; set; }

    public string? PeerName { get; set; }
    public string? PeerWorld { get; set; }
    public bool Paired { get; set; }

    /// Null when the peer didn't declare one; CommandComposer falls back to our own TriggerPhrase.
    public string? PeerTriggerPhrase { get; set; }
    /// The accepting side's version can't receive live messages, so this can't be confirmed.
    public bool PeerNeedsUpdate { get; set; }

    /// Monotonic across every epoch; the next outgoing revocation uses this + 1.
    public int OutgoingRevocationSequence { get; set; }

    /// Incoming revocations at or below this are replays and are ignored.
    public int IncomingRevocationSequence { get; set; }

    public long LastRevocationCheckUnixSeconds { get; set; }

    /// Owner side: the Sub's latest safeword, from a frame or the relay report; 0 = none. A notice not newer than this is a duplicate.
    public long LastSafewordAt { get; set; }
    /// The banner shows while LastSafewordAt is newer than this.
    public long SafewordDismissedAt { get; set; }

    public long LastAcceptedCatalogSyncUnixSeconds { get; set; }

    /// Snapshots at or below this are stale or replayed and are ignored.
    public int LastImportedSnapshotId { get; set; }

    /// Owner side: when the content of the last applied catalog (file or mailbox) was made; an older one is skipped.
    public long LastAppliedCatalogCreatedAt { get; set; }

    /// The relay requires strictly increasing snapshot ids per pair epoch.
    public int NextOutgoingSnapshotId { get; set; }

    /// Rotated on every consume, so it only ever decrypts one snapshot. The private half is DPAPI-protected and never leaves this device.
    public string? MailboxReceiveKeyId { get; set; }
    public string? MailboxReceivePublicKeyX { get; set; }
    public string? MailboxReceivePublicKeyY { get; set; }
    public byte[]? MailboxReceivePrivateKey { get; set; }
    public bool? MailboxReceivePrivateKeyProtected { get; set; }

    /// Owner-side display state for the Sync tab. SubLastPublishedUnixSeconds is null when the Sub never published.
    /// LastMailboxCheckError is the last check's transient problem, cleared by the next good check; LastSyncFailure
    /// is the last snapshot that couldn't be imported, cleared only by a later import.
    public long LastMailboxCheckOkUnixSeconds { get; set; }
    public string? LastMailboxCheckError { get; set; }
    public string? LastSyncFailure { get; set; }
    public long LastSyncFailureUnixSeconds { get; set; }
    public long? SubLastPublishedUnixSeconds { get; set; }
    /// When the Owner last asked for the latest catalog, from the relay; 0 if never.
    public long CatalogRefreshRequestedUnixSeconds { get; set; }

    /// Receipts, statuses and the receive key held across a pickup, for the catalog mailbox.
    public MailboxDeliveryState CatalogDelivery { get; set; } = new();

    /// Sub-side change detector, recorded only after a successful upload so a failure leaves the change pending.
    public string? LastPublishedCatalogDigest { get; set; }
    public long LastPublishedCatalogUnixSeconds { get; set; }

    /// Compared against the relay's delivery receipt so a push that never reached the Owner is published again.
    public int LastPublishedMailboxSnapshotId { get; set; }

    /// Sub-side display state for the Sync tab: the most recent automatic publish attempt.
    public long LastPublishAttemptUnixSeconds { get; set; }
    public Relay.MailboxPublishOutcome? LastPublishOutcome { get; set; }
    public string? LastPublishError { get; set; }
    public long NextPublishRetryUnixSeconds { get; set; }

    /// Reset when the pairing ends.
    public Rulebook.RulebookPairingState Rulebook { get; set; } = new();

    /// UI only; never controls pairing.
    public string? LastRevocationDeliveryStatus { get; set; }
    public long LastRevocationDeliveryUpdatedAt { get; set; }

    public bool IsPaired => Paired && !string.IsNullOrWhiteSpace(PeerName) && !string.IsNullOrWhiteSpace(PeerWorld);

    /// Every character of the other person this pairing knows. PeerName/PeerWorld above is only their current
    /// character; identity checks go through IsConfirmedCharacter.
    public List<PeerCharacter> PeerCharacters { get; set; } = new();

    /// The character the peer's latest record said it was on, and when that record was published.
    public string? PresenceName { get; set; }
    public string? PresenceWorld { get; set; }
    public long PresenceAt { get; set; }

    /// Records at or below this are stale or replayed and are ignored.
    public long LastAppliedPeerRecordSeq { get; set; }

    /// Sub side: the collar preset this Owner's bare `collar lock` and pairing acceptance apply. Null or no longer usable
    /// falls back to the first preset this Owner may use.
    public string? DefaultCollarPresetId { get; set; }

    /// Owner side: the collars the Sub's latest catalog offered. Null = that catalog had no collars section (older Sub).
    public List<PeerCollarEntry>? PeerCollars { get; set; }

    /// Owner side: the collar last picked in the collar picker, by preset id.
    public string? LastPickedCollarId { get; set; }

    /// Owner side: the Sub's allowed leash types beyond the Chain, from their character record. Null = their version
    /// doesn't know leash types, so they only get a bare `leash`.
    public List<string>? PeerLeashTypes { get; set; }

    /// Owner side: the Sub's character record says it understands `outfit strip` / `outfit dress`.
    public bool PeerOutfitStrip { get; set; }

    /// Owner side: the leash look last equipped for this Sub, formatted as on the wire.
    public string? LastLeashLook { get; set; }
    public bool AskLeashLook { get; set; }

    public bool PeerAllowsLeash(LeashType type) =>
        type == LeashType.Chain || PeerLeashTypes?.Contains(LeashPalette.TypeWord(type)) == true;

    /// Live relay frames this install sent on this pairing; the next uses max(this + 1, unix ms) so a config restored
    /// from a backup can't reuse a number the peer already accepted.
    public long OutgoingFrameSeq { get; set; }
    /// Frames from the peer at or below this are replays and are ignored.
    public long LastAcceptedFrameSeq { get; set; }

    public long NextOutgoingFrameSeq()
    {
        OutgoingFrameSeq = Math.Max(OutgoingFrameSeq + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        return OutgoingFrameSeq;
    }

    /// Chat messages have their own sequence: stored chat can arrive after newer commands without looking replayed.
    public long OutgoingChatSeq { get; set; }
    public long LastAcceptedChatSeq { get; set; }

    public long NextOutgoingChatSeq()
    {
        OutgoingChatSeq = Math.Max(OutgoingChatSeq + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        return OutgoingChatSeq;
    }

    /// What the relay last said about the peer's live connection; NeedsUpdate is kept across sessions for the badge.
    public PeerRelayState PeerRelayState { get; set; }
    public long PeerRelayStateAt { get; set; }
    /// The relay only stores a record whose seq is higher than the last one. Never below the publish time, so an
    /// install restored from a backup can't fall behind what the relay already holds.
    public long OutgoingCharactersSeq { get; set; }

    public long NextOutgoingCharactersSeq()
    {
        OutgoingCharactersSeq = Math.Max(OutgoingCharactersSeq + 1, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return OutgoingCharactersSeq;
    }
    /// The peer has published at least one record, so it runs a version that knows about linked characters.
    public bool PeerPublishesCharacters { get; set; }
    /// Owner side: the Sub's client sends apply receipts (its record says so, or one was accepted), so a missing
    /// receipt means "not confirmed" rather than "their version doesn't confirm".
    public bool PeerSendsReceipts { get; set; }
    /// Owner side: my characters the Sub has confirmed, from the Sub's latest record.
    public List<CharacterRef> PeerAcceptedMine { get; set; } = new();

    /// This install's character the pairing was made from; null for pairings made before linked characters existed.
    public string? PairedFromName { get; set; }
    public string? PairedFromWorld { get; set; }
    /// Set at activation (possibly off the main thread); the characters publisher fills PairedFrom* on the next frame.
    public bool RecordPairedFrom { get; set; }

    /// A pairing saved before linked characters existed knows only PeerName/PeerWorld; that becomes its first one.
    public void EnsureCharactersMigrated()
    {
        if (PeerCharacters.Count > 0 || string.IsNullOrWhiteSpace(PeerName) || string.IsNullOrWhiteSpace(PeerWorld)) return;
        PeerCharacters.Add(new PeerCharacter { Name = PeerName!, World = PeerWorld!, State = PeerCharacterState.Confirmed, ConfirmedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
    }

    public PeerCharacter? FindPeerCharacter(string? name, string? world)
    {
        EnsureCharactersMigrated();
        return PeerCharacters.FirstOrDefault(c => c.Is(name, world));
    }

    public bool IsConfirmedCharacter(string? name, string? world) => FindPeerCharacter(name, world) is { State: PeerCharacterState.Confirmed };

    /// For chat types that carry no world; callers still require the match to be unambiguous across pairings.
    public bool HasConfirmedName(string? name) => ConfirmedCharacters.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public IEnumerable<PeerCharacter> ConfirmedCharacters
    {
        get
        {
            EnsureCharactersMigrated();
            return PeerCharacters.Where(c => c.State == PeerCharacterState.Confirmed);
        }
    }

    /// The fresher of the published presence and the character the last accepted frame named, else the first confirmed
    /// character. Rewrites PeerName/PeerWorld so every label and world lookup follows; returns true if it changed.
    public bool ResolveTarget()
    {
        var confirmed = ConfirmedCharacters.ToList();
        if (confirmed.Count == 0) return false;

        var presence = confirmed.FirstOrDefault(c => c.Is(PresenceName, PresenceWorld));
        var lastSeen = confirmed.Where(c => c.LastSeenAt > 0).OrderByDescending(c => c.LastSeenAt).FirstOrDefault();
        var target = (presence, lastSeen) switch
        {
            ({ } p, { } s) => s.LastSeenAt > PresenceAt ? s : p,
            ({ } p, null) => p,
            (null, { } s) => s,
            _ => confirmed.FirstOrDefault(c => c.Is(PeerName, PeerWorld)) ?? confirmed[0],
        };

        if (PeerName == target.Name && PeerWorld == target.World) return false;
        PeerName = target.Name;
        PeerWorld = target.World;
        return true;
    }

    /// Unpairing forgets every character and presence of this pairing.
    public void ClearCharacters()
    {
        PeerCharacters.Clear();
        PeerAcceptedMine.Clear();
        PresenceName = PresenceWorld = null;
        PresenceAt = 0;
        LastAppliedPeerRecordSeq = 0;
        PeerPublishesCharacters = false;
        PeerSendsReceipts = false;
    }
}

public enum PeerRelayState
{
    Unknown,
    /// A frame reached the peer's live connection.
    Reachable,
    /// The peer was connected before but isn't now.
    Offline,
    /// The peer's install has never opened a live connection: it runs a version from before live messaging.
    NeedsUpdate,
}

public enum PeerCharacterState
{
    Confirmed,

    /// Sub side only: an Owner character announced but not yet confirmed by the Sub. Commands sent from it are refused.
    Pending,

    /// Sub side only: refused by the Sub; not offered again unless the Owner unlinks and re-links it.
    Rejected,
}

[Serializable]
public class CharacterRef
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";

    public bool Is(string? name, string? world) =>
        string.Equals(Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(World, world, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Name}@{World}";
}

[Serializable]
public class PeerCharacter : CharacterRef
{
    public PeerCharacterState State { get; set; }
    public long ConfirmedAt { get; set; }
    /// Last accepted frame naming this character; 0 = never.
    public long LastSeenAt { get; set; }
}

public enum MyCharacterState
{
    Linked,

    /// Was linked; kept so it can be published as removed.
    Unlinked,

    /// The user asked never to be prompted for it. Never published.
    Never,
}

[Serializable]
public class MyCharacter : CharacterRef
{
    public MyCharacterState State { get; set; }
    public long ChangedAt { get; set; }
}

/// The private key is DPAPI-protected on Windows; under Wine that gives no real confidentiality, and Settings must say so.
[Serializable]
public class DeviceIdentityState
{
    public string? PublicKeyX { get; set; }
    public string? PublicKeyY { get; set; }

    /// DPAPI-protected scalar, or the plain scalar when DPAPI was unavailable. Never exported, sent or logged.
    public byte[]? ProtectedPrivateKey { get; set; }

    /// Whether ProtectedPrivateKey was DPAPI-protected when written (null = legacy). Without it, ciphertext that DPAPI
    /// can no longer decrypt was mistaken for the plain scalar.
    public bool? IsProtected { get; set; }

    /// Recomputed from PublicKeyX/Y if absent; never trusted on its own.
    public string? DeviceKeyId { get; set; }

    public bool HasIdentity => PublicKeyX is not null && PublicKeyY is not null && ProtectedPrivateKey is not null;

    /// Set only by an explicit reset, never by first-time generation.
    public DateTime? LastResetUtc { get; set; }
}

/// A revocation whose relay call is failing, retried with backoff until it succeeds or expires. Never restores pairing.
[Serializable]
public class RevocationRetryEntry
{
    public string PairIdHash { get; set; } = "";
    public int PairEpoch { get; set; }
    public int Sequence { get; set; }
    public string Reason { get; set; } = "";
    public long CreatedAt { get; set; }
    public long ExpiresAt { get; set; }
    public string Signature { get; set; } = "";
    public int Attempt { get; set; }
    public long NextAttemptAtUnixSeconds { get; set; }
}

/// Effects Custom Triggers applied since the last revert. Chat is never tracked - a sent message can't be taken back.
[Serializable]
public class CustomTriggerEffectsState
{
    public bool Title { get; set; }
    public bool Outfit { get; set; }
    public bool Gesture { get; set; }
    public List<Guid> MoodleStatusIds { get; set; } = new();
    /// Owner-written moodles, removed by id: the ledger can't re-apply them, so they never go through it.
    public List<Guid> CustomMoodleIds { get; set; } = new();
    public List<string> RestraintDeviceIds { get; set; } = new();

    public bool Any => Title || Outfit || Gesture || MoodleStatusIds.Count > 0 || CustomMoodleIds.Count > 0 || RestraintDeviceIds.Count > 0;
}

[Serializable]
public class CodeInvitationState
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool IsInviter { get; set; }
    public string Code { get; set; } = "";
    public string InvitationId { get; set; } = "";

    public PairingDirection Direction { get; set; }
    public long ExpiresAt { get; set; }

    /// Inviter: "waiting" or "needs-confirm". Accepter: "waiting" for the inviter to confirm.
    public string Status { get; set; } = "waiting";

    public string? PeerName { get; set; }
    public string? PeerWorld { get; set; }
    public string? PeerTriggerPhrase { get; set; }
    /// The accepting side's version can't receive live messages, so this can't be confirmed.
    public bool PeerNeedsUpdate { get; set; }
    public string? PeerDeviceKeyId { get; set; }
    public string? PeerPublicKeyX { get; set; }
    public string? PeerPublicKeyY { get; set; }

    /// Accepter: pre-generated so a collar applied at accept time already knows its owning pairing.
    public Guid PairingId { get; set; } = Guid.NewGuid();
    public long AcceptedAt { get; set; }
}

/// DPAPI-protected like the device key, with the same Wine caveat.
[Serializable]
public class RecoveryState
{
    public byte[]? ProtectedCode { get; set; }
    public bool? IsProtected { get; set; }

    public bool CodeAcknowledged { get; set; }

    /// A different fingerprint means the backup is stale.
    public string? UploadedFingerprint { get; set; }
    public long LastUploadAt { get; set; }

    /// Backups from regenerated codes whose relay copy still needs deleting.
    public List<string> PendingDeletes { get; set; } = new();

    public bool HasCode => ProtectedCode is { Length: > 0 };
}

[Serializable]
public class PendingRelayOperationState
{
    public string Kind { get; set; } = "";
    public string OperationId { get; set; } = "";
    public string? Target { get; set; }
    public long ExpiresAt { get; set; }

    /// Kept so an invite interrupted by a restart resumes with its original direction.
    public PairingDirection Direction { get; set; }
}

/// Lets reset-imports remove only imported entries. Defaults to Manual so entries saved before this field stay put.
public enum ImportSource
{
    Manual,
    Imported,
}

/// Never authoritative: the Sub's client validates every command when it arrives.
[Serializable]
public class QuickCommand
{
    public string Label { get; set; } = "";
    public string Command { get; set; } = "";

    public ImportSource Source { get; set; } = ImportSource.Manual;

    /// Which paired Sub's snapshot this came from, so a later snapshot replaces only its own entries. Null for manual/legacy entries.
    public string? SourcePairIdHash { get; set; }

    /// The design/gesture/moodle this entry applies, used to skip duplicates on import regardless of command shape.
    public string? Target { get; set; }

    /// Kept in sync with the encoded suffix in Command. Empty means unconfigured, and it can't be sent yet.
    public List<RestraintRuleAssignment>? RestraintRules { get; set; }

    /// Null keeps a legacy captured-device command.
    public string? RestraintCatalogId { get; set; }
    public ulong? RestraintItemId { get; set; }
    /// A mod restraint whose item is chosen at each send from the mod's pieces; Command stays empty and ForPiece
    /// builds what's sent.
    public bool RestraintPickAtSend { get; set; }
    /// The piece last sent from a pick-at-send restraint, preselected next time.
    public ulong? RestraintLastPick { get; set; }
    /// Sent as a redraw request: the Sub's character is redrawn when the restraint goes on and comes off.
    public bool RestraintRedraw { get; set; }

    /// Lets the Owner group and order gestures like the animation picker. Null/0 for older imports ("Ungrouped").
    public string? GestureModName { get; set; }
    public string? GestureGroupName { get; set; }
    public int GestureGroupOrder { get; set; }
    public int GestureOptionOrder { get; set; }

    /// UI-only mirror of the style encoded in Command, which stays the source of truth.
    public bool TitleIsPrefix { get; set; }
    public Vector3? TitleColor { get; set; }
    public Vector3? TitleGlow { get; set; }

    public bool IsFavorite { get; set; }

    /// An unsaved copy that sends one piece of a pick-at-send mod restraint. The piece's name goes into the label, so
    /// feedback and the Owner's estimate name it.
    public QuickCommand ForPiece(ulong itemId, string pieceName)
    {
        var copy = (QuickCommand)MemberwiseClone();
        var label = $"{Label}: {pieceName}";
        copy.Label = label.Length > 80 ? label[..80].TrimEnd() : label;
        copy.RestraintItemId = itemId;
        copy.RestraintPickAtSend = false;
        copy.IsFavorite = false;
        copy.Command = RestraintCatalogId is { } catalogId && RestraintRules is { Count: > 0 } rules
            ? Commands.RestraintCommand.BuildCatalogLockCommand(catalogId, copy.Label, itemId, rules, RestraintRedraw)
            : "";
        return copy;
    }

    /// Sent as `moodle:"..."`. Null = the Sub's own default.
    public string? MoodleOverride { get; set; }

    /// Sent as `lockfor:`. Null = Permanent.
    public int? LockSeconds { get; set; }

    /// LockSeconds when favorited, so a later change on the row doesn't change the favorite.
    public int? FavoriteLockSeconds { get; set; }

    /// Restraint locks only: the Owner's own password for the lock, kept so they can see it. Only a salted hash is sent.
    public string? LockKey { get; set; }
    public string? FavoriteLockKey { get; set; }

    /// Restraint commands only: the Owner's own picture for it, in the plugin's images folder. Never sent or synced.
    public string? ImageFile { get; set; }
    /// The Sub's shared picture for it, written on import. ImageFile wins when both are set.
    public string? SharedImageFile { get; set; }
    /// The Sub has a picture for it, even when none could be shared.
    public bool SubHasPicture { get; set; }
    /// Where SharedImageFile is fetched from when it isn't on disk yet.
    public PictureReference? SharedPictureRef { get; set; }

    /// CustomMoodles entries only: what the builder edits; Command is regenerated from it on save.
    public Commands.CustomMoodle? CustomMoodle { get; set; }

    /// Restraint commands only: whether the lock it sets can be struggled against.
    public Commands.StruggleLevel Struggle { get; set; }
    public int StrugglePenaltyMinutes { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public Commands.StruggleSetting StruggleSetting => new(Struggle, StrugglePenaltyMinutes);
}

[Serializable]
public class OwnerQuickCommands
{
    public List<QuickCommand> Titles { get; set; } = new();
    public List<QuickCommand> Outfits { get; set; } = new();
    public List<QuickCommand> Gestures { get; set; } = new();
    public List<QuickCommand> Follow { get; set; } = new();
    public List<QuickCommand> Moodles { get; set; } = new();
    /// Moodles the Owner wrote. Kept apart from Moodles, which catalog sync rebuilds from the Sub's export.
    public List<QuickCommand> CustomMoodles { get; set; } = new();
    public List<QuickCommand> Aliases { get; set; } = new();

    /// Each entry needs RestraintRules assigned before it can be sent.
    public List<QuickCommand> Restraints { get; set; } = new();

    /// Favorites for the built-in fixed actions, which have no QuickCommand to flag (see FixedActionIds).
    public HashSet<string> FavoriteFixedActions { get; set; } = new();

    /// Null = the Sub's own leash default.
    public string? LeashMoodleOverride { get; set; }

    public int LeashLengthYalms { get; set; } = 3;

    /// Sent with each leash as `duty:pause`; the Sub's client then pauses that leash while in a duty.
    public bool PauseLeashInDuties { get; set; }

    /// Whose imported rows the lists above hold, besides the Owner's own. The UI edits rows by list position, so
    /// other Subs' imports are moved out to HiddenImports rather than filtered at draw time.
    public string? ShownPairIdHash { get; set; }
    public Dictionary<string, ImportedQuickCommands> HiddenImports { get; set; } = new();

    /// Bumped whenever ShowPair moves rows, so an open editor can drop list positions that no longer hold.
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public int ShownVersion { get; private set; }

    private (string Name, List<QuickCommand> List)[] ImportableLists() =>
        [("Titles", Titles), ("Outfits", Outfits), ("Gestures", Gestures), ("Moodles", Moodles), ("Restraints", Restraints), ("Aliases", Aliases)];

    private ImportedQuickCommands Shown => new() { Titles = Titles, Outfits = Outfits, Gestures = Gestures, Moodles = Moodles, Restraints = Restraints, Aliases = Aliases };

    /// The lists an import for that Sub reconciles: the visible ones when it's shown, else its hidden set.
    public ImportedQuickCommands ListsFor(string pairIdHash)
    {
        if (pairIdHash == ShownPairIdHash)
            return Shown;
        if (!HiddenImports.TryGetValue(pairIdHash, out var hidden))
            HiddenImports[pairIdHash] = hidden = new ImportedQuickCommands();
        return hidden;
    }

    /// Every row, shown or hidden, for work that must reach every Sub's rows (migrations, picture fetches).
    public IEnumerable<QuickCommand> AllRows(Func<ImportedQuickCommands, List<QuickCommand>> category) =>
        category(Shown).Concat(HiddenImports.Values.SelectMany(category));

    /// Puts the given Sub's imports in the visible lists and moves every other Sub's out. True when anything moved.
    /// `recheck` also moves stray rows when the shown Sub hasn't changed (a config written by an earlier version).
    public bool ShowPair(string? pairIdHash, bool recheck = false)
    {
        if (pairIdHash == ShownPairIdHash && (!recheck || (pairIdHash is null || !HiddenImports.ContainsKey(pairIdHash))
            && !ImportableLists().Any(l => l.List.Any(c => c.SourcePairIdHash is { } h && h != pairIdHash))))
            return false;
        foreach (var (name, list) in ImportableLists())
        {
            foreach (var cmd in list.Where(c => c.SourcePairIdHash is { } h && h != pairIdHash).ToList())
            {
                list.Remove(cmd);
                if (!HiddenImports.TryGetValue(cmd.SourcePairIdHash!, out var hidden))
                    HiddenImports[cmd.SourcePairIdHash!] = hidden = new ImportedQuickCommands();
                hidden.Get(name).Add(cmd);
            }
            if (pairIdHash is not null && HiddenImports.TryGetValue(pairIdHash, out var restore))
            {
                list.AddRange(restore.Get(name));
                list.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (pairIdHash is not null)
            HiddenImports.Remove(pairIdHash);
        foreach (var empty in HiddenImports.Where(h => h.Value.IsEmpty).Select(h => h.Key).ToList())
            HiddenImports.Remove(empty);
        ShownPairIdHash = pairIdHash;
        ShownVersion++;
        return true;
    }
}

[Serializable]
public class CatalogContentStamp
{
    public string Digest { get; set; } = "";
    public long ChangedAt { get; set; }
}

/// One Sub's imported rows, kept aside while another Sub is active.
[Serializable]
public class ImportedQuickCommands
{
    public List<QuickCommand> Titles { get; set; } = new();
    public List<QuickCommand> Outfits { get; set; } = new();
    public List<QuickCommand> Gestures { get; set; } = new();
    public List<QuickCommand> Moodles { get; set; } = new();
    public List<QuickCommand> Restraints { get; set; } = new();
    public List<QuickCommand> Aliases { get; set; } = new();

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool IsEmpty => Titles.Count + Outfits.Count + Gestures.Count + Moodles.Count + Restraints.Count + Aliases.Count == 0;

    public List<QuickCommand> Get(string name) => name switch
    {
        "Titles" => Titles,
        "Outfits" => Outfits,
        "Gestures" => Gestures,
        "Moodles" => Moodles,
        "Restraints" => Restraints,
        _ => Aliases,
    };
}

/// Shared between CollarWindow and QuickAccessMenu so the ids never drift.
public static class FixedActionIds
{
    public const string CollarLock = "collarLock";
    public const string CollarUnlock = "collarUnlock";
    public const string ClearMoodle = "clearMoodle";
    public const string RestraintUnlock = "restraintUnlock";
    public const string ClearTitle = "clearTitle";
    public const string UnlockOutfit = "unlockOutfit";
    public const string LeashDefault = "leashDefault";
    public const string UnleashDefault = "unleashDefault";
    public const string Teleport = "teleport";
    public const string CustomTriggerRevert = "customTriggerRevert";
    public const string StopAnimation = "stopAnimation";
}

/// The pre-preset single collar. Read once by Plugin.MigrateConfiguration into a preset, never written back.
[Serializable]
public class CollarState
{
    public ulong? ItemId { get; set; }
    public byte Stain { get; set; }
    public byte Stain2 { get; set; }
    public ulong? RingItemId { get; set; }
    public byte RingStain { get; set; }
    public byte RingStain2 { get; set; }
    public string? MoodleStatusId { get; set; }
    public string? MoodleStatusName { get; set; }

    public bool IsConfigured => ItemId is not null || RingItemId is not null;
}

/// One of the Sub's collars. Whether it's locked lives in SlotLockManager and PluginConfig.CollarLockedPresetId.
[Serializable]
public class CollarPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";

    public ulong? ItemId { get; set; }
    public byte Stain { get; set; }
    public byte Stain2 { get; set; }

    /// Optional left-ring piece, locked and released together with the Neck item.
    public ulong? RingItemId { get; set; }
    public byte RingStain { get; set; }
    public byte RingStain2 { get; set; }

    public string? MoodleStatusId { get; set; }
    public string? MoodleStatusName { get; set; }

    /// False limits it to PairingIds.
    public bool AllOwners { get; set; } = true;
    public List<Guid> PairingIds { get; set; } = new();

    public bool HasNeckItem => ItemId is not null;
    public bool HasRing => RingItemId is not null;
    public bool IsConfigured => HasNeckItem || HasRing;
    public bool HasMoodleAssigned => MoodleStatusId is not null;

    public bool UsableBy(Guid pairingId) => AllOwners || PairingIds.Contains(pairingId);

    public CollarPreset Clone() => new()
    {
        Id = Id, Name = Name, ItemId = ItemId, Stain = Stain, Stain2 = Stain2,
        RingItemId = RingItemId, RingStain = RingStain, RingStain2 = RingStain2,
        MoodleStatusId = MoodleStatusId, MoodleStatusName = MoodleStatusName,
        AllOwners = AllOwners, PairingIds = new List<Guid>(PairingIds),
    };
}

/// Owner side: a collar the Sub offered this Owner. Only the id is ever sent back.
[Serializable]
public class PeerCollarEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
}

[Serializable]
public class CollarSettings
{
    public List<CollarPreset> Presets { get; set; } = new();

    public CollarPreset? Find(string? id) => id is null ? null : Presets.FirstOrDefault(p => p.Id == id);

    public IEnumerable<CollarPreset> UsableBy(Guid pairingId) => Presets.Where(p => p.IsConfigured && p.UsableBy(pairingId));

    /// The pairing's chosen default while that Owner may still use it, else the first preset they may use.
    public CollarPreset? DefaultFor(Guid pairingId, string? chosenId) =>
        Find(chosenId) is { } chosen && chosen.IsConfigured && chosen.UsableBy(pairingId) ? chosen : UsableBy(pairingId).FirstOrDefault();

    public bool NameTaken(string name, string? exceptId) =>
        Presets.Any(p => p.Id != exceptId && string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    public void ForgetPairing(Guid pairingId)
    {
        foreach (var preset in Presets)
            preset.PairingIds.Remove(pairingId);
    }
}

public enum LeashStyle { Chain, Line }

public enum WornRestraintKind { Device, Catalog, AdHoc }

/// Enough to apply the restraint again: Device by its saved device, Catalog by catalog id and item, AdHoc inline.
[Serializable]
public class WornRestraint
{
    public string RuntimeId { get; set; } = "";
    public WornRestraintKind Kind { get; set; }
    /// The name the Owner's command used; what `restraint unlock <name>` and the struggle/key notices carry.
    public string Reference { get; set; } = "";
    public string? DeviceId { get; set; }
    public string? CatalogId { get; set; }
    public ApiEquipSlot? Slot { get; set; }
    public ulong? ItemId { get; set; }
    public byte Stain { get; set; }
    public byte Stain2 { get; set; }
    public List<RestraintRuleAssignment> Rules { get; set; } = new();
    public string? MoodleOverride { get; set; }
    /// The Sub's own setting or the Owner's command asked for a redraw; also redraws when it comes off.
    public bool Redraw { get; set; }
    /// Null while the restraint isn't locked.
    public WornRestraintLock? Lock { get; set; }
}

[Serializable]
public class WornRestraintLock
{
    /// The pairing whose Owner set it; escapes and key unlocks are reported to them.
    public Guid? ByPairingId { get; set; }
    /// UTC so it keeps counting through restarts. Null = Permanent.
    public DateTime? ExpiresAtUtc { get; set; }
    public Commands.StruggleLevel StruggleLevel { get; set; }
    public int StrugglePenaltyMinutes { get; set; }
    public DateTime? StruggleNextTryUtc { get; set; }
    /// `salt.hash` of the Owner's password, never the password itself.
    public string? Key { get; set; }
    public DateTime? KeyNextTryUtc { get; set; }
    /// Held by an escalation ladder's stage: struggling moves the ladder instead of only this restraint.
    public bool Ladder { get; set; }

    public Commands.StruggleSetting Struggle => new(StruggleLevel, StrugglePenaltyMinutes);
}

/// Persisted so SlotLockManager can keep enforcing after a reload.
[Serializable]
public class SlotLockEntry
{
    public ApiEquipSlot Slot { get; set; }
    public string Owner { get; set; } = "";
    public ulong ItemId { get; set; }
    public byte Stain { get; set; }
    public byte Stain2 { get; set; }

    /// Suspended entries only: the owner no longer locks it, so it's shown again on release but not re-locked.
    public bool Unlocked { get; set; }
}

/// What a slot showed when `Holder` took it. Entries for one slot are saved oldest holder first.
[Serializable]
public class SlotEarlierPieceEntry
{
    public ApiEquipSlot Slot { get; set; }
    public string Holder { get; set; } = "";
    public ulong ItemId { get; set; }
    public byte Stain { get; set; }
    public byte Stain2 { get; set; }

    /// Taken by an older version, so there's nothing recorded to put back.
    public bool Unknown { get; set; }
}

[Serializable]
public class PermissionSet
{
    public bool Title { get; set; }
    public bool Outfit { get; set; }
    public bool Gesture { get; set; }

    public bool Follow { get; set; }

    public bool Collar { get; set; }
    public bool Moodles { get; set; }
    /// Moodles the Owner writes themselves: their text, shown to others through sync. Also needs Moodles.
    public bool OwnerWrittenMoodles { get; set; }

    public bool Restraints { get; set; }

    /// Lets a Custom Trigger send arbitrary chat, so it has its own opt-in (see CustomChatAcknowledged).
    public bool CustomChatMessages { get; set; }

    /// No longer read: catalog sync is always on. Kept so older configs still load cleanly.
    [Obsolete("Catalog sync is always on.")]
    public bool RelayCatalogSync { get; set; }

    public bool Teleport { get; set; }

    /// Also requires ToyControlAcknowledged before it can be enabled.
    public bool ToyControl { get; set; }

    /// Rulebook consequences fire with no click from either person; needs RulebookAcknowledged.
    public bool Rulebook { get; set; }

    /// Lets an Owner cage the Sub, closing their escapes until it opens; needs CageAcknowledged.
    public bool Cage { get; set; }
}

/// Gagged always garbles chat while active; animations on any kind are optional cosmetics.
public enum RestraintRuleKind
{
    ForcedPose,
    WalkOnly,
    ActionBlock,
    Gagged,
    ArmsCuffed,
    LegsCuffed,
    FullBodyCuffed,
    /// Last, so saved values don't shift.
    Blindfolded,
}

/// Strongest first: when several are active, the lowest value applies.
public enum BlindfoldLevel
{
    Full,
    Heavy,
    Light,
}

/// Heavy is 0 so configs and commands from before levels stay Heavy.
public enum GagLevel
{
    Heavy,
    Medium,
    Light,
}

/// What a set of cuff rules draws: Arms Cuffed = Wrists, Legs Cuffed = Ankles, Full Body Cuffed = all three.
[Flags]
public enum CuffSet
{
    None = 0,
    Wrists = 1,
    Ankles = 2,
    /// The chain from the wrists to the ankles.
    Linked = 4,
}

public static class CuffSets
{
    public static bool IsCuff(RestraintRuleKind kind) =>
        kind is RestraintRuleKind.ArmsCuffed or RestraintRuleKind.LegsCuffed or RestraintRuleKind.FullBodyCuffed;

    public static CuffSet For(RestraintRuleKind kind) => kind switch
    {
        RestraintRuleKind.ArmsCuffed => CuffSet.Wrists,
        RestraintRuleKind.LegsCuffed => CuffSet.Ankles,
        RestraintRuleKind.FullBodyCuffed => CuffSet.Wrists | CuffSet.Ankles | CuffSet.Linked,
        _ => CuffSet.None,
    };

    public static CuffSet Drawn(IEnumerable<RestraintRuleAssignment>? rules)
    {
        var set = CuffSet.None;
        if (rules is null) return set;
        foreach (var rule in rules)
            if (rule.Drawn) set |= For(rule.Kind);
        return set;
    }
}

/// PoseModeId only matters for ForcedPose (1=GroundSit, 2=Sit, 3=Doze; 0 = mod pose via AnimationId).
/// AnimationId is the held animation for the cuffed/gagged kinds. CustomizePreset* only matter for Gagged.
[Serializable]
public class RestraintRuleAssignment
{
    public RestraintRuleKind Kind { get; set; }
    public int PoseModeId { get; set; }
    public string? AnimationId { get; set; }
    public string? AnimationLabel { get; set; }
    public string? CustomizePresetId { get; set; }
    public string? CustomizePresetLabel { get; set; }
    /// Gagged only.
    public GagLevel GagLevel { get; set; }
    /// Blindfolded only.
    public BlindfoldLevel BlindfoldLevel { get; set; }

    /// Cuff kinds only: also draw the cuffs.
    public bool Drawn { get; set; }
}

/// A single gear piece in any lockable slot, carrying one or more restriction rules.
[Serializable]
public class RestraintDeviceDefinition
{
    public RestraintSourceKind SourceKind { get; set; } = RestraintSourceKind.Item;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ApiEquipSlot? Slot { get; set; }
    public ulong? ItemId { get; set; }
    public byte Stain { get; set; }
    public byte Stain2 { get; set; }
    public string Name { get; set; } = "";
    public List<RestraintRuleAssignment> Rules { get; set; } = new();

    public AttachedMoodleRef? AttachedMoodle { get; set; }

    /// Redraws the character when it goes on, whatever "Redraw after a mod change" is set to.
    public bool RedrawOnApply { get; set; }
}

public enum RestraintSourceKind { Item, PenumbraCatalog }

/// DurationMs 0 holds until the outer ceiling or an explicit stop.
[Serializable]
public class PatternStep
{
    public int IntensityPercent { get; set; }
    public int DurationMs { get; set; }
}

/// Names can't collide with a built-in or another custom pattern (enforced when saving).
[Serializable]
public class ToyPattern
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<PatternStep> Steps { get; set; } = new();
    public bool Loop { get; set; }
}

/// PlayerDamage (name kept for saved configs) fires on damage from any source. SpellCastOnYou fires on any action
/// used on you by another player. All three player-sourced kinds can be narrowed by SourcePlayers.
public enum ToyTriggerKind
{
    HealthPercent,
    PlayerDamage,
    RestrictionActive,
    SpellCastOnYou,
    EmoteOnYou,
}

/// Exactly one of IntensityPercent/PatternName is set. ToyTriggerEvaluator enforces a 2 s cooldown floor.
[Serializable]
public class ToyTriggerRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; }
    public ToyTriggerKind Kind { get; set; }

    public int HealthPercentThreshold { get; set; } = 50;

    public RestraintRuleKind RestrictionKind { get; set; }

    /// Empty means any job.
    public List<uint> SpellJobIds { get; set; } = new();

    /// Empty means any action.
    public List<uint> SpellActionIds { get; set; } = new();

    /// Empty means any emote targeted at you.
    public List<uint> EmoteIds { get; set; } = new();

    /// "Name Surname" (any world) or "Name Surname@World". Empty means anyone.
    public List<string> SourcePlayers { get; set; } = new();

    /// Exactly one of these two is set.
    public int? IntensityPercent { get; set; }
    public string? PatternName { get; set; }

    /// Only used with IntensityPercent. Null uses the default ceiling, like an untimed Owner vibrate.
    public int? DurationSeconds { get; set; }

    public int CooldownSeconds { get; set; } = 5;
}

/// LocalCatalog/ImportedPeerCatalog are persisted separately by CatalogStore.
[Serializable]
public class RestraintMapping
{
    public Dictionary<string, RestraintDeviceDefinition> Devices { get; set; } = new();

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public Dictionary<string, RestraintCatalogEntry> LocalCatalog { get; set; } = new();

    /// Each Sub's imported catalog by pair id hash ("" for an import with no pairing).
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public Dictionary<string, Dictionary<string, RestraintCatalogExportEntry>> PeerCatalogs { get; set; } = new();

    /// A fresh empty dictionary when that Sub has none; write through PeerCatalogs.
    public Dictionary<string, RestraintCatalogExportEntry> PeerCatalogFor(string? pairIdHash) =>
        PeerCatalogs.TryGetValue(pairIdHash ?? "", out var catalog) ? catalog : new();

    public List<ConfiguredModRestraint> ConfiguredMods { get; set; } = new();

    // Set-only: an older config's inline catalogs are read for CatalogStore's migration, never written back.
    [Newtonsoft.Json.JsonProperty("LocalCatalog")]
    private Dictionary<string, RestraintCatalogEntry>? InlineLocalCatalog { set => LegacyLocalCatalog = value; }

    [Newtonsoft.Json.JsonProperty("ImportedPeerCatalog")]
    private Dictionary<string, RestraintCatalogExportEntry>? InlineImportedPeerCatalog { set => LegacyImportedPeerCatalog = value; }

    internal Dictionary<string, RestraintCatalogEntry>? LegacyLocalCatalog;
    internal Dictionary<string, RestraintCatalogExportEntry>? LegacyImportedPeerCatalog;
}

[Serializable]
public class ConfiguredModRestraint
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CatalogId { get; set; } = "";
    public string Name { get; set; } = "";

    /// Bare it toggles the restraint; after `restraint lock` it force-applies it. Empty = no word.
    public string Alias { get; set; } = "";

    public ulong? ItemId { get; set; }
    public List<RestraintRuleAssignment> Rules { get; set; } = new();

    public AttachedMoodleRef? AttachedMoodle { get; set; }

    /// Redraws the character when it goes on, whatever "Redraw after a mod change" is set to.
    public bool RedrawOnApply { get; set; }

    /// A copied picture's file name in the plugin's images folder. Only its small copy is shared.
    public string? ImageFile { get; set; }
    /// The small JPEG copy of ImageFile that travels to the Owner in the catalog.
    public string? ThumbnailFile { get; set; }
    /// The size ThumbnailFile was encoded to fit, so it's only redone when the per-picture budget shrinks below it.
    public int ThumbnailTargetBytes { get; set; }
}

/// `ExpiresAtUtc` null = until the Owner clears it.
[Serializable]
public sealed class OwnerLockState
{
    public TitleLock? Title { get; set; }
    public OutfitLock? Outfit { get; set; }
    public List<MoodleLock> Moodles { get; set; } = new();
    /// Which pairing took each piece off; the pieces themselves are held by SlotLockManager.
    public List<OutfitStripRecord> OutfitStrips { get; set; } = new();
}

[Serializable]
public sealed class TitleLock
{
    public string Text { get; set; } = "";
    public bool IsPrefix { get; set; }
    public Vector3 Color { get; set; } = new(1, 1, 1);
    public Vector3? Glow { get; set; }
    public Guid? ByPairingId { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}

[Serializable]
public sealed class OutfitLock
{
    public string DesignName { get; set; } = "";
    public Guid? ByPairingId { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}

[Serializable]
public sealed class OutfitStripRecord
{
    public ApiEquipSlot Slot { get; set; }
    public Guid? ByPairingId { get; set; }
}

/// A moodle from the Sub's library (`StatusId`), or one the Owner wrote (`Custom`, re-applied from its data).
[Serializable]
public sealed class MoodleLock
{
    public Guid StatusId { get; set; }
    public string Name { get; set; } = "";
    public Commands.CustomMoodle? Custom { get; set; }
    /// Who Moodles shows as having applied a custom one.
    public string Applier { get; set; } = "Owner";
    public Guid? ByPairingId { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}

[Serializable]
public class ConfiguredModRestraintExportEntry
{
    public string Id { get; set; } = "";
    public string CatalogId { get; set; } = "";
    public string Name { get; set; } = "";
    public ulong? ItemId { get; set; }
    public List<RestraintRuleAssignment> Rules { get; set; } = new();

    /// Null on an older export.
    public string? Moodle { get; set; }

    /// Base64 JPEG thumbnail of the Sub's picture, or null. An older Owner ignores it.
    public string? Picture { get; set; }

    /// The Sub has a picture for it, whether or not one could be shared, so the Owner can say so.
    public bool HasPicture { get; set; }

    /// Relay catalogs carry this instead of Picture: the blob is fetched from the relay's picture store.
    public PictureReference? PictureRef { get; set; }

    public static ConfiguredModRestraintExportEntry From(ConfiguredModRestraint entry) => new()
    {
        Id = entry.Id, CatalogId = entry.CatalogId, Name = entry.Name,
        ItemId = entry.ItemId, Rules = entry.Rules,
        HasPicture = entry.ImageFile is not null,
        Moodle = entry.AttachedMoodle is { } m && MoodlesTextFormat.StripMarkup(m.StatusName).Trim() is { Length: > 0 } name && !name.Contains('"') ? name : null,
    };
}

/// A picture in the relay's picture store. Only ever travels inside the end-to-end encrypted catalog, since Key
/// decrypts the blob; the relay sees Id alone.
[Serializable]
public sealed class PictureReference
{
    public string Id { get; set; } = "";
    /// Hex SHA-256 of the JPEG, checked after decrypting.
    public string Sha256 { get; set; } = "";
    /// Base64url AES-256-GCM key.
    public string Key { get; set; } = "";
}

[Serializable]
public class RestraintCatalogEntry
{
    public string Id { get; set; } = "";
    public string ModDirectory { get; set; } = "";
    public string ModName { get; set; } = "";
    public Dictionary<string, List<string>> GroupSelections { get; set; } = new();
    public bool ModEnabled { get; set; }
    /// The items the mod offers with its saved choices; only these are accepted in a restraint command.
    public List<uint> ChangedItemIds { get; set; } = new();
    /// Item id (as text, for JSON) to the name of the one mod option that replaces it.
    public Dictionary<string, string> ItemNames { get; set; } = new();
    public string Label => ModName;
}

[Serializable]
public class RestraintCatalogExportEntry
{
    public string Id { get; set; } = "";
    public string ModName { get; set; } = "";
    public List<uint> ChangedItemIds { get; set; } = new();
    /// Null from an older Sub. Keys are item ids as text.
    public Dictionary<string, string>? ItemNames { get; set; }
    public string Label => ModName;

    public static RestraintCatalogExportEntry From(RestraintCatalogEntry entry) => new()
    {
        Id = entry.Id, ModName = entry.ModName, ChangedItemIds = entry.ChangedItemIds,
        ItemNames = entry.ItemNames.Count == 0 ? null : entry.ItemNames,
    };

    /// The piece name for an item, or null when the Sub didn't name it.
    public string? PieceName(ulong itemId) =>
        ItemNames is not null && ItemNames.TryGetValue(itemId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var name) ? name : null;
}

[Serializable]
public class PluginConfig : IPluginConfiguration
{
    public int Version { get; set; } = 10;

    public PluginRole Role { get; set; } = PluginRole.Sub;

    /// Used only while a Switch has no active pairing.
    public bool SwitchLastUsedOwnerView { get; set; }

    /// Migrated to true for installs that predate it, so they never see the Welcome window.
    public bool HasCompletedWelcome { get; set; }

    /// The plugin version whose changelog was last shown, so it opens once per update.
    public string? LastSeenChangelog { get; set; }

    /// Tracked per role. Rerun Tutorial doesn't touch these.
    public bool HasSeenOwnerTutorial { get; set; }

    public bool HasSeenSubTutorial { get; set; }

    public List<PairingState> Pairings { get; set; } = new();

    /// This install's own characters and whether each is linked to all of its pairings.
    public List<MyCharacter> MyCharacters { get; set; } = new();

    /// The linked character last published as current, kept so a record sent from an unlinked character doesn't
    /// tell the other person which one the user is on.
    public string? LastPublishedCurrentName { get; set; }
    public string? LastPublishedCurrentWorld { get; set; }

    /// Set when a pairing completes, possibly off the main thread; the characters publisher links whoever is logged in.
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public volatile bool LinkCurrentCharacterRequested;

    public const int MyCharactersMax = 20;
    public const int PeerCharactersMax = 32;

    public MyCharacter? FindMyCharacter(string? name, string? world) => MyCharacters.FirstOrDefault(c => c.Is(name, world));

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public IEnumerable<MyCharacter> LinkedCharacters => MyCharacters.Where(c => c.State == MyCharacterState.Linked);

    /// Returns true if anything changed. Old Unlinked/Never entries are dropped first when the list is full.
    public bool SetMyCharacterState(string name, string world, MyCharacterState state)
    {
        var existing = FindMyCharacter(name, world);
        if (existing is not null && existing.State == state) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (existing is null)
        {
            existing = new MyCharacter { Name = name, World = world };
            MyCharacters.Add(existing);
        }
        existing.State = state;
        existing.ChangedAt = now;
        while (MyCharacters.Count > MyCharactersMax &&
               MyCharacters.Where(c => c.State != MyCharacterState.Linked).OrderBy(c => c.ChangedAt).FirstOrDefault() is { } oldest)
            MyCharacters.Remove(oldest);
        return true;
    }

    /// Sub side: the relay reference for each shared picture's small copy, by its SHA-256, so unchanged content keeps
    /// one id and key across publishes and an unchanged picture is never uploaded again.
    public Dictionary<string, PictureReference> SharedPictureRefs { get; set; } = new();

    /// Where outgoing commands go and which direction shared tabs render. Null = none selected.
    public Guid? ActivePairingId { get; set; }

    /// At most one pairing can hold the Neck-slot lock.
    public Guid? CollarOwningPairingId { get; set; }

    /// The preset the owning pairing locked; null while unlocked.
    public string? CollarLockedPresetId { get; set; }

    /// Migration-only: the pre-multi-pairing field, read once by Plugin.MigrateConfiguration then nulled.
    public PairingState? Pairing { get; set; }

    public DeviceIdentityState DeviceIdentity { get; set; } = new();

    /// Sub side: when each kind of catalog export (file, mailbox) last changed content, keyed by picture mode.
    public Dictionary<string, CatalogContentStamp> CatalogContentStamps { get; set; } = new();

    /// The device key the relay last confirmed having on file through the presence hello; a reset key says hello again.
    public string? PresenceHelloDeviceKeyId { get; set; }

    /// Persisted so `customtrigger revert` still works after a reload.
    public CustomTriggerEffectsState CustomTriggerEffects { get; set; } = new();
    public List<RevocationRetryEntry> RevocationOutbox { get; set; } = new();
    public List<PendingRelayOperationState> PendingRelayOperations { get; set; } = new();

    /// At most 7 days each; see Relay/CodePairingService.cs.
    public List<CodeInvitationState> CodeInvitations { get; set; } = new();

    public RecoveryState Recovery { get; set; } = new();
    public PermissionSet Permissions { get; set; } = new();
    public GestureMapping GestureMapping { get; set; } = new();
    public WardrobeMapping WardrobeMapping { get; set; } = new();
    public RestraintMapping RestraintMapping { get; set; } = new();
    public MoodlesMapping MoodlesMapping { get; set; } = new();
    public CatalogScanState CatalogScans { get; set; } = new();

    public CollarSettings Collars { get; set; } = new();

    // Set-only: the single collar older versions saved, read once by Plugin.MigrateConfiguration.
    [Newtonsoft.Json.JsonProperty("Collar")]
    private CollarState? InlineLegacyCollar { set => LegacyCollar = value; }

    internal CollarState? LegacyCollar;

    public List<SlotLockEntry> SlotLocks { get; set; } = new();

    /// Locks a higher-priority owner took over, restored when it releases.
    public List<SlotLockEntry> SuspendedSlotLocks { get; set; } = new();

    public List<SlotEarlierPieceEntry> SlotEarlierPieces { get; set; } = new();

    /// While true, the Sub's own alias-triggered changes for that category are refused.
    public bool OutfitForceLocked { get; set; }
    public bool CollarForceLocked { get; set; }
    /// The single restraints lock older versions saved. Only read once, to release it: the restraints it covered
    /// weren't saved, so it can't be tied to any of them.
    public bool RestraintsForceLocked { get; set; }

    /// Every restraint the Sub wears, with its lock, so it can be put back after a reload or relog.
    public List<WornRestraint> WornRestraints { get; set; } = new();
    public bool ToyControlForceLocked { get; set; }

    /// Persisted so moodles whose source didn't survive a reload can still be removed.
    public Dictionary<string, Guid> AttachedMoodleHolds { get; set; } = new();

    /// Private: never synced, sent or included in the relay backup.
    public Achievements.AchievementState Achievements { get; set; } = new();

    /// Oathbound's own Collared/Leashed/Caged/Restrained/Gagged when nothing else was picked. On for older configs too.
    public bool UseBuiltinMoodles { get; set; } = true;

    /// The rulebook editor shows strikes, streaks, repeats, cooldowns and card weights.
    public bool RulebookAdvanced { get; set; }

    /// Titles, outfits and moodles the Owner locked on the Sub, put back after a reload and ended by their timers.
    public OwnerLockState OwnerLocks { get; set; } = new();

    public OwnerQuickCommands QuickCommands { get; set; } = new();

    public bool ShowLeashLine { get; set; } = true;

    public LeashStyle LeashStyle { get; set; } = LeashStyle.Chain;

    /// Experimental and needs Penumbra, so off until the viewer turns it on.
    public bool Show3DLeash { get; set; }

    /// Whether this client shows an Owner's hand closed on the leash it holds.
    public bool ClosedLeashHand { get; set; } = true;

    /// Whether this client shows an Owner's arm reaching to clip a leash on, and a Sub leaning into a taut one.
    public bool LeashReach { get; set; } = true;
    public bool LeashLean { get; set; } = true;

    /// Leash lines, drawn restraints and cage bounds share one draw list, so this covers all three.
    public bool DrawOverGameUi { get; set; }

    /// Viewer side: moves drawn nipple clamps off where the bones put them, for bodies the bones don't fit. In steps
    /// of LeashRenderer.ClampStep, within +-MaxClampAdjust.
    public int NippleClampOut { get; set; }
    public int NippleClampHeight { get; set; }
    public int NippleClampSpread { get; set; }
    public const int MaxClampAdjust = 250;

    /// Owner side: what the leash picker preselects. The leash's colours are the Owner's, drawn the same everywhere.
    public string DefaultLeashMetal { get; set; } = "steel";
    public string DefaultLeashHandle { get; set; } = LeashPalette.DefaultHandle;

    /// Sub side: off publishes a nipple chain or plug leash to synced bystanders as a chain from the neck.
    public bool ShowIntimateLeashesToOthers { get; set; }

    /// The Line style's default.
    public static readonly Vector3 DefaultLeashColor = new(0.68f, 0.07f, 0.10f);
    /// The Chain style's default: dark iron, lifted toward grey by the link highlights.
    public static readonly Vector3 DefaultChainColor = new(0.33f, 0.34f, 0.37f);

    public static Vector3 DefaultColorFor(LeashStyle style) => style == LeashStyle.Line ? DefaultLeashColor : DefaultChainColor;
    public const float MinLeashBrightness = 0.2f;
    /// Never fully transparent; hiding the line is what ShowLeashLine is for.
    public const float MinLeashOpacity = 0.2f;

    public Vector3 LeashColor { get; set; } = DefaultChainColor;
    public float LeashBrightness { get; set; } = 1f;
    public float LeashOpacity { get; set; } = 1f;

    public bool ShowDrawnRestraints { get; set; } = true;

    /// The cage's bounds drawn on the ground. Only on this client, never sent.
    public bool ShowCageBounds { get; set; } = true;
    public static readonly Vector3 DefaultRestraintColor = new(0.62f, 0.64f, 0.68f);
    /// Brightness and opacity share the leash's minimums.
    public Vector3 RestraintColor { get; set; } = DefaultRestraintColor;
    public float RestraintBrightness { get; set; } = 1f;
    public float RestraintOpacity { get; set; } = 1f;

    /// Changing it only affects messages sent/parsed afterwards.
    public string TriggerPhrase { get; set; } = "command";

    /// The Sub's own muffled sounds, mixed into gagged chat. Never sent to anyone.
    public List<string> GagSounds { get; set; } = new();

    /// Played when a chat message arrives, 1-16 as <se.1>-<se.16>; 0 = none.
    public int ChatSound { get; set; } = 2;

    public LookingForPairState LookingForPair { get; set; } = new();

    /// Never transmitted; only alias names cross chat.
    public AliasBook Aliases { get; set; } = new();

    public bool AutoRescanCatalogs { get; set; } = true;

    /// NO_KEY = unbound. The hotkey always triggers panic, safeword or not.
    public VirtualKey PanicHotkey { get; set; } = VirtualKey.NO_KEY;

    /// NO_KEY = unbound. Leashes and unleashes the Sub selected in the header.
    public VirtualKey LeashHotkey { get; set; } = VirtualKey.NO_KEY;
    public LeashHotkeyMode LeashHotkeyMode { get; set; } = LeashHotkeyMode.Press;

    /// Case-insensitive. Unset means `/obpanic` always triggers - a missing safeword must never block panic.
    public string? PanicSafeword { get; set; }


    /// Legacy; only seeds the mod picker during migration.
    public List<string> GestureFolderAllowlist { get; set; } = new();

    /// Empty means every installed mod.
    public HashSet<string> SelectedGestureMods { get; set; } = new();

    public string GestureModFolderFilter { get; set; } = "";

    /// Restraint folders are fail-closed: empty exposes no restraint options.
    public List<string> SelectedGestureFolders { get; set; } = new();
    public List<string> SelectedRestraintFolders { get; set; } = new();

    /// Empty means every saved design.
    public List<string> WardrobeFolderAllowlist { get; set; } = new();

    /// Required before the automation-heavy permissions can be enabled.
    public bool TosAcknowledged { get; set; }

    /// Off by default: Penumbra can redraw on its own, and every extra redraw makes sync plugins re-send the character.
    public bool RedrawAfterModChange { get; set; }

    /// Separate from TosAcknowledged: arbitrary chat on any channel is a broader automation surface.
    public bool CustomChatAcknowledged { get; set; }

    /// Separate again: this one lets an Owner actuate a physical device.
    public bool ToyControlAcknowledged { get; set; }

    /// Local only, never sent.
    public string IntifaceAddress { get; set; } = "ws://127.0.0.1:12345";

    /// Hard ceiling for an explicit permanent-mode command. 4 hours.
    public int PermanentBackstopSeconds { get; set; } = 14400;

    /// Ceiling for untimed vibrates and pattern runs, clamped to [1, ToyControlCommand.MaxDurationSeconds] when read.
    public int DefaultMaxDurationSeconds { get; set; } = 120;

    /// Never synced; only a pattern's name crosses chat.
    public List<ToyPattern> ToyPatterns { get; set; } = new();

    public List<ToyTriggerRule> ToyTriggerRules { get; set; } = new();

    public List<ReactionRule> Reactions { get; set; } = new();

    /// Cleared only by the user's Resume.
    public bool ReactionsSuspended { get; set; }

    /// Gates trigger configuration; a trigger's own Enabled flag plays the permission role.
    public bool ToyTriggersAcknowledged { get; set; }

    /// Not cleared by SubRuntimeState.Reset(), so a trigger can't re-fire right after panic.
    public bool ToyTriggersSuspended { get; set; }

    /// Separate from TosAcknowledged: rulebook consequences happen without a click from either person.
    public bool RulebookAcknowledged { get; set; }

    /// Set by panic, cleared only by the Sub's Resume.
    public bool RulebookSuspended { get; set; }

    /// Separate from TosAcknowledged: a cage moves the character on its own and closes the Sub's escapes.
    public bool CageAcknowledged { get; set; }

    /// Sub side: the one armed or closed cage.
    public SubCageState? ActiveCage { get; set; }

    /// Owner side: cages saved where the Owner stood. Never synced.
    public List<SavedCage> SavedCages { get; set; } = new();

    /// Strip order and the player's own game cards.
    public GamesConfig Games { get; set; } = new();

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public Action? SaveOverride { get; set; }

    /// Never returns a pairing that has since become unpaired. Unpairing leaves ActivePairingId on the dead pairing,
    /// so that falls back to a live one (the Role's direction first) instead of leaving no pairing active.
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public PairingState? ActivePairing =>
        ActivePairingId is { } id && FindPairingById(id) is { IsPaired: true } chosen
            ? chosen
            : Pairings.Where(p => p.IsPaired).OrderByDescending(p => p.Direction == RoleDirection).FirstOrDefault();

    private PairingDirection RoleDirection => Role switch
    {
        PluginRole.Owner => PairingDirection.OwnerSide,
        PluginRole.Sub => PairingDirection.SubSide,
        _ => SwitchLastUsedOwnerView ? PairingDirection.OwnerSide : PairingDirection.SubSide,
    };

    public PairingState? GetActivePairing() => ActivePairing;

    /// The Sub whose imports the Owner's lists show: the active pairing when it's an Owner-side one.
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public string? ActiveOwnerPairIdHash =>
        ActivePairing is { Direction: PairingDirection.OwnerSide, PairIdHash: { Length: > 0 } hash } ? hash : null;

    /// The shown Sub's imported catalogs (read-only views; imports write through the mappings' PeerCatalogs).
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public Dictionary<string, GestureExportEntry> PeerGestureCatalog => GestureMapping.PeerCatalogFor(QuickCommands.ShownPairIdHash);
    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public Dictionary<string, RestraintCatalogExportEntry> PeerRestraintCatalog => RestraintMapping.PeerCatalogFor(QuickCommands.ShownPairIdHash);

    public Dictionary<string, GestureExportEntry> PeerGestureCatalogFor(QuickCommand cmd) =>
        GestureMapping.PeerCatalogFor(cmd.SourcePairIdHash ?? QuickCommands.ShownPairIdHash);

    /// Keeps the Owner's lists on the active Sub's imports. True when rows moved.
    public bool SyncShownImports(bool recheck = false)
    {
        if (!QuickCommands.ShowPair(ActiveOwnerPairIdHash, recheck))
            return false;
        SaveDisplayState();
        return true;
    }

    /// Ambiguous for a mutual Owner/Sub pair - prefer the direction overload. Matches any confirmed character of the peer.
    public PairingState? FindPairing(string? name, string? world)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(world)) return null;
        return Pairings.FirstOrDefault(p => p.IsPaired && p.IsConfirmedCharacter(name, world));
    }

    /// Use this whenever the direction is known, or a mutual pair can resolve to the wrong pairing.
    public PairingState? FindPairing(string? name, string? world, PairingDirection direction)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(world)) return null;
        return Pairings.FirstOrDefault(p => p.IsPaired && p.Direction == direction && p.IsConfirmedCharacter(name, world));
    }

    public PairingState? FindPairingById(Guid id) => Pairings.FirstOrDefault(p => p.Id == id);

    /// An active pairing with that device in that direction; a second one would be the same two people again.
    public PairingState? FindActivePairingWithDevice(string? deviceKeyId, PairingDirection direction) =>
        deviceKeyId is null ? null : Pairings.FirstOrDefault(p => p.IsPaired && p.Direction == direction && p.PeerDeviceKeyId == deviceKeyId);

    public static string AlreadyPairedMessage(PairingState existing) =>
        $"You're already paired with {existing.ConfirmedCharacters.FirstOrDefault()?.ToString() ?? "this person"} this way. " +
        "To use this character with them, link it instead - from the prompt at the top of the Oathbound window, or in Settings > Characters.";

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public IEnumerable<PairingState> ActivePairings => Pairings.Where(p => p.IsPaired);

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool HasActiveSubSidePairing => Pairings.Any(p => p.IsPaired && p.Direction == PairingDirection.SubSide);

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool HasActiveOwnerSidePairing => Pairings.Any(p => p.IsPaired && p.Direction == PairingDirection.OwnerSide);

    /// Active pairing's direction, else Role, else (Switch) the last shown direction.
    public PairingDirection ResolveActiveDirection() => ActivePairing switch
    {
        { } active => active.Direction,
        null when Role == PluginRole.Owner => PairingDirection.OwnerSide,
        null when Role == PluginRole.Sub => PairingDirection.SubSide,
        _ => SwitchLastUsedOwnerView ? PairingDirection.OwnerSide : PairingDirection.SubSide,
    };

    private const long SaveQuietMs = 750;
    private const long SaveMaxDelayMs = 3000;

    // Set from any thread; the write itself only happens in SaveNow or FlushPendingSave. 0 means nothing pending.
    private long saveDirtySinceTicks;
    private long saveRequestedAtTicks;

    /// Coalesced: a full config write costs a visible frame hitch, so routine changes are written once they settle.
    /// Identity, pairing and relay state must use SaveNow so a crash can't lose it.
    public void Save()
    {
        var now = Environment.TickCount64;
        Interlocked.Exchange(ref saveRequestedAtTicks, now);
        Interlocked.CompareExchange(ref saveDirtySinceTicks, now, 0);
        NotifyChanged();
    }

    /// Like Save, for display-only state: not raised as Changed, so it never counts as a catalog change.
    public void SaveDisplayState()
    {
        var now = Environment.TickCount64;
        Interlocked.Exchange(ref saveRequestedAtTicks, now);
        Interlocked.CompareExchange(ref saveDirtySinceTicks, now, 0);
    }

    /// Writes immediately, taking any pending coalesced change with it.
    public void SaveNow()
    {
        Interlocked.Exchange(ref saveDirtySinceTicks, 0);
        Write();
        NotifyChanged();
    }

    /// Writes a pending change once it has been quiet for a moment, or has waited long enough during a continuous drag.
    public void FlushPendingSave(bool force = false)
    {
        var since = Interlocked.Read(ref saveDirtySinceTicks);
        if (since == 0) return;
        var now = Environment.TickCount64;
        if (!force && now - Interlocked.Read(ref saveRequestedAtTicks) < SaveQuietMs && now - since < SaveMaxDelayMs)
            return;
        // Cleared before writing, so a change made during the write is picked up by the next flush.
        Interlocked.Exchange(ref saveDirtySinceTicks, 0);
        Write();
    }

    private void Write()
    {
        if (SaveOverride is not null) SaveOverride();
        else Plugin.PluginInterface.SavePluginConfig(this);
    }

    /// Raised on every save, including CatalogStore's, so the Sub's change detector re-checks its export.
    public event Action? Changed;

    public void NotifyChanged() => Changed?.Invoke();

    public bool MigrateFolderScopes()
    {
        var beforeGesture = string.Join('\n', SelectedGestureFolders);
        var beforeRestraint = string.Join('\n', SelectedRestraintFolders);
        var legacy = GestureModFolderFilter.Trim().Replace('\\', '/').TrimEnd('/');
        if (legacy.Length > 0 && !SelectedGestureFolders.Contains(legacy, StringComparer.OrdinalIgnoreCase))
            SelectedGestureFolders.Add(legacy);
        SelectedGestureFolders = NormalizeFolders(SelectedGestureFolders);
        SelectedRestraintFolders = NormalizeFolders(SelectedRestraintFolders);
        return beforeGesture != string.Join('\n', SelectedGestureFolders) || beforeRestraint != string.Join('\n', SelectedRestraintFolders);
    }

    private static List<string> NormalizeFolders(IEnumerable<string> folders) => folders
        .Select(x => x.Trim().Replace('\\', '/').TrimEnd('/')).Where(x => x.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// GagChat and Gagged share ordinal 3, so only the legacy animation-only Gag(7) needs merging by raw ordinal.
    public void MigrateLegacyGagRules()
    {
        const int legacyGagOrdinal = 7;
        void MigrateRules(List<RestraintRuleAssignment> rules)
        {
            var legacyGag = rules.FirstOrDefault(r => (int)r.Kind == legacyGagOrdinal);
            if (legacyGag is null) return;
            var existingGagged = rules.FirstOrDefault(r => r.Kind == RestraintRuleKind.Gagged && r != legacyGag);
            if (existingGagged is not null)
            {
                existingGagged.AnimationId ??= legacyGag.AnimationId;
                existingGagged.AnimationLabel ??= legacyGag.AnimationLabel;
                rules.Remove(legacyGag);
            }
            else
            {
                legacyGag.Kind = RestraintRuleKind.Gagged;
            }
        }
        foreach (var device in RestraintMapping.Devices.Values)
            MigrateRules(device.Rules);
        foreach (var mod in RestraintMapping.ConfiguredMods)
            MigrateRules(mod.Rules);
        foreach (var cmd in QuickCommands.Restraints.Where(c => c.RestraintRules is { Count: > 0 }))
            MigrateRules(cmd.RestraintRules!);
    }

    /// A rules-only restraint's cuffs are always drawn; ones saved before that existed carry no Drawn flag.
    /// A leash still on the old crimson default, untouched, becomes the chain's dark iron; a chosen colour stays.
    public void MigrateLeashColorToChain()
    {
        if (LeashColor == DefaultLeashColor && LeashBrightness >= 1f && LeashOpacity >= 1f)
            LeashColor = DefaultChainColor;
    }

    /// A chosen leash colour becomes the Owner's default metal, the closest picker metal to it.
    public void MigrateLeashColorToPalette()
    {
        if (LeashColor != DefaultChainColor && LeashColor != DefaultLeashColor)
            DefaultLeashMetal = LeashPalette.NearestMetal(LeashColor);
    }

    /// The single collar becomes preset "Collar" for every Owner; a lock held on it carries over to that preset.
    public void MigrateLegacyCollar()
    {
        if (LegacyCollar is { IsConfigured: true } legacy && Collars.Presets.Count == 0)
        {
            var preset = new CollarPreset
            {
                Name = "Collar",
                ItemId = legacy.ItemId, Stain = legacy.Stain, Stain2 = legacy.Stain2,
                RingItemId = legacy.RingItemId, RingStain = legacy.RingStain, RingStain2 = legacy.RingStain2,
                MoodleStatusId = legacy.MoodleStatusId, MoodleStatusName = legacy.MoodleStatusName,
            };
            Collars.Presets.Add(preset);
            if (CollarForceLocked && CollarOwningPairingId is not null)
                CollarLockedPresetId = preset.Id;
        }
        LegacyCollar = null;
    }

    public void MigrateRulesOnlyCuffsToDrawn()
    {
        foreach (var rule in RestraintMapping.Devices.Values.SelectMany(d => d.Rules).Where(r => CuffSets.IsCuff(r.Kind)))
            rule.Drawn = true;
    }
}

public enum LeashHotkeyMode
{
    /// Each press toggles the leash.
    Press,
    /// Leashed only while the key is held.
    Hold,
}
