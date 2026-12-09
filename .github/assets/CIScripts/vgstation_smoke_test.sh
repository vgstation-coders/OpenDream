#!/usr/bin/env bash
# Compiles vgstation13 with this repo's DMCompiler, boots it on OpenDreamServer
# and fails if the world produced any DM runtime errors.
#
# vgstation13 is booted the same way its own CI does it (tools/travis/build.py with
# DM_UNIT_TESTS=1): unit tests compiled in, a short lobby, the round starts on its own,
# the unit tests run, and then the world deletes itself, which stops the server.
#
# Usage: vgstation_smoke_test.sh [--map <n>] [--compile-only] <opendream_dir> <vgstation13_dir> <log_dir>
#   --map <n>       Use the map that "#define MAP_OVERRIDE <n>" selects (vgstation13 lists them in
#                   __DEFINES/__compile_options.dm). Without it, a boot uses test_tiny, the map vgstation13's
#                   unit test build selects, and --compile-only uses the map vgstation13.dme includes.
#   --compile-only  Compile the map as a server would run it, without unit tests, and don't boot it.
#                   Run it before any boot in the same checkout: a boot adds the unit test defines.
#   opendream_dir   OpenDream checkout with DMCompiler and OpenDreamServer already built (bin/DMCompiler, bin/Content.Server)
#   vgstation13_dir vgstation13 checkout. It is modified in place (compile options, config, rust_g).
#   log_dir         Where compiler.log, server.log and result.txt are written.
#
# result.txt holds one key=value per line, for jobs that collect the results of several runs:
# result (pass or fail), stage (compile or boot: the last one that ran), map, compile_seconds, boot_seconds,
# init_seconds, runtimes, unit_tests_passed, unit_tests_failed, server_exit, first_error.
#
# Environment:
#   SMOKE_TEST_TIMEOUT  Seconds the server may run before it is killed and the test fails. Default 1500.
set -euo pipefail

usage() {
	echo "Usage: $0 [--map <n>] [--compile-only] <opendream_dir> <vgstation13_dir> <log_dir>" >&2
	exit 2
}

map_override=""
compile_only=0
while [[ $# -gt 0 ]]; do
	case "$1" in
		--map)
			[[ $# -ge 2 && "$2" =~ ^[0-9]+$ ]] || usage
			map_override="$2"
			shift 2
			;;
		--compile-only)
			compile_only=1
			shift
			;;
		--)
			shift
			break
			;;
		-*) usage ;;
		*) break ;;
	esac
done
[[ $# -eq 3 ]] || usage

od_dir="$(cd "$1" && pwd)"
vg_dir="$(cd "$2" && pwd)"
mkdir -p "$3"
log_dir="$(cd "$3" && pwd)"
timeout_seconds="${SMOKE_TEST_TIMEOUT:-1500}"

compiler_log="$log_dir/compiler.log"
server_log="$log_dir/server.log"
result_file="$log_dir/result.txt"

# What result.txt reports. It is written on every exit, so a crash of this script reads as a failure.
result="fail"
stage="compile"
map_name=""
compile_seconds=""
boot_seconds=""
init_seconds=""
runtime_count=""
unit_test_pass=""
unit_test_fail=""
server_status=""
first_error=""

write_result() {
	# Paths in the first error are relative to the vgstation13 checkout.
	local error="$first_error"
	if [[ -n "${vg_dir:-}" ]]; then
		error="${error//"$vg_dir/"/}"
	fi
	{
		echo "result=$result"
		echo "stage=$stage"
		echo "map=$map_name"
		echo "compile_seconds=$compile_seconds"
		echo "boot_seconds=$boot_seconds"
		echo "init_seconds=$init_seconds"
		echo "runtimes=$runtime_count"
		echo "unit_tests_passed=$unit_test_pass"
		echo "unit_tests_failed=$unit_test_fail"
		echo "server_exit=$server_status"
		echo "first_error=$(tr -d '\r\n' <<< "$error")"
	} > "$result_file"
}
trap write_result EXIT

# Prints a GitHub Actions annotation when running in Actions, plain text otherwise.
# The first error is also what result.txt reports, unless first_error was already set.
annotate() {
	local level="$1"
	shift
	if [[ "$level" == error && -z "$first_error" ]]; then
		first_error="$*"
	fi
	if [[ -n "${GITHUB_ACTIONS:-}" ]]; then
		echo "::$level::$*"
	else
		echo "${level^^}: $*"
	fi
}

summary() {
	if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
		echo "$*" >> "$GITHUB_STEP_SUMMARY"
	fi
}

case "$(uname -s)" in
	MINGW*|MSYS*|CYGWIN*) exe=".exe" rust_g_file="rust_g64.dll" ;;
	*) exe="" rust_g_file="librust_g64.so" ;;
esac

compiler="$od_dir/bin/DMCompiler/DMCompiler$exe"
server="$od_dir/bin/Content.Server/OpenDreamServer$exe"
for bin in "$compiler" "$server"; do
	if [[ $compile_only -eq 1 && "$bin" == "$server" ]]; then
		continue
	fi
	if [[ ! -x "$bin" ]]; then
		annotate error "$bin was not found. Build DMCompiler and OpenDreamServer first."
		exit 1
	fi
done

cd "$vg_dir"

# BYOND and rust_g versions are pinned by vgstation13.
# shellcheck disable=SC1091
source ./dependencies.sh

label="vgstation13"
if [[ -n "$map_override" ]]; then
	# maps/_map_override.dm includes the map file for each MAP_OVERRIDE value. A value it doesn't handle
	# would compile with no map at all, since every map file is skipped once MAP_OVERRIDE is defined.
	map_name="$(awk -v n="$map_override" '
		$0 ~ "MAP_OVERRIDE == " n "[[:space:]]*$" { found = 1; next }
		found && /#include/ { sub(/.*#include[[:space:]]*"/, ""); sub(/\.dm".*/, ""); print; exit }
		found && /#(elif|endif)/ { exit }' maps/_map_override.dm)"
	if [[ -z "$map_name" ]]; then
		annotate error "maps/_map_override.dm doesn't include a map for MAP_OVERRIDE $map_override"
		exit 1
	fi
	label="vgstation13 $map_name"
fi

if [[ $compile_only -eq 0 ]]; then
	echo "=== Configuring vgstation13 like its CI unit test run"
	# Use vgstation13's own helper so the defines stay in sync with its CI.
	if ! grep -q '^#define UNIT_TESTS_AUTORUN 1' __DEFINES/__compile_options.dm; then
		python3 -c 'import sys; sys.path.insert(0, "tools/travis"); import build; build.append_unit_tests_macros_to_compile_options_file()'
	fi
	cp tools/travis/config/config.txt config/
	# With unit tests enabled, vgstation13.dme includes some unit test files both directly and through
	# code/modules/unit_tests/__unit_test_includes.dm. BYOND skips a repeated #include, but vgstation13's
	# OpenDream lint config (tools/ci/od_lints.dm) makes it a compile error, so downgrade it to a warning.
	if [[ -f tools/ci/od_lints.dm ]]; then
		sed -i 's/^#pragma FileAlreadyIncluded error/#pragma FileAlreadyIncluded warning/' tools/ci/od_lints.dm
	fi
fi

if [[ -n "$map_override" ]]; then
	echo "=== Selecting $map_name (MAP_OVERRIDE $map_override)"
	# Remove any MAP_OVERRIDE already defined (the unit test helper selects test_tiny) and select the map last.
	sed -i -E '/^[[:space:]]*#define[[:space:]]+MAP_OVERRIDE([[:space:]]|$)/d' __DEFINES/__compile_options.dm
	printf '\n#define MAP_OVERRIDE %s\n' "$map_override" >> __DEFINES/__compile_options.dm
fi
tail -n 7 __DEFINES/__compile_options.dm

# vgstation13 looks for the 64-bit rust_g build when compiled with OpenDream (see __DEFINES/rust_g.dm),
# in the working directory, which OpenDream sets to the directory of the compiled .json.
if [[ $compile_only -eq 0 && ! -f "$rust_g_file" ]]; then
	echo "=== Downloading $rust_g_file $RUST_G_VERSION"
	curl -fsSL --retry 5 --retry-all-errors -o "$rust_g_file" \
		"https://github.com/tgstation/rust-g/releases/download/$RUST_G_VERSION/$rust_g_file"
fi

echo "=== Compiling vgstation13.dme"
rm -f vgstation13.json
compile_start=$SECONDS
compiler_status=0
"$compiler" vgstation13.dme --suppress-unimplemented --suppress-unsupported \
	"--version=$BYOND_MAJOR.$BYOND_MINOR" 2>&1 | tee "$compiler_log" || compiler_status=$?
compile_seconds=$((SECONDS - compile_start))
echo "=== DMCompiler exited with code $compiler_status after ${compile_seconds}s"
if [[ $compiler_status -ne 0 || ! -f vgstation13.json ]]; then
	# DMCompiler reports an error as "Error OD<code> at <file>:<line>:<column>: <message>".
	first_error="$(grep -m 1 '^Error' "$compiler_log" || true)"
	while IFS= read -r error_line; do
		annotate error "$error_line"
	done < <(grep '^Error' "$compiler_log" | head -n 10 || true)
	annotate error "DMCompiler failed to compile $label (exit code $compiler_status)"
	summary "### $label: compile failed after ${compile_seconds}s"
	summary ""
	summary '```'
	summary "$(grep '^Error' "$compiler_log" | head -n 50 || true)"
	summary '```'
	exit 1
fi

if [[ $compile_only -eq 1 ]]; then
	result="pass"
	summary "### $label: compiled in ${compile_seconds}s"
	echo "$label compiled with no errors."
	exit 0
fi

stage="boot"
echo "=== Booting $label on OpenDreamServer (timeout ${timeout_seconds}s)"
boot_start=$SECONDS
server_status=0
timeout --kill-after=30 "$timeout_seconds" "$server" \
	--cvar opendream.json_path="$vg_dir/vgstation13.json" \
	--cvar opendream.always_show_exceptions=true \
	2>&1 | sed -u 's/\x1b\[[0-9;]*m//g' | tee "$server_log" || server_status=$?
boot_seconds=$((SECONDS - boot_start))
echo "=== OpenDreamServer exited with code $server_status after ${boot_seconds}s"

failed=0

# A DM runtime error reaches the log in one of these forms:
#  - "Runtime in <file>,<line>: ..."           vgstation13's /world/Error (code/modules/error_handler/error_handler.dm)
#  - "Skipped <n> runtimes in <file>,<line>"    vgstation13's /world/Error, for a runtime it silenced as spam
#  - "Uncaught exception: ..."                 vgstation13's /world/Error, for a non-/exception throw
#  - "Exception occurred: ..."                 OpenDream's default /world/Error, used when vgstation13's
#                                              handler defers to it (a runtime early in initialization)
#  - "CRITICAL: An error occurred in /world/Error()"  OpenDream, when /world/Error itself runtimes
# Only the first line of a log entry counts ("[LEVL] sawmill: ..."). That skips the indented details that
# vgstation13's handler prints after "Runtime in" (they include OpenDream's "Exception occurred:" text again)
# and the copy of a runtime in a failed unit test's "REASON #n:" lines.
runtime_pattern='Runtime in |Skipped [0-9]+ runtimes in |Uncaught exception: |Exception occurred: |CRITICAL: An error occurred in /world/Error[(][)]'
runtime_lines() {
	awk -v pat="$runtime_pattern" '/^\[[A-Z]+\] / && !/world\.log:  / && $0 ~ pat' "$server_log"
}
# Each runtime with the detail lines that follow it.
runtime_report() {
	awk -v pat="$runtime_pattern" '
		/^\[[A-Z]+\] / && !/world\.log:  / { printing = ($0 ~ pat) }
		printing' "$server_log"
}
runtime_count=$(runtime_lines | wc -l)

unit_test_pass=$(grep -c 'UNIT TEST PASS' "$server_log" || true)
unit_test_fail=$(grep -c 'UNIT TEST FAIL' "$server_log" || true)
# vgstation13's master controller logs "Initializations complete. Took <n> seconds." once the map is loaded
# and initialized, before the lobby.
init_seconds=$(sed -n 's/.*Initializations complete\. Took \([0-9.]*\) seconds.*/\1/p' "$server_log" | head -n 1)

summary "### $label smoke test"
summary ""
summary "| Check | Result |"
summary "| --- | --- |"
summary "| Compile time | ${compile_seconds}s |"
summary "| Boot time (start to shutdown) | ${boot_seconds}s |"
summary "| World initialization | ${init_seconds:-not reached}${init_seconds:+s} |"
summary "| Server exit code | $server_status |"
summary "| Runtime errors | $runtime_count |"
summary "| Unit tests passed | $unit_test_pass |"
summary "| Unit tests failed | $unit_test_fail |"

if [[ $runtime_count -gt 0 ]]; then
	failed=1
	first_error="$(runtime_lines | head -n 1 | sed -E 's/^\[[A-Z]+\] world\.log: //')"
	annotate error "$label produced $runtime_count runtime error(s) on OpenDream"
	echo "--- Runtime errors ---"
	runtime_report
	summary ""
	summary "#### Runtime errors"
	summary '```'
	summary "$(runtime_lines | head -n 100)"
	summary '```'
fi

if [[ $unit_test_fail -gt 0 ]]; then
	failed=1
	if [[ -z "$first_error" ]]; then
		first_error="$(grep -m 1 'UNIT TEST FAIL' "$server_log" | sed -E 's/^\[[A-Z]+\] world\.log: //')"
	fi
	annotate error "$unit_test_fail $label unit test(s) failed"
	grep -A 3 'UNIT TEST FAIL' "$server_log" || true
fi

if [[ $((unit_test_pass + unit_test_fail)) -eq 0 ]]; then
	failed=1
	annotate error "$label never ran its unit tests, so the round didn't start"
fi

if [[ $server_status -eq 124 || $server_status -eq 137 ]]; then
	failed=1
	annotate error "OpenDreamServer didn't shut down within ${timeout_seconds}s and was killed"
elif [[ $server_status -ne 0 ]]; then
	failed=1
	annotate error "OpenDreamServer exited with code $server_status"
fi

engine_errors=$(grep -c '^\[ERRO\]' "$server_log" || true)
if [[ $engine_errors -gt 0 ]]; then
	annotate warning "OpenDreamServer logged $engine_errors [ERRO] line(s); see server.log"
fi

if [[ $failed -eq 0 ]]; then
	result="pass"
	echo "$label booted, ran its unit tests and shut down with no runtime errors."
fi
exit $failed
