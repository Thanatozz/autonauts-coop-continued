# Autonauts Co-op (continued)

A continuation of [Shocklinks/autonauts-coop](https://github.com/Shocklinks/autonauts-coop), which has had no update
since 0.13.0-Beta (October 2026). Same mod, same MIT license; the original author's work is credited below.

Online co-op for [Autonauts](https://store.steampowered.com/app/979120/Autonauts/) (Steam, Unity 2018.4.35f1, Mono).
BepInEx 5 plugin. Host-authoritative: the host runs the world; joiners see a mirror and send their clicks to the host.

Status: **beta 0.15.7**. Not affiliated with Denki or Curve Games. Contains no game files.

## What works (automated two-instance test: 112/112 over TCP, 95/95 over the Steam-style wire, 113/113 with simulated lag, 15/15 three-player, 7/7 big-base stress test)

- Join a running world: the host sends its save in memory; the joiner loads it. Object counts and a whole-world checksum match.
- Joiner walks, picks up, drops, picks up tools and chops trees; the host sees it.
- Host movement, tile changes and new objects reach the joiner.
- Joiner edit mode: place, drag-place (paths, walls, fences), move/rotate and delete buildings and blueprints.
  The request goes to the host; the result comes back through sync. Undo works for the joiner's last edit (place,
  drag-place, move, delete; an undone delete comes back as a blueprint).
- Joiners teach bots: select a bot, Record, do the work, Play. The host's copy of the joiner records the actions,
  streams them back to the joiner's script editor, and runs the finished script on the real bot. Stop, pause, step
  and whistle calls are forwarded too. The bot being taught is left alone by sync until the editor closes.
- Bot edit locks: while someone records or edits a bot, everyone else sees "Being programmed by NAME" over it and
  can't record or play it until they're done (host and joiners, enforced on the host).
- Joiners rename bots, and move items between their hands, pockets, upgrade slots, bots, wardrobes and aquariums
  in the inventory screen (drag, click, ctrl-click). Inventory keys (stow, recall, cycle, swap, use) work.
- Building menus open on the joiner who engaged the building (not on the host): recipes (workbenches and other
  converters), research choice/cancel, storage lock, animal stations, upgrades, cancel build, sign text and area.
- Milestones are shared: quest, research and academy progress follows the host live, a milestone the host
  completes plays its ceremony for every player, and what joiners do on their own screens (teaching bots, editing
  search areas, the bot and sign tabs, groups, the camera...) counts on the host.
- World state follows the host live: building and object unlocks (build palette),
  resources, time of day, the saved script library, bot groups, offworld missions and the wardrobe's stored clothes.
- Wardrobe and aquarium screens open on the joiner; taking or storing clothes/fish goes through the host.
- Bot server / script library: joiners upload, rename, delete and sort scripts and folders, and link, unlink or
  download scripts to bots and data storages. Library changes sync both ways (last edit wins if two people change
  it at the same moment).
- Catapult: joiners aim it. Spaceport: joiners accept, stop and decline missions (the host rolls new ones).
- Planning mode: joiners draw, move, resize, name and delete planning areas; everyone sees everyone's areas.
  Show/hide toggles stay per player.
- Game speed: the host's speed (and pause) applies to everyone; joiners can't change it and see "Host paused".
- Bot groups: joiners create, rename, recolour, nest and delete groups and move bots between them; group Play, Stop,
  Pause, Drop and Call run on the host (Call brings the bots to the joiner who pressed it).
- "X joined the game" / "X left the game" notices for everyone.
- Three or more players: tested with the host plus two joiners (four-player kit test added in 0.12.37). Joiners with the same name (e.g. "player" on IP
  without Steam) get "player (2)" so their stored characters never mix. Set your name in F8 (empty = Steam name).
- If the host ends the session (quits, goes back to its menu, stops hosting), joiners see "Host has ended the
  lobby." and return to the main menu; if the connection drops it says "(connection lost)".
- Animations on the joiner: farmers' actions (chop, dig, idle...) are mirrored from the host; walking hops are
  reproduced from movement.
- When a joiner leaves (or drops), their character leaves the host's world and is stored: position, hands, pockets,
  upgrades and clothes. Rejoining brings it back where they stood, or next to the host if something was built on
  that spot meanwhile. Matched by SteamID on Steam, by name on IP. Stored characters are saved in the host's world
  save, so this survives the host quitting and loading the world later (the host always gets its own character).
- Joiners don't autosave. Save As writes the joiner's own copy of the world; loading it later in single player they
  play their own character.
- Bug report: F8 > Save bug report writes one zip (BepInEx\bugreports) with logs, versions and sync stats. On a
  joiner it includes the host's log too.
- Version check: host and joiner must run the same AutonautsCoop and Autonauts version. A mismatched joiner is
  refused with a message saying which versions differ.
- Joiner clicks made while their character is mid-action are held for up to 3 s and retried.
- Self-healing: every 10 s the host sends a (uid, hash) digest; the joiner re-requests anything that drifted.
- Big bases: change detection is incremental (moving things every scan, the rest within ~5 s), so scan cost grows
  slowly with base size. Stress test: 8,000 objects with 400 bots and 4,000 items — join in ~70 s, world matches.

## Fixed after the first real Steam test (0.12.0)

- Joiner camera: WASD/arrow pan, keyboard rotate and zoom work (they counted time with the joiner's frozen game clock).
- Joiner bot programming: the editor's "stop the bot first" cover no longer stays up forever; selection rings,
  flashes and other UI timers run.
- Joiners' characters no longer turn to follow the host's mouse (and the other way round): each player's character
  faces their own cursor.
- Smoother movement: the joiner plays movement back slightly behind the host and interpolates between updates, so
  bursty internet packets don't make characters and bots stutter. Farmer, folk and pet animations keep playing.
- Bots and players picking things up or putting them down are reloaded in place instead of rebuilt, so they stay
  clickable and selected on the joiner (many busy bots were hard to click before).
- A joiner who lost the host can host their own game afterwards (the old Steam lobby is now forgotten).

## Versions

From 0.14.0 on, versions are `MAJOR.MINOR.PATCH` plus the stage while the mod is in beta: shown as "0.14.0 Beta"
in the game, tagged `v0.14.0-Beta` on GitHub (no letter suffixes like the old `0.12.38d`):

- **MINOR** goes up for something new (a new system or feature, like shared milestones in 0.14.0);
- **PATCH** goes up for fixes only;
- **MAJOR** stays 0 while the mod is in beta; the "Beta" goes away when it is considered stable.

Host and joiners must run the same version (the game refuses to connect otherwise). Earlier versions (0.10 to
0.13.16) kept their numbers; 0.13.1 to 0.13.16 were fix releases on top of 0.13.0-Beta, made for this continuation.

## 0.15.7: things fly for joiners too

- **Joiners see things thrown, put in, taken out and popped out, as in the game.** A farmer putting an item into a
  blueprint, machine or storage throws it from its hand in an arc with a white trail; taking from a storage throws it
  back; machines, trees and crops pop out what they make. Those jumps start in work that runs on the host only, so on
  the joiner the item just vanished from the hand and appeared where it went. The host now sends each jump, and the
  joiner flies a copy of the item's look on the same arc, trail and timing (meshes only: nothing in the world
  changes), the real item hidden meanwhile. Only jumps in view are played. (The host needs this version.)
## 0.15.6: no error box when building on a stack

- **Building a level on a stack (storage) no longer brings up the game's error box on the joiner.** Stacked levels
  are rebuilt with their bottom building when the host's copy changes, and a blueprint could be left behind in its
  last step (the finished building's "pop") without the building it was making. The game scaled that building every
  frame and threw each time (some 80,000 errors in one session). Such a blueprint is now made idle, logged with its
  level and the building it sits on, and compared with the host's at once: the digest rebuilds it, or removes it
  when the host has finished it.
## 0.15.5: a carried sign's area only for its carrier

- **The area of a sign another player carries no longer shows (and moves) on your screen.** The game shows a sign's
  area while a player carries it, checking only that the carrier is a player: in single player that is you, here
  every player is one. Only the player carrying the sign sees its area now; hovering a sign still shows it to anyone.
## 0.15.4: the wardrobe's picture of the player, a joiner stuck at a wheelbarrow

- **A joiner can push a wheelbarrow (or cart, or paddle a canoe) and let go of it again.** The host held every click
  of a busy player for a moment and then dropped it, and asked the game whether the player's action could be
  aborted. For a player engaged with a vehicle it can't, so every click (to move, and the right-click beside it to
  let go) was dropped and the joiner was stuck there for good. The host now does as the game does: a click of a player
  at a vehicle goes to the vehicle. (A fix on the host: the host needs this version.)- **The picture of the autonaut on the wardrobe (and inventory) screen follows its clothes at once.** A joiner's
  change goes to the host and comes back through sync; the screen's notice that the player changed was skipped while
  sync applied it (it had thrown on half-rebuilt objects), so the picture kept the old clothes until the screen was
  reopened. The skipped notices are now given a frame after sync is done.
## 0.15.3: pings far out, a compact player list

- **A ping lands where the mouse is at any zoom.** The ray under the mouse stopped at the first thing it met: zoomed
  out, something high above the ground, and the spot under that was far nearer the camera than the mouse (the arrow
  showed well below, even off screen). The game's own pick, of the ground's tiles only, finds the spot now.
- **The player list is compact:** the game's title strip ("Players: 2") over a plain list, each player with a dot
  in their hair colour, the name, and the ping on the right in green, amber or red; as tall as its rows.
## 0.15.2: fixes to 0.15.1

- **The host no longer gets stuck on the discovery screen.** When something unlocks, the game opens the Autopedia
  itself and plays the ceremony over it at once (not through the queue 0.15.1 made wait). That screen kept the world
  running, so the ceremony had no pause clock and stayed frozen. A ceremony that starts over such a screen now pauses
  the world first, as the screen does in the game; the screen unpauses as it closes.
- **The player list sits in the top-left corner against the screen's edges**, like the game's side panels on the
  right, with room for four players without scrolling (its rows had been inside the signs panel's scroll view), and
  each row laid out: the colour square, the name (smaller when long), the ping on the right.
- A ping's name is bigger, to read with its arrow.
## 0.15.1: fixes to 0.15.0

- **The host no longer gets stuck in a ceremony.** 0.15.0 kept the world running in the Autopedia, the Academy and
  the other screens that pause it in single player. A ceremony shown over such a screen (the game opens the Autopedia
  itself to show an unlock) animates on the pause clock: without the pause it stayed frozen and the host could not
  get out. The screens pause as in the game while a ceremony is under way, speech ceremonies pause as in the game, and
  new ceremonies wait until the player is back in the normal view.
- **Joiners' ceremony speeches have their text.** The speech box types its text out on the game clock, which stands
  still on a joiner: the bar showed with no words. It runs on the ceremony clock now.
- **Pings and player arrows show an arrow** (the game's own), not a coloured rectangle (the plate behind a bot's
  name), and a ping sits on the ground in the middle of its tile (the first thing under the mouse could be above
  the ground, so it hung in the air when seen from elsewhere).
- **The player list looks like the game's side panels** (the Signs panel's title and rows: a square in each
  player's hair colour, the name, and the ping on the right) instead of a notice with overlapping text.
- Every build given to players gets its own number from now on (0.15.0 was rebuilt several times under one number).
## 0.15.0: lighter bots, who is connected, linked bots

Everything in 0.14.1 below (a test build, never released) is in it too, plus:

- **Much less work per bot on the joiner.** Each host update of a bot (~50 a second with 170 bots) reloaded it
  whole, and the game's load rebuilds the bot's model (its parts' meshes combined anew, a new collider) and reloads
  and re-processes its whole program every time: most of the joiner's time and garbage, and the garbage collections
  it caused (a 150-200 ms freeze every 8-10 s) were the stutter left. A bot now keeps its model and its program when
  the host's data has the same parts, upgrades, clothes and program (the line it is on comes apart, as before).
- **"Look here" pings.** A quick click of the middle mouse button (not the camera's drag) on a spot marks it for
  everyone for 8 seconds: an arrow over it with the player's name in their hair colour, waiting at the screen's edge
  when the spot is out of view. `Player > PingKey` in the config sets a key for it as well.
- **Building a blueprint looks like the game's.** A blueprint being built puffs dust and hops on a timer of the game
  clock, but only while nobody builds it by hand (then the builder's own hops make the puffs). On the joiner that
  clock stands still inside the "puff now" window, and our copy never knows who is building it on the host: it puffed
  every frame, a thick white disc about three times the game's dust. Now its timer runs on the joiner's clock, the
  builder counts as its engager, and the host sends the builder's puffs (with the building's hop and sound).
- **No more items left in the air after building.** Putting an item into a blueprint or machine, the game lifts it
  off the farmer to fly it over; when the host's next update said "hands empty", the joiner removed only what was
  still on the farmer, and the item stayed in the air where the farmer had stood, for good (a plank over a finished
  fence; players and bots alike). What a farmer still lists but no longer holds, and the host no longer has with it,
  is removed now.
- **The host's own screens no longer pause everyone.** The Autopedia, research, the academy, evolution, industry, the
  settlement tree and speech ceremonies stop the world in single player; in co-op only the pause menu does.
- **A pause and a lost connection can be told apart.** "The host paused the game" is bigger and in the middle of the
  screen; when nothing has come from the host for a few seconds the same place says the connection may be lost. The
  host is told when a joiner stops answering, and when they are back.
- **Who is connected.** A small panel in the top-left corner lists everyone in their hair colour, the host marked,
  with each joiner's round trip to the host. Hovering it shows where everyone is: names grow, and players out of
  view get an arrow at the screen's edge pointing at them. `Player > ShowPlayerList` turns it off.
- **Linked bots take a changed program.** Reprogramming one bot linked to a program in the bot database marks the
  others "changed"; the game's Stop then takes the new program. That mark is not in a bot's saved data, so a joiner's
  screen sent the bot's old copy, which went back into the database: every linked bot returned to the old program
  (a sign's area just given was lost) and the "changed" mark stayed for good. The host now does what the game's Stop
  does: the old copy means "take the database's".
- **Joiners can open a wardrobe or aquarium while the host has a screen open.** The game only lets anyone use them
  while the screen of the machine running the world is in its normal view; one of its three checks still looked at
  the host's.
- **Bot selection and edit modes grey everything again.** A building the joiner's copy remade while the world was
  grey got fresh materials the game didn't know of: it stayed in colour (a stacked storage tower), or stayed grey
  after the mode ended. Those follow the game's grey now.

## 0.14.1: houses and their folk, upgrades, leaving a bot (test build)

- **Houses show and their folk can be used again on the joiner.** As soon as folk wore something (a toga from the
  clothing workshop), every hut and log cabin was remade on the joiner about once a second: reloading a folk made its
  clothes a second time, the copy could not take the host's number, and the house never matched. What a folk wears is
  replaced now, not doubled.
- A house that still listed a folk the joiner had already removed could no longer be saved or removed: each update of
  it failed (once a second, for good) and it was never shown again. Removed folk leave their house's list, such
  entries are dropped, and a removal that fails half way is finished by hand so the new copy is always made.
- **Upgrading works for joiners** (a workbench, a storage, the bot server). The game's upgrade button lets go of the
  building first and upgrades it after; the host got both in that order and refused the upgrade, as the joiner was no
  longer using the building. The upgrade goes first now, and the host lets go of the building for the joiner.
- **Leaving a running bot no longer asks to "lose changes" nobody made.** A program loaded from the host's data keeps
  only the numbers of the objects it works on; the screen's copy also kept the objects themselves, and the game counted
  that as a change (a second try left without asking). Only what a saved program keeps is compared now.
- **Less stutter on a joiner with many bots.** An object updated without a check is checked again 1.5 s later, and
  a busy bot is updated (and so checked) over and over: the bots one update brought all came due in the same frame,
  up to 40 whole re-saves at once (a hitch every second and a half with ~170 bots). Those checks now stop after 3 ms a
  frame and the rest wait for the next.
- **More of the game's animations on the joiner** (from a pass over every place the game counts time): windmill and
  water wheel blades, belts, pulleys and flywheels; storage lids (they stayed open) and bounce; the bot server's tapes
  and screen; the research sample; spaceport lights and the rocket's flame; folk, animal and player status icons;
  clouds, waves and a sun that moves smoothly (it jumped once a second); wheels; fire and torch flicker; silkmoth
  wings; flashing areas, track signs and wall icons; the transcend glow. Short-lived things that remove themselves
  when their time is up no longer stay for good: a folk's hearts on moving into a house (the joiner's own game made
  one at every such move), musical notes, emoticons, the shovel's dirt shadow, the whistle marker, swooshes. Rain and
  growth are not among them (they change the world; rain has to come from the host).
- **No red error box right after joining.** A jump (an item popping out and flying: a folk's heart, logs from a
  tree) whose item the joiner's copy of the world had already removed stayed in the game's list of jumps, and its end
  reached for the removed item. Such jumps are dropped.
- **Names over the players.** Each other player's name floats over their character in their hair colour, in the
  game's own bot-name text, and keeps its size on screen at any zoom (as the "Being programmed by" label does). The
  names come with the looks from the host. `Player > ShowNames` in the config turns them off.
- **Rain for joiners, when the host has it.** The game keeps rain out of the save and runs it on random timers on
  each machine; on a joiner those stood still, so it never rained there. The host now sends when the clouds and the
  rain begin and end (and how strong); the joiner's own timers never fire and the fade plays on its clock. A joiner
  who comes in while it rains gets it at once. Day and night already followed the host (its time of day).
- The diagnostics log's 10-second line says which kinds of objects the host's updates take the most time to apply
  on the joiner (time, how many, size each), and each frame of 100 ms or more gets a "slow frame" line: what the
  mod did in it (the host's updates and the slowest one, clean-up, re-checks, digest) and what was left for the game.## 0.14.0: milestones for everyone

- **A completed milestone shows for every player.** When the host completes a quest, research or academy
  certificate, the joiners' game completes it too, the game's own way: the ceremony plays (with what it unlocks),
  the next quests open and the build menu gets the new buildings. Ceremonies used to wait on the game clock, which
  stands still on a joiner, so none ever played there.
- **Milestone progress follows the host.** The host sends only the quests that changed, twice a second (everything
  once after a join), instead of reloading the whole quest list every few seconds.
- **What joiners do counts for the host's milestones.** Teaching bots (record, play, stop, repeat, clear, naming),
  editing a bot's search area, choosing "until" conditions, the bot, sign and group screens, the autopedia, build
  mode and the camera used to count only in the joiner's own copy, which the host never saw (and the joiner's
  progress jumped back at the next update). Those go to the host now and count there, like the host's own.
- The joiner's game no longer counts quest events by itself at all (everything it saw happen in the world was the
  host's to count): no progress that later jumps back, and no local "+1" objects taking UIDs the host hands out.

## 0.13.16: the bot editor no longer locks up after editing an area

- **Linking a bot's area to a sign no longer leaves the joiner stuck in the bot editor.** The bot being taught was
  protected from updates only while the teach screen itself was on top; while its area was being edited, it was
  remade, and the editor came back holding the deleted bot: no button (Back included) did anything. The bot stays
  protected while any screen sits on top of the editor, and if it is deleted anyway the editor follows its new copy
  (or closes, if the bot is gone).
- **Bots linked to a library program are no longer remade every few seconds on the joiner.** On the host, stacking a
  storage points every bot's program at the stack but not the library's copy; the joiner loaded the library's
  version, which never matched the host's, so every check remade all those bots (22 bots every 10 s in one game,
  with frame spikes). The joiner keeps the program the host sends.
- The previous session's `coop.log` is kept as `coop.log.old` (and goes into the F8 bug report), like the
  diagnostics log: a player who got stuck and restarted the game used to lose it.

## 0.13.15: the joiner no longer slows down over time

- **A joiner's frame rate held up.** The game removes an effect (tool chips, dust, a machine's splash) once its last
  particle is gone, after waiting 0.1 s of game time; on the joiner game time stands still, so every effect of the
  session stayed alive and was gone through every frame (60 fps fell to 5 in about an hour). That wait runs on real
  time there now.
- **A working machine is no longer restarted at every update** on the joiner (it was put to idle and back): its
  effects were made again each time (a blueprint or bot assembler threw out dust all the time) and its sound and
  stance started over. A machine the host still has working stays as it is.

## 0.13.14: overalls the right way up, trees growing

- The recoloured overalls' pattern was upside down (the piece of texture comes from a render texture stored upside
  down, read at the mirrored height; its rows were then turned round once too often).
- **Trees grow on the joiner**: a growing tree's timer runs there at the host's speed, for the look only, stopping
  just short of the end (the host says when it is grown). Before, a joiner saw a tree at the size it had when last
  loaded until it was suddenly grown.

## 0.13.13: signs in bot areas

- **A sign's area set from a bot's program sticks.** With a "find nearest" area linked to a sign, the editor's Apply
  changes that sign's area: on a joiner only their copy, and the host's next update of the sign put it back. It goes to
  the host now.
- **Leaving the area editor can no longer lock the bot screen.** A sign the joiner's world had removed without the
  game's clean-up stayed in the game's list of signs; the editor's close threw going through it and the screen's
  buttons stayed off (nothing could be clicked, the bot's screen couldn't be left). Such entries are skipped and
  dropped, and if closing fails anyway the buttons come back.

## 0.13.12: hair and overalls apart, facing, stacked storage

- **"Change Hair" and "Change Overalls"** in the pause menu, each going to the next colour (no two players wear the
  same pair). In 0.13.11 "Change Look" kept snapping back to the game's look: its request had the same name as the
  joiner's "where my character faces" message, which the host then read as "the game's look" five times a second.
- The overalls keep their seams and highlights again (the piece of texture could read upside down; both ways are
  tried now).
- **Your character faces where it walks and what it works on**, as on the host; it faces your cursor only while it
  stands idle. The host also sends characters turning where they stand.
- **Stacked storage stays stacked on the joiner**: every count change put the upper crates back at ground height.
- No red "Couldn't find script with UID n" box when the host links bots to a new library program.
- The main and pause menus show "Co-op 0.13.12" under the game's version.

## 0.13.11: benches for joiners, machine effects, scooters

- **A joiner can keep using a bench after adding an ingredient.** The joiner's copy of their own character, reloaded
  mid-add, re-ran the game's start of that action: the bench was marked "doing an action" for good (the end never
  comes on the joiner's stopped clock) and refused that joiner's clicks. Nothing acts on the joiner's copies now; the
  host does every action (this also stops extra items appearing there, such as berries a bot picked).
- **Machine effects no longer pile up on the joiner** (the crude pot's splash, other machines' sparks and steam): a
  machine put back to idle quietly now removes the effects it made when it started.
- **Scooters show on the joiner**: a player with a movement upgrade rides it while moving.

## 0.13.10: looks, stopping bots, a bot screen error

- **Looks.** Every player's character gets hair and overalls in contrasting colours (eight pairs, plus the game's
  own). The host keeps the game's look; each joiner gets one of the others, never one another player has. "Change
  Look" in the pause menu (host and joiners) goes to the next free one; the choice is remembered on that PC.
- A joiner's hair colour no longer gets lost on arrival: the list could arrive while the world was still loading and
  was cleared, and the host only sends it again when it changes.
- **Stop works for joiners** from the panel a click on a bot opens (only the teach/select screens sent it).
- A bot whose "find nearest" area was linked to something other than a sign or machine made the host's bot screen
  throw (red error box; the bot could no longer be selected or reprogrammed). The link is dropped.
- A bot left engaged with an idle machine by an old "Engage" line is let go at the first check, so the machine is
  free again within 2 s instead of 4.

## 0.13.9: signs, bots following their teacher, building errors

- **Joiners can edit signs.** The sign editor's Apply only changed the joiner's own copy; the text and area now go
  to the host. When the host (or anyone) edited a sign, every joiner's game opened that sign's editor too: sync
  reloaded the editing player engaged with the sign, and the game opens the editor for that. Screens on a joiner now
  open only when the host sends them or from the joiner's own buttons.
- **A bot a joiner teaches follows the joiner,** not the host (the game's learning walk followed "the player", which
  on the host is the host).
- **The bot editor's "drop all" and "call" work for joiners.** They ran on the joiner's copy of the bot only.
- **No more red "Plot x,y already contains object ..." box while bots build.** A bot putting a log or plank into a
  machine or blueprint: the joiner could still have that item in the bot's hands or on the ground, so the building's
  load gave its item a temporary number, the check failed, and the rebuild then hit the plot that still listed the
  item. The old copy is now removed first, an item that still gets a temporary number gets the host's, and a plot
  that already lists a number is corrected instead of failing. A blueprint whose load had stopped half way (and
  failed every update until the host removed it) is made anew.
- A farmer's reload no longer removes an item it put into a machine from that machine (it looked the item up by
  number, which the machine's item already had).
- The white trail of an item jumping out (seeds from a tree) stops when the item is removed mid-jump; it kept
  following the item, and later a seed in a bot's hands.

## 0.13.8: no extra "Engage" in what joiners teach

- **What a joiner teaches no longer ends with an extra "Engage".** Finishing at a bench or chopping block (which works
  the one who added the last ingredient by itself), sync reloaded the joiner's character as the host had it, engaged,
  and the game's reload re-engages through the same call that teaching records. Programs taught by the host never had
  that line; it left bots engaged with an empty machine. The joiner's own copy records nothing now: only what the host
  saw the joiner do. (Programs taught before keep the line: delete it from them.)
- The "Being programmed by" label is compact: the name under a small heading, at a bit over half the size.
- Same play/pause/stop fix for several bots picked at once, bot release and bot watch as in 0.13.7 builds handed
  around the same day; new number so mixed copies are caught by the version check.

## 0.13.7: quitting cleanly

- **No red error box after quitting.** Updates still arriving when a joiner quit to the main menu were applied to the
  main menu's own world ("Update Remove ... with no plot"). Nothing from the host is applied outside the joined world.
- New number so that copies of 0.13.6 builds handed around the same day don't pass the version check against this one.
- **Hair colours now show in the real game.** The game merges the player model's solid parts into one mesh; the mod
  splits the hair back out (checking that those triangles really are the hair) instead of giving up.
- **Bots stuck after "Engage" on a chopping block (or any machine):** a bot left engaged with a machine that stands
  idle while its program is already on another line can't walk, take or add, and keeps the machine from everyone
  else. The host lets it go after 2 to 4 seconds (logged as "unstick: bot ... let go").
- **Play, pause and stop on several bots picked at once** (the game's temporary group) did nothing from a joiner: the
  host answered "no group 0". The picked bots are now sent along.
- **Bot watch (host, diagnostics only):** a bot that stays on one program line for 30 s is logged once in coop.log
  ("bot watch: ...") with the instruction, whether the building it names still exists, its state and reservations.

## 0.13.6: bots programmed by the joiner, bees, buildings left see-through

- **The joiner's bot editor shows what the host's bot does.** After teaching, the joiner's copy of the bot was kept
  stopped (and its program was wiped between updates), so the editor showed a working bot as stopped. Pressing play
  then paused it on the host, and an editor opened at the wrong moment could send an empty program back (seen in a
  real session: a bot's program erased). Programs now never run on the joiner, but its copy keeps the host's program and
  state, so play/pause/step buttons match the host.
- **Play, pause and step from the joiner do what they say.** Pause sends "paused" or "running" instead of a toggle;
  step was sent together with an opposite pause and left the bot paused; play on a bot that already runs that program
  no longer restarts it from the top.
- **A new program for a running bot stops the old run first**, as the game's Stop does. Restarting mid-job kept what the
  old run had reserved (the item it was going for, the machine it was using): bots stalled on their second loop and
  machines stayed taken.
- **Bees on the host** dropped the flower they were flying to every time the mod checked them for changes.
- **Finished buildings left see-through on the joiner** get their solid look back after the host's update.
- **Machines and storages blocked for everyone** (a log pallet nobody could take from or add to, a bench that ignored
  everyone) are released by the host: a machine held by someone who no longer uses it, or a storage counting items
  as "being added or taken" by nobody, is freed after about 6 seconds (logged as "unstick" in coop.log).
- **The host's screen no longer decides for others.** The game checks "the" player's screen in some rules: while the
  host was teaching or editing a bot, every bot failed at workbenches with ingredients; while the host was building or
  in a menu, a joiner's click on a workbench did nothing. Bots and joiners now get the normal-view rules.
- **Bots' status on the joiner:** the icons over bots (?, stuck, no tool, low or no energy) and the head light's colour
  come from the host, and the light flashes again.
- A patch that fails to apply is now logged and skipped instead of leaving the whole mod unpatched.
- **Materials no longer spin wildly on the joiner.** The game turns the items shown on a bench or blueprint to a random
  angle each time it lays them out; on the joiner that ran at every host update. Each item now keeps one angle there.
  A building something was just put in no longer stays squashed.
- **Work strokes look like single player on the joiner:** a pine loses its layers of leaves as it is chopped, and each
  stroke of a hoe, pickaxe, scythe, fishing rod or net (and chopping logs, planks and poles) throws its dirt, sparks,
  grass, water or wood chips (sent by the host as "fx").
- coop.log names the objects the joiner keeps asking the host for again.

## 0.13.5: a hair colour for each player

- Every joiner's character gets hair of its own colour, so the players can tell each other apart. The host keeps the
  game's pink hair. The host picks the colours (blue, green, blonde, purple, orange, teal, red, dark brown), never
  gives two players the same one, and gives a friend the same colour again when they come back. Host and joiners see
  the same colours. The colour follows the game's grey-out in build mode.

## 0.13.4: digging and machines at work, for the joiner

- **Digging**: the host sends each shovel stroke; the joiner sees the dirt fly and the turf rise out of the grass, or
  the pile grow out of a hole (or shrink as one is filled), as the digger works.
- **Machines at work** (workbenches and the other 53 kinds) bounce, spin and puff again on the joiner. Their animation
  gets a timer of its own while it runs; the real one, which counts the work to its end, is put back right after, so
  the joiner never makes an item itself. A machine that stops goes back to how it stood.

## 0.13.3: what the joiner sees move

The joiner holds the game clock at zero (only the host runs the world). Much of what only *shows* things ran on that
clock too and froze there:
- **Bots stood still for the joiner while they worked on the host** (after the joiner taught them). The joiner's copy
  started the new program itself and walked on its frozen clock; the game put it back at the start of that walk every
  frame, over the host's positions. The joiner's copy no longer starts programs, and a host-moved farmer never keeps
  a walk of its own there.
- **Finished workbenches (any finished blueprint) stayed see-through** for the joiner: the step that makes the
  building solid only runs on the host. The joiner's leftover is now made anew from the host's save.
- **Trees growing**: a plant changed by the host is woken so it shows its new size (sleeping objects are drawn from a
  merged mesh that kept the old look).
- **"+1" stars that never went away, white trails hanging between items, right-click markers that stayed, wobbles
  that never settled, particles that hung in the air**: these effects run on a clock of their own on the joiner.
- **Trees shake and throw chips when the host's players or bots chop them** (the host sends each hit: "fx").
- **"Being programmed by NAME"** is the game's own panel now, and a bot someone else is programming can't be picked in
  the bot list or changed with any button of its program editor.

## 0.13.2: building, explored areas, pause buttons

- **Joiner: red error box after building something, and clicks did nothing.** The game engages a farmer from its
  saved "Engaged" when it loads; when the host was done, sync cleared the object but left the joiner's copy in the
  Engaged state, and FarmerPlayer.AutoAction (asked every frame for what's under the cursor) threw. The state now
  goes back to None with the object, and the joiner's AutoAction is guarded.
- **Joiner: newly explored areas looked washed out (white).** The uncover effect fades on the game clock, which is
  frozen on the joiner, so it stayed over the area. The joiner now reveals areas without it (the sound still plays).
- **Pause menu buttons** are text buttons again (Host Multiplayer; Invite Friends and Stop Hosting), as in the
  released 0.13.0. The GitHub source of 0.13.0 was older than the released DLL in the UI only (pause buttons,
  main-menu Multiplayer button, notice heading); those changes are back in the source.

## 0.13.1: PCs set to Spanish and other languages

- **Numbers in co-op messages broke on PCs that write decimals with a comma** (Spanish, Portuguese, French, German,
  ...). The game's JSON library writes numbers in the PC's own format, so 661.5 went out as "661,5", which reads as
  two numbers. Movement positions and turns, game speed, look direction and the round-trip timer came out scrambled:
  characters jumped around and landed outside the map, and the joiner threw an error every frame (8000+ in five
  minutes). JSON numbers are now always written and read with a point (Culture.cs). Whole numbers, and so the game's
  own saves, are unchanged.
- One part of the frame that fails no longer stops the others (movement, UI, shared editors, locks, session checks),
  and one object whose movement fails no longer stops everyone else's.
- The joiner never puts an object on a tile outside the map (the game then threw on every later change of it).
- A repeated error is logged a few times and then counted (the log had grown to 7 MB in five minutes).
- A joiner that was never told which character is theirs asks the host again; the host also makes the new player's
  character with the HUD indicators active (a hidden indicator root made that throw) and tells the joiner first.

## 0.13.0 (first beta)

- **Creative mode:** joiners can spawn items, containers, folk and bots from the Creative menu. The host makes them
  (into the joiner's hands, bots next to them), so everyone sees the same thing.
- **Joiners can't load a save while connected** (it crashed the game): the pause screen has no Load button for
  joiners, and anything else that opens the Load screen is turned back with a message.
- Tested over the internet through Steam (two PCs) by the owner; the automated two- and four-player tests pass.
- Please report problems with the F8 > "Save bug report" zip from both players (GitHub issues).

## 0.12.39

- Fixed: ~470 "Could not find field" warnings in BepInEx\\LogOutput.log on a big save (harmless, just noise).

## 0.12.38: multiplayer in the game's own menus

- **Pause screen (Esc):** "Host Multiplayer"; while hosting, "Invite Friends" (Steam) and "Stop Hosting (N)" (asks
  first). They sit on the right of the pause screen, styled like Save/Load/Continue.
- **Main menu:** "Multiplayer" (between New World and Load World) opens a join panel: host IP, your name, tick to join.
- **Notices** ("X joined the game", "X is programming this bot", ...) use the game's own popup panel at the top of the
  screen; "The host paused the game" stays up while it lasts.
- **"Host has ended the lobby."** is the game's own message box with an OK button.
- F8 keeps the co-op window for port, name, status and the bug report. The old bottom-left status line is gone.
- Test kit: `mode=ui` clicks through all of it and saves screenshots in the results folder.

## 0.12.37: fewer joiner rebuilds, fresher world, four-player test

- **Machines mid-job update in place on the joiner.** Reloading a working converter (workbench, blueprint being
  built) ran the game's "job finished" code on the joiner's copy: its ingredients vanished and it was rebuilt. They
  now reload from idle, like a fresh copy.
- **Blueprints that just finished a stage** no longer get rebuilt right before they turn into the building.
- **Bots that swapped one carried item for another** (put a stick in a bench, picked up the next) are updated in
  place; so are birds that left their tree.
- **Changes nobody acts on reach joiners sooner:** the host's cheap look at still objects runs every 2 s (was 4 s),
  hut folk changing what they do and bots swapping items count as changes.
- Fixed: 3 errors in the joiner's log at every quit from a world with huts.
- Diagnostics: the test kit's world checks no longer count as host hitches (one made the host's "worst frame"
  472 ms on BRAVO); the log says why a building could not be updated in place.
- Test kit: **four-player test** (host + 3 joiners, each a real game): `mode=four`, or `mode=four` + `save=<name>`.

## 0.12.36: script library merges, fewer rebuilds, smaller join hitch

- **Script library merges by script instead of locking.** Players can change different scripts and folders at the
  same time; each push keeps only what that player changed. If two players change the same script, the first change
  stays and the other player is told theirs wasn't kept. Planning areas and bot groups still lock.
- **Blueprints update in place** on the joiner (they keep their building-to-be); a moved or turned one is rebuilt.
- **Items falling out of a bot's or player's hands** are detached in place instead of rebuilt.
- **Hut folk keep their state** (working, sleeping...) on the joiner after an update.
- Fixed: the joiner's own player could be left wearing a hat (or holding an item) that no longer existed after the
  item moved to someone else.
- **Smaller host hitch on the first join:** the host prepares its change records a few ms at a time before anyone
  joins, instead of all at once when the first player connects.
- **Less host garbage:** rarely changing world sections (quests, script library, bot groups) are checked less often
  while they stay the same, and something that just changed is re-saved at most once a second unless a cheap look
  sees it change again.

## 0.12.32-0.12.35: mods, joining, huts and blueprints, editor locks

- **Workshop (Lua) mods don't change the world on the joiner** (spawn, destroy, move, drop, start/stop bot scripts,
  clear tiles, rotate or fuel buildings, feed converters). The host runs the same mod; its results arrive as normal.
- **Joining hitches the host less:** no full re-save of the world before the snapshot, and the snapshot is
  compressed on another thread; what changes meanwhile is sent to the new player right after it.
- **Huts update in place** on the joiner when folk move in or out (most of the time; otherwise the old rebuild).
- A moved or turned building with contents is rebuilt (in-place loading doesn't move it on the map).
- **Editor locks follow changes, not open editors:** several players can look at the script library at once; the
  first to change it holds it until 5 s after their last change, and a change anyone else makes meanwhile is undone
  with a message (their editor stays open).
- **Joiner re-checks unverified updates within ~2 s** instead of waiting for the 10 s check.
- Fixed: a hut on the joiner could list a folk that was already gone (errors at every quit; its status indicator
  could be left behind).
- Test kit: `action=cleanzips`.

## 0.12.25-0.12.31: one editor at a time, faster updates, less garbage

- **Shared editors lock.** The script library, planning areas and bot groups can be edited by one player at a
  time. Whoever opens one first holds it; anyone else gets a message ("Host is editing the script library") and
  their editor closes (library, planning) or their changes are put back (bot groups). The host refuses a change
  from anyone who doesn't hold the lock and sends its copy back.
- **Changes nobody acts on reach the joiner within seconds** (growth, machine steps): the host takes a cheap look
  at every still object every 4 s and only saves the ones that changed, plus a full round every 60 s. Fewer saves
  overall: less garbage on the host.
- **Bots' current program line** goes out in the small movement stream whenever it changes, instead of waiting for
  a full re-save of the bot, so an open program highlights the right line. Bots' walking position no longer makes
  them re-save on every step.
- **Joiner applies the host's text as sent:** no parse of the whole batch and no re-printing each object, and an
  object it already matches is skipped before parsing. Joiner apply garbage roughly halved.
- On the test save: host pauses about every 30 s (was ~27 s; the game alone ~40 s), joiner about every 35 s.
- Test kit: "play it yourself" (menu 5/6), and the save test reports how many objects lag behind without a flush.

## 0.12.6-0.12.24: smoother joiner, sync fixes (found with the test kit on a big save)

- **Joiner error storm fixed.** A building blueprint being removed mid-build stayed half-removed and threw ~150
  errors a second (35,000 per test), each a log line with a stack trace.
- **Buildings with contents update in place** (storage stacks, workbenches, pots) instead of being destroyed and
  rebuilt on every change. So do emptied machines, bots that put things down, and growing plants. Joiner rebuilds on
  a 10,800-object base: ~380 per 3 minutes before, ~50 now.
- **Bot programs no longer change on the joiner.** Rebuilt buildings and storage stacks made the game rewrite and
  recompile every bot's program (53 bots, for each rebuild).
- **Steam Workshop (Lua) mods no longer change storage on the joiner.** They run on both machines; one on the test
  base balanced two storages every few seconds, fighting the host's counts (the host's results still arrive).
- **Storage counts follow the host**, including stacks that sit in another building and stacks over their normal
  capacity. The joiner re-checks the whole world once, 5 s after joining, so anything that settled after the load
  is repaired.
- **Host:** anything acted on (added to, taken from, picked up) is checked at the next scan; the slow background
  round is now 40 s. Bots are fully re-saved every 8 s (every scan while someone has one open), otherwise only when
  a cheap look sees a change. Unchanged objects skip the normalizing pass.
- **Joiner:** updates that match what it already has are skipped without saving its copy to compare. A kind of
  update that has applied cleanly 20 times in a row is double-checked one time in 10 (the 10 s digest still
  re-checks everything that changed, and what it flags is always checked). Held items are found directly instead of
  saving the whole bot.
- Build: `build.sh` checks that every patch finds its game method (an overloaded method made 0.12.19 not load).
- Note: each garbage-collection pause is ~200 ms on a ~1 GB save, set by Unity 2018's collector. The game alone
  pauses about every 40 s on that save; with a joiner both sides now pause about every 20-25 s (was 13-21 s).
- Test kit: `digest.txt` in each results folder (result, errors, stats, rebuilds, world-check differences); the
  watcher can shut the PC down when asked and restarts itself when updated. Diagnostics: garbage per part of the
  mod and per game update (soak runs).

## 0.12.5: host stutter

- World sections (quests, scripts, planning, ...) are checked one per frame on their own timers instead of all at
  once every second; a section that is slow to save is checked less often (at most every 6 s).
- The "full round" of re-checking still objects is spread over frames with a time budget.
- Changed objects go out as their saved text (no parse and re-serialize), and the anti-entropy digest is built as
  text: less garbage, so fewer garbage-collection pauses.
- A joiner's snapshot no longer comes with a second copy of the whole world right before it.
- Fixed while testing: an item moved from a bot to a player in the same update could vanish on the joiner.
- Diagnostics: the host's stats line now says where its time goes (scan, changes, sections, digest...) and how
  long garbage-collection frames took, so the next kit run shows what is left.

## 0.12.2-0.12.4: real late-game saves (found with the test kit)

The first test-kit run on a real save (Settlement mode, 420x240, ~10,800 objects, 53 bots, mods) broke the joiner
within seconds. Fixed:

- **Settlement Transmitter rewards took the host's next UIDs on the joiner.** The joiner's own character and new items
  then landed on those local objects (parented to the Transmitter), and sync errors cascaded. The joiner now gives
  those rewards UIDs from its own range.
- **Leftovers of objects destroyed with their parent** (a bot's load, a hut's folk) stayed in the game's UID registry,
  plot lists and collections. New copies then got the wrong UID or failed with "same key", and the whistle screen
  stopped at a dead bot (so no bot could be picked). The joiner now clears such leftovers.
- **Huts rebuilt every update** with their folk (folk energy and timers change constantly). Huts and their folk are
  now updated in place.
- The whistle screen no longer breaks when the hovered bot is rebuilt.
- 0.12.3 (second kit run on the same save):
  - Updates that change nothing are skipped. The host re-sends everything right after a join; ~700 blueprints and
    bots were rebuilt for nothing (a second-long stall, and the joiner's character briefly vanished).
  - A joiner's character using a building is reloaded in place (the "engaged" link is kept) instead of rebuilt,
    which closed their building screen.
  - Host: bots, animals and vehicles are re-saved only when something visible changed (tile, facing, state,
    hands, energy) or once a second. That was most of the host's scan time on a 53-bot base (host fell from
    ~230 to ~60 fps with a joiner).
  - The save test lists which objects differ when the worlds don't match.
- 0.12.4 (third kit run):
  - **Bot programs no longer delete buildings on the joiner.** A program names the workbench or storage it uses by
    UID; those were taken for things the bot holds, so every bot update destroyed them on the joiner (~700 objects
    missing after a join, ~12,000 re-requests in 4 minutes). Only real saved objects count as held now.
  - Held items' own tile and a modded item's "Used":0 no longer make objects look different.
  - The joiner's player list always has their own character first (it could be empty for a moment).
- Test kit: partial results are saved during the run, so closing the window early still leaves logs.

## 0.12.1: picking bots, diagnostics, test kit

- **Picking bots with the whistle works on the joiner.** The whistle screen only picks a bot that stays under the
  cursor for 10 frames and finds it through the tile it is registered on. On the joiner, bots kept moving (the host's
  bots don't stop to listen) and are drawn a moment behind their tile, so busy bots were almost impossible to pick,
  and a click made you walk to the bot instead. Now, while the joiner's whistle screen is open, their bots stand
  still where they are drawn (as listening bots do in single player), all count as listening, and the screen gets the
  bot actually drawn under the cursor. New test: 14 busy bots, hover each, click one; it must open its program.
- **Diagnostics log** (`BepInEx\coop_diag.log`, on by default, included in the F8 bug report from both sides): every
  click and what was under the cursor, every action a joiner sends and what the host did with it (done, target
  missing, held while busy, refused), screen changes, bot selection, script editor target, toasts, objects rebuilt,
  and every 10 s: frame rate, round-trip time, traffic and sync cost. **F7** marks "something went wrong here" in
  both players' logs. Config: `[Debug] Diagnostics`, `MarkKey`.
- **Windows test kit** (`kit\RunTests.bat`): runs a host and a joiner copy of the game on one PC with the test bots:
  the full test, the full test with simulated internet lag, or a test on your own save (join, walk, pick bots, open a
  program, watch, compare worlds). Your install and saves are only read. See `kit\README.txt`.
- **Bots no longer rebuilt over and over on the joiner.** The game saves decimals as whole hundredths and loses one
  on each load/save round trip (81.52 energy loads, then saves as 81.51). The joiner's check after each update saw
  that as a mismatch and rebuilt the bot instead: every working bot, every update (60-90 rebuilds per 10 s with 14
  bots in the test). Values from the host now load so they save back exactly. Also, the whistle screen no longer
  pauses the joiner's copies of the host's bots locally (that changed their state and caused the same rebuilds).
- **Simulated lag** for tests: `COOP_LAG` / `COOP_JITTER` (ms, each way) delay every received packet.

## Not done / known issues

- Planning areas sync when the editor leaves planning mode (and while drawing); two people editing areas at the
  same moment: last one wins.
- Steam: tested between two PCs over the internet (0.12.39); more real-world testing needed (beta).
- Joiners on 0.7.0 or older can't get the version message from a 0.8.0+ host (they just get disconnected).
- Over the internet: one two-PC Steam session so far. The big-base test ran on a small map (two medium maps didn't fit this test
  machine's memory); real medium/large late-game worlds still need a real-PC test.
- Changes to things that don't move (e.g. storage contents) reach joiners within ~5 s instead of instantly.

## Connecting

- **Steam (recommended):** host loads a world, Esc > Host Multiplayer. The Steam invite dialog opens. Friends accept the
  invite, or right-click the host in their friends list > Join Game. No IPs, no port forwarding (Valve relay).
  Friends-only lobby, up to 8 players. Every player needs their own copy of Autonauts.
- **IP:** host forwards TCP 27015 (or use a virtual LAN). Joiner: main menu > Multiplayer, type the IP, join.

The Steam path uses the game's own Steamworks.NET (15.0.1, SDK 1.51) and app id, ISteamNetworkingMessages (reliable,
channel 0), 60000-byte pieces with a 1-byte header, a 1 s keep-alive and a 60 s timeout. The test suite runs the same
framing/peer code over a UDP stand-in (`COOP_TRANSPORT=udp`); only lobbies and invites are Steam-only.

## Play

1. Install [BepInEx 5.4.23.5 win x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5) into the game folder.
2. Put `AutonautsCoop.dll` in `BepInEx\plugins`.
3. Host: load a world, Esc -> Host Multiplayer. Joiner: accept the Steam invite, or main menu -> Multiplayer -> IP -> join.

## Continuing development

See [HANDOFF.md](HANDOFF.md): source map, environment setup, test and release steps.

## Build

No NuGet needed. Compiles with Roslyn from the .NET 8 SDK against the game's own assemblies:

```
./build.sh "<game dir>" "<extracted BepInEx dir>" out
```

## Package

`tools/package.sh "<extracted BepInEx dir>" out/AutonautsCoop.dll "0.14.0 Beta" AutonautsCoop-0.14.0-Beta.zip` builds
the player download (BepInEx + plugin + its license + README-COOP.txt, extracts into the game folder).

## Test

`test/run.sh "<game dir>" "<BepInEx dir>" <work dir>` copies the game into two folders, runs both under Wine + Xvfb
with separate prefixes, and drives them with in-game bots (`COOP_TEST=host|client`) through the real input path.
Results: `<work dir>/{host,client}/BepInEx/coop_test_*.txt`. Add `COOP_TRANSPORT=udp` to test the Steam framing path,
`COOP_MULTI=1` for the three-player test (host + game joiner + `test/protobot.py`), or `COOP_BIG=1` for the big-base stress test (`COOP_BIG_BOTS`, `COOP_BIG_BUILDINGS`, `COOP_BIG_ITEMS` set its size).

Kit/test switches (environment variables, never set in normal play): `COOP_LAG`/`COOP_JITTER` simulated lag,
`COOP_DATA_BASE` (run.sh) / `COOP_DATA` separate save folders, `COOP_NOSTEAM=1` don't start Steam, `COOP_BIND` host
address, `COOP_SOAK=1 COOP_SAVE=<name>` test on an existing save (`src/Soak.cs`).

On Windows: `kit\RunTests.bat` does the same with two copies on one PC (see `kit\README.txt`).

The test copies get a `steam_appid.txt` so they start without the Steam client. Test use only; never ship it.

## How it works

See `src/Sync.cs` header and the write-up in [coop-anything](https://github.com/cranebeaker/coop-anything) (`games/autonauts`).

## License

MIT. Original mod by [Shocklinks](https://github.com/Shocklinks/autonauts-coop); continued in this repository.
Both copyright lines are in [LICENSE](LICENSE); the player zip carries it as `BepInEx\plugins\AutonautsCoop-LICENSE.txt`.
The zip also bundles [BepInEx](https://github.com/BepInEx/BepInEx) 5.4.23.5 (LGPL-2.1) with HarmonyX, MonoMod and
Mono.Cecil (MIT), the official files unmodified. Created with Claude.
