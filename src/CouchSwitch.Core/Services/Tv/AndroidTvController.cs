using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using CouchSwitch.Models;

namespace CouchSwitch.Services.Tv;

public class AndroidTvController : ITvController
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref uint phyAddrLen);

    public string ResolveAdbPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
            return configuredPath;

        string exeName = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        string localTools = Path.Combine(AppSettings.AppDataFolder, "platform-tools", exeName);
        if (File.Exists(localTools))
            return localTools;

        if (OperatingSystem.IsLinux())
        {
            string[] linuxPaths = { "/usr/bin/adb", "/usr/local/bin/adb", "/snap/bin/adb" };
            foreach (string p in linuxPaths)
            {
                if (File.Exists(p)) return p;
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            string wingetPackages = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WinGet", "Packages");

            if (Directory.Exists(wingetPackages))
            {
                var found = Directory.EnumerateFiles(wingetPackages, "adb.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (found != null) return found;
            }
        }

        return "adb";
    }

    public async Task<string> DownloadOfficialAdbAsync(IProgress<string>? status = null)
    {
        string url = OperatingSystem.IsLinux()
            ? "https://dl.google.com/android/repository/platform-tools-latest-linux.zip"
            : "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

        string targetDir = AppSettings.AppDataFolder;
        string zipPath = Path.Combine(targetDir, "platform-tools.zip");
        string extractDir = Path.Combine(targetDir, "platform-tools");

        status?.Report("Downloading official Google Android Platform-Tools...");
        using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
        {
            byte[] bytes = await client.GetByteArrayAsync(url);
            await File.WriteAllBytesAsync(zipPath, bytes);
        }

        status?.Report("Extracting ADB...");
        if (Directory.Exists(extractDir))
            Directory.Delete(extractDir, true);

        ZipFile.ExtractToDirectory(zipPath, targetDir, true);
        File.Delete(zipPath);

        string exeName = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        string adbBin = Path.Combine(extractDir, exeName);

        if (OperatingSystem.IsLinux() && File.Exists(adbBin))
        {
            try
            {
                File.SetUnixFileMode(adbBin,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            catch { }
        }

        status?.Report(File.Exists(adbBin) ? "ADB installed successfully." : $"Failed to locate extracted {exeName}.");
        return adbBin;
    }

    public async Task<List<DiscoveredTvDevice>> ScanNetworkForGoogleTvsAsync(IProgress<string>? status = null)
    {
        var results = new List<DiscoveredTvDevice>();
        string? localPrefix = GetLocalIpv4Prefix();
        if (localPrefix == null) return results;

        status?.Report($"Scanning {localPrefix}.1-254 for Google TV / Android TV devices...");
        var pingTasks = Enumerable.Range(1, 254).Select(async i =>
        {
            string ip = $"{localPrefix}.{i}";
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(ip, 350);
                if (reply.Status == IPStatus.Success) return ip;
            }
            catch { }
            return null;
        });

        var aliveIps = (await Task.WhenAll(pingTasks)).Where(ip => ip != null).Cast<string>().ToList();

        var probeTasks = aliveIps.Select(async ip =>
        {
            try
            {
                string json = await Http.GetStringAsync($"http://{ip}:8008/setup/eureka_info");
                using var doc = JsonDocument.Parse(json);
                string name = doc.RootElement.TryGetProperty("name", out var n) ? (n.GetString() ?? "Google TV") : "Google TV";
                string mac = GetMacByArp(ip);
                return new DiscoveredTvDevice(name, ip, mac);
            }
            catch
            {
                if (await IsTcpPortOpenAsync(ip, 5555, 250))
                {
                    return new DiscoveredTvDevice("Android TV (ADB)", ip, GetMacByArp(ip));
                }
                return null;
            }
        });

        var found = await Task.WhenAll(probeTasks);
        results.AddRange(found.Where(d => d != null)!);
        status?.Report($"Found {results.Count} Smart TV(s) on local network.");
        return results;
    }

    public async Task<(bool Authorized, List<HdmiInputOption> Inputs, string Message)> PairAndDetectHdmiInputsAsync(SmartTvConfig config)
    {
        string adb = ResolveAdbPath(config.AdbPath);
        if (string.IsNullOrWhiteSpace(config.IpAddress))
            return (false, new(), "Please enter or scan the TV IP address first.");

        string endpoint = $"{config.IpAddress}:5555";
        string preDevices = await RunAdbAsync(adb, "devices", 4000);
        bool alreadyAuthorized = preDevices.Contains($"{endpoint}\tdevice", StringComparison.OrdinalIgnoreCase);

        if (!alreadyAuthorized)
        {
            // Force a fresh RSA handshake if a stale unauthorized/offline session is cached by the ADB daemon
            if (preDevices.Contains(endpoint, StringComparison.OrdinalIgnoreCase))
            {
                await RunAdbAsync(adb, $"disconnect {endpoint}", 3000);
                string afterDisc = await RunAdbAsync(adb, "devices", 3000);
                if (afterDisc.Contains(endpoint, StringComparison.OrdinalIgnoreCase))
                {
                    await RunAdbAsync(adb, "kill-server", 4000);
                    await Task.Delay(500);
                    await RunAdbAsync(adb, "start-server", 5000);
                }
            }

            string connectOut = await RunAdbAsync(adb, $"connect {endpoint}", 6000);
            await Task.Delay(1500);
            string devicesOut = await RunAdbAsync(adb, "devices", 4000);

            if (devicesOut.Contains($"{endpoint}\tunauthorized", StringComparison.OrdinalIgnoreCase) ||
                connectOut.Contains("failed to authenticate", StringComparison.OrdinalIgnoreCase))
            {
                return (false, new(), "Check your TV Home screen now (exit HDMI input if needed). Tick 'Always allow from this computer', click Allow, and press Pair again.");
            }

            if (!devicesOut.Contains($"{endpoint}\tdevice", StringComparison.OrdinalIgnoreCase))
            {
                return (false, new(), $"Could not connect to {endpoint}. Ensure ADB / Network Debugging is enabled in TV Developer Options. ({connectOut.Trim()})");
            }
        }

        // Unlock Networked Standby on TCL models and keep network interface awake
        await RunAdbAsync(adb, $"-s {endpoint} shell settings put system com.tcl.initSetup.BASICMODEL false", 3000);
        await RunAdbAsync(adb, $"-s {endpoint} shell settings put global wifi_sleep_policy 2", 3000);

        string dump = await RunAdbAsync(adb, $"-s {endpoint} shell dumpsys tv_input", 6000);
        var inputs = ParseHdmiInputs(dump);
        return (true, inputs, $"Connected. Detected {inputs.Count} HDMI input(s).");
    }

    public async Task WakeAndSwitchInputAsync(SmartTvConfig config, CancellationToken ct = default)
    {
        if (!config.WakeTvOnCouch) return;

        if (!string.IsNullOrWhiteSpace(config.MacAddress))
        {
            SendWakeOnLan(config.MacAddress);
            await Task.Delay(300, ct);
            SendWakeOnLan(config.MacAddress);
        }

        if (string.IsNullOrWhiteSpace(config.IpAddress)) return;

        string adb = ResolveAdbPath(config.AdbPath);
        string endpoint = $"{config.IpAddress}:5555";

        // Purge stale 'offline' ADB state and wait for TV Ethernet/Wi-Fi to finish WoL wakeup
        await EnsureAdbOnlineAsync(adb, endpoint, config.MacAddress, maxAttempts: 10, ct);

        await RunAdbAsync(adb, $"-s {endpoint} shell input keyevent 224", 3000); // KEYCODE_WAKEUP
        await Task.Delay(1200, ct);

        if (!string.IsNullOrWhiteSpace(config.HdmiUri))
        {
            await RunAdbAsync(adb, $"-s {endpoint} shell am start -a android.intent.action.VIEW -d \"{config.HdmiUri}\"", 3000);
        }
    }

    public async Task ConfirmInputAsync(SmartTvConfig config, CancellationToken ct = default)
    {
        if (!config.WakeTvOnCouch || string.IsNullOrWhiteSpace(config.IpAddress) || string.IsNullOrWhiteSpace(config.HdmiUri))
            return;

        string adb = ResolveAdbPath(config.AdbPath);
        string endpoint = $"{config.IpAddress}:5555";
        await EnsureAdbOnlineAsync(adb, endpoint, config.MacAddress, maxAttempts: 3, ct);
        await RunAdbAsync(adb, $"-s {endpoint} shell am start -a android.intent.action.VIEW -d \"{config.HdmiUri}\"", 3000);
    }

    public async Task SleepTvAsync(SmartTvConfig config, CancellationToken ct = default)
    {
        if (!config.SleepTvOnDesk || string.IsNullOrWhiteSpace(config.IpAddress)) return;

        string adb = ResolveAdbPath(config.AdbPath);
        string endpoint = $"{config.IpAddress}:5555";
        await EnsureAdbOnlineAsync(adb, endpoint, macAddress: null, maxAttempts: 2, ct);
        await RunAdbAsync(adb, $"-s {endpoint} shell input keyevent 223", 3000); // KEYCODE_SLEEP
        // Disconnect cleanly so adb does not cache a stale 'offline' socket during TV standby
        await RunAdbAsync(adb, $"disconnect {endpoint}", 2000);
    }

    private static async Task<bool> EnsureAdbOnlineAsync(string adb, string endpoint, string? macAddress, int maxAttempts, CancellationToken ct)
    {
        if (await IsAdbEndpointOnlineAsync(adb, endpoint))
            return true;

        for (int attempt = 0; attempt < maxAttempts && !ct.IsCancellationRequested; attempt++)
        {
            // Clear stale offline entry before reconnecting
            await RunAdbAsync(adb, $"disconnect {endpoint}", 2000);

            if (attempt > 0 && attempt % 2 == 0 && !string.IsNullOrWhiteSpace(macAddress))
            {
                SendWakeOnLan(macAddress);
            }

            await RunAdbAsync(adb, $"connect {endpoint}", 2500);
            if (await IsAdbEndpointOnlineAsync(adb, endpoint))
                return true;

            await Task.Delay(1200, ct);
        }

        return false;
    }

    private static async Task<bool> IsAdbEndpointOnlineAsync(string adb, string endpoint)
    {
        string devicesOut = await RunAdbAsync(adb, "devices", 2500);
        return devicesOut.Contains($"{endpoint}\tdevice", StringComparison.OrdinalIgnoreCase);
    }

    public static void SendWakeOnLan(string macAddress)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return;
            string cleanHex = new string(macAddress.Where(Uri.IsHexDigit).ToArray());
            if (cleanHex.Length != 12) return;

            byte[] macBytes = Enumerable.Range(0, 6)
                .Select(i => Convert.ToByte(cleanHex.Substring(i * 2, 2), 16))
                .ToArray();

            byte[] packet = new byte[6 + 16 * 6];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int i = 0; i < 16; i++) Buffer.BlockCopy(macBytes, 0, packet, 6 + i * 6, 6);

            bool sentOnInterface = false;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] ipBytes = ua.Address.GetAddressBytes();
                    if (ipBytes[0] == 169 && ipBytes[1] == 254) continue;

                    try
                    {
                        using var udp = new UdpClient(new IPEndPoint(ua.Address, 0));
                        udp.EnableBroadcast = true;

                        // Directed subnet broadcast (required on Linux where 255.255.255.255 may be dropped)
                        if (ua.IPv4Mask != null)
                        {
                            byte[] maskBytes = ua.IPv4Mask.GetAddressBytes();
                            byte[] bcastBytes = new byte[4];
                            for (int i = 0; i < 4; i++)
                                bcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);

                            var subnetBroadcast = new IPAddress(bcastBytes);
                            udp.Send(packet, packet.Length, new IPEndPoint(subnetBroadcast, 9));
                            udp.Send(packet, packet.Length, new IPEndPoint(subnetBroadcast, 7));
                        }

                        udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
                        sentOnInterface = true;
                    }
                    catch { }
                }
            }

            if (!sentOnInterface)
            {
                using var fallback = new UdpClient();
                fallback.EnableBroadcast = true;
                fallback.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
            }
        }
        catch { }
    }

    private static List<HdmiInputOption> ParseHdmiInputs(string dump)
    {
        var results = new List<HdmiInputOption>();
        var deviceToPort = new Dictionary<string, string>();

        foreach (Match m in Regex.Matches(dump, @"TvInputHardwareInfo\s*\{id=(\d+)[^}]*hdmi_port=(\d+)"))
        {
            deviceToPort[m.Groups[1].Value] = m.Groups[2].Value;
        }

        foreach (Match m in Regex.Matches(dump, @"^\s*(\d+):\s*([\w\./]+HW\w+|[\w\./]+Hdmi\w*)", RegexOptions.Multiline))
        {
            string devId = m.Groups[1].Value;
            string inputId = m.Groups[2].Value.Trim();
            if (deviceToPort.TryGetValue(devId, out string? hdmiNum))
            {
                string encoded = inputId.Replace("/", "%2F");
                results.Add(new HdmiInputOption($"HDMI {hdmiNum} ({inputId.Split('/').Last()})", $"content://android.media.tv/passthrough/{encoded}"));
            }
        }

        if (results.Count == 0)
        {
            int idx = 1;
            foreach (Match m in Regex.Matches(dump, @"id=([\w\.]+/[\w\.]*(?:PassThrough|Hdmi|External)[\w\.]*/\w+)", RegexOptions.IgnoreCase))
            {
                string inputId = m.Groups[1].Value;
                string encoded = inputId.Replace("/", "%2F");
                string uri = $"content://android.media.tv/passthrough/{encoded}";
                if (results.All(r => r.Uri != uri))
                {
                    results.Add(new HdmiInputOption($"Input {idx++} ({inputId.Split('/').Last()})", uri));
                }
            }
        }

        return results.OrderBy(r => r.Label).ToList();
    }

    private static async Task<string> RunAdbAsync(string adbPath, string arguments, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = adbPath,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return "";
            using var cts = new CancellationTokenSource(timeoutMs);
            string stdOut = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            string stdErr = await proc.StandardError.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
            return stdOut + "\n" + stdErr;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string? GetLocalIpv4Prefix()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    string ip = ua.Address.ToString();
                    if (!ip.StartsWith("169.254."))
                    {
                        var octets = ip.Split('.');
                        return $"{octets[0]}.{octets[1]}.{octets[2]}";
                    }
                }
            }
        }
        return null;
    }

    private static string GetMacByArp(string ipAddress)
    {
        if (OperatingSystem.IsLinux())
        {
            return GetMacByArpLinux(ipAddress);
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (!IPAddress.TryParse(ipAddress, out var ip)) return "";
                byte[] mac = new byte[6];
                uint len = (uint)mac.Length;
                int dest = BitConverter.ToInt32(ip.GetAddressBytes(), 0);
                if (SendARP(dest, 0, mac, ref len) == 0)
                {
                    return string.Join("-", mac.Take((int)len).Select(b => b.ToString("X2")));
                }
            }
            catch { }
        }

        return "";
    }

    private static string GetMacByArpLinux(string ipAddress)
    {
        try
        {
            if (File.Exists("/proc/net/arp"))
            {
                foreach (string line in File.ReadLines("/proc/net/arp").Skip(1))
                {
                    var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (cols.Length >= 4 && string.Equals(cols[0], ipAddress, StringComparison.Ordinal))
                    {
                        string mac = cols[3].Trim().ToUpperInvariant().Replace(':', '-');
                        if (mac != "00-00-00-00-00-00") return mac;
                    }
                }
            }
        }
        catch { }

        try
        {
            var psi = new ProcessStartInfo("ip", $"neigh show {ipAddress}")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(1500);
                var m = Regex.Match(output, @"lladdr\s+([0-9a-fA-F:]{17})");
                if (m.Success)
                    return m.Groups[1].Value.ToUpperInvariant().Replace(':', '-');
            }
        }
        catch { }

        return "";
    }

    private static async Task<bool> IsTcpPortOpenAsync(string ip, int port, int timeoutMs)
    {
        try
        {
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync(ip, port);
            var completed = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));
            return completed == connectTask && client.Connected;
        }
        catch { return false; }
    }
}
