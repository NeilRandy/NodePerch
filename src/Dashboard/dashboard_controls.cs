using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NodePerchApp {
    public static class DashboardTheme {
        // A small immutable tile gives the tinted surface grain without blurring the live dashboard.
        static readonly ImageBrush frostGrain = CreateGrain();
        static ImageBrush CreateGrain() {
            const int side = 64;
            var pixels = new byte[side * side * 4];
            var random = new Random(38);
            for (int i = 0; i < pixels.Length; i += 4) {
                byte value = (byte)(random.Next(2) * 255);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
                pixels[i + 3] = (byte)random.Next(1, 5);
            }
            var tile = System.Windows.Media.Imaging.BitmapSource.Create(side, side, 96, 96,
                PixelFormats.Bgra32, null, pixels, side * 4);
            tile.Freeze();
            var brush = new ImageBrush(tile) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, side / 2.0, side / 2.0) };
            brush.Freeze();
            return brush;
        }
        static readonly string[] keys = { "Bg", "Surface", "Sidebar", "Text", "Muted", "Line", "Accent", "AccentText", "Selection", "Track", "Warning", "WarningSurface", "Positive", "Offline", "Paused", "InputBorder", "Hover", "UsageActiveSurface", "UsageActiveText", "OverviewMetricSurface", "LeafInk", "LeafWash", "FrameEdge", "GlassCard", "FieldSurface", "Pressed", "TonalHover", "TonalPressed", "PrimaryHover", "PrimaryPressed" };
        static readonly string[] dark = { "#100B18", "#1D1528", "#150E1E", "#EEE6F1", "#B6A6BE", "#3B2B46", "#DDA6DC", "#321A35", "#442744", "#302039", "#E9B28F", "#412B30", "#A3C9AE", "#F17D89", "#F2AD62", "#877190", "#46364F", "#21372C", "#B1D8BA", "#2B2035", "#ADA985", "#48A6A288", "#807E7188", "#EC221A2D", "#322638", "#604568", "#644363", "#795478", "#F0C5EA", "#C18DBF" };
        static readonly string[] light = { "#F3F5EF", "#FFFFFF", "#E9EEE7", "#12242A", "#586A62", "#DDE5DD", "#367B64", "#FFFFFF", "#DBEDE2", "#E7EDE7", "#955A24", "#FFF2DF", "#367B64", "#C73D4F", "#B86112", "#7B8C82", "#CADFD4", "#E3F0E7", "#246443", "#EFF3EE", "#788B72", "#405C7D69", "#9095A899", "#EDFFFFFF", "#F0F4EF", "#ADC9BB", "#B6D3C5", "#9BBFAE", "#28664F", "#1E503F" };
        public static string Apply(Window window, string preference) {
            if (preference != "system" && preference != "light" && preference != "dark") throw new ArgumentException("主题设置无效。");
            string effective = preference;
            if (effective == "system") {
                effective = "light";
                try {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                        if (key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0) effective = "dark";
                } catch { effective = "light"; }
            }
            if (!Equals(window.Resources["DashboardEffectiveTheme"], effective)) {
                var palette=new ResourceDictionary();
                string[] colors = effective == "dark" ? dark : light;
                for (int i = 0; i < keys.Length; i++) {
                    var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
                    brush.Freeze();
                    palette[keys[i]]=brush;
                }
                bool night = effective == "dark";
                palette["SidebarConnecting"] = new SolidColorBrush(night ? Color.FromRgb(240,204,113) : Color.FromRgb(154,109,18));
                palette["ToolbarSurface"] = night ? new SolidColorBrush(Color.FromArgb(244,51,41,59)) : new SolidColorBrush(Color.FromArgb(244,235,241,233));
                palette["ToolbarEdge"] = night ? new SolidColorBrush(Color.FromRgb(85,69,94)) : palette["InputBorder"];
                palette["ToolbarDivider"] = night ? new SolidColorBrush(Color.FromRgb(96,82,104)) : palette["InputBorder"];
                var frost = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.9, 1) };
                frost.GradientStops.Add(new GradientStop(night ? Color.FromRgb(87, 61, 95) : Color.FromRgb(232, 242, 234), 0));
                frost.GradientStops.Add(new GradientStop(night ? Color.FromRgb(53, 39, 65) : Color.FromRgb(222, 233, 226), .38));
                frost.GradientStops.Add(new GradientStop(night ? Color.FromRgb(38, 30, 47) : Color.FromRgb(236, 239, 232), 1));
                frost.Freeze();
                palette["SidebarFrost"] = frost;
                var glass = new LinearGradientBrush { StartPoint=new Point(0,0), EndPoint=night ? new Point(.35,.92) : new Point(.55,1) };
                glass.GradientStops.Add(new GradientStop(night ? Color.FromRgb(77,53,89) : Color.FromRgb(244,248,242), 0));
                glass.GradientStops.Add(new GradientStop(night ? Color.FromRgb(51,37,60) : Color.FromRgb(230,237,229), night ? .32 : .39));
                glass.GradientStops.Add(new GradientStop(night ? Color.FromRgb(26,22,33) : Color.FromRgb(235,240,232), 1));
                glass.Freeze();
                palette["SidebarGlass"] = glass;
                palette["FrostGrain"] = frostGrain;
                palette["DashboardEffectiveTheme"]=effective;
                var merged=window.Resources.MergedDictionaries;
                if(merged.Count>0&&merged[merged.Count-1].Contains("DashboardEffectiveTheme"))merged[merged.Count-1]=palette;
                else merged.Add(palette);
                var icons = window.TryFindResource("ProcessIcons") as ProcessIconConverter;
                if (icons != null) icons.SetSystemIconInk((Brush)window.Resources["Muted"]);
            }
            IntPtr handle = new WindowInteropHelper(window).Handle;
            try { if (handle != IntPtr.Zero) ResourceDashboard.NativeWindowTheme.Apply(window, handle, effective == "dark"); } catch { }
            return effective;
        }
    }

    public sealed class DashboardLifetime : IDisposable {
        readonly IDictionary app;
        readonly Window window;
        readonly DispatcherTimer timer;
        readonly Action stopSessions, refresh;
        readonly DispatcherFrame loop;
        readonly ResourceDashboardTray tray;
        bool disposed;
        bool Closing { get { return Convert.ToBoolean(Fields.Get(app, "Closing", false)); } set { app["Closing"] = value; } }
        public DashboardLifetime(IDictionary app, DispatcherTimer timer, Action stopSessions, Action refresh) {
            this.app = app; this.timer = timer; this.stopSessions = stopSessions; this.refresh = refresh;
            window = (Window)Fields.Get(app, "Window", null); loop = new DispatcherFrame();
            tray = new ResourceDashboardTray(window, Path.Combine(Fields.Text(Fields.Get(app, "Root", "")), "assets", "app.ico"));
            app["UiTimer"] = timer; app["MainLoop"] = loop; app["Tray"] = tray;
            tray.OpenRequested += OnOpen; tray.ExitRequested += OnExit;
            window.Closing += OnClosing; window.Closed += OnClosed;
        }
        void OnOpen(object sender, EventArgs e) { Restore(); }
        void OnExit(object sender, EventArgs e) { Exit(); }
        void OnClosing(object sender, CancelEventArgs e) {
            if (!Closing && tray.IconVisible) { e.Cancel = true; tray.HideWindow(); timer.Interval = TimeSpan.FromSeconds(1); }
            else Closing = true;
        }
        void OnClosed(object sender, EventArgs e) {
            Closing = true;
            try { stopSessions(); } finally { loop.Continue = false; }
        }
        public void Restore() {
            if (Closing || disposed) return;
            tray.RestoreWindow(); timer.Interval = TimeSpan.FromMilliseconds(250);
            app["ThemeCheckedAt"] = DateTime.MinValue; app["TrendsAt"] = DateTime.MinValue; app["DrawnSequence"] = -1L;
            refresh();
        }
        public void Exit() {
            if (Closing) return;
            Closing = true;
            try {
                var owned = new List<Window>(); foreach (Window child in window.OwnedWindows) owned.Add(child);
                foreach (Window child in owned) if (child.IsVisible) child.Close();
                window.Close();
            } finally { try { stopSessions(); } finally { loop.Continue = false; } }
        }
        public void Run() { window.Show(); Dispatcher.PushFrame(loop); }
        public void Dispose() {
            if (disposed) return;
            disposed = true;
            window.Closing -= OnClosing; window.Closed -= OnClosed;
            tray.OpenRequested -= OnOpen; tray.ExitRequested -= OnExit;
            tray.Dispose(); app["Tray"] = null;
        }
    }
}
