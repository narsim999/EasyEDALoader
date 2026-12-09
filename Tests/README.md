# Tests

These check the one thing that must never go wrong: that every schematic pin connects to the
footprint pad EasyEDA says it should.

## PinTests

Unit tests of the pin matching (`PinAssigner`, `PinAssignment`, `SymbolParts`) with real EasyEDA
pin data and deliberately unsafe cases (lines starting `SAFETY` must end in `FALLBACK` or
`REFUSED`).

    dotnet run --project Tests/PinTests

It also checks that a symbol pin without a footprint pad of exactly the same number is caught.

## JlcTests

Unit tests that run without Altium: polygon pad geometry (`PolygonPads`, with the live EasyEDA
footprint of C49353146 in `Data/easyeda_polygon_pads.json`, a dual MOSFET whose two drain pads
are polygons, plus deliberately broken outlines), and the JLCPCB features: part replacements (`PassiveSwap`),
the project check and price breaks (`ProjectCheck`), the BOM and pick-and-place files
(`AssemblyFiles`), BOM import from CSV/TSV/XLSX (`BomFile`) and the My Library search
(`LibraryCatalog`). `Data/jlc_passives.json` is a live JLCPCB parts-library response (resistors,
MLCCs, ferrite beads and power inductors, Basic and Extended), trimmed to the fields the plugin
reads. The run prints `N passed, 0 failed` and exits non-zero on any failure.

    dotnet run --project Tests/JlcTests

## LibraryCheck

An independent check of a finished library. It reads the saved `.SchLib` and `.PcbLib` files
directly (not through Altium or the plugin), works out which pad each pin really connects to
(pin designators plus the footprint model's pin map) and compares that with EasyEDA's own data
for each part.

    pip install olefile
    python3 Tests/LibraryCheck/verify.py EasyEDAPlus.SchLib EasyEDAPlus.PcbLib \
        Tests/LibraryCheck/ee_part1.json Tests/LibraryCheck/ee_compact.json

`ee_*.json` hold EasyEDA's pin numbers, pin names and footprint pads for the test parts.
