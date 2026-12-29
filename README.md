# Civil 3D cross sections

Make cross sections for another road the same way as the ones already in the drawing.

Point the tool at an alignment that already has sample lines and section views, and at one that has none. It creates the sample lines, sections, section views and sheet frames for the second alignment with the setup of the first. It runs in the background with AutoCAD Core Console, so Civil 3D does not have to be open.

| Existing sections (reference) | New sections made by the tool |
|---|---|
| ![Reference sheet](docs/reference-sheet.png) | ![New sheet](docs/new-sheet.png) |

Both sheets are plotted from the Autodesk tutorial drawing `Sections-Data-Band.dwg`.

## What is copied

| Item | How |
|---|---|
| Section view, group plot, sample line and section styles | Read from the reference |
| Swath width, left and right | Most common width in the reference |
| Sampled surfaces, corridor surfaces (Top, Datum...) and corridors | Read from the reference |
| Sheet template and layout | Read from the reference |
| Band set and section label set | Matched by content. If several sets match, the tool lists them and you choose |

Stations are not copied: you give the start and the step. Pipe networks are not copied, only reported.

## Requirements

- Windows with PowerShell
- Autodesk Civil 3D 2025 in the default folder. Versions 2026 and 2027 are searched for too, but have not been tested
- No Visual Studio and no .NET SDK: the plugin is compiled with files that come with AutoCAD and Windows

## Install

Copy this folder anywhere and use the scripts directly, or put it in the skills folder of a coding assistant that reads `SKILL.md`.

If PowerShell refuses to run the scripts, allow them for the current window only:

```text
Set-ExecutionPolicy -Scope Process Bypass
```

## Example

The example uses a drawing installed with the Civil 3D 2025 tutorials. It works on a copy in your temp folder. `Centerline (1)` already has sections; `Left (1)` has none.

Run the steps in one PowerShell window, starting in this folder.

**1. Build the plugin and copy the drawing**

```powershell
$work = "$env:TEMP\xs_example"
New-Item -ItemType Directory -Force $work | Out-Null
Copy-Item "C:\Program Files\Autodesk\AutoCAD 2025\C3D\Help\Civil Tutorials\Drawings\Sections-Data-Band.dwg" "$work\example.dwg"
.\tools\build.ps1 -Src "$PWD\src\xsadd.cs" -Out "$work\xsadd.dll"
```

It prints `BUILD OK`.

**2. Probe: see what would be used, change nothing**

```powershell
$p = @{
  XS_MODE      = 'probe'
  XS_OUT       = "$work\report.txt"
  XS_ALIGN     = 'Left (1)'
  XS_REF_ALIGN = 'Centerline (1)'
  XS_START     = '100'
  XS_STEP      = '200'
}
.\tools\run.ps1 -Dwg "$work\example.dwg" -Dll "$work\xsadd.dll" -Command XSADD -Env $p
Select-String "$work\report.txt" -Pattern '^auto|^note|CHOOSE|FATAL' | ForEach-Object Line
```

The report ends with a choice to make:

```text
auto XS_VIEW_STYLE = Road Section  (from reference)
auto XS_PLOT_STYLE = Basic  (from reference)
auto XS_SL_STYLE = Road Sample Lines  (from reference)
auto swath left 150 right 150  (reference: 150 / 150 on 91 of 91 sample lines)
auto existing surface = EG, design surface = Top  (reference samples: EG, Top, Datum)
auto XS_SEC_DESIGN = Finished Grade  (from reference)
auto XS_SEC_EXIST = Existing Ground  (from reference)
auto XS_LABELSET: labels on the reference design section: none; matching label sets: No Labels
CHOOSE: set XS_BANDSET to one of: Major Station | Standard  (same content as the reference view)
```

**3. Choose the band set and build**

Here both sets have the same content but different colours. `Standard` looks like the reference.

```powershell
$p.XS_MODE     = 'build'
$p.XS_BANDSET  = 'Standard'
$p.XS_IX       = '9000'
$p.XS_IY       = '-2000'
$p.XS_TEMPLATE = "$env:LOCALAPPDATA\Autodesk\C3D 2025\enu\Template\Plan Production\Civil 3D (Imperial) Section.dwt"
.\tools\run.ps1 -Dwg "$work\example.dwg" -Dll "$work\xsadd.dll" -Command XSADD -Env $p -Save -BackupDir "$work\backup"
Select-String "$work\report.txt" -Pattern '^COMMITTED|template not found|CHOOSE|FATAL' | ForEach-Object Line
```

`COMMITTED` means the sections were created. Open `example.dwg` in the `xs_example` temp folder and zoom to 9000,-2000: there are 9 new section views on 3 new sheets.

`XS_TEMPLATE` is set because the template path stored in the tutorial drawing may not exist on your computer. Leave it out if the reference group's template is available.

## Settings

Pass them with `-Env`. Only the first two are always needed.

| Setting | Meaning | Default |
|---|---|---|
| `XS_ALIGN` | Alignment that gets the new sections. It must not have a sample line group yet | |
| `XS_REF_ALIGN` | Alignment to copy from | |
| `XS_MODE` | `probe` reports only, `build` creates | `probe` |
| `XS_START`, `XS_STEP` | First station and spacing, in drawing units | 10, 10 |
| `XS_END` | `1` adds a section at the end station, `0` does not | 1 |
| `XS_L`, `XS_R` | Swath width left and right | reference |
| `XS_IX`, `XS_IY` | Lower-left corner of the first new sheet | 0, 0 |
| `XS_BANDSET`, `XS_LABELSET` | Band set and section label set by name | matched |
| `XS_VIEW_STYLE`, `XS_PLOT_STYLE`, `XS_SL_STYLE`, `XS_SEC_DESIGN`, `XS_SEC_EXIST` | Styles by name | reference |
| `XS_SURF_DESIGN`, `XS_SURF_EXIST` | Design and existing surface by name | reference |
| `XS_TEMPLATE`, `XS_LAYOUT` | Sheet template and layout | reference |
| `XS_SLG_NAME` | Name of the new sample line group | alignment name |
| `XS_OUT` | Report file | temp folder |

`run.ps1` sets these as environment variables, and they stay set in the same PowerShell window. Open a new window before working on another drawing.

## Before using it on a real drawing

- Try it on a copy first, and close the drawing in Civil 3D.
- Use `-Save -BackupDir <folder>` to keep a copy of the drawing from before the run. Without `-Save`, the drawing file is not written.
- Check the swath width. It is copied from the reference, so an alignment away from the road centre may need a wider side.
- Plot the result and compare it with the reference. The tool does not check whether labels overlap.
- `run.ps1` sets the AutoCAD variable `SECURELOAD` to 0 to load the plugin, then to 1. If you use another value, set it back afterwards.

## Problems

| Message | What to do |
|---|---|
| `CHOOSE: set XS_BANDSET to one of...` | Set `XS_BANDSET` to one of the names. The same applies to `XS_LABELSET` |
| `target alignment already has a sample line group` | Use another alignment, or delete the old group first |
| `alignment not found` | Check the spelling of `XS_ALIGN`, including spaces and brackets |
| No sheet frames around the views | The template file was not found. Set `XS_TEMPLATE` |

## Limits

- Tested with Civil 3D 2025 on one computer, mainly with the Autodesk tutorial drawing.
- The setup is read from the first sample line group and first section view group of the reference alignment.

## Files

- `src/xsadd.cs` creates the sections
- `src/xsinfo.cs`, `src/xsdetail.cs`, `src/xssets.cs` report what is in a drawing
- `tools/build.ps1` compiles a plugin, `tools/run.ps1` runs it on a drawing
- `SKILL.md` holds the instructions for a coding assistant

## License

MIT, see [LICENSE](LICENSE). Made by leonnguyen-cr.

This is not an Autodesk product. Autodesk, AutoCAD and Civil 3D are trademarks of Autodesk, Inc.
