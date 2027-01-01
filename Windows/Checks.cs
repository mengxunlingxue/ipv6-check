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
        Check(Updates.NewVersion(@"{""tag_name"":""v0.10.0""}")=="0.10.0");
        foreach(var json in new [] { @"{""tag_name"":""v0.2.0""}", @"{""tag_name"":""1.0.0-beta""}",
            @"{""tag_name"":""1.1.1"",""prerelease"":true}", @"{""tag_name"":""2.0.0"",""draft"":true}" })
            Check(Updates.NewVersion(json)==null);
        var wifi=Row("Wi-Fi","2001:db8::1",true);
        wifi.Wireless=true;
        var lan=Row("Ethernet","fe80::2",true);
        var vpn=Row("VPN","2001:db8::3",null);
        var rows=new List<Adapter>{wifi,lan,vpn};
        Check(Network.Targets(rows).SetEquals(new [] {wifi.Id}));
        foreach(var s in new [] {"::1","fd00::2","fe80::9","::ffff:192.0.2.2","192.0.2.2"})
            Check(!Adapter.IsGlobal(IPAddress.Parse(s)));
        var one=new HashSet<Guid>{lan.Id};
        var previous=new HashSet<Guid>{wifi.Id};
        Check(Network.Valid("DisableOne",one,previous,rows,true));
        Check(!Network.Valid("DisableOne",new HashSet<Guid>{vpn.Id},previous,rows,true));
        Check(!Network.Valid("DisableOne",new HashSet<Guid>{lan.Id,wifi.Id},previous,rows,true));
        lan.Enabled=false;
        Check(Network.Journal(previous,one,true,rows).SetEquals(new []{wifi.Id,lan.Id}));
        Check(Network.Valid("Enable",one,previous,rows,true));
        lan.Enabled=true;
        Check(Network.Journal(previous,one,false,rows).SetEquals(previous));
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
        foreach(var scale in new []{1.25f,1.5f,2f}) {
            using(var form=new PanelForm(true,scale,scale!=1.25f))
                form.PreviewDetail(rows,"preview-scale-"+(int)(scale*100)+".png",scale==1.5f);
        }
        using(var form=new PanelForm(true)) form.PreviewProgress(rows,"preview-progress.png");
        using(var form=new PanelForm(true)) form.Preview(null,"preview-start.png");
        var ethernet=Row("以太网","fe80::3",false);
        ethernet.Addresses=new IPAddress[0];
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>{ethernet},"preview-single.png");
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>(),"preview-empty.png");
        ethernet.Up=false;
        var mixed=new List<Adapter>{wifi,ethernet,vpn};
        Check(Network.Disabled(mixed).SetEquals(new [] {ethernet.Id}));
        Check(Network.Script("Enable",Network.Disabled(mixed)).Contains("$mode = 'Enable'"));
        Check(Network.Journal(new HashSet<Guid>{missing},new HashSet<Guid>{wifi.Id,ethernet.Id},true,mixed)
            .SetEquals(new []{missing,ethernet.Id}));
        Check(Network.AfterEnable(new []{missing,ethernet.Id},Network.Disabled(mixed),mixed)
            .SetEquals(new []{missing,ethernet.Id}));
        using(var form=new PanelForm(true)) form.Preview(mixed,"preview-mixed.png");
        Thread.CurrentThread.CurrentUICulture=new CultureInfo("en-US");
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>{ethernet},"preview-enable-en.png");
        ethernet.Up=true;
        wifi.Enabled=false;
        wifi.Addresses=new IPAddress[0];
        Thread.CurrentThread.CurrentUICulture=new CultureInfo("zh-CN");
        using(var form=new PanelForm(true)) form.Preview(new List<Adapter>{wifi,lan},"preview-restore.png",wifi.Id);
        var disabled=new List<Adapter>{wifi,ethernet};
        using(var form=new PanelForm(true)) form.Preview(disabled,"preview-both.png",wifi.Id);
        var toEnable=Network.Disabled(disabled);
        Check(toEnable.SetEquals(new []{wifi.Id,ethernet.Id}));
        wifi.Enabled=true;
        Check(Network.AfterEnable(new []{wifi.Id,missing},toEnable,disabled).SetEquals(new []{missing}));
        Check(Network.AfterEnable(new []{wifi.Id},toEnable,disabled).Count==0);
        Check(Network.AfterEnable(new []{wifi.Id},new HashSet<Guid>{ethernet.Id},disabled).Contains(wifi.Id));
        Console.WriteLine("Selection, enable, recovery and bilingual UI checks passed.");
        Check(!Network.QuickScan().Any(a=>a.Eligible));
        Network.Scan();
        Console.WriteLine("Read-only Windows network scan passed.");
    }
}
