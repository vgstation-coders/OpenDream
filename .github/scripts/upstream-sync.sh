#!/usr/bin/env bash
# Keeps this fork's master in sync with upstream OpenDreamProject/OpenDream.
#
# Run by .github/workflows/upstream-sync.yml. Strategy: push upstream's master,
# unmodified, to a branch in this repo (upstream-sync by default) and open (or
# update) one pull request from it into master. Merge conflicts are never
# resolved here; GitHub shows them on the PR and maintainers resolve them there.
#
# Must run inside a clone of this repo whose "origin" remote is this repo and
# can be pushed to. Environment:
#   GITHUB_REPOSITORY  owner/name of this repo (set by Actions)
#   GH_TOKEN           token used by the gh CLI
#   USING_SYNC_TOKEN   "true" if the UPSTREAM_SYNC_TOKEN secret is in use
#   DRY_RUN            "1" to only report what would happen (no push, no PR)
#   UPSTREAM_REPO, UPSTREAM_BRANCH, BASE_BRANCH, SYNC_BRANCH  optional overrides

set -euo pipefail

UPSTREAM_REPO="${UPSTREAM_REPO:-OpenDreamProject/OpenDream}"
UPSTREAM_BRANCH="${UPSTREAM_BRANCH:-master}"
BASE_BRANCH="${BASE_BRANCH:-master}"
SYNC_BRANCH="${SYNC_BRANCH:-upstream-sync}"
REPO="${GITHUB_REPOSITORY:?GITHUB_REPOSITORY must be set (owner/name of this repo)}"
DRY_RUN="${DRY_RUN:-0}"
USING_SYNC_TOKEN="${USING_SYNC_TOKEN:-false}"
SUMMARY="${GITHUB_STEP_SUMMARY:-/dev/null}"
MAX_LISTED_COMMITS=100

UPSTREAM_REF="refs/remotes/upstream-sync-source/$UPSTREAM_BRANCH"
BASE_REF="refs/remotes/origin/$BASE_BRANCH"
SYNC_REF="refs/remotes/origin/$SYNC_BRANCH"

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

summary() { printf '%s\n' "$@" >> "$SUMMARY"; }
run() {
	if [ "$DRY_RUN" = "1" ]; then
		echo "[dry run] would run: $*"
	else
		"$@"
	fi
}

echo "::group::Fetch"
git fetch --no-tags "https://github.com/$UPSTREAM_REPO.git" "+refs/heads/$UPSTREAM_BRANCH:$UPSTREAM_REF"
git fetch --no-tags origin "+refs/heads/$BASE_BRANCH:$BASE_REF"
sync_sha="$(git ls-remote --heads origin "refs/heads/$SYNC_BRANCH" | cut -f1)"
if [ -n "$sync_sha" ]; then
	git fetch --no-tags origin "+refs/heads/$SYNC_BRANCH:$SYNC_REF"
fi
echo "::endgroup::"

upstream_sha="$(git rev-parse "$UPSTREAM_REF")"
base_sha="$(git rev-parse "$BASE_REF")"
behind="$(git rev-list --count "$base_sha..$upstream_sha")"
ahead="$(git rev-list --count "$upstream_sha..$base_sha")"

echo "upstream $UPSTREAM_REPO@$UPSTREAM_BRANCH: $upstream_sha"
echo "$REPO@$BASE_BRANCH: $base_sha ($behind behind, $ahead ahead of upstream)"
echo "$REPO@$SYNC_BRANCH: ${sync_sha:-<does not exist>}"
summary "## Upstream sync" ""
summary "- Upstream \`$UPSTREAM_REPO@$UPSTREAM_BRANCH\`: \`${upstream_sha:0:10}\`"
summary "- \`$BASE_BRANCH\`: \`${base_sha:0:10}\` ($behind commits behind, $ahead commits ahead of upstream)"

if [ "$behind" -eq 0 ]; then
	echo "$BASE_BRANCH already contains every upstream commit; nothing to do."
	summary "" "\`$BASE_BRANCH\` already contains every upstream commit. Nothing to do."
	exit 0
fi

pr_number="$(gh pr list --repo "$REPO" --head "$SYNC_BRANCH" --base "$BASE_BRANCH" --state open \
	--json number --jq '.[0].number // empty')"
echo "open sync PR: ${pr_number:-<none>}"

# Maintainers may push conflict resolutions to the sync branch (GitHub's
# "Resolve conflicts" button does exactly that). Never overwrite those while the
# PR is open. Commits already in master or upstream don't count as theirs.
if [ -n "$sync_sha" ] && [ -n "$pr_number" ]; then
	extra="$(git rev-list --count "$sync_sha" --not "$upstream_sha" "$base_sha")"
	if [ "$extra" -gt 0 ]; then
		msg="$SYNC_BRANCH has $extra commit(s) that are not from upstream (probably a conflict resolution), so it was left alone. Merge or close PR #$pr_number and the next run will pick up newer upstream commits."
		echo "::warning title=Upstream sync skipped::$msg"
		summary "" "**Skipped:** $msg"
		exit 0
	fi
fi

# Predict conflicts with the same 3-way merge GitHub will do (needs git >= 2.38).
conflicts_file="$WORK_DIR/conflicts.txt"
set +e
git merge-tree --write-tree --name-only --no-messages "$base_sha" "$upstream_sha" > "$WORK_DIR/merge-tree.txt" 2> "$WORK_DIR/merge-tree.err"
merge_status=$?
set -e
case "$merge_status" in
	0) conflict_state="clean"; : > "$conflicts_file" ;;
	1) conflict_state="conflicts"; tail -n +2 "$WORK_DIR/merge-tree.txt" | sed '/^$/d' > "$conflicts_file" ;;
	*) conflict_state="unknown"; : > "$conflicts_file"; cat "$WORK_DIR/merge-tree.err" >&2 ;;
esac
echo "merge into $BASE_BRANCH: $conflict_state"

# Push upstream's commit to the sync branch exactly as it is. The lease makes the
# push fail rather than clobber anything pushed since we looked (empty = must not exist).
if [ "$sync_sha" = "$upstream_sha" ]; then
	echo "$SYNC_BRANCH is already at $upstream_sha."
else
	echo "::group::Push $SYNC_BRANCH"
	set +e
	run git push --force-with-lease="refs/heads/$SYNC_BRANCH:$sync_sha" origin "$upstream_sha:refs/heads/$SYNC_BRANCH" 2> "$WORK_DIR/push.err"
	push_status=$?
	set -e
	cat "$WORK_DIR/push.err" >&2
	echo "::endgroup::"
	if [ "$push_status" -ne 0 ]; then
		if grep -qiE "refusing to allow .* to create or update workflow" "$WORK_DIR/push.err"; then
			if [ "$USING_SYNC_TOKEN" = "true" ]; then
				msg="The push was refused because upstream changed files under .github/workflows/ and UPSTREAM_SYNC_TOKEN lacks permission to push workflow changes. Give it the Workflows: read and write permission (fine-grained PAT) or the workflow scope (classic PAT)."
			else
				msg="The push was refused because upstream changed files under .github/workflows/, which GITHUB_TOKEN is never allowed to push. Add a repository secret UPSTREAM_SYNC_TOKEN holding a token with Contents, Pull requests and Workflows write access (see the comments in .github/workflows/upstream-sync.yml)."
			fi
			echo "::error title=Upstream sync push refused::$msg"
			summary "" "**Failed:** $msg"
		else
			echo "::error title=Upstream sync push failed::git push to $SYNC_BRANCH failed; see the log above."
			summary "" "**Failed:** git push to \`$SYNC_BRANCH\` failed; see the job log."
		fi
		exit 1
	fi
fi

# PR body. Upstream commit subjects are untrusted text: keep them in a fenced
# block (no @mentions, no #123 autolinks to the wrong repo) and strip backticks
# and tildes so they can't close the fence.
merge_base="$(git merge-base "$base_sha" "$upstream_sha" || true)"
body="$WORK_DIR/body.md"
{
	echo "Automated pull request bringing [\`$UPSTREAM_REPO\`](https://github.com/$UPSTREAM_REPO) \`$UPSTREAM_BRANCH\` into \`$BASE_BRANCH\`."
	echo "It is refreshed by the **Upstream Sync** workflow (\`.github/workflows/upstream-sync.yml\`) whenever upstream moves."
	echo
	echo "- Upstream commit: [\`${upstream_sha:0:10}\`](https://github.com/$UPSTREAM_REPO/commit/$upstream_sha)"
	echo "- New upstream commits: **$behind**"
	if [ -n "$merge_base" ]; then
		echo "- Upstream diff: https://github.com/$UPSTREAM_REPO/compare/$merge_base...$upstream_sha"
	fi
	echo
	case "$conflict_state" in
		clean) echo "### Merge status: no conflicts expected" ;;
		conflicts)
			echo "### Merge status: CONFLICTS"
			echo
			echo "These files conflict with \`$BASE_BRANCH\` and must be resolved before merging (see below):"
			echo
			echo '~~~text'
			tr -d '`~' < "$conflicts_file"
			echo '~~~'
			;;
		*) echo "### Merge status: unknown (see the workflow log)" ;;
	esac
	echo
	echo "### New upstream commits"
	echo
	echo '~~~text'
	git log --no-merges --format='%h %s' --max-count="$MAX_LISTED_COMMITS" "$base_sha..$upstream_sha" | tr -d '`~'
	listed="$(git rev-list --no-merges --count "$base_sha..$upstream_sha")"
	if [ "$listed" -gt "$MAX_LISTED_COMMITS" ]; then
		echo "... and $((listed - MAX_LISTED_COMMITS)) more"
	fi
	echo '~~~'
	echo
	echo "### How to merge"
	echo
	echo "- Merge with **Create a merge commit**. Do not squash or rebase: that drops upstream's history, and every later sync would conflict on the same changes again."
	echo "- If there are conflicts, either use GitHub's **Resolve conflicts** button (fine for small text conflicts), or locally:"
	echo
	echo '  ```sh'
	echo "  git fetch origin"
	echo "  git switch -C $SYNC_BRANCH origin/$SYNC_BRANCH"
	echo "  git merge origin/$BASE_BRANCH      # resolve conflicts, build, run tests"
	echo "  git push origin $SYNC_BRANCH"
	echo '  ```'
	echo
	echo "  A \`RobustToolbox\` submodule conflict usually means keeping upstream's pointer (during that merge, \`HEAD\` is upstream):"
	echo "  \`git update-index --cacheinfo 160000,\$(git rev-parse HEAD:RobustToolbox),RobustToolbox\`, then \`git submodule update\` and check that the build still works."
	echo "- While this PR is open and \`$SYNC_BRANCH\` has commits that did not come from upstream, the workflow leaves the branch alone, so pushed resolutions are safe. Newer upstream commits arrive in the next sync PR after this one is merged."
	echo "- Do not open other PRs from \`$SYNC_BRANCH\`; the workflow force-pushes it to upstream's \`$UPSTREAM_BRANCH\` when it holds no unmerged work."
} > "$body"

title="Sync with upstream $UPSTREAM_REPO"
if [ -n "$pr_number" ]; then
	echo "Updating PR #$pr_number"
	run gh pr edit "$pr_number" --repo "$REPO" --title "$title" --body-file "$body"
	pr_url="https://github.com/$REPO/pull/$pr_number"
else
	echo "Opening a new sync PR"
	set +e
	if [ "$DRY_RUN" = "1" ]; then
		echo "[dry run] would run: gh pr create --repo $REPO --base $BASE_BRANCH --head $SYNC_BRANCH --title \"$title\" --body-file $body"
		pr_url="(dry run)"
		create_status=0
	else
		pr_url="$(gh pr create --repo "$REPO" --base "$BASE_BRANCH" --head "$SYNC_BRANCH" --title "$title" --body-file "$body" 2> "$WORK_DIR/pr.err")"
		create_status=$?
	fi
	set -e
	if [ "$create_status" -ne 0 ]; then
		cat "$WORK_DIR/pr.err" >&2
		if grep -qi "not permitted to create or approve pull requests" "$WORK_DIR/pr.err"; then
			msg="GitHub Actions may not open pull requests in this repo. An admin must enable Settings > Actions > General > Workflow permissions > \"Allow GitHub Actions to create and approve pull requests\" (also at the org level), or set the UPSTREAM_SYNC_TOKEN secret. The $SYNC_BRANCH branch was pushed; a PR can be opened from it by hand."
		else
			msg="gh pr create failed; see the log above. The $SYNC_BRANCH branch was pushed; a PR can be opened from it by hand."
		fi
		echo "::error title=Upstream sync PR not created::$msg"
		summary "" "**Failed:** $msg"
		exit 1
	fi
fi

echo "Sync PR: $pr_url ($conflict_state)"
summary "- Sync PR: $pr_url" "- Merge status: **$conflict_state**"
if [ "$conflict_state" = "conflicts" ]; then
	echo "::warning title=Upstream sync has conflicts::$(wc -l < "$conflicts_file" | tr -d ' ') file(s) conflict with $BASE_BRANCH; resolve them in $pr_url"
	summary "" "Conflicting files:" "" '```text' "$(cat "$conflicts_file")" '```'
fi
if [ "$DRY_RUN" = "1" ]; then
	echo "----- PR body (dry run) -----"
	cat "$body"
fi
