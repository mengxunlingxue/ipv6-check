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
    readonly Button action = new Button();
    readonly ListBox list = new ListBox();
    readonly Timer timer = new Timer { Interval = 850 };
    readonly Color ink = Color.FromArgb(20,34,59), muted = Color.FromArgb(76,93,116);
    readonly Color blue = Color.FromArgb(0,97,235), green = Color.FromArgb(13,142,92), orange = Color.FromArgb(220,101,6);
    readonly bool preview;
    float scale;
    bool busy, pending, failed, warning, changing, exiting;
    HashSet<Guid> saved = new HashSet<Guid>();
    List<Adapter> rows = new List<Adapter>();
    string T(string cn, string en) { return zh ? cn : en; }
    int P(int n) { return (int)Math.Round(n * scale); }
    Font Face(float size, bool bold) {
        return new Font(zh ? "Microsoft YaHei UI" : "Segoe UI", size * scale,
            bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }
    void Place(Control c, int x, int y, int w, int h, float size, bool bold) {
        c.SetBounds(P(x),P(y),P(w),P(h));
        c.Font = Face(size,bold);
        c.ForeColor = ink;
        Controls.Add(c);
    }
    public PanelForm(bool smoke = false)
    {
        preview = smoke;
        using (var g = CreateGraphics()) scale = g.DpiX/96f;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        ClientSize = new Size(P(464),P(563));
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Text = T("IPv6 检测","IPv6 Check");
        BackColor = Color.FromArgb(248,250,254);
        DoubleBuffered = true;
        Place(title,8,127,448,40,25,true);
        Place(note,12,170,440,52,14,false);
        Place(action,38,235,388,46,17,true);
        var section = new Label { Text=T("网卡详情","Network adapters"), TextAlign=ContentAlignment.MiddleLeft };
        Place(section,24,302,230,30,16,true);
        Place(monitor,264,302,176,30,13,false);
        Place(list,22,343,420,153,14,false);
        Place(hint,16,504,432,51,12,false);
        title.TextAlign = note.TextAlign = hint.TextAlign = ContentAlignment.MiddleCenter;
        note.ForeColor = hint.ForeColor = muted;
        monitor.TextAlign = ContentAlignment.MiddleRight;
        action.FlatStyle = FlatStyle.Flat;
        action.FlatAppearance.BorderSize = 0;
        action.BackColor = blue;
        action.ForeColor = Color.White;
        action.Cursor = Cursors.Hand;
        using (var outline = new GraphicsPath()) {
            int d=P(18), w=action.Width, h=action.Height;
            outline.AddArc(0,0,d,d,180,90);
            outline.AddArc(w-d,0,d,d,270,90);
            outline.AddArc(w-d,h-d,d,d,0,90);
            outline.AddArc(0,h-d,d,d,90,90);
            outline.CloseFigure();
            action.Region=new Region(outline);
        }
        action.Enabled = false;
        action.Click += async delegate { await Toggle(false); };
        list.BorderStyle = BorderStyle.None;
        list.IntegralHeight = false;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = P(50);
        list.AccessibleName = section.Text;
        list.DrawItem += Draw;
        list.MouseClick += delegate(object sender, MouseEventArgs e) { if (list.IndexFromPoint(e.Location)>=0) Details(); };
        list.KeyDown += delegate(object o, KeyEventArgs e) { if(e.KeyCode==Keys.Enter) Details(); };
        list.Cursor = Cursors.Hand;
        title.Text = T("正在检测…","Checking…");
        timer.Tick += async delegate { timer.Stop(); await RefreshRows(); };
        if (!smoke) {
            Shown += async delegate {
                NetworkChange.NetworkAddressChanged += Changed;
                NetworkChange.NetworkAvailabilityChanged += Changed;
                SystemEvents.PowerModeChanged += Power;
                await RefreshRows();
            };
            FormClosed += delegate {
                timer.Dispose();
                NetworkChange.NetworkAddressChanged -= Changed;
                NetworkChange.NetworkAvailabilityChanged -= Changed;
                SystemEvents.PowerModeChanged -= Power;
            };
            FormClosing += OnClosing;
        }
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
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(scale,scale);
        var color = failed || warning ? orange : green;
        if (rows.Count == 0 && busy) color=blue;
        using (var pen = new Pen(Color.FromArgb(42,color))) {
            g.DrawEllipse(pen,176,9,112,112);
            g.DrawEllipse(pen,185,18,94,94);
        }
        using (var path = new GraphicsPath()) {
            path.AddBezier(232,24,242,32,255,37,267,39);
            path.AddBezier(267,39,267,76,258,92,232,106);
            path.AddBezier(232,106,206,92,197,76,197,39);
            path.AddBezier(197,39,209,37,222,32,232,24);
            using (var b = new LinearGradientBrush(new Point(205,29),new Point(245,102),ControlPaint.Light(color),color))
                g.FillPath(b,path);
        }
        using (var pen = new Pen(Color.White,6) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round }) {
            if (busy) g.DrawArc(pen,218,49,28,28,15,275);
            else if (warning || failed) { g.DrawLine(pen,232,47,232,66); g.DrawLine(pen,232,78,232,79); }
            else g.DrawLines(pen,new [] { new Point(216,63),new Point(228,75),new Point(249,52) });
        }
    }
    string Status(Adapter r) {
        if (!r.Up) return T("未连接","Disconnected");
        if (r.Global) return T("公网 IPv6","Public IPv6");
        if (r.Enabled == false) return T("已关闭","Disabled");
        if (r.Addresses.Length == 0) return T("无 IPv6","No IPv6");
        return r.Addresses.All(a => a.IsIPv6LinkLocal) ? T("仅本地链路","Link-local only") : T("本地 IPv6","Local IPv6");
    }
    void Draw(object sender, DrawItemEventArgs e) {
        if (e.Index < 0 || e.Index >= rows.Count) return;
        var row=rows[e.Index];
        var b=e.Bounds;
        e.Graphics.FillRectangle(Brushes.White,b);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(e.Graphics,row.Name,e.Font,new Rectangle(P(13),b.Y,b.Width-P(182),b.Height),ink,flags);
        var color=row.Global ? orange : row.Enabled==false ? green : muted;
        using(var brush=new SolidBrush(color)) e.Graphics.FillEllipse(brush,b.Width-P(152),b.Y+P(21),P(8),P(8));
        TextRenderer.DrawText(e.Graphics,Status(row),e.Font,new Rectangle(b.Width-P(137),b.Y,P(115),b.Height),color,flags);
        TextRenderer.DrawText(e.Graphics,"›",e.Font,new Rectangle(b.Width-P(20),b.Y,P(18),b.Height),muted,flags);
        e.Graphics.DrawLine(Pens.AliceBlue,0,b.Bottom-1,b.Width,b.Bottom-1);
        e.DrawFocusRectangle();
    }
    void Details() {
        int i=list.SelectedIndex;
        if (i<0 || i>=rows.Count) return;
        var r=rows[i];
        MessageBox.Show(this, Status(r) + (r.Enabled.HasValue ? "" : T(" · 只读"," · Read-only")) +
            "\n\n" + String.Join("\n",r.Addresses.Select(a=>a.ToString())),r.Name);
    }
    void Render() {
        warning=rows.Any(r=>r.Global);
        bool restore=saved.Count>0;
        bool verified=restore && saved.All(id=>rows.Any(r=>r.Id==id && r.Enabled==false));
        title.Text=failed ? T("检测失败","Check failed") : warning ? T("检测到公网 IPv6","Public IPv6 detected") :
            verified ? T("所选网卡 IPv6 已关闭","IPv6 disabled on selected adapters") : T("未检测到公网 IPv6","No public IPv6 detected");
        note.Text=failed ? T("请检查 Windows PowerShell 和网络服务。\n稍后将自动重试。","Check Windows PowerShell and network services.\nRetrying automatically.") :
            warning ? T("使用飞连VPN时，IPv6地址不在公司IP白名单内。\n请关闭IPv6使用。","IPv6 addresses are not on the company’s IP allowlist.\nPlease disable IPv6 when using Feilian VPN.") :
            restore ? T("已保存网卡记录，可恢复原有 IPv6 绑定。","Saved adapter bindings are available to restore.") :
            T("网络变化时会自动检测。","Checks run automatically when your network changes.");
        monitor.Text=busy ? T("正在检测…","Checking…") : failed ? T("● 等待重试","● Retrying") : T("● 自动监测中","● Monitoring");
        monitor.ForeColor=failed ? orange : busy ? muted : green;
        action.Text=restore ? T("一键恢复 IPv6","Restore IPv6") : T("一键关闭 IPv6","Disable IPv6");
        action.Enabled=!busy && !failed && (restore || rows.Any(r=>r.Eligible));
        hint.Text=restore ? T("仅恢复本工具记录的网卡。请先接回已拔出的网卡。","Restore affects recorded adapters only. Reconnect missing adapters first.") :
            T("仅操作检测到公网 IPv6 的物理网卡，可能短暂断网。\n点击网卡查看地址。","Only physical adapters with public IPv6 are changed.\nConnectivity may be interrupted. Click an adapter for details.");
        list.BeginUpdate();
        list.Items.Clear();
        foreach(var row in rows) list.Items.Add(row.Name+" "+Status(row));
        list.EndUpdate();
        Invalidate();
    }
    async Task RefreshRows() {
        if (busy) { pending=true; return; }
        busy=true;
        monitor.Text=T("正在检测…","Checking…");
        action.Enabled=false;
        Invalidate();
        try {
            saved=Network.Saved();
            rows=await Task.Run(()=>Network.Scan());
            failed=false;
        } catch { failed=true; rows.Clear(); }
        if (IsDisposed) return;
        busy=false;
        Render();
        if (pending || failed) { timer.Interval=pending ? 850 : 15000; pending=false; Schedule(); }
        else timer.Interval=850;
    }
    async Task Toggle(bool quit) {
        if (busy || preview) return;
        bool restore=saved.Count>0;
        var ids=restore ? new HashSet<Guid>(saved) : Network.Targets(rows);
        if (ids.Count==0) return;
        changing=busy=true;
        action.Enabled=false;
        action.Text=T("正在应用…","Applying…");
        Invalidate();
        string error=null;
        try { await Task.Run(()=>Network.Change(ids,restore)); }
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
        rows=sample;
        saved=new HashSet<Guid>(recorded);
        Render();
        Show();
        Application.DoEvents();
        using (var image=new Bitmap(Width,Height)) {
            DrawToBitmap(image,new Rectangle(0,0,Width,Height));
            image.Save(file,System.Drawing.Imaging.ImageFormat.Png);
        }
    }

}
