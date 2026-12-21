// Everything the program, the installer and the tests share and that touches neither windows nor
// network. C# 5 on purpose: it builds with the compiler that comes with Windows.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OrbitBox
{
    /// <summary>Both texts sit side by side where they are used, so neither can be forgotten.</summary>
    public static class L
    {
        public static bool English;
        public static string T(string portuguese, string english) { return English ? english : portuguese; }

        public static void Use(string language)
        {
            English = language == "en"
                || language != "pt" && CultureInfo.InstalledUICulture.TwoLetterISOLanguageName != "pt";
        }
    }

    public static class Json
    {
        static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        }
        public static Dictionary<string, object> Parse(string text)
        {
            return Serializer().Deserialize<Dictionary<string, object>>(text);
        }
        public static T Parse<T>(string text) { return Serializer().Deserialize<T>(text); }
        public static string Write(object value) { return Serializer().Serialize(value); }

        /// <summary>Follows names through nested objects; null when any of them is missing.</summary>
        public static object At(object node, params string[] path)
        {
            foreach (string name in path)
            {
                var map = node as Dictionary<string, object>;
                if (map == null || !map.TryGetValue(name, out node)) return null;
            }
            return node;
        }

        public static void Set(Dictionary<string, object> root, string[] path, object value)
        {
            var node = root;
            foreach (string name in path.Take(path.Length - 1))
            {
                object next;
                node.TryGetValue(name, out next);
                var map = next as Dictionary<string, object>;
                if (map == null) node[name] = map = new Dictionary<string, object>();
                node = map;
            }
            node[path[path.Length - 1]] = value;
        }

        /// <summary>A crash while writing must not leave half a file behind.</summary>
        public static void Save(string file, object value)
        {
            string temp = file + ".new";
            File.WriteAllText(temp, Write(value), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
    }

    public sealed class Settings
    {
        public string Transport = "usb"; // or "wifi"
        public string ManualIp = "";
        public bool HotkeyEnabled = true;
        public int HotkeyModifiers = 3; // MOD_ALT | MOD_CONTROL
        public int HotkeyKey = 0x79; // F10
        public int JoystickId = -1;
        public int JoystickButton = -1;
        public string Codec = "H264";
        public int BitrateMbps = 30;
        public int Fps = 60;
        public int ResolutionPercent = 100;
        public bool GameAudio = false;
        public int LastOperation = 0;
        public bool FirewallRuleAdded = false;
        public string Theme = "system"; // or "dark", "light"
        public string Language = "system"; // or "pt", "en"

        public static Settings Load(string file)
        {
            try
            {
                var s = Json.Parse<Settings>(File.ReadAllText(file)) ?? new Settings();
                s.Sanitize();
                return s;
            }
            // Missing, unreadable or damaged; the serializer throws plain Exception for wrong types.
            catch (Exception) { return new Settings(); }
        }

        public void Sanitize()
        {
            if (Transport != "wifi") Transport = "usb";
            ManualIp = ManualIp ?? "";
            if (Codec != "Hevc") Codec = "H264";
            BitrateMbps = Math.Max(5, Math.Min(200, BitrateMbps));
            if (!new[] { 60, 72, 90, 120 }.Contains(Fps)) Fps = 60;
            ResolutionPercent = Math.Max(40, Math.Min(150, ResolutionPercent));
            if (Theme != "dark" && Theme != "light") Theme = "system";
            if (Language != "pt" && Language != "en") Language = "system";
            if (LastOperation < 0 || LastOperation > RecenterCommand.MaxId) LastOperation = 0;
        }

        public void Save(string file) { Json.Save(file, this); }

        /// <summary>Codec, bitrate and resolution that go together; null when the user mixed their own.</summary>
        public string Quality
        {
            get { return Qualities.Where(q => q.Value[0] == BitrateMbps && q.Value[1] == ResolutionPercent).Select(q => q.Key).FirstOrDefault(); }
            set { BitrateMbps = Qualities[value][0]; ResolutionPercent = Qualities[value][1]; }
        }
        static readonly Dictionary<string, int[]> Qualities = new Dictionary<string, int[]>
        {
            { "light", new[] { 20, 70 } }, { "balanced", new[] { 30, 100 } }, { "sharp", new[] { 60, 120 } },
        };
    }

    /// <summary>Settings that live in the phone, as PcReceiver.kt sends them: "ipd:60,fov:40,smooth:1".</summary>
    public static class PhoneSettings
    {
        /// <summary>Null when the app did not answer.</summary>
        public static Dictionary<string, string> Parse(string broadcast)
        {
            Match m = Regex.Match(broadcast ?? "", @"result=1, data=""([^""]*)""");
            if (!m.Success) return null;
            return m.Groups[1].Value.Split(',').Select(p => p.Split(new[] { ':' }, 2)).Where(p => p.Length == 2)
                .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
        }

        /// <summary>The text goes through the phone's shell, so nothing else may be in it.</summary>
        public static string Write(string key, string value)
        {
            string text = key + ":" + value;
            if (!Regex.IsMatch(text, @"^[a-z0-9]+:[a-z0-9.\-]+\z")) throw new ArgumentException(text);
            return text;
        }

        /// <summary>This computer's name in a form that is safe in a shell and in a network message.</summary>
        public static string PcName(string machine) { return Regex.Replace(machine, "[^A-Za-z0-9_-]", ""); }
    }

    /// <summary>ALVR's own session.json: what OrbitBox VR needs different from the defaults.</summary>
    public static class AlvrSession
    {
        public const string WiredClient = "client.wired";
        public const string ManualClient = "orbitbox.manual";
        public const string Package = "orbitbox.vr";

        static KeyValuePair<string[], object> Value(string path, object value)
        {
            return new KeyValuePair<string[], object>(
                ("session_settings." + path).Split('.'), value);
        }

        /// <summary>Whether phones on the network are answered.</summary>
        public static KeyValuePair<string[], object> Discovery(bool on)
        {
            return Value("connection.client_discovery.enabled", on);
        }

        public static List<KeyValuePair<string[], object>> Values(Settings s)
        {
            double scale = s.ResolutionPercent / 100.0;
            return new List<KeyValuePair<string[], object>>
            {
                Value("video.preferred_codec.variant", s.Codec),
                Value("video.bitrate.mode.variant", "ConstantMbps"),
                Value("video.bitrate.mode.ConstantMbps", s.BitrateMbps),
                Value("video.preferred_fps", (double)s.Fps),
                Value("video.transcoding_view_resolution.variant", "Scale"),
                Value("video.transcoding_view_resolution.Scale", scale),
                Value("video.emulated_headset_view_resolution.variant", "Scale"),
                Value("video.emulated_headset_view_resolution.Scale", scale),
                Value("video.foveated_encoding.enabled", false),
                Value("audio.game_audio.enabled", s.GameAudio),
                Value("audio.microphone.enabled", false),
                // The phone owns the origin of the view; two of them drift apart (issue #459).
                Value("headset.position_recentering_mode.variant", "Disabled"),
                Value("headset.rotation_recentering_mode.variant", "Disabled"),
                // The viewer has no controllers; fake ones compete with wheel and gamepad.
                Value("headset.controllers.enabled", false),
                Value("connection.wired_client_type.variant", "Custom"),
                Value("connection.wired_client_type.Custom", Package),
                Value("connection.wired_client_autolaunch", false),
                Discovery(true),
                Value("connection.client_discovery.content.auto_trust_clients", false),
                // Carries the phone's answer to a recenter command.
                Value("extra.logging.client_log_report_level.enabled", true),
                Value("extra.logging.client_log_report_level.content.variant", "Info"),
                Value("extra.open_setup_wizard", false),
                Value("extra.new_version_popup.enabled", false),
            };
        }

        /// <summary>
        /// For when the server is not running. ALVR fills in whatever is missing from its defaults,
        /// and everything else the user had stays. No phone can connect yet: a connection before
        /// SteamVR has activated the headset crashes vrserver inside ALVR's driver. OrbitBox VR lets
        /// them in through the API when SteamVr.HeadsetReady.
        /// </summary>
        public static void Prepare(string file, Settings settings)
        {
            Dictionary<string, object> root = null;
            if (File.Exists(file))
            {
                try { root = Json.Parse(File.ReadAllText(file)); }
                catch (ArgumentException) { File.Copy(file, file + ".invalid", true); }
            }
            if (root == null) root = new Dictionary<string, object>();
            foreach (var value in Values(settings)) Json.Set(root, value.Key, value.Value);

            var clients = Json.At(root, "client_connections") as Dictionary<string, object>;
            if (clients == null) root["client_connections"] = clients = new Dictionary<string, object>();
            foreach (string client in WantedClients(settings).Keys) clients.Remove(client);
            Json.Set(root, Discovery(false).Key, false);
            Json.Save(file, root);
        }

        /// <summary>
        /// Entries OrbitBox VR manages, with their fixed addresses; null means it must not exist. While
        /// the wired entry exists ALVR never looks at the Wi-Fi, so only one can be there.
        /// </summary>
        public static Dictionary<string, string[]> WantedClients(Settings s)
        {
            bool usb = s.Transport == "usb";
            return new Dictionary<string, string[]>
            {
                { WiredClient, usb ? new string[0] : null },
                { ManualClient, !usb && s.ManualIp != "" ? new[] { s.ManualIp } : null },
            };
        }
    }

    /// <summary>Mirror of orbitbox::RecenterCommands (recenter_origin.h).</summary>
    public static class RecenterCommand
    {
        public const int Yaw = 1;
        public const int Full = 2;
        // The value travels in a 32-bit float, exact up to 2^24.
        public const int MaxId = (1 << 22) - 1;

        public static int NextId(int last) { return last >= MaxId ? 1 : last + 1; }
        public static int Encode(int id, int mode) { return id * 4 + mode; }

        static readonly Regex Ack = new Regex(@"OBX_RECENTER_ACK id=(\d+) ok=([01])");

        public static bool TryParseAck(string log, out int id, out bool ok)
        {
            Match m = Ack.Match(log ?? "");
            id = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            ok = m.Success && m.Groups[2].Value == "1";
            return m.Success;
        }

        // am prints: Broadcast completed: result=1, data="17"
        static readonly Regex Broadcast = new Regex(@"result=(-?\d+)(?:, data=""([^""]*)"")?");

        /// <summary>Null: the app did not answer. Otherwise whether the view was recentered.</summary>
        public static bool? ParseBroadcast(string output, int id)
        {
            Match m = Broadcast.Match(output ?? "");
            if (!m.Success || m.Groups[2].Value != id.ToString(CultureInfo.InvariantCulture)) return null;
            return m.Groups[1].Value == "1";
        }
    }

    public static class Percentile
    {
        /// <summary>Same rank as frame_stats.h. The list must not be empty.</summary>
        public static double[] Of(IEnumerable<double> samples, params double[] points)
        {
            double[] sorted = samples.OrderBy(v => v).ToArray();
            return points.Select(p => sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))]).ToArray();
        }
    }

    /// <summary>Latency of the last 10 seconds, as ALVR measures it for every frame shown.</summary>
    public sealed class LatencyWindow
    {
        readonly Queue<KeyValuePair<DateTime, double>> samples = new Queue<KeyValuePair<DateTime, double>>();
        readonly Queue<string> frames = new Queue<string>();
        // Comes once per frame; reading the one number is much cheaper than parsing all of it.
        static readonly Regex Total = new Regex(@"""total_pipeline_latency_s"":([0-9.eE+-]+)");

        /// <summary>False when the event is not a frame measurement.</summary>
        public bool Add(string message, DateTime now)
        {
            if (message.IndexOf("\"GraphStatistics\"", StringComparison.Ordinal) < 0) return false;
            Match m = Total.Match(message);
            double seconds;
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out seconds) && seconds > 0)
                samples.Enqueue(new KeyValuePair<DateTime, double>(now, seconds * 1000));
            frames.Enqueue(message);
            if (frames.Count > 30) frames.Dequeue();
            return true;
        }

        /// <summary>
        /// Where the time of the last 30 frames went, in ms: game, encoding, network, decoding,
        /// display. Null without frames.
        /// </summary>
        public double[] Stages()
        {
            if (frames.Count == 0) return null;
            var all = frames.Select(f => Json.At(Json.Parse(f), "event_type", "data")).ToArray();
            Func<string, double> mean = name => all.Average(f => Convert.ToDouble(Json.At(f, name) ?? 0)) * 1000;
            return new[]
            {
                mean("game_time_s"), mean("server_compositor_s") + mean("encoder_s"), mean("network_s"),
                mean("decoder_s") + mean("decoder_queue_s"), mean("client_compositor_s") + mean("vsync_queue_s"),
            };
        }

        /// <summary>p50, p95 and p99 in ms; null without recent frames.</summary>
        public double[] Percentiles(DateTime now)
        {
            while (samples.Count > 0 && samples.Peek().Key < now.AddSeconds(-10)) samples.Dequeue();
            return samples.Count == 0 ? null : Percentile.Of(samples.Select(s => s.Value), .50, .95, .99);
        }
    }

    /// <summary>Seconds to wait before each new try: 2, 4, 8... up to 30.</summary>
    public sealed class Backoff
    {
        int failures;
        DateTime next;
        public bool Ready(DateTime now) { return now >= next; }
        public void Tried(DateTime now)
        {
            next = now.AddSeconds(Math.Min(30, 2 << Math.Min(failures++, 4)));
        }
        public void Reset() { failures = 0; next = DateTime.MinValue; }
    }

    /// <summary>One press of a wheel or gamepad button, however much the contact bounces.</summary>
    public sealed class ButtonEdge
    {
        bool down;
        DateTime last;
        public bool Pressed(bool now, DateTime time)
        {
            bool edge = now && !down && time - last >= TimeSpan.FromMilliseconds(500);
            down = now;
            if (edge) last = time;
            return edge;
        }
    }

    public static class Report
    {
        /// <summary>Takes addresses, device names and the Windows user out of a log.</summary>
        public static string Redact(string log, string user, params string[] serials)
        {
            log = Regex.Replace(log, @"\b\d{1,3}(\.\d{1,3}){3}\b", "<ip>");
            log = Regex.Replace(log, @"\b\d+(?=\.client)", "<aparelho>");
            foreach (string secret in serials.Concat(new[] { user }).Where(s => !string.IsNullOrEmpty(s)))
                log = Regex.Replace(log, Regex.Escape(secret), "<oculto>", RegexOptions.IgnoreCase);
            return log;
        }
    }

    /// <summary>SteamVR's list of add-on drivers. Only OrbitBox VR's own entry is changed unasked.</summary>
    public sealed class DriverRegistry
    {
        readonly string file;
        public DriverRegistry(string file) { this.file = file; }
        public bool Exists { get { return File.Exists(file); } }

        static bool Same(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }

        public string[] Drivers()
        {
            if (!Exists) return new string[0];
            var list = Json.At(Json.Parse(File.ReadAllText(file)), "external_drivers") as IEnumerable;
            return list == null ? new string[0] : list.OfType<string>().ToArray();
        }

        public bool IsRegistered(string dir) { return Drivers().Any(d => Same(d, dir)); }

        /// <summary>Other copies of the ALVR driver. Two of them fight for the same ports.</summary>
        public string[] Conflicts(string ownDir)
        {
            return Drivers().Where(d => !Same(d, ownDir) && IsAlvr(d)).ToArray();
        }

        static bool IsAlvr(string dir)
        {
            try
            {
                string manifest = File.ReadAllText(Path.Combine(dir, "driver.vrdrivermanifest"));
                return (Json.At(Json.Parse(manifest), "name") as string) == "alvr_server";
            }
            catch (Exception) { return false; } // gone or unreadable: SteamVR cannot load it either
        }

        public void Change(string dir, bool register)
        {
            var root = Json.Parse(File.ReadAllText(file));
            var drivers = Drivers().Where(d => !Same(d, dir)).ToList();
            if (register) drivers.Add(dir);
            root["external_drivers"] = drivers;
            Json.Save(file, root);
        }
    }

    public static class SteamLibraries
    {
        /// <summary>SteamVR's folder in any Steam library, on any disk, or null.</summary>
        public static string FindSteamVr(string steamDir)
        {
            if (string.IsNullOrEmpty(steamDir)) return null;
            var libraries = new List<string> { steamDir };
            string vdf = Path.Combine(steamDir, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf)) libraries.AddRange(ParseLibraryPaths(File.ReadAllText(vdf)));
            return libraries
                .Where(l => IsInstalled(Path.Combine(l, "steamapps", "appmanifest_250820.acf")))
                .Select(l => Path.Combine(l, "steamapps", "common", "SteamVR"))
                .FirstOrDefault(Directory.Exists);
        }

        /// <summary>While Steam still downloads it, file and folder already exist.</summary>
        static bool IsInstalled(string appManifest)
        {
            if (!File.Exists(appManifest)) return false;
            Match m = Regex.Match(File.ReadAllText(appManifest), "\"StateFlags\"\\s+\"(\\d+)\"");
            return m.Success && (int.Parse(m.Groups[1].Value) & 4) != 0; // StateFullyInstalled
        }

        public static IEnumerable<string> ParseLibraryPaths(string vdf)
        {
            return Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace(@"\\", @"\"));
        }
    }

    /// <summary>manifest.json of an installation: versions and the hash of every file.</summary>
    public sealed class Manifest
    {
        public string orbitbox;
        public string alvr;
        public int apkVersionCode;
        public Dictionary<string, string> files = new Dictionary<string, string>();

        public static Manifest Load(string dir)
        {
            string file = Path.Combine(dir, "manifest.json");
            return File.Exists(file) ? Json.Parse<Manifest>(File.ReadAllText(file)) : null;
        }

        public static string Hash(string file)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Files that are missing or differ from what was installed.</summary>
        public string[] Damaged(string dir)
        {
            return files.Where(f =>
            {
                string path = Path.Combine(dir, f.Key);
                return !File.Exists(path) || Hash(path) != f.Value;
            }).Select(f => f.Key).ToArray();
        }
    }

    public sealed class AdbDevice
    {
        public string Serial, State;

        /// <summary>Output of "adb devices", without devices connected over the network.</summary>
        public static AdbDevice[] Parse(string output)
        {
            return (output ?? "").Split('\n')
                .Select(l => l.Trim().Split(new[] { '\t' }, 2))
                .Where(p => p.Length == 2 && !p[0].Contains(":"))
                .Select(p => new AdbDevice { Serial = p[0], State = p[1].Trim() })
                .ToArray();
        }

        /// <summary>Received bytes of an interface in /proc/net/dev; -1 when it is not there.</summary>
        public static long ReceivedBytes(string procNetDev, string name)
        {
            Match m = Regex.Match(procNetDev ?? "", @"^\s*" + Regex.Escape(name) + @":\s*(\d+)", RegexOptions.Multiline);
            return m.Success ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        }
    }
}
