# Coding standards

Repository-specific C# and Unity rules for `RailroaderScenePatcher`. Follow these alongside `AGENTS.md`, and call the `Skill` tool to load the `engineering-principles` and `codebase-design` skills. What `Test-CodeHygiene.ps1` and the build enforce is in the rule-to-enforcer map of `AGENTS.md`; a failing check names the replacement.

## Module shape and coupling

- **No God-locators.** Never pass `PatcherBehaviour` or `PatchEditingSession` outside their composition roots (`PatcherLifecycle.cs`, `MapEditorAttachment.cs`), and never replace them with an interface that mirrors them (such as `IHost`) or a `new Helper(this)` split. Pass a narrow interface or a data snapshot.
- **Typed C# models over display strings.** Represent domain state, bindings, control flow, and UI tone with C# `enum`, `struct`, or `record` types rather than display strings or message constants.

## Layer seams

- `RailroaderScenePatcher.Core` has no Unity or game assembly references.
- In `Src/RailroaderScenePatcher/`, `Railroader/` depends on no other layer, `Families/` and `World/` never on `UI/`, and `UI/` never on `Railroader/`. Exchange data through `Core` types, callbacks, or narrow `Session/` interfaces; `Session/` wires the layers together.
- The only test hooks in `Src/` are the `SCENE_PATCHER_FAULTS` fault injections, compiled only with `-p:SceneFaults=true`, so `Damage` recovery paths stay testable.

## Window controls

- **Unavailable controls keep their place.** Leave out a control that can never work for the selected object. One that can't be used now stays, unavailable, with the reason in its tooltip. Only a button beside a single value that does nothing but take that value back (`Stop`, `Clear length`) is hidden while the value isn't set; in a row of buttons (`Detach`) it stays.

## Unity null checks

- On `UnityEngine.Object` subclasses, check `!= null` or `== null` on a local instead of `is null`, `is not null`, `is { }`, `?.`, `??`, or `??=`, so destroyed objects are still detected.

## Comments

- Stricter than `engineering-principles`: no `///` docs and no issue links. Record a constraint of Railroader, Unity, or Harmony that code can't express in `docs/development/`, or propose an entry in `Tests/CodeChecks/allowed-comments.json`.
