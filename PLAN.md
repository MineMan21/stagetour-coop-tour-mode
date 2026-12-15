# Stage Tour Local Co-op Tour Mode Mod: Project Brief and Phase Plan

You are working on a BepInEx mod that adds **local co-op** (2 to 4 players on one PC, each with their own controller or instrument) to **Tour Mode** in **Stage Tour** (RedOctane Games, released Dec 10 2026). Tour Mode ships as single-player only. Other modes (Quickplay etc.) already support **local band play** for up to 4 players on one machine. The goal is to reuse that existing local band system (player slots, input-device assignment, multiple note highways, per-player scoring) inside Tour Mode.

**Online multiplayer is out of scope.** This mod adds no networking. Don't touch the game's online service.

Work **one phase at a time**. At the end of each phase, write the deliverable, commit, and **stop for human review**. Do not start the next phase until told to.

---

## 1. Known facts

- **Engine:** Unity, IL2CPP build. Managed code lives in `GameAssembly.dll` + `StageTour_Data/il2cpp_data/Metadata/global-metadata.dat`.
- **Mod loader:** BepInEx 6 bleeding edge **be.793** (`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0`). It is installed and working. `BepInEx/interop/` has been generated and includes `Assembly-CSharp.dll`. About 13.8k method bodies were unstripped and about 2.5k failed.
- **Known log warning:** `Class::Init signatures have been exhausted, using a substitute!` This is normal for now. Only revisit it if plugins crash.
- **Prior art:** a community mod, StageTourRemapper (codeberg.org/OR3OTHUG/StageTourRemapper), is a BepInEx 6 IL2CPP C# plugin that works with the game's controller, guitar, drum and keyboard bindings. It's useful as a reference for project setup **and for how the game handles input devices**.
- **Tour Mode design:** a roguelite run with branching paths, varying setlists, challenges, gameplay modifiers, and powers or items in a loadout. It also has a "Signature Sound" and crowd-demand targets.
- **Online features:** the game has online leaderboards. Modded runs must never submit to them.

## 2. Environment

| | |
|---|---|
| OS | Bazzite Linux (immutable Fedora, KDE Plasma on Wayland) |
| Game build | **Windows build forced through Proton** (not the native Linux build) |
| Game path | `"/home/xontko/.local/share/Steam/steamapps/common/STAGE TOUR"` |
| Launch option | `WINEDLLOVERRIDES="winhttp=n,b" %command%` |

**Bazzite notes:** the host OS is read-only. Don't use `rpm-ostree` to install dev tools. Put the .NET SDK, ilspycmd, Cpp2IL and similar tools in a **distrobox** (for example Fedora or Ubuntu) or in user-local installs. Build output (the plugin DLL) is copied into `BepInEx/plugins/` on the host.

**Future platform support:** the mod will eventually need to work on **Windows 11** (native Windows, same game build, same BepInEx build). **This is not a current goal.** Don't spend time testing or packaging for Windows now. Just avoid choices that would make it hard later: no Linux-specific paths or shell calls inside the plugin itself, and keep build and deploy scripts in `tools/` so Windows equivalents can be added later.

## 3. Ground rules

1. **Never modify the game folder** except to copy built plugins into `BepInEx/plugins/` (from Phase 1 on), and only when told to.
2. **Never submit scores to the online leaderboards** from modded sessions. Find the upload path and block it in co-op Tour runs.
3. **No networking.** Don't add network code or alter online session behavior.
4. Prefer **few, well-documented Harmony patches** over many scattered ones. Game updates will break hooks, so every hook must be listed in `HOOKS.md` with class, method, signature, and why.
5. Ask before downloading tools. Use official GitHub releases only.
6. Commit at the end of each step with clear messages. Keep `README.md` (setup and install) and `PROGRESS.md` (phase status and decisions) current.
7. When you can't verify something statically (which object is alive, what a field holds at runtime), **don't guess**. Add it to the open questions for the human to check in-game with UnityExplorer.

## 4. Repository layout (target)

```
stagetour-coop/
  CLAUDE.md          # short pointer to this brief and current phase
  PLAN.md            # this file
  PROGRESS.md        # phase status, decisions, answered questions
  RECON.md           # phase 0 output
  HOOKS.md           # every patched method, kept current
  dump/              # Il2CppDumper/Cpp2IL output (gitignored if large)
  interop-src/       # decompiled interop assemblies (gitignored if large)
  src/StageTourCoop/ # the plugin (C#, BepInEx 6 IL2CPP)
  tools/             # helper scripts (build, deploy to game folder)
```

---

## 5. Phases

### Phase 0: Recon (read-only, no mod code)

1. Get Il2CppDumper or Cpp2IL working. Dump `GameAssembly.dll` + `global-metadata.dat` into `./dump` (`dump.cs`, `script.json`). If the metadata appears encrypted or obfuscated, **stop and report**.
2. Decompile `BepInEx/interop/*.dll` (especially `Assembly-CSharp.dll`) with ilspycmd into `./interop-src` so it can be grepped.
3. Identify any **anti-cheat**. Briefly note the online stack, but only so it can be avoided.
4. Find candidate classes and methods for:
   - **Local players:** player slots or profiles, joining and leaving, assigning an input device (controller, guitar, drums, mic, keyboard) to a player, and instrument and difficulty selection per player
   - **Multiple highways:** how gameplay spawns and lays out 2 to 4 note highways, and per-player HUD, score, streak and fail state
   - Tour run state: seed, map or branches, current node, setlist, modifiers, powers or items, crowd demand, band lineup, Signature Sound
   - The **gig launch** from Tour (how a node starts a song) and **result handling** (how the score comes back)
   - The Quickplay **band song launch** path and the "song config" object handed to gameplay
   - Whether Tour gigs and Quickplay songs use the **same gameplay scene or config type**
   - Leaderboard and score **upload**
5. **Deliverable:** `RECON.md` with the anti-cheat finding, candidate classes and methods with signatures for each area, and a numbered list of **open questions for UnityExplorer**.

**STOP for review.**

### Phase 1: Map Tour Mode at runtime

1. Set up the plugin project (`src/StageTourCoop`) targeting BepInEx 6 IL2CPP be.793. Use the remapper's `.csproj` as a reference. Add a build script and a deploy script that copies the DLL into `BepInEx/plugins/`.
2. Write a **logger plugin** that uses Harmony postfixes on Tour transitions (run start, node select, gig start, gig end, reward pick, run end) to dump the relevant state to the BepInEx log and to a JSON file.
3. Add a **config toggle** (BepInEx config) so the logger can be turned off.
4. **Deliverable:** a working logger, `HOOKS.md` started, and `TOUR_MODEL.md` describing the Tour state model and its lifecycle, based on real logs the human sends back.

**STOP for review.**

### Phase 2: Map local band play

1. Add logging hooks for a local Quickplay band session: player join and leave, device-to-player assignment, instrument and difficulty per player, the band song-launch call, the song config object, highway spawning, and per-player score and fail reporting at song end.
2. Confirm the **integration seam**: what Tour's solo gig launch passes vs. what a band launch passes, and the minimum change that makes a Tour gig start with N local players.
3. Check whether Tour gameplay modifiers and powers are applied **per player or globally**, and whether they assume a single highway or player index.
4. **Deliverable:** `BAND_MODEL.md` describing the local player and session lifecycle, the song-launch API, the config object and score flow, with a recommended integration approach and its reasoning.

**STOP for review. The human picks the integration approach.**

### Phase 3: MVP, co-op gigs

1. Add a way to **set up the band for a Tour run**: either reuse the game's existing band/join screen before the run starts, or a minimal mod screen if that's not reachable. Players 2 to 4 join with their own devices and pick instrument and difficulty.
2. Patch the Tour gig launch: **if more than one local player has joined**, launch the Tour's chosen song and its modifiers through the **band song-launch path** with all joined players.
3. Patch result handling so the **band's combined result** feeds back into Tour scoring.
4. **Block leaderboard upload** for co-op Tour runs.
5. Fail safe: if anything is missing (players gone, unexpected state), fall back to normal solo behavior and log why.
6. **Deliverable:** the ability to play a full Tour run as a local 2-player band. Update `README.md` with install steps and a test checklist (including mixed devices, such as a guitar plus a gamepad).

**STOP for review and a real 2-player test.**

### Phase 4: Co-op Tour flow

1. **Menu control:** decide and implement who drives the Tour map and choice screens. The default is Player 1 leads, and other players can also navigate. Make it configurable.
2. Optional **voting** for branch and reward choices: each player picks with their own device, majority wins, Player 1 breaks ties. Make it configurable and off by default.
3. Allow **joining and leaving between gigs** without ending the run.
4. Show which players are in the band on the Tour map.
5. **Deliverable:** a smooth co-op flow for a whole run. Document the behavior in `README.md`.

**STOP for review.**

### Phase 5: Balance and polish

1. **Scale crowd-demand and score thresholds** for band size. Thresholds were tuned for one player, so 2 to 4 combined scores will trivialize them. Make the scaling configurable.
2. Decide on and implement **powers and items**: shared band pool vs. per-player.
3. Define the **fail rules**: what happens if one player fails a song (band fail vs. carry).
4. Add in-game indicators, such as a "Co-op Tour" label and player count.
5. Write an **update-resilience pass**: verify every hook in `HOOKS.md`, add startup checks that disable the mod cleanly (with a log message) if a hooked method is missing after a game update.
6. **Deliverable:** a release build, changelog and final README.

### Later (not now): Windows 11 support

Test and package the mod on native Windows 11 with the same game and BepInEx builds. Add Windows build and deploy scripts to `tools/` and Windows install steps to `README.md`. Do this only when told to.

---

## 6. Known risks

- **Game updates:** the game is brand new and has a live-service roadmap (frequent patches, free mode updates, quarterly content). Expect hooks to break, and keep them few and documented.
- **Single-player assumptions in Tour code:** Tour logic may hardcode player index 0 or a single highway. Recon should find these assumptions early.
- **Input handling under Proton:** multiple controllers or instruments may enumerate differently under Proton/Steam Input than on Windows. If device assignment looks odd, check Steam Input settings before patching code.
- **Official co-op Tour:** RedOctane has said new modes and features will arrive in free updates, so co-op Tour could become official. Check their announcements before big investments.
- **IL2CPP limits:** some method bodies failed to unstrip, so for those the logic must be read from native code (Ghidra + Il2CppDumper's `script.json`) or observed at runtime.

## 7. How to work with the human

- The human tests in-game. You can't see the game running, so ask for specific log output, UnityExplorer findings or screenshots when you need them.
- When you ask for runtime checks, make them concrete: "In UnityExplorer, search for objects of type X while on the Tour map and tell me the value of field Y."
- Keep each phase's report short: what you found, what you built, what you need from them, and what's next.
