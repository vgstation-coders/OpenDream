#!/usr/bin/env python3
"""Helpers for the vgstation13 all-maps workflow (.github/workflows/vgstation-all-maps.yml).

list <__compile_options.dm>
    Prints every map a vgstation13 server can select, as a JSON list for a job matrix:
    [{"map": "bagelstation", "override": 0}, ...]. vgstation13's __DEFINES/__compile_options.dm lists
    each map as a "// <map>.dm" comment followed by a commented-out "#define MAP_OVERRIDE <n>".

summary <results_dir> <maps_json>
    Prints a Markdown table of the result.txt files that vgstation_smoke_test.sh wrote for each map,
    downloaded into <results_dir>/vgstation13-map-<map>-logs/{compile,boot}/. <maps_json> is the output
    of "list", so a map whose job left no results still gets a row.
"""
import json
import re
import sys
from pathlib import Path

DEFINE_RE = re.compile(r"^\s*(?://\s*)?#define\s+MAP_OVERRIDE\s+(\d+)\b")
COMMENT_RE = re.compile(r"^\s*//\s*([\w.-]+?)\.dm\b")


def list_maps(compile_options):
    lines = Path(compile_options).read_text(encoding="utf-8").splitlines()
    maps = []
    seen = set()
    for previous, line in zip([""] + lines, lines):
        define = DEFINE_RE.match(line)
        if not define:
            continue
        override = int(define.group(1))
        if override in seen:
            continue
        seen.add(override)
        comment = COMMENT_RE.match(previous)
        if comment:
            name = comment.group(1)
        else:
            # vgstation_smoke_test.sh names the map from maps/_map_override.dm anyway.
            name = f"map-{override}"
            print(f"::warning::{compile_options}: no '// <map>.dm' comment above '{line.strip()}'", file=sys.stderr)
        maps.append({"map": name, "override": override})
    if not maps:
        sys.exit(f"{compile_options}: found no MAP_OVERRIDE entries")
    print(json.dumps(maps))


def read_result(path):
    if not path.is_file():
        return None
    result = {}
    for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
        key, sep, value = line.partition("=")
        if sep:
            result[key] = value
    return result


def seconds(value):
    return f"{value}s" if value else ""


def cell(text, limit=180):
    text = text.replace("|", "\\|").replace("`", "'")
    if len(text) > limit:
        text = text[: limit - 1] + "…"
    return f"`{text}`" if text else ""


def summarize(results_dir, maps_json):
    maps = json.loads(maps_json)
    rows = []
    compile_passed = boot_passed = boot_ran = 0
    compile_total = boot_total = 0
    for entry in maps:
        logs = Path(results_dir) / f"vgstation13-map-{entry['map']}-logs"
        compile_result = read_result(logs / "compile" / "result.txt")
        boot_result = read_result(logs / "boot" / "result.txt")

        if compile_result is None:
            compile_cell = "no result"
        else:
            passed = compile_result.get("result") == "pass"
            compile_passed += passed
            compile_total += int(compile_result.get("compile_seconds") or 0)
            compile_cell = f"{'✅' if passed else '❌'} {seconds(compile_result.get('compile_seconds'))}"

        runtimes = unit_tests = ""
        if boot_result is None:
            boot_cell = "not run"
        else:
            boot_ran += 1
            passed = boot_result.get("result") == "pass"
            boot_passed += passed
            boot_total += int(boot_result.get("boot_seconds") or 0)
            if boot_result.get("stage") == "boot":
                boot_cell = f"{'✅' if passed else '❌'} {seconds(boot_result.get('boot_seconds'))}"
                if boot_result.get("init_seconds"):
                    boot_cell += f" (init {boot_result['init_seconds']}s)"
                runtimes = boot_result.get("runtimes", "")
                unit_tests = f"{boot_result.get('unit_tests_passed', '')} / {boot_result.get('unit_tests_failed', '')}"
            else:
                boot_cell = "❌ didn't compile with unit tests"

        errors = []
        for stage, result in (("compile", compile_result), ("boot", boot_result)):
            if result and result.get("result") != "pass" and result.get("first_error"):
                errors.append(f"{stage}: {cell(result['first_error'])}")

        rows.append(
            f"| {entry['map']} | {entry['override']} | {compile_cell} | {boot_cell} | {runtimes} | {unit_tests} | {'<br>'.join(errors)} |"
        )

    print("### vgstation13 maps on OpenDream")
    print()
    print(f"Compiled: {compile_passed}/{len(maps)} maps, {compile_total}s of compiling in all.")
    if boot_ran:
        print(f"Booted: {boot_passed}/{boot_ran} maps, {boot_total}s of server time in all.")
    print()
    print("| Map | MAP_OVERRIDE | Compile | Boot (start to shutdown) | Runtimes | Unit tests passed / failed | First error |")
    print("| --- | --- | --- | --- | --- | --- | --- |")
    for row in rows:
        print(row)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if len(sys.argv) == 3 and sys.argv[1] == "list":
        list_maps(sys.argv[2])
    elif len(sys.argv) == 4 and sys.argv[1] == "summary":
        summarize(sys.argv[2], sys.argv[3])
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main()
