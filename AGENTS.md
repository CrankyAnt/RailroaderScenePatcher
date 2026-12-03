# RailroaderScenePatcher

## Agent skills

### Issue tracker

Issues, specs, Work Briefs, maps and tickets live in GitHub Issues. See `docs/agents/issue-tracker.md`.

### Triage labels

Ordinary requests use the Type, Triage, Ready, Status and Resolution vocabulary. See `docs/agents/triage-labels.md`.

### Domain docs

This repository uses a single-context layout. See `docs/agents/domain.md`.

### Other configuration

Research, delivery paths including direct-main, publication rules and CI: see `docs/agents/`.

## Repository standard

Documentation goes to one of three places:

- `docs/guides/`: for the people who use the product.
- `docs/development/`: for whoever develops or extends the product, agents included: how a part works, how a developer uses it, how to extend it.
- `docs/sources/`: for the same readers, material from outside the repository, kept as `docs/agents/research.md` says.

The product's own technical reference, such as its APIs, commands, configuration or data model, lives with its audience in `docs/guides/` or `docs/development/`.

Each document in `docs/guides/` and `docs/development/` is one [Diataxis](https://diataxis.fr/compass/) type: tutorial, how-to guide, reference or explanation. Why a decision holds is an ADR; a term goes to `GLOSSARY.md`.

The top level of `docs/` holds only `adr/`, `agents/`, `guides/`, `development/`, `sources/`, `out-of-scope/` and the exceptions below. Inside `guides/` and `development/`, a folder holds one broad subject, such as `docs/development/skills/` or `docs/development/modules/`, never a single document. It comes with its first document, when that document clearly passes the Diataxis test and has no standard place yet.

Temporary documents, such as research, notes and plans, stay out of `docs/`.

A place outside this standard, such as another top-level folder in `docs/`, is an exception. It enters `### Exceptions` as one line with its path and its reason, only after the user approves it; a change that ends the exception removes its line.

A rule for the whole repository goes into `AGENTS.md` under the [agents.md](https://agents.md/) heading that fits its subject, such as `## Code style`, `## Security considerations` or `## PR instructions`, or under a heading of its own when none fits. A rule on the subject of a file in `docs/agents/`, such as a delivery rule or a CI choice, goes into that file.

When in doubt about a place, ask the user.

### Exceptions

## Code placement

- `Src/` holds the mod. The mod's package contains only the build output of `Src/RailroaderScenePatcher`.
- `Tests/` holds code whose run passes or fails, and the fixtures it reads.
- `Tools/` holds development tools. A mod that observes or drives the game, a probe included, is a tool even when a test uses it. Each tool has its own folder; its unit tests go to `Tests/<Tool>.Tests/`.
- Track a tool here when another test could reuse it. Use and extend the tracked tool instead of writing a new one, and commit its changes with the work that needed them. Code for one test only stays untracked.

## Project overview

Every tracked top-level folder whose name does not start with a dot gets one line: the path and at most one short clause that names the folder's purpose, not its contents. No explanation, rules, status, subfolders, nested lists or file pointers. A new top-level folder adds its line; a removed one removes its line; a change that makes a clause untrue rewrites it in the same change.

- `LICENSES/`: canonical license texts
- `Src/`: production mod and document engine
- `Tests/`: automated behavioral validation
- `Tools/`: development tools, never part of the mod
- `docs/`: maintained repository documentation

## Testing instructions

One line per validation or test command and per CI workflow the repository runs. A change that adds, removes or renames a command or workflow, or gives it a different purpose, adds, removes or rewrites its line in the same change. Each line states that purpose in one short clause; new cases, rules or fixtures under the same purpose change no line.

- `reuse --no-multiprocessing lint`: validates file-level copyright and license information
- `git diff --check`: checks changes for whitespace errors
- `actionlint`: validates GitHub Actions workflow definitions
- `dotnet build Src/RailroaderScenePatcher --configuration Release -p:GameManaged=<Railroader_Data/Managed>`: builds the DLL mod against the installed game assemblies
- `dotnet run --project Tests/RailroaderScenePatcher.Core.Tests --configuration Release`: validates core and window-layer behaviour without game assemblies
- `dotnet run --project Tests/RailroaderScenePatcher.Core.Tests --configuration Release -p:SceneFaults=true`: validates the test-only fault injection points in a fault build of the core library
- `dotnet build Tools/<tool> --configuration Release -p:GameManaged=<Railroader_Data/Managed>`: builds a development tool against the installed game assemblies
- `dotnet run --project Tests/CameraHelper.Tests --configuration Release -- <scratch-directory>`: validates camera requests and presets
- `dotnet run --project Tests/PerformanceProbe.Tests --configuration Release -- <scratch-directory>`: validates probe measurements and capture logic
- `pwsh -NoProfile -File Tests/PerformanceProbe.Tests/Test-AudioSummary.ps1`: validates the probe's audio summaries
- `pwsh -NoProfile -File Tests/PerformanceProbe.Tests/Test-MilepostSummary.ps1`: validates the probe's milepost summaries
- `pwsh -NoProfile -File Tests/PerformanceProbe.Tests/Test-RequestWindow.ps1`: validates window requests and their receipt handling
- `pwsh -NoProfile -File Tests/FixedPlacementJourney/Test-FixturePreparation.ps1`: validates the fixture preparation tool against synthetic baseline measurements
- `pwsh -NoProfile -File Tests/FixedPlacementJourney/Test-TestHome.ps1`: validates the test-home tool's ownership rules in a synthetic home
- `pwsh -NoProfile -File Tests/FixedPlacementJourney/Test-AttemptSummary.ps1`: validates the attempt summary tool's attribution of evidence to the active world
- `pwsh -NoProfile -File Tests/DocumentationChecks/Test-Documentation.ps1`: checks the code's guide links and the documented family name
- `pwsh -NoProfile -File Tests/CodeChecks/Test-CodeHygiene.ps1`: checks logging, compile constants, native button text safety, reflection/Harmony boundaries, partial types, and source-scraping tests
- `ci` (shared, `v1`): runs repository hygiene and the configured CI parts and reports the required check `ci / verdict`
- `automation` (shared, `v1`): runs the configured parts that write
- `release` (shared, `v1`): runs the configured release part

## Testing policy

Decide tests per plausible failure. First match wins:

1. **Damage.** Destroys, overwrites, or corrupts saved work or files, or reports false success. Test failure and recovery paths automatically, and verify once on the real system.
2. **Silent.** Saves or acts on a wrong result without it being obvious. Write one automated test per rule, with variants in one table.
3. **Seen.** Immediately visible in normal use (UI, copy, layout, tooltips, logs). Write no permanent automated test; verify once in the diff or live product.
4. **Nothing.** No loss or consequence. Write no test.

Do not write permanent automated tests for:

- UI copy, tooltips, help text, log wording, colours, or layout widths (assert exact text only for file formats or protocols).
- One-off renames, migrations, or cleanups.
- Development-only tooling.

A bug that returns after a fix moves up one tier. Do not prune existing tests proactively; when an unrelated change breaks a `Seen` or excluded test, delete it instead of updating it.

### Repository specifics

- Verify UI, layout, tooltips, and in-game behaviour with the in-game test agent or manual play, not in `RailroaderScenePatcher.Core.Tests`.

## Code design

- Prefer deep, general modules over per-family copies or single-method satellite interfaces. Extend `PlacementTargetHandler<TObservation>`, `MarkerTargetHandler`, `PartTargetHandler`, and `ModFamily` / `ModFamilyRegistry` when adding or updating families.
- Keep all reflection, Harmony patches, and publicized private game-member access inside `Src/RailroaderScenePatcher/Railroader/`. Isolate game-version checks at the capability boundary with `MemberCheck` and `[MethodImpl(MethodImplOptions.NoInlining)]` instead of per-field defensive boilerplate.
- Keep `EntryPoint.cs` thin, avoid handwritten `partial` types in `Src/`, and keep every C# namespace aligned with its folder (`RailroaderScenePatcher.EntryPoint` stays in `RailroaderScenePatcher`).
- Write comments only for non-obvious "why" invariants and Railroader or Unity quirks, not to narrate what the code already states.

## Code style

Keep `README.md` user-facing. Describe the product, its audience and its availability; keep development plans, implementation decisions and unresolved development choices at their appropriate owners. Add usage instructions only when they describe established behavior.

## Writing style

User-facing text, in the product and in `docs/guides/`, follows the [Google developer documentation style guide](https://developers.google.com/style). Where it does not cover a case or its term does not fit, follow the [Microsoft Writing Style Guide](https://learn.microsoft.com/en-us/style-guide/welcome/); these two are the only style guides. Buttons are clicked; rows, items and objects are selected.
