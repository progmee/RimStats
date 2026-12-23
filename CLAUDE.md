# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

RimStats is a RimWorld 1.5-1.7 mod (C#, `net48`, Harmony) that records colony events and economic stats into a local SQLite database and feeds that data back into RimWorld's in-game history graphs.

## Build

```bash
dotnet build Source/RimStats.csproj -c Release   # the mod alone
dotnet build -c Release                          # whole solution (mod + tests), needs SDK 9+
```

`RimStats.slnx` is the newer XML solution format, which **.NET SDK 8 does not recognize** — a bare `dotnet build` at the repo root fails there with `MSB1003: Specify a project or solution file`. Pass the project path explicitly on SDK 8.

- Output goes to `Builds/$(Configuration)/` (`OutputPath` is overridden in the csproj), **not** `bin/`. It is gitignored, as are `Mod/Assemblies/` and `Mod/Bin/` — the only binaries under version control live in `Libs/`.
- `dotnet` is not installed in the default agent sandbox. It is reachable via nix:
  `nix-shell -p dotnet-sdk_8 --run "dotnet build Source/RimStats.csproj -c Release"`.
  A decompiler for checking what vanilla actually does is available the same way:
  `nix-shell -p ilspycmd --run "ilspycmd -t RimWorld.History Libs/Refs/Assembly-CSharp.dll"`.
- No linter config and no CI.

### `Libs/` is the source of truth for binaries; `Mod/` is assembled

Nothing binary is committed under `Mod/` — `Mod/Assemblies/` and `Mod/Bin/` are gitignored build output, rebuilt by the `DeployToMod` target on every build:

| Source | Deployed to | Role |
|---|---|---|
| `Libs/Refs/` | *(nowhere)* | compile-time references, `<Private>False</Private>`, never shipped |
| `Libs/Managed/` | `Mod/Assemblies/` | runtime managed dependencies (SQLite stack) |
| `Libs/Native/` | `Mod/Bin/` | native SQLite binaries for win/linux/osx |

So a fresh clone needs one build before `Mod/` is loadable by the game. To add a runtime dependency, drop the dll in `Libs/Managed/` — the target globs the folder, no csproj edit needed.

### Never put a non-assembly dll under `Mod/Assemblies/`

`Verse.ModAssemblyHandler.ReloadAll` calls `Assembly.LoadFrom` on **every** `.dll` it finds under `Assemblies/`, enumerated with `SearchOption.AllDirectories` and sorted by file name — and on the first exception it does `break`, abandoning the mod's remaining assemblies.

Two consequences:

- `Libs/Refs/` contents must never be deployed there. A second copy of `Assembly-CSharp`, `UnityEngine` or Harmony gets loaded into the running game; Harmony is declared as a mod dependency (`brrainz.harmony`) and must come from that mod.
- Native binaries must never end up in a subfolder of it either. A stale `Mod/Assemblies/runtimes/` from an old build config did exactly that: `e_sqlite3.dll` sorts before `RimStats.dll`, so `LoadFrom` threw `BadImageFormatException` and the mod assembly itself never loaded. Natives go to `Mod/Bin/`, which is a sibling and is not scanned.

`Libs/Refs/` holds machine-specific copies from the user's RimWorld install. If the game version changes they must be refreshed — compile errors against `Verse`/`RimWorld` types usually mean stale reference dlls rather than bad code.

## Tests

```bash
dotnet test Tests/RimStats.Tests/RimStats.Tests.csproj
dotnet test Tests/RimStats.Tests/RimStats.Tests.csproj --filter "FullyQualifiedName~HistorySamplingTests"
dotnet test Tests/RimStats.Tests/RimStats.Tests.csproj --filter "EveryRowIsPlottedOnTheDayItWasRecorded"   # single test
```

The mod targets `net48` against RimWorld's assemblies and cannot run under a test host, so the test project targets `net8.0` and **compiles three source files in directly** rather than referencing the mod: `DatabaseTypes.cs`, `SqlMapping.cs`, `HistorySampling.cs`. Those are deliberately free of any `Verse`/`UnityEngine` dependency — keep them that way or they drop out of coverage, and put new pure logic there rather than inline in a `WorldComponent` or patch.

Everything else (patches, `DatabaseManager`, the world components) touches `Verse` statics that only initialize inside the game — `DatabaseManager`'s field initializers alone reach `GenFilePaths.ConfigFolderPath`. Changes there have to be verified in-game.

`SqliteRoundTripTests` runs the generated SQL against a real in-memory SQLite database, including the old-schema migration path, so schema changes are checked by the engine rather than by string comparison.

## Architecture

Two halves that meet at the SQLite file:

**Write path** — `EventPatches.cs` (Harmony postfixes on `Pawn.Kill`, `IncidentWorker_Raid.TryExecuteWorker`, `InteractionWorker_RecruitAttempt.Interacted`, `Tradeable.ResolveTrade`) and `StatsWorldComponent.cs` (periodic wealth/colonist snapshot) both construct a `BaseData` subclass and hand it to `DatabaseManager.InsertData`.

**Read path** — `UIWorldComponent.cs` pulls `StatsData` rows back out by world seed and pushes them into RimWorld's `HistoryAutoRecorder.records` lists, which is what renders the graphs.

Key design points you need to know before touching anything:

- **Schema is generated by reflection, not declared.** Public instance fields *are* the columns: `SqlMapping` builds the `CREATE TABLE`, the `INSERT` and the read-back from the same field list, so recording one more value means adding one field to `StatsData` and nothing else. Types therefore keep a parameterless constructor and writable fields — the mapper fills rows by field name, not through a constructor whose parameters would have to track the column list. `MigrateTable<T>` `ALTER TABLE ... ADD COLUMN`s whatever an older `Data.db` lacks (old rows read back as the type's default), which is verified against real SQLite in `SqliteRoundTripTests`. New data *types* must also be added to `DatabaseManager.tableRegistry`.
- **Rows are scoped by world seed.** Every row carries `randSeed` so separate playthroughs don't mix; all reads filter on it. Always go through `RimStatsUtility.WorldSeed` — it exists specifically to stop the write and read paths from drifting apart. Never use `World.ConstantRandSeed`: it is a *different* number from `World.info.Seed`, so rows written with it are never queried back.
- **Native SQLite loading is hand-rolled.** `DatabaseManager.BindBinaries()` locates the mod via `ModLister.GetModWithIdentifier(RimStatsMod.Id.ToLower())`, `dlopen`/`LoadLibrary`s the right binary from `Mod/Bin/` (`e_sqlite3.dll` / `libe_sqlite3.so` / `libe_sqlite3.dylib`), then calls `raw.SetProvider(...)` before any SQLitePCL use. This is why `Libs/Native/` is deployed to `Mod/Bin/` rather than next to the managed dlls, and why `RimStatsMod.Id` has to stay in sync with `About.xml`'s `packageId` — a mismatch disables the whole database layer.
- **Graph defs are data-driven, and the group is built by vanilla — not by us.** `History.AddOrRemoveHistoryRecorderGroups()` creates a `HistoryAutoRecorderGroup` for *every* `HistoryAutoRecorderGroupDef` in the database and fills it from that def's `historyAutoRecorderDefs` list. So a recorder only exists if it is listed in `HistoryGroups.xml`; building the group in C# is both unnecessary and ineffective (vanilla's group already matches the def, so any "does it exist yet" check short-circuits and the hand-built group is dropped). Adding a graph = a `<HistoryAutoRecorderDef Class="RimStats.RimStats_HistoryAutoRecorderDef">` entry in `HistoryCurves.xml` whose `dataFieldName` names a field on `StatsData`, a `<li>` in the group's `historyAutoRecorderDefs`, and a translation key in all three languages. No C# change. Set `perColonist` only where the raw number is meaningless without the population behind it; headcounts, percentages and stockpiles are plotted as-is.
- **Do not graph what Core already graphs.** `Data/Core/Defs/Misc/HistoryAutoRecording/` ships Wealth (total/items/buildings/pawns), Population (colonists/prisoners), Colonist mood, and a `devModeOnly` Debug group holding threat points. Repeating any of those just clutters the graph picker with two identical entries. Recording such a value in the database is still fine and useful — the field list and the def list are deliberately not the same set.
- **`UIWorldComponent` owns `records`, vanilla must not touch it.** `Patch_HistoryAutoRecorder_Tick` skips `HistoryAutoRecorder.Tick` for `RimStats_HistoryAutoRecorderDef`, because vanilla would otherwise append `Worker.PullRecord()` (our `HistoryAutoRecorderWorker_Manual` returns `0f`) on its own cadence and interleave zeros between rebuilds. The patch also avoids vanilla's `records.Add(records.Last())` branch, which throws on an empty list when there is no home map.
- **Record index *is* the time axis.** `HistoryAutoRecorderGroup.DrawGraph` plots record `i` at day `i * def.recordTicksFrequency / 60000`, so records must sit on exactly that grid. `UpdateGraphs` therefore resamples the rows — it does not append them — padding from index 0 so day 0 stays anchored, and it sets `def.recordTicksFrequency` to the grid it used. Appending raw rows silently mislabels every point as soon as the recording interval is not 1 day. Values are divided by colonist count before display.
- **WorldComponents are auto-instantiated** by RimWorld from any `WorldComponent` subclass — there is no registration def for `StatsWorldComponent`/`UIWorldComponent`.

## Conventions

- Settings live in `RimStatsSettings` and are read through the static `RimStatsMod.settings`; gate new recording behind `registerStatsEnabled`/`registerEventsEnabled` and new log lines behind `logEnabled`. `ExposeData` reads the legacy misspelled key `"regiterStatsEnabled"` as a fallback so old configs keep their value — leave that fallback in place.
- Log through `Verse.Log` prefixed with `RimStatsMod.Prefix` (`[RimStats]`).
- Database work is wrapped in try/catch that logs via `Log.Error` and returns a bool rather than throwing — the game must not crash on a database failure. Keep that contract.
- Every user-facing string goes through `.Translate()` with a key defined in **all three** languages: `Mod/Languages/{English, French (Français), Russian (Русский)}/Keyed/` (`UI_Keys.xml` for graph/UI labels, `Config_Keys.xml` for mod settings). Def labels hold the key itself and are translated at runtime in `UIWorldComponent.CreateGraphs`.
- Data lands in `<RimWorld Config>/RimStats/Data.db`; `*.db` is gitignored.
