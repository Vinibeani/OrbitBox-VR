// OrbitBox.Tests.exe                          checks of Core.cs and of installing in a temporary folder
// OrbitBox.Tests.exe <server.exe> <client.exe>  also drives ALVR's real server and client
//                                          (tests/integration) with the program's own code
// A copy of this program named adb.exe plays the phone's side of the cable.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OrbitBox
{
    static class Tests
    {
        static int checks, failures;
        static string temp;

        static void Check(bool ok, string name)
        {
            checks++;
            if (ok) return;
            failures++;
            Console.WriteLine("FALHOU: " + name);
        }

        static void Equal<T>(T actual, T expected, string name)
        {
            Check(Equals(actual, expected), name + ": " + actual + " em vez de " + expected);
        }

        static int Main(string[] args)
        {
            if (Process.GetCurrentProcess().ProcessName == "adb") return FakeAdb(args);
            temp = Path.Combine(Path.GetTempPath(), "orbitbox-tests-" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(temp);
            try
            {
                SettingsFile();
                Session();
                Recenter();
                Numbers();
                Phone();
                Drivers();
                Libraries();
                Install();
                Updates().Wait();
                if (args.Length == 2) Integration(args[0], args[1]).Wait();
            }
            finally { Directory.Delete(temp, true); }
            Console.WriteLine(checks + " verificações, " + failures + " falhas");
            return failures == 0 ? 0 : 1;
        }

        static string NewDir(string name)
        {
            string dir = Path.Combine(temp, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void SettingsFile()
        {
            string file = Path.Combine(NewDir("settings"), "orbitbox.json");
            Equal(Settings.Load(file).HotkeyKey, 0x79, "padrão sem arquivo");
            var s = new Settings { Transport = "wifi", ManualIp = "192.168.0.7", HotkeyKey = 0x78 };
            s.Save(file);
            s = Settings.Load(file);
            Equal(s.Transport + s.ManualIp + s.HotkeyKey, "wifi192.168.0.7120", "ida e volta");
            File.WriteAllText(file, "{\"Transport\":\"x\",\"BitrateMbps\":9999,\"Fps\":61,\"Codec\":null}");
            s = Settings.Load(file);
            Equal(s.Transport + s.BitrateMbps + s.Fps + s.Codec, "usb20060H264", "valores inválidos");
            s.Quality = "sharp";
            Equal(s.BitrateMbps + " " + s.ResolutionPercent + " " + s.Quality, "60 120 sharp", "qualidade");
            s.BitrateMbps = 61;
            Check(s.Quality == null, "qualidade própria");
            foreach (string bad in new[] { "", "{", "[]", "null", "{\"Fps\":\"abc\"}" })
            {
                File.WriteAllText(file, bad);
                Equal(Settings.Load(file).Fps, 60, "arquivo estragado " + bad);
            }
        }

        static void Session()
        {
            string file = Path.Combine(NewDir("session"), "session.json");
            File.WriteAllText(file, "{\"session_settings\":{\"video\":{\"preferred_fps\":72.0,\"mine\":1}},"
                + "\"client_connections\":{\"123.client.alvr\":{\"trusted\":true}}}");
            var usb = new Settings();
            AlvrSession.Prepare(file, usb);
            var root = Json.Parse(File.ReadAllText(file));
            Equal(Convert.ToInt32(Json.At(root, "session_settings", "video", "mine")), 1, "preserva ajustes");
            Equal(Convert.ToInt32(Json.At(root, "session_settings", "video", "preferred_fps")), 60, "fps");
            Check(Json.At(root, "client_connections", "123.client.alvr") != null, "preserva aparelhos");
            File.WriteAllText(file, "{\"client_connections\":{\"client.wired\":{},\"orbitbox.manual\":{}}}");
            AlvrSession.Prepare(file, usb);
            root = Json.Parse(File.ReadAllText(file));
            Check(Json.At(root, "client_connections", "client.wired") == null
                && Json.At(root, "client_connections", "orbitbox.manual") == null
                && Equals(Json.At(root, "session_settings", "connection", "client_discovery", "enabled"), false),
                "ninguém conecta antes de o visor estar pronto");
            var wifi = AlvrSession.WantedClients(new Settings { Transport = "wifi", ManualIp = "10.0.0.2" });
            Check(AlvrSession.WantedClients(usb)["client.wired"] != null, "entrada USB");
            Check(wifi["client.wired"] == null, "Wi-Fi remove a entrada USB");
            Check(wifi["orbitbox.manual"] != null, "IP manual");
            File.WriteAllText(file, "{broken");
            AlvrSession.Prepare(file, usb);
            Check(File.Exists(file + ".invalid"), "guarda a sessão estragada");
            Check(Json.At(Json.Parse(File.ReadAllText(file)), "session_settings") != null, "sessão refeita");
        }

        static void Recenter()
        {
            int id; bool ok;
            Check(RecenterCommand.TryParseAck("x OBX_RECENTER_ACK id=17 ok=1", out id, out ok) && id == 17 && ok, "ack");
            Check(RecenterCommand.TryParseAck("OBX_RECENTER_ACK id=3 ok=0", out id, out ok) && id == 3 && !ok, "ack negativo");
            Check(!RecenterCommand.TryParseAck("outra coisa", out id, out ok), "sem ack");
            Equal(RecenterCommand.ParseBroadcast("Broadcast completed: result=1, data=\"17\"", 17), true, "cabo");
            Equal(RecenterCommand.ParseBroadcast("Broadcast completed: result=2, data=\"17\"", 17), false, "cabo, recusado");
            Equal(RecenterCommand.ParseBroadcast("Broadcast completed: result=1, data=\"16\"", 17), null, "resposta antiga");
            Equal(RecenterCommand.ParseBroadcast("Broadcast completed: result=0", 17), null, "app fechado");
            Equal(RecenterCommand.NextId(RecenterCommand.MaxId), 1, "volta ao começo");
            int top = RecenterCommand.Encode(RecenterCommand.MaxId, RecenterCommand.Full);
            Equal((int)(float)top, top, "cabe em float de 32 bits");
        }

        static void Numbers()
        {
            double[] p = Percentile.Of(Enumerable.Range(1, 100).Select(i => (double)i), .50, .95, .99);
            Equal(string.Join(" ", p), "51 96 100", "percentis");
            Equal(Percentile.Of(new[] { 7.0 }, .99)[0], 7.0, "um só valor");

            var window = new LatencyWindow();
            var t = new DateTime(2026, 1, 1);
            Check(window.Percentiles(t) == null, "sem quadros");
            string graph = "{\"event_type\":{\"id\":\"GraphStatistics\",\"data\":{\"total_pipeline_latency_s\":0.05}}}";
            Check(window.Add(graph, t) && !window.Add("{\"id\":\"Log\"}", t), "reconhece a medida");
            Equal(Math.Round(window.Percentiles(t)[0]), 50.0, "milissegundos");
            graph = "{\"event_type\":{\"id\":\"GraphStatistics\",\"data\":{\"total_pipeline_latency_s\":0.03,"
                + "\"server_compositor_s\":0.002,\"encoder_s\":0.004,\"network_s\":0.01}}}";
            for (int i = 0; i < 30; i++) window.Add(graph, t);
            Equal(string.Join(" ", window.Stages().Select(v => Math.Round(v))), "0 6 10 0 0", "caminho do quadro");
            Check(window.Percentiles(t.AddSeconds(11)) == null, "esquece o que é antigo");

            var backoff = new Backoff();
            var waits = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                backoff.Tried(t);
                waits.Add(Enumerable.Range(0, 99).First(s => backoff.Ready(t.AddSeconds(s))));
            }
            Equal(string.Join(" ", waits), "2 4 8 16 30 30", "espera crescente");
            backoff.Reset();
            Check(backoff.Ready(t), "recomeça");

            var button = new ButtonEdge();
            Func<bool, int, bool> press = (down, ms) => button.Pressed(down, t.AddMilliseconds(ms));
            Check(press(true, 0) && !press(true, 20) && !press(false, 40) && !press(true, 60), "repique do botão");
            Check(!press(false, 600) && press(true, 620), "segundo aperto");

            Equal(Report.Redact(@"C:\Users\Ana 192.168.0.12:9943 1234.client.alvr ABC v20.14.1", "ana", "abc"),
                @"C:\Users\<oculto> <ip>:9943 <aparelho>.client.alvr <oculto> v20.14.1", "relatório sem dados pessoais");

            var devices = AdbDevice.Parse("* daemon started successfully\r\nList of devices attached\r\n"
                + "abc\tdevice\r\ndef\tunauthorized\r\n192.168.0.5:5555\tdevice\r\n\r\n");
            Equal(string.Join(" ", devices.Select(d => d.Serial + "=" + d.State)), "abc=device def=unauthorized", "adb devices");
            string net = "Inter-|   Receive\n    lo: 123456 1 0\n wlan0: 789 2 0\n";
            Equal(AdbDevice.ReceivedBytes(net, "lo"), 123456L, "bytes do cabo");
            Equal(AdbDevice.ReceivedBytes(net, "wlan0"), 789L, "bytes do Wi-Fi");
            Equal(AdbDevice.ReceivedBytes(net, "lan0"), -1L, "interface ausente");
        }

        static void Phone()
        {
            var values = PhoneSettings.Parse("Broadcasting: Intent\nBroadcast completed: result=1, data=\"ipd:62.0,name:POCO_X5,smooth:1\"");
            Equal(values["ipd"] + values["name"] + values["smooth"], "62.0POCO_X51", "ajustes do celular");
            Check(PhoneSettings.Parse("Broadcast completed: result=0") == null, "app sem resposta");
            Equal(PhoneSettings.Write("k1", "0.44"), "k1:0.44", "ajuste para o celular");
            foreach (string bad in new[] { "1;reboot", "$(id)", "a b", "", "1\n" })
            {
                bool refused = false;
                try { PhoneSettings.Write("ipd", bad); } catch (ArgumentException) { refused = true; }
                Check(refused, "texto perigoso recusado: " + bad);
            }
            Equal(PhoneSettings.PcName("PC da Ana;rm"), "PCdaAnarm", "nome do PC");
        }

        static void Drivers()
        {
            string dir = NewDir("drivers");
            string own = Path.Combine(dir, "own"), alvr = Path.Combine(dir, "alvr"), other = Path.Combine(dir, "other");
            foreach (string d in new[] { own, alvr, other }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(alvr, "driver.vrdrivermanifest"), "{\"name\":\"alvr_server\"}");
            File.WriteAllText(Path.Combine(other, "driver.vrdrivermanifest"), "{\"name\":\"other\"}");
            string file = Path.Combine(dir, "openvrpaths.vrpath");
            var registry = new DriverRegistry(file);
            Check(!registry.Exists && registry.Drivers().Length == 0, "sem SteamVR");
            File.WriteAllText(file, "{\"runtime\":[\"C:\\\\SteamVR\"],\"external_drivers\":null,\"version\":1}");
            registry.Change(other, true);
            registry.Change(alvr, true);
            registry.Change(own, true);
            registry.Change(own.ToUpperInvariant() + "\\", true);
            Equal(registry.Drivers().Length, 3, "não repete a entrada");
            Equal(string.Join("|", registry.Conflicts(own)), alvr, "acha outro ALVR");
            registry.Change(own, false);
            Equal(string.Join("|", registry.Drivers()), other + "|" + alvr, "remove só a própria entrada");
            Check(Json.At(Json.Parse(File.ReadAllText(file)), "runtime") != null, "preserva o resto do arquivo");
            Check(!SteamVr.MayUnlist(false, false, TimeSpan.FromSeconds(30)), "na lista enquanto o SteamVR abre");
            Check(!SteamVr.MayUnlist(true, true, TimeSpan.FromHours(1)), "na lista com o SteamVR aberto");
            Check(SteamVr.MayUnlist(false, true, TimeSpan.FromSeconds(30)), "fora da lista quando o SteamVR fecha");
            Check(SteamVr.MayUnlist(false, false, TimeSpan.FromMinutes(3)), "fora da lista se o SteamVR não abriu");
        }

        static void Libraries()
        {
            string steam = NewDir("steam"), second = NewDir("outro disco");
            Check(SteamLibraries.FindSteamVr(null) == null && SteamLibraries.FindSteamVr(steam) == null, "sem SteamVR");
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
                "\"libraryfolders\"\n{\n\"0\"\n{\n\"path\"\t\t\"" + second.Replace(@"\", @"\\") + "\"\n}\n}");
            string vr = Path.Combine(second, "steamapps", "common", "SteamVR");
            Directory.CreateDirectory(vr);
            string acf = Path.Combine(second, "steamapps", "appmanifest_250820.acf");
            File.WriteAllText(acf, "\"AppState\"\n{\n\"StateFlags\"\t\t\"1026\"\n}");
            Check(SteamLibraries.FindSteamVr(steam) == null, "SteamVR ainda baixando não conta");
            File.WriteAllText(acf, "\"AppState\"\n{\n\"StateFlags\"\t\t\"6\"\n}");
            Equal(SteamLibraries.FindSteamVr(steam), vr, "SteamVR em outra biblioteca");
        }

        static Stream Payload(string version, bool damaged = false)
        {
            string source = NewDir("payload-" + version + damaged);
            File.WriteAllText(Path.Combine(source, "program.txt"), version);
            string hash = Manifest.Hash(Path.Combine(source, "program.txt"));
            Json.Save(Path.Combine(source, "manifest.json"), new Manifest
            {
                orbitbox = version,
                alvr = "20.14.1",
                files = new Dictionary<string, string> { { "program.txt", damaged ? "0" : hash } },
            });
            string zip = source + ".zip";
            ZipFile.CreateFromDirectory(source, zip);
            return File.OpenRead(zip);
        }

        static void Install()
        {
            string root = Path.Combine(temp, "Programs", "OrbitBoxVR"), app = Installation.App(root);
            Func<string> version = () => File.ReadAllText(Path.Combine(app, "program.txt"));
            string phoneVr = Path.Combine(temp, "Programs", "PhoneVR", "app");
            Directory.CreateDirectory(phoneVr);
            File.WriteAllText(Path.Combine(phoneVr, "panel.json"), "{\"Fps\":90}");
            using (var one = Payload("1")) Installation.Install(one, root);
            Equal(version(), "1", "instala");
            Installation.ImportPhoneVr(root);
            string settings = Path.Combine(app, Installation.SettingsFile);
            Equal(Settings.Load(settings).Fps, 90, "traz os ajustes do PhoneVR");
            new Settings { Fps = 72 }.Save(settings);
            Installation.ImportPhoneVr(root);
            Equal(Settings.Load(settings).Fps, 72, "não apaga os ajustes próprios");
            File.WriteAllText(Path.Combine(app, "session.json"), "meus ajustes");
            Directory.CreateDirectory(Path.Combine(app, "platform-tools"));
            File.WriteAllText(Path.Combine(app, "platform-tools", "adb.exe"), "adb");

            bool refused = false;
            try { using (var bad = Payload("9", true)) Installation.Install(bad, root); }
            catch (IOException) { refused = true; }
            Check(refused && version() == "1", "pacote estragado não substitui nada");

            using (var locked = File.Open(Path.Combine(app, "program.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                refused = false;
                try { using (var two = Payload("2")) Installation.Install(two, root); }
                catch (IOException) { refused = true; }
            }
            Check(refused && version() == "1", "arquivo em uso: fica a versão atual");

            using (var two = Payload("3")) Installation.Install(two, root);
            Equal(version(), "3", "atualiza");
            Equal(File.ReadAllText(Path.Combine(app, "session.json")), "meus ajustes", "atualização preserva ajustes");
            Check(File.Exists(Path.Combine(app, "platform-tools", "adb.exe")), "atualização preserva o adb");
            Installation.Rollback(root);
            Equal(version(), "1", "volta à anterior");
            Installation.Rollback(root);
            Equal(version(), "3", "volta da volta");
            File.AppendAllText(Path.Combine(app, "program.txt"), "x");
            Equal(string.Join("", Manifest.Load(app).Damaged(app)), "program.txt", "acha arquivo alterado");
        }

        static async Task Updates()
        {
            string folder = NewDir("published"), file = Path.Combine(folder, "published.exe"), hash;
            File.WriteAllText(file, "novo");
            hash = Manifest.Hash(file);
            Func<string, string, string, string> answer = (tag, url, digest) => "{\"tag_name\":\"" + tag + "\",\"assets\":["
                + "{\"name\":\"OrbitBoxVR-1.apk\",\"browser_download_url\":\"" + url + "\",\"digest\":\"" + digest + "\"},"
                + "{\"name\":\"OrbitBoxVR-Setup.exe\",\"browser_download_url\":\"" + url + "\",\"digest\":" + (digest == null ? "null" : "\"" + digest + "\"") + "}]}";
            const string good = "https://github.com/dono/projeto/releases/download/v1.10.0/OrbitBoxVR-Setup.exe";
            Func<string, string, string, string, Release> newer = (tag, url, digest, mine) => Release.Newer(answer(tag, url, digest), "dono/projeto", mine);
            Equal(newer("v1.10.0", good, "sha256:" + hash, "1.9.0").Version, "1.10.0", "1.10 é mais nova que 1.9");
            Check(newer("v1.10.0", good, "sha256:" + hash, "1.10.0") == null, "mesma versão não é atualização");
            Check(newer("v1.0.9", good, "sha256:" + hash, "1.1.0") == null, "versão antiga não é atualização");
            Check(newer("teste", good, "sha256:" + hash, "1.0.0") == null, "etiqueta que não é versão é ignorada");
            Check(newer("v1.10.0", good, null, "1.0.0") == null, "sem SHA-256 não instala");
            Check(newer("v1.10.0", "https://example.com/OrbitBoxVR-Setup.exe", "sha256:" + hash, "1.0.0") == null, "só baixa do próprio repositório");
            Check(newer("v1.10.0", good.Replace("projeto/", "outro/"), "sha256:" + hash, "1.0.0") == null, "nem de outro repositório");

            string target = Path.Combine(temp, "download");
            var release = new Release { Version = "2.0.0", Url = new Uri(file).AbsoluteUri, Sha256 = hash };
            Equal(File.ReadAllText(await release.Download(target, p => { })), "novo", "baixa e confere");
            release.Sha256 = new string('0', 64);
            bool refused = false;
            try { await release.Download(target, p => { }); }
            catch (IOException) { refused = true; }
            Check(refused && !Directory.Exists(target), "download alterado é recusado e apagado");
        }

        // ---- With ALVR's real server and client ----

        sealed class Child : IDisposable
        {
            readonly Process process;
            readonly StringBuilder text = new StringBuilder();

            public Child(string exe, string arguments)
            {
                var info = new ProcessStartInfo(exe, arguments)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                };
                process = new Process { StartInfo = info };
                process.OutputDataReceived += (s, e) => { lock (text) text.AppendLine(e.Data); };
                process.Start();
                process.BeginOutputReadLine();
            }
            public string Text { get { lock (text) return text.ToString(); } }
            public bool Ended(int ms) { return process.WaitForExit(ms); }
            public void Dispose()
            {
                if (!process.HasExited) process.Kill();
                process.WaitForExit();
                process.Dispose();
            }
        }

        static async Task<bool> Until(Func<bool> done, int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed.TotalSeconds > seconds) return false;
                await Task.Delay(20);
            }
            return true;
        }

        static async Task Integration(string serverExe, string clientExe)
        {
            string root = NewDir("alvr");
            Directory.CreateDirectory(Path.Combine(root, "platform-tools"));
            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,
                Path.Combine(root, "platform-tools", "adb.exe"));
            // Only the fake one: a real phone on this computer must stay out of the test.
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.System);
            Environment.SetEnvironmentVariable("PATH", windows);

            Environment.SetEnvironmentVariable("RUST_LOG", "info"); // on Android it is the default

            var settings = new Settings { Transport = "wifi", ManualIp = "127.0.0.1", Fps = 90 };
            AlvrSession.Prepare(Path.Combine(root, "session.json"), settings);
            var api = new AlvrApi();
            var events = new List<string>();
            var latency = new LatencyWindow();
            var stop = new CancellationTokenSource();
            Func<string, bool> seen = part => { lock (events) return events.Any(e => e.Contains(part)); };
            Func<string, string> state = host =>
            {
                string session;
                lock (events) session = events.LastOrDefault(e => e.Contains("\"id\":\"Session\""));
                return session == null ? null : Json.At(Json.Parse(session),
                    "event_type", "data", "client_connections", host, "connection_state") as string;
            };

            using (var server = new Child(serverExe, "\"" + root + "\""))
            {
                Check(await Until(() => server.Text.Contains("SERVER_READY"), 20), "servidor inicia");
                string line = server.Text.Split('\n').FirstOrDefault(l => l.StartsWith("SETTINGS ")) ?? "SETTINGS {}";
                var active = Json.Parse(line.Substring(9));
                Equal(Convert.ToInt32(Json.At(active, "video", "preferred_fps")), 90, "ALVR aceitou os ajustes");
                Equal(Json.At(active, "video", "preferred_codec") as string, "H264", "ALVR usa H.264");
                Equal(Json.At(active, "headset", "controllers") as string, "Disabled", "sem controles falsos");
                Equal(Json.At(active, "headset", "rotation_recentering_mode") as string, "Disabled", "uma só origem");

                Task listening = Task.Run(async () =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        await api.Listen(() => { }, m =>
                        {
                            lock (events) if (!latency.Add(m, DateTime.UtcNow)) events.Add(m);
                        }, stop.Token);
                        await Task.Delay(100);
                    }
                });

                using (var client = new Child(clientExe, ""))
                {
                    await Task.Delay(3000);
                    Check(!client.Text.Contains("STREAM "), "celular espera até o OrbitBox VR liberar");
                    Check(await api.SetValues(AlvrSession.Values(settings)), "ajustes aceitos");
                    await api.ApplyClients(settings);
                    Check(await Until(() => client.Text.Contains("FRAMES 100"), 30), "vídeo chega ao cliente");
                    Check(await Until(() => server.Text.Contains("POSES 100"), 5), "poses chegam ao servidor");
                    Check(server.Text.Contains("PLAYSPACE 2 2"), "origem zerada ao iniciar");
                    Check(client.Text.Contains(" 90 "), "90 Hz negociados");
                    Check(await Until(() => state("orbitbox.manual") == "Streaming", 5), "programa vê o Wi-Fi ativo");

                    await Task.Delay(1500);
                    var times = new List<double>();
                    for (int id = 1; id <= 20; id++)
                    {
                        int mode = id % 2 == 0 ? RecenterCommand.Full : RecenterCommand.Yaw;
                        var clock = Stopwatch.StartNew();
                        Check(await api.SendRecenter(id, mode), "comando aceito");
                        Check(await Until(() => seen("OBX_RECENTER_ACK id=" + id + " ok=1"), 5), "confirmação " + id);
                        times.Add(clock.Elapsed.TotalMilliseconds);
                        Check(client.Text.Contains("RECENTER " + RecenterCommand.Encode(id, mode)), "modo certo " + id);
                    }
                    Console.WriteLine("Centralizar sem cabo (20x, mesmo PC): p50/p95/máx ms = " + string.Join(" / ",
                        Percentile.Of(times, .50, .95, 1).Select(v => v.ToString("0"))));
                    string commands = client.Text;
                    Equal(commands.Split('\n').Count(l => l.StartsWith("RECENTER ")), 20, "cada comando vale uma vez");
                    Check(await Until(() => seen("\"StatisticsSummary\""), 5), "estatísticas chegam ao programa");
                    lock (events) Check(latency.Percentiles(DateTime.UtcNow) != null, "latência por quadro chega ao programa");

                    settings.Transport = "usb";
                    await api.ApplyClients(settings);
                    Check(await Until(() => state("client.wired") == "Streaming", 30), "troca para o cabo sem reiniciar");
                    Check(state("orbitbox.manual") == null, "entrada do Wi-Fi removida");
                    string forwards = File.ReadAllText(Path.Combine(root, "platform-tools", "forwards.txt"));
                    Check(forwards.Contains("tcp:9943") && forwards.Contains("tcp:9944"), "portas do cabo");
                }
                Check(await Until(() => state("client.wired") == "Disconnected", 20), "percebe a queda");
                var back = Stopwatch.StartNew();
                using (var client = new Child(clientExe, ""))
                {
                    Check(await Until(() => client.Text.Contains("FRAMES 100"), 30), "reconecta sozinho");
                    Console.WriteLine("App reaberto até 100 quadros recebidos: " + back.Elapsed.TotalSeconds.ToString("0.0") + " s");
                }

                var adb = new Adb(root);
                Equal((await adb.Devices()).Single().Serial, "FAKE", "adb lista o celular");
                Equal(await adb.InstalledVersion("FAKE"), 20100, "versão do app");
                Check(await adb.InVr("FAKE"), "app em VR");
                Equal(await adb.Recenter("FAKE", 5, RecenterCommand.Yaw), true, "centralizar pelo cabo");

                Check(await api.Send("ShutdownSteamvr"), "pedido de encerramento");
                Check(server.Ended(15000), "servidor encerra");
                if (failures > 0) Console.WriteLine(server.Text);
            }
            stop.Cancel();
            Check(!await api.Send("GetSession"), "sem servidor não há sucesso falso");
        }

        static int FakeAdb(string[] args)
        {
            string forwards = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "forwards.txt");
            string all = string.Join(" ", args);
            if (all.StartsWith("devices")) 
            {
                // "devices -l" has other columns; ALVR depends on their width.
                Console.WriteLine("List of devices attached");
                Console.WriteLine(all == "devices" ? "FAKE\tdevice"
                    : "FAKE                   device product:x model:y device:z transport_id:1");
            }
            else if (all.EndsWith("forward --list")) Console.Write(File.Exists(forwards) ? File.ReadAllText(forwards) : "");
            else if (all.Contains(" forward tcp:")) File.AppendAllText(forwards, "FAKE " + args[3] + " " + args[4] + "\n");
            else if (all.Contains("pm list package")) Console.WriteLine("package:orbitbox.vr");
            else if (all.Contains("pidof")) Console.WriteLine("4242");
            else if (all.Contains("dumpsys activity"))
                Console.WriteLine("  ACTIVITY orbitbox.vr/.VrActivity\n    mResumed=true mStopped=false");
            else if (all.Contains("dumpsys package")) Console.WriteLine("    versionCode=20100 minSdk=26");
            else if (all.Contains("am broadcast"))
                Console.WriteLine("Broadcast completed: result=1, data=\"" + args[args.Length - 1] + "\"");
            return 0;
        }
    }
}
