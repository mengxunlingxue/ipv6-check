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

internal sealed class PanelForm : Form
{
    readonly bool zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    readonly Label title = new Label(), note = new Label(), monitor = new Label(), hint = new Label();
    readonly Label section = new Label(), empty = new Label();
    readonly Button action = new Button(), enable = new Button();
    readonly ListBox list = new ListBox();
    readonly Timer timer = new Timer { Interval = 850 };
    readonly Timer pulse = new Timer { Interval = 45 };
    readonly Color ink = Color.FromArgb(25,40,62), muted = Color.FromArgb(78,96,117);
    readonly Color blue = Color.FromArgb(25,101,224), green = Color.FromArgb(6,144,104), orange = Color.FromArgb(199,93,9);
    readonly bool preview;
    readonly float scale;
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

    public PanelForm(bool smoke = false)
    {
        preview = smoke;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX/96f;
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
        // Populate every visible control before the first WM_PAINT.
        Render();
        if (!smoke) {
            Shown += delegate {
                Refresh();
                pulse.Start();
                BeginInvoke((Action)StartMonitoring);
            };
            FormClosed += delegate {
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
        if (disposing) { timer.Dispose(); pulse.Dispose(); }
        base.Dispose(disposing);
    }
    async void StartMonitoring() {
        if (IsDisposed) return;
        NetworkChange.NetworkAddressChanged += Changed;
        NetworkChange.NetworkAvailabilityChanged += Changed;
        SystemEvents.PowerModeChanged += Power;
        await RefreshRows();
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
        g.ScaleTransform(scale,scale);
        using(var path=Rounded(MarginDip,18,CardWidth,bannerHeight,14))
        using(var fill=new SolidBrush(title.BackColor)) g.FillPath(fill,path);
        using(var path=Rounded(MarginDip,listTop,CardWidth,listHeight,12))
        using(var line=new Pen(Color.FromArgb(222,229,238))) {
            g.FillPath(Brushes.White,path);
            g.DrawPath(line,path);
        }
        var color=initial ? blue : failed || warning ? orange : green;
        var state=g.Save();
        g.TranslateTransform(63,18+bannerHeight/2);
        using(var halo=new SolidBrush(Color.FromArgb(23,color))) g.FillEllipse(halo,-31,-31,62,62);
        if(initial) {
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
        using(var fill=new SolidBrush(hot==e.Index ? Color.FromArgb(242,247,255) : Color.White)) g.FillRectangle(fill,b);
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
            g.DrawLines(pen,new[]{new Point(-2,-4),new Point(2,0),new Point(-2,4)});
        }
        g.Restore(state);
        TextRenderer.DrawText(g,row.Name,e.Font,new Rectangle(P(37),b.Y,b.Width-P(199),b.Height),ink,flags);
        var color=row.Global ? orange : row.Enabled==false ? green : muted;
        TextRenderer.DrawText(g,Status(row),e.Font,new Rectangle(b.Width-P(158),b.Y,P(125),b.Height),color,flags|TextFormatFlags.Right);
        if (e.Index<rows.Count-1) g.DrawLine(Pens.AliceBlue,P(36),b.Bottom-1,b.Width-P(10),b.Bottom-1);
        e.DrawFocusRectangle();
    }
    void Details() {
        int i=list.SelectedIndex;
        if (i<0 || i>=rows.Count) return;
        var r=rows[i];
        MessageBox.Show(this, Status(r) + (r.Enabled.HasValue || initial ? "" : T(" · 只读"," · Read-only")) +
            "\n\n" + String.Join("\n",r.Addresses.Select(a=>a.ToString())),r.Name);
    }
    void PlaceButton(Button button, int x, int y, int width) {
        Place(button,x,y,width,42);
        using(var shape=Rounded(0,0,button.Width,button.Height,P(9)))
            button.Region=new Region(shape);
    }
    void Render() {
        SuspendLayout();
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
        int count=Math.Min(5,Math.Max(1,rows.Count));
        listHeight=(int)Math.Ceiling(count*list.ItemHeight/scale)+4;
        Place(list,27,listTop+2,410,listHeight-4);
        list.Height=count*list.ItemHeight;
        Place(empty,31,listTop+4,402,listHeight-8);
        empty.Text=initial ? T("正在查找网卡…","Looking for adapters…") :
            failed ? T("暂时无法读取网卡","Adapters unavailable") : T("暂无网卡","No adapters");
        empty.Visible=rows.Count==0;
        list.Visible=rows.Count>0;
        list.BeginUpdate();
        hot=-1;
        list.Items.Clear();
        foreach(var row in rows) list.Items.Add(row.Name+" "+Status(row));
        list.EndUpdate();
        int bottom=listTop+listHeight;
        action.Visible=canAct;
        action.Enabled=canAct && !busy;
        action.BackColor=blue;
        action.Text=restore ? T("一键恢复 IPv6","Restore IPv6") : T("一键关闭 IPv6","Disable IPv6");
        enable.Visible=canEnable;
        enable.Enabled=canEnable && !busy;
        enable.BackColor=both ? Color.FromArgb(225,236,254) : blue;
        enable.ForeColor=both ? Color.FromArgb(19,82,177) : Color.White;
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
            int h=hint.Text.Contains("\n")?38:22;
            Place(hint,12,bottom+9,440,h);
            bottom+=h+5;
        }
        ClientSize=new Size(P(WidthDip),P(bottom+20));
        if (Visible) {
            var work=Screen.FromControl(this).WorkingArea;
            if (Bottom>work.Bottom) Top=Math.Max(work.Top,work.Bottom-Height);
        }
        ResumeLayout(false);
        Invalidate(true);
    }

    async Task RefreshRows() {
        if (busy) { pending=true; return; }
        busy=true;
        monitor.Text=T("检测中","Checking");
        enable.Enabled=false;
        enable.BackColor=Color.FromArgb(227,235,246);
        action.Enabled=false;
        action.BackColor=Color.FromArgb(227,235,246);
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
        } catch { failed=true; }
        if (IsDisposed) return;
        pulse.Stop();
        initial=false;
        busy=false;
        Render();
        if (pending || failed) { timer.Interval=pending ? 850 : 15000; pending=false; Schedule(); }
        else timer.Interval=850;
    }
    async Task Toggle(bool quit, bool enableAll=false) {
        if (busy || preview) return;
        bool restore=saved.Count>0;
        var ids=enableAll ? Network.Disabled(rows) : restore ? new HashSet<Guid>(saved) : Network.Targets(rows);
        if (ids.Count==0) return;
        changing=busy=true;
        enable.Enabled=false;
        enable.BackColor=Color.FromArgb(227,235,246);
        action.Enabled=false;
        action.BackColor=Color.FromArgb(227,235,246);
        (enableAll ? enable : action).Text=T("正在应用…","Applying…");
        Invalidate();
        string error=null;
        try {
            await Task.Run(delegate {
                if (enableAll) Network.Enable(ids);
                else Network.Change(ids,restore);
            });
        }
        catch (System.ComponentModel.Win32Exception e) {
            error=e.NativeErrorCode==1223 ? T("已取消授权。","Authorization cancelled.") : e.Message;
        }
        catch { error=T("未能完成所有更改。请检查网卡、管理员权限及恢复记录。","Some changes could not be verified. Check adapters, permissions and recovery records."); }
        busy=false;
        await RefreshRows();
        changing=false;
        if (error!=null) MessageBox.Show(this,error,Text);
        else if (quit && !failed && saved.Count==0) { exiting=true; Close(); }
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
        if (enable.Visible!=expectEnable || (expectEnable && !enable.Enabled) || action.Visible!=expectAction || title.Text.Length==0 || note.Text.Length==0 ||
            (initial && !empty.Visible) || listHeight> PaddedRowLimit())
            throw new InvalidOperationException("Unexpected startup or adapter layout");
        using (var image=new Bitmap(Width,Height)) {
            DrawToBitmap(image,new Rectangle(0,0,Width,Height));
            image.Save(file,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    int PaddedRowLimit() { return Math.Max(1,Math.Min(rows.Count,5))*(RowDip+1)+5; }
}
