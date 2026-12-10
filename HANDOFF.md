# JLCeebs handoff (10 Dec 2026, late-night update)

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

## Late-night session, 10 Dec (code NOT committed yet; DLL copied straight into Extensions\JLCeebs)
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
1. Live Altium tests not yet run (user: testing comes before everything else):
   - run the installer above with Altium closed; confirm click placement of a NEW part is compiled
     at once (annotate sees it); if not, keep the coverage block and document it;
   - My Library tab: list, filters, Place; photos; tick-list filters; filters remembered;
   - Check Project with JLCPCB; Find Basic replacements + Replace on a COPY of a project,
     then Update PCB; Export JLCPCB BOM/CPL and upload to JLCPCB's preview;
   - polygon pads: set `"PolygonPads": true`, add C49353146, check copper/mask/paste regions
     and that the copper region takes the pad's net after Update PCB (unproven);
   - run `Tests/LibraryCheck/verify.py` on the saved libraries after imports.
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
