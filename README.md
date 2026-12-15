# Stage Tour: Local Co-op Tour Mode (BepInEx mod)

Adds 2 to 4 player **local** co-op (one PC, one controller or instrument per player) to Stage Tour's Tour Mode by reusing the game's existing local band system. No online play. Co-op runs never submit to leaderboards.

**Status:** Phase 3 (MVP co-op gigs) is done and signed off. Phase 4 (co-op Tour flow), plugin 0.4.0: the per-player part picker, waiting for its first test. The research loggers from Phases 1–2 are still included. See [PROGRESS.md](PROGRESS.md) and [PLAN.md](PLAN.md).

## Requirements

- Stage Tour. On Linux, the **native Linux build** is recommended: guitars work there without Proton passthrough. The Windows build also works (natively, or through Proton).
- BepInEx 6 bleeding edge **be.793** for Unity IL2CPP x64 (`linux-x64` or `win-x64` to match the game build), with `BepInEx/interop/` already generated (start the game once with BepInEx installed)

### Native Linux build (Steam)

1. Stage Tour → Properties → Compatibility: force **Steam Linux Runtime**, so Steam downloads the Linux build.
2. Unzip `BepInEx-Unity.IL2CPP-linux-x64-6.0.0-be.793+*.zip` into the game folder, then `chmod +x run_bepinex.sh`.
3. Launch options: `./run_bepinex.sh %command%`
4. **Required workaround:** in `BepInEx/config/BepInEx.cfg`, under `[Logging]`, set `UnityLogListening = false`. Without it the game crashes right after the `Class::Init signatures have been exhausted` warning (known upstream issue, BepInEx/BepInEx#474). The config file only appears after the first launch, so this first launch crashes.
5. Keep Steam Input disabled for the game, and install the udev rule in `tools/linux/` so the game can read the guitars' raw HID devices.

To see crash output, append `> ~/stagetour-console.log 2>&1` to the launch options.

### Windows build under Proton

Launch option: `WINEDLLOVERRIDES="winhttp=n,b" %command%`. For guitars, see the troubleshooting section below.

## Phase 0: recon tooling (Linux)

These scripts only **read** the game folder. They write to `dump/`, `interop-src/`, `recon-out/` and `.tools/` in this repo. All of those are gitignored because they hold decompiled game code or downloaded tools.

1. Optional: if your game isn't at `~/.local/share/Steam/steamapps/common/STAGE TOUR`, copy `tools/local.env.example` to `tools/local.env` and set `GAME_DIR`.
2. On the host, create the dev box (Ubuntu 24.04 with .NET 8, python3, curl, unzip):
   ```bash
   tools/phase0/00-setup-distrobox.sh
   ```
3. Enter the box and download the tools (Cpp2IL, Il2CppDumper and ilspycmd; see the script header for sources):
   ```bash
   distrobox enter stagetour-dev
   ```
   ```bash
   tools/phase0/01-get-tools.sh
   ```
4. Still in the box, from the repo root, run everything:
   ```bash
   tools/phase0/run-all.sh
   ```
   Or run the steps one at a time:

   | Script | What it does |
   |---|---|
   | `04-scan-environment.sh` | Lists anti-cheat files, native plugins, online and input middleware, the Unity version, and the BepInEx log head and warnings |
   | `02-dump.sh` | Checks that `global-metadata.dat` isn't encrypted (and **stops** if it is), then runs Cpp2IL and Il2CppDumper (Il2CppDumper only if the metadata version is 29 or lower) |
   | `03-decompile-interop.sh` | Runs ilspycmd on `BepInEx/interop/Assembly-CSharp.dll` and the other non-Unity, non-System assemblies |
   | `05-extract-and-pack.sh` | Builds a signatures-only index (no method bodies) and packs `recon-out.tar.gz` |
5. Send `recon-out.tar.gz` back for analysis.

## Building and installing the plugin (Linux, in the distrobox)

Needs the .NET 8 SDK (the plugin targets `net6.0`, which the .NET 8 SDK can build). The game must have BepInEx be.793 installed and have been started once, so that `BepInEx/interop/` exists.

```bash
tools/build.sh
```
```bash
tools/deploy.sh
```

`build.sh` reads the game path from `GAME_DIR` (default `~/.local/share/Steam/steamapps/common/STAGE TOUR`, or set it in `tools/local.env`). `deploy.sh` copies `StageTourCoop.dll` to `BepInEx/plugins/StageTourCoop/`. To uninstall, delete that folder.

### Configuration

After the first run, edit `BepInEx/config/stagetour.coop.tourmode.cfg`:

| Section | Key | Default | Meaning |
|---|---|---|---|
| General | Enabled | true | Master switch. When false, no patches are applied |
| Logging | TourLogger | true | Phase 1 research logger (read-only) |
| Logging | WriteJsonFile | true | Also write events to `BepInEx/StageTourCoop/logs/tour-*.jsonl` |
| Logging | LogStateToBepInExLog | true | Write full state dumps to `LogOutput.log` (otherwise only event names) |
| Logging | TraceHooks | true | Write a `{"trace": ...}` line to the JSON log when a hook is entered, before it reads game state (locates native crashes) |
| Logging | BandLogger | false | Phase 2 research logger (read-only): join/leave, devices, per-player settings, band launch, fails, per-player results. Needs TourLogger. Off since 0.3.3: it crashed the game at boot |
| Coop | Enabled | true | Local co-op in Tour gigs (Phase 3). Only works while the game is offline (not logged in) |
| Coop | BandFailRule | true | Co-op fail rule (like Quickplay no-fail): a player whose meter hits zero is out for the rest of the song; the gig is lost only when every player is out. False = the Tour's rule (one fail ends the gig) |
| Coop | ScoreDivideByPlayers | true | Divide the score a co-op gig adds to the Tour by the number of players |
| Coop | ChallengesTopLeft | true | In co-op gigs, move the challenges panel to the top-left corner so it doesn't cover highways |
| Coop | ChallengesOffsetX / ChallengesOffsetY | 40 / 40 | Distance of the challenges panel from the left and top edges of the screen |
| Coop | ChallengesScale | 1 | Size of the challenges panel in co-op gigs (1 = the game's size) |
| Coop | Achievements | true | Let achievements run after a co-op gig. False skips them in co-op gigs |
| Coop | PartPicker | true | With 2+ players, the Tour's part list asks for each player's part in turn ("Player 1's part", "Player 2's part", ...). False: players 2–4 play their profile's part |
| Coop | OutMeterNoGain | true | Also set an out player's meter to "failed" so it doesn't refill at all (works since 0.3.6). False keeps only the per-frame reset to zero, which flickers |
| Hooks | `<PatchClassName>` | true | One switch per hook (e.g. `Tour_NextGameState`). Turn one off to rule it out after a crash; see HOOKS.md |

## Playing Tour co-op (plugin 0.4.0)

1. **Keep the game offline** (not logged in; "Authorization failed" is fine). Co-op switches itself off while the game is logged in, so co-op scores can never reach a leaderboard.
2. Start or continue a Tour with player 1 as usual.
3. Join extra guitars or gamepads **on the Tour timeline** (up to 4 players). Entering Tour mode from the main menu with 2+ players joined crashes with `[Hooks] Coop_TourEntry = true` (0.3.2), so set it to `false`. If the "single player only" message pops up, just dismiss it: the player stays joined.
4. Pick the gig as usual. The part list then asks for **"Player 1's part"**, then **"Player 2's part"**, and so on: anyone can press the buttons. Player 1's part is the Tour's part (crowd goals and the score base follow it). Going back to the song list starts the picks again. With `[Coop] PartPicker = false`, players 2–4 play the part set in their own profile.
5. Everyone plays at the **Tour's difficulty**.
6. Fail rule: a player whose meter hits zero is **out for the rest of the song** (their meter can't be refilled). When every player is out, the gig fails and the Tour ends, as in solo.
7. The score the gig adds to the Tour is divided by the number of players (the results screen shows the divided score as PERFORMANCE).
8. The challenges panel moves to the top-left corner in co-op gigs.

If anything goes wrong at gig launch, the mod removes players 2–4 and the gig runs solo. The log line `coop_fallback_solo` says why. To turn co-op off, set `[Coop] Enabled = false`.

### Phase 4 test checklist (plugin 0.4.0)

Build and deploy 0.4.0 first (see above). Keep the game offline. Player 2 joins on the Tour timeline.

**Part picker**
- [ ] Pick a song with 2 players joined. The part list title says "Player 1's part". Pick a part: the title changes to "Player 2's part" and the list stays open.
- [ ] Pick player 2's part. The picker closes and the Tour goes on as usual (Lounge / "Let's rock").
- [ ] In the gig, each player has the part they picked (try different ones, e.g. player 1 rhythm, player 2 lead).
- [ ] The crowd goals and the timeline show player 1's part.
- [ ] Go back to the song list halfway through the picks, then pick a song again: it starts over at "Player 1's part".
- [ ] With only player 1 joined, the part list works exactly as before (no "Player 1's part" title).

**Joining and leaving between gigs**
- [ ] Between two gigs, player 2 leaves (however the game lets a player drop out). The next gig runs solo without errors and the run goes on.
- [ ] Player 2 joins again on the timeline. The next gig is co-op again.

Send the same logs as before.

### Phase 3 test checklist (plugin 0.3.7, done)

Build and deploy 0.3.7 first (see above). Keep the game offline. Tick each line and note anything odd (what you saw, which player, roughly when).

**Joining**
- [ ] Join a second guitar on the Tour timeline. No "single player only" dialog; the player stays joined.
- [ ] ~~Join both guitars in the main menu, then open Tour mode.~~ Crashes in 0.3.2 (PROGRESS Phase 3 step 5). Skip, with `[Hooks] Coop_TourEntry = false`.
- [ ] The same with a gamepad as player 2 (**mixed devices: guitar + gamepad**).
- [ ] Optional: a third player, then 4 if you have the devices.

**Gig launch**
- [ ] Start a gig with 2 players. Both highways appear.
- [ ] Player 1 has the part picked in the Tour; player 2 has their profile's part.
- [ ] Both players are on the Tour's difficulty.
- [ ] Both players' notes are scored (watch both scores go up).

**Fail rules**
- [ ] Player 2 stops playing until their meter hits zero, then plays again. The gig keeps going, and player 2's meter **stays at zero** for the rest of the song, without flickering up (0.3.5 flickered).
- [ ] The next song, player 2's meter works normally again.
- [ ] On a later gig, **both** players stop playing. When the second one hits zero, the gig fails at once and the Tour ends as usual, without quitting from the pause menu (0.3.5 played on). Only do this when you're ready to lose the run.

**Score and results**
- [ ] Finish a gig with 2 players. Note the band score at the end of the song and the Tour score before and after the results screen.
- [x] The gig is awarded **and** the Tour moves on to the next gig (works since 0.3.5).
- [ ] On the results screen, PERFORMANCE is band score ÷ players, PREVIOUS is the Tour score before the gig (0 on the first gig), and TOTAL = PREVIOUS + PERFORMANCE. 0.3.5 showed a huge PREVIOUS number.
- [ ] The results screen and the Tour timeline after the gig look normal; you can pick the next gig.

**HUD**
- [x] The challenge cards sit in the top-left corner and cover no highway (works since 0.3.7). If it's in a bad spot, change `[Coop] ChallengesOffsetX/Y`.
- [ ] Play 2–3 gigs in a row as a band, including the shop between gigs.

**Safety**
- [ ] `LogOutput.log` has no `[coop] ... threw` warnings and no `score-upload stream` error.
- [ ] A solo Tour gig (only one player joined) still works as before.

Send the newest `BepInEx/StageTourCoop/logs/tour-*.jsonl`, `BepInEx/LogOutput.log`, the game's `Player.log` and `~/stagetour-console.log`. If the game crashes, the last `{"trace": ...}` line in the JSON log names the hook; turn that hook off under `[Hooks]` and retry.

## Troubleshooting: guitars show up as gamepads (Linux, Proton)

This only applies to the Windows build under Proton. Under Proton the PS3 dongle was unreliable (it stopped working after a reboot), and the Bluetooth Jaguar only worked for about one launch after each re-pair. The native Linux build avoids all of this.


PS3, Wii and PS4/PS5 instruments are HID devices. Proton hides their identity unless it passes them through raw:

1. In Steam, set Stage Tour → Properties → Controller → **Disable Steam Input**.
2. Let your user open the guitars' raw devices with the rule in `tools/linux/70-stagetour-guitars.rules` (see the comments in that file for install and removal). Check with `ls -l /dev/hidraw*`: the guitar nodes should show a `+`.
3. Add the guitars' vendor/product IDs to the launch options:
   ```
   WINEDLLOVERRIDES="winhttp=n,b" PROTON_ENABLE_HIDRAW=0x12ba/0x0100,0x0e6f/0x0173 %command%
   ```
   To find other devices' IDs, read `HID_ID` in `/sys/class/hidraw/*/device/uevent` (format `bus:vendor:product`).

## Repository layout

```
CLAUDE.md      short pointer for the coding agent
PLAN.md        project brief and phase plan
PROGRESS.md    phase status, decisions, answered questions
HOOKS.md       every patched method
RECON.md       Phase 0 findings
TOUR_MODEL.md  Tour state model and run lifecycle (Phase 1, from real logs)
BAND_MODEL.md  local band play and the co-op integration seam (Phase 2)
tools/         build, deploy and recon scripts (Linux now; Windows equivalents later)
src/           the plugin
```
