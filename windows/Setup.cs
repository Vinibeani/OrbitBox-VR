// OrbitBoxVR-Setup.exe: everything OrbitBox VR needs on the PC, except Steam, SteamVR and the GPU driver.
// Installs for the current user, so Windows does not ask for an administrator.
//   --quiet        no window and no shortcut on the desktop; exit code 0 when installed
//   --update <folder>  started by the program itself: waits for it to close, updates that folder and
//                  opens it again; asks nothing
//   --files-only   with one of the two: nothing outside the folder (no Start menu, no uninstall entry)
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

[assembly: AssemblyTitle("Instalador do OrbitBox VR")]
[assembly: AssemblyProduct("OrbitBox VR")]

namespace OrbitBox
{
    static class Setup
    {
        static string root = Installation.Root;

        [STAThread]
        static int Main(string[] args)
        {
            bool update = args.Length > 1 && args[0] == "--update";
            if (update) root = args[1];
            // A copy in another folder must not take over the installed one's shortcut.
            bool addToWindows = !args.Contains("--files-only") && string.Equals(root, Installation.Root, StringComparison.OrdinalIgnoreCase);
            if (args.Contains("--quiet"))
            {
                try { Install(false, addToWindows); return 0; }
                catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
            }
            L.Use("system");
            var app = new Application();
            Look.Start(app);
            Look.Use("system");
            app.Run(new InstallWindow(update, addToWindows));
            return 0;
        }

        static void Install(bool desktopShortcut, bool addToWindows)
        {
            if (SteamVr.Running) throw new IOException(L.T("Feche o SteamVR e tente de novo.", "Close SteamVR and try again."));
            if (Runs(Installation.App(root), Installation.Exe))
                throw new IOException(L.T("Feche o OrbitBox VR e tente de novo.", "Close OrbitBox VR and try again."));
            // The companion ends by itself right after OrbitBox VR.
            for (int i = 0; i < 25 && Runs(Installation.App(root), Installation.CompanionExe); i++) Thread.Sleep(200);
            using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                Installation.Install(payload, root);
            Installation.ImportPhoneVr(root);
            if (addToWindows) Installation.AddToWindows(root, desktopShortcut);
        }

        static bool Runs(string folder, string exe)
        {
            return Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Any(p =>
            {
                try { return string.Equals(p.MainModule.FileName, Path.Combine(folder, exe), StringComparison.OrdinalIgnoreCase); }
                catch (Exception) { return false; } // ended meanwhile, or belongs to another user
            });
        }

        sealed class InstallWindow : Window
        {
            public InstallWindow(bool asked, bool addToWindows)
            {
                Title = L.T("Instalar o OrbitBox VR", "Install OrbitBox VR");
                SizeToContent = SizeToContent.WidthAndHeight;
                ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Look.Prepare(this);

                bool update = Directory.Exists(Installation.App(root));
                var mark = Look.Mark(92);
                var title = Look.Gauge(update ? L.T("Atualizar o OrbitBox VR", "Update OrbitBox VR") : L.T("Instalar o OrbitBox VR", "Install OrbitBox VR"), 27);
                title.Margin = new Thickness(0, 22, 0, 0);
                var text = Look.Text(update
                    ? L.T("Seus ajustes são mantidos. A versão atual fica guardada para você poder voltar.", "Your settings are kept. The current version is saved so that you can go back.")
                    : L.T("Só para o seu usuário do Windows. Não pede administrador.", "Only for your Windows user. No administrator needed."), "Muted");
                text.Margin = new Thickness(0, 8, 0, 0);
                var place = Look.Text(root, "Muted", 13);
                place.Margin = new Thickness(0, 16, 0, 0);
                var missing = Look.Text(L.T("O SteamVR não foi encontrado. Instale pela Steam antes de conectar.", "SteamVR was not found. Install it from Steam before connecting."), "Bad", 13);
                missing.Margin = new Thickness(0, 8, 0, 0);
                missing.Visibility = SteamVr.Dir != null ? Visibility.Collapsed : Visibility.Visible;
                var shortcut = Look.Switch(!asked, on => { });
                var desktop = Look.Row(L.T("Atalho na área de trabalho", "Desktop shortcut"), null, shortcut);
                desktop.Margin = new Thickness(0, 18, 0, 0);
                if (asked) desktop.Visibility = Visibility.Collapsed;

                Button install = null;
                install = Look.Button(update ? L.T("Atualizar", "Update") : L.T("Instalar", "Install"), async () =>
                {
                    install.IsEnabled = desktop.IsEnabled = false;
                    install.Content = L.T("Instalando…", "Installing…");
                    try
                    {
                        bool onDesktop = shortcut.IsChecked == true;
                        await Sta(() =>
                        {
                            for (int i = 0; asked && i < 75 && Runs(Installation.App(root), Installation.Exe); i++) Thread.Sleep(200);
                            Install(onDesktop, addToWindows);
                        });
                        Process.Start(Path.Combine(Installation.App(root), Installation.Exe));
                        Close();
                    }
                    catch (Exception error)
                    {
                        text.Text = L.T("Não foi instalado: ", "Not installed: ") + error.Message;
                        text.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
                        install.IsEnabled = desktop.IsEnabled = true;
                        install.Content = L.T("Tentar de novo", "Try again");
                    }
                }, "Primary");
                install.IsDefault = true;
                install.Margin = new Thickness(0, 24, 0, 0);

                var body = new StackPanel { Width = 420, Margin = new Thickness(40, 34, 40, 36) };
                mark.HorizontalAlignment = HorizontalAlignment.Left;
                foreach (UIElement item in new UIElement[] { mark, title, text, place, missing, desktop, install }) body.Children.Add(item);
                Content = body;
                if (asked) Loaded += (s, e) => install.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }

            /// <summary>Windows' shortcut object only works on this kind of thread.</summary>
            static Task Sta(Action work)
            {
                var done = new TaskCompletionSource<bool>();
                var thread = new Thread(() =>
                {
                    try { work(); done.SetResult(true); }
                    catch (Exception e) { done.SetException(e); }
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                return done.Task;
            }
        }
    }
}
