using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace LiveryStudio
{
    // The system's own "open file" dialog, brought to the front: the Windows common dialog, zenity or kdialog on Linux,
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
                    case RuntimePlatform.WindowsPlayer: return true;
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
                    case RuntimePlatform.WindowsPlayer: return WindowsOpen(title, filter, folder, out path);
                    case RuntimePlatform.OSXPlayer: return MacOpen(title, filter, folder, out path);
                    default: return LinuxOpen(title, filter, folder, out path);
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
        [DllImport("comdlg32.dll")] static extern int CommDlgExtendedError();
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);

        const int FileMustExist = 0x1000, PathMustExist = 0x800, NoChangeDir = 8, HideReadOnly = 4, Explorer = 0x80000, EnableHook = 0x20, Chars = 2048;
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

        static bool WindowsOpen(string title, string filter, string folder, out string path)
        {
            path = null;
            IntPtr buffer = Marshal.AllocHGlobal(Chars * 2);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                IntPtr owner = GetActiveWindow(); if (owner == IntPtr.Zero) owner = Process.GetCurrentProcess().MainWindowHandle;
                var data = new OpenFileName
                {
                    structSize = Marshal.SizeOf(typeof(OpenFileName)), owner = owner,
                    filter = filter.Replace('|', '\0') + "\0\0", filterIndex = 1, file = buffer, maxFile = Chars,
                    initialDir = !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null,
                    title = title, hook = Marshal.GetFunctionPointerForDelegate(hook),
                    flags = FileMustExist | PathMustExist | NoChangeDir | HideReadOnly | Explorer | EnableHook
                };
                if (GetOpenFileName(ref data)) { path = Marshal.PtrToStringUni(buffer); return true; }
                if (CommDlgExtendedError() == 0) return true;
                failed = true; return false;
            }
            finally { Marshal.FreeHGlobal(buffer); }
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
    }
}
