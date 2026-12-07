using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Oathbound.Plugin.UI;

/// Anchor keys for controls that aren't a Section. Every Section anchors itself as `Section(id)`.
public static class TutorialAnchors
{
    public const string QuickAccess = "dtr:quickAccess";
    public const string MainCharacter = "main:character";
    public const string MainPairing = "main:pairing";
    public const string MainSafeword = "main:safeword";
    public const string MainRevertAll = "main:revertAll";
    public const string MainSubControl = "main:subControl";
    public const string MainNav = "main:nav";
    public const string MainSettings = "main:settings";
    public const string NavFavorites = "nav:favorites";
    public const string NavAchievements = "nav:achievements";
    public const string ModuleHelp = "module:help";
    public const string QuickRow = "quick:row";
    public const string QuickStar = "quick:star";
    public const string QuickSend = "quick:send";
    public const string QuickLock = "quick:lock";
    public const string ReactionNew = "reaction:new";
    public const string FavoritesHelp = "favorites:help";
    public const string FavoritesRow = "favorites:row";
    public const string MainChat = "main:chat";
    public const string ChatHelp = "chat:help";
    public const string ChatPartners = "chat:partners";
    public const string ChatHeader = "chat:header";
    public const string ChatMessages = "chat:messages";
    public const string ChatAttach = "chat:attach";
    public const string ChatInput = "chat:input";

    public static string Section(string id) => "section:" + id;
    public static string Fixed(string fixedActionId) => "fixed:" + fixedActionId;
}

/// Every tour's content. Keep in step with the UI: when a module's sections change, update its tour here.
public static class TutorialCatalog
{
    public const string OverviewId = "overview";

    private static string S(string id) => TutorialAnchors.Section(id);

    /// Debug builds only: every tour exists for both roles, is non-empty, and has no repeated step titles.
    [Conditional("DEBUG")]
    public static void Validate()
    {
        foreach (var id in OwnerTours.Keys.Union(SubTours.Keys))
        {
            foreach (var (role, tours) in new[] { ("Owner", OwnerTours), ("Sub", SubTours) })
            {
                if (!tours.TryGetValue(id, out var steps) || steps.Count == 0)
                    Plugin.Log.Error($"Tutorial catalog: no {role} tour for \"{id}\".");
                else if (steps.GroupBy(s => s.Title).FirstOrDefault(g => g.Count() > 1) is { } dup)
                    Plugin.Log.Error($"Tutorial catalog: {role} tour \"{id}\" repeats the step \"{dup.Key}\".");
            }
        }
    }

    public static Tour? Get(string id, bool owner) =>
        (owner ? OwnerTours : SubTours).TryGetValue(id, out var steps) ? new Tour(id, owner, steps) : null;

    private static TourStep Help(string module, string what) => new(
        "This module's tour",
        $"{what}\n\nThe ? button up here starts this tour again any time.",
        TutorialAnchors.ModuleHelp, n => n.Module(module));

    private static TourStep Star() => new(
        "Favorites",
        "The star marks a command as a favorite. Favorites show up in the Favorites window and in the Quick Access entry at the top of your screen, so you can send them without opening this module.",
        TutorialAnchors.QuickStar, MissingText: "No saved command is listed yet, so there's no star to point at.");

    private static TourStep SendRow(string what) => new(
        "Send",
        $"Send tells your Sub to {what} right away, through Oathbound.",
        TutorialAnchors.QuickSend, MissingText: "No saved command is listed yet.");

    private static readonly Dictionary<string, IReadOnlyList<TourStep>> OwnerTours = new()
    {
        [OverviewId] =
        [
            new("Quick Access", "The star entry in the server info bar - top-right of your screen, next to the clock - opens your favorite commands from anywhere, plus shortcuts to this window and Settings. It's pulsing now so you can spot it.", TutorialAnchors.QuickAccess),
            new("Opening Oathbound", "Type /ob to open this window, and /obsettings to open Settings."),
            new("You", "Your character. Everything here acts as and for this character.", TutorialAnchors.MainCharacter, n => n.Main()),
            new("Your pairing", "Who you're paired with. With more than one pairing, pick the active one here: commands go to it, and each module shows its Owner or Sub view.", TutorialAnchors.MainPairing, n => n.Main()),
            new("Revert all", "Takes everything off your active Sub at once: restraints, outfit, title, leash, animation, toys and moodles. It needs two clicks. The collar and the pairing are never touched.", TutorialAnchors.MainRevertAll, n => n.Main(), "Shown once you're paired as an Owner."),
            new("Sub Control", "Opens every command you have, from every module, in one console docked beside this window.", TutorialAnchors.MainSubControl, n => n.Main(), "Shown once you're paired as an Owner."),
            new("Chat", "The speech bubble opens chat with your Sub - it works across worlds and data centers, and messages wait for them while they're offline. A red badge counts unread messages. Its own tour is behind the ? in the chat window.", TutorialAnchors.MainChat, n => n.Main(), "Shown once you're paired."),
            new("Safeword", "Your own safeword. Typing /obpanic always takes everything off you, whatever role you're in.", TutorialAnchors.MainSafeword, n => n.Main()),
            new("Modules", "Each tile opens a module: titles, outfits, animations, moodles, restraints, toys, custom triggers, the collar, the leash, the cage, games, the rulebook, reactions and sync. A greyed-out tile names the plugin it still needs - hover it.", TutorialAnchors.MainNav, n => n.Main()),
            new("Favorites", "The star in the title bar opens everything you've starred, in one window.", TutorialAnchors.NavFavorites, n => n.Main()),
            new("Achievements", "Achievements mark your milestones. They're private: nothing about them is ever sent to anyone.", TutorialAnchors.NavAchievements, n => n.Main()),
            new("Settings", "The cog opens Settings. The next steps walk through it.", TutorialAnchors.MainSettings, n => n.Main()),
            new("Role & trigger phrase", "Your role (Owner, Sub or Switch), and the trigger phrase your chat Reactions start with.", S("roleTrigger"), n => n.Settings(SettingsTab.Identity)),
            new("Characters", "Play more than one character? Link each one in the Characters tab so your pairings can reach you on it. A Sub confirms each new character of their Owner's before it can send commands.", S("characters"), n => n.Settings(SettingsTab.Characters)),
            new("Pairing", "Pair with someone by code: one of you creates an invitation, the other enters the code, and you each confirm the other's character.", S("pairWith"), n => n.Settings(SettingsTab.Identity)),
            new("Recovery code", "Keeps your pairings safe if you reinstall or move PCs. Write it down somewhere private.", S("recoveryCard"), n => n.Settings(SettingsTab.Identity)),
            new("Acknowledgements", "Some features automate your character more than others. Each one has to be acknowledged here before it can be used.", S("tosCard"), n => n.Settings(SettingsTab.Tos)),
            new("Every module has a tour", "Open any module and click the ? in its title bar for a tour of that module. Rerun this overview from Settings any time.", TutorialAnchors.MainNav, n => n.Main()),
            new("The safeword", "/obpanic takes everything off the person who types it, except a locked collar - only its Owner or unpairing removes that. It never needs the other person."),
        ],
        ["title"] =
        [
            Help("title", "Send your Sub a title to wear."),
            new("Commands", "One-click commands, like clearing your Sub's title. The star adds one to your favorites.", S("titleQuickFixed"), n => n.Module("title")),
            new("Saved titles", "Pick a title to send, star, edit or delete it beside the list. + New makes one: the text, prefix or suffix, a colour and an optional glow.", S("titleQuickSaved"), n => n.Module("title")),
            SendRow("wear that title"),
            Star(),
        ],
        ["outfit"] =
        [
            Help("outfit", "Dress your Sub in one of their own Glamourer designs."),
            new("Commands", "Unlock lets your Sub change outfits again after a locked one.", S("outfitQuickFixed"), n => n.Module("outfit")),
            new("Strip pieces", "Take your Sub's gear off one piece at a time, or put a piece back. Each stays off until you dress them, unlock or revert.", S("outfitStrip"), n => n.Module("outfit")),
            new("Your Sub's outfits", "Pick an outfit to send it locked or not, set its moodle, star it or delete it beside the list.", S("outfitQuickList"), n => n.Module("outfit"), "Nothing yet - your Sub's outfits arrive when their catalog syncs."),
            new("Saved outfits", "Your Sub's designs, synced from their catalog. Each row can be sent locked (they can't change out of it) or unlocked.", TutorialAnchors.QuickRow, n => n.Module("outfit"), "No outfits yet - they arrive when your Sub's catalog syncs (see the Sync module)."),
            SendRow("put on that outfit"),
            Star(),
        ],
        ["animation"] =
        [
            Help("animation", "Make your Sub perform an emote or pose from their Penumbra animation mods."),
            new("Stop animation", "Stops an animation you sent and gives your Sub their movement back.", S("gestureQuickFixed"), n => n.Module("animation")),
            new("Your Sub's animations", "Grouped by mod. Search, then pick one to send it, set a hold time, star it or edit it beside the list.", S("gestureQuickList"), n => n.Module("animation"), "No animations yet - they arrive when your Sub's catalog syncs."),
            new("Animations", "Grouped by mod. Each row plays that animation on your Sub.", TutorialAnchors.QuickRow, n => n.Module("animation"), "No animations yet."),
            SendRow("play that animation"),
            Star(),
        ],
        ["moodles"] =
        [
            Help("moodles", "Put one of your Sub's own Moodles statuses on them, or clear it."),
            new("Clear moodles", "Clears your Sub's moodles, except ones attached to something active.", S("moodlesQuickFixed"), n => n.Module("moodles")),
            new("Moodles", "Your Sub's statuses, and moodles you write yourself. Pick one to send it, star it or edit it beside the list. + New moodle writes one: a title, description, icon and how long it lasts - your Sub has to allow moodles you write.", S("customMoodles"), n => n.Module("moodles")),
            SendRow("show that status"),
            Star(),
        ],
        ["restraints"] =
        [
            Help("restraints", "Restrain your Sub with gear or rules - forced pose, walk only, blocked actions, gagged chat, cuffs."),
            new("Commands", "Unlock restraints takes every restraint you put on them off again.", S("restraintQuickCommands"), n => n.Module("restraints")),
            new("Your restraints", "Your saved restraint mods, the rules-only restraints your Sub shared, and the ones you saved yourself. Pick one to set it up and send it, or use + New to add one of your Sub's mods or build a rules-only restraint - send it once, or save it here.", S("restraintQuickConfigured"), n => n.Module("restraints")),
            new("Drawn restraints", "How drawn cuffs and chains look on your screen. Hiding them doesn't release the restraint.", S("restraintAppearance"), n => n.Module("restraints")),
            new("Lock timer", "Locked restraints stay on until you unlock them, or until a timer you set here runs out.", TutorialAnchors.QuickLock, n => n.Module("restraints"), "Appears on a restraint row."),
            Star(),
        ],
        ["toycontrol"] =
        [
            Help("toycontrol", "Control your Sub's connected toy, when they allow it."),
            new("Status", "Whether your Sub's toy is connected, as far as your client knows.", S("toyQuickStatus"), n => n.Module("toycontrol")),
            new("Vibrate", "Pick an intensity and a duration, or run it until stopped, and send.", S("toyQuickVibrate"), n => n.Module("toycontrol")),
            new("Patterns & stop", "Send one of the patterns, or stop the toy.", S("toyQuickPatterns"), n => n.Module("toycontrol")),
            new("Your patterns", "Patterns you made. Pick one to send it or edit its steps beside the list, or use + New.", S("toyQuickCustomPatterns"), n => n.Module("toycontrol")),
        ],
        ["customtriggers"] =
        [
            Help("customtriggers", "Bundle several actions into one command."),
            new("Revert", "Undoes what custom triggers put on your Sub: title, outfit, animation, moodles and restraints.", S("ctqRevert"), n => n.Module("customtriggers")),
            new("Bundles", "Bundles you've saved, and your Sub's own custom trigger words. Pick one to send or edit it beside the list. + New builds one: add actions - a title, an outfit, an animation, a moodle, a restraint, a chat line - and save or send them together.", S("ctqSaved"), n => n.Module("customtriggers")),
            new("One-off command", "Type any command and send it once without saving it.", S("freeformComposer"), n => n.Module("customtriggers")),
        ],
        ["collar"] =
        [
            Help("collar", "Your Sub's collar - a piece of their gear that only you can take off."),
            new("Commands", "Pick one of the collars your Sub made for you, then lock it on, or unlock it. While locked, it survives your Sub's safeword - only you or unpairing removes it.", S("collarQuick"), n => n.Module("collar")),
        ],
        ["follow"] =
        [
            Help("follow", "Put your Sub on a leash."),
            new("Commands", "Leash with a length, or unleash. A leashed Sub moves freely inside the length and is pulled along when you walk further. It stays on through teleports and houses until you unleash.", S("followQuickCommands"), n => n.Module("follow")),
            new("Hitching post", "Tie your leashed Sub to a post where you stand and come back for them. It holds them like a cage until you untie them.", S("leashPost"), n => n.Module("follow")),
            new("Leash line", "How the leash looks on your screen. Hiding it doesn't release the leash.", S("leashAppearance"), n => n.Module("follow")),
            Star(),
        ],
        ["cage"] =
        [
            Help("cage", "Put your Sub in a cage you saved, for a while or until you open it."),
            new("Status", "Whether your Sub is caged, or the cage is still waiting for them, as their client last reported it. Open cage lets them out.", S("cageStatus"), n => n.Module("cage"), "Shown once you pick a Sub."),
            new("Save a cage here", "Stand where the cage should be and save it, free to move inside a square or rectangle you size, or pinned in place. Inside a house it's that exact house.", S("cageSave"), n => n.Module("cage")),
            new("Saved cages", "Choose until opened or a timer, how long it waits for them to arrive, then Send. If they're there it closes now; otherwise when they get there.", S("cageSaved"), n => n.Module("cage")),
        ],
        ["games"] =
        [
            Help("games", "Play a game with the other person of your pairing. Either of you can lose, and a loss only changes the loser's own character."),
            new("Play a game", "Pick a game, how rolls are made and what losing a round costs, then invite. The game starts when they accept on their side.", S("gamesInvite"), n => n.Module("games"), "Shown when no game is running."),
            new("The game", "Whose turn it is, the Roll button and the other moves, the score, what each of you took off, and the forfeits. Quit ends it and gives everything back, except to the loser of a game with a penalty.", S("gamesSession"), n => n.Module("games"), "Shown while a game is running."),
            new("Your strip order", "Which of your pieces come off first when you lose a strip round. Pieces held by restraints or locks are skipped.", S("gamesStrip"), n => n.Module("games")),
            new("Your cards", "Your own truths, dares and forfeits, and the starter cards you can turn off.", S("gamesDecks"), n => n.Module("games")),
        ],
        ["lookingforpair"] =
        [
            Help("lookingforpair", "Find an Owner or a Sub: make a profile, browse others and like the ones you're interested in. When you both like each other it's a match, and you can chat."),
            new("Before you start", "Looking for pair is for adults only. Confirm you're 18 or older and accept the community rules to begin.", S("lfpGate"), n => n.Module("lookingforpair"), "Shown until you've confirmed."),
            new("Profile, browse and matches", "Profile is what others see: a display name, never your character. Public profiles are listed in Browse; a private one only by its code. Browse lets you like, skip or block. Likes stay private until it's mutual. Matches open a chat where you can share your character or send a pairing invite when you're ready.", S("lfpTabs"), n => n.Module("lookingforpair"), "Shown once you've confirmed."),
        ],
        ["achievements"] =
        [
            Help("achievements", "Private milestones for trying Oathbound's features."),
            new("Your progress", "How many you've unlocked so far. They're private: never sent to anyone, shown to your partner or saved on the relay. Show picks all of them, only unlocked ones or only locked ones.", S("achievementsSummary"), n => n.Module("achievements")),
            new("Achievements by category", "Each category folds open or shut. A locked achievement shows how close you are, a tiered one fills a dot per tier, and hovering an unlocked one shows when you earned it. Secret ones stay hidden until you unlock them.", S("achievementsList"), n => n.Module("achievements")),
        ],
        ["reactions"] =
        [
            Help("reactions", "Make your own character react by itself when someone uses an emote on you or says a phrase."),
            new("New reaction", "Start a reaction: choose what triggers it and who may trigger it.", TutorialAnchors.ReactionNew, n => n.Module("reactions")),
            new("Your reactions", "Each reaction can play an animation, use an item, turn on a mod, add a moodle or send a chat line. Test actions tries them on you now. Pick one to edit it beside the list.", S("reactionList"), n => n.Module("reactions"), "No reactions yet."),
            new("Mods turned on by reactions", "Mods a reaction switched on, so you can see them and turn them back off.", S("reactionActiveMods"), n => n.Module("reactions"), "Shown while a reaction has a mod on."),
        ],
        ["rulebook"] =
        [
            Help("rulebook", "Write rules that keep running while you're away: oaths, a deck of cards, places, your presence and points."),
            new("Publish", "Where your latest version is: your unpublished changes, sent, picked up by their plugin, and accepted. Publish sends it, encrypted; nothing runs until they accept it.", S("rbPublishBar"), n => n.RulebookTab(ModuleWindow.RulebookOverviewTab)),
            new("What's happening", "Their client reports back here by itself: oaths kept or broken, cards drawn, their points. Draw a card or award points from here too.", S("rbReport"), n => n.RulebookTab(ModuleWindow.RulebookOverviewTab)),
            new("Rules", "Everything your Sub has to do, as one list - oaths, places, when you're near, times of day. Each reads as a sentence; pick one to change it.", S("rbRules"), n => n.RulebookTab(ModuleWindow.RulebookRulesTab)),
            new("Add a rule", "+ Add rule walks you through it: what they should do, the details, what happens when they do or don't, then a last look before it's added.", S("rbRules"), n => n.RulebookTab(ModuleWindow.RulebookRulesTab)),
            new("Templates", "Not sure where to start? A template fills an empty rulebook with a ready set you can change. Nothing is sent until you publish.", S("rbTemplates"), n => n.RulebookTab(ModuleWindow.RulebookRulesTab), "Shown while your rulebook is empty, or after Templates..."),
            new("Points", "Where their points come from and go, read from your rules.", S("rbOwnerPoints"), n => n.RulebookTab(ModuleWindow.RulebookPointsTab)),
            new("Milestones", "Run something when their points reach a number you set.", S("rbLedger"), n => n.RulebookTab(ModuleWindow.RulebookPointsTab)),
            new("Automatic draws", "Pick what draws a card: bad things draw a punishment, a kept oath draws a reward.", S("rbDeckDraws"), n => n.RulebookTab(ModuleWindow.RulebookRewardsTab)),
            new("Cards", "Your punishments and rewards. Each shows its chance of coming up.", S("rbDeck"), n => n.RulebookTab(ModuleWindow.RulebookRewardsTab)),
            new("Shop", "Things they can buy with their points when they choose - a reward card, or something you set.", S("rbShop"), n => n.RulebookTab(ModuleWindow.RulebookRewardsTab)),
            new("Ladder", "Restraints that tighten and loosen a stage at a time - from any outcome, failed struggles, or your own buttons.", S("rbLadder"), n => n.RulebookTab(ModuleWindow.RulebookRewardsTab)),
        ],
        ["sync"] =
        [
            Help("sync", "Get your Sub's outfits, animations, moodles and restraints into your modules."),
            new("Cloud catalog sync", "Your Sub's catalog arrives here by itself, end-to-end encrypted, within about half an hour of a change.", S("catalogRelay"), n => n.Module("sync")),
            new("Import from a file", "If your Sub sends you an export file instead, import it here.", S("catalogFileFallback"), n => n.Module("sync")),
        ],
        ["chat"] =
        [
            new("Chat", "Talk with your partner here, across worlds and data centers where /tell can't reach. Messages are end-to-end encrypted.\n\nThe ? button up here starts this tour again any time.", TutorialAnchors.ChatHelp, n => n.Chat()),
            new("Your partners", "With more than one partner, each one has an avatar here; a red badge counts unread messages. If you're both Owner and Sub of the same person, that's one chat.", TutorialAnchors.ChatPartners, n => n.Chat(), "With a single partner there's nothing to switch between, so this rail is hidden."),
            new("This conversation", "Who you're talking to. The bin clears this conversation from your computer only - your partner keeps their copy.", TutorialAnchors.ChatHeader, n => n.Chat(), "Pair with someone first to start a conversation."),
            new("Messages", "Yours are on the right. In each one's corner: a clock while sending, one tick while it waits on the relay for your partner to come online (up to 7 days), two ticks once delivered. Right-click a message to copy it.", TutorialAnchors.ChatMessages, n => n.Chat(), "Pair with someone first to start a conversation."),
            new("Pictures", "The paperclip sends a picture: a PNG or JPEG from your computer, or a snapshot of the game screen. Whatever you've typed goes with it as a caption. Click a picture to see it full size.", TutorialAnchors.ChatAttach, n => n.Chat(), "Shown while you're paired."),
            new("Writing", "Type and press Enter to send. A gagged Sub's messages come out gagged, just like their game chat.", TutorialAnchors.ChatInput, n => n.Chat(), "Shown while you're paired."),
            new("New message sound", "Pick the sound that plays for a new message, or turn it off, in Settings.", S("chatCard"), n => n.Settings(SettingsTab.Identity)),
        ],
        ["favorites"] =
        [
            new("Favorites", "Every command you've starred, grouped by module, with Send on each.", TutorialAnchors.FavoritesHelp, n => n.Favorites()),
            new("A favorite", "Send it straight from here. To add more, use the star on any saved command in a module.", TutorialAnchors.FavoritesRow, n => n.Favorites(), "Nothing starred yet - star a saved command in any module."),
            new("Quick Access", "The same favorites open from the star entry at the top of your screen, without opening any window. It's pulsing now.", TutorialAnchors.QuickAccess),
        ],
    };

    private static readonly Dictionary<string, IReadOnlyList<TourStep>> SubTours = new()
    {
        [OverviewId] =
        [
            new("Quick Access", "The star entry in the server info bar - top-right of your screen, next to the clock - opens this window and Settings from anywhere. It's pulsing now so you can spot it.", TutorialAnchors.QuickAccess),
            new("Opening Oathbound", "Type /ob to open this window, and /obsettings to open Settings."),
            new("You", "Your character. Everything your Owner sends is applied here, by your own plugin.", TutorialAnchors.MainCharacter, n => n.Main()),
            new("Your pairing", "Who owns you. With more than one pairing, pick the active one here.", TutorialAnchors.MainPairing, n => n.Main()),
            new("Chat", "The speech bubble opens chat with your Owner - it works across worlds and data centers, and messages wait for them while they're offline. A red badge counts unread messages. Its own tour is behind the ? in the chat window.", TutorialAnchors.MainChat, n => n.Main(), "Shown once you're paired."),
            new("Safeword", "Your safeword. Typing /obpanic takes everything off you at once, except a locked collar.", TutorialAnchors.MainSafeword, n => n.Main()),
            new("Modules", "Each tile is something your Owner can do to you. In each one you choose what's allowed - which outfits, animations, moodles, restraints. A greyed-out tile names the plugin it still needs - hover it.", TutorialAnchors.MainNav, n => n.Main()),
            new("Favorites", "Starred commands are an Owner feature; as a Switch, the star in the title bar opens yours.", TutorialAnchors.NavFavorites, n => n.Main()),
            new("Settings", "The cog opens Settings. The next steps walk through it.", TutorialAnchors.MainSettings, n => n.Main()),
            new("Role & trigger phrase", "Your role, and the trigger phrase your chat Reactions start with.", S("roleTrigger"), n => n.Settings(SettingsTab.Identity)),
            new("Characters", "Play more than one character? Link each one in the Characters tab so your Owner can reach you on it. Your restrictions follow you to every character, and you confirm each new character of your Owner's before it can send commands.", S("characters"), n => n.Settings(SettingsTab.Characters)),
            new("Pairing", "Pair with your Owner by code: one of you creates an invitation, the other enters the code, and you each confirm the other's character.", S("pairWith"), n => n.Settings(SettingsTab.Identity)),
            new("Recovery code", "Keeps your pairings safe if you reinstall or move PCs. Write it down somewhere private.", S("recoveryCard"), n => n.Settings(SettingsTab.Identity)),
            new("Permissions", "Nothing applies to you unless its category is on here. Turn each one on only when you're comfortable.", S("permissionsCard"), n => n.Settings(SettingsTab.Permissions)),
            new("Acknowledgements", "The heavier features - animations, leash, restraints, teleport, custom chat, toys - each need an acknowledgement here first.", S("tosCard"), n => n.Settings(SettingsTab.Tos)),
            new("Every module has a tour", "Open any module and click the ? in its title bar for a tour of that module. Rerun this overview from Settings any time.", TutorialAnchors.MainNav, n => n.Main()),
            new("The safeword", "/obpanic takes everything off you - outfit, title, animation, leash, restraints, toys - except a locked collar. It works any time, without your Owner."),
        ],
        ["title"] =
        [
            Help("title", "Titles your Owner can put on you, through Honorific."),
            new("Fixed words", "Words your Owner can always use, like clearing your title.", S("titleFixed"), n => n.Module("title")),
            new("Your title aliases", "Short words that put a specific title on you. Pick one to edit it beside the list, or use + New: a word, the title text, prefix or suffix and an optional glow.", S("titleAliases"), n => n.Module("title")),
        ],
        ["outfit"] =
        [
            Help("outfit", "Outfits your Owner can put on you, from your own Glamourer designs."),
            new("Fixed words", "Words your Owner can always use, like unlocking your outfit.", S("outfitFixed"), n => n.Module("outfit")),
            new("Your outfit aliases", "Words that put a specific design on you. Pick one to change its design, lock or moodle beside the list, or use + New to add one: a word, a design, and whether wearing it locks you in it until your Owner unlocks it.", S("outfitAliases"), n => n.Module("outfit")),
        ],
        ["animation"] =
        [
            Help("animation", "Animations your Owner can play on you, from your Penumbra animation mods. An animation holds you in place until your Owner stops it or you use your safeword."),
            new("Your animations", "Every animation your scan found, grouped by mod. Pick one to see what it plays and which options it turns on, and to give it an alias your Owner can send.", S("gestureAliases"), n => n.Module("animation"), "Shown once animation mods are scanned in the Sync module."),
        ],
        ["moodles"] =
        [
            Help("moodles", "Moodles statuses your Owner can put on you."),
            new("Fixed words", "Words your Owner can always use, like clearing your moodles.", S("moodleFixed"), n => n.Module("moodles")),
            new("Your moodles", "Every status your scan found. Pick one to give it an alias your Owner can send.", S("moodleAliases"), n => n.Module("moodles"), "Shown once your Moodles statuses are scanned in the Sync module."),
        ],
        ["restraints"] =
        [
            Help("restraints", "Restraints your Owner can put on you."),
            new("Active now", "What you're wearing now, and each one's lock. You can take off an unlocked one, struggle if allowed, or use a key your Owner gave you.", S("activeBanner"), n => n.Module("restraints")),
            new("Your restraints", "Every restraint you've set up, mod or rules-only. Pick one to edit it beside the list, or use + New to add a restraint mod from Penumbra or a rules-only one.", S("configuredRestraintMods"), n => n.Module("restraints")),
            new("Gag speech", "How your chat sounds while gagged. Each word is sounded out through the gag, and any gag sounds you list here get mixed in.", S("gagSpeech"), n => n.Module("restraints")),
            new("Drawn restraints", "How drawn cuffs and chains look on your screen. Hiding them doesn't release the restraint.", S("restraintAppearance"), n => n.Module("restraints")),
        ],
        ["toycontrol"] =
        [
            Help("toycontrol", "Your toy, through Intiface. Nothing reaches it unless you connect it and turn Toy control on."),
            new("Connection", "The Intiface address to connect to, and connect/disconnect.", S("toyConnection"), n => n.Module("toycontrol")),
            new("Status", "What's connected, and Stop now.", S("toyStatus"), n => n.Module("toycontrol")),
            new("Limits", "The most your Owner can ever do - maximum intensity and duration.", S("toyLimits"), n => n.Module("toycontrol")),
            new("Patterns", "Patterns your Owner can play. Pick one to edit its steps beside the list, or use + New.", S("toyPatterns"), n => n.Module("toycontrol")),
            new("Automatic triggers", "Make your toy react to your own game - health, emotes, spells. These run without anyone clicking. Pick one to edit it beside the list, or use + New.", S("toyTriggers"), n => n.Module("toycontrol")),
        ],
        ["customtriggers"] =
        [
            Help("customtriggers", "One word that does several things at once."),
            new("Your custom triggers", "Each trigger is a list of actions: a title, an outfit, an animation, a moodle, a restraint, or a chat line (which needs its own acknowledgement). Pick one to edit it beside the list, or use + New to build one.", S("customTriggerList"), n => n.Module("customtriggers")),
        ],
        ["collar"] =
        [
            Help("collar", "Your collar - a piece of gear your Owner can lock on you."),
            new("Collars", "Each collar is a Neck item and an optional ring, with dyes and a moodle. Name it, and choose which of your Owners may use it - one for each Owner, or one for all.", S("collarPresets"), n => n.Module("collar")),
            new("Default collar per Owner", "The collar each Owner's plain \"collar lock\" and your pairing put on.", S("collarDefaults"), n => n.Module("collar")),
        ],
        ["follow"] =
        [
            Help("follow", "Your leash."),
            new("Fixed words", "The leash and unleash words your Owner uses.", S("leashFixed"), n => n.Module("follow")),
            new("Leash length", "The longest leash you'll accept. A longer one is shortened to this.", S("leashLimit"), n => n.Module("follow")),
            new("Attached moodle", "A status shown while you're leashed.", S("leashMoodle"), n => n.Module("follow")),
            new("Leash line", "How the leash looks on your screen. Hiding it doesn't release the leash.", S("leashAppearance"), n => n.Module("follow")),
        ],
        ["cage"] =
        [
            Help("cage", "Your cage. It only works while the Cage permission is on."),
            new("Your cage", "Where your Owner caged you and for how long. While it's closed you can't leave or change your permissions. Panic always opens it.", S("cageSub"), n => n.Module("cage")),
        ],
        ["reactions"] = OwnerTours["reactions"],
        ["achievements"] = OwnerTours["achievements"],
        ["lookingforpair"] = OwnerTours["lookingforpair"],
        ["games"] = OwnerTours["games"],
        ["rulebook"] =
        [
            Help("rulebook", "Rules your Owner wrote for you. Nothing runs until you accept, and only they can change a rule after that."),
            new("New version", "When your Owner publishes, review what changed here and accept or decline it. Your Owner is told which, with your reason if you give one. The Rulebook tile is marked until you look.", S("rbSubPending"), n => n.Module("rulebook"), "Shown when a new version arrives."),
            new("Oaths offered", "Each oath needs its own yes. Read what keeping and breaking it does first.", S("rbSubOffers"), n => n.Module("rulebook"), "Shown when an oath is offered."),
            new("Today", "What's due now, what's about to break, and what you've already done today, with your points.", S("rbSubToday"), n => n.Module("rulebook"), "Shown once you've accepted a rulebook."),
            new("Your ladder", "Where you are on your Owner's ladder of restraints, and what moves it.", S("rbSubLadder"), n => n.Module("rulebook"), "Shown once you've accepted a rulebook with a ladder."),
            new("Points", "How you earn and lose points, what you can buy with them, and the milestones ahead.", S("rbSubPoints"), n => n.Module("rulebook"), "Shown once you've accepted a rulebook."),
            new("Your oaths", "Oaths you swore, how far along they are, and how long they have left. Keeping one pays out when it ends.", S("rbSubOpen"), n => n.Module("rulebook"), "Under \"Your oaths, all rules, the shop and activity\", once you've accepted a rulebook."),
            new("Card draws", "The cards you drew recently.", S("rbSubLedger"), n => n.Module("rulebook"), "Under \"Your oaths, all rules, the shop and activity\", once you've drawn a card."),
            new("Shop", "Spend your points on what your Owner put up for sale. Only you can buy.", S("rbSubShop"), n => n.Module("rulebook"), "Under \"Your oaths, all rules, the shop and activity\", when your Owner's rulebook has a shop."),
            new("Rules", "Every rule you accepted, laid out line by line. Only your Owner can change or remove one; your safeword pauses them all.", S("rbSubRules"), n => n.Module("rulebook"), "Shown once you've accepted a rulebook."),
            new("Activity", "Everything the rulebook did, newest first.", S("rbSubActivity"), n => n.Module("rulebook"), "Shown once you've accepted a rulebook."),
        ],
        ["sync"] =
        [
            Help("sync", "Share what you've allowed with your Owner, so it appears in their modules."),
            new("Cloud catalog sync", "Your catalog reaches your Owner by itself, end-to-end encrypted.", S("subRelayInfo"), n => n.Module("sync")),
            new("Scan", "Find your designs, animations, restraints and moodles. Scan all refreshes everything.", S("subScan"), n => n.Module("sync")),
            new("Not shared", "What never leaves your PC.", S("subShareLimits"), n => n.Module("sync")),
            new("Offline / manual export", "Export a file instead, if you'd rather hand it over yourself.", S("subExport"), n => n.Module("sync")),
        ],
        ["chat"] =
        [
            new("Chat", "Talk with your partner here, across worlds and data centers where /tell can't reach. Messages are end-to-end encrypted.\n\nThe ? button up here starts this tour again any time.", TutorialAnchors.ChatHelp, n => n.Chat()),
            new("Your partners", "With more than one partner, each one has an avatar here; a red badge counts unread messages. If you're both Owner and Sub of the same person, that's one chat.", TutorialAnchors.ChatPartners, n => n.Chat(), "With a single partner there's nothing to switch between, so this rail is hidden."),
            new("This conversation", "Who you're talking to. The bin clears this conversation from your computer only - your partner keeps their copy.", TutorialAnchors.ChatHeader, n => n.Chat(), "Pair with someone first to start a conversation."),
            new("Messages", "Yours are on the right. In each one's corner: a clock while sending, one tick while it waits on the relay for your partner to come online (up to 7 days), two ticks once delivered. Right-click a message to copy it.", TutorialAnchors.ChatMessages, n => n.Chat(), "Pair with someone first to start a conversation."),
            new("Pictures", "The paperclip sends a picture: a PNG or JPEG from your computer, or a snapshot of the game screen. Whatever you've typed goes with it as a caption. Click a picture to see it full size.", TutorialAnchors.ChatAttach, n => n.Chat(), "Shown while you're paired."),
            new("Writing", "Type and press Enter to send. A gagged Sub's messages come out gagged, just like their game chat.", TutorialAnchors.ChatInput, n => n.Chat(), "Shown while you're paired."),
            new("New message sound", "Pick the sound that plays for a new message, or turn it off, in Settings.", S("chatCard"), n => n.Settings(SettingsTab.Identity)),
        ],
        ["favorites"] =
        [
            new("Favorites", "Favorites are an Owner feature: an Owner stars commands in each module and sends them from here and from the Quick Access entry.", TutorialAnchors.FavoritesHelp, n => n.Favorites()),
        ],
    };
}
