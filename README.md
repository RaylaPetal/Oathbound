<div align="center">

# ⛓️ Oathbound

**A consent-based Owner & Sub roleplay plugin for FINAL FANTASY XIV**

Titles · Outfits · Animations · Moodles · Restraints · Leash · Collar · Toys

[![Latest release](https://img.shields.io/github/v/release/RaylaPetal/Oathbound?label=release&color=8a5cf6)](https://github.com/RaylaPetal/Oathbound/releases/latest)
![Dalamud API](https://img.shields.io/badge/Dalamud%20API-15-6c63ff)
![Consent first](https://img.shields.io/badge/consent-first-e05d8c)
[![Discord](https://img.shields.io/badge/Discord-join%20us-5865F2?logo=discord&logoColor=white)](https://discord.gg/87eMbV4FU9)

**[Join the Oathbound Discord](https://discord.gg/87eMbV4FU9)** for updates and help.

</div>

---

## 💜 What is Oathbound?

Oathbound lets two players share an Owner/Sub dynamic in game. The **Owner** sends commands to their
**Sub**: put on this outfit, wear this title, play this animation, follow me. The Sub's own plugin
applies them to the Sub's own character.

Everything is built around **consent**. Nothing can happen to a Sub unless their own plugin is running,
they've paired with that Owner, and they've turned on that kind of command. The Sub can always stop
everything instantly with their safeword.

> [!NOTE]
> Commands travel between your two plugins through Oathbound's relay, end-to-end encrypted, and never as
> game chat - nobody else sees them, in-game or on the relay. Both of you need a version with this (0.3 or
> newer). Changes to your look are applied through your own Glamourer and Penumbra, so anyone who sees your
> synced appearance (Snowcloak, Lightless, or a similar sync tool) sees them too.
>
> Each command shows as a short **[Oathbound]** line in your own chat: what was sent and whether it reached
> your partner, or what was applied and why not.

---

## ✨ Features

| | Feature | What it does |
|:-:|---|---|
| 🏷️ | **Title** | Give your Sub a title (with prefix/suffix and color) through Honorific. It stays locked - their own titles can't replace it, and it comes back after a relog - until you clear it, or for a time you set. |
| 👗 | **Outfit** | Dress your Sub in one of their Glamourer designs, locked in place or free to change. Lock it for a set time and it comes off by itself when the time is up. Or strip their gear one piece at a time (head, body, hands, legs, feet, earrings, necklace, bracelets, each ring): a stripped piece stays off until you dress that slot again, unlock or revert their outfit, or they panic or unpair. |
| 🎭 | **Animation** | Play emotes and poses from your Sub's Penumbra animation mods. Your Sub is held in the pose until you press **Stop animation**. |
| 😊 | **Moodles** | Add or clear status icons from your Sub's Moodles, or write your own - title, description, icon and duration - and put it on them without them making it first. Your own moodles work in rulebooks and Custom Triggers too. A moodle you put on stays locked - put back if it's taken off - until you remove it, or for a time you set. While the Sub is collared, leashed, caged, restrained, gagged or blindfolded, Oathbound shows its own moodle for it, unless one of you picked a different one; the Sub can turn these off in Settings. |
| ⛓️ | **Restraints** | Put gear on your Sub that comes with rules - forced pose, walk only, blocked actions, gagged chat, a blindfold, or arm/leg/full-body cuffs held in an animation. Or send rules on their own, with no gear: forced pose, walk only, blocked actions, gagged, blindfolded, or arm/leg/full-body cuffs drawn on their wrists and ankles with chains between them (gear restraints can draw them too, rule by rule). One restraint per gear slot, as many as you like on different slots, and taking one off puts back exactly what your Sub wore in that slot. Each restraint has its own lock: until you unlock it, or a timer after which it comes off by itself, and they stay on through a relog. Give a lock a **key** - a password your Sub can type to unlock it (you're told if they do). A gag can be Light, Medium or Heavy, turning your Sub's chat into muffled gag speech, mixed with any gag sounds your Sub picked for themselves, and you can let your Sub **struggle** against a lock - Easy, Medium or Hard - for a chance to get free (you're told if they do). A blindfold darkens the game world on your Sub's own screen - Full, Heavy, or Light with a small clear circle around them - while their chat and hotbars stay visible. Mod restraints can have a picture - a file of your choosing, or a snapshot you frame on the game screen. A mod with many pieces, like a gag pack, can be a single restraint: set its item to **Chosen when sending** and pick the piece each time you send it, by the name the mod itself gives it. Your Sub's client only accepts items the shared mod offers, so a piece they switch off in Penumbra stops being offered. |
| 🔗 | **Follow / Leash** | Put your Sub on a leash of the length you choose. They move freely inside it, can't walk past its end, and get pulled along when you walk farther away. It stays on until you unleash them: when you teleport or change area your Sub is brought along to you, and anywhere they can't follow (your house, an inn room, a duty) it just pauses until you're together again. When you mount, your Sub rides pillion behind you (in a party, on a multi-seat mount) or mounts up and rides or flies with you. A chain runs from them to a handle in your hand, slack or taut (or a plain line, if you prefer - pick the style in the module). Your hand closes around the handle while you hold it, your other arm reaches to clip the leash on when you're standing close, and your Sub leans a little when it pulls taut. These are only how the two of you are drawn on your screen and theirs - nobody is moved or turned - and **Closed hand on the leash**, **Reach to clip the leash on** and **Lean when the leash pulls** in the module turn each off. It hangs and swings like a real one, settling when you stop, resting on the ground and following stairs and slopes, with only as much slack as the distance needs - the rest stays in your hand. Each link is shaded as it turns toward the light, with a soft shadow on the ground up close. With Penumbra installed you can turn on **3D leash (experimental)** in the module to see the leashes nearest you as a 3D model instead, with a leather strap, a ring and a clip - only on your screen. Pick the leash for each Sub in the module - Chain (from the collar), Nipple chain, Plug or Handcuffs, plus the metal and handle colours - and Leash puts on the one checked, on both your screen and theirs (if they're already leashed, **Put this one on now** swaps it without taking the leash off; turn on **Ask every time** to choose in a **Which leash?** window at each leash instead). Your Sub's Follow / Leash permission covers every type; a Sub on an older version gets the plain chain. **Tie off here** ties a leashed Sub to a hitching post where you stand, with the leash's length as rope, and **Untie** lets the leash pick them up again; a post is a cage, so it needs their Cage permission and holds them the same way. Bind a **Leash hotkey** in the module to leash the Sub selected at the top without opening anything: in **Press** mode one press leashes and the next unleashes, in **Hold** mode they're leashed only while you hold the key. It sends the same leash as the button, with the leash you last chose for them, ignores the key while you're typing, and the game still sees the key too. |
| 🏷️ | **Status icons** | Small gagged, restrained and leashed icons next to your Sub's name. |
| 🔒 | **Collar** | A collar piece, a left-hand ring, or both, that go on and lock together when you pair, as a visible sign of your bond. It can carry dyes and a Moodle too. A Sub can make several named collars and choose which Owners may use each, so every Owner has their own; each Owner picks one of theirs when they lock it. If it ever comes off without you unlocking it, you see a red warning in your header - even if it happened while you were offline. |
| 📳 | **Toy Control** | Control your Sub's connected toys through Intiface Central, plus optional triggers (low health, taking damage, being restrained, spells or emotes used on them). |
| 💫 | **Reactions** | Make your own character react when someone uses an emote on you or says a phrase after your trigger word: play a gesture, put on an item, turn on a mod, apply a moodle, put on one of your own restraints or reply in chat. A restraint goes on with its gear and all its restrictions, unlocked: it stays on until you take it off or use your safeword, and it needs the automation acknowledgement in Settings. Works for both roles, and only for the people you're paired with unless you allow anyone. |
| 📖 | **Rulebook** | Rules that keep running while the Owner is away. **Oaths** the Sub swears to: daily rituals (greet the Owner with a gesture, message them, check in), manners (say goodnight before logging off, call the Owner by a title, a forbidden word, staying quiet in public), places and a curfew, or duty oaths (no deaths, no wipes, a time limit), with something for keeping and something for breaking each one. A **deck** of reward and punishment cards: bad things draw a punishment, a kept oath draws a reward, or the Owner draws one by hand. **Place** rules for entering or leaving a city, a house or a duty. **Presence** rules for when the Owner comes near. And a **ledger** score with thresholds. Daily rituals can score the ledger each time they're done or missed, and are judged as kept or broken when the oath ends. More oaths: complete a number of duties, play only certain jobs, keep on the outfit you put on them, stay at your side, and ask before logging off. An oath can allow a few strikes before it breaks, pay a streak bonus, and start again by itself or be offered again when it ends. A **schedule** runs something at a time of day or at login, and a **shop** lets the Sub spend ledger points on a reward card or something you set. An **escalation ladder** of up to five restraint stages tightens and loosens a stage at a time - from any outcome, from failed struggles, by itself over time, or from your own buttons - and each stage can be struggled double or nothing: escape and it loosens, fail and it tightens. Every reward or punishment that puts on a title, outfit, moodle or restraint lasts as long as you choose, locked until it comes off by itself or you end it. The Sub accepts every version and every oath before anything runs; after that only the Owner can change or remove a rule, and the Owner sees what happened. Building one is guided: start from a template (Gentle, Strict or Point economy), add rules with a step-by-step **+ Add rule**, and see every rule as a plain sentence, with where points come from and go on one page. |
| ⚡ | **Custom Triggers** | Bundle several actions behind one word: a title, an outfit and an animation all at once. |
| 🐾 | **Cage** | Save a cage where you stand - a spot in the world, a housing ward, or inside one specific house - free to move in a square or rectangle you size, or pinned in place. Send it for a set time or until you open it. If your Sub is there it closes now and takes them to the spot - mounting and flying up when it's somewhere they can't walk to, like a rooftop; if not, it waits for them to arrive, or **Bring & lock** travels them there (with their Teleport permission). While caged they can't leave or change their permissions, and whatever they allow applies - even while they're away from the keyboard. Its edge is drawn on the ground with corner posts, and you see when it closes. |
| 🎲 | **Games** | Play Deathroll, High Roll, Higher or Lower, Twenty-One or Truth or Dare with your partner, rolling with the game's own `/random`, or `/dice` in party chat. Either of you can lose: a lost round takes a piece of your own clothing off, gives you a forfeit the winner picks, or both - whatever you agreed to when the game started. A game ends when someone runs out of clothes, after a set number of lost rounds, or when you quit. An Owner's dares and forfeits can carry a command (a gag, cuffs, an outfit...), which still only applies within the Sub's permissions. Everything comes back when the game ends. |
| 🧭 | **Teleport** | Bring your Sub to your side with one click, from anywhere outdoors: they change world, teleport (or travel to your housing ward), then walk, ride or fly right up to you. |
| ↩️ | **Revert all** | One button in the Owner's header takes off everything you put on; gear goes back to what your Sub was wearing before. The collar and your pairing stay. |
| 💬 | **Chat** | Talk with your partner in Oathbound's own 1:1 chat - across worlds and data centers, where `/tell` can't reach. If they're offline, your message waits for them (up to 7 days) and you see when it's delivered. Send pictures too - from a file or a snapshot of the game screen. It's end-to-end encrypted, and a gagged Sub's messages come out gagged. |
| 💞 | **Looking for pair** | Not paired yet? Make a profile - a display name, pronouns, race, gender, whether you're an Owner, Sub or Switch and what you're looking for, an optional data center, a bio and an optional picture - and browse everyone else's. Public profiles are listed; a private one is seen only by people you give its code to. Like the ones you're interested in: nobody is told who liked them, but when two people like each other it's a **match** and you can chat, end-to-end encrypted. Your character stays private until you share it in the chat, and when you're ready you can send a pairing invite from there. Unmatch or block anyone, any time. For adults (18+) only. |
| ⭐ | **Favorites & Sub Control** | Star the commands you use most, open them from the server info bar, or see every command in one panel. |
| ☁️ | **Automatic sync** | The Sub's list of outfits, animations, moodles and restraints reaches the Owner by itself, end-to-end encrypted. |
| 🏆 | **Achievements** | About sixty milestones for Owners and Subs - your first leash, an hour in a cage, a month collared, a thousand commands - with Bronze, Silver and Gold tiers and a few secrets. A popup and a sound mark each one. They're private: kept on your own computer and never sent to anyone, your partner included. |
| 👥 | **Multiple pairings** | Own several Subs, belong to an Owner, or both at the same time. |

---

## 🤝 How it works

### 1. Pair up
Open **Settings** (`/obsettings`) and press **Create pairing code**. Give the code to your partner
any way you like: Discord, `/say`, in person. They enter it in their own Settings, see who it's from, and
press **Accept**. The next time you're online you'll be asked to **Confirm** that it's really them, and
you're paired. You don't have to be online at the same time, and no tells are sent. A code works once and
lasts 7 days. Both of you need Oathbound 0.3 or newer: a code from an older version is refused, with a note
to ask them to update.

**Partner on an older version?** Commands don't reach them until they update. Their pairing shows **Needs to
update Oathbound**, and anything their old plugin sends you is ignored, with one note saying so. The **Ask them
to update** button sends them a single tell asking them to update - only when you press it.

**Playing more than one character?** You pair once, as a person, not once per character. The first time you
log into another character, Oathbound asks whether to **Link** it to your pairings (or **Not now**, or **Never for
this character**). A linked character counts as you: commands and notices find you on whichever one you're
playing, and the Owner's plugin follows the Sub to the character they're on. A Sub's new characters are accepted
by the Owner's plugin automatically. An Owner's new character can't
send the Sub anything until the Sub **Confirms** it. Everything Oathbound applies to a Sub - collar, restraints,
cage, locks - follows them to every character, linked or not. Manage linked characters in **Settings >
Characters**. If you're already paired with someone, link the character instead of pairing again.

**Your recovery code.** After your first pairing, Oathbound shows you a recovery code. Keep it somewhere
safe. If you reinstall the plugin or move to a new PC, enter it in **Settings > Recovery code > Restore** and
your pairings come back. Your partners don't need to do anything. Without the code, a lost install can't
be restored and you'd pair again.

### 2. The Sub sets up what they'll allow
In the main window (`/ob`), the Sub picks their designs, animations, moodles, restraints and collar,
and gives them short words (aliases). In **Settings > Permissions**, the Sub turns each kind of command on or off.
A command in a category that's switched off is simply ignored.

### 3. The Owner commands
The Owner's view shows ready-made **Quick Commands** built from the Sub's shared setup. Each one has a
**Send** button, and one click sends one command. The Sub has to be online for it to reach them: a command sent
while they're logged off is dropped, and your chat says so. The Sub's list reaches the Owner automatically, and the
Sync tab shows whether it's up to date.

---

## 🛡️ Consent & safety

- **Your leash and status are visible to the people you sync with.** With SimpleHeels installed, Oathbound puts a
  small tag on your own character saying whether you're gagged, restrained or leashed (with the leash length, its type and colours, and a
  scrambled form of your Owner's name), and your sync plugin carries it to the players you're synced with. Those
  who also run Oathbound see your status icons, and your leash line when your Owner is nearby. It's always on and
  there's no setting for it: the only way not to share is not to run SimpleHeels. It never carries text, names in
  the clear, or anything that can make another player's game do something, and it clears at once when you unleash,
  use your safeword or unpair. A Nipple chain or Plug leash is shared as a plain chain unless you turn on **Show
  intimate leashes to others** in the Follow / Leash module.
- **Nothing without the Sub's plugin.** No one can change your character from outside your own game. If
  you uninstall or disable the plugin, all of it stops.
- **Permissions per category.** Titles, outfits, animations, moodles, restraints, leash, collar, toys,
  teleport, cage and custom chat each have their own switch, and you can change them at any time (except while caged).
  Moodles your Owner writes themselves need one more switch under Moodles, **Allow moodles my Owner writes**,
  because the text is theirs and other players can see moodles through sync tools. Moodles itself must also let
  other plugins apply moodles and allow your Owner (friends, party members or everyone) in its own settings.
- **Extra steps for the heavier features.** Animations, leash, restraints and teleport need an extra
  acknowledgement before you can turn them on, and custom chat messages and toy control each need their
  own.
- **Your safeword.** `/obpanic` instantly removes everything that's been applied to you:
  outfit, title, moodles, restraints, leash, animations and toys. Your collar is the one thing it leaves
  on: a locked collar (and its moodle) comes off only when the Owner who collared you sends **Collar
  unlock**, or when that pairing ends. Your plugin also lets each of your Owners know you used your safeword, and
  nothing more: a short notice through the relay so an Owner who's online knows at once, and a note on the relay
  for one who's offline, which their plugin reads when they next log in. You can also bind it to a hotkey. If you set a safeword, type it after the command (`/obpanic red`); if you don't,
  the plain command always works. Panic doesn't end your pairing. Unpairing is a separate action in Settings, and it reaches your
  partner even if they're offline: their pairing ends within seconds if they're online, or the next time they log
  in, however long that takes.
- **Only the two of you see the icons, the leash line, drawn cuffs and cage bounds.** They're drawn by your own clients - nobody
  else sees them, and drawing them sends nothing. The Owner's hand closed on the leash, their reach to clip it on and the
  Sub's lean into a taut leash are the same: poses drawn only on screens that draw that leash, with nothing about either character changed for anyone else. The Sub's own view is exact; the Owner's is an estimate
  built from the commands they sent that the Sub's plugin didn't refuse: the Sub's plugin answers each command
  with an apply receipt (see below), so a refused command never shows, and one it didn't answer in time shows as
  "sent, not confirmed". With a Sub on a version without receipts, the estimate also can't see refused commands. The
  leash is the exception: when it comes off on the Sub's side, the
  Sub's plugin tells the Owner's. So is the collar: while one is locked, the Sub's plugin tells the relay whether
  it's really on, and the Owner is warned if it comes off. For everything else the estimate can't see a panic or the Sub's own
  releases (Sub Control has a **Clear estimate** button for that). Your Owner picks the leash's type and colours; how
  bright it is, its style (or hiding it) is set in the Follow / Leash module, and the drawn cuffs' look in the Restraints module.
  The leash, drawn cuffs and cage bounds stay under the game's windows and hotbars unless you turn on **Draw over game
  windows** there. If drawn nipple clamps don't sit right on a body, **Nipple clamps** there moves them out, up or down,
  and apart; it only changes what you see.
- **Rulebooks run only after you say yes.** A rulebook your Owner writes reaches you encrypted, and nothing in
  it runs until you accept that version; each new oath needs its own yes too. Accepting a version that changes
  or removes an oath you already swore switches that oath to the new terms or ends it, and the review tells you
  first. Your Owner can also send a version that starts over, which clears your oaths, ledger and history only
  once you accept it. Accepting is your consent to every rule in that version: after that you can't switch single rules
  off, only your Owner can change or remove them. It needs its own permission and acknowledgement,
  every consequence still needs the permission for its category, and a rulebook can never teleport you or
  touch your collar. A recurring oath starts again (or is offered again) after each run, and swearing to it is
  your consent to that too; you can stop it renewing at any time, and the current run still counts. Only you can
  buy from your Owner's shop - no command or rule ever spends your points. Only a presence rule can leash you, take the leash off, or send your Owner a
  message through Oathbound, and leashing only with your Follow permission on. Your safeword pauses all rulebooks and voids open oaths until you
  resume. A ladder's restraint comes off with your safeword too: the ladder remembers its stage, and puts that
  stage's restraint back on only once you resume.
- **A cage closes your own escapes - only the ones you allowed it to.** It needs its own permission and
  acknowledgement. While you're caged you can't leave, change any permission or acknowledgement, struggle, use a
  restraint key, take a restraint off, run commands on yourself or stop what your Owner does. It never turns on
  a category you had off: only what you already allow applies. A cage still waiting for you to arrive changes
  nothing yet, and turning the Cage permission off calls it off. Only the Owner who caged you can open it early,
  but **your safeword always opens it**, and so does unpairing.
- **Games are agreed to one at a time.** A game starts only when the invited person accepts it on their own
  client, and accepting agrees to its loss rule for that game only. A strip loss is applied by the loser's own
  plugin to the loser's own character - never by the other person - and skips anything held by a restraint, a lock
  or the collar. Quitting, 15 minutes without a move, unpairing, logging out or **your safeword** ends the game and
  puts every piece back.
- **Only characters you confirmed can command you.** When your Owner links another of their characters, its
  commands are ignored until you confirm it, and you can remove it again at any time in **Settings > Characters**
  (even while caged - it releases nothing). Your Owner can't see which of your characters you're on unless you've
  linked it, and logging into a character you haven't linked tells them nothing.

---

## 📦 Requirements

**Oathbound itself:** [XIVLauncher](https://goatcorp.github.io/) with Dalamud.

**Other plugins it works with:**

| Plugin | Needed for | Who needs it |
|---|---|---|
| **Glamourer** | Outfits, restraint gear, collar | Sub · **required** |
| **Penumbra** | Animations, mod-based restraints; the optional 3D leash | Sub · **required** (anyone, for the 3D leash) |
| **Honorific** | Titles | Sub · for titles |
| **Moodles** | Status icons | Sub · optional |
| **Customize+** | Profile changes while gagged | Sub · optional |
| **Lifestream** | Teleport (world change, aetheryte and housing-ward travel) | Sub · for teleport |
| **vnavmesh** | Teleport (walking, riding or flying to the Owner) | Sub · for teleport |
| **Intiface Central** *(desktop app)* | Toy control | Sub · for toys |
| **A sync plugin** (Lightless, PlayerSync or Snowcloak - any one) | Letting other players see your changes | Sub · recommended |
| **SimpleHeels** | Sharing your leash and status icons with Oathbound players you're synced with, and seeing theirs | Anyone · optional |

> [!TIP]
> The Owner doesn't need any of these to send commands, Teleport included. Sending only needs Oathbound
> itself. **Settings** shows which of these Oathbound can see (green) or not (red) at the top of every
> tab (except the sync plugin, which Oathbound doesn't need to work), and the main window disables a
> Sub's module when the plugin it needs isn't detected.

---

## 🚀 Installation

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add:
   ```
   https://raw.githubusercontent.com/RaylaPetal/Oathbound/master/repo.json
   ```
3. Tick the checkbox next to it, then press **Save**.
4. Type `/xlplugins`, search for **Oathbound**, and install it.

A guided tour walks you through the rest the first time you open the plugin, highlighting each part as it goes.
Every module also has its own tour behind the **?** in its title bar, and you can rerun the overview from Settings.

---

## ⌨️ Commands

| Command | What it does |
|---|---|
| `/ob` | Open the main window |
| `/obsettings` | Open Settings (pairing, role, safeword) |
| `/obpanic [safeword]` | Your safeword: remove everything applied to you, right now |

The long names (`/oathbound`, `/oathboundsettings`, `/oathboundpanic`) still work, so existing macros and keybinds
keep working. The old `/collar` commands are gone - update any macro that still uses them.

---

## ⚠️ Please read: automation & game rules

Most of what Oathbound does only changes how your own character looks on your screen. A few features go
further, and you should decide for yourself before turning them on:

- **Animations** make your character perform emotes and poses, and hold you in place while they play. A
  one-off emote (like a wave or a bow) lets you go as soon as it finishes. A looping emote or a pose holds you
  until your Owner stops the animation or sends revert all, or you use your safeword. Stopping a looping emote
  makes your character take one tiny step, because moving is the only way the game ends one. Your Owner can
  also send an animation with a set time: it holds you for exactly that long, then stops by itself. A greeting
  oath's **Perform** button plays its gesture or modded animation at your Owner and holds you the same way.
- **Leash and some restraint rules** hold your movement or block your actions while they're active.
  When your Owner walks farther away than the leash length, the leash steers your character after them
  (or uses the game's own follow if that gets stuck), with your own movement ignored until you're back in range.
  If you're stuck running in place for 5 seconds, the leash goes slack: you get your own movement back to
  walk around whatever caught you, and it tightens again once you're back within its length (or tries
  pulling again after 15 seconds).
  If your Owner teleports or changes area while you're leashed, their plugin automatically tells yours where
  they went, and (if you've allowed **Teleport**) your character travels to them the same way Teleport does.
  If you haven't, or they go somewhere you can't follow (a house, an inn room, a duty), the leash pauses
  instead: you get full control back, and it picks up again as soon as you're in the same place. A trip you
  couldn't take (in combat or a duty, for example) is tried again on your next area change or once combat
  ends; one you stopped yourself isn't. Only your Owner's unleash, your safeword, or unpairing ends the leash.
  When your Owner mounts, the leash also mounts you: it rides pillion behind them if you're in their party
  and their mount has a free seat, otherwise it summons a mount with Mount Roulette, takes off and lands with
  them, and dismounts when they do. That needs the automation acknowledgement. If you hop off yourself, it
  leaves you on foot until your Owner mounts again, and ending the leash never drops you out of the air.
- **3D leash (experimental)**, off until you turn it on, makes a client-only object for each of the (at most
  four) leashes nearest you, shows a model Oathbound generates on it through a Penumbra temporary collection, and
  moves the model's bones along the leash every frame. It exists only on your own screen: nothing is sent, no
  character is changed, and it's removed when the leash ends, on your safeword, when you change area or when you turn
  it off. When Penumbra won't give that object its own files, they go to every Zazel minion on your screen instead,
  so while it's on, someone else's Zazel near you can show as a leash too (again only on your screen), and every 3D
  leash shares one look. If anything goes wrong it turns itself off for the session and the
  leash is drawn as a line again.
- **Teleport** moves your character for you: it changes world, teleports, and then walks, rides or
  flies your character across the open world or a housing ward to your Owner, with your own movement
  locked until you arrive. Walking a character around automatically looks more like a bot than anything
  else here, so only turn it on if you're comfortable with that. If it gets stuck, press **Stop teleport**
  in the header (or use your safeword). It doesn't work from inside a house or apartment.
- **Cage** moves your character for you, including while you're away from the keyboard: when it closes it
  takes you to its spot (with vnavmesh), and takes you back in if you end up outside it or below it. When the spot
  is far or can't be walked to, it mounts you, flies you there where flying is allowed, lands and dismounts you; if
  it can't be reached at all, the cage moves to where you stand. If your Owner uses
  **Bring & lock** and you've allowed **Teleport**, your character also travels to the cage by itself the way
  Teleport does; for a cage inside a house it also opens the door and takes you in. While caged, Teleport,
  Return, mounting (except the cage's own mount on the way in) and using aetherytes or house doors are blocked,
  and you're kept inside its bounds (or held still if it's pinned). Logging out doesn't free you: the cage waits and closes again when you're next there.
  A **hitching post** your Owner ties you to is a cage too, with the same lockdown and the same ways out: it keeps you
  within a circle around the post, as long as the leash it was tied with (never longer than your own leash limit).
  Your client tells the relay only whether you're caged or it's waiting, and when it ends - never where.
  Your safeword always opens it.
- **Gagged** changes chat messages you type into muffled text before they're sent - every word at Heavy,
  muffled words that keep their first letter and length at Medium, and about one longer word in three at Light.
- **Custom chat messages** in a Custom Trigger send text you wrote yourself, on the channel you chose.
- **Rulebook** consequences happen on their own when something in your game matches a rule you accepted:
  breaking or keeping an oath, a wipe, dying, entering or leaving a place, your Owner coming near, a card
  being drawn or the ledger crossing a threshold. Each one runs the same commands your Owner could send you
  (title, outfit, animation, moodle, restraint, toy, revert all), never teleport or the collar. A **ladder** moving
  takes its old stage's restraint off and puts the next one on the same way, still behind your Restraints permission. A **presence**
  rule can also leash you to your Owner when they arrive (your client then sends them a short `collarleash on`
  notice so the leash follows them across areas), take it off when they leave, and **send your Owner a message**
  they wrote, by itself, when they arrive or leave. The message goes only to your Owner, through Oathbound, and
  shows in their chat as an [Oathbound] line - never as game chat. Leashing needs your Follow permission; with it
  off, that part is skipped.
  A **schedule** rule runs at the time of day your Owner set, or each time you log in. Anything other than toys
  and moodles waits until you're out of combat and cutscenes, and each rule has a cooldown of at least a minute.
- **Games** roll only when you press Roll (or type the roll yourself), and both plugins count rolls straight from
  the game's own roll lines. While a game runs, your plugin tells the other player in a short `collargame` notice which
  piece came off when you lose a strip round, and when the game ends on your side (quit, idle, panic, logging out). Your moves, prompts and
  forfeits are sent only when you press their buttons.
- **Reactions** act on their own when someone uses an emote on you or says your trigger phrase. A
  reaction with a chat message **replies automatically**, in whatever channel you wrote it for, at most
  once every 10 seconds per reaction. That's the kind of automation plugin rules frown on most, so only
  add a chat reply if you're comfortable with it.
  A reaction with a restraint puts its restrictions on you automatically too - a held pose, cuffs, a movement
  rule - exactly as if you'd put it on yourself.

Oathbound sends no game chat on its own. Commands and notices between paired players go through Oathbound's
relay, not as tells, so nothing in your chat log or anyone else's comes from them. The only chat it ever sends is
a game roll when you press Roll, a Reactions chat reply you set up yourself, a Custom Trigger's chat line (with
your Custom chat messages permission), the muffled version of a line you type while Gagged, and the **Ask them to
update** tell when you press that button for a partner on an older version.

Every command the Owner sends is one deliberate click, with one exception: while a Sub is leashed, the Owner's
plugin sends that Sub one "leash travel" command on its own each time the Owner changes area, so the Sub can
follow. The Sub's plugin sends these notices to the Owner on its own, through the relay:

- **leash off** (`collarleash off`) when the Sub's leash comes off on their side (their safeword, or a leash
  their plugin couldn't put on), so the Owner's plugin stops treating them as leashed; also once in reply to a
  "leash travel" that reaches a Sub who isn't leashed;
- **leash paused** (`collarleash paused`) with only a reason code, when a "leash travel" can't bring the Sub over
  (missing Lifestream or vnavmesh, busy, caged, the journey failed or the Sub stopped it), at most once per reason
  while the leash stays paused, and **teleport failed** (`collarleash tpfail`) when an Owner's Teleport doesn't
  reach them;
- **leash on** (`collarleash on`) and the Owner's own written message, from an accepted presence rule;
- **struggled free** / **key used** (`collarstruggle free` / `collarstruggle key`) naming the restraint, when the
  Sub escapes a lock or opens it with its key - failed tries and wrong keys send nothing;
- **safeword** (`collarsafeword panic`), to each of the Sub's Owners when they use their safeword. It only says
  that it happened, at most once a minute, and is always on;
- **apply receipt** (`collarreceipt`) for each command from the Owner whose plugin asks for one: whether the command
  applied or was refused, and for a refusal one reason code from a fixed list (a permission is off, no such alias or
  command, sent from a character you haven't confirmed, your cage holds you, a plugin it needs isn't available, your
  version can't read it, it failed, or other). It names the command only by its number in the encrypted stream -
  never its text, an alias, a setting or anything else about your setup. Receipts for commands that arrive close
  together go out as one notice, at most about once a second. It's always on, and goes only to that Owner through
  the relay, never as game chat; your rulebook's own consequences never send one;
- **rulebook or oath decision** (`collardecision`) when you press Accept or Decline on a rulebook version, or I swear
  or Decline on an oath offer: it carries only accepted or declined, the version number or the oath's id, and for a
  declined version the short reason you typed, if any. It's sent only on your own click - never for an offer that
  expired or a version refused automatically - and isn't sent again if your Owner was offline: your activity report
  tells them later;
- during a game, the piece and game-ended `collargame` notices described under Games.

Panic, the Owner's own revert all, and unpairing send no leash notice. An Owner's **Grant leave** button (for an
"ask before logging off" oath) sends one notice, only when they press it. This version never asks for a Sub's
catalog with a notice: the catalog reaches the Owner through the encrypted mailbox by itself, and when an Owner on an
older version asks for it, the Sub's plugin answers only by putting the catalog in the mailbox again. The shared leash and status tag (see
Consent & safety) isn't chat or relay traffic at all: it travels with your character through SimpleHeels and your
sync plugin.

A Teleport command carries the Owner's world, zone, housing ward (if any) and position, so the Sub's
plugin knows where to go. Like every command, it's encrypted for your paired Sub and goes only to them. A cage
command likewise carries where the cage is.

Commands, notices, chat, pairing, catalog sync, rulebooks and the collar warning go through a small Oathbound relay
service. While you're logged in, your plugin keeps one connection to it open, proven with your
install's own key - paired or not, since that connection is also what counts you as online. Every command and notice is end-to-end encrypted for your pairing, and so are your catalog,
the Owner's rulebook and the Sub's rulebook activity report: the relay never sees their contents or your
character's name. It does see which anonymous pairing a message belongs to, when it was sent and how big it is,
and it holds a message for at most two minutes if your partner's connection just dropped. Chat messages are
end-to-end encrypted the same way, with their own key. One for a partner who's offline waits on the relay, still
encrypted, for up to 7 days (at most 200 from you at a time), and is deleted once it's delivered, after 7 days, or
when the pairing ends. A picture you send is encrypted with its own key, which only travels inside the encrypted chat message; the relay stores the
encrypted picture for up to 7 days (or until the pairing ends) so your partner can fetch it. Your chat history, and
the pictures in it, are kept only on your own computer, in Oathbound's configuration folder, as
plain files like the rest of its settings; it isn't in your recovery backup. If the relay is down,
commands can't reach your partner, but your safeword, unpairing and everything already applied keep working. A Sub's restraint pictures go to their Owner the same way, as
separately encrypted small copies: the relay keeps one only while that Sub's catalog still uses it, and only sees how
many there are, their sizes and when they change - never the pictures or which restraint they belong to. While a Sub has a rulebook, their plugin uploads that
encrypted activity report by itself, at most every 10 minutes and only when something changed. The main window's header shows how many
installs are online right now: the relay marks your install online while its connection is open (refreshed every 30
minutes, or every 2 while the window is open) and offline when it closes, and keeps only that expiry and one
anonymous total. Hovering it also shows how many installs used the relay today or yesterday. It does keep,
under an anonymous id per pairing, whether that pairing has ended and whether a locked collar is still on.

**Looking for pair** works differently, because a profile exists to be seen: the relay stores your profile fields and
picture as you wrote them so other players can browse them, and anyone who sees your profile sees its picture. Your
profile never contains your character's name or world, and other players never see your install's key. The relay
does know which install a profile belongs to, which profiles you liked and blocked, and your matches - it uses that
to keep likes private and blocks working. Likes are never shown to the person you liked. Match chat is end-to-end
encrypted with a separate key made only for Looking for pair, waits up to 7 days for a partner who's offline, and is
deleted when either of you unmatches or blocks. A character you share in a match chat is encrypted the same way. Your
plugin refreshes your profile by itself once a day while you're logged in, and checks for new matches every 30 minutes
or when the relay says something changed; nothing goes to anyone else. A profile not refreshed for 60 days stops being listed and loses its picture (your plugin restores both when you come
back), and one not refreshed for a year is deleted. There's no in-plugin reporting yet: if someone makes you
uncomfortable, block them.
Each side of a pairing also leaves one small record there listing its linked characters and which one it's on,
end-to-end encrypted so only your partner's plugin can read it. It's sent when you log into a linked character and
when you change which characters are linked.

**Using third-party plugins is against FINAL FANTASY XIV's Terms of Service. Use Oathbound at your own
risk.**

---

<details>
<summary><b>🛠️ For developers</b></summary>

<br>

The repository contains two projects:

- `Oathbound.Plugin/`: the Dalamud plugin (C#, .NET 10), shared by both roles.
- `worker/`: the Cloudflare Worker relay that carries commands and notices between paired plugins, plus pairing and encrypted sync (TypeScript).

The wire format both sides agree on lives in `protocol/`.

```bash
dotnet build Oathbound.slnx        # plugin; output lands in bin/x64/Debug/
cd worker && npm test              # relay tests
```

To load a dev build, add the built `Oathbound.Plugin.dll` under `/xlsettings` → **Experimental** → Dev
Plugin Locations, then enable it in `/xlplugins`. See `CLAUDE.md` for the architecture and the release
process.

</details>

<div align="center">

<sub>All participation in this repository is governed by the [Dalamud Code of Conduct](https://dalamud.dev/code-of-conduct).
Contributors using AI tooling should review the [AI Usage Policy](https://dalamud.dev/plugin-publishing/ai-policy) and disclose it.</sub>

</div>
