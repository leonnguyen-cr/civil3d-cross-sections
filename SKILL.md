---
name: civil3d-cross-sections
description: Create Civil 3D sample lines + cross-section views for another alignment by copying the setup of an existing section view group (styles, band set, label set, group plot style, sheet placement), headless in AutoCAD Core Console via a small .NET plugin compiled with AutoCAD's own Roslyn (no .NET SDK needed). Use when asked to "make cross sections for road X like the others", add sample lines / section views / section sheets in model, or inspect sample line groups, section sources, band sets in a DWG.
---

# Civil 3D cross sections (headless)

Ask before changing a drawing, and test on a copy first. Keep the DWG version the user works in, restore the user's .bak, and keep helper files outside the project folder.

Requirements: Windows, AutoCAD Civil 3D 2025 or later in the default install folder, PowerShell.

## Toolkit (this folder)
- `tools/build.ps1 -Src x.cs -Out x.dll` compiles a plugin. It finds AutoCAD 2026/2025, detects which .NET the AutoCAD assemblies need (2025 updated = .NET 10), builds `tools/rc.exe` once with the Windows csc, then runs it under `dotnet`. It needs only the .NET runtime that AutoCAD installs. Put compiled dlls outside the project (e.g. `%TEMP%`).
- `tools/run.ps1 -Dwg f.dwg -Dll x.dll -Command CMD [-Env @{...}] [-Save -BackupDir dir]` runs `accoreconsole.exe /product C3D` hidden. With `-Save` it checks the hash first, does QSAVE, puts the old .bak back, and prints the DWG version.
- `src/xsinfo.cs` (cmd `XSINFO`): model-space counts, alignments, profiles, sample line groups, section sources, every section view (style, offsets, elevations), group plot styles, the style lists, and the API signatures. Output goes to env `XS_OUT` (default `%TEMP%\xs_info.txt`).
- `src/xsdetail.cs` (cmd `XSDETAIL`): sample line offsets, section styles and swaths, band items (Section1/Section2, weeding), label groups, view and sheet extents, group template/layout. Run it on the reference DWG to learn the pattern.
- `src/xssets.cs` (cmd `XSSETS`): contents of every band set and section label set, to identify which ones the existing views use.
- `src/xsadd.cs` (cmd `XSADD`): creates the new group. Env parameters:
  - `XS_ALIGN` target alignment name; `XS_REF_ALIGN` alignment whose SLG and section view group is the template; `XS_SLG_NAME` (default = alignment name).
  - `XS_START` (10), `XS_STEP` (10), `XS_END` (1 = add a line at the end station).
  - `XS_L` / `XS_R` swath left/right in drawing units. Default = the most common widths of the reference sample lines.
  - Read from the reference group unless set by name: `XS_VIEW_STYLE`, `XS_PLOT_STYLE`, `XS_SL_STYLE`, `XS_SEC_DESIGN`, `XS_SEC_EXIST`, `XS_SURF_DESIGN`, `XS_SURF_EXIST`. Every value used is printed as an `auto ...` line. If the two surfaces cannot be told apart, it stops and lists the candidates.
  - `XS_BANDSET`, `XS_LABELSET`: the API does not tell which set a view uses, so the contents are compared. One match is used. With several or none it prints `CHOOSE: ...` with the candidates; a probe goes on, a build stops before creating anything. If the reference design sections have no labels, none are added.
  - `XS_TEMPLATE` / `XS_LAYOUT` section sheet template (.dwt) and layout; default = those of the reference group. If the template file is not on this machine, draft placement is used and no sheet frames are made.
  - `XS_IX` / `XS_IY` insertion point = lower-left corner of the first new sheet.
  - `XS_MODE=probe` samples, reports, and aborts (nothing kept). `XS_MODE=build` creates and commits.
  - Also copied from the reference: the other sampled surfaces (e.g. Datum) with their section styles, corridor section style, band Section1/Section2 pairing, major/minor intervals, view layer, production placement template + layout. Pipe networks and other source types are not copied; a `note:` line names them. Sample line names are kept unique across the drawing (Civil adds " (n)").

## Workflow
1. Copy the target DWG outside the project. Record its hash.
2. Build the tools, then run XSADD with `XS_MODE=probe` and only `XS_ALIGN` and `XS_REF_ALIGN` set. Read the `auto`, `note:` and `CHOOSE` lines. Run XSDETAIL for the stations, sheet positions and gaps.
3. If there is a `CHOOSE` line, set that variable. Band sets with the same content can differ in colour: build one copy per candidate, plot each and compare with the reference views. Check that the swath covers the whole road, since the new alignment may sit off the road centre; if not, set `XS_L` / `XS_R`. Build on the copy and plot a PNG of the new sheets (`-PLOT` Model, PublishToWeb PNG.pc3, window) to check them.
   - The sheet x of the next group = the last sheet's max X + the existing gap. Same y as the existing sheets.
4. Present the parameters to the user. After OK, run on the real file with `-Save -BackupDir`. Check the DWG version and the .bak. Report and ask the user to check (swath, elevation range, sheet count).

## Gotchas learned
- `SampleLineGroup.GetSectionSources()` on an object opened ForRead crashes AutoCAD (`eNotOpenForWrite`). Open the SLG ForWrite and `tr.Abort()` when only reading.
- Do not reflect-read every property of Civil objects (some getters crash natively). Read named properties only.
- `CivilDocument.CorridorCollection` exists (not GetCorridorIds). Band styles: `civ.Styles.SectionViewBandSetStyles`. `SectionViewBandItem.BandStyleId` has no getter.
- Corridor sections have no SectionPoints in Core Console, and view GeometricExtents are stale before regen. Use view Location and the sheet (AECC_SHEET) extents. Check with a PNG plot.
- To find the design extent, plot the view. Surface-difference tests are polluted by lot grading.
- `SectionViewGroups.Add(pt, sta1, sta2, rangeOpts, placementOpts)` + `placementOpts.UseProductionPlacement(refGroup.TemplateFilePath, refGroup.LayoutName)` reproduces the sheets. Then set `PlotStyleId`, per-view `StyleId`, `Bands.ImportBandSetStyle` + `SetBottomBandItems`, and `ImportLabelSetForSectionsInGroup`.
- If the user does not want layout sheets, do not create paper-space layouts. Model sheet frames from production placement are fine.
- Plotting Civil objects needs `/product C3D` too.
