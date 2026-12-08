using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NodePerchApp {
    // The moving outline clips a full-size editor. Fields never reflow during a transition.
    internal sealed class AddHostEntry {
        const double DirectTravel=12;
        const int DirectEnterMs=215,DirectExitMs=175;
        sealed class Surface {
            public readonly Border Plate;
            readonly RectangleGeometry clip = new RectangleGeometry { RadiusX=12, RadiusY=12 };
            readonly TranslateTransform offset = new TranslateTransform();
            Rect destination = Rect.Empty;
            AnimationClock clock;

            public Surface(Border plate) {
                Plate = plate;
                plate.Clip=clip;
                plate.RenderTransform=offset;
            }

            public Rect Bounds {
                get {
                    if(destination.IsEmpty)return Rect.Empty;
                    var r=clip.Rect;
                    r.Offset(Canvas.GetLeft(Plate)+offset.X,Canvas.GetTop(Plate)+offset.Y);
                    return r;
                }
            }
            public Rect Destination { get { return destination; } }
            public double HorizontalOffset { get { return offset.X; } }
            public void Settle() { if(clock!=null)Move(destination,false,0); }
            public void Place(Rect bounds) {
                destination=bounds;
                Canvas.SetLeft(Plate,bounds.Left);Canvas.SetTop(Plate,bounds.Top);
                Plate.Width=bounds.Width;Plate.Height=bounds.Height;
                clip.Rect=new Rect(bounds.Size);
            }
            public void Slide(double from,double to,bool animate,int ms,Action complete=null) {
                clock=null;
                offset.BeginAnimation(TranslateTransform.XProperty,null);
                if(!animate||Math.Abs(from-to)<.01){if(complete!=null)complete();return;}
                var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
                var next=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
                    EasingFunction=ease,FillBehavior=FillBehavior.Stop
                }.CreateClock();
                clock=next;
                next.Completed+=(s,e)=>{
                    if(clock!=next)return;
                    clock=null;
                    offset.BeginAnimation(TranslateTransform.XProperty,null);
                    if(complete!=null)complete();
                };
                offset.ApplyAnimationClock(TranslateTransform.XProperty,next);
            }
            public void Move(Rect to, bool animate, int ms, Rect? start=null, Action complete=null) {
                if (animate && !start.HasValue && to==destination && complete==null) return;
                Rect from=start??Bounds;
                clock=null;
                clip.BeginAnimation(RectangleGeometry.RectProperty,null);
                offset.BeginAnimation(TranslateTransform.XProperty,null);
                offset.BeginAnimation(TranslateTransform.YProperty,null);
                destination=to;
                bool moving=animate&&!from.IsEmpty&&from!=to;
                double height=moving?Math.Max(from.Height,to.Height):to.Height;
                Canvas.SetLeft(Plate,to.Left);Canvas.SetTop(Plate,to.Bottom-height);
                Plate.Width=moving?Math.Max(from.Width,to.Width):to.Width;
                Plate.Height=height;
                var end=new Rect(0,height-to.Height,to.Width,to.Height);
                clip.Rect=end;
                if (!moving) { if(complete!=null)complete(); return; }
                // Keep the laid-out controls still while the outline opens upward from the choice.
                var duration=new Duration(TimeSpan.FromMilliseconds(ms));
                var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
                offset.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(from.Left-to.Left,0,duration){EasingFunction=ease});
                offset.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(from.Bottom-to.Bottom,0,duration){EasingFunction=ease});
                var begin=new Rect(0,height-from.Height,from.Width,from.Height);
                var next=new RectAnimation(begin,end,duration){EasingFunction=ease}.CreateClock();
                clock=next;
                next.Completed+=(s,e)=>{
                    if(clock!=next)return;
                    Move(to,false,0);
                    if(complete!=null)complete();
                };
                clip.ApplyAnimationClock(RectangleGeometry.RectProperty,next);
            }
        }

        readonly Window window;
        readonly Grid layer;
        readonly Canvas canvas;
        readonly Surface menu,form;
        readonly ScrollViewer scroll;
        readonly ContentControl editor;
        readonly Button[] choices;
        readonly Button back,closeEdit;
        readonly Func<int,FrameworkElement> openEditor;
        readonly Action cancelAttempt,close;
        FrameworkElement anchor;
        TextBox firstInput;
        Rect anchorBounds;
        int selected=-1;
        bool positioning,directEdit;
        public bool IsOpen { get; private set; }

        public AddHostEntry(Window window,Func<int,FrameworkElement> openEditor,Action cancelAttempt,Action close) {
            this.window=window;this.openEditor=openEditor;this.cancelAttempt=cancelAttempt;this.close=close;
            layer=Ui.Find<Grid>(window,"AddEntryLayer");canvas=Ui.Find<Canvas>(window,"EntryCanvas");
            menu=new Surface(Ui.Find<Border>(window,"EntryMenuPlate"));form=new Surface(Ui.Find<Border>(window,"EntryFormPlate"));
            scroll=Ui.Find<ScrollViewer>(window,"EntryScroll");editor=Ui.Find<ContentControl>(window,"EntryEditor");
            choices=new[]{Ui.Find<Button>(window,"EntrySsh"),Ui.Find<Button>(window,"EntryManual")};
            choices[0].Click+=(s,e)=>Choose(0);choices[1].Click+=(s,e)=>Choose(1);
            back=Ui.Find<Button>(window,"EntryBack");
            closeEdit=Ui.Find<Button>(window,"EntryClose");
            back.Click+=(s,e)=>Back();
            closeEdit.Click+=(s,e)=>close();
            foreach(var choice in choices)choice.PreviewKeyDown+=(s,e)=>{
                if(e.Key!=Key.Up&&e.Key!=Key.Down)return;
                choices[ReferenceEquals(s,choices[0])?1:0].Focus();e.Handled=true;
            };
            canvas.SizeChanged+=(s,e)=>Position();
            Ui.Find<Border>(window,"SidebarSurface").SizeChanged+=(s,e)=>Position();
            Ui.Find<ListBox>(window,"HostList").AddHandler(ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler((s,e)=>{if(e.VerticalChange!=0)Position();}));
            scroll.SizeChanged+=(s,e)=>Position(true);
        }

        bool Motion { get { return window.IsVisible&&window.WindowState!=WindowState.Minimized&&SystemParameters.ClientAreaAnimation; } }
        Rect AnchorBounds {
            get {
                // A virtualized sidebar row may leave the visual tree while its form is open.
                if(window.IsAncestorOf(anchor))
                    anchorBounds=new Rect(anchor.TranslatePoint(new Point(),canvas),anchor.RenderSize);
                return anchorBounds;
            }
        }
        Rect MenuRect {
            get { const double width=160;
                var a=AnchorBounds;double x=a.Right+10;
                if(x+width>canvas.ActualWidth-8)x=Math.Max(8,a.Left-width-10);
                double top=anchor.Name=="AddTargetButton"?a.Top:a.Bottom-98;
                return new Rect(x,Math.Max(8,Math.Min(canvas.ActualHeight-106,top)),width,98);
            }
        }
        Rect Seed { get { var r=MenuRect;r.Offset(0,4);return r; } }
        Rect Row(int index) {var r=MenuRect;return new Rect(r.X+6,r.Y+6+43*index,r.Width-12,43);}
        Rect MeasureForm() {
            var a=directEdit?AnchorBounds:MenuRect;
            double width=Math.Min(selected==0?308:362,Math.Max(1,canvas.ActualWidth-16));
            double x=Math.Max(8,Math.Min(directEdit?a.Right+10:a.Left,canvas.ActualWidth-width-8));
            scroll.Width=width-2;scroll.MaxHeight=Math.Max(1,canvas.ActualHeight-18);
            scroll.Measure(new Size(scroll.Width,scroll.MaxHeight));
            double h=Math.Min(scroll.MaxHeight+2,Math.Ceiling(scroll.DesiredSize.Height)+2);
            double top=directEdit?a.Top:a.Bottom-h;
            return new Rect(x,Math.Max(8,Math.Min(canvas.ActualHeight-h-8,top)),width,h);
        }
        void Fade(UIElement element,double value,int ms) {
            var el=(FrameworkElement)element;
            UiMotion.For(window).Animate(el,UIElement.OpacityProperty,el.Opacity,value,ms);
        }
        void Position(bool contentChanged=false){
            if(!IsOpen||positioning||canvas.ActualWidth<1)return;
            positioning=true;
            try {
                if(!directEdit)menu.Move(MenuRect,Motion,140);
                if(selected>=0){
                    var next=MeasureForm();
                    // When filtering shortens the list, keep the search field under the pointer.
                    if(contentChanged&&!form.Destination.IsEmpty)
                        next.Y=Math.Max(8,Math.Min(next.Y,form.Destination.Top));
                    if(directEdit)form.Place(next);
                    else form.Move(next,Motion,165);
                }
            }
            finally{positioning=false;}
        }
        public void Show(Button from){
            anchor=from;anchorBounds=new Rect();selected=-1;IsOpen=true;directEdit=false;
            positioning=true;
            try{
                bool reversing=layer.Visibility==Visibility.Visible&&menu.Plate.Visibility==Visibility.Visible;
                form.Settle();
                layer.Visibility=Visibility.Visible;layer.UpdateLayout();
                form.Plate.Visibility=Visibility.Hidden;form.Plate.IsEnabled=false;
                ClearEditor();
                menu.Plate.Visibility=Visibility.Visible;
                menu.Plate.IsEnabled=true;menu.Plate.IsHitTestVisible=true;
                if(!reversing)menu.Plate.Opacity=0;
                Fade(menu.Plate,1,230);
                menu.Move(MenuRect,Motion,230,reversing?menu.Bounds:Seed);
            }finally{positioning=false;}
            if(UiFocus.GetKeyboardNavigation(window))choices[0].Focus();
        }
        public void ShowDirect(FrameworkElement from,FrameworkElement root,string title,TextBox input,Button saveGuard=null,bool selectInput=false){
            bool resuming=directEdit&&ReferenceEquals(anchor,from)&&form.Plate.IsVisible;
            anchor=from;anchorBounds=new Rect();IsOpen=true;directEdit=true;
            positioning=true;
            try{
                menu.Settle();
                menu.Plate.Visibility=Visibility.Hidden;
                layer.Visibility=Visibility.Visible;layer.UpdateLayout();
                ShowForm(root,1,title,input,Rect.Empty,saveGuard,selectInput,resuming);
            }finally{positioning=false;}
        }
        void Choose(int index){
            if(!IsOpen||selected>=0||directEdit)return;
            var root=openEditor(index);if(root==null)return;
            positioning=true;
            try{ShowForm(root,index,index==0?"SSH 配置":"手动填写",Ui.Find<TextBox>(root,index==0?"SshSearch":"AddressInput"),Row(index));}
            finally{positioning=false;}
        }
        void ShowForm(FrameworkElement root,int index,string title,TextBox input,Rect start,Button saveGuard=null,bool selectInput=false,bool resumingDirect=false){
            bool resuming=form.Plate.IsVisible;
            selected=index;
            firstInput=input;
            editor.Content=root;
            var icon=(Path)((DockPanel)choices[index].Content).Children[0];
            Ui.Find<Path>(window,"EntryFormIcon").Data=icon.Data;
            Ui.Find<TextBlock>(window,"EntryTitle").Text=title;
            Ui.Visible(back,!directEdit);
            Ui.Visible(closeEdit,directEdit);
            BindingOperations.ClearBinding(closeEdit,UIElement.IsEnabledProperty);
            if(directEdit){
                System.Windows.Automation.AutomationProperties.SetName(closeEdit,"关闭"+title);
            }
            if(saveGuard!=null)closeEdit.SetBinding(UIElement.IsEnabledProperty,new Binding("IsEnabled"){Source=saveGuard});
            scroll.ScrollToTop();form.Plate.Visibility=Visibility.Visible;form.Plate.IsEnabled=true;form.Plate.IsHitTestVisible=true;
            menu.Plate.IsEnabled=false;menu.Plate.IsHitTestVisible=false;
            if(directEdit){
                double from=resumingDirect?form.HorizontalOffset:-DirectTravel;
                form.Settle();
                if(!resumingDirect)UiMotion.For(window).Animate(form.Plate,UIElement.OpacityProperty,0,0,0);
                UiMotion.For(window).Animate(editor,UIElement.OpacityProperty,1,1,0);
                editor.ApplyTemplate();
                form.Place(MeasureForm());
                Fade(form.Plate,1,DirectEnterMs);
                form.Slide(from,0,Motion,DirectEnterMs);
            }else{
                UiMotion.For(window).Animate(form.Plate,UIElement.OpacityProperty,1,1,0);
                Fade(menu.Plate,0,95);
                if(!resuming)editor.Opacity=0;
                Fade(editor,1,160);
                form.Move(MeasureForm(),Motion,215,resuming?form.Bounds:start);
            }
            if(selectInput||UiFocus.GetKeyboardNavigation(window)){
                window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
                    if(!IsOpen||!ReferenceEquals(editor.Content,root))return;
                    if(selectInput||UiFocus.GetKeyboardNavigation(window))FocusForm();
                    if(selectInput&&input.IsKeyboardFocused)input.SelectAll();
                }));
            }
        }
        void FocusForm(){
            if(firstInput.IsVisible&&firstInput.IsEnabled)firstInput.Focus();
            else (directEdit?closeEdit:back).Focus();
        }
        void ClearEditor(){
            editor.Content=null;
            firstInput=null;
            BindingOperations.ClearBinding(closeEdit,UIElement.IsEnabledProperty);
        }
        public void Back(){
            if(directEdit||selected<0){close();return;}
            int index=selected;selected=-1;
            cancelAttempt();Fade(editor,0,135);Fade(menu.Plate,1,190);
            form.Plate.IsEnabled=false;form.Plate.IsHitTestVisible=false;menu.Plate.IsEnabled=true;menu.Plate.IsHitTestVisible=true;
            form.Move(Row(index),Motion,165,null,()=>form.Plate.Visibility=Visibility.Hidden);
            if(UiFocus.GetKeyboardNavigation(window))choices[index].Focus();
        }
        public bool Contains(DependencyObject element){
            var content=element as FrameworkContentElement;
            var v=(content==null?element:content.Parent) as Visual;
            return v!=null&&(layer.IsAncestorOf(v)||(!directEdit&&(anchor==v||anchor.IsAncestorOf(v))));
        }
        public void EnterFromKeyboard(KeyEventArgs e){
            if(!IsOpen||!(e.Key==Key.Tab||e.Key==Key.Down||e.Key==Key.Up))return;
            var focus=Keyboard.FocusedElement as DependencyObject;
            if(focus is Visual&&layer.IsAncestorOf(focus))return;
            if(selected<0)choices[e.Key==Key.Up?1:0].Focus();
            else FocusForm();
            e.Handled=true;
        }
        public void SettleHidden(){
            if(layer.Visibility!=Visibility.Visible)return;
            if(!IsOpen){Hide(true);return;}
            if(!directEdit)menu.Move(MenuRect,false,0);
            if(selected<0){form.Settle();form.Plate.Visibility=Visibility.Hidden;}
            else form.Move(MeasureForm(),false,0);
        }
        public void Hide(bool immediate=false){
            if(!IsOpen&&layer.Visibility!=Visibility.Visible)return;
            bool animate=!immediate&&Motion;
            int index=selected;selected=-1;IsOpen=false;
            menu.Plate.IsEnabled=form.Plate.IsEnabled=false;
            menu.Plate.IsHitTestVisible=form.Plate.IsHitTestVisible=false;
            Action clear=()=>{
                layer.Visibility=Visibility.Collapsed;form.Plate.Visibility=Visibility.Hidden;
                ClearEditor();
            };
            if(directEdit){
                if(!animate){form.Settle();clear();}
                else{
                    Fade(form.Plate,0,DirectExitMs);
                    form.Slide(form.HorizontalOffset,-DirectTravel,true,DirectExitMs,clear);
                }
            }else{
                if(index>=0)form.Move(Row(index),animate,150,null,()=>form.Plate.Visibility=Visibility.Hidden);
                else if(!animate)form.Settle();
                Fade(menu.Plate,0,140);
                menu.Move(Seed,animate,180,null,clear);
            }
            if(!immediate&&UiFocus.GetKeyboardNavigation(window)&&anchor.IsVisible)anchor.Focus();
        }
    }
}
