# JLCeebs

Search the live JLCPCB / LCSC parts library from inside Altium Designer and add parts – symbol,
footprint, 3D model and BOM fields – to your own library in one click.

A fork of [EasyEDA Loader](https://github.com/expired6978/EasyEDALoader). It installs **alongside**
the original: its own menu entry (**JLCeebs**) and its own libraries, `JLCeebs.SchLib` and
`JLCeebs.PcbLib` in `Documents\JLCeebs`, so both can be used side by side.

An earlier version kept its files in `Documents\AltiumEEPlus` (`EasyEDAPlus.SchLib`/`.PcbLib`). On
first use JLCeebs copies that folder to `Documents\JLCeebs`, renames the libraries, points every
footprint link at the new footprint library, checks every part, and leaves the old folder untouched;
parts already placed in designs keep working until they are updated from the new library.

## Install

Run `JLCeebs-Setup.exe`, click **Install** and restart Altium (tested on
Altium Designer 26). The same installer uninstalls it. The installer is not code-signed, so
Windows SmartScreen may show "Windows protected your PC" for a downloaded copy; choose
**More info → Run anyway**.

## Using it

Open **JLCeebs** from the **File** or **Tools** menu (schematics and PCBs also have an
**JLCeebs** menu). The window has six tabs:

| Tab | What it does |
| --- | --- |
| **General Search (Part Number/Keyword)** | An LCSC number (`C2040`), a manufacturer part number or a keyword. Paste several LCSC numbers (`C25744 C1525, C2286`) to look them all up at once; they are ticked, ready to add. |
| **Resistors** | Value (`4k7`, `10k`, `100R`), package, tolerance, minimum power, TCR. |
| **Capacitors** | Type (ceramic, tantalum, aluminium, polymer), value (`100n`, `4u7`), package, tolerance, minimum voltage, dielectric. |
| **Inductors & Ferrite Beads** | Type (inductor, power inductor, ferrite bead), value or impedance @ 100 MHz, package, tolerance, minimum current. |
| **Browse Categories** | The JLCPCB category tree, sorted A–Z with part counts, like jlcpcb.com/parts. Type in the finder ("mosfet", "ldo"), pick a sub-category, then refine by keyword and package. **Load more** fetches the next page. |
| **My Library** | The parts already in your library. Search the way they are named (`cap 100nF 0402`, `res_4k7`, `cap_10nf`; values match by value, so `4.7k` finds `4k7` and `10n` does not find `100nF`), or by MPN or LCSC number. Filter by category, package and part class, sort by name, value, stock or price. **Get live stock** fetches current stock and prices. **Place** (or double-click) puts the part on the cursor. |

**In stock**, **Basic parts only** and **Sort by** (Basic first, stock, price low→high or
high→low) apply to every tab. Stock and prices are fetched live from JLCPCB on every search.

Package, tolerance, TCR and dielectric (and on My Library, category, package and class) are
tick lists: tick any number (C0G and X7R, 0402 and 0603), or none for any. The lists hold the
values JLCPCB actually uses in each category. JLCPCB spells many chip sizes several ways
(`0402`, `R0402`, `C0402`, `402`, `0402 (1005 Metric)`), so each chip size is one entry that
finds them all; other packages, such as `SMD,4x4mm`, are listed as JLCPCB names them, most
common first. Rare packages are not listed (JLCPCB has over 2,000 for power inductors alone);
find those on the Browse Categories tab, whose package list comes from the category's own
results. Changing the part type keeps every other filter, and all filters are remembered
between openings.

Each result shows JLCPCB's product photo; click it (or the photo in the preview) to enlarge it.
Photos load in the background and are kept on disk, so they never slow the search down.
Click a row to preview its symbol, footprint and 3D model. The preview and the **Will add as**
column say what adding the part will do before you click Add: "Uses your RES template", "Uses
EasyEDA's symbol" (with the reason), or "Can't add: …". **Datasheet** opens the LCSC datasheet.

**Open BOM…** (General Search) reads a BOM file – CSV, TSV or Excel `.xlsx` – and looks up every
LCSC number in its LCSC column (headed `LCSC`, `LCSC Part #`, `JLCPCB Part #` or
`Supplier Part`). Only that column is read, because capacitor designators such as `C12` look
exactly like LCSC numbers.

To place a part, the plugin adds `JLCeebs.SchLib` and `JLCeebs.PcbLib` to Altium's
installed libraries the first time: a sheet inside a project can only place parts from the
project's own libraries and the installed ones. If placement is not possible (the loader was not
started from a schematic sheet), the plugin says so; each step is written to
`import-errors.log`.

Keys: **Enter** searches, **Space** ticks the selected part, **Ctrl+Enter** adds the ticked parts
(or places the selected part on the My Library tab).

Tick the parts you want and click **Add to library**. Ticked parts stay ticked when you search
again, so a whole BOM can be collected and added in one go. With **Place in schematic** ticked
and a schematic open, the last part added follows the cursor, as with the Place button of the
SCH Library panel.

The import report lists anything that was not added, any part that kept its EasyEDA symbol
instead of your template (and why), and notes such as a footprint pad that EasyEDA's symbol does
not connect (often a thermal pad).

## What each part gets

* **A readable name** – Design Item IDs like `CAP_100nF_10%_50V_X7R_0402`,
  `RES_10k_1%_62.5mW_100ppm_0402`, `SCHOTTKY_40V_3A_SS34_SMA`, `MOSFET_N_30V_5.8A_AO3400A_SOT-23`,
  so the library sorts by part type and the spec can be read at a glance.
* **Comment = value** – resistors, capacitors and inductors show `10k`, `100nF`; diodes show
  their voltage; everything else shows the MPN.
* **BOM fields** – `Manufacturer`, `Manufacturer Part Number`, `LCSC Part #` and
  `JLCPCB Part Class`, plus the LCSC attributes. The description is the MPN followed by the full
  LCSC description.
* **Footprint and 3D model** – the 3D model is centred on the footprint and seated on the board.
* **Datasheet** – a `Datasheet` parameter and a clickable datasheet link (Altium's
  `ComponentLink1`), when LCSC has one.
* **No duplicates** – a part already in the library (same LCSC number) is reused, not added
  again.

## Checking a project with JLCPCB

**Tools → JLCeebs: Check Project with JLCPCB** (schematic or PCB) compiles the open
project and looks up every BOM line on JLCPCB. Fitted parts are grouped by LCSC number;
mechanical, graphical, net-tie and not-fitted (current variant) parts are left out.

* **Per line**: stock, part class, the quantity JLCPCB will buy (boards × parts + JLCPCB's
  attrition, at least its minimum order), unit price at that quantity, and cost. Problems are
  listed: no LCSC number, not in the JLCPCB library, out of stock, low stock (less than 10× the
  need), or an LCSC number whose MPN differs from the design's.
* **Totals** for the number of boards you enter (default 5): parts plus the loading fee per
  Extended part (default $3, editable), the price per board, and the same at JLCPCB's usual
  quantities so you can see where prices drop. Board fabrication, assembly labour and delivery
  are not estimated: **Open JLCPCB quote** opens JLCPCB's quote page and copies your board
  options (layers, thickness, finish, impedance control, delivery) and the assembly counts to
  the clipboard.

### Basic replacements

**Find Basic replacements** looks, for every resistor, ceramic capacitor, inductor and ferrite
bead line with a loading fee or a stock problem, for a Basic (or Preferred) part that is in
stock and is **the same or better on every point**:

* same category, same value and same package (a ferrite bead also the same test frequency);
* tolerance band inside the old one; operating temperature range covering the old one (a
  ceramic capacitor without a listed range uses its dielectric's EIA range, e.g. X7R −55…125 °C);
* resistors: power and voltage at least as high, temperature coefficient no worse, same type
  (thick film may become thin or metal film);
* ceramic capacitors: voltage at least as high, same or more stable dielectric (X5R → X7R is
  allowed, X7R → X5R is not);
* inductors and beads: current at least as high, DC resistance no higher, same shielding.

A rating JLCPCB does not list for either part blocks the replacement. The replacement must
also have plenty of stock: at least 10,000 (`MinReplacementStock`) and ten times the quantity
the order needs, so it is never itself flagged as low stock. Basic resistors and capacitors
usually have hundreds of thousands to millions in stock, so one below this is likely to run out
before the order is placed. Tick the replacements you
want and click **Replace**: a confirmation lists every part that will change with the
specifications side by side. On confirmation the new parts are added to your library (with all
the usual checks), then only the library link, parameters and footprint of the placed parts
change – symbols, pins and wiring stay. This is only done when the old and new parts come from
this plugin's library and are drawn from the same template with the same pins; every change is
read back and undone if anything differs. The sheets are left unsaved, so you can review them
and save, or close them without saving to undo. Run **Design → Update PCB** afterwards to apply
the new footprints.

### JLCPCB assembly files

**Export JLCPCB files…** writes `<project>_BOM_JLCPCB.csv` (Comment, Designator, Footprint,
LCSC, Quantity; long designator lists are split to stay within JLCPCB's 2048-byte line limit)
and `<project>_CPL_JLCPCB.csv` (Designator, Val, Package, Mid X, Mid Y, Rotation, Layer, in mm
from the board origin). Parts on footprints from this plugin's library keep EasyEDA's origin and
orientation, which JLCPCB's placement uses, so they need no correction. Every part that does
need checking in JLCPCB's placement preview is listed: parts on your own footprints (unless a
rotation rule covers them) and **all** bottom-side parts.

Rotation fixes for your own footprints go in `Documents\JLCeebs\jlc-rotations.csv`, in the
format of [kicad-jlcpcb-tools](https://github.com/Bouni/kicad-jlcpcb-tools):
`Pattern,Rotation[,Offset X,Offset Y]` – a regular expression on the footprint name, degrees
to add (counter-clockwise) and an optional offset in mm in the footprint's own axes. The longest
match wins; rules apply to top-side parts only. A file with an invalid line is rejected with
its line number.

## Symbol templates

The library contains one template symbol per kind of part:

| Template | Used for | Pin names to keep |
| --- | --- | --- |
| `_TEMPLATE_RES`, `_TEMPLATE_CAP`, `_TEMPLATE_IND`, `_TEMPLATE_FB` | resistors, non-polarized capacitors, inductors, ferrite beads | `1`, `2` |
| `_TEMPLATE_CAP_POL` | tantalum, aluminium and polymer capacitors | `+`, `-` |
| `_TEMPLATE_DIODE`, `_TEMPLATE_SCHOTTKY`, `_TEMPLATE_ZENER`, `_TEMPLATE_TVS`, `_TEMPLATE_LED` | single diodes, unidirectional TVS | `A`, `K` |
| `_TEMPLATE_NMOS`, `_TEMPLATE_PMOS` | single and dual enhancement MOSFETs | `G`, `D`, `S` |

Redraw a template however you like, but keep its pin *names*: they are how each pin is matched
to the right pad. Every part of that kind imported afterwards uses your symbol. To update parts
that are already in the library, run **Tools → JLCeebs: Apply Symbol Templates**. It
redraws every templated part, checks each one, and saves the library only if all of them pass.

### How pins are matched

Pins are matched by **name, never by position**. In an EasyEDA symbol each pin's number is the
footprint pad it connects to, and its name says what it is, so `A`/`K`, `+`/`-` and `G`/`D`/`S`
are read from it. For a polarized capacitor whose pins are not named, the `+` drawn on the
symbol must be clearly next to one pin; when pins are named, the drawn `+` must agree with them.

* **One pin, several pads** – a MOSFET drain on pads 5–8 plus the thermal pad becomes one `D`
  pin connected to pads `5,6,7,8,9` through the footprint model's pin map (as in Altium's Pin
  Mapping dialog).
* **Dual MOSFETs** become a two-part symbol (Q1A, Q1B), one channel per part, whether EasyEDA
  numbers the pins by channel (`G1`, `D1/D2`) or draws the part as two sub-symbols.
* **N or P channel** comes from the LCSC part data.

A part keeps its own EasyEDA symbol (and the report says why) whenever the template cannot be
used with certainty, for example:

* pins without a meaningful name, or two pins with the same role (dual and common-cathode
  diodes, bridge rectifiers, RGB LEDs);
* Kelvin-source MOSFETs, complementary N+P pairs, depletion-mode MOSFETs, or an unknown channel
  type;
* bidirectional TVS diodes, or a TVS whose direction is not stated;
* a polarized capacitor with no pin names and no unambiguous `+`, or a "non-polarized" capacitor
  whose symbol shows a polarity;
* any pin mapping that would put one pad on two different pins of the same part.

## Safety checks

A wrong pin-to-pad connection in a library part would short or open nets on every board that
uses it, with nothing pointing at the cause. So every part is **read back from Altium and
checked before it is saved**, and a part that does not match exactly is not added:

* **Same part everywhere** – the LCSC number you picked, the part details and the EasyEDA
  symbol/footprint must all be for the same part.
* **Symbol** – it must have exactly EasyEDA's pins, part by part. With a template, each template
  pin must connect to exactly the pads worked out above, through the pin map. A symbol with no
  pins, or whose pin numbers disagree with the numbers drawn next to them, is refused.
* **Pins and pads** – every symbol pin must have a footprint pad with exactly the same number;
  a pin that would connect to nothing on the PCB means the part is refused. (A pad with no pin,
  usually a thermal pad, is allowed and noted in the report.)
* **Footprint** – a footprint with a pad the plugin cannot draw exactly (an elliptical pad, a
  pad on a non-copper layer, or a polygon pad while polygon pads are off) is refused.
* **Polygon pads** (`PolygonPads` setting, off by default) – drawn as a round pad carrying the
  pad number, inside a copper area of EasyEDA's exact outline, with solder mask and paste
  openings of the same outline. A polygon pad is only drawn when its outline is a plain closed
  shape (at least three corners, not crossing itself) around its own centre, and its copper does
  not touch any pad with another number on the same side; otherwise the part is refused. The
  areas are read back corner by corner (within 2 µm) like the pads. Every new footprint is read back pad by pad (number and
  position) and removed again if anything is missing or misplaced. A footprint already in the
  library is reused only if its pads match this part's; otherwise the part gets its own
  footprint, `<name>_<LCSC>`.

## Settings

`Documents\JLCeebs\settings.json`:

| Setting | Meaning |
| --- | --- |
| `LibraryFolder`, `SchLibName`, `PcbLibName` | Where the libraries are (default `Documents\JLCeebs\JLCeebs.SchLib` / `.PcbLib`). |
| `UseSymbolTemplates` | `true` to use the templates, `false` to always keep EasyEDA's symbols. |
| `PlacementMode` | `Cursor` (part follows the cursor) or `Click` (click once to drop it). |
| `PolygonPads` | `true` to draw EasyEDA polygon pads (see Safety checks); `false` (default) refuses parts that have them. |
| `MinReplacementStock` | Least stock a Basic replacement must have (default 10,000; it also needs ten times the order quantity). |
| `SearchFilters` | The search window's filter choices, remembered between openings. |
| `ExtendedPartFee`, `DefaultBoards` | Project check: loading fee per Extended part (USD) and the board quantity it starts with. |
| `PlaceInSchematic`, `CloseDocumentsAfterAdding`, `WindowMaximized` | Remembered from the window. |

Import problems are logged to `import-errors.log` in the library folder. Downloaded EasyEDA
symbols and footprints are kept for a week in `cache\easyeda` there, and product photos for a
month in `cache\photos` (delete a folder to force fresh downloads); stock and prices are never
cached.

## Troubleshooting

* **"EasyEDA (or JLCPCB) is limiting requests"** – both sites refuse requests for about a minute
  after a burst. Wait a minute and click **Add** (or **Search**) again; parts already downloaded
  are kept. Adding up to about a dozen parts at a time avoids it.
* **A symbol shows doubled pins** – a part changed by an older version of Apply Symbol
  Templates can have two stacked sets of pins. Run **Apply Symbol Templates** again to redraw it.
* **A part was not added** – the report gives the reason; the details are in
  `import-errors.log`.

## Tests

`Tests/` holds unit tests of the pin matching, of the JLCPCB project check, replacement rules,
assembly files, BOM import and library search (with live JLCPCB data), and an independent
checker that reads a saved `.SchLib`/`.PcbLib` and compares every pin-to-pad connection with
EasyEDA's data. See [Tests/README.md](Tests/README.md).

## Credits

The JLCPCB file formats, the 2048-byte BOM line limit, the pad-centre placement point, the
low-stock rule and the rotation rule format follow
[kicad-jlcpcb-tools](https://github.com/Bouni/kicad-jlcpcb-tools) (MIT licence), which has been
used for many JLCPCB orders.

## Build

Requires the .NET 8 SDK and Altium Designer: run `.\Build.ps1`, which writes
`dist\JLCeebs-Setup.exe`.

---

*Original README below.*

# Motivations / Inspirations

Sourcing parts from JLCPCB can be a bit of a pain when you don't have the footprint, the symbol, or the model. 

If you're a user of KiCAD you're in luck as there's a nice project [easyeda2kicad.py](https://github.com/uPesy/easyeda2kicad.py) which will offline convert and pull models for you, and there's another script which integrates this script into KiCAD.

If you're an Altium user, you're stuck either running this script and importing via KiCAD import, or exporting the Altium files from EasyEDA and copying them manually into a footprint.

I used easyeda2kicad as a reference for this project as well as AtliumLibraryLoader script for reference on Altium APIs to manipulate adding parts to libraries

# Usage

Using the extension is pretty straight forward once it is installed, there will be a new Menu option `EasyEDA Loader` while a SchDoc is active, this will open a Modal Dialog which prompts the LCSC Part number e.g. "C2040". Tick which part you want to add after searching and press Add to Library

![Dialog](/Assets/Loader.PNG)

Hitting OK will automatically create `EasyEDA.pcblib` and `EasyEDA.schlib` if they don't already exist in `Documents/AltiumEE`, create the footprint, download the 3d model, create the symbol, add part info, map the footprint to the symbol, then place the component into the active schematic at the bottom left.

# Comparisons

Left EasyEDA, Right Altium after import

## Symbol

![Comparison of EasyEDA Symbol](/Assets/Compare-Symbol.png)

## Footprint

![Comparison of EasyEDA Footprint](/Assets/Compare-Footprint.png)

## 3D Model

![Comparison of EasyEDA 3D](/Assets/Compare-3D.png)

## Part Info

![Comparison of EasyEDA Part Info](/Assets/PartInfo-EEL.PNG)

# Building

You shouldn't need anything special to build, just .NET 4.8, Language v8.0, and probably assembly references to Altium's internal libraries.

The following Assembly references were made and can be found in

```
C:\Program Files\Altium\AD24\System
C:\Program Files\Altium\AD24\System\DotNet\DevExpress.Wpf
```

```
Altium.Controls
Altium.Controls.Skins
Altium.SDK
Altium.SDK.Interfaces
DevExpress.Data.v22.1
DevExpress.Mvvm.v22.1
DevExpress.Printing.v22.1.Core
DevExpress.Utils.v22.1
DevExpress.Xpf.Core.v22.1
DevExpress.Xpf.Grid.v22.1.Core
DevExpress.Xpf.Grid.v22.1
```

# Standalone

The standalone version is a simple WPF app that draws the primitives to a Canvas and was mainly used to validate without having to repeatedly re-launch Altium. Unfortunately doesn't load the step file, but will load the raw obj model, you can also use it to manually save the step or obj.

# Installation

There are two ways to install JLCeebs.

## Option 1: Install from a Release Archive (Recommended)

Download the latest release archive from the [Releases](https://github.com/your-org/EasyEDALoader/releases) page. The archive contains a ready-to-deploy `dist\` folder alongside `Deploy.ps1`.

1. Extract the archive to any location.
2. Open a PowerShell terminal in that directory.
3. Run the deploy script:

```powershell
.\Deploy.ps1
```

The script will:
- Automatically discover your Altium Designer installation (no hardcoded GUIDs).
- Copy plugin files into the correct `Extensions\JLCeebs` folder.
- Register the extension in `ExtensionsRegistry.xml`.
- Prompt if Altium Designer is currently running (use `-Force` to skip the prompt).

```powershell
.\Deploy.ps1 -Force      # Deploy even if Altium is running
.\Deploy.ps1 -SkipRegistry  # Copy files only, skip registry update
```

## Option 2: Build & Deploy from Source

If you have the source code, use the build script suite to build, package, and deploy in one step.

### Script Overview

| Script | Description |
|--------|-------------|
| `_Shared.ps1` | Shared helper functions (dot-sourced by other scripts, do not run directly) |
| `Build.ps1` | Builds the plugin (via MSBuild) and optionally the Standalone app (via dotnet) |
| `Package.ps1` | Stages built artifacts into `dist\`, excluding Altium SDK and DevExpress DLLs (provided at runtime) |
| `Deploy.ps1` | Copies `dist\` into the Altium Extensions folder and registers in `ExtensionsRegistry.xml` |
| `All.ps1` | Orchestrates Build, Package, and Deploy in sequence |

### Prerequisites

- Visual Studio 2022 or later with MSBuild (for plugin build)
- .NET SDK 6.0+ (for Standalone build, if using `-IncludeStandalone`)
- Altium Designer 24 installed on the target machine
- PowerShell 5.1+ (run as Administrator when deploying)

### Quick Start

```powershell
cd path\to\EasyEDALoader

# Build, package, and deploy in one command:
.\All.ps1

# Debug build:
.\All.ps1 -Configuration Debug

# Deploy even if Altium Designer is currently running:
.\All.ps1 -Force

# Also build the Standalone viewer app:
.\All.ps1 -IncludeStandalone
```

### Running Steps Individually

```powershell
# Step 1: Build the plugin (and optionally Standalone)
.\Build.ps1
.\Build.ps1 -Configuration Debug
.\Build.ps1 -IncludeStandalone

# Step 2: Stage files into dist\
.\Package.ps1
.\Package.ps1 -IncludeStandalone

# Step 3: Deploy into Altium Designer
.\Deploy.ps1
.\Deploy.ps1 -Force
.\Deploy.ps1 -SkipRegistry
```

### DLL Bundling Strategy

The build scripts follow the same deployment pattern as the AltiumMCP extension. Only third-party and polyfill DLLs that Altium Designer does **not** ship are bundled alongside the plugin:

**Bundled with the plugin:**
| DLL | Purpose |
|-----|---------|
| `JLCeebs.dll` | The plugin |
| `JLCeebs.Ins` | Server manifest |
| `JLCeebs.rcs` | Menu resources |
| `JLCeebs.dll.config` | Assembly binding redirects |
| `Microsoft.Bcl.AsyncInterfaces.dll` | Async/await polyfill |
| `Newtonsoft.Json.dll` | JSON serialization |
| `System.Buffers.dll` | Span\<T\> / Memory\<T\> |
| `System.IO.Pipelines.dll` | Stream pipe processing |
| `System.Memory.dll` | Memory\<T\> support |
| `System.Numerics.Vectors.dll` | SIMD Vector\<T\> |
| `System.Runtime.CompilerServices.Unsafe.dll` | Unsafe ref operations |
| `System.Threading.Tasks.Extensions.dll` | ValueTask support |
| `System.ValueTuple.dll` | ValueTuple support |

**NOT bundled (provided by Altium Designer at runtime):**
`Altium.SDK.dll`, `Altium.SDK.Interfaces.dll`, `Altium.Controls.dll`, `Altium.Controls.Skins.dll`, and all `DevExpress.*.dll` (v22.1).

## Known Issues
The 3D model is not places *quite* right, something is still different from the reported translation and the actual. See [EeFootprint3dModel](/JLCeebs/FootprintShapes/EeFootprint3dModel.cs) for more information and how and where it retrieves model info from.
