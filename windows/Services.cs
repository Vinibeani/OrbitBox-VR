// Contact with the outside: ALVR's local API, adb, SteamVR, firewall and installation.
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OrbitBox
{
    /// <summary>The server inside SteamVR, reached only from this computer.</summary>
    public sealed class AlvrApi
    {
        const string Host = "127.0.0.1:8082";
        readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };

        public AlvrApi()
        {
            // ALVR refuses requests without it, so that web pages cannot send any.
            http.DefaultRequestHeaders.Add("X-ALVR", "true");
        }

        /// <summary>False when the server is not running or refused the request.</summary>
        public async Task<bool> Send(object request)
        {
            try
            {
                var body = new StringContent(Json.Write(request), Encoding.UTF8, "application/json");
                using (var reply = await http.PostAsync("http://" + Host + "/api/dashboard-request", body))
                    return reply.IsSuccessStatusCode;
            }
            catch (HttpRequestException) { return false; }
            catch (TaskCanceledException) { return false; }
        }

        static object Request(string name, object content)
        {
            return new Dictionary<string, object> { { name, content } };
        }

        public Task<bool> SetValues(IEnumerable<KeyValuePair<string[], object>> values)
        {
            return Send(Request("SetValues", values.Select(v => new Dictionary<string, object>
            {
                { "path", v.Key.Select(name => Request("Name", name)).ToArray() },
                { "value", v.Value },
            }).ToArray()));
        }

        /// <summary>The stock server only forwards the passthrough setting to a running client.</summary>
        public Task<bool> SendRecenter(int id, int mode)
        {
            Func<string, object, KeyValuePair<string[], object>> value = (path, v) =>
                new KeyValuePair<string[], object>(
                    ("session_settings.video.passthrough." + path).Split('.'), v);
            return SetValues(new[]
            {
                value("content.variant", "Blend"),
                value("content.Blend.threshold", RecenterCommand.Encode(id, mode)),
                value("enabled", true),
            });
        }

        public Task<bool> UpdateClient(string hostname, object action)
        {
            return Send(Request("UpdateClientList",
                new Dictionary<string, object> { { "hostname", hostname }, { "action", action } }));
        }

        public Task<bool> AddTrusted(string hostname, params string[] addresses)
        {
            return UpdateClient(hostname, Request("AddIfMissing",
                new Dictionary<string, object> { { "trusted", true }, { "manual_ips", addresses } }));
        }

        public async Task ApplyClients(Settings settings)
        {
            foreach (var client in AlvrSession.WantedClients(settings))
            {
                if (client.Value == null)
                {
                    await UpdateClient(client.Key, "RemoveEntry");
                    continue;
                }
                await AddTrusted(client.Key, client.Value);
                await UpdateClient(client.Key, Request("SetManualIps", client.Value));
            }
        }

        /// <summary>Delivers events until the connection ends.</summary>
        public async Task Listen(Action opened, Action<string> message, CancellationToken stop)
        {
            using (var socket = new ClientWebSocket())
            {
                socket.Options.SetRequestHeader("X-ALVR", "true");
                try
                {
                    await socket.ConnectAsync(new Uri("ws://" + Host + "/api/events"), stop);
                    opened();
                    await Send("GetSession");
                    var buffer = new byte[65536];
                    var text = new MemoryStream();
                    while (true)
                    {
                        var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), stop);
                        if (part.MessageType == WebSocketMessageType.Close) return;
                        text.Write(buffer, 0, part.Count);
                        if (!part.EndOfMessage) continue;
                        message(Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length));
                        text.SetLength(0);
                    }
                }
                catch (WebSocketException) { }
                catch (IOException) { }
                catch (OperationCanceledException) { }
            }
        }
    }

    public static class Tool
    {
        public sealed class Result { public int Code; public string Output; }

        /// <summary>Runs a console program without a window. Code -1: did not start or timed out.</summary>
        public static Task<Result> Run(string exe, string arguments, int timeoutMs)
        {
            return Task.Run(() =>
            {
                var output = new StringBuilder();
                try
                {
                    var info = new ProcessStartInfo(exe, arguments)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                    using (var ended = new ManualResetEvent(false))
                    using (var process = new Process { StartInfo = info })
                    {
                        process.OutputDataReceived += (s, e) =>
                        {
                            if (e.Data != null) lock (output) output.AppendLine(e.Data);
                            else try { ended.Set(); } catch (ObjectDisposedException) { }
                        };
                        process.ErrorDataReceived += (s, e) =>
                        {
                            if (e.Data != null) lock (output) output.AppendLine(e.Data);
                        };
                        process.Start();
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();
                        if (!process.WaitForExit(timeoutMs))
                        {
                            process.Kill();
                            return new Result { Code = -1, Output = L.T("tempo esgotado", "timed out") };
                        }
                        // The adb server started by the first command keeps the pipe open, so the
                        // end of the output may never come.
                        ended.WaitOne(300);
                        lock (output) return new Result { Code = process.ExitCode, Output = output.ToString() };
                    }
                }
                catch (Exception e)
                {
                    return new Result { Code = -1, Output = e.Message };
                }
            });
        }
    }

    public sealed class Adb
    {
        public const string DownloadUrl =
            "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
        readonly string root;

        public Adb(string root) { this.root = root; }

        /// <summary>The same search ALVR does, so that both talk to one adb server.</summary>
        public string Exe
        {
            get
            {
                return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                    .Select(d => d.Trim('"', ' '))
                    .Concat(new[] { Path.Combine(root, "platform-tools") })
                    .Where(d => d != "" && d.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                    .Select(d => Path.Combine(d, "adb.exe"))
                    .FirstOrDefault(File.Exists);
            }
        }

        public async Task Download()
        {
            string zip = Path.Combine(root, "platform-tools.zip");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            try
            {
                using (var client = new WebClient()) await client.DownloadFileTaskAsync(DownloadUrl, zip);
                await Task.Run(() => ZipFile.ExtractToDirectory(zip, root));
            }
            finally { File.Delete(zip); }
        }

        public Task<Tool.Result> Run(string arguments, int timeoutMs = 5000)
        {
            return Tool.Run(Exe, arguments, timeoutMs);
        }

        Task<Tool.Result> Shell(string serial, string command, int timeoutMs = 5000)
        {
            return Run("-s " + serial + " shell " + command, timeoutMs);
        }

        public async Task<AdbDevice[]> Devices()
        {
            return AdbDevice.Parse((await Run("devices", 10000)).Output);
        }

        /// <summary>0 when the app is not installed.</summary>
        public async Task<int> InstalledVersion(string serial)
        {
            var r = await Shell(serial, "dumpsys package " + AlvrSession.Package);
            Match m = Regex.Match(r.Output, @"versionCode=(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        public Task<Tool.Result> InstallApp(string serial, string apk)
        {
            return Run("-s " + serial + " install -r \"" + apk + "\"", 120000);
        }

        public Task<Tool.Result> StartVr(string serial)
        {
            return Shell(serial, "am start -n " + AlvrSession.Package + "/.HomeActivity --ez vr true --es pc "
                + PhoneSettings.PcName(Environment.MachineName));
        }

        /// <summary>
        /// "get", "set" with PhoneSettings.Write's text, or "calibrate". Answers with every setting
        /// in force, or null when the app is missing or of another version.
        /// </summary>
        public async Task<Dictionary<string, string>> Phone(string serial, string command, string values = null)
        {
            return PhoneSettings.Parse((await Shell(serial, "am broadcast -n " + AlvrSession.Package
                + "/.PcReceiver --include-stopped-packages --es cmd " + command
                + (values == null ? "" : " --es values " + values), 8000)).Output);
        }

        public async Task<bool> InVr(string serial)
        {
            // The same test as ALVR's is_activity_resumed(), for the VR screen only.
            var r = await Shell(serial, "dumpsys activity " + AlvrSession.Package);
            string line = r.Output.Split('\n').FirstOrDefault(l => l.Contains("mResumed"));
            return line != null && line.Contains("mResumed=true") && r.Output.Contains(".VrActivity");
        }

        public async Task<bool?> Recenter(string serial, int id, int mode)
        {
            var r = await Shell(serial, string.Format(
                "am broadcast -a {0}.RECENTER -p {0} --ei mode {1} --es id {2}",
                AlvrSession.Package, mode, id), 2000);
            return RecenterCommand.ParseBroadcast(r.Output, id);
        }

        public async Task<string> NetworkCounters(string serial)
        {
            return (await Shell(serial, "cat /proc/net/dev")).Output;
        }
    }

    public static class SteamVr
    {
        public static string LocalAppData
        {
            get { return Environment.GetEnvironmentVariable("LOCALAPPDATA"); }
        }

        public static string SteamDir
        {
            get
            {
                var dir = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                return dir == null ? null : dir.Replace('/', '\\');
            }
        }

        public static string Dir { get { return SteamLibraries.FindSteamVr(SteamDir); } }

        public static DriverRegistry Drivers
        {
            get { return new DriverRegistry(Path.Combine(LocalAppData, "openvr", "openvrpaths.vrpath")); }
        }

        public static bool Running { get { return Process.GetProcessesByName("vrserver").Length > 0; } }

        /// <summary>SteamVR starts its compositor only after the headset is activated.</summary>
        public static bool HeadsetReady
        {
            get
            {
                try
                {
                    var server = Process.GetProcessesByName("vrserver").FirstOrDefault();
                    // One left over from before a restart does not count.
                    return server != null && Process.GetProcessesByName("vrcompositor")
                        .Any(c => c.StartTime > server.StartTime);
                }
                catch (InvalidOperationException) { return false; } // ended meanwhile
                catch (System.ComponentModel.Win32Exception) { return false; }
            }
        }

        /// <summary>SteamVR ended, or did not open in two minutes.</summary>
        public static bool MayUnlist(bool running, bool ranSinceOpened, TimeSpan sinceOpened)
        {
            return !running && (ranSinceOpened || sinceOpened > TimeSpan.FromMinutes(2));
        }

        public static void Unregister(string driverDir)
        {
            if (Drivers.IsRegistered(driverDir)) Drivers.Change(driverDir, false);
        }

        /// <summary>Returns an error text, or null.</summary>
        public static string Register(string driverDir)
        {
            if (!Drivers.Exists)
            {
                if (Dir == null) return L.T("O SteamVR não está instalado.", "SteamVR is not installed.");
                // SteamVR writes the list on its first run; its own tool can do it before that.
                string tool = Path.Combine(Dir, "bin", "win64", "vrpathreg.exe");
                if (File.Exists(tool)) Tool.Run(tool, "adddriver \"" + driverDir + "\"", 10000).Wait();
                if (!Drivers.Exists) return L.T("Abra o SteamVR uma vez, feche e tente de novo.", "Open SteamVR once, close it and try again.");
            }
            if (!Drivers.IsRegistered(driverDir)) Drivers.Change(driverDir, true);
            return null;
        }

        static string SettingsFile
        {
            get { return SteamDir == null ? null : Path.Combine(SteamDir, "config", "steamvr.vrsettings"); }
        }

        /// <summary>After a crash SteamVR may keep an add-on off until someone turns it on.</summary>
        public static bool Blocked
        {
            get
            {
                if (SettingsFile == null || !File.Exists(SettingsFile)) return false;
                try
                {
                    var root = Json.Parse(File.ReadAllText(SettingsFile));
                    return Equals(Json.At(root, "driver_alvr_server", "blocked_by_safe_mode"), true);
                }
                catch (ArgumentException) { return false; }
            }
        }

        public static void Unblock()
        {
            var root = Json.Parse(File.ReadAllText(SettingsFile));
            Json.Set(root, new[] { "driver_alvr_server", "blocked_by_safe_mode" }, false);
            Json.Save(SettingsFile, root);
        }

        public static void Start()
        {
            // Asked to run something that is missing, Steam downloads it (2 GB) without a question.
            if (Dir == null) throw new InvalidOperationException(L.T("O SteamVR não está instalado.", "SteamVR is not installed."));
            Process.Start(new ProcessStartInfo("steam://rungameid/250820") { UseShellExecute = true });
        }

        /// <summary>Asks through ALVR first; what is left after 10 s is ended, as ALVR does.</summary>
        public static async Task Stop(AlvrApi api)
        {
            if (!await api.Send("ShutdownSteamvr"))
                foreach (var monitor in Process.GetProcessesByName("vrmonitor")) monitor.CloseMainWindow();
            for (int i = 0; i < 20 && Running; i++) await Task.Delay(500);
            foreach (string name in new[] { "vrmonitor", "vrserver" })
                foreach (var process in Process.GetProcessesByName(name))
                    try
                    {
                        process.Kill();
                        await Task.Run(() => process.WaitForExit(5000));
                    }
                    catch (Exception) { } // already gone
        }
    }

    public static class Firewall
    {
        const string Rule = "OrbitBox VR (Wi-Fi)";

        /// <summary>
        /// Windows asks for permission. Opens only ALVR's UDP ports, only for SteamVR's server and
        /// only to the local network. Port 8082 takes commands without a password, so it is closed
        /// to others even if the user accepts Windows' own question about vrserver.exe: a block
        /// wins over an allow, and this computer itself is never filtered.
        /// </summary>
        public static bool Change(string steamVrDir, bool add)
        {
            string commands = "netsh advfirewall firewall delete rule name=\"" + Rule + "\"";
            if (add)
            {
                string rule = "netsh advfirewall firewall add rule name=\"" + Rule + "\" dir=in program=\""
                    + Path.Combine(steamVrDir, "bin", "win64", "vrserver.exe") + "\" ";
                commands = rule + "action=block protocol=TCP localport=8082 && " + rule
                    + "action=allow protocol=UDP localport=5353,9943,9944 remoteip=localsubnet profile=private";
            }
            try
            {
                var info = new ProcessStartInfo("cmd.exe", "/d /c \"" + commands + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                using (var process = Process.Start(info))
                {
                    process.WaitForExit();
                    return process.ExitCode == 0;
                }
            }
            catch (System.ComponentModel.Win32Exception) { return false; } // the user said no
        }
    }

    /// <summary>How busy the graphics card's video encoder is, from Windows' own counters.</summary>
    public sealed class EncoderLoad : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Value { public int Status; public double Number; }
        [StructLayout(LayoutKind.Sequential)]
        struct Item { public IntPtr Name; public Value Value; }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhOpenQuery(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")]
        static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhGetFormattedCounterArray(IntPtr counter, int format, ref int size, out int count, IntPtr items);
        [DllImport("pdh.dll")]
        static extern int PdhCloseQuery(IntPtr query);

        readonly IntPtr query, counter;

        public EncoderLoad()
        {
            PdhOpenQuery(null, IntPtr.Zero, out query);
            // Each program has its own instance; NVIDIA, AMD and Intel name the engine differently.
            PdhAddEnglishCounter(query, @"\GPU Engine(*engtype_Video*Enc*)\Utilization Percentage", IntPtr.Zero, out counter);
            PdhCollectQueryData(query);
        }

        /// <summary>Percent since the last call, or null when this card does not report it.</summary>
        public double? Read()
        {
            int size = 0, count;
            if (PdhCollectQueryData(query) != 0) return null;
            PdhGetFormattedCounterArray(counter, 0x200, ref size, out count, IntPtr.Zero); // PDH_FMT_DOUBLE
            if (size == 0) return null;
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, 0x200, ref size, out count, memory) != 0) return null;
                double sum = 0;
                for (int i = 0; i < count; i++)
                {
                    var item = (Item)Marshal.PtrToStructure(memory + i * Marshal.SizeOf(typeof(Item)), typeof(Item));
                    if (item.Value.Status == 0 || item.Value.Status == 1) sum += item.Value.Number;
                }
                return Math.Min(100, sum);
            }
            finally { Marshal.FreeHGlobal(memory); }
        }

        public void Dispose() { PdhCloseQuery(query); }
    }

    /// <summary>A version published on GitHub that is newer than the installed one.</summary>
    public sealed class Release
    {
        public const string SetupFile = "OrbitBoxVR-Setup.exe";
        public string Version, Url, Sha256;

        /// <summary>Reads GitHub's answer; null when there is nothing newer that can be installed and checked.</summary>
        public static Release Newer(string json, string repository, string current)
        {
            var release = Json.Parse(json);
            string tag = (release["tag_name"] as string ?? "").TrimStart('v');
            Version published, mine;
            if (!System.Version.TryParse(tag, out published) || !System.Version.TryParse(current.Split('-')[0], out mine)
                || published <= mine) return null;
            foreach (Dictionary<string, object> asset in ((System.Collections.IEnumerable)release["assets"]).OfType<Dictionary<string, object>>())
            {
                string url = Json.At(asset, "browser_download_url") as string ?? "", digest = Json.At(asset, "digest") as string ?? "";
                if (Equals(Json.At(asset, "name"), SetupFile) && Regex.IsMatch(digest, "^sha256:[0-9a-f]{64}$")
                    && url.StartsWith("https://github.com/" + repository + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                    return new Release { Version = tag, Url = url, Sha256 = digest.Substring(7) };
            }
            return null;
        }

        /// <summary>Asks GitHub. Null when there is nothing newer; HttpRequestException without an answer.</summary>
        public static async Task<Release> Find(string repository, string current)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            {
                http.DefaultRequestHeaders.Add("User-Agent", "OrbitBoxVR");
                // Leaves out drafts and pre-releases.
                string address = "https://api.github.com/repos/" + repository + "/releases/latest";
                try
                {
                    using (var answer = await http.GetAsync(address))
                    {
                        if (answer.StatusCode == HttpStatusCode.NotFound) return null; // nothing published yet
                        answer.EnsureSuccessStatusCode();
                        return Newer(await answer.Content.ReadAsStringAsync(), repository, current);
                    }
                }
                catch (TaskCanceledException e) { throw new HttpRequestException("GitHub: timeout", e); }
            }
        }

        /// <summary>Downloads the installer to an empty folder and returns it only if its hash is right.</summary>
        public async Task<string> Download(string folder, Action<int> percent)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, SetupFile);
            using (var web = new WebClient())
            {
                long received = 0, before = -1;
                web.DownloadProgressChanged += (s, e) => { Interlocked.Exchange(ref received, e.BytesReceived); percent(e.ProgressPercentage); };
                Task download = web.DownloadFileTaskAsync(Url, file);
                // WebClient waits forever for a connection that went silent.
                while (await Task.WhenAny(download, Task.Delay(30000)) != download)
                {
                    long now = Interlocked.Read(ref received);
                    if (now == before) web.CancelAsync();
                    before = now;
                }
                await download;
            }
            if (await Task.Run(() => Manifest.Hash(file)) != Sha256)
            {
                Directory.Delete(folder, true);
                throw new IOException(L.T("o arquivo baixado não é o que foi publicado.", "the downloaded file is not the published one."));
            }
            return file;
        }
    }

    /// <summary>
    /// OrbitBoxVR\app is the driver folder and holds program and settings; OrbitBoxVR\app.previous is
    /// the version before the last update.
    /// </summary>
    public static class Installation
    {
        public const string Exe = "OrbitBoxVR.exe";
        /// <summary>
        /// ALVR's driver only restarts SteamVR when a program of this name runs from its folder. It
        /// is Companion.cs, which does nothing but live as long as OrbitBoxVR.exe.
        /// </summary>
        public const string CompanionExe = "ALVR Dashboard.exe";
        public const string SettingsFile = "orbitbox.json";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OrbitBoxVR";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly string[] UserData = { "session.json", SettingsFile, "platform-tools" };

        public static string Root { get { return Path.Combine(SteamVr.LocalAppData, "Programs", "OrbitBoxVR"); } }
        public static string App(string root) { return Path.Combine(root, "app"); }
        public static string Previous(string root) { return Path.Combine(root, "app.previous"); }

        /// <summary>Settings of PhoneVR 2.x, the program OrbitBox VR grew out of, as a starting point.</summary>
        public static void ImportPhoneVr(string root)
        {
            string old = Path.Combine(Path.GetDirectoryName(root), "PhoneVR", "app", "panel.json");
            string mine = Path.Combine(App(root), SettingsFile);
            if (File.Exists(old) && !File.Exists(mine)) File.Copy(old, mine);
        }

        public static bool StartsWithWindows
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue("OrbitBoxVR") != null;
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) key.SetValue("OrbitBoxVR", "\"" + Path.Combine(App(Root), Exe) + "\" --minimized");
                    else key.DeleteValue("OrbitBoxVR", false);
            }
        }

        public static void Install(Stream payload, string root)
        {
            string app = App(root), old = Previous(root);
            string staging = Path.Combine(root, "app.new"), older = Path.Combine(root, "app.older");
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            if (Directory.Exists(older)) Directory.Delete(older, true);
            Directory.CreateDirectory(staging);
            using (var zip = new ZipArchive(payload, ZipArchiveMode.Read)) zip.ExtractToDirectory(staging);
            string[] damaged = Manifest.Load(staging).Damaged(staging);
            if (damaged.Length > 0)
                throw new IOException(L.T("Arquivos danificados no instalador: ", "Damaged files in the installer: ") + string.Join(", ", damaged));

            if (Directory.Exists(app))
            {
                StopOwnAdb(root);
                foreach (string name in UserData)
                    CopyItem(Path.Combine(app, name), Path.Combine(staging, name));
                if (Directory.Exists(old)) Directory.Move(old, older);
                try { Directory.Move(app, old); } // refused while SteamVR has the driver loaded
                catch
                {
                    if (Directory.Exists(older)) Directory.Move(older, old);
                    Directory.Delete(staging, true);
                    throw;
                }
            }
            Directory.Move(staging, app);
            if (Directory.Exists(older)) Directory.Delete(older, true);
        }

        /// <summary>Back to the version before the last update; doing it twice undoes it.</summary>
        public static void Rollback(string root)
        {
            string app = App(root), old = Previous(root), temp = Path.Combine(root, "app.swap");
            if (Manifest.Load(old) == null) throw new IOException(L.T("Não há versão anterior guardada.", "There is no previous version to go back to."));
            StopOwnAdb(root);
            Directory.Move(app, temp);
            Directory.Move(old, app);
            Directory.Move(temp, old);
        }

        /// <summary>adb stays in memory after use and would keep its folder in place.</summary>
        public static void StopOwnAdb(string root)
        {
            string adb = Path.Combine(App(root), "platform-tools", "adb.exe");
            if (File.Exists(adb)) Tool.Run(adb, "kill-server", 5000).Wait();
        }

        static void CopyItem(string from, string to)
        {
            if (File.Exists(from)) File.Copy(from, to, true);
            if (!Directory.Exists(from)) return;
            Directory.CreateDirectory(to);
            foreach (string item in Directory.GetFileSystemEntries(from))
                CopyItem(item, Path.Combine(to, Path.GetFileName(item)));
        }

        static IEnumerable<string> Shortcuts()
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OrbitBox VR.lnk");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OrbitBox VR.lnk");
        }

        public static void AddToWindows(string root, bool desktopShortcut)
        {
            string exe = Path.Combine(App(root), Exe);
            foreach (string link in Shortcuts().Take(desktopShortcut ? 2 : 1))
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic shortcut = shell.CreateShortcut(link);
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = App(root);
                shortcut.Description = "OrbitBox VR";
                shortcut.Save();
            }
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", "OrbitBox VR");
                key.SetValue("DisplayVersion", Manifest.Load(App(root)).orbitbox);
                key.SetValue("Publisher", "Marcos Vinicius Beani de Oliveira");
                key.SetValue("DisplayIcon", exe);
                key.SetValue("InstallLocation", root);
                key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }

        /// <summary>Removes only what AddToWindows created.</summary>
        public static void RemoveFromWindows()
        {
            foreach (string link in Shortcuts()) if (File.Exists(link)) File.Delete(link);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            StartsWithWindows = false;
        }

        /// <summary>A running program cannot delete itself: cmd does it a moment after it ends.</summary>
        public static void DeleteFilesAfterExit(string root)
        {
            if (Manifest.Load(App(root)) == null)
                throw new IOException(L.T("Pasta do OrbitBox VR não reconhecida: ", "Not a folder of OrbitBox VR: ") + root);
            StopOwnAdb(root);
            // Only the two folders Install creates; the parent goes only if nothing else is in it.
            string command = string.Format(
                "/d /c \"ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{0}\" & rmdir /s /q \"{1}\" & rmdir \"{2}\"\"",
                App(root), Previous(root), root);
            Process.Start(new ProcessStartInfo("cmd.exe", command)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath(),
            });
        }
    }
}
