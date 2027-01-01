# The Gods Forgotten — notes for Claude

Chris's Valheim mod. Built from the Realms Reforged starter kit, so it works the same way.

## Shared collaboration
Read [COLLABORATION.md](COLLABORATION.md) at session start for task ownership, review, authorization, and handoff rules. The shared policy governs collaboration and release ordering once Chris adopts it.

## Layout
- `src/Plugin.cs` — entry point. Finds every class marked `[Feature(order)]` and calls its
  `Init(ConfigFile)`; a failing feature is logged and skipped, the rest still load.
- `src/Core/` — `Feature.cs` (the mark), `SelfCheck.cs` (after loading, checks every Harmony target
  still exists and logs one summary; shows an on-screen warning if a feature failed), `Util.cs`
  (hotkey guard, embedded asset loading).
- `src/Shared/` — helpers copied from Realms Reforged (`ChestHelper`, `ObjMesh`). Delete what isn't used.
- `src/Features/` — one static class per feature (split big ones into `Name.Part.cs` partial-style
  files). Each has its own config section with an `Enabled` switch and sensible defaults, and patches
  only its own nested classes with `Plugin.Harmony.PatchAll(typeof(SomePatch))`.
- `src/Assets/` — every file directly here is embedded as `TheGodsForgotten.Assets.<file name>`.
  The picture folders `StartScreens/`, `LoadingScreens/` and `CharacterScreen/` embed only their JPGs, as
  `TheGodsForgotten.Assets.<folder>.<file name>` (Chris keeps his original PNGs beside them).
  `MapPins/` holds one 64x64 PNG per map pin and `pins.txt`, their names and groups. Swap a PNG to change a pin.
  Adding another embedded folder means a line in the csproj AND in tools/cloud-build/build.sh.
- `package/` — Thunderstore files (manifest.json, README.md, icon.png 256x256).

## Code rules
- net462, C# 7.3 (no newer syntax), BepInEx 5 + Harmony. Reference only the game's Managed DLLs
  and BepInEx core (see the csproj; NoStdLib is deliberate, since Unity 6).
- Private game members: `AccessTools.FieldRefAccess` / `AccessTools.Method`, cached in static fields.
- Nothing heavy per frame: cache lookups, scan on timers, don't search all objects in Update.
- Hotkeys: check `Util.CanUseHotkeys()` so they don't fire while typing or in menus.
- Comments in plain language: say what the code does in the game and why.
- Read game code with ilspycmd (`dotnet tool install -g ilspycmd`, run with
  `DOTNET_ROLL_FORWARD=Major`) on assembly_valheim.dll before patching; name the exact function.

## Building
- On Chris's PC: `dotnet build TheGodsForgotten.csproj -c Release` → `bin\Release\net462\TheGodsForgotten.dll`.
  Add `-p:InstallToProfile=true` to copy it into the test profile (Valheim must be closed).
- In a cloud session: `apt-get update && apt-get install -y dotnet-sdk-8.0`, unpack the refs bundle
  (game Managed DLLs + BepInEx core), then `bash tools/cloud-build/build.sh <Managed dir> <BepInEx core dir>`.
  With rr-refs.tgz unpacked into /tmp/refs: Managed dir = `/tmp/refs/Managed`, core dir =
  `"/tmp/refs/Thunderstore Mod Manager/DataFolder/Valheim/profiles/Realms Reforged/BepInEx/core"`.

## Releases
- Semantic versioning: new feature = minor (0.2.0), fixes only = patch (0.1.1), major for reworks.
- A version bump touches: `Plugin.ModVersion`, `package/manifest.json` version_number, `CHANGELOG.md`
  (new `## X.Y.Z` section), both READMEs if features changed. manifest description ≤ 250 characters.
- One PR per version, from its own branch, based on main. Never stack PRs on other PR branches.
  Chris merges with "Create a merge commit". Before he merges, merge main into the PR branch.
  If version lines conflict, keep only one version, never both: normally this PR's own higher
  version. If a later release has merged first, assign this PR a new higher version, checking
  existing and reserved versions. Update every version reference and the changelog.
- Thunderstore zip: `bash tools/package.sh [dll]` → `bin/TheGodsForgotten-<version>.zip` (manifest, README,
  icon, CHANGELOG, DLL at the top level). Chris uploads it at thunderstore.io (Valheim community).
- `.github/workflows/tag-release.yml` tags vX.Y.Z and makes a GitHub release on every push to main.
  After a merge, just check the tag exists.

## Testing
- Test profile in Thunderstore Mod Manager; DLL goes in `BepInEx\plugins\TheGodsForgotten\`.
- Launch with `-console`, F5 for console, `devcommands`, `god`, `ghost`, `spawn <name>`.
- Check `BepInEx\LogOutput.log` for "Feature loaded:" lines and the self-check summary.
