using System;using System.IO;using System.Threading;using System.Linq;
using System.Windows;using System.Windows.Controls;using System.Windows.Input;using System.Windows.Media;using System.Windows.Media.Imaging;using System.Windows.Threading;
using NodePerchApp;
class UiFeedbackTests {
 sealed class IdleTransport:IResourceTransport {public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> f,Action<string,string> s,string p){while(!c.Stop)Thread.Sleep(20);}}
 static int checks;static string folder;
 static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
 static void Pump(int ms=20){var until=DateTime.UtcNow.AddMilliseconds(ms);do{var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(5);}while(DateTime.UtcNow<until);}
 static void PumpUntil(Func<bool> ready,int timeoutMs){
  var wait=System.Diagnostics.Stopwatch.StartNew();
  while(!ready()&&wait.ElapsedMilliseconds<timeoutMs)Pump(5);
 }
 static void WaitForPresentation(Func<bool> ready,int timeoutMs){
  var loop=new DispatcherFrame();
  var timeout=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(timeoutMs)};
  timeout.Tick+=(s,e)=>loop.Continue=false;
  EventHandler rendered=(s,e)=>{if(ready())loop.Continue=false;};
  CompositionTarget.Rendering+=rendered;timeout.Start();
  try{if(!ready())Dispatcher.PushFrame(loop);}finally{timeout.Stop();CompositionTarget.Rendering-=rendered;}
 }
 static void Shot(Window window,string name){Pump(320);MotionShot(window,name);}
 static void CheckCompactFilter(DashboardController app,FrameworkElement root,Border plate){
  var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
  var dialog=typeof(DashboardController).GetField("dialog",flags).GetValue(app);
  var discovering=dialog.GetType().GetField("discovering",flags);
  PumpUntil(()=>!(bool)discovering.GetValue(dialog),2000);
  var hosts=Enumerable.Range(1,7).Select(i=>new HostTarget{Id="ssh:demo-"+i,Name="demo-"+i,Alias="demo-"+i,Kind="ssh"}).ToArray();
  var source=dialog.GetType().GetField("discovered",flags);
  var search=Ui.Find<TextBox>(root,"SshSearch");var list=Ui.Find<ListBox>(root,"SshList");
  var plug=Ui.Find<Button>(root,"ConnectTargetButton");var notice=Ui.Find<TextBlock>(root,"DiscoveryNotice");
  source.SetValue(dialog,hosts);search.Text="demo";Pump(300);
  double initialHeight=plate.ActualHeight;
  var top=search.TranslatePoint(new Point(),app.Window);var bottom=plug.TranslatePoint(new Point(),app.Window);
  double travel=0;
  EventHandler observe=(s,e)=>{
   travel=Math.Max(travel,(search.TranslatePoint(new Point(),app.Window)-top).Length);
   travel=Math.Max(travel,(plug.TranslatePoint(new Point(),app.Window)-bottom).Length);
   travel=Math.Max(travel,Math.Abs(plate.ActualHeight-initialHeight));
  };
  CompositionTarget.Rendering+=observe;
  try{
   foreach(string term in new[]{"demo-3","absent","","demo-7","absent"}){
    search.Text=term;Pump(90);observe(null,EventArgs.Empty);
   }
   Check(list.Items.Count==0&&notice.IsVisible&&Math.Abs(notice.TranslatePoint(new Point(0,notice.ActualHeight/2),list).Y-list.ActualHeight/2)<2,"empty notice stays in the middle of the results");
   search.Clear();Pump(220);
   Console.WriteLine("SSH filter maximum displacement: "+travel+" DIP");
   Check(list.Items.Count==7&&travel<1,"search, panel and plug stay fixed across zero, one and all results");
  }finally{CompositionTarget.Rendering-=observe;}
  source.SetValue(dialog,hosts.Take(1).ToArray());search.Text="demo";Pump(220);
  Check(plate.ActualHeight<initialHeight-40&&list.Items.Count==1,"a one-host configuration uses a shorter panel");
 }
 static void MotionShot(Window window,string name){window.UpdateLayout();var content=(FrameworkElement)window.Content;var bitmap=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){var bounds=new Rect(0,0,content.ActualWidth,content.ActualHeight);dc.DrawRectangle((Brush)window.Resources["Bg"],null,bounds);dc.DrawRectangle(new VisualBrush(content),null,bounds);}bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(Path.Combine(folder,name+".png")))encoder.Save(stream);}
 static object Frame(string host="两张显卡测试主机"){return Fields.Object("host",host,"updated",DateTimeOffset.Now.ToString("o"),"cpu",28,"memory",Fields.Object("available",42.5,"total",64),"gpus",new[]{Fields.Object("index",0,"name","NVIDIA GeForce RTX 3080","util",30,"free",5120,"total",10240,"jobs",new object[0]),Fields.Object("index",1,"name","NVIDIA GeForce RTX 5080","util",72,"free",8192,"total",16384,"jobs",new object[0])},"processes",new object[0]);}
 static T FindDescendant<T>(DependencyObject root) where T:DependencyObject {
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
   var child=VisualTreeHelper.GetChild(root,i);
   var match=child as T??FindDescendant<T>(child);if(match!=null)return match;
  }
  return null;
 }
 static T HostPart<T>(ListBoxItem row,string name) where T:FrameworkElement {
  var presenter=FindDescendant<ContentPresenter>(row);
  return (T)presenter.ContentTemplate.FindName(name,presenter);
 }
 static double Linear(byte c){double x=c/255.0;return x<=0.04045?x/12.92:Math.Pow((x+0.055)/1.055,2.4);}
 static double Lum(Color c){return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);}
 static double Ratio(Window w,string a,string b){double x=Lum(((SolidColorBrush)w.Resources[a]).Color),y=Lum(((SolidColorBrush)w.Resources[b]).Color);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
 static double Center(FrameworkElement element,Window window){return element.TranslatePoint(new Point(element.ActualWidth/2,0),window).X;}
 [System.Runtime.InteropServices.DllImport("gdi32")]static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
 [System.Runtime.InteropServices.DllImport("gdi32")]static extern bool DeleteObject(IntPtr item);
 [System.Runtime.InteropServices.DllImport("gdi32")]static extern bool PtInRegion(IntPtr region,int x,int y);
 [System.Runtime.InteropServices.DllImport("user32")]static extern int GetWindowRgn(IntPtr hwnd,IntPtr region);
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
 static int Hit(Window w, Point point){
  var p=w.PointToScreen(point);
  return SendMessage(new System.Windows.Interop.WindowInteropHelper(w).Handle,0x84,IntPtr.Zero,new IntPtr(((int)p.X&65535)|((int)p.Y<<16))).ToInt32();
 }
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
 struct NativeBounds {public int Left,Top,Right,Bottom;}
 [System.Runtime.InteropServices.DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd,out NativeBounds bounds);
 [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetCapture();
 delegate bool EnumWindow(IntPtr hwnd,IntPtr data);
 [System.Runtime.InteropServices.DllImport("user32")] static extern bool EnumThreadWindows(uint id,EnumWindow callback,IntPtr data);
 [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint GetCurrentThreadId();
 [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetWindow(IntPtr hwnd,int relation);
 [System.Runtime.InteropServices.DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
 [System.Runtime.InteropServices.DllImport("gdi32")] static extern int GetRgnBox(IntPtr region,out NativeBounds bounds);
 static IntPtr FindResizeFrame(IntPtr owner,NativeBounds target,bool filled){
  IntPtr match=IntPtr.Zero;
  EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr hwnd,IntPtr unused){
   NativeBounds rect;
   if(GetWindow(hwnd,4)!=owner||!IsWindowVisible(hwnd)||!GetWindowRect(hwnd,out rect))return true;
   var region=CreateRectRgn(0,0,0,0);
   try{
    NativeBounds box;
    if(GetWindowRgn(hwnd,region)>0&&GetRgnBox(region,out box)>1&&
           box.Left+rect.Left==target.Left&&box.Top+rect.Top==target.Top&&
           box.Right+rect.Left==target.Right&&box.Bottom+rect.Top==target.Bottom&&
           PtInRegion(region,(box.Left+box.Right)/2,(box.Top+box.Bottom)/2)==filled)match=hwnd;
   }
   finally{DeleteObject(region);}
   return match==IntPtr.Zero;
  },IntPtr.Zero);
  return match;
 }
 static void CheckOverviewLift(Window window, Button card) {
  var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
  var press=(DependencyPropertyKey)typeof(System.Windows.Controls.Primitives.ButtonBase).GetField("IsPressedPropertyKey",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
  var face=(OverviewCardFace)card.Template.FindName("CardFrame",card);
  var shadow=(Border)card.Template.FindName("ContactShadow",card);
  var lift=(TranslateTransform)face.RenderTransform;
  var bounds=card.RenderSize;
  foreach(string theme in new[]{"light","dark"}){
   DashboardTheme.Apply(window,theme);
   card.SetValue(hover,true);Pump(340);
   Check(Math.Abs(lift.Y+5)<.01&&shadow.Opacity==1&&face.BorderBrush!=window.Resources["Accent"],"soft lift and contact shadow without pointer outline "+theme);
   Check(face.TranslatePoint(new Point(),card).Y>=0&&card.RenderSize==bounds,"lift fits inside the unchanged card hit area "+theme);
   card.SetValue(press,true);Pump(150);Check(lift.Y==0,"press settles flush "+theme);
   card.SetValue(press,false);Pump(35);card.SetValue(hover,false);Pump(40);card.SetValue(hover,true);Pump(340);
   Check(lift.Y==-5,"re-entering during descent settles at hover height "+theme);
   card.SetValue(hover,false);Pump(340);Check(lift.Y==0&&!lift.HasAnimatedProperties&&shadow.Opacity==0,"leaving restores rest and releases the clock "+theme);
  }
 }
 static void CheckPickerHeaders(Window window,string theme) {
  var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
  foreach(string id in new[]{"GpuPicker","ProcessFilter","CpuProcessFilter"}) {
   var picker=Ui.Find<ComboBox>(window,id);
   var header=(Grid)picker.Parent;
   var corner=Ui.Find<System.Windows.Shapes.Path>(window,id+"Corner");
   var previous=picker.SelectedIndex;
   UiFocus.SetKeyboardNavigation(window,false);
   header.SetValue(hover,true);Pump(260);
   Check(picker.Opacity==1&&corner.Opacity==0&&((SolidColorBrush)header.Background).Color.A==0,"entire title row reveals "+id+" "+theme);
   picker.IsDropDownOpen=true;header.SetValue(hover,false);Pump(260);
   Check(picker.IsDropDownOpen&&picker.Opacity==1,"popup stays visible off the header "+id+" "+theme);
   picker.SelectedIndex=1;picker.IsDropDownOpen=false;header.SetValue(hover,false);Pump(280);
   Check(picker.SelectedIndex==1&&picker.Opacity==0&&corner.Opacity==1&&corner.IsVisible,"non-default choice collapses to its corner "+id+" "+theme);
   picker.Focus();UiFocus.SetKeyboardNavigation(window,true);Pump(260);
   Check(picker.IsKeyboardFocusWithin&&picker.Opacity==1,"keyboard focus reveals "+id+" "+theme);
   UiFocus.SetKeyboardNavigation(window,false);picker.SelectedIndex=previous;header.ClearValue(hover);
  }
 }
 static IntPtr Packed(int x,int y){return new IntPtr((x&65535)|(y<<16));}
 static System.Windows.Shapes.Path HostLight(ListBox list,HostTarget target) {
  var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(target);
  var outline=FindDescendant<System.Windows.Shapes.Path>(row);
  return ((Grid)outline.Parent).Children.OfType<System.Windows.Shapes.Path>().Single(p=>p.Name=="HostScreenLight");
 }
 static void CheckSelectionLight(DashboardController app,HostTarget a,HostTarget b) {
  var w=app.Window;
  var list=Ui.Find<ListBox>(w,"HostList");
  var overview=Ui.Find<System.Windows.Shapes.Path>(w,"OverviewIconLight");
  var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
  var press=(DependencyPropertyKey)typeof(System.Windows.Controls.Primitives.ButtonBase).GetField("IsPressedPropertyKey",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
  foreach(string theme in new[]{"light","dark"}){
   DashboardTheme.Apply(w,theme);app.ShowOverview();PumpUntil(()=>overview.Opacity==1&&!overview.HasAnimatedProperties,800);
   var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(a);
   var nav=(NavigationButton)row.Template.FindName("HostRowButton",row);
   var first=HostLight(list,a);var second=HostLight(list,b);
   Check(w.FindName("SidebarMarkLayer")==null&&overview.Opacity==1&&first.Opacity==0&&second.Opacity==0&&overview.Fill==w.Resources["Accent"],"overview alone fills all four tiles "+theme);
   nav.SetValue(hover,true);nav.SetValue(press,true);Pump(90);
   Check(list.SelectedItem==null&&overview.Opacity==1&&first.Opacity==0,"press keeps the previous icon lit "+theme);
   nav.SetValue(hover,false);nav.SetValue(press,false);Pump(100);
   Check(app.IsOverview&&overview.Opacity==1&&first.Opacity==0,"cancelled press preserves the overview light "+theme);
   typeof(NavigationButton).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(nav,null);
   PumpUntil(()=>first.Opacity>.01&&overview.Opacity<.99,300);
   double mid=first.Opacity;
   Check(mid>0&&mid<1&&overview.Opacity>0&&overview.Opacity<1,"incoming and outgoing icons crossfade "+theme);
   app.Select(b);
   Check(Math.Abs(first.Opacity-mid)<.01,"interrupted fade starts at the visible opacity "+theme);
   PumpUntil(()=>second.Opacity==1&&first.Opacity==0&&overview.Opacity==0,800);
   Check(app.ActiveTarget==b&&second.Fill==w.Resources["Accent"]&&first.Opacity==0&&second.Opacity==1&&overview.Opacity==0,"only the last selected computer stays lit "+theme);
   Ui.Find<Button>(w,"ToggleSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(340);
   var selectedRow=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(b);
   var compact=HostPart<TextBlock>(selectedRow,"CompactHostCaption");
   var screen=HostPart<System.Windows.Shapes.Path>(selectedRow,"HostScreenLight");
   Check(app.Settings.Collapsed&&compact.Text==b.ShortName&&screen.Opacity==1&&compact.Opacity==screen.Opacity&&compact.Foreground==w.Resources["Accent"]&&
     compact.TranslatePoint(new Point(),selectedRow).Y>=screen.TranslatePoint(new Point(0,screen.ActualHeight),selectedRow).Y,"selected short name sits below the lit monitor "+theme);
   var dock=FindDescendant<SidebarDock>(w);var label=Ui.Find<Border>(w,"SidebarHostLabel");
   var caption=(TextBlock)label.Child;var overviewButton=Ui.Find<Button>(w,"OverviewButton");
   Check(FindDescendant<TextBlock>(FindDescendant<SidebarTile>(overviewButton))==null,"collapsed overview has only its four-square icon "+theme);
   var tile=FindDescendant<SidebarTile>(selectedRow);
   var scale=(ScaleTransform)((TransformGroup)tile.RenderTransform).Children[0];
   UiFocus.SetKeyboardNavigation(w,true);selectedRow.Focus();PumpUntil(()=>label.IsVisible&&caption.Text==b.Name&&scale.ScaleX>1.11,700);
   Check(label.IsVisible&&caption.Text==b.Name&&label.CornerRadius.TopLeft==8&&label.BorderThickness.Left==0&&scale.ScaleX>1.11,"compact keyboard focus reveals the host label and magnifies the tile "+theme+" (visible="+label.IsVisible+", label="+caption.Text+", scale="+scale.ScaleX+", focused="+selectedRow.IsKeyboardFocused+")");
   UiFocus.SetKeyboardNavigation(w,false);
   var selectedButton=(NavigationButton)selectedRow.Template.FindName("HostRowButton",selectedRow);
   var trackPointer=typeof(SidebarDock).GetMethod("TrackPointer",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
   var rowCenter=selectedButton.TranslatePoint(new Point(selectedButton.ActualWidth/2,selectedButton.ActualHeight/2),dock);
   trackPointer.Invoke(dock,new object[]{rowCenter});
   Check(label.IsVisible&&caption.Text==b.Name,"hit testing the compact host shows its full name "+theme);
   Pump(180);
   var statusBadge=HostPart<Border>(selectedRow,"HostStatusBadge");
   var dot=statusBadge.Child as FrameworkElement;
   trackPointer.Invoke(dock,new object[]{dot.TranslatePoint(new Point(dot.ActualWidth/2,dot.ActualHeight/2),dock)});
   Check(!label.IsVisible&&statusBadge.ToolTip==null,"hovering the status dot shows no text "+theme);
   trackPointer.Invoke(dock,new object[]{rowCenter});
   Check(label.IsVisible&&caption.Text==b.Name,"moving from the status dot to the host icon reveals its full name "+theme);
   var neighbor=FindDescendant<SidebarTile>(row);
   var neighborTransform=(TransformGroup)neighbor.RenderTransform;
   trackPointer.Invoke(dock,new object[]{rowCenter+new Vector(0,17)});
   Pump(180);
   Check(Math.Abs(scale.ScaleX-1.12)<.005&&Math.Abs(scale.ScaleY-1.12)<.005&&neighborTransform.Value.IsIdentity,
        "motion within one row leaves its zoom and neighboring tile stable "+theme);
   selectedButton.SetValue(press,true);Pump(180);
   Check(tile.Pressed&&scale.ScaleY<scale.ScaleX-.05,"deeper vertical compression on press "+theme);
   selectedButton.ClearValue(press);trackPointer.Invoke(dock,new object[]{null});
   var addButton=Ui.Find<NavigationButton>(w,"AddTargetButton");
   list.ScrollIntoView(Ui.Find<ListBoxItem>(w,"AddTargetRow"));Pump(130);
   var addTile=FindDescendant<SidebarTile>(addButton);
   var addScale=(ScaleTransform)((TransformGroup)addTile.RenderTransform).Children[0];
   trackPointer.Invoke(dock,new object[]{addButton.TranslatePoint(new Point(22,18),dock)});Pump(180);
   Check(label.IsVisible&&caption.Text=="添加主机"&&Math.Abs(addScale.ScaleX-1.12)<.005&&scale.ScaleX==1,
        "compact add action uses the same stable zoom and label "+theme);
   trackPointer.Invoke(dock,new object[]{null});list.ScrollIntoView(b);Pump(130);
   UiFocus.SetKeyboardNavigation(w,true);overviewButton.Focus();Pump(200);
   Check(label.IsVisible&&caption.Text=="主机总览"&&list.SelectedItem==b,"overview has its own label; focusing it preserves selection "+theme);
   UiFocus.SetKeyboardNavigation(w,false);
   Ui.Find<Button>(w,"ToggleSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(340);
   Check(!label.IsVisible,"expanded rail dismisses the compact label "+theme);
   overviewButton.SetValue(hover,true);Pump(190);
   var glyph=Ui.Find<FrameworkElement>(w,"SidebarOverviewIcon");
   bool whole=true;
   for(Visual parent=(Visual)VisualTreeHelper.GetParent(glyph);parent!=w;parent=(Visual)VisualTreeHelper.GetParent(parent)){
    var clip=VisualTreeHelper.GetClip(parent);
    if(clip!=null){
     var allowed=clip.Bounds;allowed.Inflate(.1,.1);
     whole &= allowed.Contains(glyph.TransformToAncestor(parent).TransformBounds(new Rect(glyph.RenderSize)));
    }
   }
   Check(whole,"expanded overview hover keeps all four squares inside every ancestor clip "+theme);
   overviewButton.ClearValue(hover);
  }
  app.ShowOverview();PumpUntil(()=>overview.Opacity==1&&!overview.HasAnimatedProperties,800);
 }
 static void CheckResizePreview(Window w){
  var hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
  NativeBounds initial;GetWindowRect(hwnd,out initial);
  double minWidth=w.MinWidth,minHeight=w.MinHeight;
  w.MinWidth=500;w.MinHeight=400;
  foreach(int edge in new[]{10,12,13,14,16}){
   NativeBounds before,during,after;GetWindowRect(hwnd,out before);
   bool left=edge==10||edge==13||edge==16,top=edge==12||edge==13||edge==14;
   int x=edge==14?before.Right-2:before.Left+2,y=edge==16?before.Bottom-2:before.Top+2;
   int dx=edge==14?-12:12,dy=edge==16?-14:14;
   var origin=w.PointToScreen(new Point());
   var destination=Packed(x+dx-(int)origin.X,y+dy-(int)origin.Y);
   SendMessage(hwnd,0xA1,new IntPtr(edge),Packed(x,y));
   SendMessage(hwnd,0x200,new IntPtr(1),destination);
   GetWindowRect(hwnd,out during);
   Check(GetCapture()==hwnd&&before.Equals(during),"preview keeps real bounds on edge "+edge);
   NativeBounds expected=before;
   if(left)expected.Left+=dx;if(top)expected.Top+=dy;
   if(edge==14)expected.Right+=dx;if(edge==16)expected.Bottom+=dy;
   var preview=FindResizeFrame(hwnd,expected,false);
   Check(preview!=IntPtr.Zero,"outline keeps the opposite edges anchored on edge "+edge);
   NativeBounds canvas,nextCanvas;
   GetWindowRect(preview,out canvas);
   SendMessage(hwnd,0x200,new IntPtr(1),Packed(x-(int)origin.X,y-(int)origin.Y));
   Check(FindResizeFrame(hwnd,before,false)==preview&&GetWindowRect(preview,out nextCanvas)&&canvas.Equals(nextCanvas),
         "reversing the drag updates the ring in the same stationary window on edge "+edge);
   SendMessage(hwnd,0x202,IntPtr.Zero,destination);
   GetWindowRect(hwnd,out after);
   Check(after.Left==before.Left+(left?dx:0)&&after.Top==before.Top+(top?dy:0)&&
         after.Right==before.Right+(edge==14?dx:0)&&after.Bottom==before.Bottom+(edge==16?dy:0)&&GetCapture()!=hwnd,
         "release moves just the selected edges "+edge);
   Check(FindResizeFrame(hwnd,after,true)!=IntPtr.Zero,"release covers the new bounds until presentation on edge "+edge);
   Pump(90);
   Check(FindResizeFrame(hwnd,after,true)==IntPtr.Zero,"release frees the temporary frame on edge "+edge);
  }
  NativeBounds start,done;GetWindowRect(hwnd,out start);
  var client=w.PointToScreen(new Point());
  var move=Packed(start.Left+60-(int)client.X,start.Top+60-(int)client.Y);
  SendMessage(hwnd,0xA1,new IntPtr(13),Packed(start.Left+2,start.Top+2));
  SendMessage(hwnd,0x200,new IntPtr(1),move);
  var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
  w.RaiseEvent(escape);
  SendMessage(hwnd,0x202,IntPtr.Zero,move);
  GetWindowRect(hwnd,out done);
  Check(escape.Handled&&done.Equals(start)&&GetCapture()!=hwnd,"Escape discards the preview even when the button is released later");
  w.MinWidth=minWidth;w.MinHeight=minHeight;
  var scale=PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice;
  var size=scale.Transform(new Vector(initial.Right-initial.Left,initial.Bottom-initial.Top));
  var loc=scale.Transform(new Point(initial.Left,initial.Top));
  w.Left=loc.X;w.Top=loc.Y;w.Width=size.X;w.Height=size.Y;Pump(120);
 }
 static void CheckNarrowTitle(DashboardController app,HostTarget target,string longName) {
  var window=app.Window;
  window.Width=window.MinWidth;
  var expected=Frame(longName);
  FramePublisher.Publish(app.Monitor.Store(target),expected,DateTime.UtcNow,"windows");
  // A resize can defer detail rendering. Synchronize with the expected sample and layout.
  var deadline=System.Diagnostics.Stopwatch.StartNew();
  do{app.Tick();Pump();window.UpdateLayout();}
  while(deadline.ElapsedMilliseconds<1500&&
        (!ReferenceEquals(app.View.Frame,expected)||Math.Abs(window.ActualWidth-window.MinWidth)>1));
  Check(ReferenceEquals(app.View.Frame,expected)&&Math.Abs(window.ActualWidth-window.MinWidth)<=1,
        "narrow window renders the expected sample at its minimum width");
  var title=Ui.Find<TextBlock>(window,"HostTitle");
  var machine=Ui.Find<TextBlock>(window,"HostLabel");
  var toolbar=Ui.Find<Button>(window,"CollaborationButton");
  var natural=new TextBlock{Text=title.Text,FontFamily=title.FontFamily,FontWeight=title.FontWeight,FontSize=title.FontSize};
  natural.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
  double nameRight=machine.TranslatePoint(new Point(machine.ActualWidth,0),window).X;
  double toolbarLeft=toolbar.TranslatePoint(new Point(),window).X;
  Check(title.ActualWidth+1>=natural.DesiredSize.Width&&machine.ActualWidth>0&&machine.ActualWidth<longName.Length*5&&
        nameRight<=toolbarLeft&&machine.Text==longName&&machine.ToolTip==null,
        String.Format("narrow detail preserves the custom title and machine name without a hover popup ({0:F1}/{1:F1}, {2:F1}<={3:F1})",
        title.ActualWidth,natural.DesiredSize.Width,nameRight,toolbarLeft));
 }
 static void RunNarrowTitle(string root) {
  using(var app=new DashboardController(root,Path.Combine(folder,"settings.json"),5,null,new IdleTransport(),"Local\\NarrowTitle_"+Guid.NewGuid())){
   var target=new HostTarget{Id="ssh:narrow-fixture",Kind="ssh",Alias="narrow-fixture",Name="双卡工作站"};
   app.Targets.Add(target);app.Window.Show();app.Select(target);
   double normalWidth=app.Window.Width;
   foreach(string theme in new[]{"light","dark"}){
    app.Settings.Theme=theme;DashboardTheme.Apply(app.Window,theme);
    for(int iteration=0;iteration<6;iteration++){
     app.Window.Width=normalWidth;app.Window.UpdateLayout();
     CheckNarrowTitle(app,target,"DESKTOP-"+new string('W',80)+iteration);
    }
    Shot(app.Window,"narrow-title-"+theme);
   }
   app.Window.Close();
  }
 }
 [STAThread]static int Main(string[] args){try{folder=args[1];
  if(args.Length>2&&args[2]=="narrow-title"){RunNarrowTitle(args[0]);Console.WriteLine("PASS: "+checks+" narrow title checks; "+folder);return 0;}
  // The test desktop may disable animations. Override only this process's cached WPF value,
  // never the Windows preference, so both motion and reduced-motion paths are exercised.
  bool systemAnimation=SystemParameters.ClientAreaAnimation;
  var animationFlag=typeof(SystemParameters).GetField("_clientAreaAnimation",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
  if(animationFlag==null)throw new Exception("WPF animation fixture is unavailable");animationFlag.SetValue(null,true);
  using(var app=new DashboardController(args[0],Path.Combine(folder,"settings.json"),5,null,new IdleTransport(),"Local\\Feedback_"+Guid.NewGuid())){
  var startupHandle=new System.Windows.Interop.WindowInteropHelper(app.Window).EnsureHandle();
  Check(startupHandle!=IntPtr.Zero&&!app.Window.IsVisible,"tray can create the window handle before the first Show");
  var target=new HostTarget{Id="ssh:feedback",Kind="ssh",Alias="feedback",Name="双卡工作站"};app.Targets.Add(target);app.Window.Show();app.Tick();Pump();app.Select(target);
  Check(app.Settings.Theme=="dark","fresh settings default to dark");
  var outline=Ui.Find<Border>(app.Window,"WindowOutline");
  bool nativeFrame=Ui.Find<Grid>(app.Window,"WindowSurface").Clip==null;
  var maximize=Ui.Find<Button>(app.Window,"MaximizeWindow");
  Check((nativeFrame?!outline.IsVisible:outline.IsVisible)&&Hit(app.Window,new Point(260,15))==2&&Hit(app.Window,new Point(1,160))==10,"caption drag and native left resize hit regions");
  maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(150);
  Check(app.Window.WindowState==WindowState.Maximized&&!outline.IsVisible&&System.Windows.Automation.AutomationProperties.GetName(maximize)=="还原"&&maximize.ToolTip==null,"maximize fills window with square edges and restore action");
  var buttonEdge=maximize.TranslatePoint(new Point(0,0),app.Window);
  var topRight=Ui.Find<Button>(app.Window,"CloseWindow").PointToScreen(new Point(44,0));
  var desktop=PresentationSource.FromVisual(app.Window).CompositionTarget.TransformFromDevice.Transform(topRight);
  Console.WriteLine("Maximized caption at {0}, work area {1}, window origin {2}, size {3}",desktop,SystemParameters.WorkArea,app.Window.PointToScreen(new Point()),app.Window.RenderSize);
  Check(SystemParameters.WorkArea.Contains(new Point(desktop.X-1,desktop.Y+1)),"maximized caption fits the primary test monitor work area");
  Check(Hit(app.Window,new Point(buttonEdge.X+12,buttonEdge.Y+12))==1,"caption control accepts clicks in maximized state");
  maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(150);
  Check(app.Window.WindowState==WindowState.Normal&&(nativeFrame?!outline.IsVisible:outline.IsVisible),"restore brings back the single rounded frame");
  CheckResizePreview(app.Window);
  var leaf=(System.Windows.Shapes.Path)((Canvas)Ui.Find<Viewbox>(app.Window,"OverviewFern").Child).Children[0];
  var themeToggle=Ui.Find<Button>(app.Window,"ThemeToggle");themeToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  Check(ReferenceEquals(leaf.Stroke,app.Window.FindResource("LeafInk")),"leaf linework follows the light palette");
  Check(app.Settings.Theme=="light"&&HostSettings.Read(Path.Combine(folder,"settings.json")).Theme=="light"&&System.Windows.Automation.AutomationProperties.GetName(themeToggle)=="切换为深色","icon toggle persists the light theme and names the next action");
  var privateFields=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
  var animation=app.GetType().GetField("themeReveal",privateFields).GetValue(app);
  var layerField=animation.GetType().GetField("layer",privateFields);
  var revealCenter=(Point)animation.GetType().GetField("center",privateFields).GetValue(animation);
  var themeOrigin=themeToggle.TranslatePoint(new Point(themeToggle.ActualWidth/2,themeToggle.ActualHeight/2),Ui.Find<Grid>(app.Window,"WindowSurface"));
  Check(layerField.GetValue(animation)!=null&&(revealCenter-themeOrigin).Length<1,"reveal starts at the actual theme button");
  Pump(145);Check((double)animation.GetType().GetField("radius",privateFields).GetValue(animation)>10,"theme spreads with a circular clip");
  var nativeLayer=layerField.GetValue(animation);
  var fullFrame=nativeLayer.GetType().GetField("Frame").GetValue(nativeLayer);
  var deviceSize=PresentationSource.FromVisual(app.Window).CompositionTarget.TransformToDevice.Transform(new Vector(app.Window.ActualWidth,app.Window.ActualHeight));
  Check(Math.Abs((int)fullFrame.GetType().GetField("Width").GetValue(fullFrame)-deviceSize.X)<2
    &&Math.Abs((int)fullFrame.GetType().GetField("Height").GetValue(fullFrame)-deviceSize.Y)<2,"outgoing frame matches both physical client dimensions");
  var hwnd=(IntPtr)nativeLayer.GetType().GetProperty("Handle").GetValue(nativeLayer,null);
  var rgn=CreateRectRgn(0,0,0,0);
  try{
    var pixels=PresentationSource.FromVisual(app.Window).CompositionTarget.TransformToDevice.Transform(themeOrigin);
    Check(GetWindowRgn(hwnd,rgn)>1&&!PtInRegion(rgn,(int)pixels.X,(int)pixels.Y)&&PtInRegion(rgn,8,8),
        "native outgoing image exposes the theme button and still covers the far corner");
  }finally{DeleteObject(rgn);}
  themeToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(app.Settings.Theme=="dark"&&ReferenceEquals(leaf.Stroke,app.Window.FindResource("LeafInk")),"reversing the reveal restores the dark linework");
  Pump(850);Check(layerField.GetValue(animation)==null&&animation.GetType().GetField("pressedFrame",privateFields).GetValue(animation)==null,"interrupted theme animation releases its snapshot and child window");
  var sidebarRail=Ui.Find<Border>(app.Window,"SidebarSurface");
  var glass=Ui.Find<Border>(app.Window,"SidebarGlassCard");
  var testList=Ui.Find<ListBox>(app.Window,"HostList");
  var testRow=(ListBoxItem)testList.ItemContainerGenerator.ContainerFromItem(target);
  var railControls=new FrameworkElement[]{Ui.Find<Button>(app.Window,"ToggleSidebar"),
      FindDescendant<SidebarGlyph>(Ui.Find<Button>(app.Window,"OverviewButton")),FindDescendant<SidebarGlyph>(testRow)};
  Func<FrameworkElement,Point> iconCenter=element=>element.TranslatePoint(new Point(element.ActualWidth/2,element.ActualHeight/2),app.Window);
  var fixedCenters=railControls.Select(iconCenter).ToArray();
  double maxDrift=0;
  EventHandler checkCenters=(s,e)=>{for(int i=0;i<railControls.Length;i++)maxDrift=Math.Max(maxDrift,(iconCenter(railControls[i])-fixedCenters[i]).Length);};
  CompositionTarget.Rendering+=checkCenters;
  foreach(bool collapsed in new[]{false,true}){
   if(app.Settings.Collapsed!=collapsed)Ui.Find<Button>(app.Window,"ToggleSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   double expectedRail=collapsed?68:192;
   PumpUntil(()=>Math.Abs(sidebarRail.ActualWidth-expectedRail)<.1&&!sidebarRail.HasAnimatedProperties,1200);
   app.Window.UpdateLayout();
   Check(Math.Abs(sidebarRail.ActualWidth-expectedRail)<.1,"sidebar reaches the requested width "+collapsed+" ("+sidebarRail.ActualWidth+")");
   var reveal=(SidebarReveal)Ui.Find<TextBlock>(app.Window,"OverviewButtonText").Parent;
   Check(collapsed?reveal.ActualWidth<1:reveal.ActualWidth>15,"sidebar label exposure matches width "+collapsed);
   double center=Ui.Find<ColumnDefinition>(app.Window,"SidebarColumn").ActualWidth/2;
   var menu=Ui.Find<Button>(app.Window,"ToggleSidebar");
   var menuCenter=menu.TranslatePoint(new Point(menu.ActualWidth/2,12),app.Window);
   Check(Hit(app.Window,menuCenter)==1,"sidebar toggle remains clickable in the caption "+collapsed);
   foreach(string name in new[]{"SidebarHeading","OverviewButton","AddTargetButton"})Check(Math.Abs(Center(Ui.Find<FrameworkElement>(app.Window,name),app.Window)-center)<1,"sidebar center aligns "+name+" "+collapsed);
   Check(glass.TranslatePoint(new Point(),sidebarRail)==new Point()&&glass.RenderSize==sidebarRail.RenderSize&&glass.CornerRadius==new CornerRadius(0,12,12,0),"sidebar is flush on three sides and only rounds its right edge "+collapsed);
   var list=Ui.Find<ListBox>(app.Window,"HostList");var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(target);
   var glyph=FindDescendant<System.Windows.Shapes.Path>(row);
   Check(glyph!=null&&glyph.Name=="SidebarHostIcon"&&glyph.Data==app.Window.FindResource("IconMonitor"),"sidebar uses the same monitor as the host picker");
   var iconCarrier=FindDescendant<SidebarGlyph>(row);
   Check(iconCarrier!=null&&iconCarrier.IsAncestorOf(glyph)&&glyph.IsVisible&&iconCarrier.ActualWidth>=16,"the same monitor stays visible at both rail widths");
   if(!collapsed){
    var name=HostPart<TextBlock>(row,"HostNameText");
    var overviewGlyph=Ui.Find<System.Windows.Shapes.Path>(app.Window,"SidebarOverviewIcon");
    Check(Math.Abs(Center(glyph,app.Window)-Center(overviewGlyph,app.Window))<1 &&
      Math.Abs(name.TranslatePoint(new Point(),app.Window).X-reveal.Child.TranslatePoint(new Point(),app.Window).X)<1 &&
      Math.Abs(iconCenter(glyph).Y-iconCenter(name).Y)<1,
      "expanded overview and host share icon and text columns; monitor aligns with the full name");
   }
   Check(Math.Abs(Center(row,app.Window)-center)<1,"host row is centered "+collapsed);Shot(app.Window,collapsed?"sidebar-collapsed":"sidebar-expanded");
  }
  Ui.Find<Button>(app.Window,"ToggleSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  PumpUntil(()=>Math.Abs(sidebarRail.ActualWidth-192)<.1&&!sidebarRail.HasAnimatedProperties,1200);
  app.Window.UpdateLayout();
  CompositionTarget.Rendering-=checkCenters;
  Check(maxDrift<1,"sidebar toggle, overview and host icon centers stay fixed throughout folding and unfolding");
  var extras=Enumerable.Range(0,24).Select(i=>new HostTarget{Id="ssh:layout-"+i,Kind="ssh",Alias="layout-"+i,Name="主机 "+(i+1),Enabled=false}).ToArray();
  foreach(var host in extras)app.Targets.Add(host);Pump(240);app.Window.UpdateLayout();
  var hosts=Ui.Find<ListBox>(app.Window,"HostList");
  var brief=extras[0];var lengthy=extras[1];
  brief.Name="训练机";lengthy.Name="计算机视觉训练工作站 · GPU 02";
  hosts.Items.Refresh();hosts.UpdateLayout();
  foreach(string palette in new[]{"light","dark"}){
   DashboardTheme.Apply(app.Window,palette);Pump(40);
   var shortRow=(ListBoxItem)hosts.ItemContainerGenerator.ContainerFromItem(brief);
   var longRow=(ListBoxItem)hosts.ItemContainerGenerator.ContainerFromItem(lengthy);
   var shortGlyph=HostPart<System.Windows.Shapes.Path>(shortRow,"SidebarHostIcon");
   var longGlyph=HostPart<System.Windows.Shapes.Path>(longRow,"SidebarHostIcon");
   var longText=HostPart<TextBlock>(longRow,"HostNameText");
   var shortText=HostPart<TextBlock>(shortRow,"HostNameText");
   // Pointer motion scales artwork around its center. Its left edge moves even with a fixed column.
   double centerDelta=Center(shortGlyph,app.Window)-Center(longGlyph,app.Window);
   double textDelta=shortText.TranslatePoint(new Point(),hosts).X-longText.TranslatePoint(new Point(),hosts).X;
   double leftDelta=shortGlyph.TranslatePoint(new Point(),hosts).X-longGlyph.TranslatePoint(new Point(),hosts).X;
   double pixel=1/VisualTreeHelper.GetDpi(hosts).DpiScaleX;
   Check(Math.Abs(centerDelta)<pixel&&Math.Abs(textDelta)<pixel,
     String.Format("long and short host names share the same icon and text columns {0} (center={1:F3}, text={2:F3}, artwork edge={3:F3})",palette,centerDelta,textDelta,leftDelta));
   if(palette=="light"){
    var shortTile=FindDescendant<SidebarTile>(shortRow);
    var longTile=FindDescendant<SidebarTile>(longRow);
    var shortScale=(ScaleTransform)((TransformGroup)shortTile.RenderTransform).Children[0];
    var longScale=(ScaleTransform)((TransformGroup)longTile.RenderTransform).Children[0];
    var hot=typeof(SidebarTile).GetMethod("SetHot",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    hot.Invoke(shortTile,new object[]{false});hot.Invoke(longTile,new object[]{true});
    PumpUntil(()=>shortScale.ScaleX==1&&longScale.ScaleX>1.1,800);
    double hoverEdge=shortGlyph.TranslatePoint(new Point(),hosts).X-longGlyph.TranslatePoint(new Point(),hosts).X;
    double hoverCenter=Center(shortGlyph,app.Window)-Center(longGlyph,app.Window);
    Check(Math.Abs(hoverEdge)>.01&&Math.Abs(hoverCenter)<pixel,
      String.Format("hover moves only the artwork edge, not its alignment center (edge={0:F3}, center={1:F3})",hoverEdge,hoverCenter));
    hot.Invoke(longTile,new object[]{false});PumpUntil(()=>longScale.ScaleX==1,800);
   }
   Check(longText.Text==lengthy.Name&&longText.TextTrimming==TextTrimming.CharacterEllipsis&&longText.TranslatePoint(new Point(longText.ActualWidth,0),hosts).X<=hosts.ActualWidth,"long host is constrained to the available rail width "+palette);
  }
  hosts.ScrollIntoView(extras.Last());Pump(240);
  var lastHost=(ListBoxItem)hosts.ItemContainerGenerator.ContainerFromItem(extras.Last());
  Check(lastHost!=null&&Math.Abs(Center(lastHost,app.Window)-96)<1,"many host rows remain centered with a visible scrollbar");Shot(app.Window,"sidebar-scroll");
  var addRow=Ui.Find<ListBoxItem>(app.Window,"AddTargetRow");
  hosts.ScrollIntoView(addRow);Pump(200);
  var tailButton=Ui.Find<Button>(app.Window,"AddTargetButton");
  Check(ReferenceEquals(hosts.Items[hosts.Items.Count-1],addRow)&&tailButton.IsVisible&&
        tailButton.TranslatePoint(new Point(),hosts).Y>=lastHost.TranslatePoint(new Point(0,lastHost.ActualHeight),hosts).Y&&
        tailButton.TranslatePoint(new Point(0,tailButton.ActualHeight),hosts).Y<=hosts.ActualHeight+1,
        "add action scrolls into view directly after the last real host");
  foreach(var host in extras)app.Targets.Remove(host);hosts.ScrollIntoView(target);Pump(240);
  // Exercise the actual compiled overview, with charts and a two/three-column breakpoint.
  foreach(var host in extras.Take(5)){app.Targets.Add(host);FramePublisher.Publish(app.Monitor.Store(host),Frame(),DateTime.UtcNow,"windows");}
  app.ShowOverview();Pump(300);var cards=Ui.Find<WrapPanel>(app.Window,"OverviewCards");var firstCard=(FrameworkElement)cards.Children[0];
  var statusBar=Ui.Find<Grid>(app.Window,"HostStatusBar");
  var machine=Ui.Find<TextBlock>(app.Window,"HostLabel");
  var hostTitle=Ui.Find<TextBlock>(app.Window,"HostTitle");
  var overviewArea=Ui.Find<ScrollViewer>(app.Window,"OverviewArea");
  double overviewTop=overviewArea.TranslatePoint(new Point(),app.Window).Y;
  Check(!statusBar.IsVisible&&!machine.IsVisible&&statusBar.Visibility==Visibility.Hidden,"overview reserves the status row without rendering detail text");
  var summary=Ui.Find<ContentControl>(firstCard,"UsageSummary");
  var metric=Ui.Find<Border>(firstCard,"CpuPanel");
  Ui.Usage(firstCard,new CollaborationUsage{Primary="无人登记使用"});app.Window.UpdateLayout();
  var currentPill=(Border)summary.Template.FindName("CurrentPill",summary);
  double metricTop=metric.TranslatePoint(new Point(),firstCard).Y;
  double pillRight=currentPill.TranslatePoint(new Point(currentPill.ActualWidth,0),firstCard).X;
  Ui.Usage(firstCard,new CollaborationUsage{Primary="无人登记使用",Stale=true});app.Window.UpdateLayout();
  var stale=(TextBlock)summary.Template.FindName("UsageStale",summary);
  Check(stale.IsVisible&&stale.TranslatePoint(new Point(stale.ActualWidth,0),currentPill).X<=0&&
        Math.Abs(stale.TranslatePoint(new Point(0,stale.ActualHeight/2),currentPill).Y-currentPill.ActualHeight/2)<1&&
        Math.Abs(currentPill.TranslatePoint(new Point(currentPill.ActualWidth,0),firstCard).X-pillRight)<1&&
        Math.Abs(metric.TranslatePoint(new Point(),firstCard).Y-metricTop)<1,"stale marker appears left of registration without shifting the metrics or pill");
  MotionShot(app.Window,"overview-stale");Ui.Usage(firstCard,null);
  var sidebar=Ui.Find<Border>(app.Window,"SidebarSurface");var toggle=Ui.Find<Button>(app.Window,"ToggleSidebar");
  int sizes=0;SizeChangedEventHandler resized=(s,e)=>sizes++;firstCard.SizeChanged+=resized;
  app.Window.Width=1200;Pump(200);
  double rightEdge=overviewArea.TranslatePoint(new Point(overviewArea.ActualWidth,0),app.Window).X;
  double edgeError=0,cardError=0;
  int columnChanges=0,previousColumns=0;
  var watch=System.Diagnostics.Stopwatch.StartNew();double lastFrame=0,maxGap=0;int frames=0;
  EventHandler rendered=(s,e)=>{double at=watch.Elapsed.TotalMilliseconds;if(lastFrame>0)maxGap=Math.Max(maxGap,at-lastFrame);lastFrame=at;frames++;
      edgeError=Math.Max(edgeError,Math.Abs(overviewArea.TranslatePoint(new Point(overviewArea.ActualWidth,0),app.Window).X-rightEdge));
      var topRow=cards.Children.Cast<FrameworkElement>().TakeWhile(card=>card.TranslatePoint(new Point(),cards).Y<1).ToArray();
      if(topRow.Length>0) {
          if(previousColumns>0&&previousColumns!=topRow.Length)columnChanges++;
          previousColumns=topRow.Length;
          var last=topRow.Last();
          cardError=Math.Max(cardError,Math.Abs(last.TranslatePoint(new Point(last.ActualWidth,0),cards).X-cards.ActualWidth));
      }};
  CompositionTarget.Rendering+=rendered;
  var partialLabel=(SidebarReveal)Ui.Find<TextBlock>(app.Window,"OverviewButtonText").Parent;
  toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  WaitForPresentation(()=>sidebar.ActualWidth>68&&sidebar.ActualWidth<192&&partialLabel.ActualWidth>0&&partialLabel.ActualWidth<partialLabel.Child.DesiredSize.Width,1000);
  if(SystemParameters.ClientAreaAnimation)Check(sidebar.ActualWidth>68&&sidebar.ActualWidth<192,"sidebar has an intermediate width while the viewport resizes");
  Check(partialLabel.ActualWidth>0&&partialLabel.ActualWidth<partialLabel.Child.DesiredSize.Width,"sidebar width clips full-size text during motion");
  int initialSizes=sizes;Point current=firstCard.TranslatePoint(new Point(),app.Window);double currentWidth=sidebar.ActualWidth;
  toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  app.Window.UpdateLayout();
  Check((firstCard.TranslatePoint(new Point(),app.Window)-current).Length<2,"reversing sidebar keeps the card at its current visual position");
  Check(Math.Abs(sidebar.Width-currentWidth)<2,"sidebar reversal starts from its current width");
  // Measure refresh after the reversal has finished presenting, including on a software renderer.
  PumpUntil(()=>UiMotion.For(app.Window).ActiveCount==0,1000);
  app.Window.UpdateLayout();
  Check(UiMotion.For(app.Window).ActiveCount==0&&Math.Abs(sidebar.ActualWidth-192)<1,"sidebar reversal reaches the expanded width before checking refresh");
  int settledSizes=sizes;double settledWidth=firstCard.ActualWidth;app.Tick();Pump(300);
  CompositionTarget.Rendering-=rendered;firstCard.SizeChanged-=resized;
  Check(sizes==settledSizes&&Math.Abs(firstCard.ActualWidth-settledWidth)<.1,"periodic refresh does not apply a delayed card width correction");
  Check(frames>1&&sizes>1&&edgeError<=1&&cardError<=2,"overview and rightmost card retain their right edge during the transition");
  Check(columnChanges<=2,"each direction crosses the column breakpoint at most once");
  Check(UiMotion.For(app.Window).ActiveCount==0,"sidebar and card animations release all clocks");
  Console.WriteLine("MOTION diagnostic: frames="+frames+", max frame callback gap="+maxGap.ToString("F1")+"ms, card size changes="+sizes+", initial="+initialSizes);
  Shot(app.Window,"overview-motion-expanded");toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(80);MotionShot(app.Window,"overview-motion-collapsing");Pump(260);Shot(app.Window,"overview-motion-collapsed");
  toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(80);MotionShot(app.Window,"overview-motion-expanding");app.Window.Hide();
  Check(UiMotion.For(app.Window).ActiveCount==0&&Math.Abs(sidebar.Width-192)<.1,"hiding mid-transition lands the sidebar at its saved destination");app.Window.Show();Pump(300);
  var page=Ui.Find<Grid>(app.Window,"PageContent");
  Check(!page.IsAncestorOf(hostTitle)&&Ui.Find<Grid>(app.Window,"PageViewport").TranslatePoint(new Point(),app.Window).Y>=hostTitle.TranslatePoint(new Point(0,hostTitle.ActualHeight),app.Window).Y,"fixed header sits above the clipped card region");
  var a=extras[0];var b=extras[1];var c=extras[2];
  foreach(var h in new[]{a,b,c})FramePublisher.Publish(app.Monitor.Store(h),Frame("machine-"+h.Alias),DateTime.UtcNow,"windows");
  CheckSelectionLight(app,a,b);
  var clipTools=Ui.Find<Grid>(app.Window,"HostToolsClip");
  var leaves=Ui.Find<Viewbox>(app.Window,"HeaderLeaves");
  var aboutTool=Ui.Find<Button>(app.Window,"AboutButton");
  double leafX=leaves.TranslatePoint(new Point(),app.Window).X;
  double fixedTheme=Center(themeToggle,app.Window),fixedAbout=Center(aboutTool,app.Window);
  double closedTools=Ui.Find<Border>(app.Window,"ToolbarShell").ActualWidth;
  var toolsContent=Ui.Find<StackPanel>(app.Window,"HostTools");
  app.Select(a);Pump(45);
  Check(clipTools.Width>0&&clipTools.Width<80,"tool strip has intermediate opening widths");
  double partialWidth=clipTools.Width;
  app.ShowOverview();
  Check(Math.Abs(clipTools.Width-partialWidth)<1,"closing reverses from the visible width");
  Pump(320);Check(clipTools.Width==0&&!clipTools.IsEnabled,"closed host actions leave keyboard navigation");
  app.Select(a);Pump(320);
  double detailTools=toolsContent.ActualWidth;
  Console.WriteLine("Tool strip width: "+clipTools.Width+"; content: "+detailTools+"; shell growth: "+(Ui.Find<Border>(app.Window,"ToolbarShell").ActualWidth-closedTools));
  Check(Math.Abs(clipTools.Width-detailTools)<.1&&Math.Abs(detailTools-79)<2&&Math.Abs(Ui.Find<Border>(app.Window,"ToolbarShell").ActualWidth-closedTools-detailTools)<1,"detail opens just the host pair and divider");
  Check(Math.Abs(Center(themeToggle,app.Window)-fixedTheme)<1&&Math.Abs(Center(aboutTool,app.Window)-fixedAbout)<1,"both right-hand icons keep their screen coordinates");
  Check(Math.Abs(leaves.TranslatePoint(new Point(),app.Window).X-leafX)<.1,"header leaves have the same position on both pages");
  app.ShowOverview();Pump(55);
  Check(clipTools.Width>0&&clipTools.Width<detailTools,"tool strip closes through intermediate widths");
  app.Select(b);Pump(320);Check(Math.Abs(clipTools.Width-detailTools)<.1&&clipTools.IsEnabled,"rapid return to detail reopens the tools");
  app.ShowOverview();Pump(320);
  var cardA=cards.Children.Cast<Button>().Single(card=>Ui.Find<TextBlock>(card,"HostName").Text==a.Name);
  var viewport=Ui.Find<Grid>(app.Window,"PageViewport");
  var layers=Ui.Find<Grid>(app.Window,"PageDepartures");
  var livePage=Ui.Find<Grid>(app.Window,"PagePresentation");
  Func<FrameworkElement> incoming=()=>livePage.HasAnimatedProperties?(FrameworkElement)livePage:layers.Children.OfType<Image>().LastOrDefault();
  var pageTools=Ui.Find<StackPanel>(app.Window,"PageTools");
  double toolbarY=pageTools.TranslatePoint(new Point(),app.Window).Y;
  bool wrongContent=false,movedTools=false,seenEntrance=false;
  HostTarget expected=c, departing=null;
  EventHandler observe=(sender,e)=>{
      if(app.IsOverview)return;
      var h=app.ActiveTarget;
      if(h==expected)departing=null;
      if((h!=expected&&h!=departing)||hostTitle.Text!=h.Name||machine.Text!="machine-"+h.Alias||Ui.Str(app.View.Frame,"host")!=machine.Text||!statusBar.IsVisible)wrongContent=true;
      if(Math.Abs(pageTools.TranslatePoint(new Point(),app.Window).Y-toolbarY)>1)movedTools=true;
      var image=incoming();
      if(image!=null && ((TranslateTransform)image.RenderTransform).Y>0 && image.Opacity<1 && layers.Children.Count>=1)seenEntrance=true;
  };
  CompositionTarget.Rendering+=observe;
  cardA.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  Check(app.IsOverview&&hosts.SelectedItem==a,"overview card selects the sidebar immediately");
  Check(HostLight(hosts,a).HasAnimatedProperties,"navigation click starts the screen fade");
  hosts.SelectedItem=b;hosts.SelectedItem=c;
  WaitForPresentation(()=>app.ActiveTarget==c&&seenEntrance,900);
  Pump(340);
  Check(seenEntrance&&!wrongContent&&!movedTools&&app.ActiveTarget==c,"rapid requests overlap overview and final host, keeping the toolbar stationary");
  Check(layers.Children.Count==0&&livePage.Opacity==1&&!livePage.HasAnimatedProperties,"entrance releases its temporary surfaces");
  var viewportLayout=viewport.TranslatePoint(new Point(),livePage);
  departing=app.ActiveTarget;expected=a;hosts.SelectedItem=a;
  WaitForPresentation(()=>app.ActiveTarget==a&&incoming()!=null,800);
  var before=incoming();
  Check(before!=null&&((TranslateTransform)before.RenderTransform).Y<0&&
        (viewport.TranslatePoint(new Point(),livePage)-viewportLayout).Length<1,"peer hosts enter with the same directional lift as overview");
  departing=app.ActiveTarget;expected=c;hosts.SelectedItem=c;
  WaitForPresentation(()=>app.ActiveTarget==c,800);
  Check(incoming()!=null&&incoming().Opacity<1&&((TranslateTransform)incoming().RenderTransform).Y>0,"interruption presents the latest host from the opposite direction");
  departing=app.ActiveTarget;expected=b;hosts.SelectedItem=b;
  WaitForPresentation(()=>app.ActiveTarget==b,800);
  Pump(320);CompositionTarget.Rendering-=observe;
  Check(!wrongContent&&!movedTools&&layers.Children.Count==0&&livePage.Opacity==1,"third destination settles with its matching header, frame and toolbar");
  Ui.Find<Button>(app.Window,"OverviewButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  WaitForPresentation(()=>app.IsOverview,900);
  Check(app.IsOverview&&incoming()!=null&&((TranslateTransform)incoming().RenderTransform).Y<0,"overview returns through a reverse entrance");
  Pump(320);cardA.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  WaitForPresentation(()=>!app.IsOverview,900);
  MotionShot(app.Window,"navigation-slide");
  hosts.SelectedItem=b;app.Window.Hide();
  Check(app.ActiveTarget==b&&layers.Children.Count==0&&!livePage.HasAnimatedProperties&&livePage.Opacity==1,"hiding commits the latest host and clears the transition layers");
  app.Window.Show();app.Tick();Pump(250);
  FramePublisher.Publish(app.Monitor.Store(b),Frame("updated-machine"),DateTime.UtcNow,"windows");app.Tick();
  Check(machine.Text=="updated-machine"&&layers.Children.Count==0&&!livePage.HasAnimatedProperties,"ordinary samples refresh the live page without starting navigation");
  animationFlag.SetValue(null,false);hosts.SelectedItem=c;
  Check(app.ActiveTarget==c&&layers.Children.Count==0&&livePage.Opacity==1,"reduced motion commits navigation immediately");
  app.ShowOverview();Check(clipTools.Width==0&&!clipTools.HasAnimatedProperties,"reduced motion closes the toolbar immediately");
  var navC=(NavigationButton)((ListBoxItem)hosts.ItemContainerGenerator.ContainerFromItem(c)).Template.FindName("HostRowButton",(ListBoxItem)hosts.ItemContainerGenerator.ContainerFromItem(c));
  typeof(NavigationButton).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(navC,null);
  Pump(30);
  Check(app.ActiveTarget==c&&hosts.SelectedItem==c&&Math.Abs(clipTools.Width-detailTools)<1&&!clipTools.HasAnimatedProperties,"host row activation selects the host and opens the reduced-motion toolbar immediately");
  Check(HostLight(hosts,c).Opacity==1&&!HostLight(hosts,c).HasAnimatedProperties&&Ui.Find<System.Windows.Shapes.Path>(app.Window,"OverviewIconLight").Opacity==0,"reduced motion commits icon selection immediately");
  animationFlag.SetValue(null,true);
  foreach(var host in extras.Take(5))app.Targets.Remove(host);app.Select(target);Pump(300);
  Check(Ui.Find<Button>(app.Window,"CollaborationButton").TranslatePoint(new Point(),app.Window).Y<Ui.Find<Grid>(app.Window,"HostStatusBar").TranslatePoint(new Point(),app.Window).Y,"collaboration and reconnect stay in the top title row");
  Check(!machine.IsVisible&&statusBar.IsVisible,"detail waiting for its first sample has no machine name");
  var reconnect=Ui.Find<Button>(app.Window,"ReconnectButton");Check(!reconnect.IsEnabled&&System.Windows.Automation.AutomationProperties.GetName(reconnect)=="正在连接…","initial connection is visible on its button");
  var now=DateTime.UtcNow;for(int i=0;i<20;i++)FramePublisher.Publish(app.Monitor.Store(target),Frame(),now.AddSeconds((i-19)*5),"windows");app.Tick();Pump(220);
  Check(reconnect.IsEnabled&&System.Windows.Automation.AutomationProperties.GetName(reconnect)=="重新连接","first sample restores reconnect action");
  var cpuCurve=app.View.CpuPlot;var gpuCurve=app.View.GpuPlot;
  Check(VisualTreeHelper.GetChildrenCount(cpuCurve)==2&&VisualTreeHelper.GetChildrenCount(gpuCurve)==2,"a newly received valid sample pulses both detail endpoints");
  MotionShot(app.Window,"detail-sample-ring");
  Pump(510);app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(cpuCurve)==1&&VisualTreeHelper.GetChildrenCount(gpuCurve)==1,"ring layers are released and repeated ticks do not pulse");
  app.Select(target);
  Check(VisualTreeHelper.GetChildrenCount(cpuCurve)==1&&VisualTreeHelper.GetChildrenCount(gpuCurve)==1,"redisplaying cached history does not pulse");
  foreach(var h in extras.Take(5))app.Targets.Add(h);
  app.ShowOverview();overviewArea.ScrollToTop();Pump(150);app.Tick();
  var overviewCard=(FrameworkElement)cards.Children[0];
  var overviewCpu=(ResourceTrendPlot)Ui.Find<Grid>(overviewCard,"CpuChartHost").Children[0];
  var gpuRow=(FrameworkElement)Ui.Find<StackPanel>(overviewCard,"GpuRows").Children[0];
  var overviewGpu=(ResourceTrendPlot)Ui.Find<Grid>(gpuRow,"GpuChartHost").Children[0];
  CheckOverviewLift(app.Window,(Button)overviewCard);
  Check(overviewCpu.SampleCount>0&&overviewGpu.SampleCount>0&&VisualTreeHelper.GetChildrenCount(overviewCpu)==1&&VisualTreeHelper.GetChildrenCount(overviewGpu)==1,"return to overview restores cached curves quietly");
  FramePublisher.Publish(app.Monitor.Store(target),Frame(),DateTime.UtcNow,"windows");app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(overviewCpu)==2&&VisualTreeHelper.GetChildrenCount(overviewGpu)==2,"visible overview CPU and GPU endpoints pulse on a fresh sample");
  Pump(510);app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(overviewCpu)==1&&VisualTreeHelper.GetChildrenCount(overviewGpu)==1,"overview pulse ends and a repeated refresh stays quiet");
  var partialFrame=(System.Collections.Generic.IDictionary<string,object>)Frame();
  ((System.Collections.Generic.IDictionary<string,object>)Fields.Items(partialFrame["gpus"])[0])["util"]=null;
  FramePublisher.Publish(app.Monitor.Store(target),partialFrame,DateTime.UtcNow,"windows");app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(overviewCpu)==2&&VisualTreeHelper.GetChildrenCount(overviewGpu)==1,"a missing GPU value does not pulse its endpoint");
  Pump(510);animationFlag.SetValue(null,false);
  FramePublisher.Publish(app.Monitor.Store(target),Frame(),DateTime.UtcNow,"windows");app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(overviewCpu)==1&&VisualTreeHelper.GetChildrenCount(overviewGpu)==1,"overview respects reduced motion for new samples");
  animationFlag.SetValue(null,true);
  var gpuPanels=Ui.Find<StackPanel>(overviewCard,"GpuRows");
  var duplicateFrame=(System.Collections.Generic.IDictionary<string,object>)Frame();
  var devices=Fields.Items(duplicateFrame["gpus"]);
  foreach(var device in devices)((System.Collections.Generic.IDictionary<string,object>)device)["name"]="相同型号";
  FramePublisher.Publish(app.Monitor.Store(target),duplicateFrame,DateTime.UtcNow,"windows");app.Tick();
  Check(gpuPanels.Children.Count==2&&gpuPanels.Children.Cast<FrameworkElement>().All(row=>Ui.Find<TextBlock>(row,"GpuTitle").Text=="GPU")&&Ui.Find<TextBlock>((FrameworkElement)gpuPanels.Children[1],"GpuName").Text=="#1 · 相同型号","GPU headings stay plain and identical adapters are distinguishable");
  duplicateFrame["gpus"]=new[]{devices[1]};FramePublisher.Publish(app.Monitor.Store(target),duplicateFrame,DateTime.UtcNow,"windows");app.Tick();
  Check(gpuPanels.Children.Count==1&&Ui.Find<TextBlock>((FrameworkElement)gpuPanels.Children[0],"GpuName").Text=="相同型号","single remaining GPU drops the extra identifier");
  FramePublisher.Publish(app.Monitor.Store(target),Frame(),DateTime.UtcNow,"windows");app.Tick();Pump(510);
  overviewArea.ScrollToBottom();Pump(90);
  Check(overviewCard.TranslatePoint(new Point(0,overviewCard.ActualHeight),overviewArea).Y<=0,"sample fixture card has left the viewport");
  FramePublisher.Publish(app.Monitor.Store(target),Frame(),DateTime.UtcNow,"windows");app.Tick();
  overviewArea.ScrollToTop();Pump(70);app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(overviewCpu)==1&&VisualTreeHelper.GetChildrenCount(overviewGpu)==1,"scrolling back to an offscreen update does not replay a pulse");
  app.Window.Hide();FramePublisher.Publish(app.Monitor.Store(target),Frame(),DateTime.UtcNow,"windows");
  app.Window.Show();app.Tick();
  Check(VisualTreeHelper.GetChildrenCount(overviewCpu)==1,"restoring the overview window does not replay a hidden update");
  foreach(var h in extras.Take(5))app.Targets.Remove(h);
  app.Select(target);
  var resizeHwnd=new System.Windows.Interop.WindowInteropHelper(app.Window).Handle;
  // Use a valid RECT for WM_SIZING as required by the native window message.
  var rect=System.Runtime.InteropServices.Marshal.AllocHGlobal(4*sizeof(int));
  try{
   for(int i=0;i<4;i++)System.Runtime.InteropServices.Marshal.WriteInt32(rect,i*sizeof(int),i<2?0:1000);
   SendMessage(resizeHwnd,0x214,new IntPtr(1),rect);
   int renderedBefore=app.RenderCount;
   var duringDrag=Frame();
   FramePublisher.Publish(app.Monitor.Store(target),duringDrag,DateTime.UtcNow,"windows");app.Tick();
   Check(app.RenderCount==renderedBefore&&app.Monitor.Store(target).Read(false,DateTime.UtcNow).Frame==duringDrag,"resizing defers dashboard refresh while the host cache advances");
   SendMessage(resizeHwnd,0x232,IntPtr.Zero,IntPtr.Zero);app.Tick();
   Check(app.View.Frame==duringDrag&&app.RenderCount>renderedBefore,"the first refresh after release displays the latest sample");
  }finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(rect);}
  var programs=new[]{"Weixin.exe","QQ.exe","ChatGPT.exe","Codex.exe","NodePerch.exe","WINWORD.exe","blender.exe","chrome.exe","python.exe","MATLAB.exe","Code.exe","ffmpeg","explorer","python-worker","python3.11","未知的长进程名称-测试显示","dwm.exe","Xorg","gnome-shell","msedge","firefox","DingTalk.exe","FlClashCore.exe","BaiduNetdiskUnite.exe","TranslucentTB.exe","ShellExperienceHost.exe","mailmaster.exe","extension-host"};
  var sample=(System.Collections.Generic.IDictionary<string,object>)Frame();
  var jobs=Enumerable.Range(0,60).Select(i=>Fields.Object("pid",100+i,"start_ticks",1000+i,"name",programs[i%programs.Length],"type","C","memory",120-i,"cpu",(60-i)/3.0,"rss_mib",360-i)).ToArray();
  sample["processes"]=jobs;
  foreach(var gpu in Fields.Items(sample["gpus"]))((System.Collections.Generic.IDictionary<string,object>)gpu)["jobs"]=jobs;
  app.View.Update(sample,DateTime.UtcNow);
  Pump(80);
  var converter=(ProcessIconConverter)app.Window.FindResource("ProcessIcons");
  var groupKeys=new[]{"wechat","qq","chatgpt","codex","nodeperch","winword"};
  var expectedIcons=new object[]{converter.ThirdParty,converter.ThirdParty,converter.ThirdParty,converter.ThirdParty,app.Window.Icon,converter.ThirdParty};
  foreach(string kind in new[]{"Cpu","Gpu"}){
   var grid=Ui.Find<DataGrid>(app.Window,kind+"Table");
   app.View.Sort(kind,kind=="Cpu"?"CPU":"MemoryMiB");Pump(40);grid.UpdateLayout();
   for(int i=0;i<expectedIcons.Length;i++){
    var item=grid.Items.Cast<System.Data.DataRowView>().First(r=>Equals(r["Name"],groupKeys[i])||Equals(r["Name"],programs[i]));
    grid.ScrollIntoView(item);grid.UpdateLayout();
    var cell=(ContentPresenter)grid.Columns[0].GetCellContent(item);
    var glyph=(Image)cell.ContentTemplate.FindName("ProgramGlyph",cell);
    Check(ReferenceEquals(glyph.Source,expectedIcons[i]),kind+" process icon for "+programs[i]);
   }
  }
  Check(ReferenceEquals(converter.Convert("python-worker",null,null,null),converter.Generic)&&ReferenceEquals(converter.Convert("python3.11",null,null,null),converter.ThirdParty),"generic and recognized Python process icons remain distinct");
  Check(ReferenceEquals(converter.Convert("Explorer.EXE",null,null,null),converter.Folder),"file manager uses the folder icon");
  foreach(string name in new[]{"WPS.EXE","wpscloudsvr.exe","mailmaster.exe","excel.exe","powerpnt.exe","OneDrive.Sync.Service","NVDisplay.Container.exe","SogouImeBroker","DingTalk.EXE","BaiduNetdiskUnite.exe","FlClashCore.exe","chrome.exe","Weixin.exe","pwsh.exe","GameViewerServer.exe","/opt/microsoft/microsoft-edge-stable","firefox-esr","MATLAB.exe"})
   Check(ReferenceEquals(converter.Convert(name,null,null,null),converter.ThirdParty),"application fallback for "+name);
  foreach(string theme in new[]{"light","dark"}){
    DashboardTheme.Apply(app.Window,theme);Pump(40);
    var drawing=(GeometryDrawing)converter.SystemIcon.Drawing;
    var ink=(SolidColorBrush)drawing.Pen.Brush;
    Check(ink.Color==((SolidColorBrush)app.Window.Resources["Muted"]).Color,"system process icon uses the current theme "+theme);
  }
  MotionShot(app.Window,"process-icons");
  Check(!ReferenceEquals(converter.SystemIcon,converter.ThirdParty)&&!ReferenceEquals(converter.SystemIcon,converter.Generic)&&!ReferenceEquals(converter.ThirdParty,converter.Generic),"distinct system, third-party and unknown defaults");
  foreach(var name in new[]{"System",@"C:\Windows\System32\Svchost.EXE","ShellExperienceHost","TextInputHost","SearchApp","LockApp","/usr/lib/systemd/systemd","Taskmgr","SystemSettings"})
   Check(ReferenceEquals(converter.Convert(name,null,null,null),converter.SystemIcon),"system fallback for "+name);
  foreach(var name in new[]{"AutoConnect-iHDU","vmware-authd"})
   Check(ReferenceEquals(converter.Convert(name,null,null,null),converter.ThirdParty),"third-party fallback for "+name);
  foreach(var name in new[]{null,"","extension-host","promecefpluginhost","unrecognizedService.exe","system-helper"})
   Check(ReferenceEquals(converter.Convert(name,null,null,null),converter.Generic),"unknown fallback for "+name);
  foreach(string kind in new[]{"Cpu","Gpu"}){
   var grid=Ui.Find<DataGrid>(app.Window,kind+"Table");
   app.View.Sort(kind,"Name");Pump(30);
   var first=(System.Data.DataRowView)grid.Items[0];
   Check(Equals(first["DisplayName"],"应用和计算任务"),kind+" program header restores application categories");
   app.View.Sort(kind,kind=="Cpu"?"CPU":"MemoryMiB");
  }
  bool checkBars=true;int barFrames=0;
  EventHandler checkScroll=(s,e)=>{
   foreach(string name in new[]{"CpuTable","GpuTable"}){
    var grid=Ui.Find<DataGrid>(app.Window,name);var viewer=(ScrollViewer)grid.Template.FindName("DG_ScrollViewer",grid);
    var bar=(System.Windows.Controls.Primitives.ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar",viewer);
    if(barFrames==0)Console.WriteLine("Scroll geometry "+name+" rows="+grid.Items.Count+" actual="+bar.ActualWidth+" width="+bar.Width+" visible="+bar.Visibility+" horizontal="+viewer.ComputedHorizontalScrollBarVisibility+" grid="+grid.HorizontalScrollBarVisibility+" margin="+grid.Margin);
    checkBars&=viewer.ComputedHorizontalScrollBarVisibility!=Visibility.Visible&&bar.IsVisible&&Math.Abs(bar.ActualWidth-(double)app.Window.Resources["ProcessScrollBarWidth"])<=0.7;
   }
   barFrames++;
  };
  CompositionTarget.Rendering+=checkScroll;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(140);toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(370);CompositionTarget.Rendering-=checkScroll;
  Check(checkBars&&barFrames>1,"both populated grids keep half-width vertical bars and no horizontal bar throughout sidebar reversal");
  foreach(string name in new[]{"CpuTable","GpuTable"}){
   var grid=Ui.Find<DataGrid>(app.Window,name);var viewer=(ScrollViewer)grid.Template.FindName("DG_ScrollViewer",grid);
   var bar=(System.Windows.Controls.Primitives.ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar",viewer);
   var scrollbarTrack=(System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track",bar);
   scrollbarTrack.Thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0,18){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent});Pump();
   Check(viewer.VerticalOffset>0,"thumb drag scrolls "+name);
  }
  var diskScroll=Ui.Find<ScrollViewer>(app.Window,"DiskScroll");
  var diskList=Ui.Find<ItemsControl>(app.Window,"DiskItems");
  var volumes=Enumerable.Range(1,12).Select(i=>Fields.Object("path","disk"+i,"free",50,"total",100)).ToArray();
  sample["disks"]=volumes;app.View.Update(sample,DateTime.UtcNow);app.Window.UpdateLayout();
  var diskBar=(System.Windows.Controls.Primitives.ScrollBar)diskScroll.Template.FindName("PART_VerticalScrollBar",diskScroll);
  var cpuGrid=Ui.Find<DataGrid>(app.Window,"CpuTable");
  var processViewer=(ScrollViewer)cpuGrid.Template.FindName("DG_ScrollViewer",cpuGrid);
  var processBar=(System.Windows.Controls.Primitives.ScrollBar)processViewer.Template.FindName("PART_VerticalScrollBar",processViewer);
  Check(diskBar.IsVisible&&Math.Abs(diskBar.ActualWidth-processBar.ActualWidth)<.1&&Equals(diskBar.FindResource("ScrollThumbInset"),processBar.FindResource("ScrollThumbInset")),"disk and process lists use the same scroll track and thumb inset");
  diskScroll.ScrollToEnd();app.Window.UpdateLayout();
  var diskRow=(DashboardView.DiskRow)diskList.Items[11];double diskOffset=diskScroll.VerticalOffset;
  volumes[11]=Fields.Object("path","disk12","free",25,"total",100);
  app.View.Update(sample,DateTime.UtcNow);app.Window.UpdateLayout();
  Check(diskOffset>0&&diskScroll.VerticalOffset==diskOffset&&ReferenceEquals(diskRow,diskList.Items[11])&&diskRow.Percent==25,"disk metrics update in place at the current scroll position");
  sample["disks"]=new object[0];app.View.Update(sample,DateTime.UtcNow);app.Window.UpdateLayout();
  Check(diskList.Items.Count==1&&((DashboardView.DiskRow)diskList.Items[0]).Paths=="磁盘数据不可用"&&!diskBar.IsVisible,"disk removal restores the empty state and hides the scroll bar");
  MotionShot(app.Window,"process-scrollbars");
  app.Select(target);
  var aboutButton=Ui.Find<Button>(app.Window,"AboutButton");
  var bubble=Ui.Find<ContentControl>(app.Window,"CollaborationHost");
  aboutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(55);
  Check(bubble.Opacity>0&&bubble.Opacity<1&&((TranslateTransform)bubble.RenderTransform).Y<0,"license enters from its button with partial opacity");
  aboutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));aboutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  PumpUntil(()=>bubble.IsVisible&&bubble.Opacity==1,500);
  var document=Ui.Find<RichTextBox>((FrameworkElement)bubble.Content,"LicenseBody").Document;
  var licenseText=new System.Windows.Documents.TextRange(document.ContentStart,document.ContentEnd).Text;
  Check(bubble.IsVisible&&bubble.IsHitTestVisible&&bubble.Opacity==1
   &&System.Text.RegularExpressions.Regex.Replace(licenseText.Trim(),@"\s+"," ")==System.Text.RegularExpressions.Regex.Replace(Product.ReadLicense().Trim(),@"\s+"," "),
   "reopening during close restores one complete license bubble");
  MotionShot(app.Window,"license-bubble");
  Ui.Find<Button>(app.Window,"CollaborationButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  var deadline=DateTime.UtcNow.AddSeconds(2);
  while(bubble.Opacity<1&&DateTime.UtcNow<deadline)Pump(5);
  Check(app.Window.OwnedWindows.Count==0&&Ui.Find<TabControl>((FrameworkElement)bubble.Content,"CollabPages").IsVisible,"collaboration replaces the license in the same bubble host");
  bool fadeFrame=false;
  EventHandler observeFade=(sender,e)=>{if(bubble.IsVisible&&bubble.Opacity>0&&bubble.Opacity<1)fadeFrame=true;};
  CompositionTarget.Rendering+=observeFade;
  Ui.Find<Button>(app.Window,"CollaborationButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  Check(!bubble.IsHitTestVisible,"closing collaboration immediately disables content actions");
  deadline=DateTime.UtcNow.AddSeconds(1);
  while(bubble.IsVisible&&DateTime.UtcNow<deadline)Pump(5);
  CompositionTarget.Rendering-=observeFade;
  Check(fadeFrame&&!bubble.IsVisible&&bubble.Opacity==0,"closing interpolates opacity and releases the visible bubble");
  var edit=Ui.Find<Button>(app.Window,"RenameHostButton");
  Check(machine.IsVisible&&machine.Text=="两张显卡测试主机"&&
        machine.TranslatePoint(new Point(),app.Window).X>=edit.TranslatePoint(new Point(edit.ActualWidth,0),app.Window).X&&
        machine.TranslatePoint(new Point(0,machine.ActualHeight),app.Window).Y<=hostTitle.TranslatePoint(new Point(0,hostTitle.ActualHeight),app.Window).Y,
        "sampled machine name sits beside the editable title");
  app.Rename(target,machine.Text);
  Check(!machine.IsVisible,"renaming to the machine name removes duplicate text immediately");
  app.Rename(target,"双卡工作站");
  double originalWidth=app.Window.Width;
  string longName="DESKTOP-"+new string('W',80);
  CheckNarrowTitle(app,target,longName);
  app.ShowOverview();app.Tick();Check(hostTitle.Text=="主机总览"&&!machine.IsVisible&&!statusBar.IsVisible,"returning to overview clears detail metadata");
  app.Select(target);app.Tick();Check(machine.Text==longName&&machine.IsVisible&&statusBar.IsVisible,"returning to detail restores the cached machine name and status");
  app.Window.Width=originalWidth;
  FramePublisher.Publish(app.Monitor.Store(target),Frame(),DateTime.UtcNow,"windows");app.Tick();Pump();
  foreach(string id in new[]{"GpuPicker","ProcessFilter","CpuProcessFilter"}) {
      var filter=Ui.Find<ComboBox>(app.Window,id);
      var item=filter.SelectedItem as ComboBoxItem;
      string caption=item==null?"GPU 0":item.Content.ToString();
      var label=new TextBlock{Text=caption,FontFamily=filter.FontFamily,FontSize=filter.FontSize};
      label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
      Check(filter.ActualWidth==76&&filter.ActualHeight==26&&filter.ActualWidth-filter.Padding.Left-filter.Padding.Right>=label.DesiredSize.Width,"compact picker fits its selected label: "+id);
  }
  var picker=Ui.Find<ComboBox>(app.Window,"GpuPicker");picker.SelectedIndex=1;Pump();Check(app.History(target).GpuId=="1"&&Ui.Find<TextBlock>(app.Window,"GpuCaption").Text.Contains("5080")&&Ui.Find<TextBlock>(app.Window,"GpuValue").Text=="72 %","GPU picker drives the existing card and cache");
  Check(picker.TranslatePoint(new Point(),app.Window).Y<Ui.Find<Grid>(app.Window,"GpuChartHost").TranslatePoint(new Point(),app.Window).Y,"GPU picker sits above its chart");
  Check(Ui.Find<TextBlock>(app.Window,"GpuCaption").Text=="NVIDIA GeForce RTX 5080","GPU caption no longer repeats the picker index");
  foreach(string prefix in new[]{"Gpu","Cpu"}){var title=Ui.Find<TextBlock>(app.Window,prefix+"Title");var caption=Ui.Find<TextBlock>(app.Window,prefix+"Caption");Check(Math.Abs(title.TranslatePoint(new Point(0,title.ActualHeight/2),app.Window).Y-caption.TranslatePoint(new Point(0,caption.ActualHeight/2),app.Window).Y)<1,"small caption shares the "+prefix+" heading row");}
  Check(Math.Abs(Ui.Find<TextBlock>(app.Window,"GpuValue").TranslatePoint(new Point(),app.Window).Y-Ui.Find<TextBlock>(app.Window,"CpuValue").TranslatePoint(new Point(),app.Window).Y)<2,"GPU and CPU metric baselines align");
  Check(Math.Abs(Ui.Find<DataGrid>(app.Window,"GpuTable").TranslatePoint(new Point(),app.Window).Y-Ui.Find<DataGrid>(app.Window,"CpuTable").TranslatePoint(new Point(),app.Window).Y)<2,"process table headers align");
  foreach(string theme in new[]{"light","dark"}){DashboardTheme.Apply(app.Window,theme);CheckPickerHeaders(app.Window,theme);Check(Ratio(app.Window,"Muted","Bg")>=4.5&&Ratio(app.Window,"Muted","Surface")>=4.5,"secondary text contrast "+theme);Check(Ratio(app.Window,"InputBorder","Surface")>=3,"input outline contrast "+theme);Shot(app.Window,"detail-"+theme);}
  var overview=Ui.Find<Button>(app.Window,"OverviewButton");overview.Focus();
  overview.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(app.Window),0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump();
  var ring=(Border)overview.Template.FindName("FocusRing",overview);Check(ring.IsVisible,"keyboard focus is visible on common buttons");
  overview.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});Pump();
  overview.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseUpEvent});overview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
  Check(!(Keyboard.FocusedElement is Button)&&!ring.IsVisible,"mouse action releases button focus including programmatically selected overview cards");
  overview.Focus();
  overview.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(app.Window),0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump();
  Check(ring.IsVisible,"keyboard navigation restores the focus ring after mouse input");
  overview.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(app.Window),0,Key.Space){RoutedEvent=Keyboard.KeyDownEvent});Check(overview.IsPressed&&PointerMotion.GetState(Ui.Find<Grid>(app.Window,"OverviewGlyphFace"))==PointerFeedback.Pressed,"pressing a common button changes its rendered state");overview.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(app.Window),0,Key.Space){RoutedEvent=Keyboard.KeyUpEvent});
  app.Select(target);Pump(320);var motion=UiMotion.For(app.Window);var heading=Ui.Find<DockPanel>(app.Window,"HostHeading");var original=heading.RenderTransform;
  var pressFrame=(FrameworkElement)themeToggle.Template.FindName("ButtonBody",themeToggle);var pressOriginal=pressFrame.RenderTransform;var origin=pressFrame.RenderTransformOrigin;
  UiMotion.SetPressed(pressFrame,true);Pump(85);var scales=(TransformGroup)pressFrame.RenderTransform;double pressed=((ScaleTransform)scales.Children[1]).ScaleX;
  Check(pressed<.99&&pressed>.90,"icon button compresses subtly without changing its layout");
  UiMotion.SetPressed(pressFrame,false);Check(Math.Abs(((ScaleTransform)((TransformGroup)pressFrame.RenderTransform).Children[1]).ScaleX-pressed)<.001,"button release starts at its rendered scale");
  double peak=1;for(int i=0;i<12;i++){Pump(12);var group=pressFrame.RenderTransform as TransformGroup;if(group!=null)peak=Math.Max(peak,((ScaleTransform)group.Children[1]).ScaleX);}
  Check(peak>1&&peak<1.01,"button release has one restrained elastic overshoot");Pump(180);
  Check(Object.ReferenceEquals(pressOriginal,pressFrame.RenderTransform)&&pressFrame.RenderTransformOrigin==origin,"button release restores the original transform and pivot");
  UiMotion.SetPressed(pressFrame,true);Pump(25);app.Window.Hide();Check(Object.ReferenceEquals(pressOriginal,pressFrame.RenderTransform),"hiding while pressed clears button deformation");UiMotion.SetPressed(pressFrame,false);app.Window.Show();Pump(320);
  var switchWindow=new Window{Width=460,Height=180,ShowInTaskbar=false,Content=new UiSwitch{Content=new TextBlock{Text="协作开关测试"}}};
  switchWindow.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/NodePerch.Runtime;component/src/Views/ui_styles.xaml",UriKind.Relative)});DashboardTheme.Apply(switchWindow,"dark");switchWindow.Show();Pump(80);
  var sw=(UiSwitch)switchWindow.Content;var thumb=(System.Windows.Shapes.Ellipse)sw.Template.FindName("PART_Thumb",sw);var slide=(TranslateTransform)thumb.RenderTransform;
  sw.IsChecked=true;Pump(55);double thumbPosition=slide.X;Check(thumbPosition>0&&thumbPosition<20,"switch traverses the track instead of snapping");sw.IsChecked=false;
  Check(Math.Abs(slide.X-thumbPosition)<.01,"switch reversal preserves the current position");double min=slide.X,max=slide.X;for(int i=0;i<24;i++){Pump(14);min=Math.Min(min,slide.X);max=Math.Max(max,slide.X);}
  Check(min>=-3.5&&max<=23.5,"switch rebound stays inside its visible track");Check(slide.X==0&&!sw.HasActiveTransition,"switch settles and releases its clocks");
  sw.IsChecked=true;Pump(30);switchWindow.Hide();Check(!sw.HasActiveTransition&&slide.X==20,"hidden switch stops animation at its saved state");switchWindow.Close();
  for(int i=0;i<20;i++)motion.Reveal(heading);Check(motion.ActiveCount==(SystemParameters.ClientAreaAnimation?1:0),"repeated transitions replace rather than stack");
  Pump(260);Check(motion.ActiveCount==0&&Object.ReferenceEquals(original,heading.RenderTransform),"completed motion restores the original transform and clears clocks");
  motion.Reveal(heading);app.Window.WindowState=WindowState.Minimized;Check(motion.ActiveCount==0,"minimizing immediately cancels motion");app.Window.WindowState=WindowState.Normal;Pump();motion.Reveal(heading);app.Window.Hide();Check(motion.ActiveCount==0,"hiding immediately cancels motion");motion.Reveal(heading);Check(motion.ActiveCount==0,"hidden windows never start motion");app.Window.Show();app.Select(target);Pump();
  reconnect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(!reconnect.IsEnabled&&System.Windows.Automation.AutomationProperties.GetName(reconnect)=="正在连接…","manual reconnect gives immediate busy feedback");app.Monitor.Store(target).SetStatus("error","模拟连接失败，请检查地址。");app.Tick();Check(reconnect.IsEnabled&&System.Windows.Automation.AutomationProperties.GetName(reconnect)=="重新连接","failed connection restores retry action");
  using(var dialog=app.OpenTargetEditor(null)){app.Window.UpdateLayout();Check(app.Window.OwnedWindows.Count==0&&dialog.Root.IsVisible,"adding uses the main window");
  var tabs=Ui.Find<TabControl>(dialog.Root,"TargetTabs");
  app.Window.Width=1100;tabs.SelectedIndex=0;
  var sshList=Ui.Find<ListBox>(dialog.Root,"SshList");
  Pump(300);
  var search=Ui.Find<TextBox>(dialog.Root,"SshSearch");
  var label=(FloatingFieldChrome)search.Template.FindName("Field",search);
  var refresh=Ui.Find<Button>(dialog.Root,"RefreshSshButton");
  var listOrigin=sshList.TranslatePoint(new Point(),app.Window);
  refresh.Focus();search.Focus();
  Check(label.Raised&&search.IsKeyboardFocused,"keyboard focus raises the SSH label and immediately enables typing");
  search.Text="不存在的主机";refresh.Focus();
  Check(label.Raised&&sshList.Items.Count==0,"filtering is immediate and populated fields retain their label after blur");
  search.Focus();search.Clear();
  Check(label.Raised,"clearing the focused filter keeps the caret free");
  refresh.Focus();Pump(40);search.Focus();Pump(35);refresh.Focus();Pump(260);
  Check(!label.Raised&&!label.HasAnimatedProperties&&sshList.TranslatePoint(new Point(),app.Window)==listOrigin,"interrupted label motion settles without moving the host list");
  animationFlag.SetValue(null,false);search.Focus();
  Check(label.Raised&&!label.HasAnimatedProperties,"reduced motion raises the focused label immediately");
  refresh.Focus();animationFlag.SetValue(null,true);
  sshList.ItemsSource=new[]{new HostTarget{Name="3080 测试主机",Source="模拟 SSH 配置"},new HostTarget{Name="5080 测试主机",Source="模拟 SSH 配置"}};
  sshList.SelectedIndex=1;Pump(80);
  var container=(ListBoxItem)sshList.ItemContainerGenerator.ContainerFromIndex(0);
  var rowContent=FindDescendant<ContentPresenter>(container);
  var hostGlyph=(System.Windows.Shapes.Path)rowContent.ContentTemplate.FindName("HostGlyph",rowContent);
  double glyphY=hostGlyph.TranslatePoint(new Point(),container).Y;
  Check(hostGlyph.ActualWidth==16&&hostGlyph.Stroke==app.Window.Resources["Muted"],"unselected SSH host has a muted 16 DIP monitor");
  sshList.SelectedIndex=0;Shot(app.Window,"add-ssh-host-icons");
  var screen=(System.Windows.Shapes.Path)rowContent.ContentTemplate.FindName("SshScreenLight",rowContent);
  var frame=(Border)container.Template.FindName("Row",container);
  var manualPane=(Grid)tabs.Template.FindName("ManualPane",tabs);
  var sshPane=(Grid)tabs.Template.FindName("SshPane",tabs);
  foreach(string theme in new[]{"light","dark"}){
   DashboardTheme.Apply(app.Window,theme);sshList.SelectedIndex=1;Pump(260);
   Check(screen.Opacity==0,"previous SSH screen fades out "+theme);
   sshList.SelectedIndex=0;Pump(260);
   double glyphDrift=hostGlyph.TranslatePoint(new Point(),container).Y-glyphY;
   Check(screen.Opacity==1&&screen.Fill==app.Window.Resources["Accent"]&&hostGlyph.Stroke==app.Window.Resources["Muted"]&&((SolidColorBrush)frame.Background).Color.A==0&&Math.Abs(glyphDrift)<=1,
        "only the selected SSH screen lights up "+theme+" (opacity="+screen.Opacity+", glyph drift="+glyphDrift+")");
   tabs.SelectedIndex=1;
   PumpUntil(()=>manualPane.Opacity>.01,250);
   Check(!SystemParameters.ClientAreaAnimation||(manualPane.Opacity<1&&sshPane.Opacity>0),"SSH and manual panes overlap during transition "+theme);
   var input=Ui.Find<TextBox>(dialog.Root,"NameInput");input.Text="保留草稿";
   tabs.SelectedIndex=0;tabs.SelectedIndex=1;Pump(280);
   Check(manualPane.Opacity==1&&!sshPane.Children[0].IsVisible&&!sshPane.IsHitTestVisible&&input.Text=="保留草稿","rapid form switches preserve input and settle "+theme);
   tabs.SelectedIndex=0;Pump(260);
   Check(sshList.SelectedIndex==0&&sshPane.Children[0].IsVisible&&!manualPane.Children[0].IsVisible,"SSH choice survives round trip "+theme);
  }
  tabs.SelectedIndex=1;Shot(app.Window,"add-manual-wide");
  Check(tabs.TabStripPlacement==Dock.Left,"wide connection editor has a left configuration rail");
  foreach(string id in new[]{"NameInput","AddressInput","PortInput","UserInput","IdentityInput"}) {
      var box=Ui.Find<TextBox>(dialog.Root,id);
      var chrome=(FloatingFieldChrome)box.Template.FindName("Field",box);
      Check(!String.IsNullOrEmpty(chrome.Label)&&chrome.Label==FloatingFieldChrome.GetLabel(box)&&
            !String.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(box))&&
            chrome.Raised==(box.IsKeyboardFocusWithin||box.Text.Length>0),"manual input label and initial state: "+id);
  }
  app.Window.MinWidth=720;app.Window.Width=720;Shot(app.Window,"add-manual-compact");
  Check(tabs.TabStripPlacement==Dock.Top&&Ui.Find<TextBox>(dialog.Root,"AddressInput").ActualWidth>=80,"compact editor fits address and port with a top selector");
  dialog.Begin(new HostTarget{Id="ssh:candidate",Alias="candidate",Kind="ssh",Name="测试连接"});var connect=Ui.Find<Button>(dialog.Root,"ConnectTargetButton");Check(connect.Content.ToString()=="正在连接…"&&!connect.IsEnabled&&Ui.Find<Button>(dialog.Root,"BackButton").IsEnabled,"adding host shows busy state and keeps cancellation available");app.Window.Width=app.Window.MinWidth;app.Window.Height=app.Window.MinHeight;Shot(app.Window,"connect-busy-small");var cancel=Ui.Find<Button>(dialog.Root,"BackButton");var point=cancel.TranslatePoint(new Point(),app.Window);Check(point.Y>=0&&point.Y+cancel.ActualHeight<app.Window.ActualHeight,"connection actions fit the smaller window");dialog.Cancel();Check(connect.IsEnabled&&connect.Content.ToString()=="添加并连接","cancelling restores the add action");Ui.Find<Button>(dialog.Root,"BackButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(!dialog.Root.IsVisible&&Ui.Find<Grid>(app.Window,"DashboardPage").IsVisible,"back restores the dashboard in place");}
  var add=Ui.Find<Button>(app.Window,"AddTargetButton");
  var entryLayer=Ui.Find<Grid>(app.Window,"AddEntryLayer");
  var flyoutEditor=Ui.Find<ContentControl>(app.Window,"EntryEditor");
  var entryBack=Ui.Find<Button>(app.Window,"EntryBack");
  add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(300);
  Check(Ui.Find<Border>(app.Window,"EntryMenuPlate").ActualWidth==160&&Math.Abs(Ui.Find<Button>(app.Window,"EntrySsh").ActualHeight-43)<1,"entry menu is narrow with full height choices");
  Ui.Find<Button>(app.Window,"EntryManual").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(360);
  var compactRoot=(FrameworkElement)flyoutEditor.Content;
  var addressBox=Ui.Find<TextBox>(compactRoot,"AddressInput");
  var nameBox=Ui.Find<TextBox>(compactRoot,"NameInput");
  var portBox=Ui.Find<TextBox>(compactRoot,"PortInput");
  var entryPlate=Ui.Find<Border>(app.Window,"EntryFormPlate");
  double manualWidth=entryPlate.Width;
  Check(addressBox.IsVisible&&addressBox.ActualWidth>nameBox.ActualWidth*2&&
        nameBox.TranslatePoint(new Point(),compactRoot).Y==portBox.TranslatePoint(new Point(),compactRoot).Y,"manual entry gives the address a full row");
  addressBox.Text="compute-node.example.org";entryBack.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(45);
  Ui.Find<Button>(app.Window,"EntrySsh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(360);
  var sync=Ui.Find<FrameworkElement>(compactRoot,"SyncSshConfig");var submit=Ui.Find<Button>(compactRoot,"ConnectTargetButton");
  CheckCompactFilter(app,compactRoot,entryPlate);
  submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
  var issue=Ui.Find<TextBlock>(compactRoot,"DialogError");
  Check(entryPlate.Width<manualWidth&&Ui.Find<TextBox>(compactRoot,"SshSearch").IsVisible&&!sync.IsVisible&&issue.IsVisible&&
        issue.TranslatePoint(new Point(issue.ActualWidth,0),submit).X<=0&&issue.ActualHeight<=submit.ActualHeight,"narrow SSH page fits the error to the left of its only action");
  entryBack.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Ui.Find<Button>(app.Window,"EntryManual").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(350);
  Check(addressBox.IsVisible&&addressBox.Text=="compute-node.example.org","reversing the entry transition preserves manual fields");
  Check(!sync.IsVisible&&submit.ContentTemplate!=null&&System.Windows.Automation.AutomationProperties.GetName(submit)=="连接并添加主机","compact form has a single named connect icon");
  nameBox.Text="测试主机";submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(260);
  var waiting=Ui.Find<TextBlock>(compactRoot,"DialogProgress");
  Check(waiting.IsVisible&&waiting.Text=="等待首份采样…"&&!issue.IsVisible&&waiting.TextWrapping==TextWrapping.NoWrap&&
        Math.Abs(waiting.TranslatePoint(new Point(0,waiting.ActualHeight/2),submit).Y-submit.ActualHeight/2)<2&&
        waiting.TranslatePoint(new Point(waiting.ActualWidth,0),submit).X<=0,"sampling status fits on the same line to the left of the plug");
  Shot(app.Window,"compact-sampling-status");
  entryBack.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(260);
  Check(!entryLayer.IsVisible&&flyoutEditor.Content==null,"closing the compact editor releases its content");
  motion.StopAll();animationFlag.SetValue(null,false);toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
  Check(motion.ActiveCount==0&&Math.Abs(sidebar.Width-(app.Settings.Collapsed?68:192))<.1,"reduced motion applies the final layout without clocks");
  animationFlag.SetValue(null,systemAnimation);
  motion.Reveal(heading);app.Window.Close();Check(motion.ActiveCount==0,"closing clears remaining motion");
 }Console.WriteLine("PASS: "+checks+" UI feedback checks; "+folder);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
