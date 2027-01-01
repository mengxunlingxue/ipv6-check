using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Runtime.InteropServices;

// WinForms otherwise uses the light theme's disabled text on dark buttons.
internal sealed class ActionButton : Button
{
    protected override void OnPaint(PaintEventArgs e) {
        if (Enabled) { base.OnPaint(e); return; }
        e.Graphics.Clear(BackColor);
        var color=BackColor.GetBrightness()<0.5f ? Color.FromArgb(199,213,232) : Color.FromArgb(75,93,120);
        TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

internal sealed class PanelForm : Form
{
    readonly bool zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    readonly Label title = new Label(), note = new Label(), monitor = new Label(), hint = new Label();
    readonly Label section = new Label(), empty = new Label();
    readonly Button action = new ActionButton(), enable = new ActionButton();
    readonly ListBox list = new ListBox();
    readonly Timer timer = new Timer { Interval = 850 };
    readonly Timer pulse = new Timer { Interval = 45 };
    readonly Button individual = new ActionButton();
    readonly Label selectedInfo = new Label(), feedback = new Label();
    readonly LinkLabel release = new LinkLabel();
    readonly Timer feedbackTimer = new Timer { Interval=4800 };
    readonly Timer updateTimer = new Timer { Interval=86400000 };
    Guid? expanded;
    string discovered;
    bool dark, feedbackError;
    Color surface, border, hover, subdued;
    Color ink = Color.FromArgb(25,40,62), muted = Color.FromArgb(78,96,117);
    Color blue = Color.FromArgb(25,101,224), green = Color.FromArgb(6,144,104), orange = Color.FromArgb(199,93,9);
    readonly bool preview;
    float scale;
    const int WidthDip=464, MarginDip=20, RowDip=50;
    const int CardWidth=WidthDip-2*MarginDip;
    bool busy, pending, failed, warning, changing, exiting, initial=true, provisional;
    int angle, bannerHeight, listTop, listHeight, hot=-1;
    HashSet<Guid> saved = new HashSet<Guid>();
    List<Adapter> rows = new List<Adapter>();
    string T(string cn, string en) { return zh ? cn : en; }
    int P(int n) { return (int)Math.Round(n * scale); }
    Font Face(float size, bool bold) {
        return new Font(zh ? "Microsoft YaHei UI" : "Segoe UI", size * scale,
            bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }
    void Add(Control c, float size, bool bold, Color color) {
        fonts.Add(c,Tuple.Create(size,bold));
        c.Font = Face(size,bold);
        c.ForeColor = color;
        var label=c as Label;
        if (label!=null) {
            label.TextAlign=ContentAlignment.MiddleLeft;
            label.UseMnemonic=false;
        }
        Controls.Add(c);
    }
    void Place(Control c, int x, int y, int w, int h) {
        c.SetBounds(P(x),P(y),P(w),P(h));
    }
    static GraphicsPath Rounded(int x, int y, int w, int h, int radius) {
        var shape=new GraphicsPath();
        int d=radius*2;
        shape.AddArc(x,y,d,d,180,90);
        shape.AddArc(x+w-d,y,d,d,270,90);
        shape.AddArc(x+w-d,y+h-d,d,d,0,90);
        shape.AddArc(x,y+h-d,d,d,90,90);
        shape.CloseFigure();
        return shape;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int length);
    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hwnd);
    readonly Dictionary<Control,Tuple<float,bool>> fonts=new Dictionary<Control,Tuple<float,bool>>();
    bool CurrentDark() {
        try { return !SystemInformation.HighContrast && Convert.ToInt32(Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0; }
        catch { return false; }
    }
    void Palette(bool useDark) {
        dark=useDark;
        ink=dark ? Color.FromArgb(235,241,253) : Color.FromArgb(25,40,62);
        muted=dark ? Color.FromArgb(182,198,220) : Color.FromArgb(78,96,117);
        green=dark ? Color.FromArgb(82,222,170) : Color.FromArgb(6,132,93);
        orange=dark ? Color.FromArgb(255,183,100) : Color.FromArgb(184,82,6);
        surface=dark ? Color.FromArgb(36,43,55) : Color.White;
        border=dark ? Color.FromArgb(58,69,89) : Color.FromArgb(222,229,238);
        hover=dark ? Color.FromArgb(46,62,84) : Color.FromArgb(237,244,255);
        subdued=dark ? Color.FromArgb(51,65,85) : Color.FromArgb(227,235,246);
        BackColor=dark ? Color.FromArgb(21,26,35) : Color.FromArgb(246,248,252);
        list.BackColor=empty.BackColor=selectedInfo.BackColor=surface;
        title.ForeColor=section.ForeColor=list.ForeColor=ink;
        note.ForeColor=hint.ForeColor=empty.ForeColor=selectedInfo.ForeColor=muted;
        release.LinkColor=release.ActiveLinkColor=release.VisitedLinkColor=dark ? Color.LightSkyBlue : blue;
        feedback.ForeColor=changing ? muted : feedbackError ? orange : green;
        if(IsHandleCreated) {
            int value=dark?1:0;
            if(DwmSetWindowAttribute(Handle,20,ref value,4)!=0) DwmSetWindowAttribute(Handle,19,ref value,4);
        }
    }
    void OnTheme(object sender,UserPreferenceChangedEventArgs e) {
        try { BeginInvoke((Action)delegate {
            bool next=CurrentDark();
            if(next!=dark) { Palette(next); Render(); }
        }); } catch(InvalidOperationException) {}
    }
    void Rescale(float next) {
        if(next<=0 || Math.Abs(scale-next)<0.001f) return;
        scale=next;
        foreach(var entry in fonts) {
            var old=entry.Key.Font;
            entry.Key.Font=Face(entry.Value.Item1,entry.Value.Item2);
            old.Dispose();
        }
        list.ItemHeight=P(RowDip);
        Render();
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg==0x02E0 && !preview && bannerHeight>0) {
            var bounds=(NativeBounds)Marshal.PtrToStructure(m.LParam,typeof(NativeBounds));
            Rescale((m.WParam.ToInt64() & 0xffff)/96f);
            Location=new Point(bounds.left,bounds.top);
            m.Result=IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct NativeBounds { public int left,top,right,bottom; }
    public PanelForm(bool smoke = false, float testScale=0, bool testDark=false)
    {
        preview = smoke;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX/96f;
        if(smoke && testScale>0) scale=testScale;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Text = T("IPv6 检测","IPv6 Check");
        BackColor = Color.FromArgb(246,248,252);
        DoubleBuffered = true;
        ResizeRedraw = true;
        Add(title,zh ? 21 : 19,true,ink);
        Add(note,13,false,muted);
        Add(action,15,true,Color.White);
        Add(enable,15,true,Color.White);
        Add(section,15,true,ink);
        Add(monitor,13,false,muted);
        Add(list,14,false,ink);
        Add(empty,13,false,muted);
        Add(hint,12,false,muted);
        Add(individual,13,true,Color.White);
        Add(selectedInfo,12,false,muted);
        Add(feedback,13,true,green);
        Add(release,13,true,blue);
        individual.FlatStyle=FlatStyle.Flat;
        individual.FlatAppearance.BorderSize=0;
        individual.Cursor=Cursors.Hand;
        individual.Click+=async delegate {
            var row=rows.FirstOrDefault(r=>r.Id==expanded);
            if(row!=null && row.Enabled.HasValue) await Toggle(false,!row.Enabled.Value,row);
        };
        release.TextAlign=feedback.TextAlign=ContentAlignment.MiddleCenter;
        release.LinkClicked+=delegate {
            try { System.Diagnostics.Process.Start(Updates.Page); }
            catch(Exception ex) { Diagnostics.Log("update.open",ex.HResult); MessageBox.Show(this,Updates.Page,Text); }
        };
        feedbackTimer.Tick+=delegate { feedbackTimer.Stop(); feedback.Text=""; Render(); };
        updateTimer.Tick+=async delegate { await CheckUpdates(); };
        section.Text=T("网卡详情","Network adapters");
        monitor.TextAlign=ContentAlignment.MiddleRight;
        hint.TextAlign=ContentAlignment.MiddleCenter;
        empty.BackColor=Color.White;
        empty.TextAlign=ContentAlignment.MiddleCenter;
        action.FlatStyle = FlatStyle.Flat;
        action.FlatAppearance.BorderSize = 0;
        action.BackColor = blue;
        action.Cursor = Cursors.Hand;
        action.Click += async delegate { await Toggle(false); };
        enable.FlatStyle=FlatStyle.Flat;
        enable.FlatAppearance.BorderSize=0;
        enable.Cursor=Cursors.Hand;
        enable.Click += async delegate { await Toggle(false,true); };
        list.BorderStyle = BorderStyle.None;
        list.IntegralHeight = false;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = P(RowDip);
        list.AccessibleName = section.Text;
        list.DrawItem += Draw;
        list.MouseMove += delegate(object sender, MouseEventArgs e) {
            int i=list.IndexFromPoint(e.Location);
            if (hot!=i) { hot=i; list.Invalidate(); }
        };
        list.MouseLeave += delegate { hot=-1; list.Invalidate(); };
        list.MouseClick += delegate(object sender, MouseEventArgs e) { if (list.IndexFromPoint(e.Location)>=0) Details(); };
        list.KeyDown += delegate(object o, KeyEventArgs e) { if(e.KeyCode==Keys.Enter) Details(); };
        list.Cursor = Cursors.Hand;
        timer.Tick += async delegate { timer.Stop(); await RefreshRows(); };
        pulse.Tick += delegate {
            angle=(angle+15)%360;
            Invalidate(new Rectangle(P(30),P(28),P(66),P(80)));
        };
        Palette(smoke ? testDark : CurrentDark());
        // Populate every visible control before the first WM_PAINT.
        Render();
        if (!smoke) {
            Shown += delegate {
                try { Rescale(GetDpiForWindow(Handle)/96f); } catch(EntryPointNotFoundException) {}
                Palette(CurrentDark());
                SystemEvents.UserPreferenceChanged+=OnTheme;
                updateTimer.Start();
                Refresh();
                pulse.Start();
                BeginInvoke((Action)StartMonitoring);
            };
            FormClosed += delegate {
                SystemEvents.UserPreferenceChanged-=OnTheme;
                timer.Stop();
                pulse.Stop();
                NetworkChange.NetworkAddressChanged -= Changed;
                NetworkChange.NetworkAvailabilityChanged -= Changed;
                SystemEvents.PowerModeChanged -= Power;
            };
            FormClosing += OnClosing;
        }
    }
    protected override void Dispose(bool disposing) {
        if (disposing) { timer.Dispose(); pulse.Dispose(); feedbackTimer.Dispose(); updateTimer.Dispose(); }
        base.Dispose(disposing);
    }
    async Task CheckUpdates() {
        var version=await Task.Run(()=>Updates.Check());
        if(IsDisposed || version==null || version==discovered) return;
        discovered=version;
        Render();
    }
    async void StartMonitoring() {
        if (IsDisposed) return;
        NetworkChange.NetworkAddressChanged += Changed;
        NetworkChange.NetworkAvailabilityChanged += Changed;
        SystemEvents.PowerModeChanged += Power;
        await RefreshRows();
        if(!IsDisposed) await CheckUpdates();
    }
    void Changed(object sender, EventArgs args) {
        try { BeginInvoke((Action)Schedule); } catch (InvalidOperationException) {}
    }
    void Power(object sender, PowerModeChangedEventArgs e) {
        if (e.Mode == PowerModes.Resume) Changed(sender,e);
    }
    void Schedule() { timer.Stop(); timer.Start(); }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if (bannerHeight==0) return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(0,AutoScrollPosition.Y);
        g.ScaleTransform(scale,scale);
        using(var path=Rounded(MarginDip,18,CardWidth,bannerHeight,14))
        using(var fill=new SolidBrush(title.BackColor)) g.FillPath(fill,path);
        using(var path=Rounded(MarginDip,listTop,CardWidth,listHeight,12))
        using(var line=new Pen(border)) {
            using(var bg=new SolidBrush(surface)) g.FillPath(bg,path);
            g.DrawPath(line,path);
        }
        var color=initial || changing ? blue : failed || warning ? orange : green;
        var state=g.Save();
        g.TranslateTransform(63,18+bannerHeight/2);
        using(var halo=new SolidBrush(Color.FromArgb(23,color))) g.FillEllipse(halo,-31,-31,62,62);
        if(initial || changing) {
            using(var spinner=new Pen(blue,4){StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawArc(spinner,-16,-16,32,32,angle,262);
        } else {
            using(var shield=new GraphicsPath()) {
                shield.AddBezier(0,-22,6,-18,12,-16,19,-15);
                shield.AddBezier(19,-15,20,5,15,15,0,23);
                shield.AddBezier(0,23,-15,15,-20,5,-19,-15);
                shield.AddBezier(-19,-15,-12,-16,-6,-18,0,-22);
                var top=warning || failed ? Color.FromArgb(255,175,51) : Color.FromArgb(28,206,148);
                using(var fill=new LinearGradientBrush(new Point(-7,-19),new Point(6,22),top,color))
                    g.FillPath(fill,shield);
            }
            using(var line=new Pen(Color.White,3.5f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}) {
                if(warning || failed) { g.DrawLine(line,0,-9,0,1); g.DrawLine(line,0,7,0,8); }
                else g.DrawLines(line,new[]{new Point(-9,0),new Point(-3,6),new Point(9,-7)});
            }
        }
        g.Restore(state);
        int dotX=WidthDip-MarginDip-(int)Math.Ceiling(TextRenderer.MeasureText(monitor.Text,monitor.Font).Width/scale)-12;
        using(var dot=new SolidBrush(failed ? orange : busy || initial ? blue : green))
            g.FillEllipse(dot,dotX,listTop-25,7,7);
    }

    string Status(Adapter r) {
        if (r.Enabled==false && !r.Global) return T("已关闭","Disabled");
        if (!r.Up) return T("未连接","Disconnected");
        if (r.Global) return T("公网 IPv6","Public IPv6");
        if (r.Addresses.Length == 0) return initial ? T("核对中…","Checking…") : T("无 IPv6","No IPv6");
        return r.Addresses.All(a => a.IsIPv6LinkLocal) ? T("仅本地链路","Link-local only") : T("本地 IPv6","Local IPv6");
    }
    void Draw(object sender, DrawItemEventArgs e) {
        if (e.Index < 0 || e.Index >= rows.Count) return;
        var row=rows[e.Index];
        var b=e.Bounds;
        var g=e.Graphics;
        using(var fill=new SolidBrush(hot==e.Index || expanded==row.Id ? hover : surface)) g.FillRectangle(fill,b);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var state=g.Save();
        g.TranslateTransform(P(19),b.Top+b.Height/2);
        g.ScaleTransform(scale,scale);
        using(var pen=new Pen(muted,1.7f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}) {
            if(row.Wireless) {
                for(int r=6;r<=14;r+=4) g.DrawArc(pen,-r,6-r,r*2,r*2,228,84);
                g.DrawLine(pen,0,5,0,6);
            } else {
                g.DrawRectangle(pen,-8,-7,16,11);
                g.DrawLine(pen,0,4,0,7); g.DrawLine(pen,-4,7,4,7);
            }
            g.TranslateTransform(b.Width/scale-34,0);
            if(expanded==row.Id) g.RotateTransform(90);
            g.DrawLines(pen,new[]{new Point(-2,-4),new Point(2,0),new Point(-2,4)});
        }
        g.Restore(state);
        TextRenderer.DrawText(g,row.Name,e.Font,new Rectangle(P(37),b.Y,b.Width-P(199),b.Height),ink,flags);
        var color=row.Global ? orange : row.Enabled==false ? green : muted;
        TextRenderer.DrawText(g,Status(row),e.Font,new Rectangle(b.Width-P(158),b.Y,P(125),b.Height),color,flags|TextFormatFlags.Right);
        if (e.Index<rows.Count-1) using(var line=new Pen(border)) g.DrawLine(line,P(36),b.Bottom-1,b.Width-P(10),b.Bottom-1);
        e.DrawFocusRectangle();
    }
    void Details() {
        int i=list.SelectedIndex;
        if (i<0 || i>=rows.Count) return;
        var r=rows[i];
        expanded=expanded==r.Id ? (Guid?)null : r.Id;
        Render();
    }
    int DetailArea(int top) {
        var selected=rows.FirstOrDefault(r=>r.Id==expanded);
        bool show=selected!=null;
        selectedInfo.Visible=show;
        bool editable=show && selected.Enabled.HasValue && !initial && !failed;
        individual.Visible=editable;
        if(!show) { expanded=null; return top; }
        selectedInfo.Text=selected.Name+"  ·  "+(editable ? Status(selected) : T("只读","Read-only"))+
            "\n"+(selected.Addresses.Length==0 ? T("无 IPv6 地址","No IPv6 address") :
                String.Join("\n",selected.Addresses.Select(a=>a.ToString())));
        selectedInfo.AutoEllipsis=true;
        int h=Math.Min(106,Math.Max(52,20+18*selected.Addresses.Length));
        Place(selectedInfo,25,top+6,editable?278:414,h);
        if(editable) {
            individual.Enabled=!busy;
            individual.BackColor=busy ? subdued : blue;
            individual.Text=selected.Enabled.Value ? T("关闭 IPv6","Disable IPv6") : T("开启 IPv6","Enable IPv6");
            Place(individual,308,top+6+(h-34)/2,132,34);
            using(var shape=Rounded(0,0,individual.Width,individual.Height,P(7))) individual.Region=new Region(shape);
        }
        return top+h+6;
    }
    void PlaceButton(Button button, int x, int y, int width) {
        Place(button,x,y,width,42);
        using(var shape=Rounded(0,0,button.Width,button.Height,P(9)))
            button.Region=new Region(shape);
    }
    void Render() {
        SuspendLayout();
        int offset=AutoScroll ? -AutoScrollPosition.Y : 0;
        if(offset>0) AutoScrollPosition=Point.Empty;
        warning=rows.Any(r=>r.Global);
        bool restore=saved.Count>0;
        bool verified=restore && saved.All(id=>rows.Any(r=>r.Id==id && r.Enabled==false));
        var disabled=Network.Disabled(rows);
        bool ready=!initial && !failed;
        bool canAct=ready && (restore || rows.Any(r=>r.Eligible));
        // An exact match is one operation: the existing Restore button re-enables all.
        bool canEnable=ready && disabled.Count>0 && !disabled.SetEquals(saved);
        bool both=canAct && canEnable;
        title.BackColor=note.BackColor=initial ? Color.FromArgb(230,240,255) :
            failed || warning ? Color.FromArgb(255,243,225) : Color.FromArgb(224,247,239);
        if(dark) title.BackColor=note.BackColor=initial ? Color.FromArgb(28,47,76) :
            failed || warning ? Color.FromArgb(66,48,34) : Color.FromArgb(22,57,53);
        title.Text=initial ? T("正在检测 IPv6","Checking IPv6") :
            failed ? T("检测失败","Check failed") :
            warning ? T("检测到公网 IPv6","Public IPv6 detected") :
            verified ? T("已关闭所选网卡的 IPv6","IPv6 disabled") :
            T("未检测到公网 IPv6","No public IPv6 detected");
        note.Text=initial ? (provisional ? T("正在核对网卡设置…","Verifying adapter settings…") : T("正在读取本机网络地址…","Reading network addresses…")) :
            failed ? T("请检查 Windows PowerShell 和网络服务。\n稍后将自动重试。","Check PowerShell and network services.\nRetrying automatically.") :
            warning ? T("使用飞连VPN时，IPv6地址不在公司IP白名单内。\n请关闭IPv6使用。","IPv6 addresses are not on the company’s IP allowlist.\nPlease disable IPv6 when using Feilian VPN.") :
            restore ? T("已保留原有设置，随时可以恢复。","You can restore your previous settings.") :
            canEnable ? T("检测到 "+disabled.Count+" 张物理网卡已关闭 IPv6。","Physical adapters with IPv6 disabled: "+disabled.Count) :
            rows.Count==0 ? T("未找到可显示的网卡。","No adapters to display.") :
            T("无需操作，网络变化时会自动检测。","No action needed. Network changes trigger a check.");
        monitor.Text=busy || initial ? T("检测中","Checking") : failed ? T("等待重试","Retrying") : T("自动监测中","Monitoring");
        monitor.ForeColor=muted;
        monitor.BackColor=Color.Transparent;
        bannerHeight=(!initial && (warning || failed)) || !zh ? 114 : 98;
        int bannerCenter=18+bannerHeight/2;
        bool twoLines=note.Text.Contains("\n") || TextRenderer.MeasureText(note.Text,note.Font).Width>P(324);
        Place(title,106,bannerCenter-(twoLines?38:29),325,33);
        Place(note,106,bannerCenter+(twoLines?-4:5),325,twoLines?46:25);
        listTop=18+bannerHeight+56;
        Place(section,20,listTop-37,235,30);
        Place(monitor,265,listTop-37,179,30);
        int maxRows=5;
        {
            int available=(int)(Screen.FromControl(this).WorkingArea.Height/scale);
            int reserved=listTop+72+(expanded.HasValue?112:0)+((canAct||canEnable)?108:0)
                +(discovered!=null?30:0)+(feedback.Text.Length>0?30:0);
            maxRows=Math.Max(1,Math.Min(5,(available-reserved)/RowDip));
        }
        int count=Math.Min(maxRows,Math.Max(1,rows.Count));
        listHeight=(int)Math.Ceiling(count*list.ItemHeight/scale)+4;
        Place(list,27,listTop+2,410,listHeight-4);
        list.Height=count*list.ItemHeight;
        Place(empty,31,listTop+4,402,listHeight-8);
        empty.Text=initial ? T("正在查找网卡…","Looking for adapters…") :
            failed ? T("暂时无法读取网卡","Adapters unavailable") : T("暂无网卡","No adapters");
        empty.Visible=rows.Count==0;
        list.Visible=rows.Count>0;
        int previousTop=Math.Max(0,list.TopIndex);
        list.BeginUpdate();
        hot=-1;
        list.Items.Clear();
        foreach(var row in rows) list.Items.Add(row.Name+" "+Status(row));
        if(rows.Count>0) {
            list.TopIndex=Math.Min(previousTop,rows.Count-1);
            if(expanded.HasValue) list.SelectedIndex=rows.FindIndex(r=>r.Id==expanded);
        }
        list.EndUpdate();
        int bottom=DetailArea(listTop+listHeight);
        feedback.Visible=feedback.Text.Length>0;
        if(feedback.Text.Length>0) {
            Place(feedback,12,bottom+5,440,26);
            bottom+=31;
        }
        action.Visible=canAct;
        action.Enabled=canAct && !busy;
        action.BackColor=busy?subdued:blue;
        action.Text=restore ? T("一键恢复 IPv6","Restore IPv6") : T("一键关闭 IPv6","Disable IPv6");
        enable.Visible=canEnable;
        enable.Enabled=canEnable && !busy;
        enable.BackColor=busy ? subdued : both ? hover : blue;
        enable.ForeColor=both ? release.LinkColor : Color.White;
        enable.Text=T("一键开启 IPv6","Enable IPv6");
        bool readOnly=ready && warning && !canAct;
        hint.Visible=canAct || canEnable || readOnly;
        if (canAct || canEnable) {
            int width=both ? (CardWidth-12)/2 : CardWidth;
            if (canAct) PlaceButton(action,20,bottom+18,width);
            if (canEnable) PlaceButton(enable,20+CardWidth-width,bottom+18,width);
            bottom+=60;
        }
        if (canAct || canEnable || readOnly) {
            if (both && restore)
                hint.Text=T("恢复仅限本工具记录的网卡。开启将启用全部已关闭的物理网卡。","Restore affects recorded adapters only.\nEnable turns IPv6 on for all disabled physical adapters.");
            else if (both)
                hint.Text=T("关闭仅针对有公网 IPv6 的物理网卡。开启针对全部已关闭的物理网卡。","Disable targets physical adapters with public IPv6.\nEnable targets all disabled physical adapters.");
            else if (canEnable)
                hint.Text=T("将开启所有已关闭 IPv6 的物理网卡，网络可能短暂中断。","Enable IPv6 on all disabled physical adapters.\nYour connection may briefly drop.");
            else if (readOnly)
                hint.Text=T("当前公网地址仅来自只读网卡。","Only read-only adapters have public IPv6.");
            else if (restore)
                hint.Text=T("仅重新开启本工具关闭的网卡，请先接回已拔出的网卡。","Only recorded adapters are restored. Reconnect missing adapters first.");
            else
                hint.Text=T("仅关闭有公网 IPv6 的物理网卡，网络可能短暂中断。","Only physical adapters with public IPv6 are changed.\nYour connection may briefly drop.");
            int h=hint.Text.Contains("\n") || TextRenderer.MeasureText(hint.Text,hint.Font).Width>P(434)?38:22;
            Place(hint,12,bottom+9,440,h);
            bottom+=h+5;
        }
        release.Visible=discovered!=null;
        if(discovered!=null) {
            release.Text=T("有新版本 v","Update available · v")+discovered+T("，查看发布页"," · View release");
            Place(release,20,bottom+4,CardWidth,26);
            bottom+=30;
        }
        var area=Screen.FromControl(this).WorkingArea;
        int targetHeight=P(bottom+20);
        int allowedHeight=Math.Max(P(160),area.Height-(Height-ClientSize.Height)-12);
        bool scroll=targetHeight>allowedHeight;
        AutoScroll=scroll;
        AutoScrollMinSize=scroll ? new Size(0,targetHeight) : Size.Empty;
        ClientSize=new Size(P(WidthDip)+(scroll ? SystemInformation.VerticalScrollBarWidth : 0),Math.Min(targetHeight,allowedHeight));
        if (Visible) {
            var work=Screen.FromControl(this).WorkingArea;
            if (Bottom>work.Bottom) Top=Math.Max(work.Top,work.Bottom-Height);
        }
        ResumeLayout(true);
        if(scroll && offset>0) AutoScrollPosition=new Point(0,offset);
        Invalidate(true);
    }

    async Task RefreshRows() {
        if (busy) { pending=true; return; }
        timer.Stop();
        busy=true;
        monitor.Text=T("检测中","Checking");
        individual.Enabled=false;
        enable.Enabled=false;
        enable.BackColor=subdued;
        action.Enabled=false;
        action.BackColor=subdued;
        Invalidate();
        try {
            saved=Network.Saved();
            if (initial) {
                // Render provisional addresses first. Only verified rows can trigger changes.
                var quick=await Task.Run(()=>Network.QuickScan());
                if (IsDisposed) return;
                rows=quick;
                provisional=true;
                Render();
            }
            var complete=await Task.Run(()=>Network.Scan());
            if (IsDisposed) return;
            rows=complete;
            failed=false;
        } catch(Exception ex) { failed=true; Diagnostics.Log("scan.failed",ex.HResult); }
        if (IsDisposed) return;
        pulse.Stop();
        initial=false;
        busy=false;
        Render();
        if (pending || failed) { timer.Interval=pending ? 850 : 15000; pending=false; Schedule(); }
        else timer.Interval=850;
    }
    async Task Toggle(bool quit, bool enableAll=false, Adapter single=null) {
        if (busy || preview || initial || (failed && !quit)) return;
        bool restore=single==null && !enableAll && saved.Count>0;
        var ids=single!=null ? new HashSet<Guid>{single.Id} : enableAll ? Network.Disabled(rows) :
            restore ? new HashSet<Guid>(saved) : Network.Targets(rows);
        if (ids.Count==0) return;
        string mode=restore?"Restore":enableAll?"Enable":single==null?"Disable":"DisableOne";
        changing=busy=true;
        feedbackTimer.Stop();
        pulse.Start();
        feedback.ForeColor=muted;
        feedback.Text=restore ? T("正在恢复并验证…","Restoring and verifying…") :
            enableAll ? T("正在开启并验证…","Enabling and verifying…") : T("正在关闭并验证…","Disabling and verifying…");
        Render();
        string error=null;
        try {
            var result=await Task.Run(()=>Network.Apply(mode,ids,single!=null));
            rows=result;
            saved=Network.Saved();
            Diagnostics.Log("verified."+mode,ids.Count);
        } catch(Exception e) {
            var native=e as System.ComponentModel.Win32Exception;
            var operation=e as OperationFailure;
            int code=native!=null ? native.NativeErrorCode : operation!=null ? operation.Code : e.HResult;
            Diagnostics.Log("error."+mode,code);
            if(code==1223) error=T("已取消授权，未应用更改。","Authorization cancelled. No changes applied.");
            else if(code==5 && operation!=null) error=T("部分网卡不可用，请接回后重试。","Reconnect the missing adapters and retry.");
            else if(code==5 || code==8 || e is UnauthorizedAccessException) error=T("权限不足，请联系管理员。","Access denied. Contact your administrator.");
            else if(code==3) error=T("网络状态已变化，请检查网卡后重试。","Adapters changed. Review and retry.");
            else if(e is TimeoutException) error=T("验证超时，请检查网卡状态。","Timed out. Check adapter status.");
            else error=T("未能验证全部更改，请检查网卡及权限。","Check network adapters and permissions. Some changes could not be verified.");
        }
        pulse.Stop();
        changing=busy=false;
        feedbackError=error!=null;
        if(feedbackError) {
            // Keep actions blocked until a fresh scan resolves any partial update.
            failed=true;
            try { saved=Network.Saved(); } catch(Exception ex) { Diagnostics.Log("recovery.read",ex.HResult); }
        }
        feedback.ForeColor=error==null ? green : orange;
        feedback.Text=error ?? (restore ? T("已恢复 IPv6","IPv6 restored") : enableAll ? T("已开启 IPv6","IPv6 enabled") : T("已关闭 IPv6","IPv6 disabled"));
        if(single!=null && error==null) feedback.Text=single.Name+" · "+feedback.Text;
        feedback.AutoEllipsis=true;
        Render();
        feedbackTimer.Start();
        if(error==null && quit && saved.Count==0) { exiting=true; Close(); return; }
        if(error!=null || pending) { pending=false; timer.Interval=850; Schedule(); }
    }
    void OnClosing(object sender, FormClosingEventArgs e) {
        if (exiting || e.CloseReason==CloseReason.WindowsShutDown) return;
        if (changing) { e.Cancel=true; return; }
        if (saved.Count==0) return;
        var choice=MessageBox.Show(this,T("退出前恢复 IPv6 吗？\n选择“否”将保留更改，可重新打开应用恢复。",
            "Restore IPv6 before quitting?\nChoose No to keep changes and restore later."),Text,
            MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
        if (choice==DialogResult.No) return;
        e.Cancel=true;
        if (choice==DialogResult.Yes) {
            if (busy) MessageBox.Show(this,T("检测中，请稍后再试。","A check is running. Please try again shortly."),Text);
            else BeginInvoke((Action)(async ()=>await Toggle(true)));
        }
    }
    public void PreviewProgress(List<Adapter> sample, string file) {
        if(!preview) throw new InvalidOperationException();
        expanded=sample[0].Id;
        changing=busy=true;
        feedback.Text=T("正在关闭并验证…","Disabling and verifying…");
        Palette(true);
        Preview(sample,file);
        if(individual.Enabled || action.Enabled || enable.Enabled || !feedback.Visible)
            throw new InvalidOperationException("Controls must stay locked while applying");
    }
    public void PreviewDetail(List<Adapter> sample, string file, bool updating=false) {
        expanded=sample[0].Id;
        if(updating) { discovered="0.3.0"; feedback.Text=T("已开启 IPv6","IPv6 enabled"); }
        Preview(sample,file);
        if(!individual.Visible || individual.Bottom>DisplayRectangle.Height || !selectedInfo.Visible || (individual.Bottom>ClientSize.Height && !VerticalScroll.Visible))
            throw new InvalidOperationException("Detail bounds: "+file+" "+individual.Visible+" "+individual.Bottom+" "+ClientSize.Height+" "+DisplayRectangle.Height+" "+VerticalScroll.Visible);
    }
    public void Preview(List<Adapter> sample, string file, params Guid[] recorded) {
        if (!preview) throw new InvalidOperationException();
        if (sample!=null) {
            rows=sample;
            saved=new HashSet<Guid>(recorded);
            initial=false;
            Render();
        }
        Show();
        Application.DoEvents();
        bool expectAction=sample!=null && (recorded.Length>0 || sample.Any(r=>r.Eligible));
        bool expectEnable=sample!=null && sample.Any(r=>r.Enabled==false) &&
            !new HashSet<Guid>(recorded).SetEquals(sample.Where(r=>r.Enabled==false).Select(r=>r.Id));
        if (enable.Visible!=expectEnable || (expectEnable && !busy && !enable.Enabled) || action.Visible!=expectAction || title.Text.Length==0 || note.Text.Length==0 ||
            (initial && !empty.Visible) || listHeight> PaddedRowLimit())
            throw new InvalidOperationException("Unexpected startup or adapter layout");
        using (var image=new Bitmap(Width,Height)) {
            DrawToBitmap(image,new Rectangle(0,0,Width,Height));
            image.Save(file,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    int PaddedRowLimit() { return Math.Max(1,Math.Min(rows.Count,5))*(RowDip+1)+5; }
}
