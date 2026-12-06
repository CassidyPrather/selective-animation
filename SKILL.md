---
name: selective-animation
description: Per-viewer avatar animation for VRChat — a pointer that selects the people it rests on (one VRCRaycast against PlayerLocal), circles of avatars that see each other, and a probe to test both in a client
---

# selective-animation

Unity 2022.3 project at the repository root (the "main project", which is the
dev harness) with redistributable VPM packages as directories under
`Packages/`. The VRChat SDK arrives through the vendored bootstrapper on first
editor open and never enters git. Code is AGPL-3.0-or-later with the
VRChat/Unity linking exception in `LICENSE_ADDENDUM`.

## Repo Map

- `Assets/` — the development harness project's own content; nothing shipped lives here.
- `Packages/net.wirenook.selective-animation/` — the package. `Editor/Selector.cs` (the pointer, its reticle and the latch), `Editor/Circle.cs`, `Editor/AudienceLayers.cs` (who a layer is for), `Editor/SkinnedShapes.cs` (the reticle and lamps, meshes made in code), `Editor/SelectiveAnimationBuild.cs` (the four prefabs; `Rebuild`, `Verify`), `Editor/SelectiveCheck.cs` (plays the generated animators against the model). `Runtime/Core/` holds the names, the `Audience` algebra and `LatchModel`, with tests. README says what each mechanism is and what only a client can confirm.
- `Packages/com.vrchat.core.bootstrap/` — VRChat's resolver bootstrapper, vendored byte-for-byte. Don't touch.
- `Packages/vpm-manifest.json` — the main project's VPM dependencies (by default the VRChat Avatars SDK, lilToon, and Modular Avatar; NDMF and `com.vrchat.base` are locked as their dependencies). MA and NDMF don't compile without the SDK, because it ships the `System.Collections.Immutable` and Harmony they use. Edit it with a VPM client (ALCOM / `vrc-get`), not by hand.
- `Packages/.gitignore` — allowlist inversion keeping resolver-installed packages out of git. Load-bearing.
- `ProjectSettings/` — pinned Unity project configuration (`ProjectVersion.txt` names the editor build).
- `scripts/` — the checks and builds; CI runs these same scripts, nothing else.
- `.github/workflows/ci-cd.yml` — lint-and-test on push/PR, package publish on release.
- `.githooks/pre-commit` — the fast checks; opt in with `scripts/setup-git.sh`, which also sets the filter that keeps a setting the editor flips on its own out of `ProjectSettings.asset` diffs. It refuses a scene with NDMF's hidden activator in it; `Assets/DevTools/Editor/SceneSaveTidy.cs` keeps that object out of saved scenes.
- `Website/index.html` — placeholder package page; unthemed, unpublished, awaiting a future pass.
- `CREDITS.md` — intake ledger for everything third-party.

This repository is developed inside [cass-avatar](https://github.com/CassidyPrather/cass-avatar), which mounts it and its sibling packages as submodules under `modules/` and opens them all in one Unity project. Generated prefabs and animators are rebuilt from code (`Tools > Wirenook > ...`), never edited by hand.

## Commands

```bash
scripts/check-meta.sh          # every visible file has a committed .meta
scripts/check-manifests.py     # package.json sanity across Packages/
scripts/format.sh --check      # dotnet-format over the CI-visible C#
scripts/test.sh                # headless NUnit run of Runtime/Core + Tests
scripts/build-packages.sh      # VPM .zip + .unitypackage per package -> dist/
```

## The SDK Boundary

- The VRChat SDK and Unity are proprietary; the repository must stay clonable,
  checkable, and testable without either installed.
- `Packages/*/Runtime/Core/` is engine-free C#. `scripts/test.sh` compiles it
  with plain dotnet against NUnit alone, so a `using UnityEngine` in Core is a
  CI failure, not a style nit. Engine and SDK glue lives outside Core and is
  exercised in the editor instead.
- Tests use classic NUnit asserts only: the same files must pass `dotnet test`
  and the editor's Test Runner, and the classic API is the overlap.
- Never weaken the `Packages/.gitignore` allowlist; it is what makes committing
  non-redistributable material structurally impossible.

## House Rules

- Every asset gets a `CREDITS.md` line at intake — source, author, license, URL. CC0 first.
- Nothing proprietary and nothing licence-incompatible enters this repository; generate or draw it instead.
- Unity editor stays on 2022.3.22f1, the version VRChat supports. Runtime Unity packages in `Packages/manifest.json` (Timeline, TextMeshPro, AI Navigation, uGUI) stay at the versions the VRChat client ships. Only editor-only tooling (IDE integrations, Test Framework) tracks the latest.
- Version lives in `package.json`; a release publishes every package whose version matches the tag.
- `main` is the only long-lived branch. Commit to it; work that runs beside other work (a cloud session, a parallel task) goes on a short-lived branch of its own and comes back by pull request, and GitHub deletes the branch once it is merged.
- The linking exception in `LICENSE_ADDENDUM` is load-bearing legal text. Don't reword it casually.

## Rules that are easy to break

- **Nothing that decides who is selected may be synced or driven.** Each viewer's client works out `Pointed`, `Level` and `Selected` for itself, from a raycast result and animations that write animator parameters. Syncing any of them makes everyone selected. Parameter drivers only copy the answer into `IsSelected` and move the wearer's own buttons.
- **The latch and `LatchModel` are one design in two places.** Change a threshold, a rate or a transition in `Selector.AddLatch` and in `Runtime/Core/LatchModel.cs` together; `Verify` plays the animator against the model and fails when they part by more than six frames.
- **The two rays must leave from one place with one reach.** Sense compares their hit ratios; different origins or reaches make the comparison meaningless.
- **The reticle is outside the mount and the mount is not under a bone.** Under the head, VRChat shrinks it out of the wearer's view; under the mount, the head drags the reticle off its surface for a frame.
- **A circle's beacon is local only and its watch is not.** The other way round, or both the same, and either everyone or no one is a member.
- **`Audience.For` goes first on a transition.** Each way of belonging becomes an alternative transition; a condition added before it lands on the first alternative only. Put shared conditions in the audience with `And`.
- **A float fact's opposite leaves out the threshold itself.** Keep thresholds off the values a parameter rests at (a half, for one that is 0 or 1).
- **Shapes are bound in the pose their bones have when `SkinnedShapes.Build` runs.** Reset bone scales to one before building; the last build left them at their resting (hidden) scale.
- **Nothing here has run in VRChat.** `Wirenook Selective Probe` is how each premise gets confirmed; keep its lamps in step with the mechanisms (one lamp per thing only a client can show).
