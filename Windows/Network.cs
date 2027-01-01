using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.Win32;

internal sealed class Adapter
{
    public Guid Id;
    public string Name;
    public bool Up;
    public bool Wireless;
    public bool? Enabled;
    public IPAddress[] Addresses;
    public bool Global { get { return Up && Addresses.Any(IsGlobal); } }
    public bool Eligible { get { return Global && Enabled == true; } }
    public static bool IsGlobal(IPAddress address)
    {
        return address.AddressFamily == AddressFamily.InterNetworkV6 &&
            (address.GetAddressBytes()[0] & 224) == 32;
    }
}

internal static class Network
{
    const string Key = @"Software\IPv6Check";
    const string Value = "ChangedAdapters";
    public static HashSet<Guid> Saved()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Key))
        {
            var values = key == null ? null : key.GetValue(Value) as string[];
            return new HashSet<Guid>((values ?? new string[0]).Select(x => Guid.ParseExact(x, "D")));
        }
    }
    public static void Save(IEnumerable<Guid> ids)
    {
        var values = ids.Select(id => id.ToString("D")).ToArray();
        using (var key = Registry.CurrentUser.CreateSubKey(Key))
        {
            if (values.Length == 0) key.DeleteValue(Value, false);
            else key.SetValue(Value, values, RegistryValueKind.MultiString);
            key.Flush();
        }
    }

    public static string Script(string mode, IEnumerable<Guid> ids)
    {
        if (mode != "Read" && mode != "Restore" && mode != "Enable" && mode != "Disable") throw new ArgumentException();
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Adapters.ps1")))
            return reader.ReadToEnd().Replace("__MODE__", mode)
                .Replace("__IDS__", String.Join(",", ids.Select(id => "'" + id.ToString("D") + "'")));
    }

    static ProcessStartInfo Info(string mode, IEnumerable<Guid> ids)
    {
        // Pass only a fixed embedded script and strongly typed IDs. No adapter names or file paths.
        var script = Script(mode, ids);
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoLogo -NoProfile -NonInteractive -Command \"" + script.Replace("\"", "\\\"") + "\"");
        info.WorkingDirectory = Environment.SystemDirectory;
        info.UseShellExecute = mode != "Read";
        if (info.UseShellExecute) {
            info.Verb = "runas";
            info.WindowStyle = ProcessWindowStyle.Minimized;
        } else {
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
        }
        return info;
    }

    static Dictionary<Guid,bool> Bindings()
    {
        using (var process = Process.Start(Info("Read", new Guid[0])))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(25000)) {
                process.Kill();
                throw new TimeoutException();
            }
            if (process.ExitCode != 0) throw new InvalidOperationException();
            var map = new Dictionary<Guid,bool>();
            foreach (string line in output.Result.Split(new[]{'\r','\n'}, StringSplitOptions.RemoveEmptyEntries)) {
                var parts = line.Trim().Split('|');
                if (parts.Length != 2 || (parts[1] != "1" && parts[1] != "0")) throw new FormatException();
                map.Add(Guid.Parse(parts[0]), parts[1] == "1");
            }
            return map;
        }
    }

    public static List<Adapter> Scan()
    {
        return ReadAddresses(Bindings());
    }

    // Show addresses without waiting for PowerShell. Unverified rows are read-only.
    public static List<Adapter> QuickScan()
    {
        return ReadAddresses(null);
    }

    static List<Adapter> ReadAddresses(Dictionary<Guid,bool> bindings)
    {
        var rows = new List<Adapter>();
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces()) {
            Guid id;
            if (card.NetworkInterfaceType == NetworkInterfaceType.Loopback || !Guid.TryParse(card.Id, out id)) continue;
            bool enabled = false;
            bool physical = bindings != null && bindings.TryGetValue(id, out enabled);
            var addresses = card.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                    a.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Invalid &&
                    a.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Duplicate &&
                    a.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Tentative)
                .Select(a => a.Address).ToArray();
            bool wireless = card.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            bool provisional = bindings == null && card.OperationalStatus == OperationalStatus.Up &&
                (wireless || card.NetworkInterfaceType == NetworkInterfaceType.Ethernet);
            if (!physical && !provisional && addresses.Length == 0) continue;
            rows.Add(new Adapter { Id = id, Name = card.Name, Wireless = wireless, Up = card.OperationalStatus == OperationalStatus.Up,
                Enabled = physical ? (bool?)enabled : null, Addresses = addresses });
        }
        return rows.OrderByDescending(r => r.Global).ThenByDescending(r => r.Up).ThenBy(r => r.Name).ToList();
    }

    public static HashSet<Guid> Targets(IEnumerable<Adapter> rows)
    {
        return new HashSet<Guid>(rows.Where(r => r.Eligible).Select(r => r.Id));
    }

    // Only a confirmed physical binding can be false. Unknown/virtual rows are null.
    public static HashSet<Guid> Disabled(IEnumerable<Adapter> rows)
    {
        return new HashSet<Guid>(rows.Where(r => r.Enabled == false).Select(r => r.Id));
    }

    public static HashSet<Guid> Remaining(IEnumerable<Guid> ids, IEnumerable<Adapter> rows)
    {
        // Missing and unverified adapters retain a recovery record.
        var remaining = new HashSet<Guid>(ids);
        remaining.ExceptWith(rows.Where(r => r.Enabled == true).Select(r => r.Id));
        return remaining;
    }

    public static HashSet<Guid> AfterEnable(IEnumerable<Guid> saved, HashSet<Guid> requested, IEnumerable<Adapter> rows)
    {
        // Only retire recorded targets whose re-enablement was actually verified.
        return Remaining(saved, rows.Where(r => requested.Contains(r.Id)));
    }

    public static void Enable(HashSet<Guid> ids)
    {
        if (ids.Count == 0 || !Disabled(Scan()).SetEquals(ids)) throw new InvalidOperationException();
        int result;
        using (var child = Process.Start(Info("Enable", ids))) {
            child.WaitForExit();
            result = child.ExitCode;
        }
        System.Threading.Thread.Sleep(1200);
        var rows = Scan();
        var saved = Saved();
        var remaining = AfterEnable(saved, ids, rows);
        if (!remaining.SetEquals(saved)) Save(remaining);
        if (result != 0 || Remaining(ids, rows).Count != 0) throw new InvalidOperationException();
    }

    public static void Change(HashSet<Guid> ids, bool restore)
    {
        var saved = Saved();
        if (ids.Count == 0 || (restore ? !saved.SetEquals(ids) :
            (saved.Count != 0 || !Targets(Scan()).SetEquals(ids)))) throw new InvalidOperationException();
        if (!restore) Save(ids);
        int result;
        Process child;
        try { child = Process.Start(Info(restore ? "Restore" : "Disable", ids)); }
        catch {
            if (!restore) Save(new Guid[0]);
            throw;
        }
        using (child) { child.WaitForExit(); result = child.ExitCode; }
        System.Threading.Thread.Sleep(1200);
        var rows = Scan();
        var remaining = Remaining(ids, rows);
        Save(remaining);
        if (result != 0 || (restore ? remaining.Count != 0 :
            !ids.All(id => rows.Any(r => r.Id == id && r.Enabled == false))))
            throw new InvalidOperationException();
    }
}
