using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // The studio window: top bar and menus, tool options, tool strip, aircraft view, status bar, dialogs and keys.
    public sealed partial class Paint3D
    {
        Widgets ui; StudioLayout layout; bool colourOpen = true, materialOpen; string guiError = ""; int guiFailures;

        sealed class MenuItem
        {
            public string Label, Shortcut = ""; public Action Action; public bool Enabled = true, Checked, Separator, Slider;
            public static MenuItem Line { get { return new MenuItem { Separator = true }; } }
        }
        static MenuItem Item(string label, Action action, string shortcut = "", bool enabled = true, bool isChecked = false) { return new MenuItem { Label = label, Action = action, Shortcut = shortcut, Enabled = enabled, Checked = isChecked }; }

        string menu; Rect popup; float menuX;
        static readonly string[] MenuNames = { "File", "Edit", "View", "Craft", "Help" };

        sealed class Choice { public string Label; public Action Action; public Rgba? Colour; public Choice(string label, Action action, Rgba? colour = null) { Label = label; Action = action; Colour = colour; } }
        sealed class Dialog { public string Title, Message, Input; public Choice[] Choices; public Action<string> Entered; public int Limit = 64; }
        Dialog dialog; bool filesOpen, helpOpen; int guidePage = -1;
        bool ModalOpen { get { return dialog != null || filesOpen || explorerOpen || exportPath != null || helpOpen || guidePage >= 0; } }

        void Ask(string heading, string message, params Choice[] choices) { menu = null; dialog = new Dialog { Title = heading, Message = message, Choices = choices }; }
        void RecolourNotice(string message) { Ask("Part recolour changed nothing", message, new Choice("OK", null, Theme.Accent)); }
        void AskText(string heading, string message, string initial, Action<string> entered) { menu = null; dialog = new Dialog { Title = heading, Message = message, Input = initial, Entered = entered }; }

        static bool MouseHeld { get { return Input.GetMouseButton(0); } }

        // ---------- frame ----------
        bool focusStale = true;
        void OnGUI()
        {
            if (!ready || !visible || cam == null) return;
            if (ui == null) ui = new Widgets();
            // a field focused before opening would swallow every shortcut until the first click
            if (focusStale) { GUIUtility.keyboardControl = 0; focusStale = false; }
            Event e = Event.current; var savedMatrix = GUI.matrix; int savedDepth = GUI.depth;
            bool release = e.rawType == EventType.MouseUp;
            try
            {
                layout = StudioLayout.Make(Screen.width, Screen.height, uiSize, colourOpen, materialOpen, MaterialShaders);
                GUI.depth = -200; GUI.matrix = Matrix4x4.Scale(new Vector3(layout.Scale, layout.Scale, 1));
                ui.Offset = Vector2.zero; ui.PixelScale = layout.Scale; ui.TopMouse = e.mousePosition; ui.PopupOpen = menu != null || fontsOpen || shapesOpen || symmetryOpen; ui.Popup = menu != null ? popup : symmetryOpen ? SymmetryPanelRect() : shapesOpen ? ShapePickerRect() : FontPopupRect(); ui.Modal = ModalOpen || BusyJob.Active; ui.Overlay = false; ui.Unclip();
                if (e.type == EventType.MouseDown)
                {
                    GUIUtility.keyboardControl = 0;
                    CloseRename(e.mousePosition); ui.PointerDown(e.mousePosition);
                    bool onMenuBar = e.mousePosition.y < StudioLayout.TopBar;
                    // A left click outside closes an open panel. Right and middle drags still turn and pan, leaving the panel up.
                    if (ui.PopupOpen && !ui.Popup.Contains(e.mousePosition) && !ModalOpen)
                    {
                        if (e.button != 0) menu = null;
                        else { fontsOpen = false; shapesOpen = false; symmetryOpen = false; if (!onMenuBar) { menu = null; e.Use(); } }
                    }
                }
                HandleKeys(e);
                if (e.type == EventType.ScrollWheel && (e.control || e.alt || e.command) && !BusyJob.Active)
                {
                    // some mice send several events a notch
                    if (e.delta.y != 0 && Time.realtimeSinceStartup - uiWheelAt > .07f) { uiWheelAt = Time.realtimeSinceStartup; StepUiSize(e.delta.y > 0 ? -1 : 1); }
                    e.Use();
                }
                Widgets.Fill(new Rect(0, 0, layout.Width, layout.Height), Theme.Window);
                DrawView(e);
                DrawSidePanels();
                DrawToolStrip();
                DrawOptionsBar();
                DrawTopBar();
                DrawStatusBar();
                ui.Overlay = true;
                if (!ModalOpen) { DrawMenuPopup(); DrawFontPopup(); DrawShapePicker(); DrawSymmetryPanel(); }
                if (dialog != null) DrawDialog(); else if (filesOpen) DrawFileDialog(); else if (exportPath != null) DrawExport(); else if (explorerOpen) DrawExplorer(); else if (helpOpen) DrawHelp(); else if (guidePage >= 0) DrawGuide();
                ui.Overlay = false;
                ui.DrawTooltip(layout.Width, layout.Height);
                // Nothing under the studio may react to what is left of this event.
                if (e.isMouse || e.type == EventType.ScrollWheel) e.Use();
                if (e.type == EventType.Repaint) { guiFailures = 0; ui.EndFrame(); }
            }
            catch (ExitGUIException) { throw; }
            catch (Exception ex)
            {
                if (guiError != ex.Message) { guiError = ex.Message; Debug.LogError("[Studio] interface error: " + ex); }
                status = "Interface error (details in KSP.log): " + ex.Message;
                if (++guiFailures > 90) GiveUp(ex.Message);
            }
            finally
            {
                if (release && ui != null) { ui.ActiveDrag = null; gestureOpen = false; }
                GUI.matrix = savedMatrix; GUI.depth = savedDepth;
            }
        }

        void GiveUp(string reason)
        {
            try { Commit(); } catch (Exception e) { Debug.LogError("[Studio] keeping work failed: " + e); }
            if (LiveryPainter.Instance != null) LiveryPainter.Instance.Notify("Livery Studio closed after an interface error: " + reason);
            Shut();
        }

        // ---------- keys ----------
        void HandleKeys(Event e)
        {
            if (e.type != EventType.KeyDown || e.keyCode == KeyCode.None) return;
            if (ui.Editing || BusyJob.Active) return;
            if (GUIUtility.keyboardControl != 0) { if (e.keyCode == KeyCode.Escape) { GUIUtility.keyboardControl = 0; e.Use(); } return; }
            var command = Shortcuts.Find(e.keyCode.ToString(), e.control || e.command, e.shift);
            if (command == Command.None) return;
            if (ModalOpen)
            {
                if (command != Command.Cancel) return;
                if (dialog != null) dialog = null;
                else if (filesOpen) filesOpen = false;
                else if (exportPath != null) CloseExport();
                else if (explorerOpen) CloseExplorer();
                else { helpOpen = false; guidePage = -1; }
                e.Use();
                return;
            }
            Run(command, e.shift); e.Use();
        }
        void Run(Command command, bool shift)
        {
            switch (command)
            {
                case Command.Move: SetTool(Tool.Select); break; case Command.Brush: SetTool(Tool.Brush); break; case Command.Eraser: SetTool(Tool.Eraser); break;
                case Command.Fill: SetTool(IsFillTool(tool) && tool != Tool.Gradient ? tool : lastFill); break; case Command.Gradient: SetTool(Tool.Gradient); break;
                case Command.Eyedropper: SetTool(Tool.Picker); break; case Command.Shape: SetTool(Tool.Shape); break; case Command.FreeShape: SetTool(Tool.FreeShape); break;
                case Command.Confirm: if (xf != null) EndSheetTransform(true); else if (chainActive) EndChain(); else if (PolygonDrawing) PolyConfirm(); else if (freePoints.Count > 0) FinishFree(); else if (PointMode) { LeavePointMode(); status = "Corners saved."; } else cropMode = false; break; case Command.Line: SetTool(Tool.Line); break;
                case Command.Text: SetTool(Tool.Text); break; case Command.Image: SetTool(Tool.Image); break; case Command.Stamp: SetTool(Tool.Stamp); break; case Command.Mask: SetTool(Tool.Protect); break;
                case Command.SwapColours: SwapColours(); break;
                case Command.SymmetryNext: CycleSymmetry(1); break; case Command.SymmetryPrevious: CycleSymmetry(-1); break;
                case Command.SizeDown: if (Sectioning) StepSection(-1); else size = Mathf.Max(.02f, size / 1.2f); break; case Command.SizeUp: if (Sectioning) StepSection(1); else size = Mathf.Min(1.5f, size * 1.2f); break;
                case Command.Undo: if (xf != null) EndSheetTransform(false); else if (PolygonDrawing) RemovePolyPoint(-1); else if (freePoints.Count > 0) RemoveFreePoint(); else if (!CancelDrag()) Undo(); break; case Command.Redo: EndSheetTransform(true); Redo(); break;
                case Command.Copy: CopyObject(); break; case Command.Cut: CutObject(); break; case Command.Paste: PasteAtPointer(Event.current.mousePosition); break; case Command.Duplicate: if (selected != null) { DuplicateObject(selected); Touch(); } break;
                case Command.Delete: if (PolygonDrawing) RemovePolyPoint(polyPicked); else if (freePoints.Count > 0) RemoveFreePoint(); else if (PointMode) RemoveCorner(vertexPicked); else if (selected != null) { DeleteObject(selected); Touch(); } break;
                case Command.NudgeLeft: Nudge(shift ? -.1f : -.01f, 0); break; case Command.NudgeRight: Nudge(shift ? .1f : .01f, 0); break;
                case Command.NudgeUp: Nudge(0, shift ? .1f : .01f); break; case Command.NudgeDown: Nudge(0, shift ? -.1f : -.01f); break;
                case Command.Cancel: if (repeatArmed || repeatDrag) { RepeatCancel(); status = "Repeat cancelled."; } else if (pasteOnClick) { pasteOnClick = false; status = "Paste cancelled."; } else if (xf != null) EndSheetTransform(false); else if (!CancelDrag()) { if (PolygonDrawing) CancelPoly(); else if (menu != null || fontsOpen || shapesOpen || symmetryOpen) { menu = null; fontsOpen = shapesOpen = symmetryOpen = false; } else if (cropMode) cropMode = false; else if (chainActive) EndChain(); else if (PointMode) LeavePointMode(); else { selected = null; group = null; } } break;
                case Command.Open: OpenExplorer(); break; case Command.Save: Save(); break; case Command.SaveAs: AskSaveAs(SaveNow); break;
                case Command.Crop: if (selected == null) { status = "Select an object to crop it."; break; } if (tool != Tool.Select) SetTool(Tool.Select); cropMode = !cropMode; break;
                case Command.Frame: FrameCraft(); break;
                case Command.ViewTop: ShowSide(0); break; case Command.ViewSide: ShowSide(2); break; case Command.ViewLeft: ShowSide(3); break; case Command.ViewThreeQuarter: ShowThreeQuarter(); break; case Command.ViewUnder: ShowSide(1); break;
                case Command.Help: helpOpen = true; break;
                case Command.UiLarger: StepUiSize(1); break; case Command.UiSmaller: StepUiSize(-1); break; case Command.UiReset: SetUiSize(1); break;
            }
        }
        void Look(float newYaw, float newPitch) { yaw = newYaw; pitch = newPitch; }

        // Auto finds the setting from the surface under the pointer. Moving the slider takes over by hand.
        float DetailControls(float x, float y)
        {
            if (ui.Button(new Rect(x, y, 52, 28), "Auto", "Pick the clearest section under the pointer. [ and ] (or Shift+wheel) step to smaller and larger ones.", fillAuto)) { fillAuto = !fillAuto; sectionStep = 0; }
            x += 58;
            float before = fillDetail;
            if (ui.Number("fillDetail", new Rect(x, y + 2, 210, 24), "Detail", ref fillDetail, new Widgets.Range(0, 1, " %", "0", 100), 48) && Mathf.Abs(fillDetail - before) > .0005f) fillAuto = false;
            x += 222;
            if (ui.Button(new Rect(x, y, 74, 28), "Shading", "Follow smooth shading such as canopy glass: each step compares with its neighbour, not with the clicked colour", fillShading)) fillShading = !fillShading;
            return x + 80;
        }

        Tool lastFill = Tool.Fill;
        static bool IsFillTool(Tool t) { return t == Tool.Fill || t == Tool.FillPart || t == Tool.FillAll || t == Tool.Gradient || t == Tool.Band || t == Tool.Camo; }
        void SetTool(Tool next)
        {
            pasteOnClick = false; repeatArmed = repeatDrag = false;
            if (next == tool) return;
            FinishDrag(); EndPins(); chainActive = false; if (next != Tool.Select) EndSheetTransform(true); group = null; CancelFree(); CancelPoly(); LeavePointMode(); if (ui != null) ui.CancelEdit(); renaming = null; renamingSheet = null; tool = next; fontsOpen = false; shapesOpen = false; colourTarget = ColourTarget.Paint; if (next != Tool.Select) cropMode = false;
            if (IsFillTool(next) && next != Tool.Gradient && next != Tool.Band && next != Tool.Camo) lastFill = next;
            if (next == Tool.Image || next == Tool.Text || next == Tool.Shape || next == Tool.FreeShape) selected = null; // the panels then show settings for the next one placed
        }
        void SwapColours() { var t = color; SetColour(color2); color2 = t; }

        // ---------- aircraft view ----------
        void DrawView(Event e)
        {
            Rect view = Widgets.R(layout.View);
            if (rt != null) GUI.DrawTexture(view, rt, ScaleMode.StretchToFill, false);
            var pointer = e.mousePosition;
            bool overView = ui.Over(view);
            if (e.type == EventType.Repaint)
            {
                fillPointer = (tool == Tool.Fill || WandActive) && !ModalOpen && !ui.PopupOpen && overView
                    ? new Vector2((pointer.x - view.x) / view.width, 1 - (pointer.y - view.y) / view.height) : (Vector2?)null;
            }
            DrawSymmetryGuides(view); DrawPlacementGhosts(view, pointer, overView);
            if (overView) DrawFootprint(view, pointer);
            DrawFindings(view); DrawFitBox(view); DrawPins(view); DrawFitPanel(view); DrawCamoPanel(view); DrawSelection(view); DrawToolOverlays(view); DrawFreeOverlay(view); DrawPolyOverlay(view); DrawPointOverlay(view); DrawGroupBox(view); DrawSheetBox(view);

            DrawSymmetryChip();
            // view buttons first, so they take their clicks before the view does
            bool rocketViews = RocketLayout;
            float x = view.xMax - (rocketViews ? 458 : 330), y = view.y + 10;
            var names = rocketViews ? new[] { "Front", "Left", "Right", "3/4", "Back" } : new[] { "Top", "Left", "Right", "3/4", "Under" }; var commands = new[] { Command.ViewTop, Command.ViewLeft, Command.ViewSide, Command.ViewThreeQuarter, Command.ViewUnder };
            for (int i = 0; i < names.Length; i++) { if (ui.Button(new Rect(x, y, 54, 26), names[i], Shortcuts.Tip(names[i] + " view", commands[i]), false, true, Theme.Bar)) Run(commands[i], false); x += 58; }
            if (rocketViews)
            {
                if (ui.Button(new Rect(x, y, 54, 26), "Nose", "Look down on the nose", false, true, Theme.Bar)) ShowEnd(true); x += 58;
                if (ui.Button(new Rect(x, y, 66, 26), "Engines", "Look up at the engines", false, true, Theme.Bar)) ShowEnd(false); x += 70;
            }
            if (ui.IconButton(new Rect(x, y, 26, 26), Icon.Frame, Shortcuts.Tip("Frame the aircraft", Command.Frame))) FrameCraft();
            if (!ModalOpen) HandleViewport(e, view);
        }

        // ---------- top bar and menus ----------
        void DrawTopBar()
        {
            var r = Widgets.R(layout.Top); Widgets.Fill(r, Theme.Bar);
            Widgets.Label(new Rect(14, 0, 110, r.height), "Livery Studio", Theme.Text, 14, true);
            float x = 128;
            foreach (var name in MenuNames)
            {
                var item = new Rect(x - 8, 4, 52, r.height - 8);
                ui.Overlay = true; // the menu titles stay usable while a menu is open
                bool over = !ModalOpen && ui.Over(item);
                if (menu == name || over) Widgets.Fill(item, Theme.Hover);
                Widgets.Label(item, name, Theme.Text, 13, false, TextAnchor.MiddleCenter);
                                if (!ModalOpen && (ui.Clicked(item) || (over && menu != null && menu != name && Array.IndexOf(MenuNames, menu) >= 0))) { if (menu == name && Event.current.type == EventType.Used) menu = null; else OpenMenu(name, x - 8); }
                ui.Overlay = false;
                x += 54;
            }
            if (ui.Button(new Rect(x, 6, 64, 26), "Undo", Shortcuts.Tip("Undo", Command.Undo), false, undo.Count > 0)) Run(Command.Undo, false);
            if (ui.Button(new Rect(x + 70, 6, 64, 26), "Redo", "Redo  (Ctrl+Y / Ctrl+Shift+Z)", false, redo.Count > 0)) Run(Command.Redo, false);
            x += 134;
            var painter = LiveryPainter.Instance;
            if (ui.Button(new Rect(layout.Width - 426, 6, 110, 26), "Check paint", "Show where paint will be lost on Apply, how many paint pieces it makes and how big the craft file gets", findings != null)) RunPaintCheck();
            float nameRight = layout.Width - 450;
            float nameX = Mathf.Max(x + 20, Mathf.Min(layout.Width / 2 - 150, nameRight - 300));
            float nameWidth = Mathf.Clamp(nameRight - nameX, 0, 300);
            var nameRect = new Rect(nameX, 7, nameWidth, 24);
            string title = nameWidth > 0 ? ui.TextBox("liveryName", nameRect, painter.Title, 64) : painter.Title;
            if (title != painter.Title) { painter.Title = title; Touch(); }
            ui.Hint(nameRect, "Livery name, used when saving and applying");
            if (unsaved) { Widgets.Fill(new Rect(nameRect.xMax + 8, 16, 7, 7), Theme.Handle); ui.Hint(new Rect(nameRect.xMax + 4, 8, 16, 22), "Unsaved changes"); }
            if (ui.Button(new Rect(layout.Width - 190, 6, 138, 26), "Apply to craft", "Save the livery and put it on this craft", false, true, Theme.Accent)) ApplyToCraft();
            if (ui.IconButton(new Rect(layout.Width - 38, 6, 26, 26), Icon.Close, "Close the studio")) RequestClose();
        }

        void OpenMenu(string name, float x, float y = StudioLayout.TopBar - 2) { menu = name; menuX = x; menuY = y; fontsOpen = false; shapesOpen = false; popup = MenuRect(MenuItems(name)); }
        float menuY;
        float menuShortcuts;
        Rect MenuRect(List<MenuItem> items)
        {
            float h = 8, label = 0, key = 0;
            foreach (var i in items)
            {
                h += i.Separator ? 9 : 26; if (i.Separator || i.Slider) continue;
                label = Mathf.Max(label, Widgets.TextWidth(i.Label, 13)); if (!string.IsNullOrEmpty(i.Shortcut)) key = Mathf.Max(key, Widgets.TextWidth(i.Shortcut, 12));
            }
            menuShortcuts = key > 0 ? key + 8 : 0;
            float width = Mathf.Min(Mathf.Max(300, label + menuShortcuts + 66), layout.Width - 8);
            return new Rect(Mathf.Max(4, Mathf.Min(menuX, layout.Width - width - 4)), menuY, width, Mathf.Min(h, layout.Height - 60));
        }

        List<MenuItem> MenuItems(string name)
        {
            var painter = LiveryPainter.Instance; var items = new List<MenuItem>();
            if (name == SourcesMenu) { for (int i = sourcesInline; i < StudioApi.Sources.Count; i++) { var s = StudioApi.Sources[i]; items.Add(Item(s.Label, () => OpenSource(s))); } return items; }
            if (name == "File")
            {
                items.Add(Item("New livery", () => SwitchLivery(p => NewSteps(p))));
                items.Add(Item("Open livery...", () => OpenExplorer(), Shortcuts.For(Command.Open)));
                items.Add(Item("Open livery from file...", () => OpenArchivePicker(true)));
                items.Add(Item("Open and fit to this aircraft...", () => OpenExplorer(true)));
                items.Add(Item("Edit this craft's livery", () => SwitchLivery(p => p.LoadPresetSteps(p.CraftPresetPath()))));
                items.Add(MenuItem.Line);
                items.Add(Item("Save livery", Save, Shortcuts.For(Command.Save)));
                items.Add(Item("Save as...", () => AskSaveAs(SaveNow), Shortcuts.For(Command.SaveAs)));
                int leftovers = painter.AutosaveLeftovers().Count;
                items.Add(Item("Recover autosaved work...", () => OpenMenu("Recover", menuX), "", leftovers > 0));
                items.Add(MenuItem.Line);
                items.Add(Item("Import livery ZIP...", () => OpenArchivePicker(false)));
                items.Add(Item("Export livery to ZIP...", ExportCurrentLivery));
                items.Add(MenuItem.Line);
                items.Add(Item("Advanced: flat layers and 2D editor", () => CloseThen(p => p.ShowClassic())));
                items.Add(Item("Close studio", RequestClose));
            }
            else if (name == "Recover")
            {
                foreach (var found in painter.AutosaveLeftovers()) { var info = found; items.Add(Item(info.Title + "  " + info.Time, () => AskRecover(info, 1))); }
                if (items.Count == 0) items.Add(Item("Nothing to recover", null, "", false));
            }
            else if (name == "Edit")
            {
                items.Add(Item("Undo", () => Run(Command.Undo, false), Shortcuts.For(Command.Undo), undo.Count > 0)); items.Add(Item("Redo", () => Run(Command.Redo, false), Shortcuts.For(Command.Redo), redo.Count > 0));
                items.Add(MenuItem.Line);
                items.Add(Item("Cut object", CutObject, Shortcuts.For(Command.Cut), selected != null)); items.Add(Item("Copy object", CopyObject, Shortcuts.For(Command.Copy), selected != null)); items.Add(Item("Paste object", BeginPaste, Shortcuts.For(Command.Paste), clipboard != null));
                items.Add(Item("Duplicate object", () => { DuplicateObject(selected); Touch(); }, Shortcuts.For(Command.Duplicate), selected != null));
                items.Add(Item("Delete object", () => { DeleteObject(selected); Touch(); }, Shortcuts.For(Command.Delete), selected != null));
                items.Add(MenuItem.Line);
                items.Add(Item("Flatten all objects into paint", ConfirmBakeAll, "", paintObjects.Count > 0));
                items.Add(Item("Flatten imported layers...", ConfirmMakeEditable, "", importedLayers > 0));
                items.Add(Item("Clear this paint layer...", ConfirmClearPaint));
            }
            else if (name == "View")
            {
                items.Add(Item(RocketLayout ? "Front" : "Top", () => Run(Command.ViewTop, false), Shortcuts.For(Command.ViewTop))); items.Add(Item("Left side", () => Run(Command.ViewLeft, false), Shortcuts.For(Command.ViewLeft))); items.Add(Item("Right side", () => Run(Command.ViewSide, false), Shortcuts.For(Command.ViewSide)));
                items.Add(Item("3/4", () => Run(Command.ViewThreeQuarter, false), Shortcuts.For(Command.ViewThreeQuarter))); items.Add(Item(RocketLayout ? "Back" : "Under", () => Run(Command.ViewUnder, false), Shortcuts.For(Command.ViewUnder)));
                if (RocketLayout) { items.Add(Item("Nose end", () => ShowEnd(true))); items.Add(Item("Engine end", () => ShowEnd(false))); }
                items.Add(Item("Frame the aircraft", FrameCraft, Shortcuts.For(Command.Frame)));
                items.Add(MenuItem.Line);
                items.Add(Item("Flat lighting (true paint colours)", () => { softLight = false; SavePrefs(); }, "", true, !softLight));
                items.Add(Item("Soft lighting (material preview)", () => { softLight = true; SavePrefs(); }, "", true, softLight));
                items.Add(MenuItem.Line);
                items.Add(new MenuItem { Label = "Interface size", Slider = true });
            }
            else if (name == "Craft")
            {
                items.Add(Item("Apply livery to craft", ApplyToCraft));
                items.Add(Item("Check paint before applying", RunPaintCheck));
                items.Add(Item("Adjust fit...", OpenFitPanel, "", paintObjects.Count > 0 || importedLayers > 0));
                items.Add(Item("Undo last apply", () => CloseThen(p => p.UndoApply()), "", painter.CanUndoApply));
                items.Add(MenuItem.Line);
                items.Add(Item("Check size for LunaMultiplayer when applying", () => { LmpSizeCheck = !LmpSizeCheck; SavePrefs(); }, "", true, LmpSizeCheck));
                items.Add(MenuItem.Line);
                items.Add(Item("Store current part colours in livery", () => { painter.CaptureColors(); status = painter.Status; Touch(); }));
                items.Add(Item("Use the livery's saved part colours", () => { try { painter.UseSavedColours(); status = painter.Status; Touch(); } catch (Exception e) { status = e.Message; } }));
            }
            else
            {
                items.Add(Item("Getting started guide", () => guidePage = 0));
                items.Add(Item("Keyboard shortcuts", () => helpOpen = true, Shortcuts.For(Command.Help)));
                items.Add(Item("Write diagnostic report to KSP.log", WriteReport));
            }
            return items;
        }

        Vector2 menuScroll;
        void DrawMenuPopup()
        {
            if (menu == null) return;
            var items = MenuItems(menu); popup = MenuRect(items);
            Widgets.Fill(popup, Theme.Header); Widgets.Outline(popup, Widgets.C(Theme.Border));
            float full = 8; foreach (var i in items) full += i.Separator ? 9 : 26;
            menuScroll = BeginScroll(popup, menuScroll, full);
            float y = 4;
            foreach (var item in items)
            {
                if (item.Separator) { Widgets.Fill(new Rect(10, y + 4, popup.width - 20, 1), Theme.Hover); y += 9; continue; }
                var row = new Rect(4, y, popup.width - 20, 26);
                if (item.Slider)
                {
                    // applied when the button is let go, so the menu doesn't resize under the pointer
                    float shown = uiPending > 0 ? uiPending : uiSize;
                    if (ui.Number("uiSize", new Rect(26, y + 1, popup.width - 52, 24), item.Label, ref shown, new Widgets.Range(UiSmallest, UiLargest, " %", "0", 100, true), 96)) uiPending = Mathf.Round(shown * 20) / 20f;
                    ui.Hint(row, "Ctrl + and Ctrl -, or Ctrl or Alt with the mouse wheel");
                    y += 26; continue;
                }
                if (item.Enabled && ui.Over(row)) Widgets.Fill(row, Theme.Accent);
                if (item.Checked) Widgets.Fill(new Rect(12, y + 10, 6, 6), Theme.Text);
                Widgets.Label(new Rect(26, y, popup.width - 52 - menuShortcuts, 26), item.Label, item.Enabled ? Theme.Text : Theme.Dim);
                Widgets.Label(new Rect(popup.width - 22 - menuShortcuts, y, menuShortcuts, 26), item.Shortcut, Theme.Dim, 12, false, TextAnchor.MiddleRight);
                                if (ui.Clicked(row, item.Enabled)) { menu = null; menuScroll = Vector2.zero; if (item.Action != null) item.Action(); EndScroll(); return; }
                y += 26;
            }
            EndScroll();
            if (uiPending > 0 && !MouseHeld) { float size = uiPending; uiPending = 0; SetUiSize(size); }
        }

        // Scroll view in explicit coordinates that keeps hit testing inside its visible area.
        Vector2 BeginScroll(Rect outer, Vector2 position, float contentHeight)
        {
            ui.Clip(outer); ui.Offset = outer.position - position;
            var moved = GUI.BeginScrollView(outer, position, new Rect(0, 0, outer.width - 16, Mathf.Max(contentHeight, outer.height - 1)), false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            return moved;
        }
        void EndScroll()
        {
            GUI.EndScrollView(); ui.Unclip(); ui.Offset = Vector2.zero;
        }

        void ConfirmBakeAll() { Ask("Flatten all objects?", "Objects become brush paint and can no longer be moved or resized. Undo can bring them back.", new Choice("Flatten", () => { BakeAll(); Touch(); }, Theme.Accent), new Choice("Cancel", null)); }
        void ConfirmMakeEditable() { Ask("Flatten the imported layers?", "This combines the imported layers into the base brush-paint layer. They lose their individual move, size and turn controls and per-part targeting. Some single-piece art stays as loaded. Undo restores the original layers.", new Choice("Flatten imported layers", () => { ImportFlatLayers(); Touch(); }, Theme.Danger), new Choice("Cancel", null, Theme.Accent)); }
        void ConfirmClearPaint() { Ask("Clear " + active.name + "?", "Other paint layers, objects and the loaded livery stay. Undo can bring the paint back.", new Choice("Clear paint", ClearPaint, Theme.Danger), new Choice("Cancel", null)); }
        void ClearPaint()
        {
            EndSheetTransform(true); BeginStroke(); for (int v = 0; v < 4; v++) { Snapshot(v); Array.Clear(px[v], 0, px[v].Length); Array.Clear(mi[v], 0, mi[v].Length); MarkAll(v); } EndStroke(); Touch();
        }

        // ---------- tool strip ----------
        void DrawToolStrip()
        {
            var r = Widgets.R(layout.Tools); Widgets.Fill(r, Theme.Panel); Widgets.Fill(new Rect(r.xMax - 1, r.y, 1, r.height), Theme.Border);
            float y = r.y + 8;
            ToolButton(ref y, Icon.Move, "Move / select", Command.Move, tool == Tool.Select, Tool.Select);
            ToolButton(ref y, Icon.Brush, "Brush", Command.Brush, tool == Tool.Brush, Tool.Brush);
            ToolButton(ref y, Icon.Eraser, "Eraser", Command.Eraser, tool == Tool.Eraser, Tool.Eraser);
            ToolButton(ref y, Icon.Line, "Line", Command.Line, tool == Tool.Line, Tool.Line);
            ToolButton(ref y, tool == Tool.Gradient ? Icon.Gradient : Icon.Fill, "Fill and gradient", Command.Fill, IsFillTool(tool), lastFill, true);
            ToolButton(ref y, Icon.Eyedropper, "Eyedropper", Command.Eyedropper, tool == Tool.Picker, Tool.Picker);
            ToolButton(ref y, tool == Tool.FreeShape ? Icon.FreeShape : Icon.Shapes, "Shapes", Command.Shape, tool == Tool.Shape || tool == Tool.FreeShape, Tool.Shape, true);
            ToolButton(ref y, Icon.Text, "Text", Command.Text, tool == Tool.Text, Tool.Text);
            ToolButton(ref y, tool == Tool.Stamp ? Icon.Stamp : Icon.Image, "Image and stamp", Command.Image, tool == Tool.Image || tool == Tool.Stamp, Tool.Image, true);
            ToolButton(ref y, Icon.Mask, "Mask: keep paint off parts", Command.Mask, tool == Tool.Protect, Tool.Protect);
            y += 20;
            var second = new Rect(20, y + 16, 24, 24); var first = new Rect(8, y, 24, 24);
            if (ui.Swatch(second, color2, "Second colour (gradient end). Click to edit")) { colourTarget = ColourTarget.End; colourOpen = true; }
            if (ui.Swatch(first, color, "Paint colour. Click to edit", colourTarget == ColourTarget.Paint)) { colourTarget = ColourTarget.Paint; colourOpen = true; }
            var swap = new Rect(33, y - 4, 16, 16); ui.DrawIcon(swap, Icon.Swap, Widgets.C(Theme.Dim)); ui.Hint(swap, Shortcuts.Tip("Swap colours", Command.SwapColours)); if (ui.Clicked(swap)) SwapColours();
        }
        void ToolButton(ref float y, Icon icon, string name, Command command, bool on, Tool select, bool group = false)
        {
            if (ui.IconButton(new Rect(8, y, 36, 36), icon, Shortcuts.Tip(name, command) + ": " + Learn.About(command), on, true, group) && !on) SetTool(select);
            y += 40;
        }

        // ---------- options bar ----------
        void DrawOptionsBar()
        {
            var r = Widgets.R(layout.Options); Widgets.Fill(r, Theme.Panel); Widgets.Fill(new Rect(r.x, r.y, r.width, 1), Theme.Border); Widgets.Fill(new Rect(r.x, r.yMax - 1, r.width, 1), Theme.Border);
            float y = r.y + 9, x = 130;
            string name = tool == Tool.Select ? "Move" : tool == Tool.Brush ? "Brush" : tool == Tool.Eraser ? "Eraser" : IsFillTool(tool) ? "Fill" : tool == Tool.Picker ? "Eyedropper" : tool == Tool.Shape ? "Shape" : tool == Tool.FreeShape ? "Free-form" : tool == Tool.Line ? "Line" : tool == Tool.Text ? "Text" : tool == Tool.Image ? "Image" : tool == Tool.Stamp ? "Stamp" : "Mask";
            Widgets.Label(new Rect(16, y, 110, 28), name, Theme.Text, 14, true);

            if (tool == Tool.Brush || tool == Tool.Eraser || tool == Tool.Line)
            {
                bool line = tool == Tool.Line;
                float tipWidth = line ? 150 : 186;
                float numberWidth = line ? 150 : 230;
                float gap = line ? 8 : 16;
                tip = (BrushTip)ui.Segments(new Rect(x, y, tipWidth, 28), new[] { "Round", "Soft", "Square" }, (int)tip, new[] { "Round tip; Hardness sets how sharp its edge is", "Soft airbrush edge", "Square tip, lined up with the aircraft, for blocks and straight edges" });
                x += tipWidth + gap;
                ui.Number("brushSize", new Rect(x, y + 2, numberWidth, 24), "Size", ref size, new Widgets.Range(.02f, 1.5f, " m", "0.00", 1, true), 38); x += numberWidth + gap;
                if (tip != BrushTip.Soft)
                {
                    ui.Number("hardness", new Rect(x, y + 2, numberWidth, 24), "Hardness", ref hardness, new Widgets.Range(0, 1, " %", "0", 100), 60);
                    x += numberWidth + gap;
                }
                ui.Number("opacity", new Rect(x, y + 2, numberWidth, 24), "Opacity", ref opacity, new Widgets.Range(.05f, 1, " %", "0", 100), 56); x += numberWidth + gap;
                if (line)
                {
                    bool connected = ui.Segments(new Rect(x, y, 126, 28), new[] { "Single", "Connected" }, lineConnected ? 1 : 0, new[] { "One drag draws one line", "Each click adds a segment from the last end. Esc ends the line" }) == 1;
                    if (connected != lineConnected) { lineConnected = connected; EndChain(); } x += 134;
                    if (ui.IconButton(new Rect(x, y, 28, 28), Icon.DashedLine, "Dashed line", dashed)) dashed = !dashed; x += 36;
                    if (dashed)
                    {
                        ui.Number("dash", new Rect(x, y + 2, 118, 24), "Dash", ref dashLen, new Widgets.Range(.5f, 10, "", "0.0"), 32); x += 126;
                        ui.Number("gap", new Rect(x, y + 2, 114, 24), "Gap", ref dashGap, new Widgets.Range(.5f, 10, "", "0.0"), 28); x += 122;
                    }
                }
                if (ui.Button(new Rect(x, y, 56, 28), "Wrap", "Carry round and soft strokes round curved surfaces, so they aren't cut off where the surface turns", wrapBrush)) wrapBrush = !wrapBrush;
                x += 64;
            }
            else if (IsFillTool(tool))
            {
                bool rocket = RocketLayout;
                var scopes = new[] { Tool.Fill, Tool.FillPart, Tool.FillAll, Tool.Gradient, Tool.Band, Tool.Camo };
                var scopeNames = new[] { "Area", "Part", "Aircraft", "Gradient", "Band", "Camo" };
                var scopeTips = new[] { "Fill the connected area of one colour", "Fill the clicked part", "Fill the whole aircraft", "Drag a gradient (Shift+G)", rocket ? "Drag up or down to wrap a band around the rocket" : "Drag nose to tail to paint a stripe right around", "Camouflage in your choice of style and colours" };
                int at = Array.IndexOf(scopes, tool);
                int picked = ui.Segments(new Rect(x, y, 440, 28), scopeNames, at, scopeTips);
                if (picked != at) SetTool(scopes[picked]); x += 456;
                if (tool == Tool.Band && rocket) { bandOnePart = ui.Segments(new Rect(x, y, 200, 28), new[] { "Whole rocket", "This part" }, bandOnePart ? 1 : 0) == 1; x += 212; }
                if (tool == Tool.Band && !rocket) { bandOnePart = false; bandFuselage = ui.Segments(new Rect(x, y, 200, 28), new[] { "Fuselage", "Whole craft" }, bandFuselage ? 0 : 1) == 0; x += 212; }
                if (tool == Tool.Fill)
                {
                    if (ui.Button(new Rect(x, y, 104, 28), "Stop at edges", "Stop at window frames, hatches and sharp edges, and carry on round curves. Hover to preview; Shift+click adds to the last fill.", fillLines)) fillLines = !fillLines;
                    x += 114;
                    if (fillLines) x = DetailControls(x, y);
                    ui.Number("tolerance", new Rect(x, y + 2, 240, 24), "Tolerance", ref tolerance, new Widgets.Range(0, .6f, " %", "0", 100), 66); x += 256;
                }
                if ((tool == Tool.FillPart || tool == Tool.FillAll) && !MaterialShaders) turdFill = false;
                if ((tool == Tool.FillPart || tool == Tool.FillAll) && MaterialShaders)
                {
                    turdFill = ui.Segments(new Rect(x, y, 240, 28), new[] { "Decal paint", "Part recolour" }, turdFill ? 1 : 0, new[] { "Paint on top of the parts. Every painted part adds paint pieces to the craft.", "Changes the part's own Textures Unlimited paint. Adds no paint pieces: the lightest way to give the craft a base colour. Material: Plain keeps each part's own shine." }) == 1; x += 252;
                    if (turdFill)
                    {
                        channel = ui.Segments(new Rect(x, y, 340, 28), new[] { "Main", "Second", "Detail", "Both", "All" }, channel, new[] { "Main channel", "Second channel", "Detail channel", "Main and second channels", "Every channel. Canopy tint is left alone." }); x += 352;
                        if (canopyParts.Count > 0 && ui.Button(new Rect(x, y, 130, 28), "Canopy frame", "Colour the canopy frame with this paint")) { CanopyFrame(); Touch(); }
                        return;
                    }
                }
                if (tool == Tool.Gradient)
                {
                    radial = ui.Segments(new Rect(x, y, 150, 28), new[] { "Linear", "Radial" }, radial ? 1 : 0) == 1; x += 160;
                    wholeCraft = ui.Segments(new Rect(x, y, 180, 28), new[] { "This part", "Aircraft" }, wholeCraft ? 1 : 0) == 1; x += 192;
                    Widgets.Dim(new Rect(x, y, 30, 28), "End"); if (ui.Swatch(new Rect(x + 30, y + 3, 22, 22), color2, "Edit the end colour", colourTarget == ColourTarget.End)) { colourTarget = ColourTarget.End; colourOpen = true; } x += 64;
                    ui.Number("fade", new Rect(x, y + 2, 200, 24), "End alpha", ref endOpacity, new Widgets.Range(0, 1, " %", "0", 100), 66); x += 212;
                }
                ui.Number("fillOpacity", new Rect(x, y + 2, 210, 24), "Opacity", ref opacity, new Widgets.Range(.05f, 1, " %", "0", 100), 52);
            }
            else if (tool == Tool.Picker)
            {
                if (MaterialShaders) pickMaterial = ui.Segments(new Rect(x, y, 300, 28), new[] { "Colour only", "Colour + material" }, pickMaterial ? 1 : 0) == 1;
            }
            else if (tool == Tool.Shape || tool == Tool.FreeShape)
            {
                x = ShapeTools(x, y);
                var o = Subject();
                if (o != null && o.kind == ObjKind.Shape)
                {
                    x = ObjectSwatch(x, y, "Fill", o.fill, ColourTarget.ShapeFill); x = ObjectSwatch(x, y, "Outline", o.outline, ColourTarget.ShapeOutline);
                    float outline = o.shapeOutline; if (ui.Number("shapeOutlineBar", new Rect(x, y + 2, 210, 24), "Width", ref outline, new Widgets.Range(0, 60, " px", "0"), 44)) Edit(o, () => o.shapeOutline = outline, true); x += 222;
                }
            }
            else if (tool == Tool.Text || tool == Tool.Image)
            {
                if (tool == Tool.Image)
                {
                    if (ui.Segments(new Rect(x, y, 260, 28), new[] { "Keep editable", "Stamp into paint" }, 0, new[] { "The picture stays an object you can edit", "Each click paints the picture on (Shift+P)" }) == 1) SetTool(Tool.Stamp);
                    x += 276; if (ui.Button(new Rect(x, y, 140, 28), "Choose image...", "Pick a PNG or JPG")) ChooseImage(false); x += 156;
                    if (NativeFileDialog.Available) { if (ui.Button(new Rect(x, y, 100, 28), "Library...", "Pick from the included stamps")) OpenLibrary(false); x += 116; }
                    x = SourceButtons(x, y, 16);
                }
            }
            else if (tool == Tool.Stamp)
            {
                if (ui.Segments(new Rect(x, y, 260, 28), new[] { "Keep editable", "Stamp into paint" }, 1) == 0) SetTool(Tool.Image); x += 276;
                if (ui.Button(new Rect(x, y, 140, 28), "Choose image...", "Pick a PNG or JPG")) ChooseImage(true); x += 156;
                if (NativeFileDialog.Available) { if (ui.Button(new Rect(x, y, 100, 28), "Library...", "Pick from the included stamps")) OpenLibrary(true); x += 116; }
                x = SourceButtons(x, y, mirror && !RadialOn ? 836 : 692);
                ui.Number("stampWidth", new Rect(x, y + 2, 220, 24), "Width", ref stampSize, new Widgets.Range(ObjectTransform.MinSize, ObjectTransform.MaxSize, " m", "0.00", 1, true), 44); x += 232;
                ui.Number("stampAngle", new Rect(x, y + 2, 210, 24), "Angle", ref stampRotation, new Widgets.Range(-180, 180, "°", "0"), 42); x += 222;
                ui.Number("stampOpacity", new Rect(x, y + 2, 210, 24), "Opacity", ref opacity, new Widgets.Range(.05f, 1, " %", "0", 100), 52); x += 222;
                if (mirror && !RadialOn)
                {
                    if (ui.Button(new Rect(x, y, 130, 28), "Mirror picture", "Stamp the other side as a mirror image. Off: both sides read the same way.", stampMirror)) stampMirror = !stampMirror; x += 144;
                }
            }
            else if (tool == Tool.Protect) x = MaskOptions(x, y);
            else if (tool == Tool.Select)
            {
                var o = selected;
                if (o == null) Widgets.Dim(new Rect(x, y, 700, 28), group != null ? group + ": drag inside the green box to move, a corner to resize, the dot to turn." : importedLayers > 0 ? "Select a layer under Loaded livery to move, resize or turn it." : "Click an object on the aircraft, or pick it in Layers.");
                else
                {
                    if (ui.Button(new Rect(x, y, 72, 28), "Resize", "The handles change the size", !cropMode)) cropMode = false; x += 74;
                    if (ui.Button(new Rect(x, y, 60, 28), "Crop", Shortcuts.Tip("The handles trim the picture", Command.Crop), cropMode)) cropMode = true; x += 72;
                    if (cropMode)
                    {
                        if (ui.Button(new Rect(x, y, 100, 28), "Reset crop", "Show the whole picture again")) { gestureOpen = false; Edit(o, () => o.cropL = o.cropR = o.cropT = o.cropB = 0); }
                        x += 112;
                    }
                    if (ui.IconButton(new Rect(x, y, 28, 28), Icon.FlipH, "Flip left to right", o.flipH)) Edit(o, () => o.flipH = !o.flipH); x += 32;
                    if (ui.IconButton(new Rect(x, y, 28, 28), Icon.FlipV, "Flip top to bottom", o.flipV)) Edit(o, () => o.flipV = !o.flipV); x += 44;
                    if (ui.IconButton(new Rect(x, y, 28, 28), Icon.Duplicate, Shortcuts.Tip("Duplicate", Command.Duplicate), false)) { DuplicateObject(o); Touch(); } x += 32;
                    if (ui.IconButton(new Rect(x, y, 28, 28), Icon.Bake, "Flatten into paint", false)) { BakeObject(o); Touch(); } x += 32;
                    if (ui.IconButton(new Rect(x, y, 28, 28), Icon.Trash, Shortcuts.Tip("Delete", Command.Delete), false)) { DeleteObject(o); Touch(); } x += 44;
                    if (o.kind == ObjKind.Shape && selected == o)
                    {
                        if (ui.Button(new Rect(x, y, 110, 28), PointMode ? "Done" : "Edit points", PointMode ? "Finish editing corners (Enter)" : "Move, add and remove this shape's corners", PointMode)) { if (PointMode) LeavePointMode(); else EditPoints(o); }
                        x += 122;
                    }
                    Widgets.Dim(new Rect(x, y, 420, 28), "Arrow keys nudge 1 cm (Shift: 10 cm)");
                }
            }
        }
        float MaskOptions(float x, float y)
        {
            int kind = maskMode >= MaskMode.Piece ? 1 : 0;
            int chosen = ui.Segments(new Rect(x, y, 200, 28), new[] { "Paint area", "Whole surface" }, kind, new[] {
                "Mask an area of the surface, painted by hand or picked by shape and colour", "Take a whole piece or mesh out of the paint" }); x += 216;
            if (chosen != kind) maskMode = chosen == 1 ? lastSurfaceMask : lastAreaMask;
            var modeBefore = maskMode;
            if (maskMode >= MaskMode.Piece)
            {
                maskMode = lastSurfaceMask = MaskMode.Piece + ui.Segments(new Rect(x, y, 130, 28), new[] { "Piece", "Mesh" }, maskMode - MaskMode.Piece, new[] {
                    "Click one connected piece of a model. Click a highlighted surface to bring it back.", "Click a whole mesh. Click a highlighted surface to bring it back." }); x += 142;
                if (ui.Button(new Rect(x, y, 56, 28), "Clear", "Bring back every excluded surface")) ClearSurfaceMasks(); x += 68;
            }
            else
            {
                maskMode = lastAreaMask = (MaskMode)ui.Segments(new Rect(x, y, 310, 28), new[] { "Wand", "Magic", "Brush", "Erase", "Polygon" }, (int)maskMode, new[] {
                    "Click a section to mask it; click it again to clear it. Shift+click adds to the last one.",
                    "Drag to mask only the colour you start on, within the brush circle", "Drag to mask by hand", "Drag to unmask",
                    "Click points around an area, then press Enter. Masks what the camera sees inside the shape." }); x += 322;
                if (maskMode == MaskMode.Wand) x = DetailControls(x, y);
                else if (maskMode == MaskMode.Polygon)
                {
                    polySmooth = ui.Segments(new Rect(x, y, 140, 28), new[] { "Straight", "Smooth" }, polySmooth ? 1 : 0, new[] { "Straight edges between points", "Curved edges through the points. Shift+click a point to make it sharp" }) == 1; x += 152;
                    polyUnmask = ui.Segments(new Rect(x, y, 140, 28), new[] { "Mask", "Unmask" }, polyUnmask ? 1 : 0, new[] { "Enter masks the inside of the shape", "Enter clears the mask inside the shape" }) == 1; x += 152;
                    if (ui.Button(new Rect(x, y, 60, 28), "Apply", "Apply the shape (Enter)", false, polyPoints.Count >= 3)) { polyClosed = true; ApplyPoly(); } x += 68;
                }
                else if (maskMode != MaskMode.Polygon) { ui.Number("maskSize", new Rect(x, y + 2, 190, 24), "Size", ref size, new Widgets.Range(.02f, 1.5f, " m", "0.00", 1, true), 40); x += 200; }
                if (modeBefore == MaskMode.Polygon && maskMode != MaskMode.Polygon) CancelPoly();
                if (maskMode == MaskMode.Magic) { ui.Number("magicRange", new Rect(x, y + 2, 180, 24), "Match", ref magicRange, new Widgets.Range(8, 120, "", "0"), 48); x += 190; }
                if (ui.Button(new Rect(x, y, 62, 28), "Invert", "Swap the masked and open areas: mask one section, then Invert to paint only inside it")) InvertMask(); x += 68;
                if (ui.Button(new Rect(x, y, 56, 28), "Clear", "Clear the painted mask")) ClearMask(); x += 68;
            }
            if (HasCanopyGlass)
            {
                if (ui.Button(new Rect(x, y, 90, 28), "Mask glass", "Mask all canopy glass again (it starts masked). Press again to paint over it.")) ToggleGlassMask();
                x += 98;
            }
            if (ui.Button(new Rect(x, y, 100, 28), "Always show", "Keep both kinds of mask highlighted while using other tools", maskAlwaysShown)) maskAlwaysShown = !maskAlwaysShown;
            return x + 108;
        }
        bool pickMaterial = true;
        float ObjectSwatch(float x, float y, string label, Color value, ColourTarget which)
        {
            float w = label.Length * 7 + 8; Widgets.Dim(new Rect(x, y, w, 28), label);
            if (ui.Swatch(new Rect(x + w, y + 3, 22, 22), value, "Click, then choose the " + label.ToLowerInvariant() + " colour in the Colour panel", colourTarget == which)) { colourTarget = which; colourOpen = true; }
            return x + w + 38;
        }

        // ---------- status ----------
        string warning; float warnedAt;
        // A refusal goes to the status bar and, for a few seconds, across the top of the view.
        void Warn(string message) { status = warning = message; warnedAt = Time.realtimeSinceStartup; }
        void DrawWarning()
        {
            if (warning == null || Time.realtimeSinceStartup - warnedAt > 6 || status != warning) return;
            var view = Widgets.R(layout.View);
            const int fontSize = 13;
            const float padding = 12;
            float width = Mathf.Min(view.width - 40, Widgets.TextWidth(warning, fontSize, true) + 2 * padding);
            if (width <= 2 * padding) return;
            float textWidth = width - 2 * padding;
            float height = Mathf.Max(30, Mathf.Ceil(Widgets.TextHeight(warning, textWidth, fontSize, true)) + 12);
            var box = new Rect(view.center.x - width / 2, view.y + 48, width, height);
            Widgets.Fill(box, new Color(.55f, .30f, .05f, .96f));
            Widgets.Label(new Rect(box.x + padding, box.y, textWidth, height), warning, Theme.Text, fontSize, true, TextAnchor.MiddleCenter, true);
        }
        void DrawStatusBar()
        {
            DrawWarning();
            var r = Widgets.R(layout.Status); Widgets.Fill(r, Theme.Bar);
            string hint =
                tool == Tool.FreeShape ? (freePoints.Count == 0 ? "Click the aircraft to place the first corner." : "Click: next corner (Shift snaps).  Finish: first corner, double-click or Enter.  Backspace: undo corner.") :
                PointMode ? "Drag corners; drag a diamond to add one.  Alt-click or Delete: remove.  Enter: done." :
                xf != null ? "Drag inside the purple box to move, a corner to resize, the dot to turn.  Enter: apply   Esc: cancel" :
                group != null ? (warpMode ? "Drag an orange point to pull the layer into shape.  Reset warp restores it." : "Drag inside the green box to move the layer, a corner to resize, the dot to turn.") :
                tool == Tool.Select ? (selected == null ? "Click an object to select it, or pick one in Layers." : cropMode ? "Drag the orange handles to trim, back out to restore.  Drag inside to move.  C or Esc: done" : "Drag to move.  White squares resize, the green dot rotates.  Shift: proportions / snap   Alt: from centre") :
                tool == Tool.Brush || tool == Tool.Eraser ? "Drag to " + (tool == Tool.Brush ? "paint" : "erase") + ".  [ ]: brush size" + (tool == Tool.Eraser && importedLayers > 0 ? "   To erase imported paint, select its layer and choose Convert to paint." : "") :
                tool == Tool.Shape ? "Click the aircraft to place the shape." : tool == Tool.Text ? "Set the text in Properties, then click the aircraft." : tool == Tool.Image ? "Choose an image, then click the aircraft." : tool == Tool.Stamp ? "Click to stamp the picture into the paint." :
                tool == Tool.Line ? (lineConnected ? "Click point after point.  Esc: end the line.  Shift: snap the angle" : "Drag across the aircraft.  Shift: snap the angle") : tool == Tool.Gradient ? "Drag from where the gradient starts to where it ends." : tool == Tool.Band ? (RocketLayout ? "Drag from one edge of the band to the other. A click makes it as tall as the brush." : "Drag nose to tail across the stripe. A click makes it as long as the brush is wide.") : tool == Tool.Camo ? "Set up the camouflage on its card.  Splinter: click a shape to edit it, drag to move it." : tool == Tool.Picker ? "Click paint to pick it up." : tool == Tool.Protect ? (maskMode == MaskMode.Wand ? "Click a section to mask it, or a masked area to clear it.  Shift+click: add to the last one." : maskMode == MaskMode.Magic ? "Start on a colour and drag: only that colour is masked.  [ ]: brush size.  Higher Match takes more shades." : maskMode == MaskMode.Brush || maskMode == MaskMode.Erase ? "Drag to " + (maskMode == MaskMode.Brush ? "mask" : "unmask") + ".  [ ]: brush size" : maskMode == MaskMode.Polygon ? "Click around the area, then the first point.  Shift: sharp point.  Enter: apply" : "Click a surface to keep paint off it, or click a masked one to restore it.") : "Click to fill.";
            Widgets.Dim(new Rect(220, r.y, r.width * .47f - 220, r.height), // clear of the editor's snap labels
                hint + "   Right-drag: orbit   Middle-drag: pan   Wheel: zoom");
            Widgets.Label(new Rect(14 + r.width * .47f, r.y, r.width * .36f, r.height), status ?? "", Theme.Text, 12);
            var o = selected;
            string info = o != null ? o.widthM.ToString("0.00") + " × " + o.heightM.ToString("0.00") + " m   " + o.rotation.ToString("0") + "°" : tool == Tool.Brush || tool == Tool.Eraser || tool == Tool.Line ? "Brush " + size.ToString("0.00") + " m" : "";
            Widgets.Label(new Rect(r.xMax - 224, r.y, 210, r.height), info, Theme.Text, 12, false, TextAnchor.MiddleRight);
        }

        // ---------- dialogs ----------
        Rect ModalFrame(float width, float height, string heading)
        {
            Widgets.Fill(new Rect(0, 0, layout.Width, layout.Height), new Color(0, 0, 0, .55f));
            var r = new Rect((layout.Width - width) / 2, (layout.Height - height) / 2, width, height);
            Widgets.Fill(r, Theme.Panel); Widgets.Outline(r, Widgets.C(Theme.Hover));
            Widgets.Fill(new Rect(r.x, r.y, r.width, 36), Theme.Header); Widgets.Label(new Rect(r.x + 16, r.y, r.width - 32, 36), heading, Theme.Text, 15, true);
            return r;
        }
        void DrawDialog()
        {
            var d = dialog; int buttons = d.Input != null ? 2 : d.Choices.Length;
            float width = Mathf.Max(480, buttons * 150 + 40), text = Widgets.TextHeight(d.Message, width - 32), height = 36 + 20 + text + (d.Input != null ? 40 : 0) + 56;
            var r = ModalFrame(width, height, d.Title);
            Widgets.Label(new Rect(r.x + 16, r.y + 48, width - 32, text + 4), d.Message, Theme.Text, 13, false, TextAnchor.UpperLeft, true);
            float by = r.yMax - 44;
            if (d.Input != null)
            {
                Event e = Event.current; bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter); if (enter) e.Use();
                d.Input = ui.TextBox("dialogInput", new Rect(r.x + 16, r.y + 56 + text, width - 32, 28), d.Input, d.Limit);
                if (ui.Button(new Rect(r.xMax - 288, by, 130, 30), "OK", null, false, true, Theme.Accent) || enter) { dialog = null; d.Entered(d.Input); }
                else if (ui.Button(new Rect(r.xMax - 146, by, 130, 30), "Cancel")) dialog = null;
                return;
            }
            float x = r.xMax - 16 - buttons * 150 + 10;
            foreach (var choice in d.Choices)
            {
                if (ui.Button(new Rect(x, by, 140, 30), choice.Label, null, false, true, choice.Colour)) { dialog = null; if (choice.Action != null) choice.Action(); return; }
                x += 150;
            }
        }
        void DrawGuide()
        {
            var page = Learn.Guide[Mathf.Clamp(guidePage, 0, Learn.Guide.Length - 1)];
            var r = ModalFrame(640, 360, page.Title); float y = r.y + 54;
            foreach (var line in page.Lines)
            {
                var badge = new Rect(r.x + 22, y + 4, 36, 36); Widgets.Fill(badge, Theme.Button); ui.DrawIcon(new Rect(badge.x + 7, badge.y + 7, 22, 22), line.Icon, Widgets.C(Theme.Text));
                Widgets.Label(new Rect(r.x + 74, y, r.width - 96, 44), line.Text, Theme.Text, 14, false, TextAnchor.MiddleLeft, true); y += 56;
            }
            Widgets.Dim(new Rect(r.x + 22, r.yMax - 42, 120, 30), "Page " + (guidePage + 1) + " of " + Learn.Guide.Length);
            bool last = guidePage >= Learn.Guide.Length - 1;
            if (ui.Button(new Rect(r.xMax - 434, r.yMax - 42, 130, 30), "Close guide")) { guidePage = -1; return; }
            if (ui.Button(new Rect(r.xMax - 290, r.yMax - 42, 130, 30), "Back", null, false, guidePage > 0)) guidePage--;
            if (ui.Button(new Rect(r.xMax - 146, r.yMax - 42, 130, 30), last ? "Start painting" : "Next", null, false, true, Theme.Accent)) guidePage = last ? -1 : guidePage + 1;
        }
        void DrawHelp()
        {
            var seen = new List<Shortcuts.Binding>(); var labels = new HashSet<string>();
            foreach (var b in Shortcuts.All) if (labels.Add(b.Label)) seen.Add(b);
            int rows = (seen.Count + 1) / 2;
            var r = ModalFrame(640, 100 + rows * 22, "Keyboard shortcuts");
            for (int i = 0; i < seen.Count; i++)
            {
                float x = r.x + 20 + (i / rows) * 310, y = r.y + 48 + (i % rows) * 22;
                Widgets.Dim(new Rect(x, y, 110, 22), seen[i].Display); Widgets.Label(new Rect(x + 112, y, 190, 22), seen[i].Label);
            }
            if (ui.Button(new Rect(r.xMax - 146, r.yMax - 42, 130, 30), "Close")) helpOpen = false;
        }
    }
}
