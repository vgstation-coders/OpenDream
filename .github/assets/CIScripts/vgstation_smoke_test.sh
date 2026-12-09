#!/usr/bin/env bash
# Compiles vgstation13 with this repo's DMCompiler, boots it on OpenDreamServer
# and fails if the world produced any DM runtime errors.
#
# vgstation13 is booted the same way its own CI does it (tools/travis/build.py with
# DM_UNIT_TESTS=1): unit tests compiled in, a short lobby, the round starts on its own,
# the unit tests run, and then the world deletes itself, which stops the server.
#
# Usage: vgstation_smoke_test.sh <opendream_dir> <vgstation13_dir> <log_dir>
#   opendream_dir   OpenDream checkout with DMCompiler and OpenDreamServer already built (bin/DMCompiler, bin/Content.Server)
#   vgstation13_dir vgstation13 checkout. It is modified in place (compile options, config, rust_g).
#   log_dir         Where server.log and compiler.log are written.
#
# Environment:
#   SMOKE_TEST_TIMEOUT  Seconds the server may run before it is killed and the test fails. Default 1500.
set -euo pipefail

if [[ $# -ne 3 ]]; then
	echo "Usage: $0 <opendream_dir> <vgstation13_dir> <log_dir>" >&2
	exit 2
fi

od_dir="$(cd "$1" && pwd)"
vg_dir="$(cd "$2" && pwd)"
mkdir -p "$3"
log_dir="$(cd "$3" && pwd)"
timeout_seconds="${SMOKE_TEST_TIMEOUT:-1500}"

compiler_log="$log_dir/compiler.log"
server_log="$log_dir/server.log"

# Prints a GitHub Actions annotation when running in Actions, plain text otherwise.
annotate() {
	local level="$1"
	shift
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
	if [[ ! -x "$bin" ]]; then
		annotate error "$bin was not found. Build DMCompiler and OpenDreamServer first."
		exit 1
	fi
done

cd "$vg_dir"

# BYOND and rust_g versions are pinned by vgstation13.
# shellcheck disable=SC1091
source ./dependencies.sh

echo "=== Configuring vgstation13 like its CI unit test run"
# Use vgstation13's own helper so the defines stay in sync with its CI.
if ! grep -q '^#define UNIT_TESTS_AUTORUN 1' __DEFINES/__compile_options.dm; then
	python3 -c 'import sys; sys.path.insert(0, "tools/travis"); import build; build.append_unit_tests_macros_to_compile_options_file()'
fi
tail -n 6 __DEFINES/__compile_options.dm
cp tools/travis/config/config.txt config/
# With unit tests enabled, vgstation13.dme includes some unit test files both directly and through
# code/modules/unit_tests/__unit_test_includes.dm. BYOND skips a repeated #include, but vgstation13's
# OpenDream lint config (tools/ci/od_lints.dm) makes it a compile error, so downgrade it to a warning.
if [[ -f tools/ci/od_lints.dm ]]; then
	sed -i 's/^#pragma FileAlreadyIncluded error/#pragma FileAlreadyIncluded warning/' tools/ci/od_lints.dm
fi

# vgstation13 looks for the 64-bit rust_g build when compiled with OpenDream (see __DEFINES/rust_g.dm),
# in the working directory, which OpenDream sets to the directory of the compiled .json.
if [[ ! -f "$rust_g_file" ]]; then
	echo "=== Downloading $rust_g_file $RUST_G_VERSION"
	curl -fsSL --retry 5 --retry-all-errors -o "$rust_g_file" \
		"https://github.com/tgstation/rust-g/releases/download/$RUST_G_VERSION/$rust_g_file"
fi

echo "=== Compiling vgstation13.dme"
compiler_status=0
"$compiler" vgstation13.dme --suppress-unimplemented --suppress-unsupported \
	"--version=$BYOND_MAJOR.$BYOND_MINOR" 2>&1 | tee "$compiler_log" || compiler_status=$?
if [[ $compiler_status -ne 0 || ! -f vgstation13.json ]]; then
	annotate error "DMCompiler failed to compile vgstation13 (exit code $compiler_status)"
	summary "### vgstation13 smoke test: compile failed"
	exit 1
fi

echo "=== Booting vgstation13 on OpenDreamServer (timeout ${timeout_seconds}s)"
server_status=0
timeout --kill-after=30 "$timeout_seconds" "$server" \
	--cvar opendream.json_path="$vg_dir/vgstation13.json" \
	--cvar opendream.always_show_exceptions=true \
	2>&1 | sed -u 's/\x1b\[[0-9;]*m//g' | tee "$server_log" || server_status=$?
echo "=== OpenDreamServer exited with code $server_status"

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

summary "### vgstation13 smoke test"
summary ""
summary "| Check | Result |"
summary "| --- | --- |"
summary "| Server exit code | $server_status |"
summary "| Runtime errors | $runtime_count |"
summary "| Unit tests passed | $unit_test_pass |"
summary "| Unit tests failed | $unit_test_fail |"

if [[ $runtime_count -gt 0 ]]; then
	failed=1
	annotate error "vgstation13 produced $runtime_count runtime error(s) on OpenDream"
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
	annotate error "$unit_test_fail vgstation13 unit test(s) failed"
	grep -A 3 'UNIT TEST FAIL' "$server_log" || true
fi

if [[ $((unit_test_pass + unit_test_fail)) -eq 0 ]]; then
	failed=1
	annotate error "vgstation13 never ran its unit tests, so the round didn't start"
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
	echo "vgstation13 booted, ran its unit tests and shut down with no runtime errors."
fi
exit $failed
