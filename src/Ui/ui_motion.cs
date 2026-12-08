using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NodePerchApp {
    public sealed class NavigationButton : Button {
        protected override void OnClick() {
            var item = TemplatedParent as Control;
            if (item is ListBoxItem || item is TabItem) {
                item.Focus();
                item.SetCurrentValue(System.Windows.Controls.Primitives.Selector.IsSelectedProperty, true);
            }
            base.OnClick();
        }
    }

    public enum PointerFeedback { Idle, Hover, Pressed }

    public sealed class OverviewCardFace : Border {
        public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
            "State", typeof(PointerFeedback), typeof(OverviewCardFace),
            new PropertyMetadata(PointerFeedback.Idle, (d,e) => ((OverviewCardFace)d).UpdateLift()));
        public PointerFeedback State {
            get { return (PointerFeedback)GetValue(StateProperty); }
            set { SetValue(StateProperty, value); }
        }

        readonly TranslateTransform lift = new TranslateTransform();
        SpringRun motion;

        public OverviewCardFace() {
            RenderTransform = lift;
            IsVisibleChanged += (s,e) => UpdateLift();
        }

        void UpdateLift() {
            double from = lift.Y, velocity = motion == null ? 0 : motion.Speed;
            if (motion != null) { motion.Stop(); motion = null; }
            bool animate = IsVisible && IsLoaded && SystemParameters.ClientAreaAnimation;
            bool pressed = State == PointerFeedback.Pressed;
            double to = SystemParameters.ClientAreaAnimation && State == PointerFeedback.Hover ? -5 : 0;
            if (!animate || (Math.Abs(from-to)<.001 && Math.Abs(velocity)<.01)) { lift.Y = to; return; }

            var run = new SpringRun(lift, TranslateTransform.YProperty, from, to, velocity,
                pressed ? 95 : 270, pressed ? 1 : .62, pressed ? 75 : 34);
            motion = run;
            run.Clock.Completed += (s,e) => {
                if (motion == run) { run.Stop(); motion = null; }
            };
        }
    }

    public static class PointerMotion {
        public static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
            "State", typeof(PointerFeedback), typeof(PointerMotion), new PropertyMetadata(PointerFeedback.Idle, Changed));
        public static PointerFeedback GetState(DependencyObject obj) { return (PointerFeedback)obj.GetValue(StateProperty); }
        public static void SetState(DependencyObject obj, PointerFeedback value) { obj.SetValue(StateProperty, value); }

        // Labels and toolbar glyphs move without changing their hit area.
        static void Changed(DependencyObject obj, DependencyPropertyChangedEventArgs e) {
            var element = (FrameworkElement)obj;
            var state = (PointerFeedback)e.NewValue;
            bool hover = state == PointerFeedback.Hover, pressed = state == PointerFeedback.Pressed;
            int duration = pressed ? 75 : 145;
            var group = element.RenderTransform as TransformGroup;
            if (group == null || group.IsFrozen) {
                group = new TransformGroup();
                group.Children.Add(new ScaleTransform());
                group.Children.Add(new TranslateTransform());
                element.RenderTransform = group;
            }
            bool glyph = element is ContentPresenter;
            bool move = SystemParameters.ClientAreaAnimation;
            double y = move ? (hover ? (glyph ? -1.25 : -1.55) : pressed ? .7 : 0) : 0;
            double scale = move && glyph ? (hover ? 1.10 : pressed ? .97 : 1) : 1;
            var zoom = group.Children[0];
            var offset = group.Children[1];
            bool animate = move && element.IsLoaded && element.IsVisible;
            Tween(offset, TranslateTransform.YProperty, y, duration, animate);
            Tween(zoom, ScaleTransform.ScaleXProperty, scale, duration, animate);
            Tween(zoom, ScaleTransform.ScaleYProperty, scale, duration, animate);
        }

        internal static void Tween(Animatable target, DependencyProperty property, double to, int duration, bool animate) {
            double from = (double)target.GetValue(property);
            target.SetValue(property, to);
            target.BeginAnimation(property, animate ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration)) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            } : null);
        }
    }

    // Analytic damped spring on WPF's animation clock. No permanent rendering handler.
    public sealed class SpringAnimation : DoubleAnimationBase {
        public static readonly DependencyProperty FromProperty=DependencyProperty.Register("From",typeof(double),typeof(SpringAnimation),new PropertyMetadata(0.0));
        public static readonly DependencyProperty ToProperty=DependencyProperty.Register("To",typeof(double),typeof(SpringAnimation),new PropertyMetadata(0.0));
        public static readonly DependencyProperty VelocityProperty=DependencyProperty.Register("Velocity",typeof(double),typeof(SpringAnimation),new PropertyMetadata(0.0));
        public static readonly DependencyProperty FrequencyProperty=DependencyProperty.Register("Frequency",typeof(double),typeof(SpringAnimation),new PropertyMetadata(36.0));
        public static readonly DependencyProperty DampingProperty=DependencyProperty.Register("Damping",typeof(double),typeof(SpringAnimation),new PropertyMetadata(1.0));
        public double From{get{return (double)GetValue(FromProperty);}set{SetValue(FromProperty,value);}}
        public double To{get{return (double)GetValue(ToProperty);}set{SetValue(ToProperty,value);}}
        public double Velocity{get{return (double)GetValue(VelocityProperty);}set{SetValue(VelocityProperty,value);}}
        public double Frequency{get{return (double)GetValue(FrequencyProperty);}set{SetValue(FrequencyProperty,value);}}
        public double Damping{get{return (double)GetValue(DampingProperty);}set{SetValue(DampingProperty,value);}}
        protected override Freezable CreateInstanceCore(){return new SpringAnimation();}
        internal static double Critical(double from,double to,double speed,double frequency,double seconds,out double velocity){
            double x=from-to,b=speed+frequency*x,decay=Math.Exp(-frequency*seconds);
            velocity=decay*(b-frequency*(x+b*seconds));
            return to+decay*(x+b*seconds);
        }
        public double Sample(double seconds,out double velocity){
            double w=Frequency,z=Damping,t=Math.Max(0,seconds);
            if(z==1)return Critical(From,To,Velocity,w,t,out velocity);
            double x=From-To,e=Math.Exp(-z*w*t);
            if(z>1){double b=Velocity+w*x;velocity=e*(b-w*(x+b*t));return To+e*(x+b*t);}
            double d=w*Math.Sqrt(1-z*z),b2=(Velocity+z*w*x)/d,c=Math.Cos(d*t),s=Math.Sin(d*t),q=x*c+b2*s;
            velocity=e*(-z*w*q+d*(-x*s+b2*c));return To+e*q;
        }
        protected override double GetCurrentValueCore(double origin,double destination,AnimationClock clock){double v;return Sample(clock.CurrentTime.GetValueOrDefault().TotalSeconds,out v);}
    }
    internal sealed class SpringRun {
        readonly Animatable target;readonly DependencyProperty property;readonly SpringAnimation animation;
        public readonly AnimationClock Clock;
        public SpringRun(Animatable target,DependencyProperty property,double from,double to,double velocity,int ms,double damping,double frequency){
            this.target=target;this.property=property;
            animation=new SpringAnimation{From=from,To=to,Velocity=velocity,Damping=damping,Frequency=frequency,Duration=TimeSpan.FromMilliseconds(ms),FillBehavior=FillBehavior.Stop};
            Clock=animation.CreateClock();target.SetValue(property,from);target.ApplyAnimationClock(property,Clock,HandoffBehavior.SnapshotAndReplace);
        }
        public double Speed{get{double v;if(Clock.CurrentState!=ClockState.Active)return 0;animation.Sample(Clock.CurrentTime.GetValueOrDefault().TotalSeconds,out v);return v;}}
        public void Stop(){target.SetValue(property,animation.To);target.ApplyAnimationClock(property,null);}
    }
    internal sealed class FlyoutMotion {
        readonly Window window;
        readonly ContentControl host;
        readonly TranslateTransform move = new TranslateTransform();
        AnimationClock fade;
        public bool IsOpen { get; private set; }

        public FlyoutMotion(Window window, ContentControl host) {
            this.window = window;
            this.host = host;
            host.RenderTransform = move;
        }

        public void Show(FrameworkElement content) {
            bool same = ReferenceEquals(host.Content, content);
            if (IsOpen && same) return;
            double opacity = same && host.IsVisible ? host.Opacity : 0;
            host.Content = content;
            host.Visibility = Visibility.Visible;
            host.IsHitTestVisible = true;
            IsOpen = true;
            Animate(opacity, 1, 160);
        }

        public void Hide(bool immediate) {
            if (!IsOpen && !immediate) return;
            double opacity = host.Opacity;
            IsOpen = false;
            host.IsHitTestVisible = false;
            if (immediate) Settle();
            else Animate(opacity, 0, 100);
        }

        void Animate(double from, double to, int ms) {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized || !SystemParameters.ClientAreaAnimation || Math.Abs(from-to)<0.001) {
                Settle(); return;
            }
            var duration = TimeSpan.FromMilliseconds(ms * Math.Abs(to-from));
            var ease = new QuadraticEase { EasingMode = IsOpen ? EasingMode.EaseOut : EasingMode.EaseIn };
            host.Opacity = from;
            move.Y = -6 * (1-from);
            var clock = new DoubleAnimation(from, to, duration) { EasingFunction = ease }.CreateClock();
            fade = clock;
            clock.Completed += (s,e) => { if (fade == clock) Settle(); };
            host.ApplyAnimationClock(UIElement.OpacityProperty, clock);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6*(1-from), -6*(1-to), duration) { EasingFunction = ease });
        }

        void Settle() {
            fade = null;
            host.Opacity = IsOpen ? 1 : 0;
            move.Y = 0;
            host.BeginAnimation(UIElement.OpacityProperty,null);
            move.BeginAnimation(TranslateTransform.YProperty,null);
            if (!IsOpen) host.Visibility = Visibility.Collapsed;
        }
    }

    internal sealed class PageTransition {
        readonly Window window;
        readonly Grid live, ink, layers;
        DispatcherOperation handoff;
        Action pending;
        Image current;
        BitmapSource preparedBody;
        Size preparedSize;
        object preparedTheme;
        bool usePrepared;
        int direction;
        AnimationClock outgoingFade, outgoingMove, incomingFade, incomingMove;
        readonly TranslateTransform liveMove=new TranslateTransform();

        public PageTransition(Window window) {
            this.window = window;
            live = Ui.Find<Grid>(window,"PagePresentation");
            ink = Ui.Find<Grid>(window,"PageInk");
            layers = Ui.Find<Grid>(window,"PageDepartures");
            live.RenderTransform=liveMove;
        }

        bool CanAnimate() {
            return live.IsVisible && live.ActualWidth>0 && live.ActualHeight>0 &&
                window.WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation;
        }

        static DoubleAnimation Tween(double from,double to,int ms,int delay=0) {
            return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)) {
                BeginTime=TimeSpan.FromMilliseconds(delay),
                EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseInOut }
            };
        }

        static BitmapSource Capture(FrameworkElement element,Action<DrawingContext> draw) {
            var size = element.RenderSize;
            // Limit the two temporary page surfaces on high-DPI and maximized windows.
            double scale = Math.Min(VisualTreeHelper.GetDpi(element).DpiScaleX,Math.Sqrt(600000/(size.Width*size.Height)));
            int width=Math.Max(1,(int)Math.Ceiling(size.Width*scale)), height=Math.Max(1,(int)Math.Ceiling(size.Height*scale));
            var bitmap = new RenderTargetBitmap(width,height,96*scale,96*scale,PixelFormats.Pbgra32);
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen()) draw(dc);
            bitmap.Render(drawing); bitmap.Freeze();
            return bitmap;
        }

        static void Paint(DrawingContext dc,FrameworkElement element,Point at) {
            var bounds=new Rect(element.RenderSize);
            if(!element.IsVisible || bounds.Width==0 || bounds.Height==0)return;
            dc.DrawRectangle(new VisualBrush(element) { ViewboxUnits=BrushMappingMode.Absolute, Viewbox=bounds },null,new Rect(at,bounds.Size));
        }

        public bool IsNavigating { get { return pending!=null || current!=null || incomingFade!=null; } }

        public void PrepareBody(Grid body) {
            if(!CanAnimate() || pending!=null || body.ActualWidth<=0 || body.ActualHeight<=0)return;
            preparedSize=body.RenderSize;
            preparedTheme=window.Resources["DashboardEffectiveTheme"];
            preparedBody=Capture(body,dc=>Paint(dc,body,new Point()));
        }

        public void UsePreparedBody(bool valid) {
            usePrepared=valid && preparedBody!=null && Equals(preparedTheme,window.Resources["DashboardEffectiveTheme"]);
            if(!usePrepared)preparedBody=null;
        }

        Image CapturePage(bool incoming=false) {
            var body=Ui.Find<Grid>(window,"DataArea");
            ImageSource source;
            if(incoming && usePrepared && body.IsVisible && body.RenderSize==preparedSize) {
                var sheet=new DrawingGroup();
                using(var dc=sheet.Open()) {
                    dc.DrawRectangle(Brushes.Transparent,null,new Rect(ink.RenderSize));
                    foreach(string name in new[]{"PageHeading","NoticeBox"}) {
                        var part=Ui.Find<FrameworkElement>(window,name);
                        if(!part.IsVisible || part.ActualWidth<=0 || part.ActualHeight<=0)continue;
                        var pixels=Capture(part,context=>Paint(context,part,new Point()));
                        dc.DrawImage(pixels,new Rect(part.TranslatePoint(new Point(),ink),part.RenderSize));
                    }
                    dc.PushOpacity(body.Opacity);
                    dc.DrawImage(preparedBody,new Rect(body.TranslatePoint(new Point(),ink),body.RenderSize));
                    dc.Pop();
                }
                sheet.Freeze();
                source=new DrawingImage(sheet);
            } else source=Capture(ink,dc=>Paint(dc,ink,new Point()));
            if(incoming){preparedBody=null;usePrepared=false;}
            return new Image { Source=source, Stretch=Stretch.Fill, RenderTransform=new TranslateTransform() };
        }

        public void Request(HostTarget displayed,HostTarget target,int order,Action display) {
            bool changing=!ReferenceEquals(displayed,target), wasPending=pending!=null;
            pending=changing?display:null;
            if (!CanAnimate()) { Finish(); return; }
            if (!changing) {
                if (wasPending) {
                    StopHandoff();
                    var carrier=(FrameworkElement)current??live;
                    var y=((TranslateTransform)carrier.RenderTransform).Y;
                    Enter(Tween(carrier.Opacity,1,160).CreateClock(),Tween(y,0,160).CreateClock());
                }
                return;
            }
            if (wasPending && direction==order) return;
            StopHandoff();
            direction=order;
            var surface=(FrameworkElement)current??live;
            var move=(TranslateTransform)surface.RenderTransform;
            var sequence=new ParallelTimeline();
            sequence.Children.Add(Tween(surface.Opacity,0,195));
            sequence.Children.Add(Tween(move.Y,-8*order,195));
            sequence.Children.Add(Tween(0,1,260,40));
            sequence.Children.Add(Tween(16*order,0,260,40));
            var clocks=sequence.CreateClock().Children;
            outgoingFade=(AnimationClock)clocks[0];
            outgoingMove=(AnimationClock)clocks[1];
            incomingFade=(AnimationClock)clocks[2]; incomingMove=(AnimationClock)clocks[3];
            surface.ApplyAnimationClock(UIElement.OpacityProperty,outgoingFade);
            move.ApplyAnimationClock(TranslateTransform.YProperty,outgoingMove);
            CompositionTarget.Rendering+=OnRendering;
        }

        void OnRendering(object sender,EventArgs e) {
            if (incomingFade.CurrentState==ClockState.Stopped) return;
            CompositionTarget.Rendering-=OnRendering;
            // Let WPF submit the outgoing frame before rebinding the detail controls.
            handoff=live.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(Commit));
        }

        void StopHandoff() {
            CompositionTarget.Rendering-=OnRendering;
            if (handoff!=null) handoff.Abort();
            handoff=null;
        }

        void Commit() {
            handoff=null;
            var display=pending;
            pending=null;
            if (display==null) return;
            if (!CanAnimate()) { Cancel(); display(); return; }
            var old=current;
            if(old==null) {
                old=CapturePage();
                old.ApplyAnimationClock(UIElement.OpacityProperty,outgoingFade);
                ((TranslateTransform)old.RenderTransform).ApplyAnimationClock(TranslateTransform.YProperty,outgoingMove);
                layers.Children.Add(old);
                live.Opacity=0;
                live.ApplyAnimationClock(UIElement.OpacityProperty,null);
                liveMove.ApplyAnimationClock(TranslateTransform.YProperty,null);
            }
            if(outgoingFade.CurrentState==ClockState.Filling) layers.Children.Remove(old);
            else outgoingFade.Completed+=(s,e)=>layers.Children.Remove(old);
            display();
            if(incomingFade.CurrentState==ClockState.Filling) { ClearLayers(); return; }
            current=null;
            if(usePrepared) {
                ink.UpdateLayout();
                current=CapturePage(true);
                layers.Children.Add(current);
            } else live.Opacity=1;
            Enter(incomingFade,incomingMove);
        }

        void Enter(AnimationClock opacity,AnimationClock offset) {
            incomingFade=opacity;
            opacity.Completed+=(s,e)=>{ if(incomingFade==opacity && pending==null) ClearLayers(); };
            var surface=(FrameworkElement)current??live;
            surface.ApplyAnimationClock(UIElement.OpacityProperty,opacity);
            ((TranslateTransform)surface.RenderTransform).ApplyAnimationClock(TranslateTransform.YProperty,offset);
        }

        void ClearLayers() {
            current=null;
            outgoingFade=outgoingMove=incomingFade=incomingMove=null;
            layers.Children.Clear();
            live.ApplyAnimationClock(UIElement.OpacityProperty,null);
            liveMove.ApplyAnimationClock(TranslateTransform.YProperty,null);
            live.Opacity=1;
        }

        public void Finish() {
            var display=pending;
            Cancel();
            if(display!=null)display();
        }

        public void Cancel() {
            pending=null;
            preparedBody=null;usePrepared=false;
            StopHandoff();
            ClearLayers();
        }
    }

    // Short, interruptible feedback. No polling, sampling or transport work lives here.
    public sealed class UiMotion {
        sealed class Transition {public Transform Original;public TranslateTransform Move;public SpringRun X,Y;}
        sealed class PressTransition {public Transform Original;public Point Origin;public ScaleTransform Scale;public SpringRun X,Y;}
        sealed class PropertyTransition {public double Target;public AnimationClock Clock;public SpringAnimation Spring;}
        static readonly ConditionalWeakTable<Window,UiMotion> scopes=new ConditionalWeakTable<Window,UiMotion>();
        readonly Window window;readonly Dictionary<FrameworkElement,Transition> active=new Dictionary<FrameworkElement,Transition>();
        readonly Dictionary<Tuple<FrameworkElement,DependencyProperty>,PropertyTransition> properties=new Dictionary<Tuple<FrameworkElement,DependencyProperty>,PropertyTransition>();
        readonly Dictionary<FrameworkElement,PressTransition> presses=new Dictionary<FrameworkElement,PressTransition>();
        bool closed;
        public static readonly DependencyProperty HighlightedProperty = DependencyProperty.RegisterAttached(
            "Highlighted", typeof(bool), typeof(UiMotion), new PropertyMetadata(false, HighlightChanged));
        public static bool GetHighlighted(DependencyObject obj){return (bool)obj.GetValue(HighlightedProperty);}
        public static void SetHighlighted(DependencyObject obj,bool value){obj.SetValue(HighlightedProperty,value);}
        static void HighlightChanged(DependencyObject obj, DependencyPropertyChangedEventArgs e) {
            var element = (FrameworkElement)obj;
            var owner = Window.GetWindow(element);
            double to = (bool)e.NewValue ? 1 : 0;
            if (owner == null || !element.IsLoaded) element.Opacity = to;
            else For(owner).Animate(element, UIElement.OpacityProperty, element.Opacity, to, 210);
        }
        public static readonly DependencyProperty PressedProperty=DependencyProperty.RegisterAttached("Pressed",typeof(bool),typeof(UiMotion),new PropertyMetadata(false,PressedChanged));
        public static bool GetPressed(DependencyObject obj){return (bool)obj.GetValue(PressedProperty);}
        public static void SetPressed(DependencyObject obj,bool value){obj.SetValue(PressedProperty,value);}
        static void PressedChanged(DependencyObject obj,DependencyPropertyChangedEventArgs e){var element=obj as FrameworkElement;var owner=element==null?null:Window.GetWindow(element);if(owner!=null)For(owner).Press(element,(bool)e.NewValue);}
        UiMotion(Window window){
            this.window=window;
            window.IsVisibleChanged+=Visibility;window.StateChanged+=State;window.SizeChanged+=SizeChanged;window.Closed+=Closed;
        }
        public static UiMotion For(Window window){return scopes.GetValue(window,w=>new UiMotion(w));}
        public int ActiveCount {get{return active.Count+properties.Count+presses.Count;}}
        bool Allowed(FrameworkElement element){return !closed&&window.IsVisible&&window.WindowState!=WindowState.Minimized&&element.IsVisible&&SystemParameters.ClientAreaAnimation;}
        internal void MessageArrival(FrameworkElement bubble, bool mine) {
            if (!Allowed(bubble)) return;
            int duration = mine ? 270 : 220;
            Move(bubble, mine ? 0 : -16, mine ? 13 : 0, 0, 0, duration, new Point(), mine ? .68 : 1);
            Animate(bubble, UIElement.OpacityProperty, 0, 1, duration);
        }
        public void Reveal(FrameworkElement element){Transition current;Move(element,active.TryGetValue(element,out current)?current.Move.X:0,current==null?3:current.Move.Y,0,0,160);}
        public Point Velocity(FrameworkElement element){Transition t;return active.TryGetValue(element,out t)?new Point(t.X==null?0:t.X.Speed,t.Y==null?0:t.Y.Speed):new Point();}
        public void Relocate(FrameworkElement element,Point offset){Relocate(element,offset,Velocity(element));}
        public void Relocate(FrameworkElement element,Point offset,Point velocity){Move(element,offset.X,offset.Y,0,0,300,velocity);}
        void Press(FrameworkElement element,bool down){
            PressTransition old;presses.TryGetValue(element,out old);double from=old==null?1:old.Scale.ScaleX,velocity=old==null?0:old.X.Speed;
            StopPress(element);if(!Allowed(element))return;
            var t=new PressTransition{Original=element.RenderTransform,Origin=element.RenderTransformOrigin,Scale=new ScaleTransform()};
            var group=new TransformGroup();group.Children.Add(t.Original);group.Children.Add(t.Scale);element.RenderTransformOrigin=new Point(.5,.5);element.RenderTransform=group;presses[element]=t;element.Unloaded+=PressUnloaded;
            double to=down?(element.ActualHeight>120?.996:element.ActualWidth<=48?.94:.975):1;
            t.X=new SpringRun(t.Scale,ScaleTransform.ScaleXProperty,from,to,velocity,down?130:260,down?1:.72,down?65:36);
            t.Y=new SpringRun(t.Scale,ScaleTransform.ScaleYProperty,from,to,velocity,down?130:260,down?1:.72,down?65:36);
            t.Y.Clock.Completed+=(s,e)=>{PressTransition current;if(presses.TryGetValue(element,out current)&&ReferenceEquals(t,current)){if(down){t.X.Stop();t.Y.Stop();}else StopPress(element);}};
        }
        void StopPress(FrameworkElement element){PressTransition t;if(!presses.TryGetValue(element,out t))return;presses.Remove(element);element.Unloaded-=PressUnloaded;t.X.Stop();t.Y.Stop();element.RenderTransform=t.Original;element.RenderTransformOrigin=t.Origin;}
        void PressUnloaded(object sender,RoutedEventArgs e){StopPress((FrameworkElement)sender);}
        void Move(FrameworkElement element,double x,double y,double toX,double toY,int milliseconds,Point velocity=new Point(),double damping=1){
            Stop(element);
            if(!Allowed(element))return;
            var transition=new Transition{Original=element.RenderTransform,Move=new TranslateTransform()};
            var transforms=new TransformGroup();transforms.Children.Add(transition.Original);transforms.Children.Add(transition.Move);
            element.RenderTransform=transforms;active.Add(element,transition);element.Unloaded+=Unloaded;
            transition.Move.X=x;transition.Move.Y=y;
            transition.X=new SpringRun(transition.Move,TranslateTransform.XProperty,x,toX,velocity.X,milliseconds,1,36);
            transition.Y=new SpringRun(transition.Move,TranslateTransform.YProperty,y,toY,velocity.Y,milliseconds,damping,36);
            transition.Y.Clock.Completed+=(s,e)=>{Transition current;if(active.TryGetValue(element,out current)&&ReferenceEquals(current,transition))Stop(element);};
        }
        static DoubleAnimation Animation(double from,double to,int ms){return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};}
        public void Fade(FrameworkElement element){var key=Tuple.Create(element,UIElement.OpacityProperty);PropertyTransition previous;double target=properties.TryGetValue(key,out previous)?previous.Target:(double)element.GetAnimationBaseValue(UIElement.OpacityProperty);Animate(element,UIElement.OpacityProperty,previous!=null?element.Opacity:target*.75,target,150);}
        public void Animate(FrameworkElement element,DependencyProperty property,double from,double to,int ms){
            var key=Tuple.Create(element,property);PropertyTransition old;double velocity=0;
            if(properties.TryGetValue(key,out old)&&old.Spring!=null&&old.Clock.CurrentState==ClockState.Active)old.Spring.Sample(old.Clock.CurrentTime.GetValueOrDefault().TotalSeconds,out velocity);
            StopProperty(key);element.SetValue(property,to);if(!Allowed(element))return;
            var transition=new PropertyTransition{Target=to};DoubleAnimationBase animation;
            if(property==FrameworkElement.WidthProperty){transition.Spring=new SpringAnimation{From=from,To=to,Velocity=velocity,Duration=TimeSpan.FromMilliseconds(ms),Frequency=36,Damping=1,FillBehavior=FillBehavior.Stop};animation=transition.Spring;}
            else animation=Animation(from,to,ms);
            element.SetValue(property,from);transition.Clock=animation.CreateClock();properties[key]=transition;element.Unloaded-=PropertyUnloaded;element.Unloaded+=PropertyUnloaded;
            transition.Clock.Completed+=(s,e)=>{PropertyTransition current;if(properties.TryGetValue(key,out current)&&ReferenceEquals(current,transition))StopProperty(key);};
            element.ApplyAnimationClock(property,transition.Clock,HandoffBehavior.SnapshotAndReplace);
        }
        void StopProperty(Tuple<FrameworkElement,DependencyProperty> key){PropertyTransition transition;if(!properties.TryGetValue(key,out transition))return;properties.Remove(key);key.Item1.SetValue(key.Item2,transition.Target);key.Item1.BeginAnimation(key.Item2,null);if(!properties.Keys.Any(k=>ReferenceEquals(k.Item1,key.Item1)))key.Item1.Unloaded-=PropertyUnloaded;}
        void PropertyUnloaded(object sender,RoutedEventArgs e){foreach(var key in properties.Keys.Where(k=>ReferenceEquals(k.Item1,sender)).ToArray())StopProperty(key);}
        void Unloaded(object sender,RoutedEventArgs e){Stop((FrameworkElement)sender);}
        public void Stop(FrameworkElement element){Transition transition;if(!active.TryGetValue(element,out transition))return;
            active.Remove(element);element.Unloaded-=Unloaded;transition.Move.BeginAnimation(TranslateTransform.XProperty,null);transition.Move.BeginAnimation(TranslateTransform.YProperty,null);element.RenderTransform=transition.Original;
        }
        public void StopAll(){foreach(var element in active.Keys.ToArray())Stop(element);foreach(var key in properties.Keys.ToArray())StopProperty(key);foreach(var element in presses.Keys.ToArray())StopPress(element);}
        void Visibility(object sender,DependencyPropertyChangedEventArgs e){if(!window.IsVisible)StopAll();}
        void State(object sender,EventArgs e){if(window.WindowState==WindowState.Minimized)StopAll();}
        void SizeChanged(object sender,SizeChangedEventArgs e){StopAll();}
        void Closed(object sender,EventArgs e){closed=true;StopAll();window.IsVisibleChanged-=Visibility;window.StateChanged-=State;window.SizeChanged-=SizeChanged;window.Closed-=Closed;scopes.Remove(window);}
    }
}
