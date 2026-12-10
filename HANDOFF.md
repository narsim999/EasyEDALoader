# JLCeebs handoff (10 Dec 2026)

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
- Unit tests: `Tests/JlcTests` 252 pass, `Tests/PinTests` pass.
- Determinism pass started with .NET analyzers (`-p:EnableNETAnalyzers=true -p:AnalysisLevel=latest
  -p:AnalysisMode=All`). Done: fixed tie-break in `PassiveSwap.Best` (LCSC code), invariant
  integer parse in `BomFile`. Parsing/formatting of values already uses InvariantCulture.

## Still to do, in priority order
1. Remaining analyzer findings worth fixing (all in inherited or UI code, none known to give a
   wrong result): `Shapes.cs` 27-30, 81, 202 (culture in byte.Parse/ToLower/Convert.ToDouble),
   `API/EasyedaApi.cs` 321 (StartsWith without StringComparison), CA2201 generic `Exception`
   in `API/AltiumApi.cs` 37/50 and `FootprintShapes/EeFootprintPad.cs` 144, CA1508 dead null
   checks (`EESCH.cs` 13, `Symbols/SymbolTemplates.cs` 194, `Shapes.cs` 62), undisposed
   CancellationTokenSources in the three windows (CA1001), CA2000 in `JLCeebsModule.cs` 227.
2. Manual review against the Google C# style guide, file by file (about 13,000 lines; not done).
3. Live Altium tests, none run yet for anything added since 9 Dec evening:
   - install via `JLCeebs-Setup.exe`; one "JLCeebs" menu, old plugin gone;
   - add a part from a sheet INSIDE A PROJECT and check it lands on the cursor (the
     `EnsureInstalled` fix: libraries are added to Altium's installed libraries first);
   - My Library tab: list, filters, Place; photos; tick-list filters; filters remembered;
   - Check Project with JLCPCB; Find Basic replacements + Replace on a COPY of a project,
     then Update PCB; Export JLCPCB BOM/CPL and upload to JLCPCB's preview;
   - polygon pads: set `"PolygonPads": true`, add C49353146, check copper/mask/paste regions
     and that the copper region takes the pad's net after Update PCB (unproven);
   - run `Tests/LibraryCheck/verify.py` on the saved libraries after imports.
4. Optional: rename the library files/folder with a tested migration; rename the GitHub repo.

## Building in a fresh workspace
Needs Altium's SDK reference DLLs (from `C:\Program Files\Altium\AD26`, a connected folder),
DevExpress/WPF reference assemblies and Newtonsoft.Json; see `JLCeebs/JLCeebs.csproj` for the
`WinDesktopRefDir` and `NewtonsoftJsonPath` properties and `Build.ps1` for the Windows build.
Plugin install location: `C:\ProgramData\Altium\Altium Designer {GUID}\Extensions\JLCeebs`.
