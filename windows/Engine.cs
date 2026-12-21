// Everything OrbitBox VR does while its window is open, without knowing what the window looks like:
// keeps phone and SteamVR connected, recenters and looks after settings and files.
// Runs on the window's thread; Changed tells the window to show the new state.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OrbitBox
{
    enum Link { Idle, Opening, Searching, Connecting, Streaming }

    sealed class Engine
    {
        const int BeaconPort = 9950;

        readonly string app = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        readonly string settingsFile, logFile;
        readonly Manifest manifest;
        readonly AlvrApi api = new AlvrApi();
        readonly Adb adb;
        readonly CancellationTokenSource closing = new CancellationTokenSource();

        public Settings Settings { get; private set; }
        public event Action Changed = () => { };
        /// <summary>The phone's own settings arrived or were changed on the phone.</summary>
        public event Action PhoneChanged = () => { };

        // Last known state of the world, refreshed by Watch() and by ALVR's events.
        AdbDevice[] devices = new AdbDevice[0];
        Dictionary<string, object> clients = new Dictionary<string, object>();
        Dictionary<string, object> statistics;
        object openvr;
        DateTime statisticsTime;
        readonly LatencyWindow latency = new LatencyWindow();
        readonly Backoff appStart = new Backoff();
        long cableBytes = -1, wifiBytes = -1;
        DateTime bytesTime;
        bool wanted, parted, listening, serverAnswers, restarting;
        DateTime opened; // when this program last opened SteamVR
        bool seen; // SteamVR ran since then
        readonly List<string> removed = new List<string>(); // trusted phones Disconnect() took out

        bool recentering;
        int waitingId;
        TaskCompletionSource<bool> answer;

        string phoneSerial;
        DateTime phoneAsked;
        readonly Dictionary<string, string> phonePending = new Dictionary<string, string>();
        bool phoneSending;

        public Engine()
        {
            settingsFile = Path.Combine(app, Installation.SettingsFile);
            logFile = Path.Combine(app, "orbitbox.log");
            Settings = Settings.Load(settingsFile);
            manifest = Manifest.Load(app);
            adb = new Adb(app);
            if (File.Exists(logFile) && new FileInfo(logFile).Length > 2000000) File.Delete(logFile);
        }

        public void Start() { Watch(); Listen(); Announce(); GuardSteam(); WatchUpdates(); }
        public void Close()
        {
            closing.Cancel();
            try
            {
                if (SteamVr.Running) Process.Start(System.Reflection.Assembly.GetEntryAssembly().Location, "--after-steamvr");
                else SteamVr.Unregister(app);
            }
            catch (Exception e) { Log(e.ToString()); }
        }

        // ---- What the window shows ----

        public string Version { get { return manifest == null ? BuildInfo.Version : manifest.orbitbox; } }
        public string AlvrVersion { get { return manifest == null ? "20.14.1" : manifest.alvr; } }
        public string Folder { get { return app; } }
        public string Message { get; private set; }
        public bool? MessageGood { get; private set; }
        public bool Busy { get; private set; }
        public bool SteamVrRunning { get; private set; }
        public bool SteamVrInstalled { get; private set; }
        public bool Wired { get { return Settings.Transport == "usb"; } }
        /// <summary>Mbit/s through cable and Wi-Fi as the phone counts them, or null.</summary>
        public double[] Traffic { get; private set; }
        /// <summary>What PcReceiver.kt answered, or null while the cable does not reach the app.</summary>
        public Dictionary<string, string> PhoneValues { get; private set; }

        AdbDevice Phone { get { return devices.FirstOrDefault(d => d.State == "device"); } }
        public bool PhoneOnCable { get { return Phone != null; } }

        static string ConnectionOf(object client) { return Json.At(client, "connection_state") as string; }

        /// <summary>Name of the device receiving video, or null.</summary>
        string Streaming
        {
            get { return clients.Where(c => ConnectionOf(c.Value) == "Streaming").Select(c => c.Key).FirstOrDefault(); }
        }

        public Link Link
        {
            get
            {
                if (Streaming != null) return Link.Streaming;
                if (clients.Values.Any(c => ConnectionOf(c) == "Connecting" || ConnectionOf(c) == "Connected"))
                    return Link.Connecting;
                if (parted || !wanted) return Link.Idle;
                return serverAnswers ? Link.Searching : SteamVrRunning || restarting || Busy ? Link.Opening : Link.Idle;
            }
        }

        public bool StreamingByCable { get { return Streaming == AlvrSession.WiredClient; } }

        /// <summary>A phone on the network that asks to connect and has not been accepted yet.</summary>
        public string Stranger
        {
            get
            {
                return Wired ? null : clients.Where(c => Equals(Json.At(c.Value, "trusted"), false))
                    .Select(c => c.Key).FirstOrDefault();
            }
        }

        public string SteamVrText
        {
            get
            {
                if (!SteamVrInstalled) return L.T("SteamVR não instalado", "SteamVR not installed");
                if (!SteamVrRunning) return L.T("SteamVR fechado", "SteamVR closed");
                if (serverAnswers) return L.T("SteamVR aberto", "SteamVR open");
                if (SteamVr.Blocked) return L.T("Desligado pelo SteamVR após falha", "Turned off by SteamVR after a crash");
                return L.T("SteamVR abrindo", "SteamVR starting");
            }
        }

        public string PhoneName
        {
            get
            {
                string name;
                return PhoneValues != null && PhoneValues.TryGetValue("name", out name)
                    ? name.Replace('_', ' ') : L.T("Celular", "Phone");
            }
        }

        public string PhoneText
        {
            get
            {
                if (Link == Link.Streaming)
                {
                    double battery = Statistic("battery_hmd");
                    return battery > 0 ? L.T("Bateria em ", "Battery at ") + battery + " %" : L.T("Recebendo imagem", "Receiving video");
                }
                if (PhoneOnCable) return L.T("Ligado pelo cabo", "Plugged in");
                return Wired ? L.T("Sem cabo de dados", "No data cable") : L.T("Abra o app no celular", "Open the app on the phone");
            }
        }

        /// <summary>One value of ALVR's summary; NaN without recent video.</summary>
        public double Statistic(string name)
        {
            if (Streaming == null || statistics == null || statisticsTime < DateTime.UtcNow.AddSeconds(-3)) return double.NaN;
            object value;
            return statistics.TryGetValue(name, out value) ? Convert.ToDouble(value) : double.NaN;
        }

        public double[] Latency { get { return Streaming == null ? null : latency.Percentiles(DateTime.UtcNow); } }
        public double[] Stages { get { return Latency == null ? null : latency.Stages(); } }

        /// <summary>Video format of the running SteamVR: width and height of each eye, Hz, codec number.</summary>
        public int[] Format
        {
            get
            {
                if (Streaming == null || openvr == null) return null;
                return new[] { "eye_resolution_width", "eye_resolution_height", "refresh_rate", "codec" }
                    .Select(n => Convert.ToInt32(Json.At(openvr, n) ?? 0)).ToArray();
            }
        }

        public void Say(string text, bool? good)
        {
            Message = text;
            MessageGood = good;
            Log(text);
            Changed();
        }

        // ---- Settings ----

        public void Save()
        {
            try { Settings.Save(settingsFile); }
            catch (Exception e) { Say(L.T("Não foi possível salvar os ajustes: ", "Could not save the settings: ") + e.Message, false); }
        }

        public async void ApplySettings(bool needsRestart)
        {
            Save();
            if (!serverAnswers) return; // written to session.json before SteamVR starts
            var values = AlvrSession.Values(Settings);
            if (parted) values.Add(AlvrSession.Discovery(false));
            bool ok = await api.SetValues(values);
            if (!parted) await api.ApplyClients(Settings);
            if (!ok) Say(L.T("O SteamVR não aceitou a mudança.", "SteamVR did not accept the change."), false);
            else if (needsRestart) Say(L.T("Guardado. Vale depois de encerrar o SteamVR e iniciar de novo.",
                "Saved. Takes effect after closing SteamVR and starting again."), null);
        }

        public void SetTransport(string transport)
        {
            Settings.Transport = transport;
            appStart.Reset();
            ApplySettings(false);
            Changed();
        }

        public void SetManualIp(string text)
        {
            IPAddress ip;
            text = text.Trim();
            if (text == Settings.ManualIp) return;
            if (text != "" && (!IPAddress.TryParse(text, out ip) || ip.AddressFamily != AddressFamily.InterNetwork
                || text.Split('.').Length != 4))
            {
                Say(L.T("Digite o endereço que o app mostra no celular, como 192.168.0.12.",
                    "Type the address the app shows on the phone, like 192.168.0.12."), false);
                return;
            }
            Settings.ManualIp = text;
            Say(text == "" ? L.T("O celular será procurado na rede.", "The phone will be looked for on the network.")
                : L.T("O celular será procurado em ", "The phone will be looked for at ") + text + ".", null);
            ApplySettings(false);
        }

        public void RestoreDefaults()
        {
            // What describes this computer is not a preference.
            Settings = new Settings { FirewallRuleAdded = Settings.FirewallRuleAdded, LastOperation = Settings.LastOperation };
            ApplySettings(false);
            if (PhoneValues != null) ChangePhone("reset", "1");
            Say(L.T("Ajustes restaurados.", "Settings restored."), true);
        }

        public void AllowWifi()
        {
            string steamVr = SteamVr.Dir;
            if (steamVr == null) { Ui.Tell(L.T("Instale o SteamVR primeiro.", "Install SteamVR first.")); return; }
            if (!Settings.FirewallRuleAdded && !Ui.Ask(L.T(
                "O Windows vai pedir permissão para criar uma regra que deixa o celular alcançar o SteamVR.\n\n"
                + "Só portas UDP 5353, 9943 e 9944, só na rede local e só em redes marcadas como privadas."
                + " A porta de comandos 8082 é bloqueada para outros aparelhos."
                + " A regra é removida na desinstalação.\n\nContinuar?",
                "Windows will ask for permission to create a rule that lets the phone reach SteamVR.\n\n"
                + "Only UDP ports 5353, 9943 and 9944, only on the local network and only on networks marked as private."
                + " Command port 8082 is blocked for other devices."
                + " Uninstalling removes the rule.\n\nContinue?"))) return;
            bool add = !Settings.FirewallRuleAdded;
            if (!Firewall.Change(steamVr, add))
            {
                Say(L.T("O firewall não foi alterado.", "The firewall was not changed."), false);
                return;
            }
            Settings.FirewallRuleAdded = add;
            Save();
            Say(add ? L.T("Celular liberado na rede local.", "Phone allowed on the local network.")
                : L.T("Regra do firewall removida.", "Firewall rule removed."), true);
        }

        // ---- The phone's own settings, through the cable ----

        async Task ReadPhone()
        {
            if (phoneSending || DateTime.UtcNow < phoneAsked.AddSeconds(PhoneValues == null ? 5 : 10)) return;
            phoneAsked = DateTime.UtcNow;
            SetPhone(await adb.Phone(phoneSerial, "get"));
        }

        static string Text(Dictionary<string, string> values)
        {
            return values == null ? ""
                : string.Join(",", values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Key + ":" + v.Value));
        }

        void SetPhone(Dictionary<string, string> values)
        {
            if (phoneSending || Text(values) == Text(PhoneValues)) return;
            PhoneValues = values;
            PhoneChanged();
        }

        /// <summary>Sends as fast as the cable takes it; a slider's middle positions may be skipped.</summary>
        public async void ChangePhone(string key, string value)
        {
            phonePending[key] = value;
            if (PhoneValues != null && key != "reset") PhoneValues[key] = value;
            if (phoneSending) return;
            phoneSending = true;
            Dictionary<string, string> now = null;
            try
            {
                while (phonePending.Count > 0)
                {
                    string text = string.Join(",", phonePending.Select(p => PhoneSettings.Write(p.Key, p.Value)));
                    phonePending.Clear();
                    now = await adb.Phone(phoneSerial, "set", text);
                }
            }
            catch (Exception e) { Log(e.ToString()); }
            finally { phoneSending = false; }
            if (now == null) Say(L.T("O celular não guardou o ajuste.", "The phone did not save the setting."), false);
            SetPhone(now);
        }

        public async void CalibratePhone()
        {
            Say(L.T("Deixe o celular parado na mesa por 3 segundos…", "Leave the phone still on a table for 3 seconds…"), null);
            var values = await adb.Phone(phoneSerial, "calibrate");
            string result = null;
            if (values != null)
            {
                values.TryGetValue("calibration", out result);
                values.Remove("calibration");
                SetPhone(values);
            }
            switch (result)
            {
                case "ok":
                    Say(L.T("Sensor calibrado.", "Sensor calibrated."), true);
                    break;
                case "moved":
                    Say(L.T("O celular se mexeu. Deixe na mesa e tente de novo.",
                        "The phone moved. Put it on a table and try again."), false);
                    break;
                case "unneeded":
                    Say(L.T("Este celular corrige o sensor sozinho.", "This phone corrects its sensor by itself."), null);
                    break;
                default:
                    Say(L.T("O sensor não respondeu. Abra o OrbitBox VR no celular e tente de novo.",
                        "The sensor did not answer. Open OrbitBox VR on the phone and try again."), false);
                    break;
            }
        }

        // ---- Connecting ----

        public async void Connect()
        {
            if (Busy) return;
            Busy = true;
            Changed();
            try
            {
                string problem = await Prepare();
                if (problem != null) { Say(problem, false); return; }
                wanted = true;
                parted = false;
                appStart.Reset();
                if (!SteamVr.Running)
                {
                    OpenSteamVr();
                    Say(L.T("Abrindo o SteamVR…", "Opening SteamVR…"), null);
                }
                else if (serverAnswers)
                {
                    foreach (string name in removed) await api.AddTrusted(name);
                    removed.Clear();
                    ApplySettings(false);
                    Say(L.T("Conectando ao celular…", "Connecting to the phone…"), null);
                }
                else Say(L.T("O SteamVR está aberto sem o OrbitBox VR. Encerre o SteamVR e inicie de novo.",
                    "SteamVR is open without OrbitBox VR. Close SteamVR and start again."), false);
            }
            catch (Exception e) { Log(e.ToString()); Say(L.T("Não foi possível conectar: ", "Could not connect: ") + e.Message, false); }
            finally { Busy = false; Changed(); }
        }

        /// <summary>Lets the phone go and keeps SteamVR open.</summary>
        public async void Disconnect()
        {
            wanted = false;
            parted = true;
            Say(L.T("Desconectando…", "Disconnecting…"), null);
            await api.SetValues(new[] { AlvrSession.Discovery(false) });
            foreach (var client in clients.ToArray())
            {
                if (client.Key != AlvrSession.WiredClient && client.Key != AlvrSession.ManualClient)
                {
                    if (ConnectionOf(client.Value) == "Disconnected") continue;
                    removed.Add(client.Key);
                }
                await api.UpdateClient(client.Key, "RemoveEntry");
            }
            Say(L.T("Celular desconectado. O SteamVR continua aberto.", "Phone disconnected. SteamVR is still open."), null);
        }

        public async void CloseSteamVr()
        {
            wanted = false;
            Busy = true;
            Say(L.T("Encerrando o SteamVR…", "Closing SteamVR…"), null);
            await SteamVr.Stop(api);
            Busy = false;
            Say(L.T("SteamVR encerrado.", "SteamVR closed."), null);
        }

        public async void Trust() { await api.UpdateClient(Stranger, "Trust"); }

        void OpenSteamVr()
        {
            AlvrSession.Prepare(Path.Combine(app, "session.json"), Settings);
            string error = SteamVr.Register(app);
            if (error != null) throw new InvalidOperationException(error);
            opened = DateTime.UtcNow;
            seen = false;
            SteamVr.Start();
        }

        /// <summary>
        /// Takes the driver out of SteamVR's list when SteamVR ends. Steam loads every listed driver
        /// 3 to 5 s later, and ALVR 20.14.1 crashes it there (ALVR #3205). Not earlier: games look
        /// for the headset in the same list. Apart from Watch(), which may wait for adb.
        /// </summary>
        async void GuardSteam()
        {
            while (!closing.IsCancellationRequested)
            {
                try
                {
                    bool running = SteamVr.Running;
                    if (running) seen = true;
                    if (SteamVr.MayUnlist(running, seen, DateTime.UtcNow - opened)) SteamVr.Unregister(app);
                }
                catch (Exception e) { Log(e.ToString()); }
                await Task.Delay(500);
            }
        }

        /// <summary>Returns what the user must solve, or null when everything is ready.</summary>
        async Task<string> Prepare()
        {
            if (SteamVr.Dir == null) return L.T("O SteamVR não está instalado. Instale pela Steam (é grátis) e tente de novo.", "SteamVR is not installed. Get it on Steam (it is free) and try again.");
            string[] others = SteamVr.Drivers.Conflicts(app);
            if (others.Length > 0)
            {
                if (!Ui.Ask(L.T("Outra cópia do driver de vídeo está ligada ao SteamVR e impede a conexão:\n\n", "Another copy of the video driver is attached to SteamVR and prevents the connection:\n\n") + string.Join("\n", others)
                    + L.T("\n\nDesligar essa cópia do SteamVR? Os arquivos dela não são apagados.", "\n\nDetach that copy from SteamVR? Its files are not deleted.")))
                    return L.T("Desligue a outra cópia do driver de vídeo para continuar.", "Turn the other copy of the video driver off to continue.");
                foreach (string other in others) SteamVr.Drivers.Change(other, false);
            }
            if (SteamVr.Blocked)
            {
                if (!Ui.Ask(L.T("O SteamVR desligou o OrbitBox VR depois de uma falha. Ligar de novo?", "SteamVR turned OrbitBox VR off after a crash. Turn it on again?")
                    + (SteamVr.Running ? L.T("\n\nO SteamVR vai fechar e abrir. Salve o jogo antes.", "\n\nSteamVR will close and open. Save your game first.") : "")))
                    return L.T("O OrbitBox VR está desligado no SteamVR.", "OrbitBox VR is turned off in SteamVR.");
                if (SteamVr.Running)
                {
                    Say(L.T("Fechando o SteamVR…", "Closing SteamVR…"), null);
                    await SteamVr.Stop(api);
                }
                SteamVr.Unblock();
            }
            if (Settings.Transport != "usb") return null;

            if (adb.Exe == null)
            {
                if (!Ui.Ask(L.T("Para usar o cabo falta o ADB, programa oficial do Google (cerca de 8 MB).\n\nBaixar de\n", "The cable needs ADB, an official Google program (about 8 MB).\n\nDownload it from\n")
                    + Adb.DownloadUrl + L.T("\ne guardar na pasta do OrbitBox VR?", "\ninto the folder of OrbitBox VR?"))) return L.T("Sem o ADB só dá para usar o Wi-Fi.", "Without ADB only Wi-Fi can be used.");
                Say(L.T("Baixando o ADB…", "Downloading ADB…"), null);
                await adb.Download();
            }
            devices = await adb.Devices();
            if (Phone == null) return PhoneProblem();
            if (manifest == null) return null;
            int version = await adb.InstalledVersion(Phone.Serial);
            if (version == manifest.apkVersionCode) return null;
            if (!Ui.Ask(version == 0 ? L.T("O app OrbitBox VR não está no celular. Instalar agora?", "The OrbitBox VR app is not on the phone. Install it now?")
                : L.T("O app do celular é de outra versão. Trocar pela versão deste programa?", "The app on the phone is another version. Replace it with the one from this program?")))
                return version == 0 ? L.T("Instale o app no celular para continuar.", "Install the app on the phone to continue.") : null;
            Say(L.T("Instalando o app… Se o celular perguntar, aceite.", "Installing the app… If the phone asks, accept."), null);
            var result = await adb.InstallApp(Phone.Serial, Path.Combine(app, "OrbitBoxVR.apk"));
            if (result.Code == 0) return null;
            Log("adb install: " + result.Output);
            if (result.Output.Contains("USER_RESTRICTED"))
                return L.T("O celular recusou. Em Opções do desenvolvedor, ligue \"Instalar via USB\" e tente de novo.", "The phone refused. In Developer options, turn on \"Install via USB\" and try again.");
            if (result.Output.Contains("NO_MATCHING_ABIS") || result.Output.Contains("OLDER_SDK"))
                return L.T("Este celular não é compatível. O app precisa de Android 8 ou mais novo, de 64 bits.", "This phone is not compatible. The app needs 64-bit Android 8 or newer.");
            if (result.Output.Contains("UPDATE_INCOMPATIBLE") || result.Output.Contains("VERSION_DOWNGRADE"))
                return L.T("O celular tem um OrbitBox VR de outra origem ou mais novo. Desinstale esse app no celular e tente de novo.", "The phone has an OrbitBox VR from another source or a newer one. Uninstall it on the phone and try again.");
            return L.T("A instalação do app falhou. O motivo está nos registros (Configurações).", "Installing the app failed. The reason is in the logs (Settings).");
        }

        public string PhoneProblem()
        {
            if (adb.Exe == null) return L.T("Falta o ADB. Clique em Iniciar VR para baixar.", "ADB is missing. Click Start VR to download it.");
            AdbDevice d = devices.FirstOrDefault();
            if (d == null) return L.T("Nenhum celular no cabo. Confira se o cabo transmite dados e se a depuração USB está ligada.", "No phone on the cable. Check that the cable carries data and that USB debugging is on.");
            if (d.State == "unauthorized") return L.T("Desbloqueie o celular e aceite \"Permitir depuração USB\".", "Unlock the phone and accept \"Allow USB debugging\".");
            return L.T("O celular não responde (", "The phone does not answer (") + d.State
                + L.T("). Tire e ponha o cabo.", "). Unplug and replug the cable.");
        }

        /// <summary>Looks at phone and SteamVR while the window is open and brings back what falls.</summary>
        async void Watch()
        {
            while (!closing.IsCancellationRequested)
            {
                try { await WatchOnce(); }
                catch (Exception e) { Log(e.ToString()); }
                if (closing.IsCancellationRequested) return;
                Changed();
                await Task.Delay(1000);
            }
        }

        async Task WatchOnce()
        {
            SteamVrRunning = SteamVr.Running;
            SteamVrInstalled = SteamVrRunning || SteamVr.Dir != null;
            if (!SteamVrRunning) parted = false;
            if (adb.Exe == null) return;
            // Wi-Fi alone must not start adb on computers that never use the cable.
            if (Settings.Transport != "usb" && devices.Length == 0 && Process.GetProcessesByName("adb").Length == 0) return;
            devices = await adb.Devices();
            AdbDevice phone = Phone;
            if (phone == null)
            {
                Traffic = null;
                cableBytes = -1;
                appStart.Reset();
                SetPhone(null);
                return;
            }
            if (phone.Serial != phoneSerial) { phoneSerial = phone.Serial; phoneAsked = DateTime.MinValue; }
            await ReadPhone();
            await ReadTraffic(phone.Serial);
            if (!wanted || !serverAnswers || Settings.Transport != "usb" || !appStart.Ready(DateTime.UtcNow)) return;
            if (await adb.InVr(phone.Serial)) { appStart.Reset(); return; }
            appStart.Tried(DateTime.UtcNow);
            var started = await adb.StartVr(phone.Serial);
            Log("Abrir o app no celular: " + started.Output.Trim());
        }

        async Task ReadTraffic(string serial)
        {
            string counters = await adb.NetworkCounters(serial);
            // Through the cable ALVR's data reaches the app by the phone's loopback interface.
            long cable = AdbDevice.ReceivedBytes(counters, "lo"), radio = AdbDevice.ReceivedBytes(counters, "wlan0");
            DateTime now = DateTime.UtcNow;
            double seconds = (now - bytesTime).TotalSeconds;
            if (cableBytes >= 0 && cable >= cableBytes)
                Traffic = new[]
                {
                    (cable - cableBytes) * 8e-6 / seconds,
                    wifiBytes < 0 || radio < wifiBytes ? 0 : (radio - wifiBytes) * 8e-6 / seconds,
                };
            cableBytes = cable;
            wifiBytes = radio;
            bytesTime = now;
        }

        async void Listen()
        {
            while (!closing.IsCancellationRequested)
            {
                await api.Listen(LetPhoneIn, OnEvent, closing.Token);
                listening = serverAnswers = false;
                clients = new Dictionary<string, object>();
                try { await Task.Delay(1000, closing.Token); }
                catch (OperationCanceledException) { }
            }
        }

        async void LetPhoneIn()
        {
            listening = true;
            while (listening && !SteamVr.HeadsetReady) await Task.Delay(250);
            if (!listening) return;
            serverAnswers = true;
            // Also brings settings changed while SteamVR was closed, or by another program.
            ApplySettings(false);
        }

        void OnEvent(string text)
        {
            if (latency.Add(text, DateTime.UtcNow)) return;
            try
            {
                object e = Json.At(Json.Parse(text), "event_type");
                object data = Json.At(e, "data");
                switch (Json.At(e, "id") as string)
                {
                    case "Session":
                        bool before = Streaming != null;
                        clients = Json.At(data, "client_connections") as Dictionary<string, object> ?? clients;
                        openvr = Json.At(data, "openvr_config");
                        if (!before && Streaming != null) Say(L.T("Celular conectado.", "Phone connected."), true);
                        Changed();
                        break;
                    case "StatisticsSummary":
                        statistics = data as Dictionary<string, object>;
                        statisticsTime = DateTime.UtcNow;
                        break;
                    case "ServerRequestsSelfRestart":
                        RestartSteamVr();
                        break;
                    case "Log":
                        string content = Json.At(data, "content") as string ?? "";
                        Log(Json.At(data, "severity") + " " + content);
                        int id; bool ok;
                        if (RecenterCommand.TryParseAck(content, out id, out ok) && id == waitingId && answer != null)
                            answer.TrySetResult(ok);
                        break;
                }
            }
            catch (Exception e) { Log(e.ToString()); }
        }

        /// <summary>On the first connection ALVR adapts to the phone and needs SteamVR to start again.</summary>
        async void RestartSteamVr()
        {
            if (restarting || !SteamVr.Running) return;
            restarting = true;
            try
            {
                Say(L.T("Adaptando ao celular: o SteamVR vai reiniciar uma vez.", "Adapting to the phone: SteamVR will restart once."), null);
                await SteamVr.Stop(api);
                OpenSteamVr();
            }
            catch (Exception e) { Log(e.ToString()); Say(L.T("O SteamVR não reiniciou. Clique em Iniciar VR.", "SteamVR did not restart. Click Start VR."), false); }
            finally { restarting = false; }
        }

        // ---- Recentering ----

        public async void Recenter(int mode)
        {
            if (recentering) return; // one at a time: the answers must belong to the last request
            recentering = true;
            try
            {
                var clock = Stopwatch.StartNew();
                Settings.LastOperation = waitingId = RecenterCommand.NextId(Settings.LastOperation);
                Save();
                Say(L.T("Centralizando…", "Recentering…"), null);
                bool? result = null;
                if (Phone != null) result = await adb.Recenter(Phone.Serial, waitingId, mode);
                if (result == null && Streaming != null)
                {
                    answer = new TaskCompletionSource<bool>();
                    // ALVR passes it on once a second.
                    if (await api.SendRecenter(waitingId, mode)
                        && await Task.WhenAny(answer.Task, Task.Delay(3000)) == answer.Task) result = answer.Task.Result;
                    answer = null;
                }
                Log("Centralizar " + waitingId + " modo " + mode + ": " + (result == null ? "sem resposta" : result.ToString())
                    + " em " + clock.ElapsedMilliseconds + " ms");
                if (result == true) { Say(L.T("Visão centralizada.", "View recentered."), true); return; }
                Say(result == false ? L.T("O celular ainda não tem posição da cabeça. Espere um instante e tente de novo.", "The phone has no head position yet. Wait a moment and try again.")
                    : L.T("O celular não respondeu. Confira se o app está aberto em VR.", "The phone did not answer. Check that the app is open in VR."), false);
                System.Media.SystemSounds.Exclamation.Play(); // the user may be inside the viewer
            }
            catch (Exception e) { Log(e.ToString()); Say(L.T("Falha ao centralizar: ", "Recentering failed: ") + e.Message, false); }
            finally { recentering = false; }
        }

        // ---- Wi-Fi: tells the app on the phone which computer is ready ----

        /// <summary>Only the computer's name, only to the local network, only while Wi-Fi is chosen.</summary>
        async void Announce()
        {
            byte[] text = Encoding.ASCII.GetBytes("OrbitBoxVR 1 " + PhoneSettings.PcName(Environment.MachineName));
            while (!closing.IsCancellationRequested)
            {
                if (!Wired)
                    foreach (IPAddress address in await Task.Run(() => LocalAddresses()))
                        try
                        {
                            using (var socket = new UdpClient(new IPEndPoint(address, 0)) { EnableBroadcast = true })
                                await socket.SendAsync(text, text.Length, new IPEndPoint(IPAddress.Broadcast, BeaconPort));
                        }
                        catch (SocketException) { } // that network has just gone
                await Task.Delay(2000);
            }
        }

        static IPAddress[] LocalAddresses()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToArray();
        }

        // ---- Maintenance ----

        void Log(string text)
        {
            try { File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + text + "\r\n"); }
            catch (IOException) { } // a log that cannot be written must not stop the game
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>The version the user can update to, or null.</summary>
        public Release Update { get; private set; }
        /// <summary>0 to 100 while the new version is downloaded, otherwise null.</summary>
        public int? UpdatePercent { get; private set; }

        async void WatchUpdates()
        {
            if (BuildInfo.Repository == "") return;
            while (!closing.IsCancellationRequested)
            {
                await CheckUpdate();
                await Task.Delay(TimeSpan.FromHours(6));
            }
        }

        /// <summary>False when GitHub did not answer.</summary>
        public async Task<bool> CheckUpdate()
        {
            try { Update = await Release.Find(BuildInfo.Repository, Version); }
            catch (Exception e) { Log("GitHub: " + e.Message); return false; } // offline, or an answer that makes no sense
            Changed();
            return true;
        }

        /// <summary>True when the program must close for the installer to replace it.</summary>
        public async Task<bool> InstallUpdate()
        {
            if (Busy || Update == null) return false;
            string closeFirst = L.T("Encerre o SteamVR para atualizar.", "Close SteamVR to update.");
            if (SteamVr.Running) { Say(closeFirst, false); return false; }
            Busy = true;
            UpdatePercent = 0;
            Changed();
            try
            {
                string setup = await Update.Download(Path.Combine(Path.GetTempPath(), "OrbitBoxVR-update"), percent =>
                {
                    if (UpdatePercent == percent) return;
                    UpdatePercent = percent;
                    Changed();
                });
                // Opened from the Steam library meanwhile.
                if (SteamVr.Running) { Say(closeFirst, false); return false; }
                Log("Update: " + Version + " -> " + Update.Version);
                Process.Start(new ProcessStartInfo(setup, "--update \"" + Path.GetDirectoryName(app) + "\"")
                {
                    UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
                });
                return true;
            }
            catch (Exception e)
            {
                Say(L.T("Não foi possível atualizar: ", "Could not update: ") + e.Message, false);
                return false;
            }
            finally { Busy = false; UpdatePercent = null; Changed(); }
        }

        public void VerifyFiles()
        {
            if (manifest == null)
            {
                Say(L.T("Esta cópia não foi instalada pelo instalador.", "This copy was not installed by the installer."), false);
                return;
            }
            string[] damaged = manifest.Damaged(app);
            if (damaged.Length == 0) Say(L.T("Todos os arquivos estão certos.", "Every file is right."), true);
            else Ui.Tell(L.T("Arquivos com problema:\n", "Damaged files:\n") + string.Join("\n", damaged)
                + L.T("\n\nRode o OrbitBoxVR-Setup.exe de novo. Seus ajustes são mantidos.",
                    "\n\nRun OrbitBoxVR-Setup.exe again. Your settings are kept."));
        }

        /// <summary>True when the program must close for the older version to take its place.</summary>
        public bool Rollback()
        {
            string root = Path.GetDirectoryName(app);
            Manifest old = Manifest.Load(Installation.Previous(root));
            if (old == null)
            {
                Say(L.T("Não há versão anterior guardada.", "There is no previous version to go back to."), false);
                return false;
            }
            if (SteamVr.Running) { Say(L.T("Encerre o SteamVR primeiro.", "Close SteamVR first."), false); return false; }
            if (!Ui.Ask(L.T("Voltar para a versão ", "Go back to version ") + old.orbitbox
                + L.T("? Os ajustes voltam a ser os daquela versão.", "? The settings go back to those of that version."))) return false;
            string copy = Path.Combine(Path.GetTempPath(), "OrbitBoxVR-rollback.exe");
            File.Copy(Path.Combine(app, Installation.Exe), copy, true);
            Process.Start(new ProcessStartInfo(copy, "--rollback \"" + root + "\" " + Process.GetCurrentProcess().Id)
            {
                UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
            });
            return true;
        }

        public void Export(string target)
        {
            try
            {
                string[] serials = devices.Select(d => d.Serial).ToArray();
                if (File.Exists(target)) File.Delete(target);
                using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
                {
                    foreach (string name in new[] { "orbitbox.log", "session_log.txt", "session.json" })
                    {
                        string file = Path.Combine(app, name);
                        if (File.Exists(file)) Add(zip, name, Report.Redact(ReadShared(file), Environment.UserName, serials));
                    }
                    Add(zip, "system.txt", "OrbitBox VR " + Version + ", ALVR " + AlvrVersion
                        + "\r\n" + Environment.OSVersion + "\r\nSteamVR: " + (SteamVr.Dir != null));
                }
                Say(L.T("Registros salvos, sem endereços de rede, seu usuário do Windows nem o número do celular. Nada foi enviado.",
                    "Logs saved, without network addresses, your Windows user or the phone's number. Nothing was sent."), true);
            }
            catch (Exception e) { Say(L.T("Não foi possível salvar: ", "Could not save: ") + e.Message, false); }
        }

        static string ReadShared(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
        }

        static void Add(ZipArchive zip, string name, string text)
        {
            using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(true))) writer.Write(text);
        }
    }
}
