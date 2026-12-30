using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Relay;
using Oathbound.Plugin.Safety;
using Oathbound.Plugin.UI;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.IoC;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Oathbound.Plugin;

public sealed class Plugin : IDalamudPlugin
{
    private int pendingRestraintCleanup;
    private readonly OwnerLockService ownerLocks;
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;

    private const string CommandName = "/ob";
    private const string PanicCommandName = "/obpanic";
    private const string SettingsCommandName = "/obsettings";

    private const string LongCommandName = "/oathbound";
    private const string LongPanicCommandName = "/oathboundpanic";
    private const string LongSettingsCommandName = "/oathboundsettings";

    public PluginConfig Configuration { get; }
    public CatalogStore CatalogStore { get; } = new();

    public readonly WindowSystem WindowSystem = new("Oathbound");

    /// Shared by Settings (export) and CollarWindow (import).
    public readonly FileDialogManager FileDialogManager = new();
    internal CollarWindow CollarWindow { get; }
    public ModuleWindow ModuleWindow { get; }
    /// Must be registered right after CollarWindow: windows draw in registration order, and it docks to CollarWindow's current-frame position.
    public SubControlWindow SubControlWindow { get; }
    internal SettingsWindow SettingsWindow { get; }
    private WelcomeWindow WelcomeWindow { get; }
    public ChangelogWindow ChangelogWindow { get; }
    public AnimationPickerWindow AnimationPickerWindow { get; }
    public CustomizePresetPickerWindow CustomizePresetPickerWindow { get; }
    public CommandPickerWindow CommandPickerWindow { get; }
    public ItemPickerWindow ItemPickerWindow { get; }
    public LeashPickerWindow LeashPickerWindow { get; }
    public FavoritesWindow FavoritesWindow { get; }
    public SnapshotOverlay Snapshot { get; }
    private QuickAccessMenuHost QuickAccessMenuHost { get; }
    private RecoveryCodeWindow RecoveryCodeWindow { get; }
    public ChatWindow ChatWindow { get; }

    /// The only access point for QuickAccessMenu.
    private readonly IDtrBarEntry favoritesDtrEntry;

    /// Shown only while a toy is running.
    private readonly IDtrBarEntry toyStatusDtrEntry;
    private long nextToyStatusDtrUpdateTicks;

    public TutorialService Tutorial { get; }

    public SubRuntimeState RuntimeState { get; }

    public GlamourerIpc GlamourerIpc { get; }
    public SlotLockManager SlotLockManager { get; }
    public HonorificIpc HonorificIpc { get; }
    public PenumbraIpc PenumbraIpc { get; }
    private readonly TemporaryModSettingsCoordinator temporaryModSettings;
    public MoodlesIpc MoodlesIpc { get; }
    public CustomizePlusIpc CustomizePlusIpc { get; }
    public IntifaceIpc IntifaceIpc { get; }
    public LifestreamIpc LifestreamIpc { get; }
    public VnavmeshIpc VnavmeshIpc { get; }
    public DependencyStatusService DependencyStatus { get; }
    public MovementLockService MovementLockService { get; }
    public WalkOnlyService WalkOnlyService { get; }
    public ActionBlockService ActionBlockService { get; }
    public ChatGagService ChatGagService { get; }
    public RestrictionRuleManager RestrictionRuleManager { get; }
    public ToyTriggerEvaluator ToyTriggerEvaluator { get; }
    public EmoteWatcher EmoteWatcher { get; }
    public ReactionService ReactionService { get; }

    public DeviceIdentityService DeviceIdentityService { get; }
    public RelayClient RelayClient { get; }
    public RelaySocket RelaySocket { get; }
    public PeerMessenger PeerMessenger { get; }
    public ChatService Chat { get; }
    public LookingForPairService LookingForPair { get; }
    public PairingService PairingService { get; }
    public CodePairingService CodePairingService { get; }
    public BackupService BackupService { get; }
    public RevocationService RevocationService { get; }
    public TitleCommand TitleCommand { get; }
    public OutfitCommand OutfitCommand { get; }
    public GestureCommand GestureCommand { get; }
    public FollowCommand FollowCommand { get; }
    public CollarCommand CollarCommand { get; }
    public MoodlesCommand MoodlesCommand { get; }
    public RestraintCommand RestraintCommand { get; }
    public ToyControlCommand ToyControlCommand { get; }
    public CustomTriggerCommand CustomTriggerCommand { get; }
    public TeleportCommand TeleportCommand { get; }
    public CageService CageService { get; }
    public Games.GamesService Games { get; }
    public CatalogSyncService CatalogSyncService { get; }
    public MailboxStatusService MailboxStatusService { get; }
    public CatalogMailboxService CatalogMailboxService { get; }
    public CatalogAutoSync CatalogAutoSync { get; }
    public UI.RestraintThumbnailWorker RestraintThumbnailWorker { get; }
    public RulebookMailboxService RulebookMailboxService { get; }
    public Rulebook.RulebookService RulebookService { get; }
    public Achievements.AchievementService Achievements { get; }
    public SimpleHeelsIpc SimpleHeelsIpc { get; }
    public AchievementToastWindow AchievementToastWindow { get; }
    public CommandComposer CommandComposer { get; }
    public ChatSender ChatSender { get; }
    public OwnerReceiptTracker OwnerReceipts { get; }
    public OwnerToyStatusTracker OwnerToyStatus { get; }
    public OwnerStatusEstimateTracker OwnerStatusEstimates { get; }
    public OwnerCollarStatusStore OwnerCollarStatus { get; }
    public OwnerCageStatusStore OwnerCageStatus { get; }
    public OwnerSafewordAlerts OwnerSafewordAlerts { get; }
    public BlindfoldService BlindfoldService { get; }
    public RelayActivity RelayActivity { get; }
    private readonly CollarStatusReporter collarStatusReporter;
    public CharacterRecordService CharacterRecords { get; }
    public StatusIndicatorState StatusIndicators { get; }
    private readonly WorldStrokeRenderer worldStrokes;
    private readonly LeashRenderer leashRenderer;
    private readonly RenderPoseHook renderPoseHook = new();
    private readonly LeashModel leashModel;
    internal LeashModel LeashModel => leashModel;
    private readonly LeashPoser leashHands;
    internal LeashPoser LeashPoser => leashHands;
#if DEBUG
    internal LeashRenderer DebugLeashRenderer => leashRenderer;
    internal WorldStrokeRenderer DebugWorldStrokes => worldStrokes;
#endif
    private readonly RestraintRenderer restraintRenderer;
    private readonly CageRenderer cageRenderer;
    private readonly LeashTravelWatcher leashTravelWatcher;
    private readonly LeashOffNotifier leashOffNotifier;
    private readonly CageExitGuard cageExitGuard;
    private readonly CageStatusReporter cageStatusReporter;
    private readonly SafewordNotifier safewordNotifier;
    private readonly OwnerSendFeedback ownerSendFeedback;
    private readonly CommandReceiptSender commandReceiptSender;
    private readonly LegacyTellDetector legacyTellDetector;
    /// Pairings the relay hinted about, and when to check them; a burst of hints becomes one check.
    private readonly Dictionary<Guid, DateTime> hintedPairings = new();
    private readonly SharedStatusPublisher sharedStatusPublisher;
    private readonly SharedStatusReader sharedStatusReader;
    private readonly StatusIconRenderer statusIconRenderer;
    public ChatCommandListener ChatCommandListener { get; }

    public PanicHandler PanicHandler { get; }

    private bool panicHotkeyWasPressed;
    public LeashHotkeyService LeashHotkey { get; }
    private DateTime nextRevocationOutboxRetryUtc = DateTime.MinValue;
    private DateTime nextRevocationCheckUtc = DateTime.MinValue;
    private DateTime nextPairStatusCheckUtc = DateTime.MinValue;

    /// Recurring relay work is cancelled on logout and disposal. One-shot user actions aren't tied to it; RelayClient's timeout bounds them.
    private CancellationTokenSource relayBackgroundWorkCts = new();

    public Plugin()
    {
        // First, so the Diagnostics tab sees everything from startup on.
        Log = new Diagnostics.RecordingPluginLog(Log);
        ECommons.ECommonsMain.Init(PluginInterface, this);

        Configuration = PluginInterface.GetPluginConfig() as PluginConfig ?? new PluginConfig();
        CatalogStore.LoadOrMigrate(Configuration);
        Configuration.CatalogScans.AdoptStoredCatalogs(Configuration);
        MigrateConfiguration();
        Configuration.SyncShownImports(recheck: true);

        RuntimeState = new SubRuntimeState(Configuration);
        EmoteWatcher = new EmoteWatcher();

        GlamourerIpc = new GlamourerIpc();
        SlotLockManager = new SlotLockManager(Configuration, GlamourerIpc);
        HonorificIpc = new HonorificIpc();
        PenumbraIpc = new PenumbraIpc(Configuration);
        MoodlesIpc = new MoodlesIpc();
        CustomizePlusIpc = new CustomizePlusIpc();
        IntifaceIpc = new IntifaceIpc();
        LifestreamIpc = new LifestreamIpc();
        VnavmeshIpc = new VnavmeshIpc();
        SimpleHeelsIpc = new SimpleHeelsIpc();
        DependencyStatus = new DependencyStatusService(GlamourerIpc, PenumbraIpc, HonorificIpc, MoodlesIpc, CustomizePlusIpc, LifestreamIpc, VnavmeshIpc, IntifaceIpc, SimpleHeelsIpc);
        MovementLockService = new MovementLockService();
        WalkOnlyService = new WalkOnlyService();
        ActionBlockService = new ActionBlockService(WalkOnlyService);
        WalkOnlyService.SprintInterceptorAvailable = ActionBlockService.IsAvailable;
        ChatGagService = new ChatGagService(CustomizePlusIpc);
        RestrictionRuleManager = new RestrictionRuleManager();
        RestrictionRuleManager.RegisterEnforcer(RestraintRuleKind.ForcedPose, new MovementLockEnforcer(MovementLockService, "Restraints"));
        RestrictionRuleManager.RegisterEnforcer(RestraintRuleKind.WalkOnly, WalkOnlyService);
        RestrictionRuleManager.RegisterEnforcer(RestraintRuleKind.ActionBlock, ActionBlockService);
        RestrictionRuleManager.RegisterEnforcer(RestraintRuleKind.Gagged, ChatGagService);
        BlindfoldService = new BlindfoldService();
        RestrictionRuleManager.RegisterEnforcer(RestraintRuleKind.Blindfolded, BlindfoldService);
        RestrictionRuleManager.RegisterEnforcer(RestraintRuleKind.FullBodyCuffed, new MovementLockEnforcer(MovementLockService, "RestraintsFullBody"));

        Configuration.DeviceIdentity ??= new(); // A hand-edited config can null it out.
        DeviceIdentityService = new DeviceIdentityService(Configuration);
        DeviceIdentityService.EnsureIdentity();
        RelayClient = new RelayClient(Configuration, DeviceIdentityService);
        RevocationService = new RevocationService(Configuration, RelayClient, DeviceIdentityService);
        RelaySocket = new RelaySocket(RelayClient.RelayOrigin, () => DeviceIdentityService.DeviceKeyId, DeviceIdentityService.GetSigningKey,
            action => Framework.RunOnFrameworkThread(action), message => Log.Information(message));
        Configuration.LookingForPair ??= new();
        var matchKeys = new MatchKeyService(Configuration);
        PeerMessenger = new PeerMessenger(Configuration, DeviceIdentityService, RelaySocket, matchKeys);
        RelayActivity = new RelayActivity(Configuration, RelayClient, RelaySocket);
        Chat = new ChatService(Configuration, PeerMessenger, ChatGagService, RelayClient);
        LookingForPair = new LookingForPairService(Configuration, RelayClient, matchKeys, PeerMessenger);
        LookingForPair.OpenChatRequested += Chat.RequestOpen;

        TitleCommand = new TitleCommand(Configuration, HonorificIpc, RuntimeState);
        // Built before Outfit/Follow/Restraint/Collar, which hold their attached moodles through it.
        MoodlesCommand = new MoodlesCommand(Configuration, MoodlesIpc, CatalogStore, new AttachedMoodleLedger(Configuration, MoodlesIpc));
        OutfitCommand = new OutfitCommand(Configuration, GlamourerIpc, SlotLockManager, RuntimeState, MoodlesCommand);
        ownerLocks = new OwnerLockService(Configuration, TitleCommand, OutfitCommand, MoodlesCommand);
        temporaryModSettings = new TemporaryModSettingsCoordinator(PenumbraIpc);
        GestureCommand = new GestureCommand(Configuration, PenumbraIpc, temporaryModSettings, CatalogStore, MovementLockService);
        // Before Follow: the leash rides Teleport's journey across areas.
        TeleportCommand = new TeleportCommand(Configuration, LifestreamIpc, VnavmeshIpc, MovementLockService);
        FollowCommand = new FollowCommand(Configuration, MovementLockService, RuntimeState, MoodlesCommand, TeleportCommand);
        CageService = new CageService(Configuration, MovementLockService, VnavmeshIpc, TeleportCommand, LifestreamIpc, MoodlesCommand);
        CollarCommand = new CollarCommand(Configuration, SlotLockManager, RuntimeState, MoodlesCommand);
        RestraintCommand = new RestraintCommand(Configuration, GlamourerIpc, PenumbraIpc, SlotLockManager, RestrictionRuleManager, RuntimeState, temporaryModSettings, ChatGagService, CatalogStore, MoodlesCommand);
        ReactionService = new ReactionService(Configuration, RuntimeState, EmoteWatcher, GlamourerIpc, SlotLockManager, PenumbraIpc, temporaryModSettings, MoodlesIpc, RestrictionRuleManager, RestraintCommand);
        BlindfoldService.ActiveRules = () => RestraintCommand.Engaged.SelectMany(e => e.Rules);
        ChatGagService.LevelSource = () => RestraintCommand.ActiveGagLevel;
        ChatGagService.SoundsSource = () => Configuration.GagSounds;
        ToyControlCommand = new ToyControlCommand(IntifaceIpc, RuntimeState, Configuration);
        ToyTriggerEvaluator = new ToyTriggerEvaluator(Configuration, ToyControlCommand, RuntimeState, RestrictionRuleManager, EmoteWatcher);
        CustomTriggerCommand = new CustomTriggerCommand(Configuration, TitleCommand, OutfitCommand, GestureCommand, MoodlesCommand, RestraintCommand);
        RestraintThumbnailWorker = new UI.RestraintThumbnailWorker(Configuration, RestraintCommand);
        CatalogSyncService = new CatalogSyncService(Configuration, OutfitCommand, GestureCommand, MoodlesCommand, RestraintCommand, CatalogStore);
        CommandComposer = new CommandComposer();
        ChatSender = new ChatSender();
        OwnerReceipts = new OwnerReceiptTracker(Configuration, PeerMessenger);
        commandReceiptSender = new CommandReceiptSender(Configuration, PeerMessenger, CommandComposer);
        OwnerToyStatus = new OwnerToyStatusTracker(Configuration, OwnerReceipts);
        OwnerStatusEstimates = new OwnerStatusEstimateTracker(Configuration, OwnerReceipts);
        ownerSendFeedback = new OwnerSendFeedback(Configuration, PeerMessenger, OwnerReceipts);
        OwnerCollarStatus = new OwnerCollarStatusStore(Configuration);
        RevocationService.PairStatusFetched += OwnerCollarStatus.Update;
        OwnerCageStatus = new OwnerCageStatusStore(Configuration);
        RevocationService.PairStatusFetched += OwnerCageStatus.Update;
        OwnerReceipts.CommandOutcome += OwnerCageStatus.OnCommandOutcome;
        OwnerSafewordAlerts = new OwnerSafewordAlerts(Configuration, OwnerStatusEstimates);
        RevocationService.PairStatusFetched += OwnerSafewordAlerts.OnPairStatus;
        RevocationService.PairStatusFetched += RelayActivity.Update;
        CharacterRecords = new CharacterRecordService(Configuration, RelayClient, DeviceIdentityService);
        RevocationService.PairStatusFetched += CharacterRecords.OnPairStatus;
        collarStatusReporter = new CollarStatusReporter(Configuration, RelayClient, SlotLockManager, GlamourerIpc, RuntimeState);
        cageStatusReporter = new CageStatusReporter(Configuration, RelayClient, CageService);
        leashTravelWatcher = new LeashTravelWatcher(Configuration, OwnerStatusEstimates, CommandComposer, PeerMessenger);
        leashOffNotifier = new LeashOffNotifier(Configuration, FollowCommand, TeleportCommand, CommandComposer, PeerMessenger);
        // One notice to the Owner who set the lock; failed tries and wrong keys send nothing.
        RestraintCommand.StruggledFree += (pairingId, restraint) => SendRestraintNotice(pairingId, CommandComposer.StruggleFreeWord, restraint);
        RestraintCommand.KeyUnlocked += (pairingId, restraint) => SendRestraintNotice(pairingId, CommandComposer.StruggleKeyWord, restraint);
        StatusIndicators = new StatusIndicatorState(Configuration, RuntimeState, RestraintCommand, RestrictionRuleManager, FollowCommand, OwnerStatusEstimates);
        sharedStatusPublisher = new SharedStatusPublisher(Configuration, SimpleHeelsIpc, StatusIndicators, FollowCommand);
        sharedStatusReader = new SharedStatusReader(SimpleHeelsIpc);
        StatusIndicators.Shared = sharedStatusReader;
        worldStrokes = new WorldStrokeRenderer(Configuration);
        leashModel = new LeashModel(Configuration, PenumbraIpc, FollowCommand, renderPoseHook);
        leashHands = new LeashPoser(Configuration, renderPoseHook);
        leashRenderer = new LeashRenderer(Configuration, StatusIndicators, FollowCommand, worldStrokes) { Posts = TiedPosts, Model = leashModel, Hands = leashHands };
        restraintRenderer = new RestraintRenderer(Configuration, StatusIndicators, worldStrokes);
        cageRenderer = new CageRenderer(this, worldStrokes);
        statusIconRenderer = new StatusIconRenderer(StatusIndicators, BlindfoldService);
        BlindfoldService.OverlayAvailable = () => statusIconRenderer.IsAvailable;
        PairingService = new PairingService(Configuration, DeviceIdentityService, CollarCommand, RevocationService);
        PairingService.PairingEnded += QueueRestraintCleanup;
        PairingService.PairingEnded += TeleportCommand.StopIfSourcePairingEnded;
        PairingService.PairingEnded += GestureCommand.StopIfSourcePairingEnded;
        // A pairing the relay reports as unpaired gets the same teardown as a verified unpair notice.
        RevocationService.EndPairingLocally = PairingService.EndFromVerifiedPeerNotice;
        CodePairingService = new CodePairingService(Configuration, RelayClient, DeviceIdentityService, PairingService, CollarCommand);
        BackupService = new BackupService(Configuration, RelayClient, DeviceIdentityService, RevocationService);
        PairingService.BeforeIdentityReset = BackupService.DeleteForIdentityResetAsync;
        RevocationService.PairingRevoked += QueueRestraintCleanup;
        RevocationService.PairingRevoked += TeleportCommand.StopIfSourcePairingEnded;
        RevocationService.PairingRevoked += GestureCommand.StopIfSourcePairingEnded;
        var catalogPictures = new CatalogPictureService(Configuration, RelayClient, RestraintCommand);
        MailboxStatusService = new MailboxStatusService(Configuration, RelayClient, DeviceIdentityService);
        CatalogMailboxService = new CatalogMailboxService(Configuration, RelayClient, DeviceIdentityService, CatalogSyncService, catalogPictures, MailboxStatusService);
        CatalogAutoSync = new CatalogAutoSync(Configuration, CatalogMailboxService, CatalogSyncService, MailboxStatusService, OutfitCommand, GestureCommand, RestraintCommand, MoodlesCommand,
            () => relayBackgroundWorkCts.Token);
        RevocationService.PairStatusFetched += CatalogAutoSync.OnPairStatus;
        PairingService.PairingCompleted += CatalogAutoSync.OnPairingCompleted;
        ChatCommandListener = new ChatCommandListener(Configuration, PeerMessenger, TitleCommand, OutfitCommand, GestureCommand, FollowCommand, CollarCommand, MoodlesCommand, RestraintCommand, ToyControlCommand, CustomTriggerCommand, TeleportCommand, leashOffNotifier, OwnerStatusEstimates);
        ChatCommandListener.Cage = CageService;
        ChatCommandListener.Receipts = commandReceiptSender;
        ChatCommandListener.OwnerReceipts = OwnerReceipts;
        ChatCommandListener.DependencyReady = id => id switch
        {
            DependencyId.Glamourer => GlamourerIpc.IsAvailable,
            DependencyId.Penumbra => PenumbraIpc.IsAvailable,
            DependencyId.Honorific => HonorificIpc.IsAvailable,
            DependencyId.Moodles => MoodlesIpc.IsAvailable,
            DependencyId.Lifestream => LifestreamIpc.IsAvailable,
            DependencyId.Vnavmesh => VnavmeshIpc.IsAvailable,
            DependencyId.Intiface => IntifaceIpc.IsConnected,
            _ => true,
        };
        ChatCommandListener.CatalogRequestReceived += CatalogAutoSync.RequestRedelivery;
        legacyTellDetector = new LegacyTellDetector(Configuration, PeerMessenger);
        PeerMessenger.HintReceived += pairing => hintedPairings.TryAdd(pairing.Id, DateTime.UtcNow.AddSeconds(2));
        RevocationService.PairingEndedByPeer += ChatCommandListener.NotePeerUnpaired;
        ChatCommandListener.SafewordAlerts = OwnerSafewordAlerts;
        Games = new Games.GamesService(Configuration, CommandComposer, ChatSender, PeerMessenger, new Games.StripService(Configuration, GlamourerIpc, SlotLockManager));
        ChatCommandListener.Games = Games;
        RestraintCommand.IsCaged = () => CageService.IsCaged;
        TeleportCommand.IsCaged = () => CageService.IsCaged;
        FollowCommand.HeldByCage = () => CageService.IsCaged;
        ActionBlockService.IsCaged = () => CageService.IsCaged;
        ActionBlockService.CageMountAllowed = () => CageService.IsMountingIn;
        cageExitGuard = new CageExitGuard(() => CageService.IsCaged);

        PanicHandler = new PanicHandler(PairingService, GlamourerIpc, SlotLockManager, HonorificIpc, MovementLockService, RestrictionRuleManager, RestraintCommand, ToyControlCommand, RuntimeState, FollowCommand, ActionBlockService.Visuals, MoodlesCommand.Ledger, GestureCommand, ReactionService, TeleportCommand, CageService);
        PanicHandler.AfterLocalRevert = CustomTriggerCommand.ForgetEffects;
        PanicHandler.Games = Games;

        RulebookMailboxService = new RulebookMailboxService(Configuration, RelayClient, DeviceIdentityService, MailboxStatusService);
        RulebookService = new Rulebook.RulebookService(Configuration, RulebookMailboxService, ChatCommandListener, CommandComposer, PeerMessenger, EmoteWatcher, GestureCommand, FollowCommand, OutfitCommand, GlamourerIpc, SlotLockManager, () => relayBackgroundWorkCts.Token);
        RulebookService.AttachRestraints(RestraintCommand);
        Achievements = new Achievements.AchievementService(Configuration, FollowCommand, CageService, RestraintCommand, RestrictionRuleManager,
            RuntimeState, OwnerStatusEstimates, ChatCommandListener, OutfitCommand, GestureCommand, TeleportCommand, ChatGagService,
            RulebookService, ReactionService, CustomTriggerCommand);
        RevocationService.PairStatusFetched += RulebookService.OnPairStatus;
        PanicHandler.OnPanic = RulebookService.OnPanic;
        safewordNotifier = new SafewordNotifier(Configuration, RelayClient, CommandComposer, PeerMessenger);
        PanicHandler.NotifyOwners = safewordNotifier.OnPanic;
        // Runs on panic and on unpairing alike.
        PanicHandler.AfterLocalRevert += sharedStatusPublisher.Clear;

        ModuleWindow = new ModuleWindow(this);
        CollarWindow = new CollarWindow(this, ModuleWindow);
        SubControlWindow = new SubControlWindow(this, CollarWindow);
        SettingsWindow = new SettingsWindow(this);
        WelcomeWindow = new WelcomeWindow(this);
        ChangelogWindow = new ChangelogWindow(this);
        AnimationPickerWindow = new AnimationPickerWindow(this);
        CustomizePresetPickerWindow = new CustomizePresetPickerWindow(this);
        CommandPickerWindow = new CommandPickerWindow(this);
        ItemPickerWindow = new ItemPickerWindow(this);
        LeashPickerWindow = new LeashPickerWindow(this);
        LeashHotkey = new LeashHotkeyService(this);
        FavoritesWindow = new FavoritesWindow(this);
        AchievementToastWindow = new AchievementToastWindow(this);
        QuickAccessMenuHost = new QuickAccessMenuHost(this);
        UI.QuickAccessMenu.ActiveOwnerPairing = () => Configuration.GetActivePairing() is { Direction: PairingDirection.OwnerSide } pairing ? pairing : null;
        RecoveryCodeWindow = new RecoveryCodeWindow(this);
        ChatWindow = new ChatWindow(this);
        Snapshot = new SnapshotOverlay(this);

        favoritesDtrEntry = DtrBar.Get("Oathbound Quick Access");
        favoritesDtrEntry.Text = ((char)SeIconChar.BoxedStar).ToString();
        favoritesDtrEntry.Tooltip = "Favorited Oathbound commands";
        favoritesDtrEntry.OnClick = _ => QuickAccessMenu.Toggle();
        favoritesDtrEntry.Shown = true;
        Tutorial = new TutorialService(this, on => quickAccessHighlight = on, () => favoritesDtrEntry.UserHidden);

        toyStatusDtrEntry = DtrBar.Get("Oathbound Toy Status");
        toyStatusDtrEntry.Shown = false;
        toyStatusDtrEntry.OnClick = _ => ModuleWindow.IsOpen = true;

        WindowSystem.AddWindow(CollarWindow);
        // Right after CollarWindow - see SubControlWindow.
        WindowSystem.AddWindow(SubControlWindow);
        WindowSystem.AddWindow(ModuleWindow);
        WindowSystem.AddWindow(SettingsWindow);
        WindowSystem.AddWindow(WelcomeWindow);
        WindowSystem.AddWindow(ChangelogWindow);
        WindowSystem.AddWindow(AnimationPickerWindow);
        WindowSystem.AddWindow(CustomizePresetPickerWindow);
        WindowSystem.AddWindow(CommandPickerWindow);
        WindowSystem.AddWindow(ItemPickerWindow);
        WindowSystem.AddWindow(LeashPickerWindow);
        WindowSystem.AddWindow(FavoritesWindow);
        WindowSystem.AddWindow(AchievementToastWindow);
        WindowSystem.AddWindow(QuickAccessMenuHost);
        WindowSystem.AddWindow(RecoveryCodeWindow);
        WindowSystem.AddWindow(ChatWindow);

        if (!Configuration.HasCompletedWelcome)
            WelcomeWindow.IsOpen = true;
        ChangelogWindow.ShowIfUpdated();

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the Oathbound window.",
        });
        CommandManager.AddHandler(PanicCommandName, new CommandInfo(OnPanicCommand)
        {
            HelpMessage = "Your safeword: immediately remove everything applied to you except a locked collar (your pairings stay). Append your safeword if one is configured in Settings, e.g. /obpanic red.",
        });
        CommandManager.AddHandler(SettingsCommandName, new CommandInfo(OnSettingsCommand)
        {
            HelpMessage = "Open Oathbound settings (role, pairing, safeword).",
        });
        // The long names stay working for existing macros and keybinds, but aren't advertised.
        CommandManager.AddHandler(LongCommandName, new CommandInfo(OnCommand) { ShowInHelp = false });
        CommandManager.AddHandler(LongPanicCommandName, new CommandInfo(OnPanicCommand) { ShowInHelp = false });
        CommandManager.AddHandler(LongSettingsCommandName, new CommandInfo(OnSettingsCommand) { ShowInHelp = false });

        PluginInterface.UiBuilder.Draw += DrawWindows;
        PluginInterface.UiBuilder.Draw += FileDialogManager.Draw;
        PluginInterface.UiBuilder.Draw += leashRenderer.Draw;
        PluginInterface.UiBuilder.Draw += restraintRenderer.Draw;
        PluginInterface.UiBuilder.Draw += cageRenderer.Draw;
        PluginInterface.UiBuilder.Draw += worldStrokes.EndFrame;
        // After every window, so anchors reported this frame are current.
        PluginInterface.UiBuilder.OpenConfigUi += SettingsWindow.Toggle;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        Framework.Update += OnFrameworkUpdate;
        Framework.Update += leashModel.Update;
        Framework.Update += leashHands.Update;
        ClientState.Login += OnLogin;
        ClientState.Logout += OnLogout;

        // One check at startup; the periodic schedule is seeded past its interval so it doesn't double up.
        nextRevocationCheckUtc = DateTime.UtcNow.AddHours(6);
        FireAndForget(RevocationService.CheckForMissedRevocationAsync(relayBackgroundWorkCts.Token));

        // A reload mid-game leaves its pieces stripped; put them back once the game state is ready.
        if (ClientState.IsLoggedIn)
            Framework.RunOnTick(Games.OnLogin);

        Log.Information("Oathbound loaded.");
    }

    /// One Owner command to one Sub over the relay; OwnerSendFeedback reports what happened to it.
    public PeerSent SendCommand(PairingState pairing, string command) => PeerMessenger.SendCommand(pairing, CommandComposer.Compose(command));

    /// To the active pairing, when this install is its Owner.
    public PeerSent SendCommand(string command) =>
        Configuration.GetActivePairing() is { IsPaired: true, Direction: PairingDirection.OwnerSide } pairing
            ? SendCommand(pairing, command)
            : new PeerSent(PeerDelivery.NotReady, 0);

    /// A real login, not just a plugin reload mid-session.
    private void SendRestraintNotice(Guid? pairingId, string word, string restraint)
    {
        if (pairingId is { } id && Configuration.FindPairingById(id) is { IsPaired: true, Direction: PairingDirection.SubSide } pairing)
            PeerMessenger.SendNotice(pairing, CommandComposer.ComposeStruggleNotice(word, restraint));
    }

    private void OnLogin()
    {
        RestraintCommand.OnLogin();
        Games.OnLogin();
        TitleCommand.RequestReassert();
        // Check every pairing against the relay right away, and pick up code invitations.
        nextPairStatusCheckUtc = DateTime.MinValue;
        CodePairingService.PollSoon();
        nextRevocationCheckUtc = DateTime.UtcNow.AddHours(6);
        FireAndForget(RevocationService.CheckForMissedRevocationAsync(relayBackgroundWorkCts.Token));
        CatalogAutoSync.OnLogin();
    }

    /// Fresh token source so work resumed after the next login isn't pre-cancelled.
    private void OnLogout(int type, int code)
    {
        Games.OnLogout();
        RestraintCommand.ReleaseAllBoundAnimationsForPanic();
        RestrictionRuleManager.ReleaseAllForPanic();
        Configuration.FlushPendingSave(force: true);
        RelayClient.CancelPendingRequests();
        relayBackgroundWorkCts.Cancel();
        relayBackgroundWorkCts.Dispose();
        relayBackgroundWorkCts = new CancellationTokenSource();
    }

    public void Dispose()
    {
        PairingService.PairingEnded -= QueueRestraintCleanup;
        PairingService.PairingEnded -= TeleportCommand.StopIfSourcePairingEnded;
        PairingService.PairingEnded -= GestureCommand.StopIfSourcePairingEnded;
        RevocationService.PairingRevoked -= QueueRestraintCleanup;
        RevocationService.PairingRevoked -= TeleportCommand.StopIfSourcePairingEnded;
        RevocationService.PairingRevoked -= GestureCommand.StopIfSourcePairingEnded;
        TeleportCommand.Stop("plugin unloading");
        GestureCommand.Stop();
        DependencyStatus.Dispose();
        EmoteWatcher.Dispose();
        sharedStatusPublisher.Dispose();
        SimpleHeelsIpc.Dispose();
        TitleCommand.Dispose();
        HonorificIpc.Dispose();
        RestraintCommand.ReleaseAllBoundAnimationsForPanic();
        Framework.Update -= OnFrameworkUpdate;
        Framework.Update -= leashModel.Update;
        Framework.Update -= leashHands.Update;
        ClientState.Login -= OnLogin;
        ClientState.Logout -= OnLogout;
        CatalogAutoSync.Dispose();
        relayBackgroundWorkCts.Cancel();
        relayBackgroundWorkCts.Dispose();

        legacyTellDetector.Dispose();
        ownerSendFeedback.Dispose();
        RelaySocket.Dispose();
        RelayClient.Dispose();

        PluginInterface.UiBuilder.Draw -= DrawWindows;
        Snapshot.Close();
        PluginInterface.UiBuilder.Draw -= FileDialogManager.Draw;
        PluginInterface.UiBuilder.Draw -= leashRenderer.Draw;
        PluginInterface.UiBuilder.Draw -= restraintRenderer.Draw;
        PluginInterface.UiBuilder.Draw -= cageRenderer.Draw;
        PluginInterface.UiBuilder.Draw -= worldStrokes.EndFrame;
        Tutorial.Dispose();
        PluginInterface.UiBuilder.OpenConfigUi -= SettingsWindow.Toggle;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;

        FileDialogManager.Reset();
        WindowSystem.RemoveAllWindows();
        CollarWindow.Dispose();
        SettingsWindow.Dispose();
        WelcomeWindow.Dispose();
        ChangelogWindow.Dispose();
        AnimationPickerWindow.Dispose();
        CustomizePresetPickerWindow.Dispose();
        CommandPickerWindow.Dispose();
        ItemPickerWindow.Dispose();
        QuickAccessMenuHost.Dispose();
        favoritesDtrEntry.Remove();
        toyStatusDtrEntry.Remove();
        OwnerToyStatus.Dispose();
        commandReceiptSender.Dispose();
        RevocationService.PairStatusFetched -= OwnerCollarStatus.Update;
        RevocationService.PairStatusFetched -= OwnerCageStatus.Update;
        RevocationService.PairStatusFetched -= OwnerSafewordAlerts.OnPairStatus;
        RevocationService.PairStatusFetched -= RelayActivity.Update;
        RevocationService.PairStatusFetched -= CharacterRecords.OnPairStatus;
        RevocationService.PairStatusFetched -= CatalogAutoSync.OnPairStatus;
        PairingService.PairingCompleted -= CatalogAutoSync.OnPairingCompleted;
        RevocationService.PairStatusFetched -= RulebookService.OnPairStatus;
        RulebookService.DetachRestraints();
        RulebookService.Dispose();
        OwnerStatusEstimates.Dispose();
        OwnerReceipts.Dispose();
        leashOffNotifier.Dispose();
        // First, so nothing poses an object being removed.
        renderPoseHook.Dispose();
        leashModel.Dispose();
        leashRenderer.Dispose();
        worldStrokes.Dispose();
        statusIconRenderer.Dispose();

        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(PanicCommandName);
        CommandManager.RemoveHandler(SettingsCommandName);
        CommandManager.RemoveHandler(LongCommandName);
        CommandManager.RemoveHandler(LongPanicCommandName);
        CommandManager.RemoveHandler(LongSettingsCommandName);

        ChatCommandListener.Dispose();
        MovementLockService.Dispose();
        ActionBlockService.Dispose();
        cageExitGuard.Dispose();
        ChatWindow.Dispose();
        LookingForPair.Dispose();
        Chat.Dispose();
        ChatGagService.Dispose();
        IntifaceIpc.Dispose();
        ToyTriggerEvaluator.Dispose();
        ReactionService.Dispose();
        SlotLockManager.Dispose();
        GlamourerIpc.Dispose();
        // After every feature has released what it could: a locked temporary setting can only be removed with Oathbound's own key.
        temporaryModSettings.Dispose();
        PenumbraIpc.Dispose();
        // Last, so whatever the features above changed while releasing is written too.
        Configuration.FlushPendingSave(force: true);

        ECommons.ECommonsMain.Dispose();
    }

    private void OnCommand(string command, string args) => ToggleMainUi();

    /// With no safeword configured panic always triggers; with one, the typed word must match (case-insensitive).
    private void OnPanicCommand(string command, string args)
    {
        var safeword = Configuration.PanicSafeword;
        if (!string.IsNullOrWhiteSpace(safeword) && !string.Equals(args.Trim(), safeword.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            Log.Information("Panic word didn't match the configured safeword - ignored.");
            return;
        }

        PanicHandler.Panic();
    }

    private void OnSettingsCommand(string command, string args) => SettingsWindow.Toggle();

    public void ToggleSettingsUi() => SettingsWindow.Toggle();

    private void ToggleMainUi() => CollarWindow.Toggle();

    private static readonly string QuickAccessText = ((char)SeIconChar.BoxedStar).ToString();
    /// Set by the tutorial while it points at the Quick Access entry.
    private bool quickAccessHighlight;
    private bool? quickAccessShownHighlighted;

    /// Blinks the entry while the tutorial points at it, and restores it after.
    private void UpdateQuickAccessText()
    {
        var lit = quickAccessHighlight && Environment.TickCount64 / 500 % 2 == 0;
        if (quickAccessShownHighlighted == lit)
            return;
        quickAccessShownHighlighted = lit;
        favoritesDtrEntry.Text = lit
            ? new SeStringBuilder().AddUiForeground(500).AddUiGlow(501).AddText($"{QuickAccessText} Oathbound <<").AddUiGlowOff().AddUiForegroundOff().Build()
            : quickAccessHighlight ? $"{QuickAccessText} Oathbound <<" : QuickAccessText;
    }

    public void OpenMainWindow() => CollarWindow.OpenMainWindow();

    /// While a snapshot is being framed, only its frame is drawn, so no window covers what's being framed.
    private void DrawWindows()
    {
        if (Snapshot.IsOpen)
        {
            Snapshot.Draw();
            return;
        }
        WindowSystem.Draw();
        Tutorial.Draw();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (Interlocked.Exchange(ref pendingRestraintCleanup, 0) != 0)
            RestraintCommand.ForceUnlock();
        Configuration.SyncShownImports();
        // A plain edge-detected key check, so it keeps working even if chat parsing or IPC is broken.
        if (Configuration.PanicHotkey != VirtualKey.NO_KEY)
        {
            var isPressed = KeyState[Configuration.PanicHotkey];
            if (isPressed && !panicHotkeyWasPressed)
                PanicHandler.Panic();
            panicHotkeyWasPressed = isPressed;
        }
        LeashHotkey.Tick();
        statusIconRenderer.Tick();

        // Every logged-in install keeps its connection, which is what makes it count as online; an idle one costs nothing.
        RelaySocket.Wanted = ClientState.IsLoggedIn && (RelayActivity.Introduced || Configuration.ActivePairings.Any(p => p.PairIdHash is not null) || LookingForPair.WantsConnection);
        PeerMessenger.Tick();
        if (ClientState.IsLoggedIn)
        {
            LookingForPair.Tick();
            RelayActivity.Tick(CollarWindow.IsOpen);
        }
        commandReceiptSender.Tick();
        OwnerReceipts.Tick();
        Chat.Tick();
        if (hintedPairings.Count > 0)
        {
            foreach (var (id, due) in hintedPairings.Where(h => DateTime.UtcNow >= h.Value).ToList())
            {
                hintedPairings.Remove(id);
                if (Configuration.FindPairingById(id) is { IsPaired: true } hinted)
                    FireAndForget(RevocationService.CheckPairingStatusAsync(hinted, relayBackgroundWorkCts.Token));
            }
        }
        UpdateQuickAccessText();
        collarStatusReporter.OnFrameworkUpdate(relayBackgroundWorkCts.Token);
        CharacterRecords.OnFrameworkUpdate(relayBackgroundWorkCts.Token);
        cageStatusReporter.OnFrameworkUpdate(relayBackgroundWorkCts.Token);
        safewordNotifier.OnFrameworkUpdate(relayBackgroundWorkCts.Token);
        sharedStatusPublisher.OnFrameworkUpdate();
        sharedStatusReader.OnFrameworkUpdate();
        GestureCommand.OnFrameworkUpdate();
        RestraintCommand.OnFrameworkUpdate();
        ToyControlCommand.OnFrameworkUpdate();
        EmoteWatcher.Poll();
        ToyTriggerEvaluator.OnFrameworkUpdate();
        ReactionService.OnFrameworkUpdate();
        // Before the movement lock, so a claim the cage takes this frame is applied this frame.
        CageService.OnFrameworkUpdate();
        Games.OnFrameworkUpdate();
        MovementLockService.OnFrameworkUpdate();
        FollowCommand.OnFrameworkUpdate();
        WalkOnlyService.OnFrameworkUpdate();
        ActionBlockService.OnFrameworkUpdate();
        MoodlesCommand.OnFrameworkUpdate();
        CollarCommand.OnFrameworkUpdate();
        Achievements.OnFrameworkUpdate();
        TeleportCommand.OnFrameworkUpdate();
        leashTravelWatcher.OnFrameworkUpdate();
        TitleCommand.OnFrameworkUpdate();
        ownerLocks.OnFrameworkUpdate();

        var utcNow = DateTime.UtcNow;
        if (utcNow >= nextRevocationOutboxRetryUtc)
        {
            nextRevocationOutboxRetryUtc = utcNow.AddSeconds(30);
            FireAndForget(RevocationService.RetryOutboxAsync(relayBackgroundWorkCts.Token));
        }
        // At most every six hours, with jitter so clients don't all poll at once.
        if (utcNow >= nextRevocationCheckUtc)
        {
            nextRevocationCheckUtc = utcNow.AddHours(6).AddSeconds(Random.Shared.Next(0, 1800));
            FireAndForget(RevocationService.CheckForMissedRevocationAsync(relayBackgroundWorkCts.Token));
        }
        // Skipped while not logged in, so a title-screen session doesn't spend relay requests.
        // A cage the Owner sent and hasn't seen close yet, or a Sub's view just opened, checks sooner.
        if ((utcNow >= nextPairStatusCheckUtc || OwnerCageStatus.WantsCheck(utcNow)) && ClientState.IsLoggedIn)
        {
            nextPairStatusCheckUtc = utcNow.AddSeconds(RelayProtocolConstants.PairStatusPollIntervalSeconds).AddSeconds(Random.Shared.Next(0, 120));
            OwnerCageStatus.MarkChecked(utcNow);
            FireAndForget(RevocationService.CheckPairStatusAsync(relayBackgroundWorkCts.Token));
        }
        if (ClientState.IsLoggedIn)
        {
            CodePairingService.OnFrameworkUpdate(relayBackgroundWorkCts.Token);
            BackupService.OnFrameworkUpdate(relayBackgroundWorkCts.Token);
            if (BackupService.ShouldShowCodeDialog && !RecoveryCodeWindow.IsOpen)
                RecoveryCodeWindow.IsOpen = true;
        }
        RestraintThumbnailWorker.OnFrameworkUpdate();
        CatalogAutoSync.OnFrameworkUpdate();
        RulebookService.OnFrameworkUpdate();
        UpdateToyStatusDtr();
        Configuration.FlushPendingSave();
    }

    private void UpdateToyStatusDtr()
    {
        var now = Environment.TickCount64;
        if (now < nextToyStatusDtrUpdateTicks) return;
        nextToyStatusDtrUpdateTicks = now + 500;

        if (UI.ToyStatusView.Dtr(ToyControlCommand, OwnerToyStatus.ForActivePairing) is { } status)
        {
            toyStatusDtrEntry.Text = status.Text;
            toyStatusDtrEntry.Tooltip = status.Tooltip;
            toyStatusDtrEntry.Shown = true;
        }
        else if (toyStatusDtrEntry.Shown)
            toyStatusDtrEntry.Shown = false;
    }

    private void QueueRestraintCleanup() => Interlocked.Exchange(ref pendingRestraintCleanup, 1);

    private void MigrateConfiguration()
    {
        var changed = false;
        if (Configuration.Version < 2)
        {
            Configuration.Version = 2;
            changed = true;
        }
        if (Configuration.Version < 3)
        {
            Configuration.MigrateFolderScopes();
            Configuration.Version = 3;
            changed = true;
        }
        // Installs that predate the Welcome window are treated as already welcomed.
        if (Configuration.Version < 4)
        {
            Configuration.HasCompletedWelcome = true;
            Configuration.HasSeenOwnerTutorial = true;
            Configuration.HasSeenSubTutorial = true;
            Configuration.Version = 4;
            changed = true;
        }
        // Move the old single Pairing into Pairings. A never-paired default carries no state and is discarded.
        if (Configuration.Version < 5)
        {
            if (Configuration.Pairing is { } legacy &&
                (!string.IsNullOrWhiteSpace(legacy.PeerName) || !string.IsNullOrWhiteSpace(legacy.PairIdHash)))
            {
                legacy.Direction = Configuration.Role == PluginRole.Owner
                    ? PairingDirection.OwnerSide
                    : PairingDirection.SubSide;
                Configuration.Pairings.Add(legacy);
                Configuration.ActivePairingId = legacy.Id;
            }
            Configuration.Pairing = null;
            Configuration.Version = 5;
            changed = true;
        }
        if (Configuration.Version < 6)
        {
            Configuration.MigrateLegacyGagRules();
            Configuration.Version = 6;
            changed = true;
        }
        if (Configuration.Version < 7)
        {
            Configuration.MigrateRulesOnlyCuffsToDrawn();
            Configuration.Version = 7;
            changed = true;
        }
        if (Configuration.Version < 8)
        {
            Configuration.MigrateLegacyCollar();
            Configuration.Version = 8;
            changed = true;
        }
        if (Configuration.Version < 9)
        {
            Configuration.MigrateLeashColorToChain();
            Configuration.Version = 9;
            changed = true;
        }
        if (Configuration.Version < 10)
        {
            Configuration.MigrateLeashColorToPalette();
            Configuration.Version = 10;
            changed = true;
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (Configuration.PendingRelayOperations.RemoveAll(o => o.ExpiresAt <= now) > 0)
            changed = true;
        foreach (var pairing in Configuration.Pairings.Where(p => p.IsPaired && p.PeerCharacters.Count == 0))
        {
            pairing.EnsureCharactersMigrated();
            changed = true;
        }

        foreach (var cmd in Configuration.QuickCommands.AllRows(l => l.Gestures))
        {
            var catalog = Configuration.PeerGestureCatalogFor(cmd);
            if (cmd.Target is null || !catalog.TryGetValue(cmd.Target, out var entry)) continue;
            // Entries imported before display labels saved the old pose numbering as Label - relabel unless renamed.
            if (cmd.Label == entry.Label && entry.Label != entry.DisplayLabel)
            {
                cmd.Label = entry.DisplayLabel;
                changed = true;
            }
            var readable = $"gesture {CommandSelector.Quote(CommandSelector.GestureSelector(entry, catalog.Values))}";
            if (cmd.Command == readable) continue;
            cmd.Command = readable;
            changed = true;
        }
        foreach (var cmd in Configuration.QuickCommands.AllRows(l => l.Moodles))
        {
            if (cmd.Target is null || !cmd.Command.StartsWith("moodle apply ", StringComparison.OrdinalIgnoreCase)) continue;
            var readable = $"moodle apply {CommandSelector.Quote(MoodlesTextFormat.StripMarkup(cmd.Target))}";
            if (cmd.Command == readable) continue;
            cmd.Command = readable;
            changed = true;
        }
        foreach (var cmd in Configuration.QuickCommands.AllRows(l => l.Restraints).Where(c => c.RestraintRules is { Count: > 0 }))
        {
            // Its command is built per piece at send time; rebuilding here would turn it into a rules-only restraint.
            if (UI.RestraintPieces.IsPickAtSend(cmd))
                continue;
            foreach (var rule in cmd.RestraintRules!.Where(r => r.AnimationId is not null && r.AnimationLabel is null))
                if (Configuration.PeerGestureCatalogFor(cmd) is var rulesCatalog && rulesCatalog.TryGetValue(rule.AnimationId!, out var entry))
                    rule.AnimationLabel = CommandSelector.GestureSelector(entry, rulesCatalog.Values);
            var readable = cmd.RestraintCatalogId is { } catalogId && cmd.RestraintItemId is { } itemId
                ? RestraintCommand.BuildCatalogLockCommand(catalogId, cmd.Label, itemId, cmd.RestraintRules!, cmd.RestraintRedraw)
                : RestraintCommand.BuildLockCommand(cmd.Label, cmd.RestraintRules!, cmd.RestraintRedraw);
            if (cmd.Command == readable) continue;
            cmd.Command = readable;
            changed = true;
        }
        if (changed) Configuration.SaveNow();
    }

    internal static void FireAndForget(Task task) =>
        _ = task.ContinueWith(t =>
        {
            if (t.Exception is { } ex)
                Log.Error(ex, "Unhandled error in a collar command.");
        }, TaskScheduler.Default);

    /// The Sub's own hitching post, and the post this Owner tied each of their Subs to, while the viewer is there.
    private IEnumerable<LeashRenderer.PostLine> TiedPosts()
    {
        if (CagePlaces.Current() is not { } here)
            yield break;
        if (CageService.Cage is { Phase: CagePhase.Caged, Post: true } own && own.Place.SameAs(here) && ObjectTable.LocalPlayer is { } me)
            yield return new LeashRenderer.PostLine(own.PairingId ?? Guid.Empty, me, own.Position with { Y = own.Position.Y + CageLimits.PostTieHeight }, own.Radius);
        foreach (var pairing in Configuration.Pairings)
        {
            if (pairing.Direction != PairingDirection.OwnerSide || !pairing.IsPaired) continue;
            if (OwnerCageStatus.HoldingPost(pairing) is not { } post || !post.Place.SameAs(here)) continue;
            yield return new LeashRenderer.PostLine(pairing.Id, StatusIndicatorState.FindSub(pairing), post.Position with { Y = post.Position.Y + CageLimits.PostTieHeight }, post.Radius);
        }
    }
}
