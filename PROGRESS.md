# Progress

## Phase status

| Phase | Status |
|---|---|
| 0. Recon | **In progress.** Tooling written; waiting for the human to run it on the game machine |
| 1. Map Tour Mode at runtime | Not started |
| 2. Map local band play | Not started |
| 3. MVP co-op gigs | Not started |
| 4. Co-op Tour flow | Not started |
| 5. Balance and polish | Not started |

## Phase 0 log

### Step 0: repo scaffold and recon tooling (done)

The coding agent runs in a cloud container that can't see the game folder, so Phase 0 is split in two:

1. The human runs `tools/phase0/` in a distrobox on the game machine. See the README.
2. The human sends back `recon-out.tar.gz`. It contains signatures only, plus the environment scan. The agent writes `RECON.md` from it.

What the scripts produce:
- `recon-out/metadata-check.txt`: magic, metadata version and a string-table check. The dump script **stops** if the metadata looks encrypted, as step 0.1 requires.
- `recon-out/environment.txt`: anti-cheat file scan, native plugins, online and input middleware, the Unity version, and the BepInEx log head and warnings.
- `recon-out/types.tsv`: every type in the decompiled interop assemblies.
- `recon-out/candidates/<area>.md`: types matching each recon area, with member signatures.
- `recon-out/member-hits.md`: members anywhere whose names suggest player index or count, song or gig launch, results, or leaderboard upload.
- `recon-out/obfuscation.txt`: the share of placeholder (obfuscated) names.

The scripts were tested here against a synthetic fake game folder and synthetic interop-style C#. They have **not** been run against the real game yet.

## Decisions and notes

- **Dev box:** Ubuntu 24.04 distrobox, with .NET 8 and python3 from Ubuntu's own packages. Ubuntu was picked over Fedora because the `ubuntu:24.04` image tag and the `dotnet-sdk-8.0` package name are stable.
- **Dumpers:** Cpp2IL (diffable-cs output) is the primary dumper. Il2CppDumper's last release supports metadata only up to v29, so the script skips it on newer metadata. If Ghidra symbol import (`script.json`) is needed for v31+ metadata, pick a tool then.
- **The interop code holds signatures, not logic.** The decompiled interop assemblies contain wrapper stubs that call into native code. The "13.8k unstripped" count in the BepInEx log most likely refers to Unity engine methods restored by Il2CppInterop, not game logic. So Phase 0 gives types, fields and signatures. Logic will come from runtime logging (Phase 1 and 2), Cpp2IL's analysis output, or Ghidra where needed.
- **Evidence the metadata isn't encrypted:** BepInEx be.793 already generated the interop assemblies (with Cpp2IL), which needs readable metadata. `check_metadata.py` confirms this directly.

## Needs human decision

1. **Approve the tool downloads** in `tools/phase0/01-get-tools.sh`:
   - Cpp2IL, newest release from github.com/SamboyCoding/Cpp2IL (Linux build). Set `CPP2IL_TAG` to pin a version.
   - Il2CppDumper, newest release from github.com/Perfare/Il2CppDumper (net6 build). It's optional; skip it with `SKIP_IL2CPPDUMPER=1`.
   - **ilspycmd from NuGet** (`dotnet tool install --global ilspycmd`). This is an exception to the "GitHub releases only" rule: icsharpcode publishes ilspycmd as a dotnet tool on NuGet, not as a GitHub release asset. If you don't approve, set `SKIP_ILSPYCMD=1` and we rely on Cpp2IL's output alone.
   - The `ubuntu:24.04` container image and Ubuntu's `dotnet-sdk-8.0` package.
2. **How to hand over results.** Uploading `recon-out.tar.gz` to the chat is preferred. Committing it to the repo is possible, but it contains game type and member names.
