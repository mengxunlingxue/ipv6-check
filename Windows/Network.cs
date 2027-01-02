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
using System.Management;

internal sealed class Adapter
{
    public Guid Id;
    public string Name;
    public bool Up;
    public bool Wireless;
    public bool? Enabled;
    public IPAddress[] Addresses;
    public bool Global { get { return Up && Addresses.Any(IsGlobal); } }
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
        if (mode != "DisableOne" && mode != "EnableOne" && mode != "Read" && mode != "Restore" && mode != "Enable" && mode != "Disable") throw new ArgumentException();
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

    static Dictionary<Guid,bool> NativeBindings()
    {
        var physical = new Dictionary<string,Guid>(StringComparer.OrdinalIgnoreCase);
        var bindings = new Dictionary<Guid,bool>();
        const string scope=@"root\StandardCimv2";
        var options=new EnumerationOptions { Timeout=TimeSpan.FromSeconds(5), Rewindable=false };
        using(var search=new ManagementObjectSearcher(new ManagementScope(scope),new ObjectQuery(
            "SELECT InterfaceDescription, InterfaceGuid FROM MSFT_NetAdapter WHERE HardwareInterface=TRUE AND Virtual=FALSE AND Hidden=FALSE"),options))
        using(var items=search.Get())
            foreach(ManagementObject item in items) using(item) {
                Guid id;
                if(Guid.TryParse((string)item["InterfaceGuid"],out id)) physical.Add((string)item["InterfaceDescription"],id);
            }
        if(physical.Count==0) return bindings;
        using(var search=new ManagementObjectSearcher(new ManagementScope(scope),new ObjectQuery(
            "SELECT InterfaceDescription, Enabled FROM MSFT_NetAdapterBindingSettingData WHERE ComponentID='ms_tcpip6'"),options))
        using(var items=search.Get())
            foreach(ManagementObject item in items) using(item) {
                Guid id;
                if(physical.TryGetValue((string)item["InterfaceDescription"],out id))
                    bindings.Add(id,(bool)item["Enabled"]);
            }
        if(bindings.Count!=physical.Count) throw new InvalidOperationException();
        return bindings;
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
        Dictionary<Guid,bool> bindings;
        try { bindings=NativeBindings(); }
        catch(Exception e) {
            Diagnostics.Log("scan.fallback",e.HResult);
            bindings=Bindings();
        }
        return ReadAddresses(bindings);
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

    // A confirmed binding is sufficient, regardless of link state or assigned addresses.
    // Unknown and virtual bindings are null and never matched by either operation.
    public static HashSet<Guid> Enabled(IEnumerable<Adapter> rows)
    {
        return new HashSet<Guid>(rows.Where(r => r.Enabled == true).Select(r => r.Id));
    }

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

    public static bool Valid(string mode, HashSet<Guid> ids, HashSet<Guid> saved, List<Adapter> rows)
    {
        if(ids.Count==0) return false;
        if(mode=="Restore") return saved.SetEquals(ids);
        if(mode=="DisableOne") return ids.Count==1 && ids.IsSubsetOf(Enabled(rows));
        if(mode=="EnableOne") return ids.Count==1 && ids.IsSubsetOf(Disabled(rows));
        if(mode=="Disable") return Enabled(rows).SetEquals(ids);
        return mode=="Enable" && Disabled(rows).SetEquals(ids);
    }

    public static HashSet<Guid> Journal(HashSet<Guid> prior, HashSet<Guid> ids, bool disable, List<Adapter> rows)
    {
        var next=new HashSet<Guid>(prior);
        if(disable) next.UnionWith(ids);
        return AfterEnable(next,ids,rows);
    }

    public static List<Adapter> Apply(string mode, HashSet<Guid> ids)
    {
        var saved=Saved();
        if(!Valid(mode,ids,saved,Scan())) throw new OperationFailure(3);
        bool disable=mode=="Disable" || mode=="DisableOne";
        // Flush the union before elevation. A cancellation must preserve earlier changes.
        if(disable) Save(saved.Union(ids));
        Process child;
        try { child=Process.Start(Info(mode,ids)); }
        catch {
            if(disable) Save(saved);
            throw;
        }
        int result;
        using(child) {
            if (!child.WaitForExit(90000)) throw new TimeoutException();
            result=child.ExitCode;
        }
        // The elevated script returns 3 only before the first binding write.
        if(result==3) {
            if(disable) Save(saved);
            throw new OperationFailure(3);
        }
        List<Adapter> rows=null;
        bool confirmed=false;
        for(int i=0;i<4;i++) {
            if(i!=0) System.Threading.Thread.Sleep(350*i);
            rows=Scan();
            confirmed=disable ? ids.IsSubsetOf(Disabled(rows)) : Remaining(ids,rows).Count==0;
            if (confirmed || result!=0) break;
        }
        var next=Journal(saved,ids,disable,rows);
        if(disable || !saved.SetEquals(next)) Save(next);
        if(result!=0 || !confirmed) throw new OperationFailure(result==0 ? 7 : result);
        return rows;
    }
}

internal sealed class OperationFailure : Exception
{
    public readonly int Code;
    public OperationFailure(int code) { Code=code; }
}
