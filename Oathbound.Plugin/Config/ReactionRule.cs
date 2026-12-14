using System;
using System.Collections.Generic;
using Glamourer.Api.Enums;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.Config;

/// Only that kind's own fields are used.
public enum ReactionTriggerKind
{
    /// Another player uses `EmoteId` while targeting the local player.
    Emote,

    /// A message starts with the user's own trigger word followed by `ChatPhrase`.
    ChatPhrase,
}

/// Which list of the user's own restraints an id belongs to.
public enum OwnRestraintKind
{
    /// A captured device, by device id.
    Device,
    /// A configured mod restraint, by catalog id.
    ConfiguredMod,
}

public enum GestureFacing
{
    /// The player who set the reaction off, or no one when they aren't nearby.
    TriggerSource,
    CurrentTarget,
    /// Doesn't turn toward anyone.
    NoOne,
}

/// A trigger plus fire-and-forget actions, run only on this client. `HasAnyAction` must be true to save or fire.
[Serializable]
public class ReactionRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;

    /// The list falls back to a summary of the trigger when empty.
    public string Name { get; set; } = "";

    public ReactionTriggerKind TriggerKind { get; set; } = ReactionTriggerKind.Emote;

    /// Lumina Emote RowId. 0 = unset.
    public uint EmoteId { get; set; }

    /// Which side of the local player the emoting character must be on.
    public ReactionDirection Direction { get; set; } = ReactionDirection.Any;

    /// Matched case-insensitively and exactly.
    public string ChatPhrase { get; set; } = "";

    /// False: only currently paired characters (either direction) can fire it.
    public bool AllowAnyone { get; set; }

    /// Null = none.
    public GestureTrigger? Gesture { get; set; }

    /// Who the gesture is aimed at.
    public GestureFacing Facing { get; set; } = GestureFacing.TriggerSource;

    // Set-only: an older config's "keep my current facing" is read once, never written back.
    [Newtonsoft.Json.JsonProperty("KeepFacing")]
    private bool LegacyKeepFacing { set { if (value) Facing = GestureFacing.NoOne; } }

    /// Null ItemId = none. Never locked, never reverted.
    public ApiEquipSlot? ItemSlot { get; set; }
    public ulong? ItemId { get; set; }
    public string ItemLabel { get; set; } = "";

    /// On until turned off again. Null directory = none.
    public string? ModDirectory { get; set; }
    public string ModName { get; set; } = "";
    public Dictionary<string, List<string>> ModSelections { get; set; } = new();

    /// Null = none. Its own Moodles duration applies.
    public Guid? MoodleId { get; set; }
    public string MoodleLabel { get; set; } = "";

    /// Null = none. Put on unlocked and never taken off by the reaction.
    public OwnRestraintKind? RestraintKind { get; set; }
    public string RestraintId { get; set; } = "";
    /// Shown when the restraint no longer exists.
    public string RestraintLabel { get; set; } = "";

    public bool HasRestraint => RestraintKind is not null && !string.IsNullOrWhiteSpace(RestraintId);

    /// Sent as typed. Empty = none.
    public string ChatMessage { get; set; } = "";

    public int CooldownSeconds { get; set; } = 10;

    public const int MinimumCooldownSeconds = 2;
    public const int MinimumChatCooldownSeconds = 10;

    public bool HasAnyAction =>
        Gesture is not null || ItemId is > 0 || !string.IsNullOrWhiteSpace(ModDirectory) || MoodleId is not null || HasRestraint ||
        !string.IsNullOrWhiteSpace(ChatMessage);

    /// Never below 2 s, and never below 10 s when a chat message is sent.
    public int EffectiveCooldownSeconds =>
        Math.Max(CooldownSeconds, string.IsNullOrWhiteSpace(ChatMessage) ? MinimumCooldownSeconds : MinimumChatCooldownSeconds);
}
