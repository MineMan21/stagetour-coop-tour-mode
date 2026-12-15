# CLAUDE.md

BepInEx 6 (IL2CPP, be.793) mod that adds 2–4 player **local** co-op to Stage Tour's Tour Mode.

- Full brief and ground rules: [PLAN.md](PLAN.md). Read section 3 (ground rules) before you change anything.
- Current phase and decisions: [PROGRESS.md](PROGRESS.md). Phase 0 findings: [RECON.md](RECON.md). Tour runtime model: [TOUR_MODEL.md](TOUR_MODEL.md).
- Tour Mode is called `Campaign` in the game code (`RebirthClient.*`, `RebirthCommon.*` interop assemblies).
- Work one phase at a time. At the end of a phase, commit and stop for human review.
- Never commit game binaries, `dump/`, `interop-src/` or `recon-out/`. They are gitignored.
- Every Harmony patch must be listed in `HOOKS.md`.
- No networking code. Never let co-op runs submit to leaderboards.
- If a fact can only be checked at runtime, add it to the open questions. Don't guess.
