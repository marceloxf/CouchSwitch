using System.Management;
using System.Runtime.InteropServices;
using CouchSwitch.Models;
using CouchSwitch.Services;
using Microsoft.Win32;

namespace CouchSwitch.Platform.Windows;

public class WindowsHardwareProbe : IHardwareProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    public RawHardwareInfo Probe()
    {
        var (gpuName, gpuVendor, wmiVramBytes) = QueryPrimaryGpuWmi();
        int regVramGb = QueryRegistryVramGb(gpuName);
        int vramGb = regVramGb > 0
            ? regVramGb
            : wmiVramBytes > 0
                ? Math.Max(1, (int)Math.Round(wmiVramBytes / (1024.0 * 1024.0 * 1024.0)))
                : 8;

        var (cpuName, cores, threads) = QueryCpuWmi();
        int ramGb = QuerySystemRamGb();

        return new RawHardwareInfo(gpuName, gpuVendor, vramGb, cpuName, cores, threads, ramGb);
    }

    private static (string Name, string Vendor, ulong AdapterRam) QueryPrimaryGpuWmi()
    {
        var list = new List<(string Name, ulong Ram)>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string? name = obj["Name"]?.ToString()?.Trim();
                ulong ram = 0;
                if (obj["AdapterRAM"] != null)
                    ulong.TryParse(obj["AdapterRAM"].ToString(), out ram);

                if (!string.IsNullOrWhiteSpace(name))
                    list.Add((name, ram));
            }
        }
        catch { }

        var best = list.FirstOrDefault(g =>
            !g.Name.Contains("Parsec", StringComparison.OrdinalIgnoreCase) &&
            !g.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
            !g.Name.Contains("Remote", StringComparison.OrdinalIgnoreCase) &&
            !g.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase));

        string chosenName = string.IsNullOrWhiteSpace(best.Name)
            ? (list.FirstOrDefault().Name ?? "Generic DirectX GPU")
            : best.Name;

        string vendor = HardwareProfilerService.DetectGpuVendor(chosenName);
        return (chosenName, vendor, best.Ram);
    }

    private static int QueryRegistryVramGb(string gpuName)
    {
        const string displayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        int maxFoundGb = 0;

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(displayClassKey);
            if (root == null) return 0;

            foreach (string subName in root.GetSubKeyNames())
            {
                if (!subName.StartsWith('0')) continue;
                using var sub = root.OpenSubKey(subName);
                if (sub == null) continue;

                string desc = sub.GetValue("DriverDesc")?.ToString() ?? "";
                object? qwVal = sub.GetValue("HardwareInformation.qwMemorySize");
                long bytes = qwVal switch
                {
                    long l => l,
                    ulong ul => (long)ul,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                    int i => i,
                    _ => 0
                };

                if (bytes <= 0) continue;
                int gb = (int)Math.Round(bytes / (1024.0 * 1024.0 * 1024.0));

                if (!string.IsNullOrWhiteSpace(gpuName) && desc.Contains(gpuName, StringComparison.OrdinalIgnoreCase))
                    return gb;

                if (gb > maxFoundGb)
                    maxFoundGb = gb;
            }
        }
        catch { }

        return maxFoundGb;
    }

    private static (string Name, int Cores, int Threads) QueryCpuWmi()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "x64 Processor";
                int cores = obj["NumberOfCores"] != null ? Convert.ToInt32(obj["NumberOfCores"]) : Environment.ProcessorCount / 2;
                int threads = obj["NumberOfLogicalProcessors"] != null ? Convert.ToInt32(obj["NumberOfLogicalProcessors"]) : Environment.ProcessorCount;
                return (name, Math.Max(1, cores), Math.Max(1, threads));
            }
        }
        catch { }

        return ("x64 Processor", Math.Max(2, Environment.ProcessorCount / 2), Environment.ProcessorCount);
    }

    private static int QuerySystemRamGb()
    {
        try
        {
            var mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
            {
                return Math.Max(4, (int)Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0)));
            }
        }
        catch { }
        return 16;
    }
}
