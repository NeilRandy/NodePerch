using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NodePerchApp {
    public sealed class DashboardController : IDisposable {
        public readonly Window Window;
        public readonly ObservableCollection<HostTarget> Targets;
        public readonly MonitorCoordinator Monitor;
        public readonly DashboardView View;
        public readonly CollaborationHub Collaboration;
        readonly Dictionary<string,CollaborationView.Draft> collaborationDrafts=new Dictionary<string,CollaborationView.Draft>();
        CollaborationView collaborationView;
        readonly ContentControl collaborationHost;
        readonly Canvas collaborationLayer;
        readonly Button collaborationButton, aboutButton;
        readonly FlyoutMotion flyout;
        Button flyoutAnchor;
        FrameworkElement aboutView;
        readonly bool demoMode;
        public DashboardSettings Settings {get;private set;}
        public HostTarget ActiveTarget {get;private set;}
        public bool IsOverview {get;private set;}
        public bool RefreshAllowed {get{return Window.IsVisible&&Window.WindowState!=WindowState.Minimized;}}
        public int RenderCount {get;private set;}
        readonly PageTransition page;
        DispatcherOperation prepareFirstDetail;
        long preparedSequence = -1;
        readonly AddHostEntry addEntry;
        readonly ThemeReveal themeReveal;
        readonly Dictionary<string,HostHistory> histories=new Dictionary<string,HostHistory>();
        internal bool FetchProcessIcons=true;
        ProcessIconRequests iconPrefetch;
        readonly DashboardOverview overview;readonly string settingsPath,root;readonly int interval;
        readonly SidebarOrder sidebarOrder;
        readonly DispatcherTimer timer;readonly Hashtable lifetimeState=new Hashtable();DashboardLifetime lifetime;
        readonly string configError;string persistenceError="";bool selecting,disposed,updatingOverview;
        long drawn=-1;DateTime trendsAt=DateTime.MinValue,themeAt=DateTime.MinValue;double overviewOffset;
        readonly Dictionary<System.Windows.Media.Color,string> statusColors=new Dictionary<System.Windows.Media.Color,string>();
        TargetEditor dialog;
        readonly WindowResize windowResize;
        IInputElement editorOrigin;
        bool Closing {get{return Convert.ToBoolean(lifetimeState["Closing"]??false);}}
        public DashboardController(string root,string settingsPath,int interval=5,string sshHost=null,IResourceTransport transport=null,string mutexPrefix="Local\\SharedHostResources_")
            : this(root,settingsPath,interval==5?(int?)null:interval,sshHost,transport,mutexPrefix) { }
        public DashboardController(string root,string settingsPath,int? requestedInterval,string sshHost,IResourceTransport transport=null,string mutexPrefix="Local\\SharedHostResources_") {
            int interval=requestedInterval??HostTarget.DefaultSampleInterval;
            if(interval!=2&&interval!=5&&interval!=10)throw new ArgumentOutOfRangeException("interval","采样间隔必须为 2、5 或 10 秒。");
            this.root=root;this.settingsPath=settingsPath;this.interval=interval;configError="";
            try{Settings=HostSettings.Read(settingsPath);}catch(Exception e){Settings=HostSettings.Defaults();configError=e.Message;}
            Targets=new ObservableCollection<HostTarget>(Settings.Targets);
            if(requestedInterval.HasValue)foreach(var target in Targets)target.SampleInterval=interval;
            if(sshHost!=null){HostSettings.AssertAlias(sshHost);string id="ssh:"+sshHost.ToLowerInvariant();if(!Targets.Any(t=>t.Id==id))Targets.Add(new HostTarget{Id=id,Kind="ssh",Alias=sshHost,Name=sshHost,SampleInterval=interval});Settings.LastTargetId=id;}
            Collaboration=new CollaborationHub(settingsPath);
            demoMode=transport is CollaborationDemoTransport;
            transport=transport??new SshTransport();var collaborative=transport as ICollaborationTransport;if(collaborative!=null)collaborative.Attach(Collaboration);
            var sshTransport=transport as SshTransport;if(sshTransport!=null)sshTransport.UseIconStorage(settingsPath);
            Monitor=new MonitorCoordinator(interval,transport,mutexPrefix);
            Window=(Window)Product.LoadView("dashboard.xaml");Window.Title="NodePerch";var area=SystemParameters.WorkArea;Window.MinWidth=Math.Min(Window.MinWidth,area.Width);Window.MinHeight=Math.Min(Window.MinHeight,area.Height);Window.Width=Math.Min(Window.Width,area.Width);Window.Height=Math.Min(Window.Height,area.Height);
            string icon=Path.Combine(root,"assets","app.ico");
            if(File.Exists(icon))using(var stream=File.OpenRead(icon)){
                var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var image=decoder.Frames.OrderByDescending(f=>f.PixelWidth).First();image.Freeze();Window.Icon=image;
                ((ProcessIconConverter)Window.FindResource("ProcessIcons")).ProductIcon=image;
            }
            Window.Resources["ProcessScrollBarWidth"]=Math.Max(10,SystemParameters.VerticalScrollBarWidth)/2;
            windowResize=new WindowResize(Window);
            SetupWindowFrame();
            themeReveal=new ThemeReveal(Window);
            UiFocus.Attach(Window);UiMotion.For(Window);View=new DashboardView(Window);page=new PageTransition(Window);overview=new DashboardOverview(Window,Navigate,Collaboration);
            ApplyTheme();
            var hostList=Ui.Find<ListBox>(Window,"HostList");
            ((CollectionContainer)((CompositeCollection)hostList.ItemsSource)[0]).Collection=Targets;
            Sidebar();
            sidebarOrder=new SidebarOrder(Window,hostList,Targets,MoveHost,()=>dialog==null);
            hostList.SelectionChanged+=(s,e)=>{if(!selecting){var t=hostList.SelectedItem as HostTarget;if(t!=null)Navigate(t);}};
            addEntry=new AddHostEntry(Window,OpenAddPane,()=>{if(dialog!=null)dialog.Cancel();},CloseEditor);
            Click("OverviewButton",()=>Navigate(null));Click("AddTargetButton",()=>ToggleAddEntry("AddTargetButton"));Click("AddFirstTargetButton",()=>ToggleAddEntry("AddFirstTargetButton"));Click("RenameHostButton",()=>{if(!IsOverview)EditAppearance(ActiveTarget);});Click("AboutButton",ShowAbout);Click("ReconnectButton", Reconnect);
            collaborationHost=Ui.Find<ContentControl>(Window,"CollaborationHost");
            collaborationLayer=Ui.Find<Canvas>(Window,"CollaborationLayer");
            collaborationButton=Ui.Find<Button>(Window,"CollaborationButton");
            aboutButton=Ui.Find<Button>(Window,"AboutButton");
            flyout=new FlyoutMotion(Window,collaborationHost);
            Click("CollaborationButton",()=>{
                page.Finish();if(IsOverview)return;
                if(IsCollaborationOpen&&ReferenceEquals(collaborationView.Target,ActiveTarget))HideCollaboration(true);
                else ShowCollaboration(ActiveTarget);
            });
            collaborationLayer.SizeChanged+=(s,e)=>PositionCollaboration();
            Window.PreviewMouseDown+=(s,e)=>{
                if(addEntry.IsOpen&&!addEntry.Contains(e.OriginalSource as DependencyObject))CloseEditor();
                if(!flyout.IsOpen)return;
                var content=e.OriginalSource as FrameworkContentElement;
                var visual=(content==null?e.OriginalSource:content.Parent) as Visual;
                if(visual==null||PresentationSource.FromVisual(visual)!=PresentationSource.FromVisual(Window))return;
                if(collaborationHost.IsAncestorOf(visual)||flyoutAnchor.IsAncestorOf(visual)||ReferenceEquals(visual,flyoutAnchor))return;
                if(IsCollaborationOpen&&ItemsControl.ContainerFromElement(Ui.Find<ListBox>(Window,"HostList"),visual)!=null)return;
                HideFlyout(false);
            };
            Window.KeyDown+=(s,e)=>{
                if(e.Key==Key.Escape&&addEntry.IsOpen){addEntry.Back();e.Handled=true;return;}
                if(e.Key==Key.Escape&&dialog!=null){dialog.Close();e.Handled=true;return;}
                if(e.Key==Key.Escape&&flyout.IsOpen){HideFlyout(true);e.Handled=true;}
            };
            Collaboration.Notification+=(title,message)=>{var tray=lifetimeState["Tray"] as ResourceDashboardTray;if(tray!=null)tray.Notify(title,message);};
            Click("ToggleSidebar",()=>{bool old=Settings.Collapsed;Settings.Collapsed=!old;try{Save(Targets,Settings.LastTargetId);Sidebar(true);}catch{Settings.Collapsed=old;throw;}});
            Click("ThemeToggle",()=>{
                string old=Settings.Theme;
                Settings.Theme=Equals(Window.Resources["DashboardEffectiveTheme"],"dark")?"light":"dark";
                try{Save(Targets,Settings.LastTargetId);themeReveal.Change(ApplyTheme);}
                catch{themeReveal.Clear();Settings.Theme=old;ApplyTheme();throw;}
            });
            View.RefreshRequested+=()=>{trendsAt=DateTime.MinValue;Tick();};
            Ui.Find<ListBox>(Window,"HostList").PreviewMouseRightButtonDown+=(s,e)=>{
                if(dialog!=null){if(dialog.Saving){e.Handled=true;return;}CloseEditor();}
                var item=ItemsControl.ContainerFromElement(Ui.Find<ListBox>(Window,"HostList"),e.OriginalSource as DependencyObject) as ListBoxItem;
                if(item!=null){var t=item.DataContext as HostTarget;if(t!=null){ContextMenu menu=HostMenu(t);menu.PlacementTarget=item;menu.IsOpen=true;e.Handled=true;}}
            };
            Window.PreviewKeyDown+=(s,e)=>{if(addEntry.IsOpen){addEntry.EnterFromKeyboard(e);return;}if(e.Key==Key.F2&&dialog==null&&!IsOverview&&ActiveTarget!=null){EditAppearance(ActiveTarget);e.Handled=true;}};
            Ui.Find<ScrollViewer>(Window,"OverviewArea").ScrollChanged+=(s,e)=>{
                if((e.VerticalChange!=0||e.ExtentHeightChange!=0||e.ViewportHeightChange!=0)&&IsOverview&&RefreshAllowed&&!windowResize.Active)UpdateOverview(false);
            };
            timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};timer.Tick+=(s,e)=>{try{Tick();}catch(Exception ex){ShowError("界面更新失败："+ex.Message);}};
            lifetimeState["Window"]=Window;lifetimeState["Root"]=root;lifetimeState["Closing"]=false;
            Window.StateChanged+=(s,e)=>{timer.Interval=TimeSpan.FromMilliseconds(Window.WindowState==WindowState.Minimized?1000:250);if(!RefreshAllowed){SetIconPrefetch(null);View.UpdateProcessIcons(null,DateTime.UtcNow);page.Finish();flyout.Hide(true);addEntry.SettleHidden();View.StopPulses();overview.ResetPulseVisibility();}else{drawn=-1;trendsAt=DateTime.MinValue;Tick();}};
            Window.IsVisibleChanged+=(s,e)=>{if(!Window.IsVisible){SetIconPrefetch(null);View.UpdateProcessIcons(null,DateTime.UtcNow);page.Finish();flyout.Hide(true);addEntry.SettleHidden();View.StopPulses();drawn=-1;}};
            if(sshHost==null)ShowOverview();else Select(Targets.First(t=>t.Id=="ssh:"+sshHost.ToLowerInvariant()));
            if(configError!="")ShowError(configError);
        }
        void SetupWindowFrame() {
            var surface = Ui.Find<Grid>(Window, "WindowSurface");
            var outline = Ui.Find<Border>(Window, "WindowOutline");
            var maximize = Ui.Find<Button>(Window, "MaximizeWindow");
            var glyph = Ui.Find<System.Windows.Shapes.Path>(Window, "MaximizeGlyph");
            var normalIcon = Geometry.Parse("M 1,1 L 11,1 11,11 1,11 Z");
            var restoreIcon = Geometry.Parse("M 1,4 L 8,4 8,11 1,11 Z M 4,2 L 4,1 11,1 11,8 10,8");
            var clip = new RectangleGeometry();
            bool nativeCorners = false;
            surface.Clip = clip;
            surface.SizeChanged += (s,e) => { if(!nativeCorners)clip.Rect = new Rect(e.NewSize); };
            // Windows can maximize the resize frame a few physical pixels beyond the work area.
            Action fitWorkArea = () => {
                Thickness inset = new Thickness();
                if (Window.WindowState == WindowState.Maximized && PresentationSource.FromVisual(Window) != null) {
                    var handle = new System.Windows.Interop.WindowInteropHelper(Window).Handle;
                    var work = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                    var first = Window.PointFromScreen(new Point(work.Left, work.Top));
                    var last = Window.PointFromScreen(new Point(work.Right, work.Bottom));
                    inset = new Thickness(Math.Max(0, first.X), Math.Max(0, first.Y),
                        Math.Max(0, Window.ActualWidth - last.X), Math.Max(0, Window.ActualHeight - last.Y));
                }
                if(surface.Margin!=inset)surface.Margin = inset;
            };
            Window.SizeChanged += (s,e) => { if(Window.WindowState==WindowState.Maximized)fitWorkArea(); };
            Window.LocationChanged += (s,e) => { if(Window.WindowState==WindowState.Maximized)fitWorkArea(); };
            Action update = () => {
                fitWorkArea();
                bool maximized = Window.WindowState == WindowState.Maximized;
                clip.RadiusX = clip.RadiusY = maximized ? 0 : outline.CornerRadius.TopLeft;
                outline.Visibility = maximized || nativeCorners ? Visibility.Collapsed : Visibility.Visible;
                glyph.Data = maximized ? restoreIcon : normalIcon;
                string label = maximized ? "还原" : "最大化";
                System.Windows.Automation.AutomationProperties.SetName(maximize, label);
            };
            Window.SourceInitialized += (s,e) => {
                var handle = new System.Windows.Interop.WindowInteropHelper(Window).Handle;
                if (!ResourceDashboard.NativeWindowTheme.EnableRoundedFrame(handle)) return;
                var chrome = (System.Windows.Shell.WindowChrome)System.Windows.Shell.WindowChrome.GetWindowChrome(Window).Clone();
                chrome.GlassFrameThickness = new Thickness(0,1,0,0);
                chrome.CornerRadius = new CornerRadius(0);
                System.Windows.Shell.WindowChrome.SetWindowChrome(Window,chrome);
                nativeCorners = true;
                surface.Clip = null;
                update();
            };
            Window.StateChanged += (s,e) => update();
            update();
            Click("MinimizeWindow", () => SystemCommands.MinimizeWindow(Window));
            Click("MaximizeWindow", () => {
                if (Window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(Window);
                else SystemCommands.MaximizeWindow(Window);
            });
            Click("CloseWindow", Window.Close);
        }
        void Click(string name,Action action){Ui.Find<Button>(Window,name).Click+=(s,e)=>{try{action();}catch(Exception ex){ShowError(ex.Message);}};}
        public HostHistory History(HostTarget target){HostHistory h;if(!histories.TryGetValue(target.Id,out h)){h=new HostHistory(Monitor.Store(target));histories[target.Id]=h;}return h;}
        void Save(IEnumerable<HostTarget> targets,string last){
            if(configError!="")throw new IOException(configError);
            var next=new DashboardSettings {Theme=Settings.Theme,Collapsed=Settings.Collapsed,Targets=targets.ToArray(),LastTargetId=last};
            HostSettings.Save(next,settingsPath);Settings=next;persistenceError="";
        }
        public void ShowError(string message){persistenceError=message;Ui.Text(Window,"NoticeText",message);Ui.Visible(Ui.Find<Border>(Window,"NoticeBox"),true);}
        void ApplyTheme(){string effective=DashboardTheme.Apply(Window,Settings.Theme);var button=Ui.Find<Button>(Window,"ThemeToggle");string label=effective=="dark"?"切换为浅色":"切换为深色";if(!Equals(button.Tag,effective)){button.Tag=effective;System.Windows.Automation.AutomationProperties.SetName(button,label);Ui.Find<System.Windows.Shapes.Path>(Window,"ThemeIcon").Data=(Geometry)Window.FindResource(effective=="dark"?"IconSun":"IconMoon");}foreach(Window child in Window.OwnedWindows)DashboardTheme.Apply(child,Settings.Theme);}
        bool MoveHost(HostTarget target,int destination){
            int source=Targets.IndexOf(target);
            if(source<0||destination<0||destination>=Targets.Count||source==destination)return false;
            var ordered=Targets.ToList();
            ordered.RemoveAt(source);ordered.Insert(destination,target);
            try{Save(ordered,Settings.LastTargetId);}catch(Exception error){ShowError(error.Message);return false;}
            selecting=true;
            try{Targets.Move(source,destination);}finally{selecting=false;}
            if(IsOverview)UpdateOverview(false);
            return true;
        }
        void Sidebar(bool animate=false){
            bool collapsed=Settings.Collapsed;double width=collapsed?68:192;
            var surface=Ui.Find<Border>(Window,"SidebarSurface");var motion=UiMotion.For(Window);
            if(!animate){surface.Width=width;return;}
            motion.Animate(surface,FrameworkElement.WidthProperty,surface.Width,width,300);
        }
        void SetHeading(string title, object frame = null) {
            Ui.Text(Window,"HostTitle",title);
            var label=Ui.Find<TextBlock>(Window,"HostLabel");
            string machineName=Ui.Str(frame,"host").Trim();
            label.Text=machineName;
            Ui.Visible(label,machineName.Length>0&&!String.Equals(machineName,title,StringComparison.OrdinalIgnoreCase));
        }
        void Reconnect() {
            page.Finish();
            if (IsOverview) return;
            if (SystemParameters.ClientAreaAnimation) {
                var icon = Ui.Find<System.Windows.Shapes.Path>(Window, "ReconnectIcon");
                var rotation = new RotateTransform();
                icon.RenderTransform = rotation;
                rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-72, 0, TimeSpan.FromMilliseconds(400)) {
                    EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
                });
            }
            Monitor.Reconnect(ActiveTarget);
            Tick();
        }

        void Mode(bool overviewMode) {
            if (IsOverview && !overviewMode) overviewOffset = Ui.Find<ScrollViewer>(Window, "OverviewArea").VerticalOffset;
            IsOverview = overviewMode;
            Ui.Find<Grid>(Window, "HostStatusBar").Visibility = overviewMode ? Visibility.Hidden : Visibility.Visible;
            Ui.Visible(Ui.Find<ScrollViewer>(Window,"OverviewArea"),overviewMode);
            Ui.Find<Grid>(Window,"DataArea").Visibility = overviewMode ? Visibility.Hidden : Visibility.Visible;
            Ui.Visible(Ui.Find<StackPanel>(Window,"EmptyState"),overviewMode && Targets.Count==0);
            Ui.Visible(Ui.Find<Button>(Window, "RenameHostButton"), !overviewMode);
            var clip = Ui.Find<Grid>(Window, "HostToolsClip");
            if (clip.IsEnabled == overviewMode) {
                clip.IsEnabled = !overviewMode;
                var tools = Ui.Find<StackPanel>(Window, "HostTools");
                tools.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double target = overviewMode ? 0 : tools.DesiredSize.Width;
                var motion = UiMotion.For(Window);
                motion.Animate(clip, FrameworkElement.WidthProperty, clip.Width, target, 230);
                motion.Animate(clip, UIElement.OpacityProperty, clip.Opacity, overviewMode ? 0 : 1, 230);
            }
            Window.MinWidth = Math.Min(overviewMode ? 720 : 1000, SystemParameters.WorkArea.Width);
        }
        void MarkDestination(HostTarget target) {
            var list = Ui.Find<ListBox>(Window, "HostList");
            selecting = true;
            try {
                list.SelectedItem = target;
                if (target != null) list.ScrollIntoView(target);
            } finally { selecting = false; }
            SidebarDock.SetLit(Ui.Find<System.Windows.Shapes.Path>(Window, "OverviewIconLight"), target == null && dialog == null);
        }

        void Navigate(HostTarget target) {
            if(addEntry.IsOpen&&dialog==null)CloseEditor();
            if(dialog!=null){
                if(dialog.Saving){MarkDestination(IsOverview?null:ActiveTarget);return;}
                CloseEditor();
            }
            MarkDestination(target);
            var current = IsOverview ? null : ActiveTarget;
            bool focusCard = target == null && UiFocus.GetKeyboardNavigation(Window);
            int currentIndex = IsOverview ? -1 : Targets.IndexOf(ActiveTarget);
            int targetIndex = target == null ? -1 : Targets.IndexOf(target);
            page.Request(current, target, Math.Sign(targetIndex - currentIndex), () => {
                if (target != null && Targets.Contains(target)) DisplayHost(target);
                else {
                    if (target != null) MarkDestination(null);
                    DisplayOverview(focusCard && Ui.Find<Button>(Window,"OverviewButton").IsKeyboardFocusWithin);
                }
            });
        }

        public void ShowOverview() {
            page.Cancel();
            MarkDestination(null);
            DisplayOverview(UiFocus.GetKeyboardNavigation(Window));
        }

        public void Select(HostTarget target) {
            if (target == null) return;
            page.Cancel();
            MarkDestination(target);
            DisplayHost(target);
        }

        void DisplayOverview(bool focusCard){View.UpdateProcessIcons(null,DateTime.UtcNow);HideCollaboration(false);Mode(true);ShowOfferIndicator(false);Ui.Usage(Window,null);SetHeading("主机总览");Ui.Visible(Ui.Find<Border>(Window,"NoticeBox"),false);UpdateOverview(true);Ui.Find<ScrollViewer>(Window,"OverviewArea").ScrollToVerticalOffset(overviewOffset);if(ActiveTarget!=null&&focusCard)overview.Focus(ActiveTarget.Id);}
        void DisplayHost(HostTarget target){SetIconPrefetch(null);if(!ReferenceEquals(ActiveTarget,target))View.UpdateProcessIcons(null,DateTime.UtcNow);ActiveTarget=target;Mode(false);var history=History(target);var latest=history.Store.Read(false,DateTime.UtcNow);bool cached=RefreshAllowed&&latest.Frame!=null;
            bool prepared=cached && preparedSequence>=0 && View.History==history;
            if(!prepared)View.Select(history,cached);
            if(prepared||!cached)SetHeading(target.Name,prepared?View.Frame:null);
            long primed=preparedSequence;
            drawn=prepared?primed:-1;preparedSequence=-1;trendsAt=DateTime.MinValue;
            try{Save(Targets,target.Id);}catch(Exception e){ShowError(e.Message);}if(RefreshAllowed)RenderDetail(DateTime.UtcNow);
            page.UsePreparedBody(prepared && primed==drawn);
            RefreshProcessIcons(DateTime.UtcNow);
            if(IsCollaborationOpen&&!ReferenceEquals(collaborationView.Target,target))ShowCollaboration(target);
        }
        void UpdateOverview(bool force){if(updatingOverview)return;updatingOverview=true;try{overview.Update(Targets,Monitor,DateTime.UtcNow,interval,force);}finally{updatingOverview=false;}}
        void PrepareFirstDetail(HostTarget target) {
            prepareFirstDetail = Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(() => {
                prepareFirstDetail = null;
                if (disposed || !IsOverview || !RefreshAllowed || page.IsNavigating || View.History != null || !Targets.Contains(target)) return;
                var history = History(target);
                var now = DateTime.UtcNow;
                var snapshot = history.Store.Read(true,now);
                if (snapshot.Frame == null) return;
                // Prime the hidden charts and process rows with real cached data.
                View.Select(history,true);
                View.Update(snapshot.Frame,snapshot.ReceivedAt);
                View.Trends(snapshot,now,target.SampleInterval);
                preparedSequence = snapshot.Sequence;
                var detail = Ui.Find<Grid>(Window,"DataArea");
                detail.Visibility = Visibility.Visible;
                try {
                    detail.UpdateLayout();
                    page.PrepareBody(detail);
                } finally { detail.Visibility = Visibility.Hidden; }
            }));
        }
        internal void ShowOfferIndicator(bool offered) {
            var dot = Ui.Find<FrameworkElement>(Window,"CollaborationOfferDot");
            if ((dot.Visibility == Visibility.Visible) == offered) return;
            Ui.Visible(dot,offered);
            System.Windows.Automation.AutomationProperties.SetName(collaborationButton, offered ? "协作排队，轮到你接受使用" : "协作排队");
        }
        void RenderDetail(DateTime now){if(ActiveTarget==null)return;ShowOfferIndicator(Collaboration.CanAccept(ActiveTarget,now));int interval=ActiveTarget.SampleInterval;var history=History(ActiveTarget);var snap=history.Store.Read(false,now);if(snap.Sequence!=drawn||(now-trendsAt).TotalSeconds>=interval){snap=history.Store.Read(true,now);if(snap.Sequence!=drawn&&snap.Frame!=null){View.Update(snap.Frame,snap.ReceivedAt);SetHeading(ActiveTarget.Name,snap.Frame);}bool pulse=drawn>=0&&snap.Sequence>drawn&&snap.Status=="live";drawn=snap.Sequence;View.Trends(snap,now,interval,pulse);trendsAt=now;}string status=Ui.Status(ActiveTarget,snap,now,interval);View.ShowStatus(ActiveTarget,snap,status);Ui.Usage(Window,Collaboration.Usage(ActiveTarget,now,status=="已连接"));}
        public void Tick(){if(Closing||disposed)return;DateTime now=DateTime.UtcNow;Monitor.Tick(Targets,now);Collaboration.Tick(Targets);if(dialog!=null)dialog.Check();
            if(!RefreshAllowed||themeReveal.Active||windowResize.Active)return;RenderCount++;
            if(IsCollaborationOpen)collaborationView.Refresh();
            if((now-themeAt).TotalSeconds>=2){ApplyTheme();themeAt=now;}
            foreach(var t in Targets) {
                var snap=Monitor.Store(t).Read(false,now);
                if(IsOverview && View.History==null && prepareFirstDetail==null && snap.Frame!=null)PrepareFirstDetail(t);
                string status=Ui.Status(t,snap,now,interval);
                DateTime? retry=Monitor.RetryAt(t);
                int seconds=retry.HasValue?Math.Max(0,(int)Math.Ceiling((retry.Value-now).TotalSeconds)):-1;
                string color;
                switch(status) {
                    case "已连接": color="Positive"; break;
                    case "正在连接": color="SidebarConnecting"; break;
                    default: color="Offline"; break;
                }
                var brushColor=((SolidColorBrush)Window.Resources[color]).Color;
                string hex;
                if(!statusColors.TryGetValue(brushColor,out hex))statusColors[brushColor]=hex=brushColor.ToString();
                t.Status.Color=hex;
                t.Status.Refresh(t.Name,status,snap.Message,snap.Frame==null?DateTime.MinValue:snap.ReceivedAt,seconds);
            }
            if(dialog!=null){SetIconPrefetch(null);return;}
            if(IsOverview)UpdateOverview(false);else RenderDetail(now);
            RefreshProcessIcons(now);if(persistenceError!="")ShowError(persistenceError);
        }
        public void Rename(HostTarget target,string name){SetAppearance(target,name,target.SidebarName,target.SidebarIcon);}
        internal void SetAppearance(HostTarget target,string name,string shortName,string icon){
            var copy=target.Copy();
            copy.Name=HostSettings.DisplayName(name);
            copy.SidebarName=String.IsNullOrWhiteSpace(shortName)?"":HostSettings.DisplayName(shortName);
            copy.SidebarIcon=icon;
            Save(Targets.Select(t=>ReferenceEquals(t,target)?copy:t),Settings.LastTargetId);
            target.Name=copy.Name;target.SidebarName=copy.SidebarName;target.SidebarIcon=copy.SidebarIcon;
            Settings.Targets=Targets.ToArray();
            if(!IsOverview&&ReferenceEquals(ActiveTarget,target))SetHeading(copy.Name,View.Frame);
        }
        public void SetEnabled(HostTarget target,bool enabled){var copy=target.Copy();copy.Enabled=enabled;Save(Targets.Select(t=>ReferenceEquals(t,target)?copy:t),Settings.LastTargetId);target.Enabled=enabled;Settings.Targets=Targets.ToArray();string key=MonitorScheduler.Key(target);if(!enabled&&!Targets.Any(t=>t.Enabled&&MonitorScheduler.Key(t)==key)){Monitor.Stop(key);Monitor.Store(target).SetStatus("paused","");}if(enabled)Monitor.Reconnect(target);Tick();}
        public HostTarget Edit(HostTarget old,HostTarget replacement,bool connectionChanged=false){
            replacement.SampleInterval=old.SampleInterval;
            replacement.SidebarIcon=old.SidebarIcon;
            replacement.SidebarName=old.SidebarName;
            replacement=replacement.Copy();if(old.Kind=="manual"&&replacement.Kind=="manual")replacement.Id=old.Id;replacement.Enabled=old.Enabled;replacement=HostSettings.Normalize(new DashboardSettings{Targets=new[]{replacement}}).Targets[0];string oldKey=MonitorScheduler.Key(old),key=MonitorScheduler.Key(replacement);
            connectionChanged=connectionChanged||SshConnectionSettings.ConnectionChanged(old,replacement);
            if(Targets.Any(t=>!ReferenceEquals(t,old)&&(t.Id==replacement.Id||MonitorScheduler.Key(t)==key)))throw new InvalidOperationException("此主机已在列表中，请编辑已有主机。");
            Collaboration.MoveConnection(oldKey,key,()=>Save(Targets.Select(t=>ReferenceEquals(t,old)?replacement:t),Settings.LastTargetId==old.Id?replacement.Id:Settings.LastTargetId));int index=Targets.IndexOf(old);selecting=true;try{Targets[index]=replacement;}finally{selecting=false;}
            var previousDraft=ForgetCollaboration(old);
            if(previousDraft!=null&&oldKey==key&&!connectionChanged)collaborationDrafts[replacement.Id]=previousDraft;
            if(oldKey!=key){histories.Remove(old.Id);if(!Targets.Any(t=>t.Enabled&&MonitorScheduler.Key(t)==oldKey))Monitor.Stop(oldKey);if(!Targets.Any(t=>MonitorScheduler.Key(t)==oldKey))Monitor.Forget(oldKey);Monitor.Reconnect(replacement);}
            else if(connectionChanged){Monitor.Stop(oldKey);Monitor.Forget(oldKey);histories.Remove(old.Id);Collaboration.Link(replacement).Invalidate();}
            else{HostHistory h;if(histories.TryGetValue(old.Id,out h)){histories.Remove(old.Id);histories[replacement.Id]=h;}MonitorSession session;if(Monitor.Sessions.TryGetValue(key,out session))session.Target=replacement;}
            if(ReferenceEquals(ActiveTarget,old)){if(IsOverview)ActiveTarget=replacement;else Select(replacement);}Tick();return replacement;
        }
        public void Remove(HostTarget target){Save(Targets.Where(t=>!ReferenceEquals(t,target)),Settings.LastTargetId==target.Id?"":Settings.LastTargetId);selecting=true;try{Targets.Remove(target);}finally{selecting=false;}ForgetCollaboration(target);histories.Remove(target.Id);string key=MonitorScheduler.Key(target);if(!Targets.Any(t=>t.Enabled&&MonitorScheduler.Key(t)==key))Monitor.Stop(key);if(!Targets.Any(t=>MonitorScheduler.Key(t)==key))Monitor.Forget(key);if(ReferenceEquals(ActiveTarget,target)){ActiveTarget=null;ShowOverview();}Tick();}
        ContextMenu HostMenu(HostTarget target){var menu=new ContextMenu{Resources=Window.Resources};Action<string,Action> add=(label,action)=>{var item=new MenuItem{Header=label};item.Click+=(s,e)=>{try{action();}catch(Exception ex){ShowError(ex.Message);}};menu.Items.Add(item);};add("名称与图标",()=>EditAppearance(target));add(target.Enabled?"暂停监控":"启用监控",()=>SetEnabled(target,!target.Enabled));add("编辑连接",()=>OpenTargetEditor(target));menu.Items.Add(SamplingMenu(target));add("协作排队",()=>{page.Finish();ShowCollaboration(target);});add("移除主机",()=>{if(MessageBox.Show(Window,"移除“"+target.Name+"”？这只会从当前看板移除主机。","NodePerch",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Remove(target);});return menu;}
        void SetIconPrefetch(ProcessIconRequests requests) {
            if(ReferenceEquals(iconPrefetch,requests))return;
            if(iconPrefetch!=null)iconPrefetch.SetPrefetch(false);
            iconPrefetch=requests;
            if(requests!=null)requests.SetPrefetch(true);
        }
        void RefreshProcessIcons(DateTime now) {
            MonitorSession session;
            var target=ActiveTarget;
            if(IsOverview&&(target==null||!target.Enabled))
                target=Targets.FirstOrDefault(t=>t.Enabled&&t.Id==Settings.LastTargetId)??Targets.FirstOrDefault(t=>t.Enabled);
            var requests=FetchProcessIcons&&RefreshAllowed&&target!=null&&target.Enabled&&
                Monitor.Sessions.TryGetValue(MonitorScheduler.Key(target),out session)?session.Control.Icons:null;
            View.UpdateProcessIcons(IsOverview?null:requests,now);
            SetIconPrefetch(IsOverview?requests:null);
        }
        public Window Child(string resource){var w=(Window)Product.LoadView(resource);w.Owner=Window;if(w.Resources.Count==0)w.Resources=Window.Resources;else w.Resources.MergedDictionaries.Add(Window.Resources);w.Icon=Window.Icon;UiFocus.Attach(w);UiMotion.For(w);w.ContentRendered+=(s,e)=>DashboardTheme.Apply(w,Settings.Theme);return w;}
        public void SetSampleInterval(HostTarget target,int seconds){
            if(!new[]{2,5,10}.Contains(seconds))throw new ArgumentException("采样间隔须为 2、5 或 10 秒。");
            if(target.SampleInterval==seconds)return;var copy=target.Copy();copy.SampleInterval=seconds;
            Save(Targets.Select(t=>ReferenceEquals(t,target)?copy:t),Settings.LastTargetId);target.SampleInterval=seconds;Settings.Targets=Targets.ToArray();Monitor.SetInterval(target);Tick();
        }
        MenuItem SamplingMenu(HostTarget target){
            var menu=new MenuItem{Header="采样间隔"};foreach(int seconds in new[]{2,5,10}){int value=seconds;var item=new MenuItem{Header=seconds+" 秒"+(seconds==HostTarget.DefaultSampleInterval?"（默认）":""),IsCheckable=true,IsChecked=target.SampleInterval==seconds};
                item.Click+=(s,e)=>{try{SetSampleInterval(target,value);}catch(Exception ex){ShowError(ex.Message);}};menu.Items.Add(item);}
            return menu;
        }
        internal bool IsCollaborationOpen {get{return flyout.IsOpen&&flyoutAnchor==collaborationButton;}}
        internal void PositionCollaboration(){
            if(!flyout.IsOpen)return;
            double width=Math.Max(1,Math.Min(flyoutAnchor==aboutButton?480:416,collaborationLayer.ActualWidth-24));
            Point anchor=flyoutAnchor.IsVisible?flyoutAnchor.TranslatePoint(new Point(flyoutAnchor.ActualWidth,flyoutAnchor.ActualHeight),collaborationLayer):new Point(collaborationLayer.ActualWidth-24,56);
            double top=Math.Max(8,anchor.Y+6);
            Canvas.SetLeft(collaborationHost,Math.Max(12,Math.Min(anchor.X-width,collaborationLayer.ActualWidth-width-12)));
            Canvas.SetTop(collaborationHost,top);
            collaborationHost.Width=width;
            collaborationHost.Height=Math.Max(1,Math.Min(560,collaborationLayer.ActualHeight-top-12));
        }
        internal void HideCollaboration(bool restoreFocus){
            if(IsCollaborationOpen)HideFlyout(restoreFocus);
        }
        void HideFlyout(bool restoreFocus){
            flyout.Hide(false);
            if(restoreFocus){if(flyoutAnchor.IsVisible)flyoutAnchor.Focus();else Ui.Find<ListBox>(Window,"HostList").Focus();}
        }
        CollaborationView.Draft ForgetCollaboration(HostTarget target){
            CollaborationView.Draft draft;
            collaborationDrafts.TryGetValue(target.Id,out draft);
            collaborationDrafts.Remove(target.Id);
            if(collaborationView!=null&&ReferenceEquals(collaborationView.Target,target)){
                draft=collaborationView.SaveDraft();if(IsCollaborationOpen)flyout.Hide(true);if(ReferenceEquals(collaborationHost.Content,collaborationView.Root))collaborationHost.Content=null;collaborationView=null;
            }
            return draft;
        }
        public void ShowCollaboration(HostTarget target){
            if(target==null||!Targets.Contains(target))return;
            if(IsOverview||!ReferenceEquals(ActiveTarget,target)){
                Select(target);
                Window.UpdateLayout();
                if(IsCollaborationOpen&&ReferenceEquals(collaborationView.Target,target)){PositionCollaboration();return;}
            }
            bool keepMessages=IsCollaborationOpen&&collaborationView.Page==1;
            if(collaborationView==null||!ReferenceEquals(collaborationView.Target,target)){
                if(collaborationView!=null)collaborationDrafts[collaborationView.Target.Id]=collaborationView.SaveDraft();
                CollaborationView.Draft draft;collaborationDrafts.TryGetValue(target.Id,out draft);
                collaborationView=new CollaborationView(this,target,draft);
                collaborationDrafts.Remove(target.Id);
                if(keepMessages&&Collaboration.Link(target).Options.Enabled)collaborationView.Page=1;
            }
            flyoutAnchor=collaborationButton;flyout.Show(collaborationView.Root);PositionCollaboration();collaborationView.Refresh(false);
            var tabs=Ui.Find<TabControl>(collaborationView.Root,"CollabPages");
            ((TabItem)tabs.SelectedItem).Focus();
        }
        void EditAppearance(HostTarget target){
            if(target==null)return;
            if(addEntry.IsOpen)CloseEditor();
            if(dialog!=null)return;
            page.Finish();flyout.Hide(true);
            var root=(FrameworkElement)Product.LoadView("host_appearance.xaml");
            var name=Ui.Find<TextBox>(root,"DisplayNameInput");
            var caption=Ui.Find<TextBox>(root,"SidebarNameInput");
            var preview=Ui.Find<Image>(root,"AvatarPreview");
            var pick=Ui.Find<Button>(root,"PickAvatar");
            var reset=Ui.Find<Button>(root,"ClearAvatar");
            var error=Ui.Find<TextBlock>(root,"RenameError");
            Ui.Text(root,"TargetIdentity",target.Description);
            var defaultAvatar=Ui.Find<System.Windows.Shapes.Path>(root,"DefaultAvatar");
            var converter=(SidebarIconConverter)Window.FindResource("SidebarIconSource");
            name.Text=target.Name;caption.Text=target.SidebarName;
            string icon=target.SidebarIcon;
            Action refresh=()=>{
                preview.Source=(ImageSource)converter.Convert(icon,null,null,null);
                Ui.Visible(defaultAvatar,preview.Source==null);
                Ui.Visible(reset,preview.Source!=null);
                Ui.Visible(error,false);
            };
            refresh();
            pick.Click+=(s,e)=>{
                var picker=new OpenFileDialog{Title="选择主机图标",Filter="图片文件|*.png;*.jpg;*.jpeg;*.ico"};
                if(picker.ShowDialog(Window)!=true)return;
                try{icon=SidebarIconConverter.Import(picker.FileName);refresh();}
                catch(Exception){error.Text="图片无法读取，请换一张 PNG、JPG 或 ICO。";Ui.Visible(error,true);}
            };
            reset.Click+=(s,e)=>{if(reset.IsKeyboardFocused)pick.Focus();icon="";refresh();};
            Ui.Find<Button>(root,"SaveNameButton").Click+=(s,e)=>{
                try{SetAppearance(target,name.Text,caption.Text,icon);CloseEditor();}
                catch(Exception ex){error.Text=ex.Message;Ui.Visible(error,true);}
            };
            addEntry.ShowDirect(HostEditorAnchor(target),root,"名称与图标",name,selectInput:true);
        }
        void ShowAbout(){
            if(flyout.IsOpen && flyoutAnchor==aboutButton){HideFlyout(true);return;}
            if(aboutView==null){
                aboutView=(FrameworkElement)Product.LoadView("about.xaml");
                Ui.Find<Image>(aboutView,"ProductIcon").Source=Window.Icon;
                Ui.Text(aboutView,"ProductVersion","版本 "+Product.Version);
                Ui.Text(aboutView,"ProductAuthor","作者："+Product.Author);
                Ui.Text(aboutView,"LicenseSummary",Product.LicenseSummary);
                FormatLicense(Ui.Find<RichTextBox>(aboutView,"LicenseBody").Document);
                Ui.Find<Hyperlink>(aboutView,"RepositoryLink").RequestNavigate+=(s,e)=>{
                    e.Handled=true;
                    try {
                        var start=new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri){UseShellExecute=true};
                        using(System.Diagnostics.Process.Start(start)) {}
                    } catch(System.ComponentModel.Win32Exception) {
                        MessageBox.Show(Window,"无法打开浏览器。请在浏览器中访问 "+e.Uri.AbsoluteUri,"NodePerch",MessageBoxButton.OK,MessageBoxImage.Information);
                    }
                };
                Ui.Find<Button>(aboutView,"AboutClose").Click+=(s,e)=>HideFlyout(true);
            }
            flyoutAnchor=aboutButton;
            flyout.Show(aboutView);
            PositionCollaboration();
            Ui.Find<Button>(aboutView,"AboutClose").Focus();
        }
        static void FormatLicense(FlowDocument document) {
            var text=Product.ReadLicense().Replace("\r\n","\n").Replace('\r','\n').Trim();
            var sections=Regex.Split(text,@"\n(?:[ \t]*\n)+");
            document.Blocks.Clear();
            for(int i=0;i<sections.Length;i++){
                var paragraph=new Paragraph(new Run(Regex.Replace(sections[i],@"[ \t]*\n[ \t]*"," ")));
                paragraph.Margin=new Thickness(0,0,0,i==sections.Length-1?0:12);
                if(i==0){
                    paragraph.FontSize=16;
                    paragraph.FontWeight=FontWeights.SemiBold;
                    paragraph.Margin=new Thickness(0,0,0,4);
                }else if(i==1){
                    paragraph.FontSize=12;
                    paragraph.SetResourceReference(TextElement.ForegroundProperty,"Muted");
                }
                document.Blocks.Add(paragraph);
            }
        }
        void ToggleAddEntry(string name){
            if(addEntry.IsOpen){CloseEditor();return;}
            if(dialog!=null)return;
            if(demoMode){ShowError("本地演示只使用虚构主机，不提供真实 SSH 登录。");return;}
            page.Finish();flyout.Hide(true);
            addEntry.Show(Ui.Find<Button>(Window,name));
        }
        FrameworkElement OpenAddPane(int index){
            if(dialog==null)dialog=new TargetEditor(this,null,true);
            dialog.ShowCompactPage(index);
            return dialog.Root;
        }
        FrameworkElement HostEditorAnchor(HostTarget target){
            var list=Ui.Find<ListBox>(Window,"HostList");
            var row=list.ItemContainerGenerator.ContainerFromItem(target) as FrameworkElement;
            if(row!=null)return row;
            list.ScrollIntoView(target);
            list.UpdateLayout();
            return list.ItemContainerGenerator.ContainerFromItem(target) as FrameworkElement??list;
        }
        public TargetEditor OpenTargetEditor(HostTarget edit) {
            if(demoMode){ShowError("本地演示只使用虚构主机，不提供真实 SSH 登录。");return null;}
            if(addEntry.IsOpen)CloseEditor();
            if(dialog!=null)return dialog;
            page.Finish();
            flyout.Hide(true);
            if(edit!=null){
                dialog=new TargetEditor(this,edit,true);
                addEntry.ShowDirect(HostEditorAnchor(edit),dialog.Root,"编辑连接",Ui.Find<TextBox>(dialog.Root,"AddressInput"),
                    Ui.Find<Button>(dialog.Root,"BackButton"));
                return dialog;
            }
            editorOrigin=Keyboard.FocusedElement;
            dialog=new TargetEditor(this,null);
            var host=Ui.Find<ContentControl>(Window,"ConnectionPage");
            host.Content=dialog.Root;
            Ui.Find<Grid>(Window,"DashboardPage").Visibility=Visibility.Hidden;
            host.Visibility=Visibility.Visible;
            MarkDestination(null);
            host.UpdateLayout();
            Ui.Find<Button>(dialog.Root,"BackButton").Focus();
            return dialog;
        }
        void CloseEditor() {
            if(dialog!=null&&dialog.Saving)return;
            if(addEntry.IsOpen){
                addEntry.Hide();
                if(dialog!=null){dialog.Release();dialog=null;}
                return;
            }
            if(dialog==null)return;
            dialog.Release();
            dialog=null;
            var host=Ui.Find<ContentControl>(Window,"ConnectionPage");
            host.Visibility=Visibility.Collapsed;
            host.Content=null;
            Ui.Find<Grid>(Window,"DashboardPage").Visibility=Visibility.Visible;
            MarkDestination(IsOverview?null:ActiveTarget);
            if(editorOrigin!=null)Keyboard.Focus(editorOrigin);
            editorOrigin=null;
        }
        public void Run(){lifetime=new DashboardLifetime(lifetimeState,timer,()=>{timer.Stop();Monitor.Dispose();},()=>{drawn=-1;trendsAt=themeAt=DateTime.MinValue;Tick();});timer.Start();try{lifetime.Run();}finally{Dispose();}}
        public void Exit(){if(lifetime!=null)lifetime.Exit();else{lifetimeState["Closing"]=true;Window.Close();Dispose();}}
        public void Dispose(){if(disposed)return;disposed=true;sidebarOrder.Reset();windowResize.Cancel();themeReveal.Clear();page.Cancel();timer.Stop();if(dialog!=null){dialog.Release();dialog=null;}flyout.Hide(true);View.StopPulses();try{Monitor.Dispose();}finally{if(lifetime!=null)lifetime.Dispose();}}

        public sealed class TargetEditor : IDisposable {
            readonly DashboardController app;readonly HostTarget edit;public readonly FrameworkElement Root;
            readonly ToggleButton sync;
            readonly Button submit;
            readonly DispatcherTimer confirmSpin=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(320)};
            HostTarget[] discovered=new HostTarget[0];HostTarget candidate;MonitorSession session;bool owns,connecting,success;long baseline;
            HostTarget displayed;SshConfigEdit configEdit;bool loading,saving,disposed,confirming;
            HostTrustRequest shownTrust;
            readonly bool compact;
            bool discovering,discoveryStarted;
            internal TargetEditor(DashboardController app,HostTarget edit,bool compact=false){
                this.app=app;this.edit=edit;this.compact=compact;
                Root=(FrameworkElement)Product.LoadView("add_target.xaml");
                sync=Ui.Find<ToggleButton>(Root,"SyncSshConfig");
                submit=Ui.Find<Button>(Root,"ConnectTargetButton");
                if(edit!=null){
                    Ui.Visible(sync,edit.Kind=="ssh");
                    sync.Checked+=(s,e)=>ShowConfirmation();
                    sync.Unchecked+=(s,e)=>ShowConfirmation();
                    confirmSpin.Tick+=(s,e)=>{confirmSpin.Stop();UpdateSubmit();};
                    foreach(var field in new[]{"NameInput","AddressInput","UserInput","PortInput","IdentityInput"})
                        Ui.Find<TextBox>(Root,field).TextChanged+=(s,e)=>{if(confirming)SetConfirmation(false);};
                }
                var tabs=Ui.Find<TabControl>(Root,"TargetTabs");
                tabs.SizeChanged+=(s,e)=>{tabs.TabStripPlacement=tabs.ActualWidth<580?Dock.Top:Dock.Left;};
                if(compact)ConfigureCompactPage();
                else Refresh();
                Ui.Find<TextBox>(Root,"SshSearch").TextChanged+=(s,e)=>Search();Ui.Find<Button>(Root,"RefreshSshButton").Click+=(s,e)=>Refresh();
                Ui.Find<Button>(Root,"BrowseKeyButton").Click+=(s,e)=>{var picker=new OpenFileDialog{Title="选择 SSH 私钥文件",Filter="所有文件|*.*",CheckFileExists=true};if(picker.ShowDialog(app.Window)==true)Ui.Find<TextBox>(Root,"IdentityInput").Text=picker.FileName;};
                submit.Click+=(s,e)=>SaveOrConnect();
                Ui.Find<Button>(Root,"BackButton").Click+=(s,e)=>Close();
                Ui.Find<Button>(Root,"ApproveTrust").Click+=(s,e)=>{
                    var request=shownTrust;
                    if(session!=null&&request!=null&&ReferenceEquals(session.Control.PendingTrust,request))
                        request.Decision.TrySetResult(true);
                    ShowTrust(null);
                };
                if(edit!=null){Ui.Text(Root,"TargetDialogTitle","编辑连接");((TabItem)tabs.Items[0]).Visibility=Visibility.Collapsed;Ui.Text(Root,"ManualTabTitle","连接信息");System.Windows.Automation.AutomationProperties.SetName((TabItem)tabs.Items[1],"连接信息");tabs.SelectedIndex=1;Fill(edit);loading=true;Busy(true);Root.Dispatcher.BeginInvoke(new Action(LoadConnection));}
                else if(!compact&&discovered.Length==0)tabs.SelectedIndex=1;
            }
            void Fill(HostTarget value){foreach(var pair in new Dictionary<string,string>{{"NameInput",value.Name},{"AddressInput",value.Address},{"UserInput",value.User},{"PortInput",value.Port.ToString()},{"IdentityInput",value.IdentityFile}})Ui.Find<TextBox>(Root,pair.Key).Text=pair.Value;}
            internal void ShowCompactPage(int index){
                Ui.Find<TabControl>(Root,"TargetTabs").SelectedIndex=index;
                Ui.Visible(Ui.Find<TextBlock>(Root,"DialogError"),false);
                if(index==0&&!discoveryStarted)Refresh();
            }
            void ConfigureCompactPage(){
                Ui.Find<TabControl>(Root,"TargetTabs").Template=(ControlTemplate)Root.FindResource("EntryPage");
                Ui.Find<Grid>(Root,"EditorBody").Margin=new Thickness(0);
                foreach(var name in new[]{"EditorSurface","EditorGrain","EditorHeading"})
                    Ui.Find<FrameworkElement>(Root,name).Visibility=Visibility.Collapsed;
                var button=Ui.Find<Button>(Root,"ConnectTargetButton");
                button.SetResourceReference(FrameworkElement.StyleProperty,"CompactPrimaryAction");
                button.ContentTemplate=(DataTemplate)Root.FindResource("CompactConnectIcon");
                var binding=new Binding("Content"){Source=button};
                button.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,binding);
                if(edit!=null)return;
                var notice=Ui.Find<TextBlock>(Root,"DiscoveryNotice");
                Grid.SetRow(notice,1);
                notice.HorizontalAlignment=HorizontalAlignment.Center;
                notice.VerticalAlignment=VerticalAlignment.Center;
                notice.IsHitTestVisible=false;
                Ui.Find<ListBox>(Root,"SshList").Height=48;
                button.Content="连接并添加主机";
            }
            async void LoadConnection(){
                if(disposed)return;
                loading=true;Busy(true);
                try{
                    var resolved=await Task.Run(()=>SshConnectionSettings.Resolve(edit));if(disposed)return;displayed=resolved;Fill(resolved);
                    if(edit.Kind=="ssh"){
                        try{configEdit=await Task.Run(()=>OpenConfigEdit());}
                        catch(Exception e){if(!disposed){
                            System.Windows.Automation.AutomationProperties.SetHelpText(sync,e.Message);
                        }}
                    }
                }catch(Exception e){if(!disposed)Error(e.Message);}
                finally{loading=false;if(!disposed)Busy(false);}
            }
            static string DefaultSshConfig(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ssh","config");}
            SshConfigEdit OpenConfigEdit(){
                string source=edit.Source;
                if(String.IsNullOrEmpty(source)){
                    var found=HostSettings.Discover(DefaultSshConfig()).FirstOrDefault(t=>String.Equals(t.Alias,edit.Alias,StringComparison.OrdinalIgnoreCase));
                    if(found!=null)source=found.Source;
                }
                if(String.IsNullOrEmpty(source))throw new IOException("未找到原 SSH 配置文件，仍可仅在 NodePerch 中修改。");
                return new SshConfigEdit(source,edit.Alias);
            }
            async void SaveOrConnect(){
                if(loading||saving||connecting||disposed)return;
                try{
                    if(app.configError!="")throw new IOException(app.configError);HostTarget target=Read();
                    if(edit==null){Begin(target);return;}
                    bool changed=SshConnectionSettings.ConnectionChanged(edit,target);
                    if(!changed&&target.Name==edit.Name){Close();return;}
                    bool canSync=changed&&configEdit!=null&&target.Overrides!=null;
                    if(canSync&&!confirming){SetConfirmation(true);return;}
                    SetConfirmation(false);
                    if(changed){
                        target.SampleInterval=edit.SampleInterval;
                        candidate=target;
                        session=app.Monitor.ValidateConnection(target);
                        Busy(true);
                    }else await SaveEdits(target,false);
                }catch(Exception e){Cancel();Error(e.Message);}
            }
            async Task SaveEdits(HostTarget target,bool changed){
                SshConfigEdit synced=null;
                try{
                    if(changed&&edit.Kind=="ssh"&&sync.IsChecked==true&&target.Overrides!=null){
                        if(configEdit==null)throw new IOException("未找到可写入的 SSH 配置，请关闭同步后保存。");
                        saving=true;Busy(true);synced=configEdit;
                        await Task.Run(()=>{synced.Apply(target);synced.Verify(target);});
                        target.Overrides=null;changed=true;
                    }
                    if(disposed){if(synced!=null)synced.Restore();return;}
                    app.Edit(edit,target,changed);success=true;saving=false;Close();
                }catch(Exception e){
                    string message=e.Message;if(synced!=null)try{synced.Restore();}catch(Exception restore){message+="\n"+restore.Message;}
                    saving=false;Cancel();Error(message);
                }
            }
            void SetConfirmation(bool active){
                confirming=active;
                confirmSpin.Stop();
                if(active){
                    Ui.Visible(Ui.Find<TextBlock>(Root,"DialogError"),false);
                    if(Root.IsVisible&&SystemParameters.ClientAreaAnimation)confirmSpin.Start();
                }
                ShowConfirmation();
                UpdateSubmit();
            }
            void ShowConfirmation(){
                var status=Ui.Find<TextBlock>(Root,"SshSyncStatus");
                Ui.Visible(status,confirming);
                if(confirming)status.Text=sync.IsChecked==true?"将同步写入 SSH 配置":"是否同步到 SSH？默认仅本地保存";
            }
            void UpdateSubmit(){
                submit.Content=connecting?(loading?"正在读取…":saving?"正在保存…":"正在连接…"):
                    confirming?"确认保存":edit!=null?"保存连接设置":compact?"连接并添加主机":"添加并连接";
                if(edit!=null&&compact){
                    string icon=confirmSpin.IsEnabled||(connecting&&!loading)?"CompactSpinnerIcon":confirming?"CompactConfirmIcon":"CompactConnectIcon";
                    submit.ContentTemplate=(DataTemplate)Root.FindResource(icon);
                }
            }
            void Search(){
                string term=Ui.Find<TextBox>(Root,"SshSearch").Text.Trim();
                var matches=discovered.Where(t=>t.Name.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                var list=Ui.Find<ListBox>(Root,"SshList");
                var previous=list.SelectedItem as HostTarget;
                // Reserve the rows for the unfiltered list, including the selected row's source.
                if(compact)list.Height=Math.Min(142,Math.Max(48,discovered.Length*33.0+20));
                list.ItemsSource=matches;
                list.SelectedItem=matches.FirstOrDefault(t=>previous!=null&&t.Id==previous.Id);
                Ui.Text(Root,"DiscoveryNotice",discovered.Length==0?"未找到 SSH 配置，请切换到手动添加。":matches.Length==0?"没有匹配的主机":"");
            }
            void Refresh(){
                if(discovering)return;
                string file=DefaultSshConfig();
                if(compact){
                    discoveryStarted=discovering=true;
                    var dispatcher=Root.Dispatcher;
                    Task.Run(()=>HostSettings.Discover(file)).ContinueWith(result=>dispatcher.BeginInvoke(new Action(()=>{
                        discovering=false;
                        if(result.IsFaulted){if(!disposed)Error(result.Exception.GetBaseException().Message);}
                        else if(!disposed){discovered=result.Result;Search();}
                    })));
                    return;
                }
                try{
                    discovered=HostSettings.Discover(file);
                    Search();
                }catch(Exception e){if(!disposed)Ui.Text(Root,"DiscoveryNotice",e.Message);}
            }
            HostTarget Read(){if(edit!=null){if(displayed==null)throw new IOException("尚未读取到连接信息，请关闭后重试。");return SshConnectionSettings.Edited(edit,displayed,Ui.Find<TextBox>(Root,"NameInput").Text,Ui.Find<TextBox>(Root,"AddressInput").Text,Ui.Find<TextBox>(Root,"UserInput").Text,Ui.Find<TextBox>(Root,"PortInput").Text,Ui.Find<TextBox>(Root,"IdentityInput").Text);}if(Ui.Find<TabControl>(Root,"TargetTabs").SelectedIndex==0){var t=Ui.Find<ListBox>(Root,"SshList").SelectedItem as HostTarget;if(t==null)throw new InvalidOperationException("请选择一个 SSH 主机。");return t.Copy();}return HostSettings.Manual(Ui.Find<TextBox>(Root,"NameInput").Text,Ui.Find<TextBox>(Root,"AddressInput").Text,Ui.Find<TextBox>(Root,"UserInput").Text,Ui.Find<TextBox>(Root,"PortInput").Text,Ui.Find<TextBox>(Root,"IdentityInput").Text,false);}
            void Busy(bool value){
                connecting=value;
                Ui.Find<TabControl>(Root,"TargetTabs").IsEnabled=!value;
                bool ready=!value&&(edit==null||displayed!=null);
                submit.IsEnabled=ready;
                UpdateSubmit();
                sync.IsEnabled=ready&&configEdit!=null;
                Ui.Find<Button>(Root,"BackButton").IsEnabled=!saving;
                var progress=Ui.Find<TextBlock>(Root,"DialogProgress");
                if(value){
                    Ui.Visible(Ui.Find<TextBlock>(Root,"DialogError"),false);
                    progress.Text=loading?"正在读取连接信息…":saving?"正在同步 SSH 配置…":"等待首份采样…";
                }
                Ui.Visible(progress,value);
            }
            public void Begin(HostTarget target){string key=MonitorScheduler.Key(target);candidate=app.Targets.FirstOrDefault(t=>MonitorScheduler.Key(t)==key)??target;baseline=app.Monitor.Store(candidate).Read(false,DateTime.UtcNow).Sequence;owns=!app.Monitor.Sessions.ContainsKey(key);session=app.Monitor.Ensure(candidate,true);Busy(true);}
            public void Check(){if(disposed||success||!connecting||session==null)return;
                var request=session.Control.PendingTrust;
                ShowTrust(request!=null&&!request.Decision.Task.IsCompleted?request:null);
                var snap=session.Cache.Read(false,DateTime.UtcNow);
                if(edit!=null){
                    if(snap.Frame!=null){
                        session.RequestStop();session=null;
                        var validated=candidate;
                        Root.Dispatcher.BeginInvoke(new Action(async ()=>{
                            if(!disposed)await SaveEdits(validated,SshConnectionSettings.ConnectionChanged(edit,validated));
                        }));
                    }else if(snap.Status=="error"||snap.Status=="disconnected"||session.Worker.IsCompleted){
                        Cancel();Error(String.IsNullOrEmpty(snap.Message)?"连接未返回采样，请检查设置后重试。":snap.Message);
                    }
                    return;
                }
                if(snap.Frame!=null&&(snap.Sequence>baseline||(!owns&&snap.Status=="live"))){try{var copy=candidate.Copy();copy.Enabled=true;bool exists=app.Targets.Contains(candidate);app.Save(exists?app.Targets.Select(t=>ReferenceEquals(t,candidate)?copy:t):app.Targets.Concat(new[]{copy}),candidate.Id);candidate.Enabled=true;if(!exists)app.Targets.Add(candidate);app.Settings.Targets=app.Targets.ToArray();success=true;Close();app.Select(candidate);}catch(Exception e){Cancel();Error(e.Message);}}else if(snap.Status=="error"||snap.Status=="disconnected"){Cancel();Error(snap.Message);}}
            void Error(string message){
                var error=Ui.Find<TextBlock>(Root,"DialogError");
                error.Text=String.Join(" ",message.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
                Ui.Visible(Ui.Find<TextBlock>(Root,"DialogProgress"),false);
                Ui.Visible(error,true);
            }
            void ShowTrust(HostTrustRequest request){
                if(ReferenceEquals(shownTrust,request))return;
                shownTrust=request;
                bool show=request!=null;
                Ui.Visible(Ui.Find<StackPanel>(Root,"TrustPanel"),show);
                Ui.Visible(Ui.Find<TabControl>(Root,"TargetTabs"),!show);
                Ui.Visible(Ui.Find<Border>(Root,"ConnectionActions"),!show);
                if(show){
                    Ui.Text(Root,"TrustEndpoint","主机 "+request.Address+"　端口 "+request.Port);
                    Ui.Text(Root,"TrustFingerprint",request.Fingerprint);
                }
            }
            public void Cancel(){if(success)return;ShowTrust(null);if(edit!=null){if(session!=null)session.RequestStop();SetConfirmation(false);}else if(owns&&session!=null){string key=session.Key;MonitorSession current;if(app.Monitor.Sessions.TryGetValue(key,out current)&&ReferenceEquals(session,current))app.Monitor.Stop(key);if(candidate!=null&&!candidate.Enabled)session.Cache.SetStatus("paused","");if(candidate!=null&&!app.Targets.Contains(candidate))app.Monitor.Forget(key);}session=null;owns=false;Busy(false);}
            internal bool Saving {get{return saving;}}
            public void Close(){if(!disposed&&!saving)app.CloseEditor();}
            public void Dispose(){Close();}
            internal void Release(){if(disposed)return;disposed=true;Cancel();}
        }
    }
}
