# Changelog

## 1.0.4

* Right-drag orbit in the studio no longer stalls when another mod holds the cursor still while the right button is down (WasdEditorCameraContinued does this on Windows). The view turns at the same speed with or without such a mod
* In fullscreen, choosing an image opens the studio's own image browser instead of the Windows file dialog, which could minimise the game behind it and leave it unable to come back. In windowed mode the Windows dialog is used as before

## 1.0.3

* Other mods can add a button beside **Choose image...** and hand a picture to the studio, which you then click onto the aircraft. The picture is saved with the livery, so the other mod is not needed afterwards. For mod authors: [MODDING](MODDING.md)
* **Repeat:** select a placed image, text or shape, press "Drag out a row" in Properties and drag on the aircraft from the object to where the row should end. The copies appear as you drag, exactly where they will stay; Count objects fill that length evenly, follow the surface and carry across part joints, each with its mirrored partner. The row then has one box and acts as one: drag inside the box to move it, drag a corner to scale it, drag the green handle above it to turn it, restyle it in Properties, change Count or Rows to refill it, or press "Split the row" to free them. A row of airliner windows takes one placement and one drag
* Fixed soft-edged paint (a brush below 100 % hardness, gradients) looking washed out, dark or shiny in flight with the Deferred renderer installed. The solid part of such paint is now lit like all other paint; only the faded edge is blended

## 1.0.2

* Fitting a livery to another aircraft is now two steps: one box moves and resizes the whole livery on every side, then each marking is placed in turn
* Pins: pull single spots of a fitted livery into place, with a live preview, a reach setting and a mirrored pin on the other side
* Paint is stored on the craft's root part instead of an extra part, so players without Livery Studio can load a painted craft (unpainted) instead of getting an error. Crafts and saves from 1.0.1 convert when opened
* In flight, paint stays on separated stages, undocked vessels and the pieces left after the root part is destroyed
* Paint survives re-rooting the craft in the editor
* Paint-area masks now also cut paint from a loaded livery
* Placed text, images and shapes land only on the surface you see, so a marking on one fin no longer shows on the inner face of the other. "Paint covered surfaces" in Properties paints those hidden faces too. Liveries from earlier versions apply as before
* Check paint also shows how many paint pieces Apply will make
* Part recolour: an "All" channel recolours every section in one pass, Material on Plain keeps each part's own shine, and the status line says how many parts were recoloured. A click recolours any part that has a recolour configuration, including masked parts and landing gear; when nothing can be recoloured a message box says why
* Flow camouflage breaks long fuselages into patches instead of a few large blocks
* Canopy masks keep working on parts repainted with Reforged Materials
* A livery file that fails to load is no longer saved over, and one unreadable piece no longer drops the rest
* Faster and lighter in the studio and in flight
* Note: 1.0.1 cannot read paint saved by 1.0.2. Keep a copy before going back

## 1.0.1

* Masks are listed in the Layers panel, so you can see, highlight and remove each one: the automatic canopy glass, your own mask, and masked surfaces
* Canopy glass and frames on stock cockpits start masked; modded cockpits are masked by hand
* Polygon mask: click points around an area, with straight or smooth edges, to mask exactly what you outline
* Paint follows the mask on canopy glass
* Shading option for the Wand and Fill, to select smooth gradients such as shaded glass
* File menu: open a livery from a file, and import or export livery ZIPs
* Modern file dialog on Windows; double-click opens a livery in the explorer; redesigned image browser
* Flow camouflage replaces Patches (Patches liveries still load); camouflage Reset button; new Splinter default
* Big brushes stay smooth, and paint reaches fin faces hidden behind a twin fin
* Paint no longer flickers through the hull
* Applied paint covers parts that sit just off the surface, such as canard roots, instead of leaving grey slivers
* The preview no longer shows stray edges on B9 procedural wings
* Material options appear only when Textures Unlimited and TURD are installed

## 1.0.0

First public release.

* Paint aircraft and rockets in the SPH and VAB: brush, eraser, lines, shapes, fills, gradients and masking, with mirror and radial symmetry
* Pictures, text and shapes as editable objects, with an included library of markings and your own images and fonts
* Whole-craft camouflage: Patches, Splinter, Digital and Aggressor
* Paint layers, saved liveries, autosave, fitting to other craft, and ZIP export and import
* Paint is stored in the craft file and works with Luna Multiplayer
