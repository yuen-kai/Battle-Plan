# Claude Code Configuration

## Project overview

Battle Plan targets Unity 6000.6.0f1 with Netcode for GameObjects for
multiplayer. Match existing patterns rather than introducing new
architecture.

Current shape: phones play landscape only, there are two 11x8 boards
(Concourse Spine, drawn 80% of the time, and Concourse Compact), and crews
are four units.

Read `docs/architecture/CodeMap.md` before mapping the repository from
scratch. Update it in the same change whenever a major responsibility moves
or the round, ability, projectile, or networking flow changes.

## Code style

- Write thoughtful, concise code that reads without comments. Add a comment only when it is absolutely necessary.
- Comments in code and assets describe what the code does, never game-design direction, rationale, or history. That belongs in `docs/`.

## Unity C# conventions

- No custom namespaces are used anywhere in `Assets/Scripts`; don't add one to a new file.
- Networked classes derive from `NetworkBehaviour`. Use `OnNetworkSpawn`/`OnNetworkDespawn` (not `Start`/`Awake`) for setup that depends on network state, and `IsOwner`/`IsServer` to branch ownership logic (see `Assets/Scripts/Units/Unit.cs`).
- RPCs use `MethodNameServerRpc` / `MethodNameClientRpc` naming with the matching `[ServerRpc]`/`[ClientRpc]` attribute. Never call server- or client-only logic without going through an RPC.
- Field visibility: `[SerializeField] private` for fields only set in the Inspector, `public` for fields other scripts read or write. Both patterns coexist; pick by whether the field is accessed cross-script, and don't rewrite existing fields to "fix" this.
- Don't use `GameObject.Find` / `FindObjectOfType` in per-frame code (`Update`, `FixedUpdate`). Cache references, as `GameLoop`, `NetworkHandler` etc. do with static/serialized refs.
- Every asset file (`.cs`, `.prefab`, `.asset`, scenes, models, etc.) has a paired `.meta` file with a stable GUID. When creating, moving, renaming, or deleting an asset, keep its `.meta` file in sync, and never hand-edit a GUID.
- Never edit generated or local-only folders: `Library/`, `Temp/`, `obj/`, `UserSettings/`, `Logs/`, `Builds/`. They are gitignored. The Editor regenerates all but `Builds/`, whose artifacts cannot be recreated, so never delete or overwrite them.
- `GameLoop.cs` is the central, intentionally monolithic game state/flow controller. Prefer adding a method there over creating a new manager class.

## Minimize Play-mode time

Running the game slows the user's machine. Treat Play mode as a scarce resource.

**Before entering Play**
- Do all code changes and compile iteration outside Play mode; reach zero console errors first.
- Run everything that can run in edit mode there: pure grid/math assertions via `execute_code`, asset/prefab/scene serialized-value checks, `.asset` stat reads.
- Script the whole runtime session in advance (what to run, what to assert, in what order) so you never idle in Play mode deciding what to do next.

**While in Play**
- Consolidate runtime verification into as few Play sessions as possible, ideally one. Restart matches via `DevInput` instead of exiting and re-entering Play.
- Keep dev fast-forward high (`DevInput.SetSpeed`).
- Never edit scripts during Play mode: the domain reload wipes static state and wedges the session. Exit Play, batch all pending edits, compile once, re-enter once.
- Exit or pause Play (`manage_editor`) before analyzing results, reading files, or planning. Unity must not sit running while you deliberate.

**Knowing when to stop (no fixed waits)**
Never sleep for one long fixed duration. Poll in a short loop (wait under a second, check, repeat) against observable signals:
- `GameLoop.currentPhase`: `GameLoop.Phase` enum `Idle` / `Waiting` / `Planning` / `Dodging` / `Executing` (poll via `execute_code`).
- `DevInput.Dump()`: phase, unit cells/alive, network state, dodge-window membership.
- `DevE2ETest.Report` / `[E2E]` console lines: the suite logs a final `RESULT:` line on completion.
- Prefer self-stopping drivers: a dev-only, editor-guarded hook that sets a done flag, logs a sentinel, or sets `UnityEditor.EditorApplication.isPlaying = false` when the last step completes.

**After**
- Exit Play mode as soon as verification concludes; always leave the editor stopped.

## Single Unity Editor coordination

One Unity Editor/MCP instance and one working tree serve all agents. Import,
compilation/domain reload, scene state, tests, builds, and Play mode are
global.

**Editor broker and lease**
- The top-level agent is the editor broker.
- Only the broker, or one explicitly named delegate, may hold the Unity lease.
- The lease covers project-state Unity MCP calls, refresh/import, tests, builds, and Play mode.
- Agents without the lease never call Unity MCP; they request editor work in their handoff.
- Leases are not inherited or sub-delegated. Nested agents default to writer-only.

**Safe parallel work**
- Parallelize filesystem reading, reasoning, review, and edits to disjoint assigned source/docs.
- Give every file one owner; its `.meta` file has the same owner.
- Source writers may trigger partial auto-imports. Treat intermediate console state as transient, never as verification.
- During a lease, other agents may only read, or edit paths outside `Assets/`, `Packages/`, and `ProjectSettings/` that cannot affect the queued verification.

**Work requiring serialization**
- Serialize scene/prefab/GameObject mutation, asset imports, edit/play-mode tests, and builds.
- Do not start a lease while writers can still change Unity-relevant paths.
- Treat compile/domain reload completion as a barrier before reading results.

**Writer handoff**: instead of playtesting, each writer returns:
1. Changed files and expected compile/import impact.
2. Requested edit-mode or serialized-data checks with exact assertions.
3. Runtime setup, steps, observable pass/fail evidence, and completion signal.

**Broker barrier**
1. Wait for all writers, collect handoffs, and close the batch.
2. Freeze writes under `Assets/`, `Packages/`, and `ProjectSettings/`.
3. Refresh/import once; await reload; require zero relevant compile errors.
4. Run queued serialized checks and edit-mode tests.
5. Batch runtime requests into one leased Play session and capture evidence.
6. Stop Unity, then release the freeze and lease.
- Any Unity-relevant write after step 3 begins makes later evidence stale; restart the barrier.

**Locks**: a filesystem lock cannot gate Unity MCP calls and can go stale, so don't rely on one. If independent coordinators are unavoidable, a lock is advisory only; one named broker still grants the lease and recovers abandoned ownership.
