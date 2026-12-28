# HANDOFF: how to continue this project (for the next Claude session)

Version 0.14.0 - 2026-12-27 - Created with Claude

Read this first. This repository, **Thanatozz/autonauts-coop-continued**, continues **Shocklinks/autonauts-coop**
(no upstream change since 0.13.0-Beta, 2026-10-26). Do the Git and GitHub work yourself, explain results in short,
plain sentences in the owner's language, and ask before anything public (releases, hub PR changes).

## Pitfall found in 0.13.1: the PC's language

The game's SimpleJSON writes and reads numbers in the PC's number format (`StringBuilder.Append(double)`,
`double.TryParse(token)`). On a PC set to Spanish, 661.5 goes out as `661,5`: two numbers inside an array. The game's
saves only hold whole numbers, so only co-op messages broke (movement, turns, game speed, look direction, RTT timer):
characters landed off the map and the joiner threw every frame. `Culture.cs` patches SimpleJSON to the invariant
format. The test sandbox (Linux/Wine) and the kit never caught it: run a test with the Windows number format set to
Spanish too. A standalone check is easy: load Assembly-CSharp-firstpass + 0Harmony in a small exe, set
`CurrentCulture` to es-AR, apply the six `P_Json*` patch classes and compare `JSONArray` output and parsing.

On Windows without bash, build with the .NET SDK's `Roslyn/bincore/csc.dll` and the same references `build.sh` uses
(`dotnet csc.dll -nostdlib -noconfig -target:library -langversion:9 ...`); `tools/PatchCheck.cs` runs on .NET Framework.

**Source vs release (found in 0.13.2):** the GitHub tag v0.13.0-Beta did not match the released 0.13.0 DLL. Built
from the tag and decompiled, the two differed in the UI only (NativeUI.AddTextButton, P_PausedCoopButtons,
P_MainMenuCoopButton, Notify heading, Menu tick calling Place()); those are restored in 0.13.2. Before releasing,
check that the committed source builds the DLL you ship (decompile both with ilspycmd -p and diff).

**The joiner's frozen clock (0.13.3):** TimeManager.m_NormalDelta is 0 on the joiner, and ~190 game classes use it.
Pure effects get real time through P_JoinerEffectClock (JoinerVisuals.cs; add classes there, never anything that
changes saved state or creates objects). TimeManager.UpdateParticles set particle speed 0 (P_JoinerParticlesRun).
Anything with a walk/move state (TileMover.UpdateMovement) sets its own transform every frame: host-moved farmers must
stay in State.None on the joiner (Sync.StopLocalWalk). Sleeping objects are drawn from PlotObjectMerger meshes: wake an
object after changing its look (Sync.WakeToShow). Host-side reactions that are visual only go through the "fx" channel (tree hits; dig strokes, played by DigFx
outside the apply). Machines: P_JoinerMachinesAnimate swaps in a visual m_StateTimer only inside UpdateConverting.
**Bots on the joiner (0.13.6, BotFixes.cs, Teach.cs):** WorkerInterpreter.UpdateScript never runs on the joiner
(P_JoinerNoLocalProgram); its bots keep the host's program and run state, so never wipe a joiner bot's program outside
the in-place Load (Sync.ResetRuntime is only for right before Load). Joiner bot controls send intent, not toggles
(bot_pause "p"); the host ignores "play" for a bot already running the same program and stops the old run before a new
one (StopAllScripts releases reserved items/machines). Game Save methods with side effects: AnimalBee.Save unbags its
flower (P_BeeKeepFlower, Sync.ModSaving), AnimalSilkmoth.Save sets m_TileCoord; everything else checked had none.
**Single-player assumptions (0.13.6, BotFixes.cs):** game rules that read "the" player's screen
(GameStateManager.GetActualState, GetCurrentState().GetComponent<GameStateTeachWorker2>(), m_BaseState) run on the host
for everyone. P_TeachScreenIsThePlayers (transpiler over Converter/WorkerAssembler/ConverterFoundation/Storage action
checks) and P_RemotePlayerEngage give bots and joiners the normal view. Unstick releases Actionable.m_Engager and
Storage.m_Reserved holds nobody acts on (3 checks, 2 s apart). BotStatus sends WorkerStatusIndicator flags as fx "ind".
Plugin.Awake patches class by class (a failed patch is logged, the rest still apply).
Game code that picks random looks on every layout (Converter.UpdateIngredients, Plot.AddObject) re-rolls at every host
update on the joiner: P_JoinerSteadyAngles seeds UnityEngine.Random from the UID for that call and restores the state.
Work-stroke visuals go as fx too: "chops" (MyTree.UpdateChops percent), "p:<particles>" (Farmer.CreateParticles and
log chips; joiner plays only names in Fx.StrokeParticles; host sends at most 12 a frame).
**UIDs and plots on the joiner (0.13.9, Sync.cs):** Plot.RemoveObject removes by the object's *current* UID, so an
object whose UID changed (or that went back to the game's pool) while on a plot leaves a stale entry; the next add of
that UID is the game's red "Plot x,y already contains object" box plus a throw half way through a Load.
P_ClientPlotNoDuplicate replaces such entries (the old object is removed after the batch if the new one kept the UID:
Sync.SweepOrphans); FreeUid sweeps plots even when nothing is registered. BuildingInPlace takes items the host put into a
building out of wherever our copy still has them (TakeInto) and re-keys any that still loaded with a temporary UID
(Rekey). A farmer's reload removes the items under it (HeldObjects), never "whatever owns that UID". A blueprint's Load
is marked (P_ClientFoundationLoading) so its building-to-be is kept, or anything else under its UID is cleared first.
**Nothing acts on the joiner (0.13.11, JoinerVisuals.cs):** Actionable.StartAction/UseAction/EndAction/AbortAction
are skipped on the joiner (a reloaded farmer re-ran an action's start: local adds, and m_DoingAction stuck, which made
GetActionFromObjectSafe refuse the joiner's clicks on that object). MachineFx notes particles made inside any
Converter.StartConverting on the joiner and removes them in Sync.QuietIdle / Sync.Destroy (EndConverting is not run
there: quests, badges, dropped ingredients). Scooters: the game shows m_Scooter only while walking its own path
(StartGoTo); the joiner draws its own copy while Sync.IsMovingOnClient.
**Particles and working machines (0.13.15):** ParticlesManager.Update counts the "destroy when empty" wait with
m_NormalDelta (0 on the joiner): it is on the effect clock now (a joiner slowed to 5 fps in an hour). Machines: in-place
loads only put a converter to idle (Sync.QuietIdleFor) when the host's "State" differs from ours, and P_ClientSameState
makes Converter.SetState(same state) a no-op while applying (from Converting to Converting it ran EndConverting and
StartConverting again: new effects at every update).
**Bot editor and linked programs (0.13.16):** Teach.EditingUid looks for the TeachWorker/SelectWorker state anywhere
in the stack (GameStateManager.GetState), not only on top: with EditArea pushed the bot was remade, and the editor's
m_CurrentTarget pointed at the deleted bot (TeachWorkerScriptEdit ignores every button and OnClickBack then).
Teach.GuardEditor (Sync.ClientFrame) re-points the editor, GameStateTeachWorker2 and the teaching target at the new
copy with the same UID, or closes the teach screen after 1 s if the bot is gone. WorkerInterpreter.Load on a joiner
keeps the host's HighInstructionsArray for linked bots (P_JoinerKeepHostProgram skips CopyLinkedScript's copy while
loading): Storage.AddBuilding re-points bots' programs at a stack, not WorkerScriptManager's scripts, so on the host
the two differ and the library's copy never matched.
**Milestones (0.14.0, Quests.cs):** QuestManager.AddEvent never runs on the joiner (P_JoinerQuestEvents). Events its
own screens make (Quests.FromScreens: teaching, search areas, bot/sign/group tabs, autopedia, build mode, camera) go
to the host batched ("qev", ExtraData sent as kind + int) and the host calls AddEvent with them; nothing else is
forwarded, because the host already counts everything that happens in the world (adding to that list double-counts).
The host sends the quests whose flags or event progress changed as Info "quests" (Quest.Save nodes, "c":1 when in
m_CompletedQuests), every 0.5 s, and every started/progressed quest to a peer once after its snapshot (not while
Peer.Hold). The joiner Quest.Loads them (keeping its own Seen/Pinned) and runs the private QuestCompleted(q, true) for
quests the host finished: ceremony, unlocks, follow-up quests. GetUnlockedObjects lists only objects still locked, so
the quest's unlocks are locked again just before (WorldState's "Locked" may have opened them first). WorldState no
longer sends the "Quest" section (QuestManager.Load reset everything and showed no ceremony). CeremonyManager.Update
and the ceremonies' Update methods run on real time on the joiner (P_JoinerCeremonyClock): m_CeremonyDelay counted
down with m_NormalDelta, so a joiner's queue never started a ceremony.
**Facing and stacks (0.13.12):** a farmer's state isn't saved, so the joiner's copy of its own character always looked
idle and faced the cursor; Look.CursorDriven allows it only when not moving and the host's yaw is one we asked for
(Look.HostTurning). The host's "mv" also goes out for a farmer turning in place (sentYaw). BuildingInPlace puts each
reloaded level back at its stack height (TileCoordObject.Load sets ground height). P_JoinerScriptNotYet: a bot linked
to a library program the joiner's library doesn't have yet loads without the error box.
**Screens and "the player" (0.13.9):** sync reloads a player engaged with a sign/machine, and the game's PostLoad
(Farmer.UpdateUniqueIDs) engages it again, which opens that object's screen for a FarmerPlayer engager: Menus.FromSync
skips screen opens during apply unless the host sent them (ClientOpen). Game code that means "the player" through
GetPlayers()[0] runs on the host for joiners too: P_PlayerOrder.First puts another player first for a call
(P_LearnFollowTeacher: a learning bot follows its own teacher). Bot editor "drop all"/"call" go to the host
(bot_drop/bot_call); a sign edited in the area editor is sent on its Apply (P_SignApply; name and area only), also when
the area belongs to a bot instruction linked to the sign (0.13.13: AreaIndicator.FinaliseCoords sets the sign's area).
GameStateEditArea.MakeHeldSignsSelectable walks CollectionManager's "Sign" list: dead entries (removed without StopUsing)
threw in OnDestroy and left the HUD buttons off; P_EditAreaSignsSafe skips/drops them, P_EditAreaCloseSafe restores the HUD.
**Hair colours (0.13.5, Hair.cs):** the game packs model textures into one atlas material (ModelManager.AdjustModel),
so a model part cannot be recoloured through its own material. FarmerPlayer's "Player" mesh keeps its 5 submeshes (the
transparent Face stops the merge); submesh 0 (252 indices) is the hair. In the real game (0.13.7 logs) the four solid
submeshes are merged into one (1476 indices, hair first) plus the face: Hair.Split makes a 3-submesh copy, checked by
vertex height. Joiners' characters get a copy of the atlas
material with a flat colour texture in that slot only; the copy copies "_Saturation" from the game's material each
frame (build-mode grey). **Looks (0.13.10):** the overalls are the next 210 merged indices (model file: "Dungarees",
submesh 1); Hair.Split checks their bounds and that no other triangle shares their vertices, reads their piece of the
atlas through a RenderTexture (the atlas isn't readable), recolours the blue cloth (brightness kept) into a small texture
and points those vertices' UVs at it in our copy of the mesh (4 submeshes: hair, overalls, rest, face). Looks 0-8 (0 =
the game's). **0.13.12:** hair and overalls are chosen apart (packed hair*16+overalls; no two players share a pair).
Host sends {"outfits":[[uid,hair,overalls],...]} (host's character included) on Msg.Info when it changes; joiners ask
with Msg.Input {"a":"outfit","part":"hair"|"overalls"|"both","i":n} (-1 = next free). Never name a message "look":
Feel.cs's {"a":"look","y":yaw} (where a joiner's character faces) is sent 5x a second. Config Player.Hair /
Player.Overalls remember the choice on each PC. Hair.Region reads the overalls' atlas piece at its height and at the
mirrored height (D3D render textures are stored upside down); the mirrored read's rows are already in texture order.
Trees: MyTree.Update runs on real time on the joiner only while Growing/GrowingFruit (P_JoinerTreeGrows), the timer
capped at 98% of the end so the joiner never finishes a tree itself. The joiner keeps
the list while the world loads (clearing it when managers were missing lost it for the session).
Testing patches outside the game (.NET Framework + HarmonyX) fails with "ECall methods must be packaged into a system
module" for any target that calls Unity internals; old working patches fail the same way there, so it proves nothing.

## The project

- **What:** AutonautsCoop, a BepInEx 5 + HarmonyX plugin that adds online co-op to Autonauts (Steam, Unity 2018.4.35f1, Mono).
- **Model:** the host is authoritative. A joiner loads the host's save from memory and mirrors it; its own simulation is frozen.
  - The joiner's input goes to the host as small JSON messages and is replayed there.
  - Changes come back as object save JSON, removals, movement, tile changes, animations and "world sections".
- **Transports:** TCP (port 27015) and Steam ISteamNetworkingMessages with friends-only lobbies.
- **Status:** alpha. Automated suites pass (see QA). Never tested yet on real Steam between two PCs, over the internet,
  or on real medium/large late-game saves.

## How updates reach GitHub (owner's setup)

- The owner (GitHub: Thanatozz) uses **GitHub Desktop**; the repository is cloned in their
  `Documents\GitHub\autonauts-coop-continued`. Write changed files into that clone (compare first: don't overwrite
  files the owner changed), commit, and let the owner push with **Push origin** if the session can't.
- Commit as `MJM_Dev <65843088+Thanatozz@users.noreply.github.com>` (the owner's own GitHub no-reply identity). Never
  use a real name or a private email.
- The remote `upstream` is Shocklinks/autonauts-coop; nothing is sent there.
- Releases: ask first; they are made on github.com with the zip `tools/package.sh` built.
- (Upstream's own owner used GitHub Desktop with clones in `D:\Documents\GitHub`; that setup is theirs.)

## Repos

| Repo | Role |
|---|---|
| `Thanatozz/autonauts-coop-continued` | This repo: code, tests, releases from 0.14.0 on. MIT. Code only, never game files. |
| `Shocklinks/autonauts-coop` | Upstream: the original mod, up to 0.13.0-Beta. |
| `Shocklinks/coop-anything` | Upstream owner's fork of the community hub `cranebeaker/coop-anything` |

The hub entry (the upstream owner's) and write-up are in PR **cranebeaker/coop-anything#112** (branch `game/autonauts`):
`data/directory.yaml`, regenerated `DIRECTORY.md`, `games/autonauts/README.md`, and `games/autonauts/NOTES.md`.
NOTES.md is the detailed per-version list of engine pitfalls: **read it before changing sync code.**

Hub rules (its AGENTS.md):
- No game files and no personal info (real names, emails, local paths with usernames).
- One game per PR, opened as a **draft**; the owner reviews the diff first.
- Run `python tools/build_directory.py` after editing `data/directory.yaml`.
- Sync the fork with upstream before changing the branch, or a stale `directory.yaml` deletes other people's entries.

Commits in the upstream repo and the hub were made as `Shocklinks <Shocklinks@users.noreply.github.com>`; this
repository's commits use the identity in "How updates reach GitHub" above.

## Source map (`src/`)

| File | What it does |
|---|---|
| Plugin.cs | BepInEx entry, `Version` constant, log file `BepInEx/coop.log` |
| Coop.cs | Session controller: host/client update loops, hello/version handshake, snapshot join, Info message dispatch, in-memory save loading (`MyFile` patches) |
| Net.cs | Peer, TCP peer (graceful close), NetHost/NetClient, gzip |
| Steam.cs | Steam wire, UDP stand-in wire (tests), WirePeer framing (60000-byte pieces), lobbies/invites |
| Sync.cs | Core sync: host scan/broadcast, client apply (in-place load, recreate), digest, input dispatch (`HostApplyInput`), player order |
| Scan.cs | Incremental change detection (movers every scan, hot/moved objects, a ring slice; round about 5 s) |
| Build.cs | Edit mode forwarding and per-joiner undo |
| Teach.cs | Bot teaching forwarding |
| Bots.cs | Edit locks, bot rename, inventory screen ops, inventory keys, UI rebind after rebuilds |
| Menus.cs | Building menus redirected to the engaging joiner: recipes, research, storage, signs, wardrobe, aquarium, catapult, spaceport |
| WorldState.cs | World sections (quests, unlocks, resources, day/night, scripts, groups, missions, wardrobe, planning, time), Session (leave / lobby ended), animations |
| Shared.cs | Sections both sides edit (script library, planning, groups): push whole section; bot-server bot ops; game speed |
| Groups.cs | Bot groups: replace with UI rebuild, group commands run on host |
| Persist.cs | Seats + stored ("parked") joiner characters in the host save; restore on rejoin |
| VersionCheck.cs | Refuse a joiner on a different mod/game version, with a reason |
| Extras.cs | Joiner autosave/quicksave block; bug report zip |
| Menu.cs | F8 window (settings, status, bug report); Menu.Toast -> NativeUI.Notify (plain box only without a HUD) |
| NativeUI.cs | Game-native UI: pause-screen Host/Invite/Stop buttons, main-menu Multiplayer button + join panel (RenameSign prefab), notices (WarningRollover prefab), ended box (GameStateConfirm) |
| NativeUITest.cs | UI test (COOP_UITEST=1, kit mode=ui): clicks through the buttons, screenshots BepInEx\coop_ui_*.png |
| Feel.cs | Joiner feel: real frame time for UI/camera (the sim clock is frozen), look-at-own-cursor, animators, buffered movement interpolation, whistle bot picking (bots held still, drawn bot under cursor) |
| Diag.cs | Diagnostics log `coop_diag.log` (clicks, actions and host outcomes, screens, 10 s stats, RTT via Msg.Echo, F7 mark); fake mouse for tests |
| Kit.cs, Soak.cs | Windows test kit support: save dir redirect, no Steam, bind address; scenario on an existing save |
| TestBot.cs, TestScript.cs, BigBase.cs, Multi.cs | Automated QA scenario (host/client bots), big-base stress test, three-player test |
| Four.cs | Four-player test: host + 3 game joiners (COOP_FOUR=1, COOP_TEST=client1..3, optional COOP_FOUR_SAVE); kit `mode=four` |
| kit/ | Windows test kit: RunTests.bat + kit.ps1 (two copies on the owner's PC, full/lag/own-save tests, results in kit\results) |
| test/protobot.py | A joiner that speaks the TCP protocol without the game (third player in COOP_MULTI; three game instances don't fit in sandbox memory) |

## Environment setup (cloud sandbox, Linux)

1. **Tools:**
   - Install: `wine` (9.x), `xvfb`, `dotnet-sdk-8.0`, `zip`. Roslyn comes with the SDK; `build.sh` calls `/usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll`. No NuGet needed.
   - Download BepInEx 5.4.23.5 win x64 (GitHub BepInEx releases, `BepInEx_win_x64_5.4.23.5.zip`) and extract it to a folder. SHA-256 seen before: `82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4`.
2. **Game copy:**
   - The owner's install is `B:\SteamLibrary\steamapps\common\Autonauts`. Read-only: never modify it; copy it into the sandbox through the linked-computer file tools.
   - Only the game files are needed, about 1 GB. Copy `Autonauts_Data/` and the top-level `.exe`/`.dll` files.
   - Never commit or upload game files anywhere.
3. **Decompiled source (optional, for reading the game's code):** ILSpy 9.1 `ICSharpCode.Decompiler` on
   `Autonauts_Data/Managed/Assembly-CSharp.dll`. Keep it private (sandbox only).

## Build, test, package

```bash
./build.sh "<game copy>" "<extracted BepInEx>" out                 # -> out/AutonautsCoop.dll
./test/run.sh "<game copy>" "<BepInEx>" <work dir> 2400              # TCP suite
COOP_TRANSPORT=udp ./test/run.sh "<game copy>" "<BepInEx>" <work> 2400  # Steam framing over UDP stand-in
COOP_BIG=1 ./test/run.sh "<game copy>" "<BepInEx>" <work> 1800      # big-base stress test (small map)
COOP_MULTI=1 ./test/run.sh "<game copy>" "<BepInEx>" <work> 1500    # 3 players: host + game joiner + test/protobot.py
COOP_LAG=150 COOP_JITTER=50 COOP_NOSTEAM=1 COOP_BIND=127.0.0.1 COOP_DATA_BASE=<work> ./test/run.sh ... 3000   # lag + kit switches
./tools/package.sh "<BepInEx>" out/AutonautsCoop.dll "0.14.0 Beta" AutonautsCoop-0.14.0-Beta.zip   # player download
```

Running the tests:
- The runs take 10 to 25 minutes. Start them in the background (`nohup ... &`) and poll the log for `SUMMARY`; tool calls time out after 10 minutes.
- Don't edit `src/` while a run is about to start its build.
- Results are in `<work>/{host,client}/BepInEx/coop_test_*.txt` and `coop.log`.

**Last kit results (0.12.36d, owner's PC):** full 116/116, BRAVO save 18/18 (7 joiner rebuilds). 0.12.37 not yet run;
four-player test not yet run.
**Last cloud results (0.12.1):** 112/112 TCP, 95/95 UDP, 113/113 TCP with 150+50 ms simulated lag and the kit switches, 11/11+5/5 own-save (soak) scenario, 15/15 three-player (0.11), 7/7 big-base.

Sandbox limits:
- Two medium-map game instances (about 3 GB each) get OOM-killed, so the big test uses a small map.
- When stopping runs, kill with `pkill -x Autonauts.exe`. Never `pkill -f` with a pattern that matches your own command line.

## Releasing a new version

1. Bump `Version` (and `Stage` if it changes) in `src/Plugin.cs` and its header comment.
2. Update `README.md`: the status line, the test counts, and the "what works" / "known issues" lists. Update `dist/README-COOP.txt` (the player readme) if features changed.
3. Build, then run TCP + UDP (and the big test if sync or performance code changed) until clean.
4. Commit and push to `main`. Tag `vX.Y.Z-Beta` while in beta (`Plugin.Stage`; plain `vX.Y.Z` once stable).
   MINOR for anything new, PATCH for fixes only, MAJOR 0 while in beta (README "Versions"). `Plugin.Version` stays
   numbers only (BepInPlugin parses it; the join check compares it); players see `Plugin.Shown` ("0.14.0 Beta").
5. Create a GitHub release for that tag with the zip from `tools/package.sh` attached; players download it from there.
6. Hub: no change needed for normal releases (the entry links to this repo). Update PR #112, or open a new hub PR
   after it merges, only for milestones: a status change, a real Steam test result, or a major feature or known issue.
   For that, also update `games/autonauts/README.md`/`NOTES.md` and the entry's `notes`/`checked` fields.

## Testing on the owner's PC (test kit)

- **Default workflow (owner's choice):** build in the sandbox, test on the owner's PC ("PC-Shock", left on). Cloud
  test runs only for what the kit doesn't cover yet (UDP/Steam framing, three-player).
- The owner runs `kit\Watch.bat` (or set it to start at login with `WatchAtLogin.bat`). To start a test, write a
  file `kit\requests\<name>.req` (lines `mode=full|save`, `save=<save name>`, `lag=`, `jitter=`) with the
  device commit tool; read `kit\requests\<name>.done`, then the results folder it names. `kit\watcher-status.txt`
  shows the watcher is alive. Put the new release zip in `kit\` first (the kit uses the newest one).
- Read `kit\requests\<name>.done` first: it carries the run's `digest.txt` (result, errors, last stats lines,
  joiner rebuilds by type, world-check differences with both sides' JSON at the first difference). Open the full
  logs only when the digest isn't enough.
- `build.sh` also runs `tools/PatchCheck.cs` (mono): every Harmony patch must resolve to exactly one game method.
  One missing or ambiguous target stops PatchAll and the mod silently does nothing in the game (happened in 0.12.19:
  an overloaded method). A file `kit\requests\cancel` stops a running test; the kit also stops by itself when
  player.log shows a HarmonyException.
- `action=shutdown` in a request shuts the PC down after the requests before it (only when the owner asks).
  The watcher restarts itself when watch.ps1 changes; kit.ps1 is re-read every run.

- The owner's linked computer has only a Linux VM shell: it can't run the Windows game. The kit does instead.
- Put the release zip in `kit\` (gitignored) and have the owner double-click `kit\RunTests.bat`.
- Results land in `kit\results\<date>-<mode>\` (gitignored): `summary.txt`, both sides' `coop_test_*.txt`, `coop.log`,
  `coop_diag.log`, Unity `player.log`. Read them through the linked folder.
- The sandbox runs ~2 fps under Wine: tests that need N frames must count frames, not seconds.
- Real saves can use Steam Workshop (Lua) mods; the kit's copies still load them. Settlement mode has Folk inside
  huts (nested JSON) and a Transmitter that makes local, non-savable rewards: watch for objects the joiner creates
  on its own taking host UIDs.
- The sandbox can't hold two large-map copies for long (the joiner gets OOM-killed after ~5 min); use the kit.
- `coop_diag.log` is the first place to look in a real-session bug report: "send"/"from" lines pair each joiner
  action with the host's outcome, "rebuilt"/"didn't match" lines show sync churn, "stats 10s" lines show fps/RTT.

## Open work (priority order)

- Shared sections (Shared.cs): SectionLocks, one editor per section; HostIncoming refuses a push from a non-holder
  and answers {"srevert"}. Pushes are allowed while nobody holds the section (upload + link in one frame).
- Host scan (Scan.cs): movers by fingerprint (no tile; full every 8 s, every scan while locked/open); still objects
  by StaticFp (reflection over a field whitelist) every 4 s, full every 60 s. Stable() strips movers' own TX/TY and
  workers' "Instruction"; current lines go in "ip" next to "mv".
- Joiner apply: SplitUp() takes "up" elements as raw text; UpsertRaw skips matches before parsing.
- Section locks are change-based (SharedSection.LockTick: hash per tick while open; hold 5 s after the last change).
  Scripts has no lock (0.12.36): SharedSection.Merge = Library.Merge. The joiner's push carries "b" (the host copy it
  edited from); the host 3-way merges per script/folder UID (only entries the pusher changed; both changed -> host's
  kept and the pusher gets a "wasn't kept" note; a new entry with a taken UID gets a fresh one).
- Host first join: Scan.Warm fills the scan cache a few ms per frame while nobody is connected (the first join's
  flush was a full save of every object, ~175 ms on BRAVO). WorldState sections in Backoff slow to 4 s while unchanged.
- Scan hot objects (changed in the last 3 s): re-saved only when StaticFp changes or once a second.
- Join snapshot (Coop.SendSnapshot): flush without Scan.Full, capture on the main thread, gzip on a thread;
  Peer.Hold + Peer.Deferred keep the broadcasts made meanwhile and send them right after the snapshot.
- Joiner in-place reloads (0.12.37): converters are put back to Idle before Load (Sync.QuietIdle; a Converting ->
  Converting SetState ran EndConverting on the copy: ingredients destroyed, stage counted, mod callback fired).
  Blueprint Stage is set after Load (the game caps it at stages-1). Carry lists drop items no longer under the farmer.
  Sync.No() logs why a building fell back to a rebuild. Diag.TestWork() keeps test checksums out of frame stats.
- Joiner: P_ClientNoModWorldWrites blocks world-changing Mod* calls; LateCheck re-saves unverified in-place updates
  1.5 s later.
0. Garbage (GC pauses, ~200 ms each on a big save): host mod garbage ~8 MB/s (mostly re-saving objects to check
   them), joiner apply ~14 MB/s (parsing host JSON and re-serializing each object). Next ideas: per-type cheap
   fingerprints for the background round; apply host JSON without the parse/ToString round trip. Blueprints and huts
   update in place since 0.12.35/36 (blueprints keep their building-to-be; P_ClientKeepNewBuilding).
   Workshop (Lua) mods run on the joiner too: ModStorage writes are blocked there (0.12.24); other mod APIs that
   change the world (spawn objects, move bots) may still act locally (the digest removes extras).

0a. Native UI notes (0.12.38): layouts were checked from kit screenshots at 1280x720 (pause buttons in the free strip
   right of the Planet Scan panel; other aspect ratios not checked). "Invite Friends" needs Steam, so the kit (no
   Steam) never shows it. Bot lock labels ("Being programmed by NAME", Locks.OnGUI) are still IMGUI. Starting a new
   world ~2 s after the title screen appears fails in world generation (map preview in progress): tests start at once.
0b. Joiner hitch (noted 0.12.37, not yet investigated): ~200 ms frame about every 100 s on BRAVO ("apply max ~190-211 ms"
   in the joiner's 10 s stats; also in 0.12.36). Not a GC frame. Likely one large batch (periodic full round/digest).
0c. Rejoin duplicate-UID bug (0.12.37, BRAVO four-player run): right after a rejoin snapshot, a converter update whose
   ingredient was just taken from a bot hit "same key" in Plot.AddObject; the ingredient got a local UID (1e9+), the
   building was rebuilt, the extra removed by the digest ~3 s later. Self-heals; root cause open.
1. A real Steam session between two PCs. Collect the F8 bug report zip from both sides.
2. Real medium/large late-game saves: join time, host frame cost.
3. Three or more real game clients at once (tested: host + one game joiner + the protocol bot).
4. Rough edge: shared editors (library, planning, groups) are last-write-wins.
