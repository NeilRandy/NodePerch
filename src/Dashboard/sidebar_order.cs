using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NodePerchApp {
    public sealed class SidebarOrder {
        public static readonly DependencyProperty LiftedProperty=DependencyProperty.RegisterAttached("Lifted",typeof(bool),typeof(SidebarOrder),new PropertyMetadata(false));
        public static bool GetLifted(DependencyObject d){return (bool)d.GetValue(LiftedProperty);}
        public static void SetLifted(DependencyObject d,bool value){d.SetValue(LiftedProperty,value);}

        sealed class Slide {
            public readonly TranslateTransform Shift=new TranslateTransform();
            public ListBoxItem Row;
            public double Goal,Speed;
            public bool Landing;
            public void Clear(){
                Row.ClearValue(UIElement.RenderTransformProperty);
                Row.ClearValue(Panel.ZIndexProperty);
                Row.ClearValue(LiftedProperty);
            }
        }
        readonly ListBox list;
        readonly IList<HostTarget> targets;
        readonly Func<HostTarget,int,bool> move;
        readonly Func<bool> canMove;
        readonly Dictionary<HostTarget,Slide> slides=new Dictionary<HostTarget,Slide>();
        readonly List<HostTarget> finished=new List<HostTarget>();
        readonly Stopwatch clock=new Stopwatch();
        ListBoxItem pressed;
        Panel panel;
        SidebarDock dock;
        ScrollViewer scroll;
        HostTarget held;
        int source,slot;
        Point down,pointer;
        double step,initialOffset,initialScroll,previousTime;
        bool dragging,rendering;

        internal SidebarOrder(Window window,ListBox list,IList<HostTarget> targets,Func<HostTarget,int,bool> move,Func<bool> canMove){
            this.list=list;this.targets=targets;this.move=move;this.canMove=canMove;
            list.PreviewMouseLeftButtonDown+=Down;
            list.PreviewMouseMove+=MovePointer;
            list.PreviewMouseLeftButtonUp+=Up;
            list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{if(dragging&&e.VerticalChange!=0)Aim();}));
            list.LostMouseCapture+=(s,e)=>{if(dragging&&e.OriginalSource==list&&!list.IsMouseCaptured)Finish(false);};
            window.PreviewKeyDown+=KeyDown;
            window.Deactivated+=(s,e)=>Reset();
            list.IsVisibleChanged+=(s,e)=>{if(!list.IsVisible)Reset();};
            ((INotifyCollectionChanged)list.Items).CollectionChanged+=(s,e)=>{if(pressed!=null)Reset();};
        }
        static T Parent<T>(DependencyObject d) where T:DependencyObject {
            while(d!=null&&!(d is T))d=VisualTreeHelper.GetParent(d);
            return (T)d;
        }
        void Down(object sender,MouseButtonEventArgs e){
            if(!canMove()||targets.Count<2)return;
            var row=ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) as ListBoxItem;
            var target=row==null?null:row.Content as HostTarget;
            if(target==null)return;
            pressed=row;held=target;
            panel=Parent<Panel>(VisualTreeHelper.GetParent(pressed));
            scroll=Parent<ScrollViewer>(panel);dock=Parent<SidebarDock>(list);
            down=pointer=e.GetPosition(list);
            initialScroll=scroll.VerticalOffset;
            Slide slide;initialOffset=slides.TryGetValue(held,out slide)?slide.Shift.Y:0;
            step=pressed.ActualHeight+pressed.Margin.Top+pressed.Margin.Bottom;
            slot=source=targets.IndexOf(held);
            // The row's normal button owns a click until the vertical threshold is crossed.
        }
        void MovePointer(object sender,MouseEventArgs e){
            if(pressed==null)return;
            if(e.LeftButton!=MouseButtonState.Pressed){Finish(false);return;}
            pointer=e.GetPosition(list);
            if(!dragging){
                if(Math.Abs(pointer.Y-down.Y)<6)return;
                if(!list.CaptureMouse()){Finish(false);return;}
                dragging=true;VirtualizingPanel.SetIsContainerVirtualizable(pressed,false);
                dock.Reordering(true);SetLifted(pressed,true);Panel.SetZIndex(pressed,2);
                BeginFrames();
            }
            Aim();e.Handled=true;
        }
        void Up(object sender,MouseButtonEventArgs e){
            if(pressed==null)return;
            if(dragging){pointer=e.GetPosition(list);Aim();e.Handled=true;}
            Finish(true);
        }
        void KeyDown(object sender,KeyEventArgs e){
            if(pressed!=null&&e.Key==Key.Escape){
                if(!dragging&&pressed.IsMouseCaptureWithin)Mouse.Capture(null);
                Finish(false);e.Handled=true;return;
            }
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(pressed!=null||!list.IsKeyboardFocusWithin||!canMove()||Keyboard.Modifiers!=ModifierKeys.Alt||(key!=Key.Up&&key!=Key.Down))return;
            var row=ItemsControl.ContainerFromElement(list,Keyboard.FocusedElement as DependencyObject) as ListBoxItem;
            var item=row==null?null:row.Content as HostTarget;
            if(item==null)return;
            int dest=targets.IndexOf(item)+(key==Key.Down?1:-1);e.Handled=true;
            if(dest<0||dest>=targets.Count)return;
            if(move(item,dest)){
                list.ScrollIntoView(item);list.UpdateLayout();
                var next=list.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
                if(next!=null)next.Focus();
            }
        }
        Slide For(HostTarget item,ListBoxItem row){
            Slide s;
            if(slides.TryGetValue(item,out s)&&s.Row==row)return s;
            s=new Slide{Row=row};row.RenderTransform=s.Shift;slides[item]=s;return s;
        }
        void Aim(){
            double offset=pointer.Y-down.Y+scroll.VerticalOffset-initialScroll+initialOffset;
            double at=Math.Max(0,Math.Min(targets.Count-1,source+offset/step));
            if(Math.Abs(at-slot)>.58)slot=(int)Math.Floor(at+.5);
            foreach(UIElement child in panel.Children){
                var row=child as ListBoxItem;if(row==null)continue;
                var item=row.Content as HostTarget;if(item==null)continue;
                int index=list.ItemContainerGenerator.IndexFromContainer(row);
                if(index<0)continue;
                if(item==held){
                    var s=For(item,row);s.Shift.Y=s.Goal=(at-source)*step;s.Speed=0;continue;
                }
                int direction=Math.Sign(index-source);
                double t=Math.Max(0,Math.Min(1,(direction*(at-index)+.82)/.76));
                double goal=-direction*t*t*(3-2*t)*step;
                if(goal!=0||slides.ContainsKey(item))For(item,row).Goal=goal;
            }
        }
        void BeginFrames(){
            if(rendering)return;
            rendering=true;previousTime=0;clock.Restart();CompositionTarget.Rendering+=Frame;
        }
        void StopFrames(){
            if(!rendering)return;
            CompositionTarget.Rendering-=Frame;clock.Stop();rendering=false;
        }
        void Frame(object sender,EventArgs args){
            double now=clock.Elapsed.TotalSeconds,dt=now-previousTime;previousTime=now;
            if(dragging){
                double edge=pointer.Y<28?pointer.Y-28:Math.Max(0,pointer.Y-scroll.ActualHeight+28);
                if(edge!=0){
                    double next=Math.Max(0,Math.Min(scroll.ScrollableHeight,scroll.VerticalOffset+Math.Max(-600,Math.Min(600,edge*14))*Math.Min(dt,.05)));
                    if(next!=scroll.VerticalOffset){scroll.ScrollToVerticalOffset(next);list.UpdateLayout();}
                    Aim();
                }
            }
            bool animate=SystemParameters.ClientAreaAnimation;
            finished.Clear();
            foreach(var pair in slides){
                var s=pair.Value;
                if(!ReferenceEquals(s.Row.Content,pair.Key)){finished.Add(pair.Key);continue;}
                if(dragging&&pair.Key==held)continue;
                double frequency=s.Landing?13:10.8;
                double velocity;
                double y=SpringAnimation.Critical(s.Shift.Y,s.Goal,s.Speed,frequency,dt,out velocity);
                if(!animate||(Math.Abs(y-s.Goal)<.09&&Math.Abs(velocity)<1.35)){
                    s.Shift.Y=s.Goal;s.Speed=0;if(s.Goal==0)finished.Add(pair.Key);
                }else{s.Shift.Y=y;s.Speed=velocity;}
            }
            foreach(var item in finished){var s=slides[item];if(s.Row.RenderTransform==s.Shift)s.Clear();slides.Remove(item);}
            if(!dragging&&slides.Count==0)StopFrames();
        }
        void Finish(bool accept){
            var row=pressed;var item=held;pressed=null;held=null;
            if(!dragging)return;
            dragging=false;
            if(list.IsMouseCaptured)list.ReleaseMouseCapture();
            row.ClearValue(VirtualizingPanel.IsContainerVirtualizableProperty);dock.Reordering(false);
            // Preserve absolute positions across the single collection move, including a reversed spring.
            var before=new Dictionary<HostTarget,double>();
            foreach(var pair in slides){
                before[pair.Key]=targets.IndexOf(pair.Key)*step+pair.Value.Shift.Y;
                pair.Value.Clear();
            }
            bool moved=accept&&slot!=source&&move(item,slot);
            if(moved)list.UpdateLayout();
            var old=new Dictionary<HostTarget,Slide>(slides);slides.Clear();
            foreach(var pair in before){
                var targetRow=list.ItemContainerGenerator.ContainerFromItem(pair.Key) as ListBoxItem;
                if(targetRow==null)continue;
                var s=For(pair.Key,targetRow);
                s.Shift.Y=pair.Value-targets.IndexOf(pair.Key)*step;s.Speed=old[pair.Key].Speed;
                if(pair.Key==item){s.Landing=true;Panel.SetZIndex(targetRow,1);SetLifted(targetRow,true);}
            }
        }
        internal void Reset(){
            bool captured=dragging;dragging=false;pressed=null;held=null;
            if(captured){
                if(list.IsMouseCaptured)list.ReleaseMouseCapture();
                dock.Reordering(false);
            }
            foreach(var s in slides.Values){s.Clear();s.Row.ClearValue(VirtualizingPanel.IsContainerVirtualizableProperty);}
            slides.Clear();StopFrames();
        }
    }
}
