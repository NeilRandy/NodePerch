using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NodePerchApp {
    public sealed class ConnectionSpinner : Border {
        readonly RotateTransform rotation=new RotateTransform();
        public ConnectionSpinner(){
            RenderTransform=rotation;
            RenderTransformOrigin=new Point(.5,.5);
            Loaded+=(s,e)=>UpdateSpin();
            IsVisibleChanged+=(s,e)=>UpdateSpin();
            Unloaded+=(s,e)=>rotation.BeginAnimation(RotateTransform.AngleProperty,null);
        }
        void UpdateSpin(){
            if(!IsLoaded||!IsVisible||!SystemParameters.ClientAreaAnimation){
                rotation.BeginAnimation(RotateTransform.AngleProperty,null);
            }else if(!rotation.HasAnimatedProperties){
                rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(320)){
                    RepeatBehavior=RepeatBehavior.Forever
                });
            }
        }
    }

    // Draw behind the native text editor so focus, selection and IME stay with the TextBox.
    public sealed class FloatingFieldChrome : Control {
        public static readonly DependencyProperty LabelProperty = DependencyProperty.RegisterAttached(
            "Label", typeof(string), typeof(FloatingFieldChrome),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
        public static string GetLabel(DependencyObject element) { return (string)element.GetValue(LabelProperty); }
        public static void SetLabel(DependencyObject element, string value) { element.SetValue(LabelProperty, value); }
        public string Label { get { return GetLabel(this); } set { SetLabel(this, value); } }
        public static readonly DependencyProperty RaisedProperty = DependencyProperty.Register(
            "Raised", typeof(bool), typeof(FloatingFieldChrome), new PropertyMetadata(false, RaisedChanged));
        public bool Raised { get { return (bool)GetValue(RaisedProperty); } set { SetValue(RaisedProperty, value); } }
        static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            "Progress", typeof(double), typeof(FloatingFieldChrome),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

        static void RaisedChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) {
            var field = (FloatingFieldChrome)sender;
            double to = field.Raised ? 1 : 0;
            var window = Window.GetWindow(field);
            if (!field.IsLoaded || window == null) field.SetValue(ProgressProperty, to);
            else UiMotion.For(window).Animate(field, ProgressProperty, (double)field.GetValue(ProgressProperty), to, field.Raised ? 230 : 170);
        }

        protected override void OnRender(DrawingContext dc) {
            base.OnRender(dc);
            const double top = 9.5, inset = 13, small = .84;
            if (ActualWidth < 1 || ActualHeight <= top + 1 || String.IsNullOrEmpty(Label)) return;
            var box = new Rect(.5, top, ActualWidth - 1, ActualHeight - top - .5);
            var pen = new Pen(BorderBrush, 1);
            dc.DrawRoundedRectangle(Background, null, box, 9, 9);

            double progress = (double)GetValue(ProgressProperty);
            var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var glyphs = new FormattedText[Label.Length];
            double width = 0;
            for (int i = 0; i < glyphs.Length; i++) {
                glyphs[i] = new FormattedText(Label[i].ToString(), CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, typeface, FontSize, Foreground, dpi);
                width += glyphs[i].WidthIncludingTrailingWhitespace;
            }

            // Only cut the stroke. The page and field surfaces remain visible through the gap.
            if (progress > 0) {
                double gap = (width * small + 8) * progress;
                var notch = new Rect(inset + width * small / 2 - gap / 2, top - 2, gap, 4);
                dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                    new RectangleGeometry(new Rect(RenderSize)), new RectangleGeometry(notch)));
            }
            dc.DrawRoundedRectangle(null, pen, box, 9, 9);
            if (progress > 0) dc.Pop();

            double x = inset;
            for (int i = 0; i < glyphs.Length; i++) {
                double delay = .34 * i / Math.Max(1, glyphs.Length - 1);
                double lift = Math.Max(0, Math.Min(1, (progress - delay) / .66));
                double scale = 1 - (1 - small) * lift;
                double centerY = top + box.Height / 2 * (1 - lift);
                dc.PushTransform(new TranslateTransform(x, centerY));
                dc.PushTransform(new ScaleTransform(scale, scale));
                dc.DrawText(glyphs[i], new Point(0, -glyphs[i].Height / 2));
                dc.Pop();
                dc.Pop();
                x += glyphs[i].WidthIncludingTrailingWhitespace * scale;
            }
        }
    }

    // Measure only the exposed part. The child keeps its natural glyph size as the rail moves.
    public sealed class SidebarReveal : Decorator {
        public static readonly DependencyProperty RailWidthProperty = DependencyProperty.RegisterAttached(
            "RailWidth", typeof(double), typeof(SidebarReveal),
            new FrameworkPropertyMetadata(192.0, FrameworkPropertyMetadataOptions.Inherits, OnRailWidth));
        public static double GetRailWidth(DependencyObject element) { return (double)element.GetValue(RailWidthProperty); }
        public static void SetRailWidth(DependencyObject element, double width) { element.SetValue(RailWidthProperty, width); }
        public bool Compact { get; set; }
        public SidebarReveal() { ClipToBounds = true; }
        static void OnRailWidth(DependencyObject sender, DependencyPropertyChangedEventArgs args) {
            var reveal = sender as SidebarReveal;
            if (reveal != null) reveal.InvalidateMeasure();
        }
        protected override Size MeasureOverride(Size available) {
            if (Child == null) return new Size();
            double progress = Math.Max(0, Math.Min(1, (GetRailWidth(this) - 68) / 124));
            double fraction = Compact ? 1 - progress : progress;
            Child.Measure(available);
            Opacity = Compact ? Math.Max(0, 1 - 3 * progress) : Math.Min(1, 2 * progress);
            return new Size(Compact ? Child.DesiredSize.Width : Child.DesiredSize.Width * fraction, Child.DesiredSize.Height);
        }
        protected override Size ArrangeOverride(Size finalSize) {
            if (Child != null) Child.Arrange(new Rect(0, 0, Math.Max(finalSize.Width, Child.DesiredSize.Width), finalSize.Height));
            return finalSize;
        }
    }

    // Keep the artwork in its 52-DIP column while the text is revealed beside it.
    public sealed class SidebarGlyph : Decorator {
        readonly ScaleTransform scale = new ScaleTransform();
        public SidebarGlyph() {
            RenderTransform = scale;
            RenderTransformOrigin = new Point(.5,.5);
        }
        protected override Size ArrangeOverride(Size size) {
            double compact = Math.Max(0,Math.Min(1,(192-SidebarReveal.GetRailWidth(this))/124));
            scale.ScaleX = scale.ScaleY = 1 + .28*compact;
            return base.ArrangeOverride(size);
        }
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) {
            base.OnPropertyChanged(e);
            if(e.Property==SidebarReveal.RailWidthProperty)InvalidateArrange();
        }
    }

    public sealed class CollaborationTabStrip : UniformGrid {
        public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
            "SelectedIndex", typeof(int), typeof(CollaborationTabStrip), new PropertyMetadata(0, Select));
        public int SelectedIndex { get { return (int)GetValue(SelectedIndexProperty); } set { SetValue(SelectedIndexProperty, value); } }
        static readonly DependencyProperty PositionProperty = DependencyProperty.Register("Position", typeof(double),
            typeof(CollaborationTabStrip), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
        static void Select(DependencyObject sender, DependencyPropertyChangedEventArgs e) {
            var strip = (CollaborationTabStrip)sender;
            double index = (int)e.NewValue;
            var owner = Window.GetWindow(strip);
            if (owner == null || !strip.IsLoaded) strip.SetValue(PositionProperty, index);
            else UiMotion.For(owner).Animate(strip, PositionProperty, (double)strip.GetValue(PositionProperty), index, 205);
        }
        protected override void OnRender(DrawingContext dc) {
            base.OnRender(dc);
            if (SelectedIndex < 0 || Columns < 1) return;
            double center = ((double)GetValue(PositionProperty) + .5) * ActualWidth / Columns;
            dc.DrawRoundedRectangle(System.Windows.Documents.TextElement.GetForeground(this), null,
                new Rect(center - 12, Math.Max(0, ActualHeight - 3), 24, 3), 1.5, 1.5);
        }
    }

    public sealed class ProcessIconConverter : IValueConverter,IMultiValueConverter {
        public ImageSource ProductIcon { get; set; }
        public ImageSource Folder { get; set; }
        public ImageSource Generic { get; set; }

        public DrawingImage SystemIcon { get; set; }
        public ImageSource ThirdParty { get; set; }

        static readonly HashSet<string> systemNames = new HashSet<string>(StringComparer.Ordinal) {
            "system", "memory compression", "registry", "secure system", "svchost", "services",
            "wininit", "winlogon", "csrss", "smss", "lsass", "lsaiso", "dllhost", "conhost",
            "cmd", "systemsettings", "lockapp", "searchapp", "textinputhost", "shellexperiencehost",
            "applicationframehost", "runtimebroker", "taskhostw", "sihost", "startmenuexperiencehost",
            "searchindexer", "searchfilterhost", "searchprotocolhost", "ctfmon", "chsime", "audiodg",
            "fontdrvhost", "spoolsv", "taskmgr", "wmiprvse", "wmiapsrv", "mousocoreworker", "wudfhost",
            "vmcompute", "vmmem", "vmwp", "wsl", "wslhost", "wslrelay", "wslservice",
            "systemd", "systemd-journald", "systemd-logind", "systemd-udevd", "dbus-daemon"
        };
        static readonly HashSet<string> thirdPartyNames = new HashSet<string>(StringComparer.Ordinal) {
            "mailmaster", "autoconnect-ihdu", "haoyongbianqian", "onedrive.sync.service", "nvdisplay.container",
            "wps", "wpscloudsvr", "sogouimebroker", "sogoucloud", "vmware-authd", "vmware-usbarbitrator64",
            "vmnetdhcp", "vmnat", "hplaserjetservice", "alibabaprotect",
            "baidunetdisk", "blender", "chatgpt", "chrome", "code", "code-insiders", "codex", "defender",
            "dingtalk", "dwm", "everything", "excel", "ffmpeg", "firefox", "flclash", "gameviewer",
            "gnome-shell", "haoyongbianqian", "matlab", "msedge", "msedgewebview2", "mstsc", "node",
            "nvidia", "onedrive", "powerpnt", "powershell", "qq", "sogou", "sogousmartassistant", "ssh",
            "translucenttb", "wechat", "winword", "wpspdf", "xorg"
        };

        internal void SetSystemIconInk(Brush muted) {
            if (SystemIcon.IsFrozen) SystemIcon = SystemIcon.Clone();
            ((GeometryDrawing)SystemIcon.Drawing).Pen.Brush = muted;
        }

        static readonly Regex pythonName = new Regex(@"\Apython(?:w|[23](?:\.[0-9]+)?)?\z", RegexOptions.CultureInvariant);

        internal static bool IsSystem(string key){return systemNames.Contains(key);}
        internal static bool IsPython(string key){return pythonName.IsMatch(key);}
        internal static string ProductKey(string name) {
            if (String.IsNullOrWhiteSpace(name)) return "";
            name = name.Trim();
            int separator = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            name = name.Substring(separator + 1).ToLowerInvariant();
            if (name.EndsWith(".exe", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 4);
            switch (name) {
                case "weixin": case "wechatappex": name = "wechat"; break;
                case "baidunetdiskunite": case "baidunetdiskhost": name = "baidunetdisk"; break;
                case "flclashcore": name = "flclash"; break;
                case "sshd": name = "ssh"; break;
                case "qqnt": name = "qq"; break;
                case "pwsh": name = "powershell"; break;
                case "node_repl": name = "node"; break;
                case "gameviewerhealthd": case "gameviewerserver": case "gameviewerservice": name = "gameviewer"; break;
                case "codex-code-mode-host": case "codex-computer-use-swift": case "codex-windows-sandbox-service": name = "codex"; break;
                case "msmpeng": case "nissrv": case "mpdefendercoreservice": name = "defender"; break;
                case "google-chrome": case "google-chrome-stable": name = "chrome"; break;
                case "microsoft-edge": case "microsoft-edge-stable": name = "msedge"; break;
                case "firefox-bin": case "firefox-esr": name = "firefox"; break;
            }
            return name;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            string name = ProductKey(value as string);
            if (name == "nodeperch") return ProductIcon ?? Generic;
            if (name == "explorer") return Folder ?? Generic;
            if (systemNames.Contains(name)) return SystemIcon ?? Generic;
            if (pythonName.IsMatch(name) || thirdPartyNames.Contains(name)) return ThirdParty ?? Generic;
            return Generic;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) {
            throw new NotSupportedException();
        }

        object IMultiValueConverter.Convert(object[] values,Type targetType,object parameter,CultureInfo culture) {
            var native=values[0] as ImageSource;
            return native??(ImageSource)Convert(values[1],targetType,parameter,culture);
        }
        object[] IMultiValueConverter.ConvertBack(object value,Type[] targetTypes,object parameter,CultureInfo culture) {
            throw new NotSupportedException();
        }
    }

    // These controls own only short UI transitions. They never start timers or connections.
    public sealed class UiSwitch : ToggleButton {
        public static readonly DependencyProperty ActiveBrushProperty = DependencyProperty.Register("ActiveBrush", typeof(Brush), typeof(UiSwitch), new PropertyMetadata(null, ColorsChanged));
        public static readonly DependencyProperty InactiveBrushProperty = DependencyProperty.Register("InactiveBrush", typeof(Brush), typeof(UiSwitch), new PropertyMetadata(null, ColorsChanged));
        public static readonly DependencyProperty OnThumbBrushProperty = DependencyProperty.Register("OnThumbBrush", typeof(Brush), typeof(UiSwitch), new PropertyMetadata(null, ColorsChanged));
        public static readonly DependencyProperty OffThumbBrushProperty = DependencyProperty.Register("OffThumbBrush", typeof(Brush), typeof(UiSwitch), new PropertyMetadata(null, ColorsChanged));
        public Brush ActiveBrush { get { return (Brush)GetValue(ActiveBrushProperty); } set { SetValue(ActiveBrushProperty, value); } }
        public Brush InactiveBrush { get { return (Brush)GetValue(InactiveBrushProperty); } set { SetValue(InactiveBrushProperty, value); } }
        public Brush OnThumbBrush { get { return (Brush)GetValue(OnThumbBrushProperty); } set { SetValue(OnThumbBrushProperty, value); } }
        public Brush OffThumbBrush { get { return (Brush)GetValue(OffThumbBrushProperty); } set { SetValue(OffThumbBrushProperty, value); } }
        TranslateTransform slide; Border track; Ellipse thumb; SolidColorBrush tint; Window window; int version; SpringRun movement;
        public UiSwitch() {
            Loaded += (s,e) => { Attach(); Update(false); };
            Unloaded += (s,e) => { Detach(); Update(false); };
            IsVisibleChanged += (s,e) => { if (!IsVisible) Update(false); };
        }
        static void ColorsChanged(DependencyObject target, DependencyPropertyChangedEventArgs e) { ((UiSwitch)target).Update(false); }
        public override void OnApplyTemplate() {
            Stop(); base.OnApplyTemplate();
            track = GetTemplateChild("PART_Track") as Border; thumb = GetTemplateChild("PART_Thumb") as Ellipse;
            slide = thumb == null ? null : new TranslateTransform();
            if (thumb != null) thumb.RenderTransform = slide;
            tint = new SolidColorBrush(); if (track != null) track.Background = tint;
            Update(false);
        }
        protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); Update(true); }
        protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); Update(true); }
        void Attach() { Detach(); window = Window.GetWindow(this); if (window != null) window.StateChanged += StateChanged; }
        void Detach() { if (window != null) window.StateChanged -= StateChanged; window = null; }
        void StateChanged(object sender, EventArgs e) { if (window.WindowState == WindowState.Minimized) Update(false); }
        void Stop() { ++version; if(movement!=null){movement.Stop();movement=null;} if (tint != null) tint.BeginAnimation(SolidColorBrush.ColorProperty, null); }
        void Update(bool animate) {
            if (slide == null || tint == null || track == null || thumb == null) return;
            var color = (IsChecked == true ? ActiveBrush : InactiveBrush) as SolidColorBrush; if (color == null) return;
            double from = slide.X, target = IsChecked == true ? 20 : 0, velocity=movement==null?0:movement.Speed; Color previous = tint.Color;
            Stop(); int current = version; slide.X = target; tint.Color = color.Color;
            track.BorderBrush = IsChecked == true ? ActiveBrush : OffThumbBrush; thumb.Fill = IsChecked == true ? OnThumbBrush : OffThumbBrush;
            if (!animate || !IsVisible || (window != null && window.WindowState == WindowState.Minimized) || !SystemParameters.ClientAreaAnimation) return;
            movement=new SpringRun(slide,TranslateTransform.XProperty,from,target,velocity,280,.82,36);
            movement.Clock.Completed += (s,e) => { if (version == current && movement!=null){movement.Stop();movement=null;} };
            var fade = new ColorAnimation(previous, color.Color, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop };
            fade.Completed += (s,e) => { if (version == current) tint.BeginAnimation(SolidColorBrush.ColorProperty, null); };
            tint.BeginAnimation(SolidColorBrush.ColorProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }
        public bool HasActiveTransition { get { return (slide != null && slide.HasAnimatedProperties) || (tint != null && tint.HasAnimatedProperties); } }
    }

    public sealed class UiDisclosure : Expander {
        Border clip; ContentPresenter content; RotateTransform arrow; Window window; int version;
        public UiDisclosure() {
            Loaded += (s,e) => { Detach(); window = Window.GetWindow(this); if (window != null) window.StateChanged += StateChanged; Update(false); };
            Unloaded += (s,e) => { Detach(); Update(false); };
            IsVisibleChanged += (s,e) => { if (!IsVisible) Update(false); };
        }
        public override void OnApplyTemplate() {
            Stop(); base.OnApplyTemplate();
            clip = GetTemplateChild("PART_Clip") as Border; content = GetTemplateChild("PART_Content") as ContentPresenter;
            var header = GetTemplateChild("PART_Header") as ToggleButton;
            if (header != null) { header.ApplyTemplate(); var path = header.Template.FindName("Arrow", header) as Path; arrow = path == null ? null : new RotateTransform(); if (path != null) path.RenderTransform = arrow; }
            Update(false);
        }
        protected override void OnExpanded() { base.OnExpanded(); Update(true); }
        protected override void OnCollapsed() { base.OnCollapsed(); Update(true); }
        void Detach() { if (window != null) window.StateChanged -= StateChanged; window = null; }
        void StateChanged(object sender, EventArgs e) { if (window.WindowState == WindowState.Minimized) Update(false); }
        void Stop() { ++version; if (clip != null) clip.BeginAnimation(FrameworkElement.HeightProperty, null); if (arrow != null) arrow.BeginAnimation(RotateTransform.AngleProperty, null); }
        void Update(bool animate) {
            if (clip == null || content == null) return;
            double from = clip.ActualHeight, angle = arrow == null ? 0 : arrow.Angle; Stop(); int current = version;
            bool show = IsExpanded;
            if (!animate || !IsLoaded || !IsVisible || (window != null && window.WindowState == WindowState.Minimized) || !SystemParameters.ClientAreaAnimation) {
                clip.Height = show ? Double.NaN : 0; clip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (arrow != null) arrow.Angle = show ? 180 : 0;
                return;
            }
            if (show) { clip.Visibility = Visibility.Visible; content.Measure(new Size(Math.Max(0, ActualWidth - 10), Double.PositiveInfinity)); }
            double target = show ? content.DesiredSize.Height : 0;
            Action finish = () => {
                if (version != current) return;
                clip.BeginAnimation(FrameworkElement.HeightProperty, null); clip.Height = show ? Double.NaN : 0;
                clip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (arrow != null) { arrow.BeginAnimation(RotateTransform.AngleProperty, null); arrow.Angle = show ? 180 : 0; }
            };
            clip.Height = target; if (arrow != null) arrow.Angle = show ? 180 : 0;
            var motion = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            motion.Completed += (s,e) => finish(); clip.BeginAnimation(FrameworkElement.HeightProperty, motion, HandoffBehavior.SnapshotAndReplace);
            if (arrow != null) arrow.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, show ? 180 : 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
        public bool HasActiveTransition { get { return (clip != null && clip.HasAnimatedProperties) || (arrow != null && arrow.HasAnimatedProperties); } }
    }
}
