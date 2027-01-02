using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion("0.2.1.0")]
[assembly: AssemblyFileVersion("0.2.1.0")]

internal static class Diagnostics
{
    static readonly object gate = new object();
    // Only call with fixed event codes. No network identifiers or exception messages.
    public static void Log(string code, int value=0)
    {
        lock (gate) try {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IPv6Check");
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,"diagnostics.log");
            if (File.Exists(path) && new FileInfo(path).Length>65536) {
                File.Copy(path,path+".1",true);
                File.Delete(path);
            }
            File.AppendAllText(path,DateTime.UtcNow.ToString("o")+" "+code+" "+value+Environment.NewLine);
        } catch (Exception) { /* Diagnostics must never block recovery. */ }
    }
}

internal static class Updates
{
    const string Api="https://api.github.com/repos/mengxunlingxue/ipv6-check/releases/latest";
    public const string Page="https://github.com/mengxunlingxue/ipv6-check/releases/latest";
    public static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
    public sealed class Release {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
    }
    public static string NewVersion(string json)
    {
        var r=new JavaScriptSerializer { MaxJsonLength=1048576 }.Deserialize<Release>(json);
        if (r==null || r.draft || r.prerelease || String.IsNullOrEmpty(r.tag_name)) return null;
        string tag=r.tag_name;
        if (tag.StartsWith("v",StringComparison.OrdinalIgnoreCase)) tag=tag.Substring(1);
        Version v;
        if (!System.Text.RegularExpressions.Regex.IsMatch(tag,@"\A[0-9]+\.[0-9]+\.[0-9]+\z") ||
            !Version.TryParse(tag,out v)) return null;
        return new Version(v.Major,v.Minor,v.Build,0)>Current ? v.ToString(3) : null;
    }
    public static string Check()
    {
        try {
            var req=(HttpWebRequest)WebRequest.Create(Api);
            req.UserAgent="IPv6Check/"+Current.ToString(3);
            req.Accept="application/vnd.github+json";
            req.AllowAutoRedirect=false;
            req.Timeout=req.ReadWriteTimeout=8000;
            string token=Environment.GetEnvironmentVariable("IPV6CHECK_GITHUB_TOKEN");
            if (!String.IsNullOrWhiteSpace(token)) req.Headers[HttpRequestHeader.Authorization]="Bearer "+token;
            using(var response=(HttpWebResponse)req.GetResponse()) {
                if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>1048576) return null;
                using(var reader=new StreamReader(response.GetResponseStream())) {
                    string next=NewVersion(reader.ReadToEnd());
                    Diagnostics.Log("update.checked");
                    return next;
                }
            }
        } catch(WebException e) {
            using(var response=e.Response as HttpWebResponse)
                Diagnostics.Log("update.failed",response==null ? (int)e.Status : (int)response.StatusCode);
        } catch(Exception e) { Diagnostics.Log("update.error",e.HResult); }
        return null;
    }
}
