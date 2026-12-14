using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Glamourer.Api.Enums;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.Tests.Fakes;

/// The Sub's client with the real Outfit, slot-lock and owner-lock code wired to a fake Glamourer.
public sealed class SubHarness : IDisposable
{
    public const string RestraintsOwner = "Restraints";

    public static readonly Guid MaidId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public const string Maid = "Maid";
    public static readonly Guid EarlessId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public const string Earless = "Earless";

    // The Sub's own clothes before anything happens.
    public const ulong OwnHead = 1001, OwnBody = 1002, OwnGloves = 1003, OwnLegs = 1004, OwnFeet = 1005,
        OwnEars = 1006, OwnNeck = 1007, OwnWrists = 1008, OwnRingL = 1009, OwnRingR = 1010;

    // "Maid" sets Body and Hands; "Earless" sets Body only and leaves Ears alone.
    public const ulong MaidBody = 2002, MaidGloves = 2003, EarlessBody = 3002;

    public const ulong RestraintMittens = 9003, CollarPiece = 9007, OtherGloves = 7003;

    public FakeIpcHub Hub { get; }
    public FakeGlamourer Game { get; }
    public PluginConfig Config { get; }
    public GlamourerIpc Glamourer { get; private set; }
    public SlotLockManager SlotLocks { get; private set; }
    public SubRuntimeState RuntimeState { get; private set; }
    public MoodlesCommand Moodles { get; private set; }
    public OutfitCommand Outfit { get; private set; }
    public PairingState OwnerPairing { get; }

    public SubHarness(PluginConfig? config = null)
    {
        Hub = FakeDalamud.Reset();
        Game = new FakeGlamourer(Hub);
        Game.Equipment[ApiEquipSlot.Head] = new(OwnHead);
        Game.Equipment[ApiEquipSlot.Body] = new(OwnBody);
        Game.Equipment[ApiEquipSlot.Hands] = new(OwnGloves);
        Game.Equipment[ApiEquipSlot.Legs] = new(OwnLegs);
        Game.Equipment[ApiEquipSlot.Feet] = new(OwnFeet);
        Game.Equipment[ApiEquipSlot.Ears] = new(OwnEars);
        Game.Equipment[ApiEquipSlot.Neck] = new(OwnNeck);
        Game.Equipment[ApiEquipSlot.Wrists] = new(OwnWrists);
        Game.Equipment[ApiEquipSlot.LFinger] = new(OwnRingL);
        Game.Equipment[ApiEquipSlot.RFinger] = new(OwnRingR);
        Game.Designs[MaidId] = new() { [ApiEquipSlot.Body] = new(MaidBody), [ApiEquipSlot.Hands] = new(MaidGloves) };
        Game.Designs[EarlessId] = new() { [ApiEquipSlot.Body] = new(EarlessBody) };

        Config = config ?? new PluginConfig();
        Config.WardrobeMapping.LocalDesigns[MaidId] = new WardrobeDesignEntry { DesignId = MaidId, Name = Maid };
        Config.WardrobeMapping.LocalDesigns[EarlessId] = new WardrobeDesignEntry { DesignId = EarlessId, Name = Earless };
        Config.Permissions.Outfit = true;
        // Oathbound's own moodles go on through the game's player object, which doesn't exist outside the game.
        Config.UseBuiltinMoodles = false;

        OwnerPairing = new PairingState
        {
            Direction = PairingDirection.SubSide,
            Paired = true,
            PeerName = "Owner Person",
            PeerWorld = "Ultros",
        };
        Config.Pairings.Add(OwnerPairing);

        Build();
    }

    private void Build()
    {
        Glamourer = new GlamourerIpc();
        SlotLocks = new SlotLockManager(Config, Glamourer);
        RuntimeState = new SubRuntimeState(Config);
        var moodlesIpc = new MoodlesIpc();
        Moodles = new MoodlesCommand(Config, moodlesIpc, null!, new AttachedMoodleLedger(Config, moodlesIpc));
        Outfit = new OutfitCommand(Config, Glamourer, SlotLocks, RuntimeState, Moodles) { CommandSourcePairingId = OwnerPairing.Id };
    }

    /// A plugin reload: everything in memory is rebuilt from the saved config.
    public void Reload()
    {
        SlotLocks.Dispose();
        Build();
    }

    /// Glamourer reports the local player's look changed (the Sub re-equipped, a gearset, automation).
    public void RaiseLookChanged()
    {
        var field = typeof(GlamourerIpc).GetField(nameof(GlamourerIpc.LocalPlayerStateChanged), BindingFlags.Instance | BindingFlags.NonPublic)!;
        (field.GetValue(Glamourer) as Action)?.Invoke();
    }

    /// The Sub changes a slot by hand; the plugin hears about it like it would from Glamourer.
    public void SubEquips(ApiEquipSlot slot, ulong itemId)
    {
        Game.SubEquips(slot, itemId);
        RaiseLookChanged();
    }

    /// The restraint takeover list exactly as RestraintCommand uses it.
    public static IReadOnlyCollection<string> RestraintTakesOverFrom =>
        (string[])typeof(RestraintCommand).GetField("TakesOverFrom", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    /// A worn restraint locking one slot, taken the way RestraintCommand takes it.
    public bool PutOnRestraint(ApiEquipSlot slot, ulong itemId, string runtimeId = "r1") =>
        SlotLocks.TryLock(RestraintsOwner, new Dictionary<ApiEquipSlot, SlotLockValue> { [slot] = new(itemId, 0, 0) },
            RestraintTakesOverFrom, $"{RestraintsOwner}:{runtimeId}");

    public bool TakeOffRestraint(ApiEquipSlot slot) => SlotLocks.ReleaseSlots(RestraintsOwner, [slot]);

    public OwnerLockService OwnerLockService()
    {
        var title = new TitleCommand(Config, new HonorificIpc(), RuntimeState);
        return new OwnerLockService(Config, title, Outfit, Moodles);
    }

    /// The Sub's collar command with one configured preset that puts CollarPiece on the Neck slot.
    public (CollarCommand Collar, string PresetId) Collar()
    {
        var preset = new CollarPreset { Name = "Leather", ItemId = CollarPiece };
        Config.Collars.Presets.Add(preset);
        Config.Permissions.Collar = true;
        return (new CollarCommand(Config, SlotLocks, RuntimeState, Moodles), preset.Id);
    }

    /// The Sub's real restraint command over this harness's slot locks. Its gag service hooks game chat when built, so
    /// it's built without its constructor, with only the fields taking a restraint off reads.
    public RestraintCommand Restraints()
    {
        var penumbra = new PenumbraIpc(Config);
        var gag = (ChatGagService)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ChatGagService));
        const BindingFlags field = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ChatGagService).GetField("activeCustomizePresets", field)!.SetValue(gag, new Dictionary<string, Guid>());
        typeof(ChatGagService).GetField("customizePlusIpc", field)!.SetValue(gag, new CustomizePlusIpc());
        return new RestraintCommand(Config, Glamourer, penumbra, SlotLocks, new RestrictionRuleManager(), RuntimeState,
            new TemporaryModSettingsCoordinator(penumbra), gag, new CatalogStore(), Moodles);
    }

    public ulong On(ApiEquipSlot slot) => Game.ItemOn(slot);

    public void Dispose() => SlotLocks.Dispose();
}
