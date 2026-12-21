using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;

[assembly: AssemblyTitle("OrbitBox VR")]
[assembly: AssemblyProduct("OrbitBox VR")]

namespace OrbitBox
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr window, int how);
        const int Restore = 9; // SW_RESTORE

        [STAThread]
        static int Main(string[] args)
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            var settings = Settings.Load(Path.Combine(folder, Installation.SettingsFile));
            L.Use(settings.Language);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Look.Start(app);
            Look.Use(settings.Theme);
            if (args.Length == 3 && args[0] == "--rollback") return Rollback(args[1], int.Parse(args[2]));

            if (args.Contains("--after-steamvr")) return AfterSteamVr(folder);

            bool first;
            using (new Mutex(true, "OrbitBoxVR", out first))
            {
                if (!first)
                {
                    var self = Process.GetCurrentProcess();
                    var other = Process.GetProcessesByName(self.ProcessName).FirstOrDefault(p => p.Id != self.Id && p.MainWindowHandle != IntPtr.Zero);
                    if (args.Contains("--uninstall")) Ui.Tell(L.T("Feche o OrbitBox VR antes de desinstalar.", "Close OrbitBox VR before uninstalling."));
                    else if (other != null)
                    {
                        ShowWindow(other.MainWindowHandle, Restore);
                        SetForegroundWindow(other.MainWindowHandle);
                    }
                    return 1;
                }
                if (args.Contains("--uninstall")) return Uninstall(folder, args.Contains("--quiet"));
                string companion = Path.Combine(folder, Installation.CompanionExe);
                if (File.Exists(companion)) Process.Start(companion, Process.GetCurrentProcess().Id.ToString());
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.Run(new MainWindow(args.Contains("--minimized")));
                return 0;
            }
        }

        /// <summary>The window was closed before SteamVR: does what Engine.GuardSteam() would do.</summary>
        static int AfterSteamVr(string folder)
        {
            while (SteamVr.Running) Thread.Sleep(500);
            // A window opened meanwhile does this itself.
            bool alone;
            using (new Mutex(false, "OrbitBoxVR", out alone))
                if (alone) SteamVr.Unregister(folder);
            return 0;
        }

        static int Uninstall(string app, bool quiet)
        {
            if (!quiet && !Ui.Ask(L.T("Remover o OrbitBox VR deste computador?\n\nA Steam, o SteamVR e outros programas de VR"
                + " não são alterados. O app do celular é removido no próprio celular.",
                "Remove OrbitBox VR from this computer?\n\nSteam, SteamVR and other VR programs are not changed."
                + " The app on the phone is removed on the phone itself."))) return 1;
            if (SteamVr.Running)
            {
                if (!quiet) Ui.Tell(L.T("Feche o SteamVR e tente de novo.", "Close SteamVR and try again."));
                return 1;
            }
            try
            {
                if (SteamVr.Drivers.Exists) SteamVr.Drivers.Change(app, false);
                if (Settings.Load(Path.Combine(app, Installation.SettingsFile)).FirewallRuleAdded && !quiet)
                    Firewall.Change(null, false);
                Installation.RemoveFromWindows();
                Installation.DeleteFilesAfterExit(Path.GetDirectoryName(app));
                return 0;
            }
            catch (Exception e)
            {
                if (!quiet) Ui.Tell(L.T("A desinstalação não terminou: ", "Uninstalling did not finish: ") + e.Message);
                return 1;
            }
        }

        /// <summary>Runs from a copy outside the folder, which Windows keeps in place while in use.</summary>
        static int Rollback(string root, int running)
        {
            try { Process.GetProcessById(running).WaitForExit(10000); }
            catch (ArgumentException) { } // already closed
            // The companion ends right after it and has its file in use until then.
            foreach (var companion in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Installation.CompanionExe)))
                companion.WaitForExit(5000);
            try { Installation.Rollback(root); }
            catch (Exception e)
            {
                Ui.Tell(L.T("Não foi possível voltar à versão anterior: ", "Could not go back to the previous version: ") + e.Message);
                return 1;
            }
            Process.Start(Path.Combine(Installation.App(root), Installation.Exe));
            return 0;
        }
    }

    static class HotKey
    {
        public const int Message = 0x0312; // WM_HOTKEY
        const int NoRepeat = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr window, int id);

        /// <summary>False when another program already has the combination.</summary>
        public static bool Register(IntPtr window, Settings s)
        {
            Unregister(window);
            return RegisterHotKey(window, 1, s.HotkeyModifiers | NoRepeat, s.HotkeyKey);
        }
        public static void Unregister(IntPtr window) { UnregisterHotKey(window, 1); }

        public static string Name(Settings s)
        {
            return ((s.HotkeyModifiers & 2) != 0 ? "Ctrl + " : "") + ((s.HotkeyModifiers & 1) != 0 ? "Alt + " : "")
                + ((s.HotkeyModifiers & 4) != 0 ? "Shift + " : "") + KeyInterop.KeyFromVirtualKey(s.HotkeyKey);
        }
    }

    /// <summary>Wheels and gamepads through Windows' joystick API; the games keep full access.</summary>
    static class Joystick
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public int Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
        }
        [DllImport("winmm.dll")]
        static extern int joyGetPosEx(int id, ref Info info);

        /// <summary>One bit for each pressed button; 0 when there is no such device.</summary>
        public static int Buttons(int id)
        {
            var info = new Info { Size = Marshal.SizeOf(typeof(Info)), Flags = 0x80 }; // JOY_RETURNBUTTONS
            return joyGetPosEx(id, ref info) == 0 ? info.Buttons : 0;
        }
    }
}
