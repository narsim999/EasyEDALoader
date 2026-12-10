# JLCeebs handoff (10 Dec 2026, evening update)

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
   - re-run add twice with the new installer and confirm the install bug is gone;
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
