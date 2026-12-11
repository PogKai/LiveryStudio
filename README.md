<div align="center">

[![Support me on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20my%20mods-ff5e5b?style=for-the-badge&logo=kofi&logoColor=white)](https://ko-fi.com/pogkai)

<img src="docs/images/banner.jpg" alt="Livery Studio — a Martini-liveried aircraft in the 3D painting viewport" width="100%">

<br>

[![Release](https://img.shields.io/github/v/release/PogKai/LiveryStudio?style=flat-square&label=release&color=2b7bb9)](https://github.com/PogKai/LiveryStudio/releases/latest)
[![KSP](https://img.shields.io/badge/KSP-1.12.x-4c9a4c?style=flat-square)](#install)
[![License](https://img.shields.io/badge/license-CC%20BY--NC--SA%204.0-lightgrey?style=flat-square)](license.md)

**[Download](https://github.com/PogKai/LiveryStudio/releases/latest)**
&nbsp;·&nbsp; [Changelog](CHANGELOG.md)

</div>

<br>

## What it does

Paint your aircraft and rockets directly in the editor. Brush onto the craft itself, drop markings and lettering where you want them, lay camouflage over the whole airframe, then apply: the paint is saved inside the craft file.

| | |
|---|---|
| **Paint on the craft** | Brush, eraser, lines, shapes, fills and gradients on a 3D view of your craft, with mirror symmetry, radial symmetry for rockets and undo |
| **Markings and lettering** | Place pictures, text and shapes, then move, resize, rotate, crop and tint them. Roundels, flags, tail art, jaws, stripes and warning stencils are included, and you can load your own images and fonts |
| **Masking** | Keep paint off canopies, intakes and anything else with the Wand, Brush or Polygon mask. Stock canopy glass starts masked, and each mask shows in the Layers panel |
| **Camouflage** | Flow, Splinter, Digital or Aggressor across the whole craft in two to four colours |
| **Layers and liveries** | Paint layers, saved liveries, autosave, fitting a livery to a different craft, and ZIP export and import |
| **Travels with the craft** | The painted pictures are stored in the `.craft` file, so sharing the craft shares the paint |

<br>

![Brush controls and layers around a splinter-painted aircraft in the 3D painting studio](docs/images/studio.jpg)

<br>

## Install

1. Download the zip from the [latest release](https://github.com/PogKai/LiveryStudio/releases/latest)
2. Close KSP and copy the `LiveryStudio` folder (inside the zip's `GameData`) into your KSP `GameData/`
3. Open a craft in the SPH or VAB and click the Livery Studio button on the toolbar

KSP 1.12.x · no dependencies · to upgrade, copy the new folder over the old one; your liveries stay in `GameData/LiveryStudio/PluginData` · to remove, copy your liveries out, then delete the folder.

<br>

## Using it

1. **Pick a tool** on the left. The bar above the craft holds its settings. Right-drag turns the view, middle-drag moves it, the wheel zooms and **F** frames the craft
2. **Paint or place.** Hover over any button to see what it does and its key; **F1** lists the shortcuts
3. **File > Save livery** keeps your editable work
4. **Apply to craft** puts the paint on the craft. Then **save the craft** in the editor

**Check paint** shows where paint would be lost on Apply and how many paint pieces it makes, and **Craft > Undo last apply** restores the craft from before.

**Camouflage:** choose the fill tool, then **Camo**. Pick a style, colours, size and density, and press **Apply to the whole craft**. It goes on its own layer under your other paint; the underside of an aircraft is left unpainted. In Splinter you can click single shapes to move, turn, resize, recolour or delete them.

<br>

![Aggressor camouflage options in the 3D painting studio](docs/images/camouflage.jpg)

<br>

## Sharing

* **A painted craft:** send the `.craft` file by itself. Whoever opens it needs Livery Studio, but not your livery or your original pictures
* **An editable livery:** use **File > Export livery to ZIP...**; the other player uses **File > Import livery ZIP...**. The ZIP can include the fonts it needs
* **Luna Multiplayer:** players without Livery Studio see painted craft unpainted, and a shared vessel loses its paint once such a player flies it. Crafts and saves from 1.0.1 or older still carry the part `liverystudio-paint`: open them once with 1.0.2 to convert them, or allow that part on the server. LMP 0.29.2 does not sync craft over 10,240,000 bytes; Livery Studio warns when a painted craft gets close
* **Going back to 1.0.1:** 1.0.1 cannot read paint saved by 1.0.2. Opening such a craft or save in 1.0.1 shows it unpainted, and saving it there removes the paint. Keep a copy before downgrading.

<br>

## Known limits

* With **Mirror** on, the other side of a picture is a true mirror image, so lettering reads backwards there. Turn **Mirror picture** off to have both sides read the same way. Text objects always read correctly
* Paint is projected from four directions. Where something on the far side lines up behind a surface (a wingtip fin behind the rear fuselage, for example), the two share paint and the nearer one can show a cut-out
* **Fit to this aircraft** places markings approximately. **Craft > Adjust fit** lists the markings to check and can line them up; check edges too. After a fit, camouflage can leave gaps: press **Rebuild** on the Camo card
* **Mirror** does not apply to camouflage shape edits, and Splinter shapes can look like upright bands on the sides of a fuselage
* Thin lines at a joint between parts are the gap between the parts
* Several detailed painted aircraft flying together can add stutter on a heavily modded install

<br>

## Good to know

* Tested on Windows with KSP 1.12.5. The Linux and macOS shader bundles are built but untested
* **Choose image...**, ZIP import and font import open your system's file dialog (Windows, macOS, or Linux with `zenity` or `kdialog`), or the built-in browser where none is available. **Library...** opens the included stamps
* **Repeat:** select a placed image, text or shape, press **Drag out a row** in Properties and drag on the aircraft. The copies fill the drag evenly and the row then moves, scales and turns as one box
* Mods that make pictures can add their own button beside **Choose image...**. Such a button and the window it opens belong to that mod; Livery Studio only receives the picture. Mod authors: see [MODDING](MODDING.md)
* Optional: with **Textures Unlimited** and **TURD** installed, fills can also recolour parts and paint can use materials
* A craft's paint is held by one added part, however much of it there is

<br>

## License

[CC BY-NC-SA 4.0](license.md): free to use and share, never to sell. You can:

| | |
|---|---|
| **Use it** | In your own game, videos, streams and screenshots |
| **Change it** | Fork it, modify it, fix it, build on it |
| **Share it** | Redistribute it, or bundle it in a free modpack |
| **Reuse the code** | Put any part of it in your own free mods and projects |

As long as you:

* **Credit PogKai** and link back to this repository
* **Don't sell it**, or anything built from it, or put it behind a paywall
* **Use the same license** for anything you share that's built from it

Third-party artwork and the bundled font keep their own terms.

<br>

## Credits

* Every included picture is listed with its creator, source and licence in [ARTWORK-CREDITS](GameData/LiveryStudio/PluginData/Stamps/ARTWORK-CREDITS.md). The tail art mascots are AI-assisted artwork made with OpenAI
* Black Ops One by Sorkin Type, SIL Open Font License 1.1
* Roundels and flags depict national symbols, whose use may be restricted in some places. This project is not affiliated with or endorsed by any military, government or aircraft manufacturer

<br>

## Building from source

`.\source\package.ps1 -Version 1.0.3 -KSP "<your KSP folder>"` builds the plugin and the release zip into `dist/`. The shader bundles in `GameData/LiveryStudio/Shaders/` are included ready to use; their source is in `source/Shaders/` and targets Unity 2019.4.18f1 (KSP 1.12).

<br>

## Free, always

Every version of this mod is free. I have never charged for it and never will. If you paid for it anywhere, that money didn't go to me. Get it from the [official releases](https://github.com/PogKai/LiveryStudio/releases).

<br>

<div align="center">

CC BY-NC-SA 4.0 · by PogKai

</div>
