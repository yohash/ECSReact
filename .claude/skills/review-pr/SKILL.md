---
name: review-pr
description: Review an ECSReact pull request end to end, keeping the computer awake while it tests. Check out the PR branch, review the diff for ECS correctness (system groups and the frame / fixed-step action lanes, command buffers and sort keys, Burst and native-collection lifetimes, reducer purity), code generator correctness and generated-code drift, package and release hygiene and documentation drift; leave inline comments; run the PR's Verification checklist in the live Unity Editor via the Unity CLI (compile gate, EditMode and PlayMode tests, regeneration diffs, samples in Play mode); commit the Unity .meta files the PR is missing; tick the PR body's checklist; post a summary with a verification table; then watch the PR for two hours to re-verify the author's follow-up changes. Use when asked to review, verify or QA an ECSReact PR (e.g. "review PR 24", "/review-pr 24").
---

# Review & verify an ECSReact PR

Argument: a PR number or URL (`$ARGUMENTS`). The repo is `yohash/ECSReact`. `gh` may only be at `C:\Program Files\GitHub CLI\gh.exe`.

Work through the phases in order, and keep the user posted after each one.

**What running this skill approves.** Everything posted to GitHub is outward-facing, and the repo owner has approved these actions as part of every review. Asking the user to run this skill is the approval: do them as each phase says, without asking again:
- **keep the computer awake** for the whole review: turn idle sleep off as the very first step (Phase 1, step 0), and restore the computer's normal sleep as the very last (Phase 7, "When the watch ends"). If the host can't hold it, say so and carry on;
- **post the inline review** (Phase 3), **tick the PR body's checklist** and **post the summary comment** (Phase 6);
- **commit and push Editor-generated `.meta` files** to the PR branch (Phase 5);
- **post follow-up comments** during the watch (Phase 7).

If the user limits any of these when they start the review, follow what they say. If a permission check blocks one of them anyway (pushing to the PR branch has been blocked before), stop and ask the user rather than working around it. Never approve, request changes, merge, or push anything else unless the user asks.

**Editor-generated files** are the one kind of fix the reviewer makes rather than sends back. In this repo that means the Unity `.meta` files for the PR's new files and folders (and `Packages/packages-lock.json`, in the rare PR that changes `Packages/manifest.json`). Only the Editor writes these correctly, and hand-made GUIDs collide. Those commits hold Editor output only, never hand edits.

**Regenerated code is not in that category.** When a PR changes a generator, the samples' committed `_Generated` folders must be regenerated in the same PR, and that's the author's job: a stale `_Generated` is a finding (Phase 2.6, Phase 5 "Regeneration"). Every other fix goes back to the author too.

## The repo in brief

Read the root `README.md`, `Assets/ECSReact/CHANGELOG.md` and the `Documentation/` pages the PR touches before reviewing (`Architecture.md` and `API.md` always). Also read memory `ecsreact-unity-validation-workflow` if it exists: it records the Editor-side gotchas found in earlier reviews. In short:

- **One Unity development project** (Unity `6000.3.20f1`, see `ProjectSettings/ProjectVersion.txt`; Entities `1.4.x`). The package `com.ecsreact.core` is **embedded under `Assets/ECSReact`**, not `Packages/`, so Package Manager doesn't register it and Unity imports it (and writes its metas) like any asset.
  - `Runtime/` → asmdef `ECSReact.Core.Runtime`, namespace `ECSReact.Core`.
  - `Editor/` → asmdef `ECSReact.Core.Editor`, namespaces `ECSReact.Editor` / `ECSReact.Editor.CodeGeneration` (the generators, the dashboard, custom editors).
  - `Samples~/` → `SimpleSetup`, `BattleSystemDemo`, `AddressableMounters`, each with its own asmdef (`ECSReact.Samples.*`, `ECSReact.AddressableUtils.Runtime`). The two demo samples commit their generated code in `<sample>/_Generated/<namespace path>/`.
- **Tests live outside the package**, in `Assets/Tests/Editor` (`ECSReact.Tests.Editor`, EditMode: `BridgeSourceTests`, `CompiledEdgeTests`, `HeadlessGeneratorTests`, `SystemOrderPlannerTests`) and `Assets/Tests/PlayMode` (`ECSReact.Tests.PlayMode`: the fixed-lane timing, group placement and ordering tests). Both are `autoReferenced: false` with `UNITY_INCLUDE_TESTS`. PlayMode tests build throwaway `World`s from `[DisableAutoCreation]` fixtures.
- **The data flow** is UI → `Store.Dispatch` / `ECSActionDispatcher` → action entities → middleware → reducers → state singletons → `StateChangeNotificationSystem<T>` → `UIEventQueue` → `ReactiveUIComponent`s. Users write `[Reducer]` `IReducer<TState, TAction>` and `[Middleware]` `IMiddleware<TAction>` structs; the **ISystem Bridge Generator** wraps each in a Burst-compiled `ISystem`, and three state generators emit the registry, UI notifier and subscription helpers. Generated code is part of the API: a generator change is a breaking change for every user unless the output is identical.
- **System groups and lanes** (the authoritative tree is in `Architecture.md` → *System Update Groups*; the timing table is in `API.md` → *Action Lanes*):
  - frame lane: `MiddlewareSystemGroup` → `ReducerSystemGroup` → `ActionCleanupSystemGroup` in `SimulationSystemGroup`, played back from `BeginInitializationEntityCommandBufferSystem` / `JobActionCollectorSystem`; entities carry `ActionTag`;
  - fixed lane (`[FixedStepAction]`): `FixedActionSystemGroup`, `OrderLast` in `FixedStepSimulationSystemGroup` after `EndFixedStepSimulationEntityCommandBufferSystem`, holding `FixedActionCommandBufferSystem` → `FixedMiddlewareSystemGroup` → `FixedReducerSystemGroup` → `FixedActionCleanupSystem`; entities carry `FixedActionTag`;
  - `UINotificationSystemGroup` in `PresentationSystemGroup`.
- **Publishing is automatic and immediate:** `.github/workflows/publish-upm.yml` runs on any push to `main` that touches `Assets/ECSReact/package.json`. If that version has no `v<version>` tag yet, it `git subtree split`s `Assets/ECSReact` onto `upm` (force-pushed) and tags it. **A version bump in `package.json` publishes on merge**, whatever the CHANGELOG says. Consumers following `#upm` (e.g. Terrabomb-ECS) get it on their next resolve.
- **PR bodies** usually have **Problem**, **Fix**, sometimes **Behaviour change** / **Out of scope**, a **Not verified here** note (most PRs are written in a container with no Unity or C# compiler, so *nothing has been compiled*), and a **Verification (merge requirements)** checklist of checkbox steps. Those steps are this skill's test cases, and the boxes are ticked on the PR body as they pass.

## Phase 1: Get on the PR branch

0. **Keep the computer awake** before anything else: request a hold on idle sleep (e.g. `request_keep_awake` with `until: "session_idle"`), so Unity runs, Play-mode tests and the 2-hour watch aren't cut off. Tell the user it's on. If the host can't hold it, say so and carry on.
1. `gh pr view <N> --json headRefName,headRefOid,baseRefName,title,body,files,additions,deletions,closingIssuesReferences`. If it fixes an issue, read the issue and its discussion too (`gh issue view <I> --comments`): the agreed approach is part of what you review against.
2. Compare it with `git status -sb` and `git rev-parse HEAD`. If they differ:
   - the working tree must be clean (if it isn't, stop and ask). In particular, `Assets/ECSReact/Samples~` must not be renamed to `Samples` (the renamed folder is **not** gitignored: git shows the whole `Samples~` tree as deleted), and there must be no `Assets/_Generated/` or `Assets/_PRVerification/` left over;
   - `git fetch origin`, then `git checkout -b <head> --track origin/<head>`, or `git checkout <head> && git pull --ff-only` if the branch exists;
   - confirm `HEAD == headRefOid`.
3. Check that `Packages/manifest.json` on the branch still has `com.unity.pipeline`, which the Unity CLI needs to reach the Editor. If it's missing, tell the user before going on.
4. Tell the user if Unity was open on a different branch. Unity only re-imports after the branch switch once it has focus (see Phase 5).

## Phase 2: Code review

1. **Read the full diff:** `git diff origin/<base>...HEAD`. Read runtime code first, then the generators, then generated sample code, then tests, then docs. Use a scratchpad for big diffs.

2. **Callers:** for every changed public signature, removed member or new API, grep `Assets/` for users: the runtime, the generators **and the source strings they emit** (a generator method that writes `"ECSActionDispatcher.GetActionWriter("` is a caller), `Samples~/` including `_Generated/`, `Assets/Tests/`, and the code blocks in `Documentation/*.md` and the CHANGELOG. Look for callers that weren't updated, stale comments, and dead code left behind.

3. **ECS correctness.** The library's value is that the pipeline runs in a predictable order, every frame and every step. Check:
   - **Group placement:** systems use the plain `[UpdateInGroup(typeof(...))]`, `[UpdateBefore]`, `[UpdateAfter]`. Entities matches these by exact type and **silently ignores subclasses**, so a new attribute deriving from `UpdateInGroupAttribute` is a blocking bug (0.3.0 removed five of them). An attribute on an abstract base system *is* inherited by subclasses that have none of their own.
   - **Ordering:** a new system that must run before or after another in the pipeline says so with attributes, not by relying on creation or name order. `OrderFirst` / `OrderLast` and `[UpdateBefore/After]` targets are in the same group (Entities ignores cross-group ones with a warning). No attribute closes a cycle (Entities throws when it sorts the group).
   - **Lanes:** anything that handles fixed-lane actions sits in `FixedMiddlewareSystemGroup` / `FixedReducerSystemGroup` and queries `FixedActionTag`; frame-lane code queries `ActionTag`. Lane is decided per action type through `ActionLane<T>.IsFixed`, never per call site. A new dispatch path routes by lane like `ECSActionDispatcher.Dispatch` / `ActionWriter.Dispatch`. Claims about *when* an action is processed match the *Action Lanes* table (same step, next step, next frame), and a timing change updates that table and has a PlayMode test.
   - **Command buffers:** dispatches go through the lane's command buffer system; jobs that write to one call `ECSActionDispatcher.RegisterJobHandle` (which uses `AddJobHandleForProducer`) so playback waits for them. Buffers are not cached across updates of their system (0.2.0 fixed one that was reused after playback while paused). Sort keys are unique per writer: no `sortKey + 1`, use `ActionWriter.NextSortKey()`. Don't rely on playback order between actions dispatched by different systems: it interleaves by sort key (`API.md`). Commands queued into `EndFixedStepSimulationEntityCommandBufferSystem` from inside `FixedActionSystemGroup` play back next step, since it has already played back.
   - **`OnCreate`:** `AddSystemsToRootLevelSystemGroups` creates every system, then calls `OnCreate` in list order, so an `OnCreate` must not touch another system's command buffers or state. Queries and lookups are created in `OnCreate` (`IMiddleware.OnCreate`), not per update.
   - **Structural changes:** no structural change while iterating a query or holding a `ComponentLookup` / `DynamicBuffer` (generated middleware bulk-reads to `NativeArray`s and plays its filter ECB after the loop for this reason).
   - **Burst:** generated systems and `IReducer` / `IMiddleware` logic are Burst-compiled unless `DisableBurst = true`. In that code: no managed types (classes, strings, arrays, delegates, boxing), no `Debug.Log` with interpolated strings, no exceptions for control flow, no static mutable fields other than `SharedStatic`. `ActionWriter` and `ECBActionExtensions` must stay Burst-compatible. Main-thread-only calls (`ECSActionDispatcher.GetActionWriter`, `World` access) stay outside `[BurstCompile]` methods, as in the generated `OnUpdate`.
   - **Native collections:** every `Allocator.Temp` / `TempJob` allocation is disposed on every path; `Persistent` ones have an owner that disposes them (and a test that would leak-check). Copies of a struct holding a native container share its memory: comparing a state to a "previous" copy compares live data with itself (the known `StateChangeNotificationSystem<T>.lastState` problem), and a disposed copy leaves dangling handles in the others. `IsCreated` guards don't make a use-after-dispose safe.
   - **State and determinism:** reducers only read their `state`, `action` and `SystemState` (`BestPractices.md`: cross-state lookups belong in middleware, via action enrichment); no `UnityEngine.Random`, `Time.*`, `DateTime`, or `NativeHashMap` iteration order feeding state. `IGameState` types used by the notifier implement `IEquatable<T>` correctly (all fields compared). New state singletons are created and destroyed through `SceneStateManager` / the registry, and a second `SceneStateManager` or a domain reload doesn't duplicate or leak them.
   - **UI side:** subscriptions are symmetric (`SubscribeToStateChanges` / `UnsubscribeFromStateChanges` across `OnEnable` / `OnDisable` / `OnDestroy`), static C# events don't keep destroyed components alive, `UIEventQueue`'s frame budget and priorities still hold (`Critical` skips the budget), and element reconciliation keys stay stable.

4. **Code generator correctness** (any change under `Editor/CodeGeneration/`):
   - **Output is deterministic:** sorted by ordinal, no timestamps, no machine paths, no dictionary-order dependence. Running twice gives byte-identical files.
   - **Names are emitted correctly** for the global namespace (generated into `Global`, but referenced as `global::Foo`, the 0.4.1 bug), nested types, generic and fully-qualified type names (`CodeGenUtils.GetFriendlyTypeName`), and types with the same name in two namespaces. Emitted `typeof(...)` in attributes is `global::`-qualified.
   - **Scope:** discovery covers every assembly (0.1.6 fixed a filter that missed some) but `Order` only orders systems inside one assembly; generated code never references another assembly's generated types.
   - **Failure modes:** when scripts don't compile, the bridge generator generates nothing and removes ordering files under its own output path only. Removing or renaming a `[Reducer]` / `[Middleware]` leaves the documented recovery path working (`API.md` → *Execution order*). Out-of-date kept files are warned about, not silently trusted.
   - **Editor hygiene:** generator `EditorWindow`s are created with `ScriptableObject.CreateInstance` / `HeadlessGenerator.Create<T>()` and destroyed (never `new`); `OnEnable` discovery is skipped when `HeadlessGenerator.IsCreating`. Logs use the `[ECSReact]` prefix for warnings users must act on.
   - **Emitted code is held to section 3:** a template that emits a wrong attribute, a missing `RegisterJobHandle` or an undisposed allocation ships that bug into every user's project.

5. **Tests back the claims:**
   - new behaviour has a test that would fail without it. Where the PR claims a test catches a regression, spot-check one by reading it (and in Phase 5, by mutating the code locally);
   - generator changes have `BridgeSourceTests` / `SystemOrderPlannerTests`-style tests on the emitted source, and anything about *running* systems (placement, order, timing) has a PlayMode test that builds a `World` from `[DisableAutoCreation]` fixtures declared exactly as the generator emits them;
   - fixtures that should mirror generated code actually match the current template (compare them with a freshly generated file);
   - tests clean up: worlds disposed in `TearDown` / `finally`, statics (`TestLog`, `OrderingLog`) reset, `HeadlessGenerator` scopes disposed, no files left under `Assets/`;
   - tolerances weren't loosened, `[Ignore]`s added, or cases removed to make something pass.

6. **Generated sample code.** If the PR changes what a generator emits, both samples' `_Generated` folders must be regenerated in the PR, with their existing `.meta` files kept (GUIDs unchanged). Hand edits to generated files are a finding: they're lost on the next run. Phase 5 checks this by regenerating and diffing.

7. **Package constraints and smells:**
   - `package.json` dependencies match what the asmdefs reference, and `unity` / `unityRelease` is still the real minimum. Known pre-existing: `ECSReact.Core.Runtime` and the sample asmdefs reference `Unity.Physics`, which `package.json` doesn't list and no runtime code uses. Don't report it as new; do flag a PR that starts *using* Physics without adding the dependency;
   - optional packages (Addressables, TextMeshPro, Input System) are only reached from samples or conditionally compiled assemblies (`versionDefines` + `defineConstraints`), never from `ECSReact.Core.Runtime`;
   - `ECSReact.Core.Editor` stays editor-only; runtime code has no `UnityEditor` reference outside `#if UNITY_EDITOR`;
   - **making it "just work":** swallowed exceptions, `try { } catch { }` around generation or discovery, `IsCreated` / null guards that hide a lifecycle bug, warnings suppressed, `[DisableAutoCreation]` or `DisableBurst` added without a reason;
   - **repo conventions:** one public type per file in a folder grouped by role, two-space indentation and the surrounding file's brace style, namespaces as above, test asmdefs `autoReferenced: false` with `UNITY_INCLUDE_TESTS`, XML doc comments on public API.

8. **Documentation alignment:** check `Documentation/*.md`, the root README, the CHANGELOG, XML doc comments and the PR body against what the code really does:
   - `API.md` trees and signatures match the code; `Architecture.md`'s group tree matches the attributes in `SystemUpdateGroups.cs` and the command buffer systems;
   - code examples in the docs still compile against the changed API (the 0.2.0 `Process` signature change is the model case);
   - a breaking change has an *Upgrading to X.Y.Z* section in `Setup.md`, saying whether users must regenerate;
   - "not verified" or "known limitation" statements are still honest.

9. **Release and package hygiene:**
   - **Versioning:** while in 0.x, a breaking change (API, generated code users must regenerate, behaviour users rely on) bumps the minor version; fixes bump the patch. The CHANGELOG entry follows the existing style: `## \[X.Y.Z] - YYYY-MM-DD`, `### Added / Changed / Fixed / Removed`, a `######` heading per item with the issue number, **Breaking:** in bold, and "Regenerate after upgrading" when it applies;
   - **merging a `package.json` version bump publishes it immediately** (see "The repo in brief"). Check that the version is new (`git ls-remote --tags origin "v<version>"`), that it matches the CHANGELOG heading, and say in the summary that merging publishes;
   - `package.json` `samples` list matches the `Samples~` folders; URLs still point at real files;
   - **workflow edits:** publishing stays on pushes to `main` that touch `package.json`, and stays idempotent per version (the tag check);
   - **samples:** the tree is committed as `Samples~` (never `Samples/`), with no `Samples.meta` and no `Assets/_Generated/`;
   - **stray files:** no `*.csproj`, `*.sln` / `*.slnx`, `Library/`, `UserSettings/`, `Logs/`, test result XML, or `Assets/_PRVerification/`.

10. **Metas** are housekeeping, not findings: you commit missing ones in Phase 5. Note what's missing now:
    - every new file and folder under `Assets/` needs its `.meta`, including those under `Samples~` (Unity never writes those on its own, see Phase 5). PRs written without Unity often hand-write minimal metas (`fileFormatVersion` + `guid` only); Unity accepts and keeps them, so they're fine if the GUID is 32 lowercase hex characters;
    - deleted files' `.meta` files are deleted too (none orphaned);
    - every GUID in the PR is unique in the repo (`git grep -h '^guid:' -- '*.meta' | sort | uniq -d`). A duplicate GUID **is** a finding: it usually means a copied file.

11. **Rank** the findings: blocking, correctness risk, docs drift, minor, nit. Only include findings you've confirmed in the code. For an ordering, timing or lifetime finding, give the concrete sequence (which system, which frame or step, which buffer) or a failing repro.

## Phase 3: Inline comments

Post one review with every inline comment that maps to a line **on the RIGHT side of the diff** (the line has to be inside a diff hunk). Write the JSON to a scratchpad file and run:

```
gh api -X POST repos/yohash/ECSReact/pulls/<N>/reviews --input review.json
```

The JSON needs `commit_id` (the head SHA), `event: "COMMENT"`, a short `body`, and `comments[]` of `{path, line, side: "RIGHT", body}`. Start each comment with its rank in bold (`**Minor (test gap):**`, `**Blocking:**`). Findings outside the diff go into the Phase 6 summary.

## Phase 4: Find the verification cases

The test cases are the PR body's **Verification** checklist (often grouped as "Check out and compile", "Run the EditMode tests", "PlayMode tests", "Reproduce the original bug is gone", "Generated output is unchanged", "Failure path"). Also check the PR comments for extra steps (`gh pr view <N> --comments`). Turn them into a numbered checklist that keeps the PR's own numbering, and add:
- **the expected test counts** the PR states, per test assembly (for reference: `ECSReact.Tests.Editor` was 55/55 at 0.4.2);
- each item the PR says it **couldn't check**, such as Entities APIs it guessed, or behaviour that needs Burst, a domain reload or Play mode;
- **a regeneration diff** whenever the PR touches `Editor/CodeGeneration/`, even if the PR doesn't ask: either "byte-identical to `main`" or "the committed sample `_Generated` matches what this branch generates";
- **a reproduction on `main`** for a bug fix where it's cheap: the same probe failing on `main` and passing here is the strongest evidence;
- any cases your review suggests, e.g. a repro for a suspected bug, or a mutation that a new test should catch.

## Phase 5: Connect to Unity and verify

Load the `unity:using-unity` skill and follow it to the Unity CLI guidance. The keep-awake hold from Phase 1 step 0 must be on by now; if it isn't, request it before connecting.

**Connect:**
- Run `unity status --json`. If it fails, run `unity pipeline editors --json` and `unity editors running --json` to tell the cases apart:
  - **not running:** ask the user to open Unity;
  - **Safe Mode:** compile errors, which already fails the compile gate. Read `Editor.log` (`%LOCALAPPDATA%\Unity\Editor\Editor.log`) for `error CS`;
  - **unreachable:** Unity is unfocused, importing, or has a modal open. Ask the user to click into Unity, then poll `unity status --json` in a background loop until `"success": true`.
- **A branch switch needs focus.** The bridge can answer while Unity still runs the previous branch's code. If the compile gate still shows the old types, ask the user to click into Unity, and poll the gate (not just `unity status`) in a background loop.
- Report the Unity version, the port and any connection problems to the user.

**Compile gate:**
- Run `unity command script eval --file .claude/skills/review-pr/editor-state.cs --timeout 60 --result-only`. It reports:
  - `scriptCompilationFailed`, `isCompiling` and `isPlaying`;
  - whether Burst compilation is on, and the Entities / Burst / Collections versions Unity resolved;
  - the `package.json` version on disk, whether the samples are imported, and leftovers (`Assets/_Generated`, `Assets/_PRVerification`);
  - generator windows alive, split into docked (the user's) and orphaned (leaked);
  - every type in the loaded `ECSReact.*` assemblies.
- Confirm the PR's new types are listed, and types it deletes are not.
- Run `unity command console get --level error`, and check the warnings for `[ECSReact]` ones and new Entities warnings (e.g. ignored `UpdateBefore/After` across groups). PRs usually promise "no compile errors or new warnings".
- **If the PR doesn't compile,** every compile error is a blocking finding: quote it with its file and line. A compile error blocks the domain reload, so nothing new loads and no test runs. To keep verifying, you may apply the smallest fix for each error **locally and uncommitted**. Say so in every result that depended on it, and revert it in Clean up. Never commit or push those fixes.
- **Samples compile only when imported.** Nothing compiles `Samples~` until it's renamed, so the gate misses sample errors. Whenever the PR changes runtime API, generators, or sample code, import the samples (see "Samples" below) and run the gate again.

**Commit Editor-generated files** (right after the compile gate, before you create any test assets):
1. **Confirm the Editor is on this branch's code:** the gate passes with `isCompiling=false`, the PR's new types resolving and its deleted types gone.
2. **Metas for `Samples~`:** Unity doesn't import folders ending in `~`, so it never writes their metas. If Phase 2 found missing metas under `Samples~`, generate them while the samples are imported. Keep the new metas when you rename the folder back.
3. **List what Unity wrote:** `git status --porcelain --untracked-files=all | grep '^?? .*\.meta$'`. Also check that no committed meta was rewritten (`git status --porcelain -- '*.meta'`): a changed GUID in a hand-written meta is a finding.
4. **Judge them:** keep a `.meta` whose asset belongs to the PR. That means the `.meta` minus its extension is a file in `git diff --name-only --diff-filter=A origin/<base>...HEAD`, or a folder that holds one. Skip everything else, such as test leftovers, `Samples.meta`, `_Generated.meta`, or files from the user's own work.
5. **Commit by explicit path** (never `git add -A` or `git add .`), message `chore: add Unity .meta files for <short scope>`, listing them in the body and ending with the attribution trailer.
6. **Push:** `git push origin HEAD:<headRefName>`.
   - **Push rejected because the author pushed meanwhile:** `git pull --rebase origin <headRefName>`, re-run the compile gate, then push again.
   - **No push access** (e.g. a fork), or a permission check blocks the push: don't work around it. Ask the user, or put the files in the summary as a blocking item.
7. Use the new head SHA from here on: Phase 6 reports against it, and Phase 7 takes it as the baseline. Tell the user what you committed.

Unity only writes a `.meta` for a file it imported. If the PR adds a file Unity can't import, say so rather than leaving it silently unflagged.

**Tests:**
- Run both assemblies for any runtime or generator change; at minimum the ones the PR touches:
  - EditMode: `unity command test run --mode editor --filter-type Assembly --filter ECSReact.Tests.Editor --timeout 600 --result-only`;
  - PlayMode: `unity command test run --mode playmode --filter-type Assembly --filter ECSReact.Tests.PlayMode --async-tests true`, then poll `unity command test status` until it finishes.
- Results come back one entry per test with `fullName` and `status`. Count `Passed`, `Failed`, `Skipped` and `Inconclusive`, and compare them with the PR's stated counts and with the number of `[Test]` / `[UnityTest]` methods in the files.
- `--filter-type` accepts only `TestName`, `Assembly` or `Category`. To run one class, use `TestName` with a partial name.
- For a failure, quote the test's `message` and the first `stackTrace` frame in the summary.
- **Check that a new test can fail:** for the PR's key test, revert the fix it guards locally (one hunk), run that test, confirm it fails, then restore the file (`git checkout -- <file>`) and re-run. Report it as "regression caught" or as a test gap.

**Regeneration (whenever the PR touches `Editor/CodeGeneration/` or generated code):**
1. Import the samples (see "Samples" below), so discovery sees their states, reducers and middleware. The gate must pass.
2. Run `unity command script eval --file .claude/skills/review-pr/generate-all.cs --timeout 120 --result-only`. It lists the namespaces it discovered and returns each pass's `success` and summary. Output goes to `Assets/_Generated/`. The `ECSReact.Tests` namespace (the PlayMode fixtures' test state) is discovered too; ignore its output. **No refresh, no Editor focus until step 4**: with the samples imported, a refresh compiles every type twice.
3. Diff, ignoring metas:
   - `diff -r -x '*.meta' Assets/_Generated/ECSReact/Samples/BattleSystem Assets/ECSReact/Samples/BattleSystemDemo/_Generated/ECSReact/Samples/BattleSystem`, and the same for `Samples/SimpleSetup` against `Samples/SimpleSetup/_Generated/ECSReact/Samples/SimpleSetup`. An empty diff means the committed sample code is current; a non-empty one is a finding unless the PR explains it;
   - **"output unchanged" claims:** copy `Assets/_Generated` to the scratchpad, delete it (step 4), switch to the base branch (the samples can stay imported across the switch; wait for the gate), run `generate-all.cs` again, and `diff -r` the two outputs. Switch back and re-run the gate.
4. Delete `Assets/_Generated` and `Assets/_Generated.meta` before anything refreshes.
5. Run the gate again and check that no generator window was orphaned by the run.

Stale generated code makes the build fail, and a failed build leaves the Editor running the *old* generator. If the committed `_Generated` code doesn't compile against this branch, move the broken files aside (outside `Assets/`), let it compile, regenerate, then put them back before committing anything.

**Samples (when the PR touches them, changes runtime behaviour, or asks for a sample to be run):**
- Samples live in `Samples~`, which Unity hides. Confirm `Assets/ECSReact/Samples` doesn't exist, rename `Assets/ECSReact/Samples~` to `Samples`, and refresh (`AssetDatabase.Refresh()`). Unity imports it with its existing metas.
- Open a sample scene with `EditorSceneManager.OpenScene` (`Assets/ECSReact/Samples/SimpleSetup/SimpleSetup.unity`, `Assets/ECSReact/Samples/BattleSystemDemo/BattleSystemDemo.unity`). Check the console for missing-script warnings and errors.
- `AddressableMounters` needs the Addressables package (in this project's manifest) and has no scene; compiling it is the check.
- **Always restore:** open an empty scene (`EditorSceneManager.NewScene`), rename `Samples` back to `Samples~`, delete the generated `Samples.meta`, and refresh. Check that `git status` no longer shows the `Samples~` tree as deleted. Do this before any commit, and in Clean up even if a step failed.

**Play mode smoke tests:**
- Before starting, run `unity command editor set_auto_tick` and `unity command editor.playmode set_run_in_background`: without them the unfocused Editor throttles, and `BattleSystemDemo`'s 2 s `Task.Delay` initializer fails with "No characters in roster!". Turn both off afterwards with `-- --enabled false`.
- Start with `unity command editor.playmode start` (setting `EditorApplication.isPlaying` from a script eval doesn't start it). Entering Play mode reloads the domain, so hook probes after it starts.
- Drive the UI by script: `Button.onClick.Invoke()`, `CharacterStatusCard.OnPointerClick(null)`. Count delivered events by hooking `UIEventQueue.OnUIEventProcessed`, keeping counts in `AppDomain.CurrentDomain.SetData` so they survive between evals. Capture screenshots with `ScreenCapture.CaptureScreenshot` if a step asks for one.
- Inspect the world with `World.DefaultGameObjectInjectionWorld`: entity queries for state singletons and leftover action entities (there should be none outside their phase), and the systems in each ECSReact group in their sorted order, against what the PR claims.
- **Known pre-existing noise** (not findings): `ResourceMounter` 10 s timeouts for `UI/*` when `BattleSystemDemo` starts, and `CharacterHealthState` (a `NativeHashMap` state) never firing change events because the notifier's `lastState` is a shallow copy.
- Each CLI call takes about 2 s, so evals while playing sample only coarsely. For frame- or step-exact checks, prefer a throwaway `World`: `DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups` with the systems you need, `FixedStepSimulationSystemGroup.RateManager = null` for one step per update, `World.SetTime(...)` and `Update()` per step, all inside one eval, disposed in a `finally`. That's how the PlayMode tests do it.

**Running checks:**
- Always use `unity command script eval --file <path>` with C# written to a scratchpad file; inline `--code` gets mangled by quoting. `--timeout` is in seconds.
- Return a string from the script. With `--result-only`, a successful eval prints just that string as a JSON literal; unescape it with `sed 's/\\r\\n/\n/g; s/\\n/\n/g'`. A failed eval (including a script that doesn't compile) prints the full envelope instead: read `errors[0].message`.
- Script eval is not a full C# file: `ref` locals and some declarations don't compile there. Fully qualify types, and reach `private` / `internal` members (generator passes, test helpers) by reflection.
- To capture logs from a run, hook `Application.logMessageReceived` around it inside the same eval, or `unity command console clear` first and `console get --tail N` after.
- Put any test scenes, scripts or assets in `Assets/_PRVerification/`.

For each step, record **Pass / Partial / Fail / Not run**, what you actually did, and any gap between that and the step as written. Examples: "run by reflection, skipping the modal dialogs"; "checked with `CreateInstance`, not by opening the menu"; "measured in a throwaway World, not in Play mode". Note when the step as written can't produce its expected result: that's a finding.

**Clean up (always):**
- unhook any probes, `unity command editor.playmode stop`, and turn auto-tick and run-in-background off;
- open an empty scene, rename any `Samples` back to `Samples~`, and delete `Samples.meta`;
- delete `Assets/_Generated`, `Assets/_PRVerification` and their `.meta` files;
- destroy orphaned generator windows your runs created (the gate's `orphaned=` count; leave docked ones, which are the user's);
- check that `runInBackground` in `ProjectSettings/ProjectSettings.asset` (currently `0`) is unchanged;
- revert any local, uncommitted compile fixes and mutations;
- restore Burst compilation if you toggled it;
- if the tree was clean at the start, `git checkout -- ProjectSettings Assets/ECSReact Assets/Tests` for anything your runs re-serialized (opening scenes and refreshes can), then `AssetDatabase.Refresh()`. Don't revert metas you committed;
- check `git status`. An untracked `.meta` for the PR means the commit step missed it: commit it the same way. Delete any untracked meta left by your own test assets.

## Phase 6: Checklist and summary comment

**Tick the PR body's checklist.** Fetch the body (`gh pr view <N> --json body -q .body > body.md`), and for each step:
- passed as written: tick it (`- [x]`);
- passed by another route: tick it and append `_(Reviewer: <what was done instead>.)_`;
- not done, or failed: leave it unticked and append `_(Reviewer: not done / failed: <why>.)_`.

Change nothing else in the body. Write it back with `gh pr edit <N> --body-file body.md`.

**Post the summary** with `gh pr comment <N> --body-file summary.md`. Follow the shape of earlier reviews on this repo:
- a verdict headline (`## ✅ Verified in Unity: fixes #I, ready to merge`, or what blocks it), then "Reviewed at `<short SHA>` against issue #I, in the live Unity **<version>** Editor (via the Unity CLI bridge)";
- `### Verification`: a table of PR step | result | how it was checked / caveats, with the test counts per assembly, the regeneration diff result, and any `main` comparison;
- `### Against issue #I`, when the PR fixes an issue: each thing the issue asked for, done or deferred;
- `### Housekeeping`: the meta commit (short SHA and files), or that none was needed; and **whether merging publishes** (`package.json` bump to a version with no tag);
- `### Comments`: findings ordered blocking → correctness risks → docs drift → minor → nits, including those that couldn't go inline;
- a one-line **Recommendation**.

End the comment with `🤖 Generated with [Claude Code](https://claude.com/claude-code)`.

Then tell the user what you posted (with links) and anything still open, and start Phase 7.

## Phase 7: Watch for the author's response

Authors usually answer a review within the hour, with fix commits and inline replies, and sometimes merge soon after. Keep watching the PR for **2 hours after the Phase 6 summary is posted**, so your passing criteria get checked against what actually landed rather than against the author's description of it.

**Record a baseline** in a scratchpad file (`pr<N>-watch.md`):
- the reviewed head SHA, the summary comment URL and the time it was posted;
- every open item from Phase 6 and what would satisfy it.

**Set up the watch:**
- **Push first.** If the host can wake this session on new activity on this PR (comments, reviews, pushes), use that, and keep the 2-hour limit. Don't turn on any mode that makes this session push fixes to the author's PR or answer comments there.
- **Otherwise, poll.** Schedule six one-shot checks, 20 minutes apart, the first one 20 minutes after posting:
  - use `CronCreate` with `recurring: false` and minute, hour, day and month pinned for each. Nudge a time off `:00` / `:30` by a minute;
  - give each the prompt `PR watch <k>/6 for yohash/ECSReact#<N>: run review-pr Phase 7 "Each check". Baseline: <path to pr<N>-watch.md>`;
  - tell the user the run times `CronList` reports, and that the jobs live only in this session: they fire while it is open and idle, and are lost if it closes.

**Each check:**
1. `gh pr view <N> --json state,mergedAt,headRefOid,commits,comments,reviews` and `gh api repos/yohash/ECSReact/pulls/<N>/comments` (inline replies carry `in_reply_to_id`). Only look at what's newer than the baseline.
2. **Nothing new:** post nothing on the PR, and give the user one line at most.
3. **New replies or commits:**
   - Fetch the head with `git fetch origin pull/<N>/head:pr-<N>`. This works even after a merge deletes the branch.
   - Review only `git diff <baseline SHA> pr-<N>`, with Phase 2's checks. If a change touches a generator template or a shared runtime path, check what else emits or calls it.
   - Judge each open item by what the code, doc or test actually shows, not by the reply.
   - Re-run Phase 5 for anything whose behaviour changed: always the compile gate, "Commit Editor-generated files" (on the PR branch, since the fetched `pr-<N>` ref can't be pushed to), and the test assemblies it touches; the regeneration diff if a generator changed. Then one spot check of behaviour it shouldn't have touched. Follow Phase 5's clean-up rules.
   - Post **one** follow-up `gh pr comment` with a table of item | agree / disagree | how it was checked, ending with the Claude Code line. Don't repost the whole summary. Tick any newly passing PR-body boxes.
   - Update the baseline SHA and the open items.
4. **Merged or closed:**
   - If the merge includes commits you haven't verified, check out the updated base (`git checkout <base> && git pull --ff-only`), verify those commits there, and post a post-merge follow-up.
   - If the merge bumped `package.json`, check the publish run (`gh run list --workflow publish-upm.yml --limit 3`), that the `v<version>` tag exists, and that `upm` moved. Report it to the user; don't re-run or fix the workflow yourself.
   - Then cancel the remaining checks (`CronDelete`) and delete your local `pr-<N>` ref.
5. **Every item satisfied and verified:** post the follow-up and cancel the remaining checks.

**Working tree:** the user may be working in this checkout between checks. Switch branches only if the tree is clean. Otherwise, read the delta without checking out (`git diff`, `git show`), skip the Unity re-run and the meta commits, and say so in the follow-up and to the user. If any new files lack metas, list them in the follow-up.

**When the watch ends,** whether on the sixth check or cancelled early, tell the user what changed, what you verified, and which items are still open. Leave no scheduled jobs behind.

**Restore normal sleep, last of all.** Release the keep-awake hold so the computer's regular sleep settings apply again: use the host's release if it has one; a `session_idle` hold lets go on its own once the session has been quiet for a few minutes. Never change the user's own power settings. Tell the user that normal sleep has been, or is about to be, restored.

**Learned something?** If the review turned up a new Editor or Entities gotcha, add it to memory `ecsreact-unity-validation-workflow` (or to this skill, if it's a lasting rule of the repo).
