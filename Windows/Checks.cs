using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;

internal static class Checks
{
    static Adapter Row(string name, string ip, bool? enabled)
    {
        return new Adapter { Id=Guid.NewGuid(), Name=name, Up=true, Enabled=enabled,
            Addresses=new [] {IPAddress.Parse(ip)} };
    }
    static void Check(bool value) { if (!value) throw new Exception("Check failed"); }
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        var wifi=Row("Wi-Fi","2001:db8::1",true);
        wifi.Wireless=true;
        var lan=Row("Ethernet","fe80::2",true);
        var vpn=Row("VPN","2001:db8::3",null);
        var rows=new List<Adapter>{wifi,lan,vpn};
        Check(Network.Targets(rows).SetEquals(new [] {wifi.Id}));
        foreach(var s in new [] {"::1","fd00::2","fe80::9","::ffff:192.0.2.2","192.0.2.2"})
            Check(!Adapter.IsGlobal(IPAddress.Parse(s)));
        var old=Row("Already off","2001:db8::9",false);
        Check(!old.Eligible);
        wifi.Up=false;
        Check(!wifi.Eligible);
        wifi.Up=true;
        var missing=Guid.NewGuid();
        Check(Network.Remaining(new [] {wifi.Id,missing,old.Id},rows).SetEquals(new [] {missing,old.Id}));
        Check(Network.Remaining(new [] {wifi.Id,old.Id},new [] {wifi,old}).SetEquals(new [] {old.Id}));
        var script=Network.Script("Disable",new []{wifi.Id});
        Check(script.Contains(wifi.Id.ToString()) && !script.Contains("__IDS__"));
        foreach(var language in new [] {"zh-CN","en-US"}) {
            Thread.CurrentThread.CurrentUICulture=new CultureInfo(language);
            using(var form=new PanelForm(true)) form.Preview(rows,"preview-"+language+".png");
        }
        Thread.CurrentThread.CurrentUICulture=new CultureInfo("zh-CN");
        using(var form=new PanelForm(true)) form.Preview(null,"preview-start.png");
        var ethernet=Row("以太网","fe80::3",false);
        ethernet.Addresses=new IPAddress[0];
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>{ethernet},"preview-single.png");
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>(),"preview-empty.png");
        wifi.Enabled=false;
        wifi.Addresses=new IPAddress[0];
        Thread.CurrentThread.CurrentUICulture=new CultureInfo("zh-CN");
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>{wifi,lan},"preview-restore.png",wifi.Id);
        Console.WriteLine("Selection, recovery and bilingual UI checks passed.");
        Check(!Network.QuickScan().Any(a=>a.Eligible));
        Network.Scan();
        Console.WriteLine("Read-only Windows network scan passed.");
    }
}
