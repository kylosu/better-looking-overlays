# Better Looking Overlays Testing

Updated through: ticket 08 (harness cases, budgets, this file) and the showcase batch on 2026-11-29

## Agent read route

- What to run for a change: [Test tiers](#test-tiers).
- Writing cases or changing the harness: the [harness agent guide](../RimWorldDevTests/AGENTS.md).
- Headings: `rg -n '^#' TESTING.md`.
- The spec's "Testing seams" section (`specs/zone-borders.md` in `KyleMHB/mod-ideas`) owns the budgets and mod lists.

## Test prerequisites

- Build both versions (see `AGENTS.md`), deploy with `powershell -ExecutionPolicy Bypass -File deploy.ps1`, then build the cases: `dotnet build DevTests/BetterLookingOverlays.DevTests.csproj -c Release`.
- Run with `python tools/blo_test.py run <batch...> --seed 1`; end with `python tools/blo_test.py close-session`, which also removes the developer DLLs from the deployed mod. The launcher refuses to run until the deployed mod matches the working tree.
- From a git worktree, set `RIMWORLD_DEV_TESTS_ROOT` (the workspace's `RimWorldDevTests` folder) for `tools/blo_test.py` and the DevTests build, and `RIMWORLD_SHARED_ROOT` (its `_Shared` folder) for `deploy.ps1`.
- Screenshots need a game that is rendering. The 1.7 engine draws nothing while the display is off or the session is locked, and `ScreenCapture.CaptureScreenshot` then writes no file (the look cases wait about 20 s per shot and fail). Wake the display (move the mouse) and keep it awake for the run.
- The harness runs on 1.7. 1.6 is compile-checked on every build.

## Test tiers

| Tier | When | Runs |
| --- | --- | --- |
| Quick | Every code change | Both builds. `run blo-patches blo-behaviour` (about 35 s), plus the batch from "Area to batches" below. |
| Visual | Drawing, settings or preview changes | `run blo-look blo-home-area blo-settings-window`, then judge the screenshots in the run folder by eye. |
| Full | A feature branch merging to main, a dependency or game update, a release | `run run-all`, `run perf --mods perf`, the TD Pack list below, the manual checks, and at a release the 1.6 beta smoke run. |

### Area to batches

| Area | Batches |
| --- | --- |
| `Patches.cs`, `VanillaOverlayOptOut.cs` | `blo-patches`, `blo-behaviour` (opt-out, fall-through, selected zone, pen), `blo-look` (debug overlay beside a ring) |
| `FieldEdgeDrawer.cs`, `OutlineGeometry.cs` | `blo-look`, `blo-home-area`, `blo-timing` |
| `AreaOutlines.cs` | `blo-look` (areas), `blo-home-area` |
| `SectionLayer_ZoneBorders.cs`, `ZoneFill.cs`, `RoundedZoneFill.cs` | `blo-behaviour` (`zones.*`), `blo-look` (zones, line styles, rounded corners), `blo-timing` |
| `ZonePatterns.cs`, `FillPattern.cs`, `SectionLayer_ZonePatterns.cs` | `blo-behaviour` (`patterns.*`), `blo-look` (fill patterns) |
| `FloorLabels.cs` | `blo-behaviour` (`labels.*`), `blo-look` (floor labels), `blo-timing` |
| `SettingsPreview.cs`, `BetterLookingOverlaysMod.cs`, settings | `blo-settings-window`, `blo-behaviour` (`settings.*`), `blo-timing`, the manual checks |

## Cases

All batches live in `DevTests/`. Screenshots are named `blo-<scene>.png` in the run's evidence folder and count as evidence, not behaviour: a pass means the shot was written and the overlay went through the mod's drawer. Whether it looks right is a judgement.

| Batch | Cases | What they establish |
| --- | --- | --- |
| `blo-patches` | `patches.*` | Every patch class is attached (counts from `Kit.PatchCounts`), the `DrawFieldEdges` prefix has `Priority.First`, a radius ring reaches the mod's drawer, debug overlays keep vanilla and leave the opt-out scope balanced. Rings have their own `Priority.First` prefix on the 4-argument `DrawRadiusRing`, cached by cell count; a ring with a predicate skips that cache, and vanilla's own `DrawFieldEdges` call still outlines it. |
| `blo-behaviour` | `behaviour.canary`, `settings.*`, `zones.*`, `patterns.*`, `optout.*`, `overlays.*`, `labels.*`, `save.*` | Read from meshes and settings, no screenshots. Settings save and load back (an old file with no patterns loads an empty list) and reset to defaults. A zone's border follows its live colour and line style, its fill alpha follows the setting, a hidden zone draws nothing, and an edit on a section edge dirties the next section. Rounded corners move the fill from vanilla's layer to the mod's. Patterns follow the toggle and the per-type choice, with fallbacks for unknown names. Another mod's zone material is left alone. The opt-out scope nests and is reachable by reflection. Field edges with an altitude offset or ignored border cells keep vanilla. The selected zone gets the thin line, with its pattern only when both options are on. The label anchor follows edits and fades with zoom, and a selected pen goes through the mod. A saved game names nothing of the mod, and its zones still draw after the reload. |
| `blo-look` | `look.*` | Zones, selected zone, the four line styles, rounded corners on and off (L, plus, notched block, one-cell zone, home area), fill patterns per vanilla type, floor labels near and far, areas, mortar and turret rings, a placement-style ring and footprint, a pen, a region debug overlay beside a ring. |
| `blo-home-area` | `homearea.*`, `perf.home-area-*` | A 250x250 home area: screenshots, the fill merged into a few rectangles (16-bit indices), a checkerboard area that cannot merge and needs 32-bit indices, rebuild and per-frame cost. |
| `blo-coverage-preview` | `compat.*` | Outside `run-all`, with `--mods coveragepreview`. Build Coverage Preview's range capture gets its cells and the mod draws nothing during it. |
| `blo-settings-window` | `settings.*` | The window opens with its preview, the preview re-renders for each setting and not in idle frames, and it is freed when the window closes. |
| `blo-timing` | `perf.*` | The spec's budgets, below. |

The placement-preview shot draws a ring and footprint through `GenDraw` directly. A cursor-driven designator was not driven, so that path stays on the manual list.

### Performance budgets

`perf.*` cases fail the release when missed. Figures are from `20261129-010123-blo-timing-s1-4f271320` and `20261129-005626-blo-home-area-s1-ecc1a615` (default set, 1.7.5021, 2026-11-29).

| Case | Scale | Budget | Measured |
| --- | --- | --- | --- |
| `perf.section-rebuild` | one 17x17 section, ragged and full zone (cache miss) | < 0.5 ms | 0.10 ms ragged, 0.065 ms full |
| `perf.mortar-rings` | 20 rings of radius 29.9 in one frame (cache hit) | < 0.5 ms | 0.10 ms (vanilla 0.38 ms) |
| `perf.overlay-versus-vanilla` | 10 overlays of 300 cells per frame, and the 20 rings | no more than vanilla | 0.045 ms against 0.243 ms; rings as above |
| `perf.preview-change` | one setting change | < 5 ms | 0.57 ms |
| `perf.preview-unchanged` | an unchanged frame | no camera render | 0.0001 ms, no render |
| `perf.floor-labels` | 100 on-screen zones, timed in the real GUI pass | < 1 ms per frame | 0.077 ms |
| `perf.home-area-rebuild` | 61,504 cells (250x250 minus the border ring) | < 30 ms (the case checks the median) | 10.1 ms median, 158 ms worst: open |
| `perf.home-area-draw` | the same area, cached, one frame | no more than vanilla (0.05 ms timing margin) | 0.00085 ms against 0.00053 ms: about 0.0003 ms above vanilla, inside the margin |

A cached area draw is O(1): the mod keys its mesh on a version counter bumped when the area's drawer is marked dirty, so the per-frame cost does not grow with the area.

The shared `perf` batch (`run perf --mods perf`, Dubs 1.6.0.1) read 0 ms per tick for the mod on 2026-11-29 (`20261129-004411-perf-s1-642405f7`, 124 methods patched, none called in a tick). The mod only draws, so that figure says nothing about draw cost.

Since 2026-12-10, `ModHarness.PerfSetup` puts the mod's drawing on screen for that batch: a home area over the map drawn every frame, 3 growing zones and 3 stockpiles, and one growing zone selected. Read draw cost from `perf-dubs-update.png` (Dubs's Update view, "Rows" figure). On that scene, 0.1.6 read 0.054 ms per frame (`20261210-184409-perf-s1-9d7b8442`), and the merged fill with the cached selected zone read 0.020 ms (`20261210-184447-perf-s1-a86c5c76`). Dubs's 1.6 build lacks a member the harness reads, so the perf cases do not run on 1.6.

## Mod lists

`devtests.json` holds the sets. `default` is Harmony, the game and every installed DLC, and runs after every build. The others are unmapped and run only with `--mods`:

| Set | Run | Covers |
| --- | --- | --- |
| `default` | every build | all batches |
| `tdpack` | seams | `run blo-patches blo-settings-window --mods tdpack`: our prefix still runs first and the settings window shows the TD Pack note |
| `perf` | seams, release | `run perf --mods perf` |
| `coveragepreview` | seams, release | `run blo-coverage-preview --mods coveragepreview`: Build Coverage Preview (`firework.buildcoveragepreview`) still captures a turret's ring and a trade beacon's shape, and rings outside a capture still go through the mod |
| Labels on Floor | seams | Not installed on this machine, so no set exists. Add `falconne.LabelsOnFloor` to a `labels-on-floor` set once it is installed |
| The user's full list | seams | `--mods full` with the player's active list |
| 1.6 beta | release | Switch Steam to the 1.6 beta branch and run `blo-patches blo-look blo-home-area blo-settings-window` on the default set. The perf cases are skipped there |

## Manual checks

Done by eye, because the harness cannot judge layout or wording.

- Settings window layout at 1080p and 4K, UI scale 1 and 2: options column scrolls, preview beside it, nothing clipped, every label translated.
- The preview reacts to each setting: line style, rounded corners, each fill slider, fill patterns and each type's pattern, floor labels.
- Reset to defaults resets everything, including each type's pattern, with no confirmation.
- With TD Enhancement Pack loaded, the settings show its note and its own zone-border options do nothing. With Labels on Floor loaded, the floor-label option shows its note.
- Placement previews follow the cursor with the new outline (a designator with a radius, such as a turret blueprint).
- Floor labels: legibility without a plate, long translated names, roofed zones.

## Workshop footage

`blo-showcase` films the Workshop art and is not part of `run-all`. It builds one small colony (four zone types, an allowed area, a range ring and a placement footprint, on concrete laid over ground cleared with the dev tools' clear area and with the auto home area off) and shows it as the base game draws it, then with the mod, followed by each option and every fill pattern. It ends on the stockpile close up four ways (vanilla, the defaults, a 35% fill, patterns with floor names), then each line style with patterns off, unselected because the selected line is always solid. "Vanilla" is the mod's own per-type vanilla mode for zones, an open `VanillaOverlayOptOut` scope for everything else, and the area prefix unpatched; the batch puts all three back when it ends. Each beat writes a mark to `shots.json` in the run folder.

1. Record, with the display awake: `python tools/blo_test.py run blo-showcase --seed 1 --record --show-ui --frames 12 --quit-on-finish`. No other RimWorld may be open.
2. Render. `RUN_NAME` in `tools/overlay_art.py` pins the run the published art came from; empty it to use the newest run, or set `BLO_SHOWCASE_RUN` to a run folder:
   - `python tools/render_workshop_gifs.py`: the description GIFs and the two stills (radius ring, settings window), into `docs/images/workshop/`.
   - `python tools/workshop_gallery.py`: the gallery images, into `docs/images/workshop/`: ten 1920x1080 images in the Workshop preview's style, the first the before and after, then one per feature.
   - `python tools/render_promo.py --stills`: the promo video, into `work/promo/`, with stills to check each cut.
3. Check the stills and GIFs by eye: no cut shows the previous look, crops hold their subject, and the faint pattern lines survive the GIF palette.

The crops in the three scripts are frame pixels for the batch's cameras. A change to the scene or cameras in `ShowcaseBatch.cs` needs them checked again.

`blo-preview`, also outside `run-all`, shoots `About/Preview.png`'s three stickers: one round stockpile coloured white (at vanilla's 9% alpha) on smoothed slate, with the mod's defaults, with a 30% fill and with the crosshatch pattern. It also shoots the zone as the base game draws it when selected, which the preview doesn't use. The batch lowers the camera's minimum size for the close shot; without that, vanilla's selection strips don't draw. Run `python tools/blo_test.py run blo-preview --seed 1` with the display awake, then `python tools/workshop_preview.py`, which uses the newest blo-preview run unless `BLO_PREVIEW_RUN` names one. Deploy afterwards: the preview is part of the installed mod.

## Result recording

### 2026-11-29 - Ticket 08 first run

- Version/environment: RimWorld 1.7.5021 rev1365, default set (Harmony, Core, Royalty, Ideology, Biotech, Anomaly, Odyssey), seed 1.
- Actions: `run blo-patches blo-look blo-home-area blo-settings-window blo-timing`, `run perf --mods perf`, `run blo-patches blo-settings-window --mods tdpack`.
- Observed: patches 4 of 4, settings window 3 of 3 plus its screenshots, timing 6 of 6, `perf` batch passed; `blo-look` 11 of 11 screenshots written; `blo-home-area` failed two cases (see below). TD Pack list passed.
- Evidence: runs `20261129-004322-blo-patches`, `-004336-blo-look`, `-004347-blo-home-area`, `-004354-blo-settings-window`, `-004359-blo-timing`, `-004411-perf`, `-004434-blo-patches` and `-004450-blo-settings-window` (the last two under `tdpack`).
- Status: Partially passed.
- Follow-up: a home area over every cell draws nothing (its outline mesh is empty, and the drawer returns before the fill); the per-frame cost of a map-sized area is above vanilla's.

### Not covered

- 1.6 at runtime, Labels on Floor, the user's full list and the cursor-driven placement preview.
- Pens: the shot shows the pen marker's overlay, but the pen extent looks like vanilla's green fill, so whether pens go through the mod's outline is not established.
- A whole-map home area on 1.6.
