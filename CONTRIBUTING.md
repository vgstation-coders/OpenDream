CONTRIBUTING TO VGSTATION'S OPENDREAM
=====================================

This repo is [vgstation13](https://github.com/vgstation-coders/vgstation13)'s downstream fork of [OpenDream](https://github.com/OpenDreamProject/OpenDream). It follows upstream `master` and adds the fixes vg needs to compile and run on OpenDream. Every push to `master` publishes this fork's [`latest` prerelease](https://github.com/vgstation-coders/OpenDream/releases/tag/latest). vgstation13's CI is being switched to lint with the DMCompiler from that release, so once that's done a broken `master` here breaks CI for vg.

The rules from [vgstation13's CONTRIBUTING.md](https://github.com/vgstation-coders/vgstation13/blob/Bleeding-Edge/CONTRIBUTING.md) apply here as well. The rest of this file covers what's different for an engine fork.

# Here or upstream?

Every line we carry that upstream doesn't have will cause merge conflicts later. Keep this fork as close to upstream as you can.

* **BYOND-parity fixes and general bugs** (a builtin that returns the wrong value, a missing proc, a compiler crash, a rendering bug): these are bugs in OpenDream, not in vg. Fixing one here to unblock vg is fine, but **also open the same fix [upstream](https://github.com/OpenDreamProject/OpenDream)**, or at least link the upstream issue in your PR. Once upstream merges it, the next sync replaces our copy with theirs.
* **vg-specific changes** (workarounds only vg needs, defaults tuned for vg, features upstream doesn't want): these stay here. Keep them small, keep them separate from upstream code where you can, and say in the PR why it can't go upstream.
* **New features that aren't BYOND parity** go through upstream's [RFC process](https://github.com/OpenDreamProject/rfcs) if you want them upstream. If they're vg-only, discuss them with vg's coders first.
* **Don't reformat or reorganise upstream code.** It makes no difference to the result and causes conflicts on every sync.

If you're not sure, ask in the vgstation code Discord (link in [vgstation13's README](https://github.com/vgstation-coders/vgstation13#readme)).

# Upstream syncs

Upstream changes come in through pull requests that merge `OpenDreamProject/OpenDream` `master` into our `master`. A scheduled workflow that opens these PRs automatically is planned. Until it's merged, a maintainer does the sync by hand.

* **Sync PRs only contain the merge.** Resolve conflicts in the PR, and don't add unrelated fixes.
* **Use a merge commit, not squash or rebase,** so git keeps upstream's history and the next sync only shows new changes.
* When resolving a conflict, check whether upstream has fixed the problem one of our patches works around. If it has, drop our patch and keep upstream's code.
* A sync isn't ready until the tests pass and vgstation13 still compiles and boots (see below).

# Testing

**Test your changes. PRs that don't build or fail tests will not be merged.**

* Build with `dotnet build -c Release` and run OpenDream's tests with `dotnet test Content.Tests` and `dotnet test Content.IntegrationTests`. You don't need to run RobustToolbox's tests.
* **Behaviour changes need a DM test.** Put it in `Content.Tests/DMProject/Tests` (or `Content.IntegrationTests/DMProject/Tests` if you need atoms or a map). Each test is one `.dm` file with a `/proc/RunTest()`. Check the result against real BYOND where you can, and say in the PR that you did. See upstream's [testing wiki page](https://github.com/OpenDreamProject/OpenDream/wiki/Automated-Testing-&-Code-Coverage) for the test flags.
* **Test against vgstation13.** This fork exists to run vg, so make sure vg still works:
  1. Compile vg with your build: `DMCompiler vgstation13.dme --suppress-unimplemented --define=CIBUILDING`. You should get no new errors or warnings.
  2. Run `OpenDreamServer` with the resulting `.json` and connect with `OpenDreamClient`. Check that the server boots to the lobby without new runtimes. If your change affects anything visible, join a round and check it.
  3. Put what you tested in the PR. Include screenshots for rendering or UI changes.

  A workflow that runs this smoke test in CI is in progress. Once it's merged, CI will run it for you, but you should still check visible changes yourself.

# Pull requests

* **Pull requests must be atomic.** One set of related changes per PR. Don't bundle a parity fix, a vg workaround and a performance change in the same PR. Small PRs are easier to review here and easier to send upstream.
* **Fill in the PR template.** Say whether the change is vg-specific or should also go upstream, and link the upstream PR or issue if there is one.
* **Don't merge your own PRs.** Merging here changes the compiler vg's CI uses, so get someone else to review it first.
