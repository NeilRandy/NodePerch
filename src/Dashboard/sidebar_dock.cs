using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NodePerchApp {
    public sealed class SidebarScrollBar : ScrollBar {
        readonly DispatcherTimer scrollHold=new DispatcherTimer(DispatcherPriority.Background) {
            Interval=TimeSpan.FromMilliseconds(650)
        };
        ScrollViewer viewer;
        Window owner;
        bool shown;

        public SidebarScrollBar(){
            scrollHold.Tick+=(s,e)=>{scrollHold.Stop();UpdateVisibility();};
            Loaded+=(s,e)=>{
                owner=Window.GetWindow(this);
                viewer=TemplatedParent as ScrollViewer;
                if(viewer!=null)viewer.ScrollChanged+=OnScroll;
                UpdateVisibility();
            };
            Unloaded+=(s,e)=>{
                if(viewer!=null)viewer.ScrollChanged-=OnScroll;
                viewer=null;scrollHold.Stop();
                UpdateVisibility();
                owner=null;
            };
            IsVisibleChanged+=(s,e)=>{if(!IsVisible)scrollHold.Stop();UpdateVisibility();};
            IsMouseCaptureWithinChanged+=(s,e)=>UpdateVisibility();
        }

        public override void OnApplyTemplate(){
            base.OnApplyTemplate();
            var track=GetTemplateChild("PART_Track") as Track;
            if(track==null||track.Thumb==null)return;
            // Let the native track map offsets across the full travel of a fixed-length thumb.
            track.ViewportSize=Double.NaN;
            track.Thumb.Height=80;
        }

        protected override void OnMouseEnter(MouseEventArgs e){base.OnMouseEnter(e);UpdateVisibility();}
        protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);UpdateVisibility();}

        void OnScroll(object sender,ScrollChangedEventArgs e){
            if(!IsVisible||e.OriginalSource!=viewer||e.VerticalChange==0)return;
            scrollHold.Stop();scrollHold.Start();
            UpdateVisibility();
        }

        void UpdateVisibility(){
            bool show=viewer!=null&&IsVisible&&(IsMouseOver||IsMouseCaptureWithin||scrollHold.IsEnabled);
            if(shown==show)return;
            shown=show;
            double opacity=show?1:0;
            if(owner==null)Opacity=opacity;
            else UiMotion.For(owner).Animate(this,OpacityProperty,Opacity,opacity,show?170:360);
        }
    }

    public sealed class SidebarIconConverter : IValueConverter {
        static BitmapImage Read(Stream stream) {
            var frame = BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.OnDemand).Frames[0];
            bool wide = frame.PixelWidth >= frame.PixelHeight;
            stream.Position = 0;
            var icon = new BitmapImage();
            icon.BeginInit();
            icon.CacheOption = BitmapCacheOption.OnLoad;
            if (wide) icon.DecodePixelWidth = Math.Min(frame.PixelWidth,72);
            else icon.DecodePixelHeight = Math.Min(frame.PixelHeight,72);
            icon.StreamSource = stream;
            icon.EndInit(); icon.Freeze();
            return icon;
        }
        internal static string Import(string path) {
            using (var input = File.OpenRead(path))
            using (var output = new MemoryStream()) {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(Read(input)));
                encoder.Save(output);
                return System.Convert.ToBase64String(output.ToArray());
            }
        }
        public object Convert(object value,Type targetType,object parameter,CultureInfo culture) {
            var data = value as string;
            if (String.IsNullOrEmpty(data)) return null;
            try {
                using (var stream = new MemoryStream(System.Convert.FromBase64String(data))) return Read(stream);
            } catch (Exception ex) {
                if (ex is FormatException || ex is IOException || ex is ArgumentException || ex is NotSupportedException ||
                    ex is System.Runtime.InteropServices.COMException) return null;
                throw;
            }
        }
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture) { return Binding.DoNothing; }
    }
    // Tiles keep a stationary button as their hit target. Only the artwork moves.
    public sealed class SidebarTile : Border {
        public static readonly DependencyProperty PressedProperty = DependencyProperty.Register("Pressed", typeof(bool),
            typeof(SidebarTile), new PropertyMetadata(false, (d,e) => ((SidebarTile)d).UpdateFace()));
        public bool Pressed { get { return (bool)GetValue(PressedProperty); } set { SetValue(PressedProperty,value); } }
        readonly ScaleTransform zoom = new ScaleTransform();
        readonly TranslateTransform shift = new TranslateTransform();
        SidebarDock dock;
        internal NavigationButton Button { get; private set; }
        bool hot;

        public SidebarTile() {
            var group = new TransformGroup(); group.Children.Add(zoom); group.Children.Add(shift);
            RenderTransform = group; RenderTransformOrigin = new Point(.5,.5);
            Loaded += (s,e) => {
                Button = Ancestor<NavigationButton>(this); dock = Ancestor<SidebarDock>(this);
                if (dock != null && Button != null) dock.Register(this);
            };
            Unloaded += (s,e) => { if (dock != null) dock.Remove(this); dock = null; Button = null; SetHot(false); };
        }
        static T Ancestor<T>(DependencyObject node) where T:DependencyObject {
            while (node != null && !(node is T)) node = VisualTreeHelper.GetParent(node);
            return (T)node;
        }
        internal void SetHot(bool value) {
            if (hot == value) return;
            hot = value; UpdateFace();
        }
        void UpdateFace() {
            bool move = SystemParameters.ClientAreaAnimation;
            bool animate = move && IsLoaded && IsVisible;
            double scale = move && hot ? 1.12 : 1;
            int ms = Pressed ? 80 : 155;
            PointerMotion.Tween(zoom,ScaleTransform.ScaleXProperty,scale - (move && Pressed ? .09 : 0),ms,animate);
            PointerMotion.Tween(zoom,ScaleTransform.ScaleYProperty,scale - (move && Pressed ? .16 : 0),ms,animate);
            PointerMotion.Tween(shift,TranslateTransform.YProperty,move && Pressed ? 2.5 : 0,ms,animate);
        }
    }

    public sealed class SidebarDock : Grid {
        public static readonly DependencyProperty LitProperty = DependencyProperty.RegisterAttached("Lit",typeof(bool),typeof(SidebarDock),
            new PropertyMetadata(false,(d,e) => {
                var face = (FrameworkElement)d;
                var owner = Window.GetWindow(face);
                bool lit = (bool)e.NewValue;
                if (owner == null || !face.IsLoaded) face.Opacity = lit ? 1 : 0;
                else {
                    // Give a resting icon a visible first frame; reversals keep their current brightness.
                    double from = lit && face.Opacity == 0 ? .10 : face.Opacity;
                    UiMotion.For(owner).Animate(face,OpacityProperty,from,lit ? 1 : 0,lit ? 220 : 180);
                }
            }));
        public static bool GetLit(DependencyObject element) { return (bool)element.GetValue(LitProperty); }
        public static void SetLit(DependencyObject element,bool value) { element.SetValue(LitProperty,value); }
        readonly HashSet<SidebarTile> tiles = new HashSet<SidebarTile>();
        Border label;
        NavigationButton anchor;
        Window window;
        bool pointerInput;
        Point? lastMouse;
        DispatcherOperation refresh;
        bool reordering;
        internal void Reordering(bool value) {
            reordering=value;
            if(value)Reset();else QueueRefresh();
        }

        public SidebarDock() {
            Loaded += (s,e) => {
                window = Window.GetWindow(this);
                label = Ui.Find<Border>(window,"SidebarHostLabel");
                window.Deactivated += Deactivate;
                QueueRefresh();
            };
            Unloaded += (s,e) => { if (window != null) window.Deactivated -= Deactivate; Reset(); window = null; label = null; };
            MouseMove += (s,e) => TrackPointer(e.GetPosition(this));
            MouseLeave += (s,e) => TrackPointer(null);
            IsKeyboardFocusWithinChanged += (s,e) => QueueRefresh();
            AddHandler(Keyboard.GotKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((s,e) => { pointerInput = false; QueueRefresh(); }),true);
            PreviewKeyDown += (s,e) => { pointerInput = false; QueueRefresh(); };
            SizeChanged += (s,e) => Refresh();
            IsVisibleChanged += (s,e) => { if (!IsVisible) Reset(); };
            AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e) => Refresh()));
        }
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) {
            base.OnPropertyChanged(e);
            if (e.Property == UiFocus.KeyboardNavigationProperty && label != null) { pointerInput = false; QueueRefresh(); }
            if (e.Property == SidebarReveal.RailWidthProperty && (double)e.NewValue == 68 && label != null) QueueRefresh();
        }
        void QueueRefresh() {
            if (refresh != null || label == null) return;
            refresh = Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(() => { refresh = null; Refresh(); }));
        }
        internal void TrackPointer(Point? position) {
            if (position.HasValue && lastMouse != position) pointerInput = true;
            lastMouse = position; Refresh();
        }
        void Deactivate(object sender, EventArgs e) { lastMouse = null; Reset(); }
        internal void Register(SidebarTile tile) { tiles.Add(tile); QueueRefresh(); }
        internal void Remove(SidebarTile tile) {
            tiles.Remove(tile);
            if (anchor == tile.Button) ShowLabel(null);
        }
        void Reset() { foreach (var tile in tiles) tile.SetHot(false); ShowLabel(null); }
        void Refresh() {
            if(reordering)return;
            if (label == null || !IsVisible) {
                Reset();
                return;
            }
            bool keyboard = (!pointerInput || !lastMouse.HasValue) && UiFocus.GetKeyboardNavigation(this) && IsKeyboardFocusWithin;
            NavigationButton hot = null;
            bool overStatus = false;
            if (keyboard) {
                foreach (var tile in tiles) {
                    var button = tile.Button;
                    var item = button.TemplatedParent as ListBoxItem;
                    if (item != null ? item.IsKeyboardFocused : button.IsKeyboardFocused) { hot = button; break; }
                }
            } else if (lastMouse.HasValue) {
                var hit = InputHitTest(lastMouse.Value) as Visual;
                while (hit != null && hit != this && !(hit is NavigationButton)) {
                    var element = hit as FrameworkElement;
                    if (element != null && element.Name == "HostStatusBadge") overStatus = true;
                    hit = VisualTreeHelper.GetParent(hit) as Visual;
                }
                hot = hit as NavigationButton;
            }
            foreach (var tile in tiles) tile.SetHot(tile.Button==hot);
            ShowLabel(!overStatus&&SidebarReveal.GetRailWidth(this)<=68.01?hot:null);
        }
        void ShowLabel(NavigationButton button) {
            if (label == null) return;
            if (button == null) { label.Visibility = Visibility.Collapsed; label.DataContext = null; anchor = null; return; }
            var canvas = (Canvas)label.Parent;
            var right = button.TranslatePoint(new Point(button.ActualWidth,button.ActualHeight / 2),canvas);
            Canvas.SetLeft(label,right.X + 13);
            Canvas.SetTop(label,right.Y - label.Height / 2);
            if (anchor == button) return;
            anchor = button;
            label.DataContext = button;
            label.Visibility = Visibility.Visible;
            UiMotion.For(window).Animate(label,OpacityProperty,0,1,125);
        }
    }
}
