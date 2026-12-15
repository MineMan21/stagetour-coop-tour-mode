#!/usr/bin/env python3
"""Build a compact, signatures-only index of the decompiled interop code.

Input : interop-src/ (ilspycmd -p output of the BepInEx interop assemblies)
Output: recon-out/types.tsv              every type: assembly, namespace, kind, name, base, file
        recon-out/candidates/<area>.md   matched types with their member signatures
        recon-out/member-hits.md         members in other types whose name matches a strong keyword
        recon-out/obfuscation.txt        how many names look like Il2CppInterop's obfuscated placeholders

Only declarations are written, never method bodies, so the output stays small
enough to send back for analysis.

Usage: extract_candidates.py <interop-src> <recon-out>
"""
import os
import re
import sys
from collections import defaultdict

# Area -> regexes matched against type names (case-insensitive).
AREAS = {
    "local-players": [
        r"player(slot|profile|manager|join|input|device|config|setup|info|data|index|controller|assign)",
        r"localplayer", r"band(member|setup|lobby|manager|config|slot)?", r"lobby", r"join",
        r"inputdevice", r"devic(e|es)assign", r"instrument", r"difficulty", r"gamepad",
        r"controller(type|manager|assign)", r"rewired", r"usermanager", r"profile",
    ],
    "highways": [
        r"highway", r"fretboard", r"notelane", r"lane", r"track(view|renderer|manager|layout)",
        r"hud", r"streak", r"multiplier", r"combo", r"score", r"fail", r"meter",
        r"performance", r"starpower|overdrive|energy", r"splitscreen|viewport|layout",
    ],
    "tour-state": [
        r"tour", r"\brun(state|data|manager|config)?\b|roguelite|roguelike", r"node", r"map",
        r"branch", r"setlist", r"modifier", r"power", r"item", r"loadout", r"crowd",
        r"demand", r"signature", r"seed", r"lineup", r"reward", r"challenge", r"venue",
    ],
    "gig-launch-and-results": [
        r"gig", r"launch", r"songsession", r"session", r"result", r"endofsong", r"songend",
        r"completion", r"postgame|postsong", r"gameplay(manager|controller|state|session)",
    ],
    "song-launch-config": [
        r"quick ?play", r"song(config|settings|setup|request|selection|launch|loader|data|info)",
        r"(session|gameplay|match)(config|settings|params|setup)", r"chart", r"scene(load|manager|transition)",
        r"loading", r"setlist",
    ],
    "leaderboard-upload": [
        r"leaderboard", r"upload", r"submit", r"scorepost|postscore|scoresubmit", r"ranking",
        r"stats", r"achievement", r"telemetry", r"analytic", r"online", r"backend", r"service",
        r"http|rest|web(request|client)", r"cloud", r"server", r"api(client)?\b",
    ],
    "online-and-anticheat": [
        r"anticheat|anti_cheat|easyanticheat|eac", r"steam", r"epic|\beos", r"playfab", r"photon",
        r"nakama", r"network", r"multiplayer", r"matchmak", r"platform", r"auth",
    ],
}

# Member names that are interesting wherever they appear.
STRONG_MEMBER = re.compile(
    r"(leaderboard|uploadscore|submitscore|postscore|sendscore|playerindex|playercount|"
    r"numplayers|localplayers|maxplayers|addplayer|removeplayer|joinplayer|assigndevice|"
    r"startgig|launchgig|startsong|launchsong|loadsong|startrun|endrun|onsongend|"
    r"onsongcomplete|songresult|gigresult|crowddemand|signaturesound)",
    re.I,
)

TYPE_DECL = re.compile(
    r"^\s*(?:\[[^\]]*\]\s*)*"
    r"(?:(?:public|internal|private|protected|static|sealed|abstract|partial|unsafe|readonly|new|ref)\s+)*"
    r"(class|struct|interface|enum|record)\s+([A-Za-z_][\w`]*)(\s*<[^>{]*>)?\s*(?::\s*([^{\n/]+))?"
)
NAMESPACE = re.compile(r"^\s*namespace\s+([\w.]+)")
OBF_NAME = re.compile(r"\b(Method|Field|Class|Property|Event|Struct|Enum|Interface)_(Public|Private|Internal|Protected|Static|Virtual|Abstract|Final|New)_\w*\d\b")
NOISE = re.compile(r"NativeMethodInfoPtr_|NativeFieldInfoPtr_|NativeClassPtr|Il2CppClassPointerStore|^\s*\[|^\s*//|^\s*#")
MAX_MEMBERS = 150


def strip_strings(line: str) -> str:
    line = re.sub(r'"(?:\\.|[^"\\])*"', '""', line)
    return re.sub(r"'(?:\\.|[^'\\])'", "''", line)


def parse_file(path, assembly):
    """Yield dicts: {assembly, ns, kind, name, base, file, members[]} for each type."""
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            lines = f.readlines()
    except OSError:
        return []
    types = []
    stack = []          # (type dict, body depth)
    pending = None      # type declared, body brace not yet seen
    ns = ""
    depth = 0
    for raw in lines:
        line = strip_strings(raw.rstrip("\n"))
        m_ns = NAMESPACE.match(line)
        if m_ns:
            ns = m_ns.group(1)
        m = TYPE_DECL.match(line)
        if m and not line.strip().startswith("//"):
            outer = ".".join(t["name"] for t, _ in stack)
            t = {
                "assembly": assembly, "ns": ns, "kind": m.group(1),
                "name": (outer + "." if outer else "") + m.group(2) + (m.group(3) or "").strip(),
                "short": m.group(2),
                "base": (m.group(4) or "").strip(), "file": path, "members": [],
            }
            types.append(t)
            pending = t
        elif stack and depth == stack[-1][1] and line.strip() not in ("{", "}", "") and not NOISE.search(line):
            sig = line.strip()
            sig = re.sub(r"\s*\{.*$", "", sig) if "(" in sig else re.sub(r"\s*=>.*$", "", sig)
            if " get;" in line or " set;" in line or "{ get" in line:
                sig = line.strip()
            sig = re.sub(r"\s+", " ", sig)
            if sig and len(stack[-1][0]["members"]) < MAX_MEMBERS:
                stack[-1][0]["members"].append(sig)
        for ch in line:
            if ch == "{":
                depth += 1
                if pending is not None:
                    stack.append((pending, depth))
                    pending = None
            elif ch == "}":
                if stack and depth == stack[-1][1]:
                    stack.pop()
                depth -= 1
    return types


def main(src, out):
    all_types = []
    for assembly in sorted(os.listdir(src)):
        root = os.path.join(src, assembly)
        if not os.path.isdir(root):
            continue
        for dirpath, _, files in os.walk(root):
            for fn in sorted(files):
                if fn.endswith(".cs"):
                    all_types.extend(parse_file(os.path.join(dirpath, fn), assembly))
    os.makedirs(os.path.join(out, "candidates"), exist_ok=True)

    with open(os.path.join(out, "types.tsv"), "w", encoding="utf-8") as f:
        f.write("assembly\tnamespace\tkind\tname\tbase\tmembers\tfile\n")
        for t in all_types:
            rel = os.path.relpath(t["file"], src)
            f.write(f"{t['assembly']}\t{t['ns']}\t{t['kind']}\t{t['name']}\t{t['base']}\t{len(t['members'])}\t{rel}\n")

    summary = []
    for area, pats in AREAS.items():
        rx = [re.compile(p, re.I) for p in pats]
        hits = []
        for t in all_types:
            score = sum(1 for r in rx if r.search(t["short"]))
            if score:
                hits.append((score, t))
        hits.sort(key=lambda x: (x[1]["assembly"] != "Assembly-CSharp", -x[0], x[1]["ns"], x[1]["name"]))
        with open(os.path.join(out, "candidates", f"{area}.md"), "w", encoding="utf-8") as f:
            f.write(f"# {area}: {len(hits)} types\n\nPatterns: `{'`, `'.join(pats)}`\n\n")
            for score, t in hits:
                full = f"{t['ns']}.{t['name']}" if t["ns"] else t["name"]
                f.write(f"## {full}  ({t['kind']}, {t['assembly']}, match {score})\n")
                if t["base"]:
                    f.write(f"base: `{t['base']}`  \n")
                f.write(f"file: `{os.path.relpath(t['file'], src)}`\n\n```csharp\n")
                f.write("\n".join(t["members"]) or "// (no members captured)")
                f.write("\n```\n\n")
        summary.append(f"{area}: {len(hits)} types")

    with open(os.path.join(out, "member-hits.md"), "w", encoding="utf-8") as f:
        f.write("# Members matching strong keywords\n\n")
        for t in all_types:
            ms = [m for m in t["members"] if STRONG_MEMBER.search(m)]
            if ms:
                full = f"{t['ns']}.{t['name']}" if t["ns"] else t["name"]
                f.write(f"## {full} ({t['assembly']})\n```csharp\n" + "\n".join(ms) + "\n```\n\n")

    obf_types = sum(1 for t in all_types if OBF_NAME.search(t["short"]) or re.fullmatch(r"Class_\w*\d", t["short"]))
    obf_members = sum(1 for t in all_types for m in t["members"] if OBF_NAME.search(m))
    total_members = sum(len(t["members"]) for t in all_types)
    with open(os.path.join(out, "obfuscation.txt"), "w") as f:
        f.write(f"types: {len(all_types)}, placeholder-named types: {obf_types}\n")
        f.write(f"members: {total_members}, placeholder-named members: {obf_members}\n")
        f.write("Placeholder names (Method_Public_Void_0 and so on) are what Il2CppInterop emits for\n"
                "obfuscated identifiers. A large share means the game's names are obfuscated.\n")

    print(f"types indexed: {len(all_types)}")
    for s in summary:
        print("  " + s)
    print(f"placeholder-named members: {obf_members}/{total_members}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
