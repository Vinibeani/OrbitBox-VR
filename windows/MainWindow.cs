// The window: navigation and the six pages. What happens is in Engine.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace OrbitBox
{
    sealed class MainWindow : Window
    {
        static readonly string[] Pages = { "home", "performance", "tracking", "video", "settings", "about" };

        readonly Engine engine = new Engine();
        // What the open page keeps up to date; emptied when another one opens.
        readonly List<Action> live = new List<Action>();
        readonly Wheel wheel;
        Settings S { get { return engine.Settings; } }
        IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        string page = "home";
        readonly StackPanel body = new StackPanel { MaxWidth = 720, Margin = new Thickness(36, 28, 36, 28) };
        ScrollViewer scroll;
        Border nav;
        TextBlock wordmark;
        TextBlock hotkeyState;
        bool hotkeyWorks, offeredTrust;

        public MainWindow(bool minimized)
        {
            Title = "OrbitBox VR";
            Width = 1040;
            Height = 720;
            MinWidth = 720;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (minimized) WindowState = WindowState.Minimized;
            Look.Prepare(this);
            wheel = new Wheel(engine);
            Build();

            engine.Changed += Refresh;
            engine.PhoneChanged += () =>
            {
                // A control the user holds must not be replaced under the mouse.
                if ((page == "tracking" || page == "video") && Mouse.LeftButton != MouseButtonState.Pressed) Open(page);
            };
            SourceInitialized += (s, e) =>
            {
                HwndSource.FromHwnd(Handle).AddHook(OnMessage);
                RegisterHotkey();
            };
            Loaded += (s, e) => { engine.Start(); wheel.Start(); };
            Activated += (s, e) => Refresh();
            Deactivated += (s, e) => Refresh();
            StateChanged += (s, e) => Refresh();
            SizeChanged += (s, e) => Narrow(e.NewSize.Width < 900);
            Closed += (s, e) => { engine.Close(); HotKey.Unregister(Handle); };
        }

        IntPtr OnMessage(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == HotKey.Message) engine.Recenter(RecenterCommand.Yaw);
            return IntPtr.Zero;
        }

        void Refresh()
        {
            foreach (Action update in live.ToArray()) update();
            string stranger = engine.Stranger;
            if (stranger == null) offeredTrust = false;
            else if (!offeredTrust && IsVisible)
            {
                offeredTrust = true;
                // Out of the event that brought the news, which must not wait for the answer.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Ui.Ask(L.T("Um celular na sua rede quer receber a imagem deste computador:\n\n",
                        "A phone on your network wants to receive this computer's image:\n\n") + stranger
                        + L.T("\n\nÉ o seu?", "\n\nIs it yours?"))) engine.Trust();
                }));
            }
        }

        // ---- Frame ----

        static string IconOf(string page)
        {
            switch (page)
            {
                case "home": return "\uE80F";
                case "performance": return "\uE9D9";
                case "tracking": return "\uE7AD";
                case "video": return "\uE714";
                case "settings": return "\uE713";
                default: return "\uE946";
            }
        }

        static string TitleOf(string page)
        {
            switch (page)
            {
                case "home": return L.T("Início", "Home");
                case "performance": return L.T("Desempenho", "Performance");
                case "tracking": return L.T("Rastreamento", "Tracking");
                case "video": return L.T("Vídeo", "Video");
                case "settings": return L.T("Configurações", "Settings");
                default: return L.T("Sobre", "About");
            }
        }

        /// <summary>Everything again: first start, and when language or theme change.</summary>
        void Build()
        {
            L.Use(S.Language);
            Look.Use(S.Theme);
            var items = new StackPanel();
            wordmark = Look.Gauge("OrbitBox VR", 19);
            wordmark.Margin = new Thickness(12, 0, 0, 0);
            wordmark.TextWrapping = TextWrapping.NoWrap;
            var brand = Look.Line(Look.Mark(38), wordmark);
            brand.Margin = new Thickness(17, 20, 0, 22);
            items.Children.Add(brand);
            foreach (string name in Pages)
            {
                string target = name;
                var item = new RadioButton { Content = TitleOf(name), Tag = IconOf(name), IsChecked = name == page, GroupName = "pages" };
                item.SetResourceReference(StyleProperty, "Nav");
                AutomationProperties.SetName(item, TitleOf(name));
                item.Checked += (s, e) => Open(target);
                items.Children.Add(item);
            }
            nav = new Border { Child = items, BorderThickness = new Thickness(0, 0, 1, 0), ClipToBounds = true };
            nav.SetResourceReference(Border.BackgroundProperty, "Surface");
            nav.SetResourceReference(Border.BorderBrushProperty, "Line");

            if (body.Parent != null) ((ScrollViewer)body.Parent).Content = null;
            scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            var layout = new DockPanel();
            DockPanel.SetDock(nav, Dock.Left);
            layout.Children.Add(nav);
            var status = Status();
            DockPanel.SetDock(status, Dock.Bottom);
            layout.Children.Add(status);
            var update = UpdateBar();
            DockPanel.SetDock(update, Dock.Bottom);
            layout.Children.Add(update);
            layout.Children.Add(scroll);
            Content = layout;
            Narrow(ActualWidth > 0 && ActualWidth < 900);
            Open(page);
        }

        void Narrow(bool narrow)
        {
            nav.Width = narrow ? 72 : 212;
            wordmark.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The last thing that happened, on every page.</summary>
        Border Status()
        {
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var text = Look.Text("", "Text", 13);
            AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
            var line = new DockPanel { Margin = new Thickness(36, 11, 36, 11) };
            line.Children.Add(dot);
            line.Children.Add(text);
            var bar = new Border { Child = line, BorderThickness = new Thickness(0, 1, 0, 0), Visibility = Visibility.Collapsed };
            bar.SetResourceReference(Border.BorderBrushProperty, "Line");
            bar.SetResourceReference(Border.BackgroundProperty, "Surface");
            engine.Changed += () =>
            {
                if (engine.Message == null) return;
                bar.Visibility = Visibility.Visible;
                if (text.Text != engine.Message) text.Text = engine.Message;
                dot.SetResourceReference(Shape.FillProperty, engine.MessageGood == null ? "Accent" : engine.MessageGood.Value ? "Good" : "Bad");
            };
            return bar;
        }

        /// <summary>Offers the version found on GitHub, on every page.</summary>
        Border UpdateBar()
        {
            var text = Look.Text("", "Text");
            text.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
            Button install = Look.Button("", async () => { if (await engine.InstallUpdate()) Close(); }, "Primary");
            install.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(install, Dock.Right);
            var line = new DockPanel { Margin = new Thickness(36, 11, 36, 11) };
            line.Children.Add(install);
            line.Children.Add(text);
            var bar = new Border { Child = line, BorderThickness = new Thickness(0, 1, 0, 0) };
            bar.SetResourceReference(Border.BorderBrushProperty, "Line");
            bar.SetResourceReference(Border.BackgroundProperty, "Surface");
            Action show = () =>
            {
                bar.Visibility = engine.Update == null ? Visibility.Collapsed : Visibility.Visible;
                if (engine.Update == null) return;
                string words = L.T("O OrbitBox VR ", "OrbitBox VR ") + engine.Update.Version + L.T(" está disponível. ", " is available. ")
                    + (engine.SteamVrRunning ? L.T("Encerre o SteamVR para atualizar.", "Close SteamVR to update.")
                        : L.T("Seus ajustes são mantidos.", "Your settings are kept."));
                if (text.Text != words) text.Text = words; // read aloud only when it changes
                install.Content = engine.UpdatePercent == null ? L.T("Atualizar", "Update")
                    : L.T("Baixando, ", "Downloading, ") + engine.UpdatePercent + " %";
                install.IsEnabled = !engine.Busy && !engine.SteamVrRunning;
            };
            engine.Changed += show;
            show();
            return bar;
        }

        void Open(string name)
        {
            double position = name == page ? scroll.VerticalOffset : 0;
            page = name;
            live.Clear();
            hotkeyState = null;
            body.Children.Clear();
            switch (page)
            {
                case "home": Home(); break;
                case "performance": Performance(); break;
                case "tracking": Tracking(); break;
                case "video": Video(); break;
                case "settings": General(); break;
                default: About(); break;
            }
            Refresh();
            scroll.ScrollToVerticalOffset(position);
        }

        T Add<T>(T element, double top = 0) where T : FrameworkElement
        {
            element.Margin = new Thickness(0, top, 0, 0);
            body.Children.Add(element);
            return element;
        }

        void Header(string text)
        {
            AutomationProperties.SetHeadingLevel(Add(Look.Gauge(text, 30)), AutomationHeadingLevel.Level1);
        }

        void Section(string text)
        {
            AutomationProperties.SetHeadingLevel(Add(Look.Gauge(text, 19), 34), AutomationHeadingLevel.Level2);
        }

        // ---- Home ----

        void Home()
        {
            var title = Add(Look.Gauge("", 30));
            var detail = Add(Look.Text("", "Muted", 15), 6);

            var orbit = new Orbit { Height = 226 };
            AutomationProperties.SetName(orbit, L.T("Conexão entre o computador e o celular", "Connection between computer and phone"));
            Add(orbit, 22);

            var names = new Grid();
            foreach (double width in new[] { 28, 44, 28.0 })
                names.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            var pc = Body(names, 0);
            var phone = Body(names, 2);
            var path = Look.Text("", "Muted", 13);
            path.TextAlignment = TextAlignment.Center;
            Grid.SetColumn(path, 1);
            names.Children.Add(path);
            Add(names, 4);

            var main = Look.Button("", () => { if (engine.Link == Link.Streaming) engine.Recenter(RecenterCommand.Yaw); else engine.Connect(); }, "Primary");
            main.MinWidth = 190;
            main.IsDefault = true;
            var recenter = Look.Button(L.T("Centralizar visão", "Recenter view"), () => engine.Recenter(RecenterCommand.Yaw), "Large");
            var part = Look.Button(L.T("Desconectar", "Disconnect"), () => engine.Disconnect(), "Large");
            var stop = Look.Button(L.T("Encerrar SteamVR", "Close SteamVR"), () => engine.CloseSteamVr(), "Large");
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (Button b in new[] { main, recenter, part, stop })
            {
                b.Margin = new Thickness(5);
                buttons.Children.Add(b);
            }
            Add(buttons, 26);

            var choice = Look.Choice(new[] { "usb", "wifi" }, new[] { L.T("Cabo USB", "USB cable"), "Wi-Fi" }, S.Transport, engine.SetTransport);
            AutomationProperties.SetName(choice, L.T("Tipo de conexão", "Connection type"));
            choice.HorizontalAlignment = HorizontalAlignment.Center;
            Add(choice, 22);
            var advice = Add(Look.Text("", "Muted", 13), 10);
            advice.TextAlignment = TextAlignment.Center;

            live.Add(() =>
            {
                Link link = engine.Link;
                bool streaming = link == Link.Streaming;
                switch (link)
                {
                    case Link.Streaming:
                        title.Text = L.T("Transmitindo para o celular", "Streaming to the phone");
                        detail.Text = L.T("Coloque o celular no visor. Para corrigir a direção, use ", "Put the phone in the viewer. To fix the direction, use ")
                            + (S.HotkeyEnabled ? HotKey.Name(S) : L.T("Centralizar visão", "Recenter view")) + ".";
                        break;
                    case Link.Connecting:
                        title.Text = L.T("Conectando ao celular", "Connecting to the phone");
                        detail.Text = L.T("A imagem aparece em alguns segundos.", "The image appears in a few seconds.");
                        break;
                    case Link.Searching:
                        title.Text = L.T("Procurando o celular", "Looking for the phone");
                        detail.Text = engine.Wired ? engine.PhoneOnCable ? L.T("Abrindo o app no celular.", "Opening the app on the phone.") : engine.PhoneProblem()
                            : L.T("Abra o OrbitBox VR no celular, na mesma rede Wi-Fi, e toque em Entrar em VR.",
                                "Open OrbitBox VR on the phone, on the same Wi-Fi network, and tap Enter VR.");
                        break;
                    case Link.Opening:
                        title.Text = L.T("Abrindo o SteamVR", "Opening SteamVR");
                        detail.Text = L.T("Na primeira vez ele reinicia sozinho uma vez.", "The first time it restarts once by itself.");
                        break;
                    default:
                        title.Text = engine.SteamVrInstalled ? L.T("Pronto para entrar em VR", "Ready for VR") : L.T("Falta o SteamVR", "SteamVR is missing");
                        detail.Text = !engine.SteamVrInstalled ? L.T("Instale o SteamVR pela Steam. É grátis.", "Install SteamVR from Steam. It is free.")
                            : !engine.Wired || engine.PhoneOnCable ? L.T("Iniciar VR abre o SteamVR e conecta o celular.", "Start VR opens SteamVR and connects the phone.")
                            : engine.PhoneProblem();
                        break;
                }
                orbit.Show(engine.SteamVrRunning, streaming || engine.PhoneOnCable,
                    streaming ? 1 : link == Link.Connecting ? .75 : link == Link.Searching ? .5 : link == Link.Opening ? .25 : 0,
                    streaming, IsActive && WindowState != WindowState.Minimized);
                pc(L.T("Este computador", "This computer"), engine.SteamVrText);
                phone(engine.PhoneName, engine.PhoneText);
                double[] latency = engine.Latency;
                path.Text = !streaming ? "" : (engine.StreamingByCable ? L.T("Por cabo USB", "Over USB cable") : L.T("Por Wi-Fi", "Over Wi-Fi"))
                    + (latency == null ? "" : L.T(", atraso de ", ", ") + latency[0].ToString("0") + L.T(" ms", " ms latency"));

                main.Content = streaming ? L.T("Centralizar visão", "Recenter view") : engine.Busy ? L.T("Aguarde…", "Please wait…") : L.T("Iniciar VR", "Start VR");
                main.IsEnabled = !engine.Busy;
                recenter.Visibility = streaming ? Visibility.Collapsed : Visibility.Visible;
                recenter.IsEnabled = engine.PhoneOnCable;
                part.Visibility = streaming || link == Link.Connecting || link == Link.Searching ? Visibility.Visible : Visibility.Collapsed;
                stop.Visibility = engine.SteamVrRunning ? Visibility.Visible : Visibility.Collapsed;
                advice.Text = engine.Wired ? L.T("O cabo tem menos atraso e mantém o celular carregado.", "The cable has less delay and keeps the phone charged.")
                    : L.T("Prefira Wi-Fi de 5 GHz, com o computador ligado ao roteador por cabo.", "Prefer 5 GHz Wi-Fi, with the computer wired to the router.");
            });
        }

        /// <summary>Name and state under one end of the ring; the result changes both.</summary>
        static Action<string, string> Body(Grid grid, int column)
        {
            var name = Look.Text("", "Text", 15);
            name.FontWeight = FontWeights.SemiBold;
            var state = Look.Text("", "Muted", 13);
            name.TextAlignment = state.TextAlignment = TextAlignment.Center;
            var words = new StackPanel();
            words.Children.Add(name);
            words.Children.Add(state);
            Grid.SetColumn(words, column);
            grid.Children.Add(words);
            return (n, s) => { name.Text = n; state.Text = s; };
        }

        // ---- Performance ----

        static string Number(double value) { return double.IsNaN(value) ? "—" : value.ToString("0"); }

        TextBlock Measure(string name, string help)
        {
            var value = Look.Gauge("—", 20);
            value.TextAlignment = TextAlignment.Right;
            body.Children.Add(Look.Row(name, help, value));
            return value;
        }

        void Performance()
        {
            Header(L.T("Desempenho", "Performance"));
            var lead = Add(Look.Text("", "Muted", 15), 6);

            var total = Add(Look.Gauge("—", 54), 26);
            Add(Look.Text(L.T("do movimento da cabeça até a imagem na tela do celular", "from the head's movement to the image on the phone's screen"), "Muted"), 0);

            // The way of a frame, each part as wide as the time it takes.
            string[] parts = L.English ? new[] { "Game", "Encoding", "Network", "Decoding", "Screen" }
                : new[] { "Jogo", "Codificação", "Rede", "Decodificação", "Tela" };
            string[] colours = { "Track", "Accent", "Violet", "Text", "Muted" };
            var bar = new Grid { Height = 14 };
            var legend = new WrapPanel();
            var times = new TextBlock[5];
            for (int i = 0; i < 5; i++)
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var piece = new Border { Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0), CornerRadius = new CornerRadius(3) };
                piece.SetResourceReference(Border.BackgroundProperty, colours[i]);
                Grid.SetColumn(piece, i);
                bar.Children.Add(piece);
                var key = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3) };
                key.SetResourceReference(Border.BackgroundProperty, colours[i]);
                times[i] = Look.Gauge("", 15);
                var item = Look.Line(key, Look.Text(parts[i], "Muted", 13), times[i]);
                item.Margin = new Thickness(0, 0, 24, 6);
                legend.Children.Add(item);
            }
            Add(bar, 22);
            Add(legend, 14);

            Section(L.T("Imagem", "Image"));
            var fps = Measure(L.T("Quadros por segundo", "Frames per second"), L.T("Exibidos no celular e produzidos no computador", "Shown on the phone and produced on the computer"));
            var dropped = Measure(L.T("Quadros perdidos", "Dropped frames"), L.T("Por segundo, entre o computador e o celular", "Per second, between computer and phone"));
            var resolution = Measure(L.T("Resolução", "Resolution"), L.T("De cada olho", "For each eye"));
            var codec = Measure(L.T("Compressão", "Codec"), null);
            Section(L.T("Transmissão", "Streaming"));
            var bitrate = Measure(L.T("Taxa de dados", "Bitrate"), null);
            var packets = Measure(L.T("Pacotes perdidos", "Lost packets"), L.T("Desde o início da conexão", "Since the connection started"));
            var spread = Measure(L.T("Variação do atraso", "Latency spread"), L.T("95 % e 99 % dos quadros ficam abaixo destes valores", "95% and 99% of the frames stay below these values"));
            var encoder = Measure(L.T("Uso do codificador da placa de vídeo", "Graphics card encoder use"), null);
            var traffic = Measure(L.T("Dados recebidos pelo celular", "Data received by the phone"), L.T("Contados pelo próprio celular, com ele no cabo", "Counted by the phone itself, while on the cable"));

            var load = new EncoderLoad();
            var every = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            Action read = () =>
            {
                if (WindowState == WindowState.Minimized) return;
                double? percent = load.Read();
                encoder.Text = percent == null ? "—" : percent.Value.ToString("0") + " %";
            };
            every.Tick += (s, e) => read();
            encoder.Loaded += (s, e) => every.Start();
            encoder.Unloaded += (s, e) => { every.Stop(); load.Dispose(); };

            live.Add(() =>
            {
                if (WindowState == WindowState.Minimized) return;
                double[] latency = engine.Latency, stages = engine.Stages;
                lead.Text = engine.Link == Link.Streaming ? L.T("Médias dos últimos quadros, atualizadas a cada segundo.", "Averages of the last frames, updated every second.")
                    : L.T("Os números aparecem durante a transmissão.", "Numbers appear while streaming.");
                total.Text = latency == null ? "—" : latency[0].ToString("0") + " ms";
                spread.Text = latency == null ? "—" : latency[1].ToString("0") + " / " + latency[2].ToString("0") + " ms";
                bar.Opacity = stages == null ? .25 : 1;
                for (int i = 0; i < 5; i++)
                {
                    bar.ColumnDefinitions[i].Width = new GridLength(stages == null ? 1 : Math.Max(.2, stages[i]), GridUnitType.Star);
                    times[i].Text = stages == null ? "" : stages[i].ToString("0.0") + " ms";
                }
                double shown = engine.Statistic("client_fps"), made = engine.Statistic("server_fps");
                fps.Text = double.IsNaN(shown) ? "—" : Number(shown) + " / " + Number(made);
                dropped.Text = Number(Math.Max(0, made - shown));
                int[] format = engine.Format;
                resolution.Text = format == null ? "—" : format[0] + " × " + format[1] + ", " + format[2] + " Hz";
                codec.Text = format == null ? "—" : new[] { "H.264", "HEVC", "AV1" }[Math.Min(2, format[3])];
                double rate = engine.Statistic("video_mbits_per_sec");
                bitrate.Text = double.IsNaN(rate) ? "—" : rate.ToString("0.0") + " Mbit/s";
                packets.Text = Number(engine.Statistic("packets_lost_total"));
                traffic.Text = engine.Traffic == null ? "—" : string.Format(L.T("cabo {0:0.0}, Wi-Fi {1:0.0} Mbit/s", "cable {0:0.0}, Wi-Fi {1:0.0} Mbit/s"),
                    engine.Traffic[0], engine.Traffic[1]);
            });
        }

        // ---- Settings kept by the phone ----

        string Phone(string key, string fallback)
        {
            string value;
            return engine.PhoneValues != null && engine.PhoneValues.TryGetValue(key, out value) ? value : fallback;
        }

        double PhoneNumber(string key, double fallback)
        {
            double value;
            return double.TryParse(Phone(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        /// <summary>One setting of the phone; without the cable it can be seen but not changed.</summary>
        void PhoneRow(string name, string help, FrameworkElement control)
        {
            control.IsEnabled = engine.PhoneValues != null;
            control.Opacity = engine.PhoneValues != null ? 1 : .5;
            body.Children.Add(Look.Row(name, help, control));
        }

        void PhoneHint()
        {
            if (engine.PhoneValues != null) return;
            Add(Look.Text(engine.PhoneOnCable
                ? L.T("Instale ou atualize o app com Iniciar VR para mudar estes ajustes daqui.", "Install or update the app with Start VR to change these settings from here.")
                : L.T("Estes ajustes ficam no celular. Ligue o cabo para mudá-los daqui, ou abra Ajustes no app.",
                    "These settings live on the phone. Plug in the cable to change them from here, or open Settings in the app."), "Muted"), 6);
        }

        FrameworkElement PhoneChoice(string key, string[] values, string[] names, string fallback)
        {
            return Look.Choice(values, names, Phone(key, fallback), v => engine.ChangePhone(key, v));
        }

        FrameworkElement PhoneRange(string key, double min, double max, double step, double fallback, Func<double, string> text)
        {
            return Look.Range(min, max, step, PhoneNumber(key, fallback), text,
                v => engine.ChangePhone(key, v.ToString(CultureInfo.InvariantCulture)));
        }

        // ---- Tracking ----

        void Tracking()
        {
            Header(L.T("Rastreamento", "Tracking"));
            Section(L.T("Centralizar a visão", "Recentering"));
            body.Children.Add(Look.Row(L.T("Centralizar agora", "Recenter now"),
                L.T("Só a direção serve para jogar sentado. Tudo também corrige a inclinação: olhe reto para a frente.",
                    "Direction only is right for seated games. Everything also fixes the tilt: look straight ahead."),
                Look.Line(Look.Button(L.T("Direção", "Direction"), () => engine.Recenter(RecenterCommand.Yaw)),
                    Look.Button(L.T("Tudo", "Everything"), () => engine.Recenter(RecenterCommand.Full)))));

            hotkeyState = Look.Text("", "Muted", 13);
            ShowHotkey();
            body.Children.Add(Look.Row(L.T("Atalho do teclado", "Keyboard shortcut"), hotkeyState, Look.Line(HotkeyField(),
                Look.Switch(S.HotkeyEnabled, on => { S.HotkeyEnabled = on; engine.Save(); RegisterHotkey(); }))));

            var button = Look.Button("", wheel.Learn);
            var forget = Look.Button(L.T("Remover", "Remove"), wheel.Forget, "Quiet");
            var wheelState = Look.Text("", "Muted", 13);
            body.Children.Add(Look.Row(L.T("Botão do volante ou controle", "Wheel or gamepad button"), wheelState, Look.Line(forget, button)));
            live.Add(() =>
            {
                button.Content = wheel.Learning ? L.T("Cancelar", "Cancel") : L.T("Escolher botão", "Choose button");
                forget.Visibility = S.JoystickButton >= 0 && !wheel.Learning ? Visibility.Visible : Visibility.Collapsed;
                wheelState.Text = wheel.Learning ? L.T("Aperte o botão desejado no volante ou controle.", "Press the button you want on the wheel or gamepad.")
                    : S.JoystickButton < 0 ? L.T("Nenhum botão escolhido.", "No button chosen.")
                    : string.Format(L.T("Botão {0} do controle {1}.", "Button {0} of controller {1}."), S.JoystickButton + 1, S.JoystickId + 1);
            });

            Section(L.T("Movimento da cabeça", "Head movement"));
            PhoneHint();
            var degrees = Look.Choice(new[] { 3, 6 }, new[] { "3DoF", "6DoF" }, 3, v => { });
            ((UIElement)((StackPanel)((Border)degrees).Child).Children[1]).IsEnabled = false;
            body.Children.Add(Look.Row(L.T("Graus de liberdade", "Degrees of freedom"),
                L.T("O celular mede para onde você olha (3DoF). 6DoF, que também segue a posição do corpo, precisa de um sensor que este sistema não tem.",
                    "The phone measures where you look (3DoF). 6DoF, which also follows your body's position, needs a sensor this system does not have."), degrees));
            string[] levels = { "0", "1", "2" };
            PhoneRow(L.T("Filtro de movimento", "Motion filter"),
                L.T("Suaviza o tremor da imagem. Forte acrescenta um pouco de atraso.", "Smooths a trembling image. Strong adds a little delay."),
                PhoneChoice("smooth", levels, new[] { L.T("Desligado", "Off"), L.T("Leve", "Light"), L.T("Forte", "Strong") }, "0"));
            PhoneRow(L.T("Correção de drift", "Drift correction"),
                L.T("Impede a visão de girar sozinha. Forte trava a direção com a cabeça parada.", "Keeps the view from turning by itself. Strong locks the direction while the head is still."),
                PhoneChoice("drift", levels, new[] { L.T("Desligada", "Off"), "Normal", L.T("Forte", "Strong") }, "1"));
            PhoneRow(L.T("Posição", "Position"), L.T("Em pé coloca os olhos a 1,5 m do chão.", "Standing puts your eyes 1.5 m above the floor."),
                PhoneChoice("posture", new[] { "seated", "standing" }, new[] { L.T("Sentado", "Seated"), L.T("Em pé", "Standing") }, "seated"));
            PhoneRow(L.T("Calibração do sensor", "Sensor calibration"),
                Phone("gyro", "0") == "1" ? L.T("Calibrado. Repita se a visão girar sozinha.", "Calibrated. Repeat it if the view turns by itself.")
                    : L.T("Deixe o celular parado na mesa por 3 segundos.", "Leave the phone still on a table for 3 seconds."),
                Look.Button(L.T("Calibrar", "Calibrate"), engine.CalibratePhone));
        }

        void RegisterHotkey()
        {
            if (S.HotkeyEnabled) hotkeyWorks = HotKey.Register(Handle, S);
            else HotKey.Unregister(Handle);
            ShowHotkey();
        }

        void ShowHotkey()
        {
            if (hotkeyState == null) return;
            hotkeyState.Text = !S.HotkeyEnabled ? L.T("Desligado.", "Off.") : hotkeyWorks ? L.T("Funciona dentro do jogo.", "Works inside the game.")
                : L.T("Outro programa já usa ", "Another program already uses ") + HotKey.Name(S) + L.T(". Escolha outra combinação.", ". Choose another combination.");
            hotkeyState.SetResourceReference(TextBlock.ForegroundProperty, S.HotkeyEnabled && !hotkeyWorks ? "Bad" : "Muted");
        }

        TextBox HotkeyField()
        {
            var keys = new TextBox { IsReadOnly = true, Width = 190, Text = HotKey.Name(S), TextAlignment = TextAlignment.Center };
            AutomationProperties.SetName(keys, L.T("Combinação de teclas", "Key combination"));
            // While the field has the focus the combination must reach it instead of recentering.
            keys.GotKeyboardFocus += (s, e) => { HotKey.Unregister(Handle); keys.Text = L.T("Aperte a combinação", "Press the keys"); };
            keys.LostKeyboardFocus += (s, e) => { keys.Text = HotKey.Name(S); RegisterHotkey(); };
            keys.PreviewKeyDown += (s, e) =>
            {
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                ModifierKeys with = Keyboard.Modifiers;
                if (key == Key.Tab && (with & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) return;
                e.Handled = true;
                if (key >= Key.LeftShift && key <= Key.RightAlt || key == Key.LWin || key == Key.RWin) return;
                bool function = key >= Key.F1 && key <= Key.F24;
                if (!function && (with & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
                {
                    keys.Text = L.T("Use com Ctrl ou Alt", "Use Ctrl or Alt");
                    return;
                }
                S.HotkeyModifiers = (int)(with & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift));
                S.HotkeyKey = KeyInterop.VirtualKeyFromKey(key);
                engine.Save();
                Keyboard.ClearFocus();
            };
            return keys;
        }

        // ---- Video ----

        void Video()
        {
            Header(L.T("Vídeo", "Video"));
            Section(L.T("Imagem", "Image"));
            Action<Action> set = change => { change(); engine.ApplySettings(true); };
            string[] qualities = { "light", "balanced", "sharp" };
            body.Children.Add(Look.Row(L.T("Qualidade", "Quality"),
                L.T("Leve exige menos da placa de vídeo e da rede. Nítida pede cabo ou Wi-Fi rápido.", "Light asks less of graphics card and network. Sharp wants the cable or fast Wi-Fi."),
                Look.Choice(qualities, new[] { L.T("Leve", "Light"), L.T("Equilibrada", "Balanced"), L.T("Nítida", "Sharp") }, S.Quality,
                    v => { set(() => S.Quality = v); Open("video"); })));
            body.Children.Add(Look.Row(L.T("Resolução", "Resolution"), L.T("Em relação à tela do celular.", "Relative to the phone's screen."),
                Look.Range(40, 150, 5, S.ResolutionPercent, v => v + " %", v => set(() => S.ResolutionPercent = (int)v))));
            body.Children.Add(Look.Row(L.T("Taxa de dados", "Bitrate"), L.T("Mais dados, menos manchas em cenas rápidas.", "More data, fewer smudges in fast scenes."),
                Look.Range(5, 200, 5, S.BitrateMbps, v => v + " Mbit/s", v => set(() => S.BitrateMbps = (int)v))));
            body.Children.Add(Look.Row(L.T("Taxa de atualização", "Refresh rate"), L.T("O celular precisa ter tela com a mesma taxa.", "The phone's screen must support the same rate."),
                Look.Choice(new[] { 60, 72, 90, 120 }, new[] { "60 Hz", "72 Hz", "90 Hz", "120 Hz" }, S.Fps, v => set(() => S.Fps = v))));
            body.Children.Add(Look.Row(L.T("Compressão", "Codec"), L.T("H.264 funciona em qualquer celular. HEVC dá mais nitidez com os mesmos dados.", "H.264 works on any phone. HEVC is sharper with the same data."),
                Look.Choice(new[] { "H264", "Hevc" }, new[] { "H.264", "HEVC" }, S.Codec, v => set(() => S.Codec = v))));
            body.Children.Add(Look.Row(L.T("Som no celular", "Sound on the phone"), L.T("Envia o som do computador junto com a imagem.", "Sends the computer's sound with the image."),
                Look.Switch(S.GameAudio, on => set(() => S.GameAudio = on))));

            Section(L.T("Lentes", "Lenses"));
            PhoneHint();
            bool own = Phone("lens", "0") == "1";
            var measures = new StackPanel { IsEnabled = own && engine.PhoneValues != null };
            measures.Opacity = measures.IsEnabled ? 1 : .5;
            PhoneRow(L.T("Usar minhas medidas", "Use my own measurements"),
                L.T("Desligado, valem as do código QR do visor. O resultado aparece na hora no celular.", "Off, those of the viewer's QR code apply. The phone shows the result at once."),
                Look.Switch(own, on =>
                {
                    engine.ChangePhone("lens", on ? "1" : "0");
                    measures.IsEnabled = on;
                    measures.Opacity = on ? 1 : .5;
                }));
            Func<double, string> mm = v => v.ToString("0") + " mm", plain = v => v.ToString("0.00");
            measures.Children.Add(Look.Row(L.T("Distância entre as lentes (IPD)", "Distance between the lenses (IPD)"),
                L.T("Ajuste até as duas imagens virarem uma só.", "Adjust until the two images become one."), PhoneRange("ipd", 50, 75, 1, 60, mm)));
            measures.Children.Add(Look.Row(L.T("Da lente até a tela", "From lens to screen"), null, PhoneRange("screen", 25, 70, 1, 42, mm)));
            measures.Children.Add(Look.Row(L.T("Campo de visão de cada lado", "Field of view per side"), null, PhoneRange("fov", 30, 60, 1, 40, v => v.ToString("0") + "°")));
            measures.Children.Add(Look.Row(L.T("Distorção k1", "Distortion k1"), L.T("Mude se as linhas retas parecem curvas.", "Change it if straight lines look curved."), PhoneRange("k1", 0, 1, .01, .441, plain)));
            measures.Children.Add(Look.Row(L.T("Distorção k2", "Distortion k2"), L.T("Faz o mesmo nas bordas.", "Does the same near the edges."), PhoneRange("k2", 0, 1, .01, .156, plain)));
            measures.Children.Add(Look.Row(L.T("Celular centralizado no visor", "Phone centered in the viewer"), L.T("Para visores com garra de mola.", "For viewers with a spring clamp."),
                Look.Switch(Phone("centered", "0") == "1", on => engine.ChangePhone("centered", on ? "1" : "0"))));
            body.Children.Add(measures);
        }

        // ---- Settings ----

        void General()
        {
            Header(L.T("Configurações", "Settings"));
            Section(L.T("Programa", "Program"));
            body.Children.Add(Look.Row(L.T("Iniciar com o Windows", "Start with Windows"), L.T("Abre minimizado.", "Opens minimized."),
                Look.Switch(Installation.StartsWithWindows, on => Installation.StartsWithWindows = on)));
            body.Children.Add(Look.Row(L.T("Idioma", "Language"), null, Look.Choice(new[] { "system", "pt", "en" },
                new[] { L.T("Igual ao Windows", "Same as Windows"), "Português", "English" }, S.Language, v => { S.Language = v; engine.Save(); Build(); })));
            body.Children.Add(Look.Row(L.T("Tema", "Theme"), null, Look.Choice(new[] { "system", "dark", "light" },
                new[] { L.T("Igual ao Windows", "Same as Windows"), L.T("Escuro", "Dark"), L.T("Claro", "Light") }, S.Theme, v => { S.Theme = v; engine.Save(); Build(); })));

            Section("Wi-Fi");
            var ip = new TextBox { Width = 160, Text = S.ManualIp };
            ip.LostKeyboardFocus += (s, e) => engine.SetManualIp(ip.Text);
            ip.KeyDown += (s, e) => { if (e.Key == Key.Enter) engine.SetManualIp(ip.Text); };
            body.Children.Add(Look.Row(L.T("Endereço do celular", "Phone's address"),
                L.T("Só se ele não for encontrado sozinho. O app mostra o número.", "Only if it is not found by itself. The app shows the number."), ip));
            var firewall = Look.Button("", () => { engine.AllowWifi(); Open("settings"); });
            firewall.Content = S.FirewallRuleAdded ? L.T("Remover regra", "Remove rule") : L.T("Liberar na rede local", "Allow on the local network");
            body.Children.Add(Look.Row("Firewall", L.T("O Windows pode barrar o celular. A regra vale só para a rede local.", "Windows may block the phone. The rule covers only the local network."), firewall));

            Section(L.T("Manutenção", "Maintenance"));
            bool published = BuildInfo.Repository != "";
            var found = Look.Text(published ? L.T("Você tem a versão ", "You have version ") + engine.Version + "."
                : L.T("Versão ", "Version ") + engine.Version + L.T(". O repositório ainda não foi publicado.", ". The repository is not published yet."), "Muted", 13);
            Button check = null;
            check = Look.Button(L.T("Procurar atualização", "Check for updates"), async () =>
            {
                check.IsEnabled = false;
                bool answered = await engine.CheckUpdate();
                check.IsEnabled = true;
                found.Text = !answered ? L.T("O GitHub não respondeu. Tente mais tarde.", "GitHub did not answer. Try later.")
                    : engine.Update == null ? L.T("Nenhuma versão mais nova foi encontrada. A sua é ", "No newer version was found. Yours is ") + engine.Version + "."
                    : L.T("A versão ", "Version ") + engine.Update.Version + L.T(" está disponível abaixo.", " is available below.");
            });
            check.IsEnabled = published;
            body.Children.Add(Look.Row(L.T("Atualizações", "Updates"), found, check));
            body.Children.Add(Look.Row(L.T("Diagnóstico", "Diagnostics"), L.T("Compara os arquivos instalados com os originais.", "Compares the installed files with the originals."),
                Look.Button(L.T("Verificar arquivos", "Check files"), engine.VerifyFiles)));
            body.Children.Add(Look.Row(L.T("Registros", "Logs"), L.T("Salva um arquivo no seu computador. Nada é enviado.", "Saves a file on your computer. Nothing is sent."),
                Look.Button(L.T("Exportar", "Export"), () =>
                {
                    var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "OrbitBoxVR-logs.zip", Filter = "Zip|*.zip" };
                    if (dialog.ShowDialog(this) == true) engine.Export(dialog.FileName);
                })));
            body.Children.Add(Look.Row(L.T("Versão anterior", "Previous version"), L.T("Desfaz a última atualização.", "Undoes the last update."),
                Look.Button(L.T("Voltar", "Go back"), () => { if (engine.Rollback()) Close(); })));
            body.Children.Add(Look.Row(L.T("Restaurar ajustes", "Restore settings"), L.T("Volta tudo ao original, aqui e no celular ligado ao cabo.", "Brings everything back to the original, here and on a phone on the cable."),
                Look.Button(L.T("Restaurar", "Restore"), () =>
                {
                    if (!Ui.Ask(L.T("Restaurar todos os ajustes?", "Restore every setting?"))) return;
                    engine.RestoreDefaults();
                    RegisterHotkey();
                    Build();
                })));
        }

        // ---- About ----

        static void OpenPage(string path)
        {
            Process.Start(new ProcessStartInfo("https://github.com/" + BuildInfo.Repository + path) { UseShellExecute = true });
        }

        void About()
        {
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(Look.Gauge("OrbitBox VR", 30));
            name.Children.Add(Look.Text(L.T("Versão ", "Version ") + engine.Version, "Muted", 15));
            name.Children.Add(Look.Text(L.T("Autor: ", "Author: ") + "Marcos Vinicius Beani de Oliveira", "Muted", 15));
            var top = Look.Line(Look.Mark(104), name);
            name.Margin = new Thickness(22, 0, 0, 0);
            Add(top);
            Add(Look.Text(L.T("Usa seu celular como visor do SteamVR, por cabo USB ou Wi-Fi. Livre, sem conta e sem enviar dados a ninguém.",
                "Uses your phone as a SteamVR headset, over USB cable or Wi-Fi. Free, without an account and without sending data to anyone."), "Text", 15), 22);
            if (BuildInfo.Repository != "")
                Add(Look.Line(Look.Button(L.T("Abrir no GitHub", "Open on GitHub"), () => OpenPage("")),
                    Look.Button(L.T("Relatar um problema", "Report a problem"), () => OpenPage("/issues")),
                    Look.Button(L.T("Perfil do autor", "Author's profile"), () => Process.Start(new ProcessStartInfo("https://github.com/Vinibeani") { UseShellExecute = true }))), 18);
            else Add(Look.Text(L.T("O repositório no GitHub ainda não foi publicado.", "The GitHub repository is not published yet."), "Muted"), 12);

            Section(L.T("Novidades", "What's new"));
            string changes = Path.Combine(engine.Folder, "CHANGELOG.md");
            if (File.Exists(changes))
                foreach (string line in Newest(File.ReadAllText(changes)))
                    if (line.StartsWith("- ")) Add(Look.Text("•  " + line.Substring(2)), 6);
                    else { var t = Add(Look.Text(line), 14); t.FontWeight = FontWeights.SemiBold; }
        }

        /// <summary>Headings and items of the first version in the change log.</summary>
        static IEnumerable<string> Newest(string markdown)
        {
            return Regex.Split(markdown, @"^## .*$", RegexOptions.Multiline).Skip(1).First()
                .Split('\n').Select(l => l.TrimEnd('\r'))
                .Aggregate(new List<string>(), (list, l) =>
                {
                    if (l.StartsWith("  ") && list.Count > 0) list[list.Count - 1] += " " + l.Trim(); // wrapped item
                    else if (l != "") list.Add(l.Replace("### ", "").Replace("`", "").Replace("**", ""));
                    return list;
                });
        }
    }

    /// <summary>Recentering with a button of a wheel or gamepad.</summary>
    sealed class Wheel
    {
        readonly Engine engine;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        readonly ButtonEdge button = new ButtonEdge();
        int[] before;
        public bool Learning { get; private set; }

        public Wheel(Engine engine)
        {
            this.engine = engine;
            timer.Tick += (s, e) => Poll();
        }

        public void Start() { timer.Start(); }

        public void Learn()
        {
            Learning = !Learning;
            before = Enumerable.Range(0, 16).Select(i => Joystick.Buttons(i)).ToArray();
            Say();
        }

        public void Forget()
        {
            engine.Settings.JoystickId = engine.Settings.JoystickButton = -1;
            engine.Save();
            Say();
        }

        void Say()
        {
            engine.Say(Learning ? L.T("Esperando um botão…", "Waiting for a button…") : engine.Settings.JoystickButton < 0
                ? L.T("Nenhum botão de volante em uso.", "No wheel button in use.") : L.T("Botão do volante guardado.", "Wheel button saved."), null);
        }

        void Poll()
        {
            Settings s = engine.Settings;
            if (Learning)
            {
                for (int id = 0; id < 16; id++)
                {
                    int pressed = Joystick.Buttons(id);
                    int fresh = pressed & ~before[id];
                    before[id] &= pressed;
                    if (fresh == 0) continue;
                    s.JoystickId = id;
                    s.JoystickButton = Enumerable.Range(0, 32).First(b => (fresh >> b & 1) != 0);
                    Learning = false;
                    button.Pressed(true, DateTime.UtcNow); // choosing is not recentering
                    engine.Save();
                    Say();
                    return;
                }
            }
            else if (s.JoystickButton >= 0 && button.Pressed(
                (Joystick.Buttons(s.JoystickId) >> s.JoystickButton & 1) != 0, DateTime.UtcNow))
                engine.Recenter(RecenterCommand.Yaw);
        }
    }
}
