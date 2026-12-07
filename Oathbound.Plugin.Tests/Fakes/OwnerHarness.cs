using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.Tests.Fakes;

/// The Owner's client: the real status-estimate tracker fed command outcomes the way OwnerReceiptTracker raises them.
public sealed class OwnerHarness
{
    public PluginConfig Config { get; } = new();
    public PairingState SubPairing { get; }
    public OwnerStatusEstimateTracker Estimates { get; }

    private readonly OwnerReceiptTracker receipts;
    private long nextSeq = 1;

    public OwnerHarness()
    {
        FakeDalamud.Reset();
        Config.Role = PluginRole.Owner;
        SubPairing = new PairingState
        {
            Direction = PairingDirection.OwnerSide,
            Paired = true,
            PeerName = "Sub Person",
            PeerWorld = "Ultros",
            PeerSendsReceipts = true,
        };
        Config.Pairings.Add(SubPairing);
        // Only its CommandOutcome event is used, so no relay connection is needed.
        receipts = (OwnerReceiptTracker)RuntimeHelpers.GetUninitializedObject(typeof(OwnerReceiptTracker));
        Estimates = new OwnerStatusEstimateTracker(Config, receipts);
    }

    private void Raise(CommandOutcome outcome)
    {
        var field = typeof(OwnerReceiptTracker).GetField(nameof(OwnerReceiptTracker.CommandOutcome), BindingFlags.Instance | BindingFlags.NonPublic)!;
        (field.GetValue(receipts) as Action<CommandOutcome>)?.Invoke(outcome);
    }

    /// Delivered, then the Sub's receipt says applied.
    public long Applied(string command)
    {
        var seq = nextSeq++;
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Waiting, CommandOutcomeKind.Waiting));
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Applied, CommandOutcomeKind.Waiting));
        return seq;
    }

    /// Delivered, then the Sub's receipt says refused.
    public long Refused(string command, RefusalCode code = RefusalCode.Other)
    {
        var seq = nextSeq++;
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Waiting, CommandOutcomeKind.Waiting));
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Refused, CommandOutcomeKind.Waiting, code));
        return seq;
    }

    /// Delivered, and no receipt yet.
    public long Waiting(string command)
    {
        var seq = nextSeq++;
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Waiting, CommandOutcomeKind.Waiting));
        return seq;
    }

    /// No receipt in time (treated as applied), then a late receipt says refused.
    public long NotConfirmedThenRefused(string command)
    {
        var seq = nextSeq++;
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Waiting, CommandOutcomeKind.Waiting));
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.NotConfirmed, CommandOutcomeKind.Waiting));
        Raise(new CommandOutcome(SubPairing.Id, seq, command, CommandOutcomeKind.Refused, CommandOutcomeKind.NotConfirmed));
        return seq;
    }

    public OwnerStatusEstimate? Estimate => Estimates.ForBanner(SubPairing);
}
