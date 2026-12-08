using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

// Owns only the tray UI and window messages. Sampling remains in the existing sessions.
public sealed class ResourceDashboardTray : IDisposable {
    const int QueryEndSession = 0x0011, EndSession = 0x0016;
    static readonly uint OpenMessage = RegisterWindowMessage("SharedResourceDashboard.ShowWindow");
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);

    readonly Window window;
    readonly Dispatcher dispatcher;
    readonly HwndSource source;
    readonly HwndSourceHook hook;
    readonly Forms.NotifyIcon icon;
    readonly Forms.ContextMenuStrip menu;
    readonly Drawing.Icon image;
    readonly Drawing.Font font;
    WindowState restoreState = WindowState.Normal;
    bool disposed;

    public event EventHandler OpenRequested;
    public event EventHandler ExitRequested;
    public bool IsDisposed { get { return disposed; } }
    public bool IconVisible { get { return !disposed && icon.Visible; } }
    public Forms.ContextMenuStrip Menu { get { return menu; } }

    public ResourceDashboardTray(Window owner, string iconFile) {
        window = owner;
        dispatcher = owner.Dispatcher;
        if (owner.WindowState != WindowState.Minimized) restoreState = owner.WindowState;
        try {
            image = new Drawing.Icon(iconFile);
            font = new Drawing.Font("Microsoft YaHei UI", 9.5F, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Point);
            menu = new RoundedTrayMenu {
                ShowImageMargin = false, ShowCheckMargin = false, ShowItemToolTips = false, Font = font
            };
            menu.Items.Add("打开看板", null, delegate { QueueRequest(false); });
            menu.Items.Add("退出", null, delegate { QueueRequest(true); });
            menu.Opening += OnMenuOpening;
            icon = new Forms.NotifyIcon {
                Icon = image, ContextMenuStrip = menu
            };
            icon.MouseClick += OnIconClick;
            icon.BalloonTipClicked += delegate { QueueRequest(false); };
            IntPtr handle = new WindowInteropHelper(owner).EnsureHandle();
            source = HwndSource.FromHwnd(handle);
            hook = OnWindowMessage;
            source.AddHook(hook);
            window.StateChanged += OnStateChanged;
            icon.Visible = true;
        } catch {
            Dispose();
            throw;
        }
    }

    void QueueRequest(bool exit) {
        if (disposed || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate {
            if (disposed) return;
            EventHandler callback = exit ? ExitRequested : OpenRequested;
            if (callback != null) callback(this, EventArgs.Empty);
        }));
    }

    void OnIconClick(object sender, Forms.MouseEventArgs e) {
        if (e.Button == Forms.MouseButtons.Left) QueueRequest(false);
    }

    void OnStateChanged(object sender, EventArgs e) {
        if (window.WindowState != WindowState.Minimized) restoreState = window.WindowState;
    }

    IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) {
        if ((uint)message == OpenMessage) {
            handled = true; QueueRequest(false);
        } else if (message == QueryEndSession) {
            handled = true; return new IntPtr(1);
        } else if (message == EndSession && wParam != IntPtr.Zero) {
            QueueRequest(true);
        }
        return IntPtr.Zero;
    }

    public void HideWindow() {
        dispatcher.VerifyAccess();
        if (disposed) return;
        if (window.WindowState != WindowState.Minimized) restoreState = window.WindowState;
        window.Hide();
        window.ShowInTaskbar = false;
    }

    public void Notify(string title,string message) {
        dispatcher.VerifyAccess();if(disposed)return;
        title=title??"NodePerch";message=message??"有新的协作消息";
        icon.ShowBalloonTip(5000,title.Length>63?title.Substring(0,63):title,message.Length>240?message.Substring(0,240)+"…":message,Forms.ToolTipIcon.Info);
    }

    public void RestoreWindow() {
        dispatcher.VerifyAccess();
        if (disposed) return;
        window.ShowInTaskbar = true;
        window.ShowActivated = true;
        window.WindowState = restoreState;
        window.Show();
        Window target = window;
        foreach (Window owned in window.OwnedWindows) if (owned.IsVisible) target = owned;
        target.Activate();
    }

    Drawing.Color GetColor(string key, Drawing.Color fallback) {
        SolidColorBrush brush = window.TryFindResource(key) as SolidColorBrush;
        if (brush == null) return fallback;
        return Drawing.Color.FromArgb(brush.Color.A, brush.Color.R, brush.Color.G, brush.Color.B);
    }

    void OnMenuOpening(object sender, CancelEventArgs e) {
        Drawing.Color surface = GetColor("Surface", Drawing.SystemColors.Menu);
        Drawing.Color text = GetColor("Text", Drawing.SystemColors.MenuText);
        menu.BackColor = surface; menu.ForeColor = text;
        menu.Renderer = new TrayRenderer(GetColor("Selection",Drawing.SystemColors.Highlight),
            GetColor("Line",Drawing.SystemColors.ControlDark));
    }

    static Drawing.Drawing2D.GraphicsPath RoundedPath(Drawing.RectangleF bounds,float radius) {
        var path=new Drawing.Drawing2D.GraphicsPath();
        float d=Math.Min(radius*2,Math.Min(bounds.Width,bounds.Height));
        path.AddArc(bounds.Left,bounds.Top,d,d,180,90);
        path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
        path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
        path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }

    const float MenuRadius = 10f;
    sealed class RoundedTrayMenu : Forms.ContextMenuStrip {
        public float ScaleFactor { get; private set; }
        public bool SystemCorners { get; private set; }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            SystemCorners=ResourceDashboard.NativeWindowTheme.EnableRoundedFrame(Handle);
            if(SystemCorners && Region!=null)Region=null;
        }
        protected override void OnOpening(CancelEventArgs e) {
            using (var graphics = CreateGraphics()) {
                float scale = ScaleFactor = graphics.DpiX / 96f;
                int inset = (int)Math.Round(4 * scale);
                Padding = new Forms.Padding(inset);
                MinimumSize = new Drawing.Size((int)Math.Round(122 * scale) + 2 * inset, 0);
                foreach (Forms.ToolStripItem item in Items) {
                    item.AutoSize = false;
                    item.Size = new Drawing.Size((int)Math.Round(122 * scale),
                        Math.Max((int)Math.Round(32 * scale), Font.Height + 2 * inset));
                }
            }
            base.OnOpening(e);
        }
        void UpdateCorners() {
            if(SystemCorners||!IsHandleCreated||ClientSize.Width<2||ClientSize.Height<2)return;
            using(var g=CreateGraphics())
            using(var path=RoundedPath(ClientRectangle,MenuRadius*g.DpiX/96f))
                Region=new Drawing.Region(path);
        }
        protected override void OnOpened(EventArgs e) {UpdateCorners();base.OnOpened(e);}
        protected override void OnSizeChanged(EventArgs e) {base.OnSizeChanged(e);UpdateCorners();}
    }

    sealed class TrayRenderer : Forms.ToolStripRenderer {
        readonly Drawing.Color selection,line;
        public TrayRenderer(Drawing.Color selection,Drawing.Color line) {this.selection=selection;this.line=line;}
        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) {
            e.Graphics.Clear(e.ToolStrip.BackColor);
        }
        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e) {
            if(((RoundedTrayMenu)e.ToolStrip).SystemCorners)return;
            var bounds=new Drawing.RectangleF(.5f,.5f,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            using(var path=RoundedPath(bounds,MenuRadius*((RoundedTrayMenu)e.ToolStrip).ScaleFactor))
            using(var pen=new Drawing.Pen(line)) {
                e.Graphics.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen,path);
            }
        }
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e) {
            var menu = (RoundedTrayMenu)e.ToolStrip;
            int inset = (int)Math.Round(15 * menu.ScaleFactor) - e.Item.Bounds.Left;
            var bounds = new Drawing.Rectangle(inset, 0, e.Item.Width - 2 * inset, e.Item.Height);
            Forms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, bounds, e.TextColor,
                Forms.TextFormatFlags.Left | Forms.TextFormatFlags.VerticalCenter |
                Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.NoPrefix);
        }
        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e) {
            if(!e.Item.Selected&&!e.Item.Pressed)return;
            var menu = (RoundedTrayMenu)e.ToolStrip;
            float scale = menu.ScaleFactor;
            float inset = 4 * scale;
            float left = Math.Max(scale, inset - e.Item.Bounds.Left);
            float right = Math.Min(e.Item.Width - scale, menu.ClientSize.Width - inset - e.Item.Bounds.Left);
            var bounds = Drawing.RectangleF.FromLTRB(left, 2 * scale, right, e.Item.Height - 2 * scale);
            using(var path=RoundedPath(bounds,6*scale))
            using(var brush=new Drawing.SolidBrush(selection)) {
                e.Graphics.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillPath(brush,path);
            }
        }
    }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        window.StateChanged -= OnStateChanged;
        if (source != null && !source.IsDisposed && hook != null) source.RemoveHook(hook);
        try {
            if (icon != null) { icon.Visible = false; icon.Dispose(); }
        } finally {
            try { if (menu != null) menu.Dispose(); }
            finally {
                if (image != null) image.Dispose();
                if (font != null) font.Dispose();
                OpenRequested = null; ExitRequested = null;
            }
        }
    }
}
