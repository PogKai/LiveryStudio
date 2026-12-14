using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace LiveryStudio
{
    // The system's own "open file" and "save file" dialogs, brought to the front: the Windows common dialog, zenity or kdialog on Linux,
    // and the macOS file chooser. Where none can run, callers use the studio's own browser.
    static class NativeFileDialog
    {
        static bool failed; static string tool;

        public static bool Available
        {
            get
            {
                if (failed) return false;
                switch (Application.platform)
                {
                    // in fullscreen the dialog's focus change minimises the game while the dialog blocks it, so it can never come back
                    case RuntimePlatform.WindowsPlayer: return !Screen.fullScreen;
                    case RuntimePlatform.OSXPlayer: return File.Exists("/usr/bin/osascript");
                    case RuntimePlatform.LinuxPlayer: return (tool ?? (tool = FindTool())) != "";
                    default: return false;
                }
            }
        }

        // filter pairs look like "Pictures|*.png;*.jpg". Returns false when the dialog can't run; path stays null if the player cancels.
        public static bool Open(string title, string filter, string folder, out string path)
        {
            path = null; if (!Available) return false;
            try
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.WindowsPlayer:
                        {
                            bool shown;
                            try { shown = ModernOpen(title, filter, folder, out path); }
                            catch (Exception e) { UnityEngine.Debug.LogWarning("[Studio] modern file dialog unavailable: " + e.Message); shown = false; }
                            return shown || WindowsOpen(title, filter, folder, out path);
                        }
                    case RuntimePlatform.OSXPlayer: return MacOpen(title, filter, folder, out path);
                    default: return LinuxOpen(title, filter, folder, out path);
                }
            }
            catch (Exception e) { failed = true; UnityEngine.Debug.LogWarning("[Studio] file dialog unavailable: " + e.Message); return false; }
        }

        // name is the suggested file name. Returns false when the dialog can't run; path stays null if the player cancels.
        public static bool Save(string title, string filter, string folder, string name, out string path)
        {
            path = null; if (!Available) return false;
            try
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.WindowsPlayer:
                        {
                            bool shown;
                            try { shown = ModernDialog(true, title, filter, folder, name, out path); }
                            catch (Exception e) { UnityEngine.Debug.LogWarning("[Studio] modern file dialog unavailable: " + e.Message); shown = false; }
                            return shown || WindowsSave(title, filter, folder, name, out path);
                        }
                    case RuntimePlatform.OSXPlayer: return MacSave(title, folder, name, out path);
                    default: return LinuxSave(title, filter, folder, name, out path);
                }
            }
            catch (Exception e) { failed = true; UnityEngine.Debug.LogWarning("[Studio] file dialog unavailable: " + e.Message); return false; }
        }

        // ---------- Windows ----------
        delegate IntPtr HookProc(IntPtr dialog, uint message, IntPtr wParam, IntPtr lParam);
        static readonly HookProc hook = Raise; // kept in a field so the callback outlives the call

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFileName
        {
            public int structSize; public IntPtr owner, instance;
            public string filter, customFilter; public int maxCustomFilter, filterIndex;
            public IntPtr file; public int maxFile;
            public string fileTitle; public int maxFileTitle;
            public string initialDir, title; public int flags; public short fileOffset, fileExtension;
            public string defaultExtension; public IntPtr customData, hook; public string templateName; public IntPtr reserved; public int reserved2, flagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")] static extern bool GetOpenFileName(ref OpenFileName data);
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetSaveFileNameW")] static extern bool GetSaveFileName(ref OpenFileName data);
        [DllImport("comdlg32.dll")] static extern int CommDlgExtendedError();
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);

        const int OverwritePrompt = 2, FileMustExist = 0x1000, PathMustExist = 0x800, NoChangeDir = 8, HideReadOnly = 4, Explorer = 0x80000, EnableHook = 0x20, Chars = 2048;
        const uint InitDialog = 0x110;

        // Puts the dialog in front of the game window as soon as it exists.
        static IntPtr Raise(IntPtr dialog, uint message, IntPtr wParam, IntPtr lParam)
        {
            if (message == InitDialog)
            {
                IntPtr top = GetParent(dialog); if (top == IntPtr.Zero) top = dialog;
                BringWindowToTop(top); SetForegroundWindow(top);
            }
            return IntPtr.Zero;
        }

        static bool WindowsOpen(string title, string filter, string folder, out string path) { return Classic(false, title, filter, folder, null, out path); }
        static bool WindowsSave(string title, string filter, string folder, string name, out string path) { return Classic(true, title, filter, folder, name, out path); }

        static bool Classic(bool save, string title, string filter, string folder, string name, out string path)
        {
            path = null;
            IntPtr buffer = Marshal.AllocHGlobal(Chars * 2);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                if (!string.IsNullOrEmpty(name) && name.Length < Chars - 1) { var chars = (name + "\0").ToCharArray(); Marshal.Copy(chars, 0, buffer, chars.Length); }
                IntPtr owner = GetActiveWindow(); if (owner == IntPtr.Zero) owner = Process.GetCurrentProcess().MainWindowHandle;
                var data = new OpenFileName
                {
                    structSize = Marshal.SizeOf(typeof(OpenFileName)), owner = owner,
                    filter = filter.Replace('|', '\0') + "\0\0", filterIndex = 1, file = buffer, maxFile = Chars,
                    initialDir = !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null,
                    title = title, hook = Marshal.GetFunctionPointerForDelegate(hook),
                    flags = (save ? OverwritePrompt : FileMustExist) | PathMustExist | NoChangeDir | HideReadOnly | Explorer | EnableHook,
                    defaultExtension = save ? "zip" : null
                };
                if (save ? GetSaveFileName(ref data) : GetOpenFileName(ref data)) { path = Marshal.PtrToStringUni(buffer); return true; }
                if (CommDlgExtendedError() == 0) return true;
                failed = true; return false;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // ---------- Windows Vista and later: the current Explorer-style dialog (IFileOpenDialog through its vtable) ----------
        [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr result);
        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint model);
        [DllImport("ole32.dll")] static extern void CoUninitialize();
        [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr memory);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);

        delegate int Release(IntPtr self);
        delegate int Show(IntPtr self, IntPtr owner);
        delegate int SetFileTypes(IntPtr self, uint count, IntPtr specs);
        delegate int GetOptions(IntPtr self, out uint options);
        delegate int SetUint(IntPtr self, uint value);
        delegate int SetItem(IntPtr self, IntPtr item);
        delegate int SetText(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string text);
        delegate int GetItem(IntPtr self, out IntPtr item);
        delegate int GetDisplayName(IntPtr self, uint form, out IntPtr name);

        static T Slot<T>(IntPtr self, int slot) where T : class
        {
            IntPtr table = Marshal.ReadIntPtr(self);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(T)) as T;
        }

        static bool ModernOpen(string title, string filter, string folder, out string path) { return ModernDialog(false, title, filter, folder, null, out path); }

        // IFileOpenDialog or IFileSaveDialog; both share IFileDialog's slots. False when it can't run here, so the caller falls back to the classic one.
        static bool ModernDialog(bool save, string title, string filter, string folder, string name, out string path)
        {
            path = null;
            int init = CoInitializeEx(IntPtr.Zero, 2); // apartment-threaded, which the dialog needs
            if (init < 0) return false;
            IntPtr dialog = IntPtr.Zero, specs = IntPtr.Zero, start = IntPtr.Zero, result = IntPtr.Zero;
            var strings = new System.Collections.Generic.List<IntPtr>();
            try
            {
                Guid clsid = save ? new Guid("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B") : new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
                Guid iid = save ? new Guid("84bccd23-5fde-4cdb-aea4-af64b83d78ab") : new Guid("d57c7288-d4ad-4768-be02-9d969532d960");
                if (CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out dialog) < 0) return false;

                var parts = filter.Split('|'); int count = parts.Length / 2;
                if (count > 0)
                {
                    specs = Marshal.AllocHGlobal(count * 2 * IntPtr.Size);
                    for (int i = 0; i < count * 2; i++) { IntPtr s = Marshal.StringToHGlobalUni(parts[i]); strings.Add(s); Marshal.WriteIntPtr(specs, i * IntPtr.Size, s); }
                    Slot<SetFileTypes>(dialog, 4)(dialog, (uint)count, specs);
                    Slot<SetUint>(dialog, 5)(dialog, 1);
                }
                uint options; Slot<GetOptions>(dialog, 10)(dialog, out options);
                // file system only, path (and for opening, file) must exist, keep working folder; saving asks before replacing
                Slot<SetUint>(dialog, 9)(dialog, options | 0x40 | 0x800 | 0x8 | (save ? 0x2u : 0x1000u));
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    Guid shellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                    if (SHCreateItemFromParsingName(folder, IntPtr.Zero, ref shellItem, out start) >= 0) Slot<SetItem>(dialog, 12)(dialog, start);
                }
                Slot<SetText>(dialog, 17)(dialog, title);
                if (save) { if (!string.IsNullOrEmpty(name)) Slot<SetText>(dialog, 15)(dialog, name); Slot<SetText>(dialog, 22)(dialog, "zip"); }

                IntPtr owner = GetActiveWindow(); if (owner == IntPtr.Zero) owner = Process.GetCurrentProcess().MainWindowHandle;
                int shown = Slot<Show>(dialog, 3)(dialog, owner);
                if (shown == unchecked((int)0x800704C7)) return true; // cancelled
                if (shown < 0 || Slot<GetItem>(dialog, 20)(dialog, out result) < 0) return false;
                IntPtr chosen; if (Slot<GetDisplayName>(result, 5)(result, 0x80058000, out chosen) < 0) return false;
                path = Marshal.PtrToStringUni(chosen); CoTaskMemFree(chosen);
                return true;
            }
            finally
            {
                foreach (var item in new[] { result, start, dialog }) if (item != IntPtr.Zero) Slot<Release>(item, 2)(item);
                foreach (var s in strings) Marshal.FreeHGlobal(s);
                if (specs != IntPtr.Zero) Marshal.FreeHGlobal(specs);
                CoUninitialize();
            }
        }

        // ---------- shared ----------
        static string[] Patterns(string filter, out string label)
        {
            var pair = filter.Split('|'); label = pair[0];
            return pair.Length > 1 ? pair[1].Split(';') : new string[0];
        }

        // Runs a helper program and returns its single line of output; null when the player cancelled.
        static bool Run(string program, string arguments, out string line)
        {
            line = null;
            var info = new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var process = Process.Start(info))
            {
                string output = process.StandardOutput.ReadToEnd().Trim(); process.WaitForExit();
                if (process.ExitCode == 0 && output.Length > 0) line = output.Split('\n')[0].Trim();
                return process.ExitCode == 0 || process.ExitCode == 1; // 1 is "cancelled" for both helpers
            }
        }

        static string Quote(string text) { return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        static bool Plain(string text) { return text != null && text.IndexOfAny(new[] { '"', '\'', '\\', '\n' }) < 0; }

        // ---------- macOS ----------
        static bool MacOpen(string title, string filter, string folder, out string path)
        {
            string label; var types = new StringBuilder();
            foreach (var p in Patterns(filter, out label)) { if (types.Length > 0) types.Append(", "); types.Append('"').Append(p.Replace("*.", "")).Append('"'); }
            string where = Plain(folder) && Directory.Exists(folder) ? " default location (POSIX file \"" + folder + "\")" : "";
            // "tell me to activate" brings the chooser in front of the game
            string choose = "POSIX path of (choose file with prompt \"" + title + "\" of type {" + types + "}" + where + ")";
            string line; bool ok = Run("/usr/bin/osascript", "-e " + Quote("tell me to activate") + " -e " + Quote(choose), out line);
            path = line; if (!ok) failed = true; return ok;
        }

        static bool MacSave(string title, string folder, string name, out string path)
        {
            string where = Plain(folder) && Directory.Exists(folder) ? " default location (POSIX file \"" + folder + "\")" : "";
            string suggested = Plain(name) ? " default name \"" + name + "\"" : "";
            string choose = "POSIX path of (choose file name with prompt \"" + title + "\"" + suggested + where + ")";
            string line; bool ok = Run("/usr/bin/osascript", "-e " + Quote("tell me to activate") + " -e " + Quote(choose), out line);
            path = line; if (!ok) failed = true; return ok;
        }

        // ---------- Linux ----------
        static string FindTool()
        {
            foreach (var name in new[] { "zenity", "kdialog" })
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
                    if (dir.Length > 0 && File.Exists(Path.Combine(dir, name))) return Path.Combine(dir, name);
            return "";
        }

        static bool LinuxOpen(string title, string filter, string folder, out string path)
        {
            string label; var patterns = Patterns(filter, out label); var both = new StringBuilder();
            foreach (var p in patterns) both.Append(p).Append(' ').Append(p.ToUpperInvariant()).Append(' '); // helpers match case-sensitively
            string start = Plain(folder) && Directory.Exists(folder) ? folder.TrimEnd('/') + "/" : "";
            string line, arguments = Path.GetFileName(tool) == "zenity"
                ? "--file-selection --title=\"" + title + "\" --file-filter=\"" + label + " | " + both.ToString().Trim() + "\"" + (start.Length > 0 ? " --filename=\"" + start + "\"" : "")
                : "--title \"" + title + "\" --getopenfilename \"" + (start.Length > 0 ? start : Environment.GetEnvironmentVariable("HOME") + "/") + "\" \"" + both.ToString().Trim() + "\"";
            bool ok = Run(tool, arguments, out line);
            path = line; if (!ok) failed = true; return ok;
        }

        static bool LinuxSave(string title, string filter, string folder, string name, out string path)
        {
            string label; var patterns = Patterns(filter, out label);
            string start = (Plain(folder) && Directory.Exists(folder) ? folder.TrimEnd('/') : Environment.GetEnvironmentVariable("HOME") ?? "") + "/" + (Plain(name) ? name : "");
            string line, arguments = Path.GetFileName(tool) == "zenity"
                ? "--file-selection --save --confirm-overwrite --title=\"" + title + "\" --file-filter=\"" + label + " | " + string.Join(" ", patterns) + "\" --filename=\"" + start + "\""
                : "--title \"" + title + "\" --getsavefilename \"" + start + "\" \"" + string.Join(" ", patterns) + "\"";
            bool ok = Run(tool, arguments, out line);
            path = line; if (!ok) failed = true; return ok;
        }
    }
}
