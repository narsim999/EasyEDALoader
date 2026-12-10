# JLCeebs handoff (11 Dec 2026, 00:45 update)

Repository: **narsim999/JLCeebs** (renamed from EasyEDALoader), one branch only: `main`. The
selected tab line is JLCPCB blue too (the theme's orange tab borders are recoloured; live-checked).

Branch `jlc-workflow` (not merged to `main`). Plugin source is in `JLCeebs/`, installer in
`Installer/`, tests in `Tests/`. User rule: anything that cannot be guaranteed correct must not
be in the program; a wrong symbol/footprint link can short a whole PCB.

## State
- Renamed to JLCeebs everywhere in code: namespace, `JLCeebs.dll`, server name `JLCeebs`,
  commands `JLCeebsRun` / `JLCeebsCheckProject` / `JLCeebsApplyTemplates`, `.Ins`/`.rcs`,
  installer (`JLCeebs-Setup.exe`). The installer removes the old `EasyEDA-Loader-Plus` copy
  (folder + ExtensionsRegistry.xml item). **Not yet installed or run in Altium.**
- Deliberately NOT renamed: library folder `Documents\AltiumEEPlus` and files
  `EasyEDAPlus.SchLib/.PcbLib` (placed parts link to them; a rename needs a tested migration),
  and the GitHub repository name.
- Unit tests: `Tests/JlcTests` 277 pass, `Tests/PinTests` pass.
- Determinism pass started with .NET analyzers (`-p:EnableNETAnalyzers=true -p:AnalysisLevel=latest
  -p:AnalysisMode=All`). Done: fixed tie-break in `PassiveSwap.Best` (LCSC code), invariant
  integer parse in `BomFile`. Parsing/formatting of values already uses InvariantCulture.

## Rename to JLCeebs names (11 Dec morning) — LIVE-TESTED 08:06, merged into jlc-workflow
Live: migration ran on the real Documents folder: 38 parts, 26 footprint links moved; old folder
md5-identical before/after; saved SchLib has 0 old-path refs, 0 "EEL+"; verify.py 0 failed; the
project check and export work (CPL identical to yesterday's for all 159 common rows); preview,
My Library and Place work from JLCeebs.SchLib.

## UI polish (11 Dec): JLCPCB blue (#0A70F8, sampled from jlcpcb.com quote buttons) on main
buttons (own template: Altium's theme ignores Background), section titles and the chosen price
column; headers and short columns centred; spacing evened. Live-checked; Place still works.

User asked that nothing says EasyEDA Loader Plus any more: folder Documents\JLCeebs, libraries
JLCeebs.SchLib / JLCeebs.PcbLib, parameters "JLCeebs Template" / "JLCeebs Pin Map", log tag [JLCeebs].
- Migration (`JLCeebs/Migration/`): step 1 (Settings.Load, file copy, unit tested in JlcTests)
  copies Documents\AltiumEEPlus to a temp folder, renames the two libraries, rewrites settings.json,
  moves it into Documents\JLCeebs with settings.json last; Altium backups (History), settings
  backups and anything else named EasyEDAPlus stay behind. The OLD FOLDER IS NEVER CHANGED.
  Step 2 (first JLCeebs command, in Altium): in the copied SchLib every footprint link to the old
  PcbLib (full path, or the bare name) is pointed at the new PcbLib, the EEL+ parameters are
  renamed; before saving each part is compared (pins, model names/maps, parameter values), every
  footprint must exist in JLCeebs.PcbLib and no old link/parameter may remain; after saving the file
  bytes are searched for the old path and "EEL+ ". Any failure: not saved, settings point back at
  the old folder and names, JLCeebs works exactly as before, the user is told why.
- Placed parts/footprints made before the rename are still recognised: `Settings.IsOwnSchLib` /
  `IsOwnPcbLib` accept EasyEDAPlus.SchLib/.PcbLib (the CPL origin rule depends on this: footprints
  from our PcbLib use EasyEDA's origin), `SymbolTemplates.TemplateOf/PinMapOf` read the old
  parameter names as a fallback, and Replace removes the old-named parameters from the placed part.
- MUST TEST LIVE before installing for real: run on the PC (copy of the user's Documents folder
  state is fine: the migration only adds Documents\JLCeebs), then verify.py on the new libraries,
  Update PCB on the BMS copy, Replace on a part placed before the rename, CPL origin of an old
  footprint, and the "go back" path (e.g. a SchLib with a footprint missing from the PcbLib).

## Session 11 Dec 00:15-00:45: dual MOSFETs as one symbol, preview, Edit symbol (all live-tested)
- Dual MOSFETs: `Symbols/TemplateModel.cs` (`DualChannels.Merge` / `Plan`, pure, unit tested in
  Tests/PinTests) turns parts A/B into ONE part: the template twice side by side, pins G1 D1 S1 G2
  D2 S2. A pin with exactly the same pads in both channels (FS8205A drain 2,5) appears once (named
  "D"); channel 2 draws it as a line, joined to channel 1's pin end by a line. Refused (kept as
  parts A/B, with a note) when: channels share only some pads of a pin; a pad would belong to two
  pins; the shared pin points sideways; the shared pin end is not the highest/lowest point of the
  template; the joining line would touch any other pin end. Setting `SingleSymbolDuals` (default
  true). Stored pin map e.g. "D=2,5;G1=6;G2=4;S1=1;S2=3"; TemplateVerifier reads it back as usual.
  Existing two-part parts stay two-part (Apply Symbol Templates does not convert them).
  LIVE: FS8205A (C2830320) and SI4909DY (C222523) deleted (user OK) and re-imported: both
  "template verified"; verify.py OK for C2830320 (SI4909DY has no reference data; checked by hand
  against the Vishay pinout 1 S1, 2 G1, 3 S2, 4 G2, 5-6 D2, 7-8 D1); placed on the copy as ONE
  part (Q10), annotated, Update PCB: PCB pads 2 and 5 on NetQ10_2, others unconnected; Apply Symbol
  Templates on the whole library: 25 parts updated and verified, verify.py 0 failed.
- Template reading (`Symbols/TemplateReader.cs`): only pins and drawing primitives are read (a
  component's parameters/models throw "Interface not supported" on GetState_OwnerPartId). Apply
  now goes through the plan for every one-part template; a read failure is refused before
  anything changes.
- Loader preview: labelled "Image:", "Schematic symbol:", "Footprint:", the photo takes most of the
  height. The symbol shown is: for a library part, the part itself as stored (pins labelled with
  their pads); for a new part, the user's template laid out by the same plan code as the import;
  EasyEDA's drawing (with the reason underneath) when the template has a primitive the preview
  cannot draw (bezier, image, pie, text frame, note) or the plan refuses.
- "Edit symbol…" button (preview header) and right-click "Edit symbol in the schematic library":
  close the loader and open EasyEDAPlus.SchLib on that part. Setting the current component through
  the API only changes the drawing, not the SCH Library panel or its model list (they showed
  another part); so the panel's own First/Next component commands are used until the current
  component is the part (read back; otherwise a message). LIVE: panel, model list and drawing all
  showed the chosen part (AO3400A, SI4909DY).
- Libraries backed up first: Documents\AltiumEEPlus\backup-before-duals.

## Overnight session, 10-11 Dec (all committed and pushed; DLL in Extensions\JLCeebs)
- Check window laid out as tables: totals row (Parts | Extended loading fees | Total | Per board),
  price breaks as a Boards / Per board / Total grid with the chosen quantity highlighted, and a
  "JLCPCB board quote" section. Live-checked in Altium.
- Placing a part added in the same Altium session: the integrated-library place command,
  `SCH:PlaceComponentFromLibraryEditor` and `SCH:PlacePartFromLibraryEditor` (sent from the
  library editor with the part current) all do NOTHING for such parts. The SCH Library panel's
  Place button works and its part is registered at once (Annotate Quietly numbered it Q9; the check
  window and the ECO saw it), but a plugin cannot press it. So the plugin asks for a click location
  (unchanged; such a part is only compiled after the sheet is saved, closed and reopened, and the
  coverage check blocks the export until then). Tell users: for a part added in this session,
  the SCH Library panel's Place button is the better way.
- Same-session limit also hits Update PCB: the ECO said "Footprint Not Found" for the PDFN
  footprint added minutes earlier although it was saved in EasyEDAPlus.PcbLib. Safe (nothing
  wrong is placed); restart Altium and run Update PCB again.
- Polygon pads (`"PolygonPads": true`, C49353146 100N03DF PDFN3x3): the first import was REFUSED
  by the read-back ("12 copper/mask/paste areas, 6 expected") because the group iterator returns
  each region twice and regions have no handle/unique id. Fix: regions are told apart by layer and
  exact corner coordinates (identical copies could not change the board anyway). Second import
  passed; saved PcbLib has exactly 6 regions (2 each on Top Layer, Top Solder, Top Paste),
  verify.py OK (1,2,3=S; 4=G; 5,6=D).
  LIVE RESULT ON THE PCB (copy, after restart + Update PCB): the copper regions do NOT take the pad
  net. Altium reports "Short-Circuit Constraint Between PolyRegion on TopLayer And Pad on TopLayer"
  and clearance errors on every polygon pad. The copper itself is right, but every such part adds
  false short-circuit errors that could hide a real one. Keep `PolygonPads` false (it was put back
  to false). Proper fix would need Altium's custom pad shapes, not loose regions.
- JLCPCB instant quote (no sign-in): Gerber upload works. JLCPCB refuses file names containing
  eval, copy, convert or confirm, so the export now names files with `AssemblyFiles.UploadSafeStem`
  (unit tested). The BOM/CPL upload is behind JLCPCB's sign-in (NEXT after PCB Assembly opens the
  login page), so it was not tested.
- verify.py: pass `ee_part1.json` BEFORE `ee_compact.json` (the later file wins, and only the
  compact one carries the polarity mark); in the wrong order C7171 shows a false FAIL.

## Late-night session, 10 Dec (committed in 6c0e6a7)
Live tests on 9f82d06 (installed 21:46):
- PASS install bug: two adds (C17414, C25804), no "Installed" line; Escape after each.
- PASS My Library: list (16), photos (JLC's 96 px ruler shots), category/search filters, Get live
  stock, In stock (fetches live stock first), Place (old parts), category remembered.
- EXPLAINED "In stock shows 0-stock rows": a search for an exact LCSC code switches the filters off
  for the whole search. Fixed: the code itself is always shown, other rows follow the boxes.
- verify.py: 2 FAILs, both already in the Dec 9 17:35 History copy (older builds): C25744 had its
  two pins doubled; C19632011 had no template. User chose re-import: both deleted in the SCH
  Library panel and re-added; verify.py now 0 failed (4 SKIP: no EasyEDA reference data offline).
- BMS is an Altium 365 managed project. Test copy, with the user's OK:
  `C:\Users\Public\Documents\Altium\BMS_JLCeebsCopy` (no .git, ManagedProjectGUID/VaultGUID
  blanked, project renamed). Only the copy is annotated/changed; originals untouched.
SAFETY BUGS found and fixed (live-verified on the copy):
1. Unannotated designators exported: 30 CPL rows "C?" against one BOM line each. New
   `Jlc/DesignatorCheck.cs` (unit tested): unannotated, blank or clashing designators on the
   sheets or the PCB switch Export/Find/Replace off with a red banner.
2. Parts silently missing: BMS has 8 top-level sheets with net scope "Hierarchical", so Altium
   compiles only BMS_BUCK; the check saw 55 of 177 parts. `ProjectReader.CheckCoverage` reads every
   sheet (SCH API, by unique ID) and blocks when a part is not in the compiled design. Log:
   "Project check of X: N compiled, M on the sheets, K not in the compiled design". The user's real
   BMS project has this problem too (Altium itself only compiles BMS_BUCK); copy set to Global scope.
3. Compiled data stale after Replace: parameters set through the API do not reach Altium's
   compiled data (robot BeginModify/EndModify messages did not help), even after Save; only
   close+reopen (or restart) does. BOM still had the old LCSC. `CompareWithSheets` now blocks when
   the compiled LCSC/footprint differ from the sheet; the Replace message says to save, close and
   reopen before Update PCB. Verified: block shown, cleared after reopen.
OTHER FIXES / FINDINGS
- New parts cannot be placed on the cursor in the Altium session that added them
  (IntegratedLibrary:PlaceLibraryComponent silently does nothing; uninstall+install did not help;
  parts from earlier sessions place fine). They are now placed by a click (logged). Click placement
  now sets the library link (was "*", so Replace refused it). Still OPEN: a click-placed part is not
  in the compiled design until the sheet is reopened (RobotManager PrimitiveRegistration and
  RegisterSchObjectInContainer: second one not yet live-tested); the coverage check blocks export.
- Replace now also accepts passives from the original EasyEDA Loader library (user request):
  setting `ReplaceableLibraries` (default Documents\AltiumEE\EasyEDA.schlib). Such a part must pass
  `Jlc/ForeignPartRule.cs` (unit tested): non-polar template (RES/CAP/IND/FB), map 1=1;2=2, exactly
  pins 1:"1" and 2:"2" in its own library part, on the sheet and in the new part, single-part.
  The library link moves to EasyEDAPlus.SchLib; the old library's parameters are removed, the
  user's own kept; read-back refuses if any parameter still holds the old LCSC. Live: BMS 41 lines
  eligible, 7 replacements found, C2,C4 C106200 → C1546 done, saved file checked, ECO and export OK.
  The placed symbol keeps EasyEDA's drawing until Update From Libraries (pins identical).
- Export on the copy after the fixes: BOM 58 lines/159 designators = CPL 159, all matched.
- JLCPCB upload NOT done: the copy's PCB has ~100 parts piled off the board (added by ECO), so the
  preview would be meaningless. Do it on a finished board.
- Built on Linux (dotnet 8.0.428, refs from NuGet, Altium DLLs staged from AD26). Latest installer:
  `Documents\EasyEDALoader\JLCeebs-Setup-safety-fixes.exe` (its DLL has one more message change than
  the DLL now in Extensions). Backup of the 21:46 install: `Documents\EasyEDALoader\backup-21-46-install`.
- Library now also has RES_7.5k (C137934), RES_15k (C114761), RES_15k_C25756, RES_33k (C138003).

## Live test results, 10 Dec evening (Altium AD26, installer built from 0c2fdec)
- PASS install: one "JLCeebs" menu, old `EasyEDA-Loader-Plus` registry item gone. Its folder still
  holds two DLLs (`EasyEDA-Loader-Plus.dll`, `Newtonsoft.Json.dll`); delete with Altium closed.
- PASS add from a sheet inside a project (`BMS_PWR Switch.SchDoc` in BMS.PrjPcb): C17414 imported,
  "template _TEMPLATE_RES verified, pin map 1=1;2=2", part on the cursor, Escape pressed.
- UNEXPLAINED first run (C25804): same log lines, but the screen went to another sheet and then
  `EasyEDAPlus.PcbLib`; whether the part reached the cursor was not seen. User did not touch Altium.
- BUG `EnsureInstalled` logged "Installed ... in Altium's libraries" on every add: the workspace's
  installed-library list did not show the libraries. Fix in this commit (NOT live-tested): also
  read the library manager's list (`InstalledLibraryCount`/`InstalledLibraryPath`) and read it
  back after installing; the log now warns if Altium does not list the library afterwards.
  Check the log after two adds: "Installed" must appear at most once.
- POSSIBLE BUG: with "In stock" ticked, a General Search for C17414 listed three rows with 0 stock.
- The tests added `RES_10k_1%_100mW_100ppm_0603` and `RES_10k_1%_125mW_100ppm_0805` to the library.
- Testing rules from the user: test only in `BMS_PWR Switch.SchDoc`; do not use the Tests project;
  never save to the Altium 365 workspace. Two Altium windows were open at one point and one lost
  its licence; do not answer licence dialogs. The user must stay off the mouse during clicks.

## Still to do, in priority order
1. Remaining tests / open items:
   - Same-session placement: no plugin command found that places a part added in this session and
     registers it. Ideas not tried: `IntegratedLibrary` refresh commands, or saving and reloading
     the library via the library manager before placing.
   - JLCPCB BOM/CPL upload needs a JLCPCB sign-in (user's own); Gerber upload works without one.
   - Polygon pads: regions do not take the pad net (see above). Leave off; redesign with custom pad
     shapes if wanted.
   - The copy's PCB is not a real layout (parts piled off the board), so its JLCPCB quote
     (230 x 468 mm) is meaningless; quote a finished board.
2. User requests, in this order, none started:
   a. Preview: when a part uses the user's template, draw that template (read from the SchLib)
      instead of EasyEDA's box. Design: read the `_TEMPLATE_` component's primitives through the
      Altium API into a plain model, draw it on the symbol canvas with the assigned pad numbers;
      if the template has a primitive the reader does not support, keep EasyEDA's drawing and say so.
   b. Dual MOSFETs as ONE single-part symbol (both channels side by side) instead of parts A/B.
      Touches `SymbolTemplates.Apply`, `TemplateVerifier.Check` (keys pins by OwnerPartId today),
      `ReapplyTemplates` (existing 2-part parts) and `Tests/LibraryCheck/verify.py`. Needs unit
      tests and a read-back check (pin name, position, pads per channel). Safety-critical.
      Parts that fall back to EasyEDA's own multi-part symbol stay multi-part unless the user says.
   c. Preview layout: smaller symbol and footprint panes, bigger photo. Only after testing.
3. Remaining analyzer findings (all in inherited or UI code, none known to give a wrong result):
   `Shapes.cs` 27-30, 81, 202 (culture in byte.Parse/ToLower/Convert.ToDouble),
   `API/EasyedaApi.cs` 321 (StartsWith without StringComparison), CA2201 generic `Exception`
   in `API/AltiumApi.cs` 37/50 and `FootprintShapes/EeFootprintPad.cs` 144, CA1508 dead null
   checks (`EESCH.cs` 13, `Symbols/SymbolTemplates.cs` 194, `Shapes.cs` 62), undisposed
   CancellationTokenSources in the three windows (CA1001), CA2000 in `JLCeebsModule.cs`.
4. Manual review against the Google C# style guide, file by file (about 13,000 lines; not done).
5. Optional: rename the library files/folder with a tested migration; rename the GitHub repo.

## Building in a fresh workspace
Needs Altium's SDK reference DLLs (from `C:\Program Files\Altium\AD26`, a connected folder),
DevExpress/WPF reference assemblies and Newtonsoft.Json; see `JLCeebs/JLCeebs.csproj` for the
`WinDesktopRefDir` and `NewtonsoftJsonPath` properties and `Build.ps1` for the Windows build.
Plugin install location: `C:\ProgramData\Altium\Altium Designer {GUID}\Extensions\JLCeebs`.

### Building on Linux (worked 10 Dec, cloud workspace)
Allowed hosts needed: `dot.net`, `builds.dotnet.microsoft.com`, `api.nuget.org`.
1. `dotnet-install.sh --channel 8.0`.
2. Stage from `C:\Program Files\Altium\AD26`: `System\Altium.Controls.dll`, `Altium.SDK.dll`,
   `Altium.SDK.Interfaces.dll`, `Altium.Controls.Skins.dll` (AD26 root), and the seven
   DevExpress v24.1 DLLs named in the csproj from `System\DotNet\DevExpress.Wpf`.
3. WPF/WinForms reference assemblies: unzip the NuGet package
   `microsoft.windowsdesktop.app.ref` 8.0.x and pass its `ref/net8.0` as `WinDesktopRefDir`.
4. `dotnet build JLCeebs/JLCeebs.csproj -c Release -p:AltiumSystemDir=<staged>/System
   -p:AltiumSkinsDir=<staged> -p:WinDesktopRefDir=<ref/net8.0>`.

5. Installer: NuGet package `microsoft.netframework.referenceassemblies.net48`, then
   `dotnet build Installer/Installer.csproj -c Release
   -p:FrameworkPathOverride=<package>/build/.NETFramework/v4.8`. Build the plugin with
   `-p:NewtonsoftJsonPath=<newtonsoft.json 13.0.3>/lib/net45/Newtonsoft.Json.dll` first: that is
   the build the installed plugin ships (711,952 bytes).
