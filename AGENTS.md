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

A rule for the whole repository goes into `AGENTS.md` under the [agents.md](https://agents.md/) heading that fits its subject, such as `## Code style`, `## Security considerations` or `## PR instructions`, or under a heading of its own when none fits (larger repositories may keep detailed coding standards in an optional root `CODING_STANDARDS.md` referenced from `AGENTS.md`). A rule on the subject of a file in `docs/agents/`, such as a delivery rule or a CI choice, goes into that file.

When in doubt about a place, ask the user.

### Exceptions

- `Tools/CameraHelper/README.md`: other projects build and use this tool from its own folder
- `docs/guides/README.md`: the guides for users live in the Wiki, and this file only points there

## Project overview

Every tracked top-level folder whose name does not start with a dot gets one line: the path and at most one short clause that names the folder's purpose, not its contents. No explanation, rules, status, subfolders, nested lists or file pointers. A new top-level folder adds its line; a removed one removes its line; a change that makes a clause untrue rewrites it in the same change.

- `LICENSES/`: canonical license texts
- `Src/`: production mod and document engine
- `Tests/`: automated behavioral validation
- `Tools/`: development tools, never part of the mod
- `docs/`: maintained repository documentation

## Testing instructions

One line per validation or test command and per CI workflow the repository runs. A change that adds, removes or renames a command or workflow, or changes what it validates or tests, adds, removes or rewrites its line in the same change.

- `reuse --no-multiprocessing lint`: validates file-level copyright and license information
- `git diff --check`: checks changes for whitespace errors
- `actionlint`: validates GitHub Actions workflow definitions
- `dotnet build Src/RailroaderScenePatcher --configuration Release -p:GameManaged=<Railroader_Data/Managed>`: builds the DLL mod against the installed game assemblies
- `dotnet run --project Tests/RailroaderScenePatcher.Core.Tests --configuration Release`: validates core and window-layer behaviour without game assemblies; append `-- --suite <test-class>` to run one test class
- `dotnet run --project Tests/RailroaderScenePatcher.Core.Tests --configuration Release -p:SceneFaults=true`: validates the test-only fault injection points in a fault build of the core library
- `dotnet build Tools/<tool> --configuration Release [-p:GameManaged=<Railroader_Data/Managed>]`: builds a development tool; `PerformanceProbe` builds also verify all product timing targets
- `pwsh -NoProfile -File Tests/CodeChecks/Test-CodeHygiene.ps1`: checks logging, compile constants, native button text safety, source-scraping tests, reflection and Harmony seam, partial types, forbidden directives, null-forgiving operators, comment hygiene, God-locator coupling, mod layer seams, wrapped Railroader APIs, lowercase tracked extensions, and Dependabot project-list parity
- `dotnet csharpier check .` (after `dotnet tool restore`): validates C# formatting; `dotnet csharpier format .` applies it
- `pwsh -NoProfile -File Tools/ReleasePackage/Build-ReleasePackage.ps1 -GameManaged <Railroader_Data/Managed>`: builds the release ZIP from a clean checkout and validates its files, version and build type
- `bash Tools/ReleasePackage/verify-release.sh <folder> <tag>`: validates a release ZIP and the release notes as CI does before publication
- `ci` (shared, `v1`): runs repository hygiene and the configured CI parts and reports the one required check `ci / verdict`
- `automation` (shared, `v1`): runs the configured parts that write, including Dependabot auto-merge, additions, full recording and issue-title normalisation
- `release` (shared, `v1`): verifies and publishes a locally built stable (`v*`) or beta (`beta-v*`) release from its signed draft on a start by hand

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

A bug that returns after a fix moves up one tier. Leave unrelated tests alone. If an unrelated change breaks a `Seen` or excluded test, delete it. During a test audit or seam change, preserve required behavioral coverage through the intended interface before removing implementation-coupled tests. Never widen production visibility solely for tests.

### Repository specifics

- Verify UI, layout, tooltips, and in-game behaviour with the in-game test agent or manual play, not in `RailroaderScenePatcher.Core.Tests`.

## Code style

Keep `README.md` user-facing: describe the product, its audience, and established usage; keep development plans, implementation decisions, and unresolved choices at their proper owners. Follow the repository's existing idioms, keep modules cohesive and legible, and surface bad local patterns as findings instead of duplicating them silently. Add short repository-specific style, naming, or placement rules here as they emerge (larger repositories may keep detailed coding standards in root `CODING_STANDARDS.md`).

- Keep all game-internal access (reflection, Harmony, publicized members) in `Src/RailroaderScenePatcher/Railroader/`, checked per capability.
- Keep namespaces aligned with folders, keep entry points thin, and follow the concrete C# patterns in `CODING_STANDARDS.md`.
- Package only the build output of `Src/RailroaderScenePatcher` in the mod.
- Keep `Tests/` to code whose run passes or fails and the fixtures it reads; a mod or probe that observes or drives the game belongs in its own folder under `Tools/`, even when a test uses it.
- Track reusable tools under `Tools/` and extend existing ones instead of writing duplicates, committing changes with the work that needed them; keep single-test code untracked.
- Never commit changes to `AGENTS.md`, `CODING_STANDARDS.md`, `docs/agents/*`, `Tests/CodeChecks/allowed-directives.json`, or `Tests/CodeChecks/allowed-comments.json` without explicit approval of the exact diff.

### Rule-to-enforcer map

| Rule | Enforcer |
| --- | --- |
| Nullable safety, `.NET` analyzers (`latest-recommended`), file-scoped namespaces (`IDE0161`) | `Directory.Build.props` + `.editorconfig` (`dotnet build`) |
| No `#pragma warning disable`, `[SuppressMessage]`, `#nullable disable`, `<auto-generated>`, `ReSharper disable`, or null-forgiving `!` / `= null!` / `default!` | `Tests/CodeChecks/Test-CodeHygiene.ps1` + `Tests/CodeChecks/allowed-directives.json` |
| Comment discipline (SPDX headers only; narrow external-quirk allowlist) | `Tests/CodeChecks/Test-CodeHygiene.ps1` + `Tests/CodeChecks/allowed-comments.json` |
| C# formatting at 120 columns | `dotnet csharpier check .` + `.editorconfig` |
| No `partial` types; no `PatcherBehaviour`/`PatchEditingSession` God-locator coupling | `Tests/CodeChecks/Test-CodeHygiene.ps1` |
| Mod layer seams (`Railroader`, `Families`, `World`, `UI`), reflection/Harmony containment, and wrapped Railroader APIs (`RemoveNamedLocation`, `TrackMarker.Location`) | `Tests/CodeChecks/Test-CodeHygiene.ps1` |
| Logging via `PatcherLog`, no `ISSUE<N>_*` flags, TMP button text safety, no source-scraping tests, lowercase tracked extensions, and Dependabot `.csproj` parity | `Tests/CodeChecks/Test-CodeHygiene.ps1` |
| No broad `IHost` mirror interfaces, Unity `!= null` discipline | `CODING_STANDARDS.md` + `review-change` |

## Writing style

User-facing text, in the product and in the Wiki, follows the [Google developer documentation style guide](https://developers.google.com/style). Where it does not cover a case or its term does not fit, follow the [Microsoft Writing Style Guide](https://learn.microsoft.com/en-us/style-guide/welcome/); these two are the only style guides. Buttons are clicked; rows, items and objects are selected.
