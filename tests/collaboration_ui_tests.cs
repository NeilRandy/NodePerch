using System;using System.IO;using System.Linq;using System.Threading;using System.Web.Script.Serialization;
using System.Windows;using System.Windows.Automation;using System.Windows.Controls;using System.Windows.Input;using System.Windows.Media;using System.Windows.Media.Imaging;using System.Windows.Threading;
using NodePerchApp;using NodePerchCollaboration;
class CollaborationUiTests {
 sealed class IdleTransport:IResourceTransport {public int Starts;public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> f,Action<string,string> s,string p){Interlocked.Increment(ref Starts);while(!c.Stop)Thread.Sleep(50);}}
 sealed class FixtureKeyboard:KeyboardDevice {readonly bool shift;public FixtureKeyboard(bool shift):base(InputManager.Current){this.shift=shift;}protected override KeyStates GetKeyStatesFromSystem(Key key){return shift&&key==Key.LeftShift?KeyStates.Down:KeyStates.None;}}
 static int count;static DashboardController app;static HostTarget target;static Window window;static string room,folder;static string peer=Guid.NewGuid().ToString();static long peerSeq;
 static readonly JavaScriptSerializer json=new JavaScriptSerializer();
 static void Check(bool v,string text){if(!v)throw new Exception(text);count++;Console.WriteLine("PASS "+text);}
 static T FindVisual<T>(DependencyObject parent) where T:DependencyObject {
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
   var child=VisualTreeHelper.GetChild(parent,i);var found=child as T??FindVisual<T>(child);
   if(found!=null)return found;
  }
  return null;
 }
 static void CheckArrival(ItemsControl feed,bool mine,string theme){
  var row=(StackPanel)feed.Items[feed.Items.Count-1];
  var bubble=(FrameworkElement)row.Children[1];
  var group=bubble.RenderTransform as TransformGroup;
  var move=group==null?null:group.Children.OfType<TranslateTransform>().LastOrDefault();
  Check(!SystemParameters.ClientAreaAnimation||(move!=null&&(mine?move.X==0&&move.Y!=0:move.X!=0&&move.Y==0)),(mine?"own bubble rises ":"received bubble slides from left ")+theme);
 }
 static double Linear(byte c){double x=c/255.0;return x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);}
 static double Lum(Brush brush){var c=((SolidColorBrush)brush).Color;return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);}
 static double BadgeContrast(Border badge){double a=Lum(badge.Background),b=Lum(((TextBlock)badge.Child).Foreground);return (Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);}
 static string UsageText(FrameworkElement root){return ((CollaborationUsage)Ui.Find<ContentControl>(root,"UsageSummary").Content).Summary;}
 static void Page(int index){Find<TabControl>("CollabPages").SelectedIndex=index;Pump();}
 static T Find<T>(string name)where T:class{return Ui.Find<T>((FrameworkElement)Ui.Find<ContentControl>(window,"CollaborationHost").Content,name);}
 static void Pump(){var f=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>f.Continue=false));Dispatcher.PushFrame(f);}
 static MenuItem MenuEntry(ContextMenu menu,string label){return menu.Items.OfType<MenuItem>().Single(item=>Equals(item.Header,label));}
 static void Filter(bool activity){
  var menu=OpenMessageMenu();var item=MenuEntry(menu,"显示系统动态");
  Check(item.IsCheckable&&item.IsChecked!=activity,"filter menu reflects current view");
  item.IsChecked=activity;item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));menu.IsOpen=false;Pump();
 }
 static ContextMenu OpenMessageMenu(){
  var button=Find<Button>("CollabMore");
  // RaiseEvent alone omits the focus change of a real button click. WPF restores
  // that focus when closing the popup, which also controls the active tab.
  button.Focus();button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
  return button.ContextMenu;
 }
 static bool Closed(ContentControl host){
  var deadline=DateTime.UtcNow.AddSeconds(1);
  while(host.IsVisible&&DateTime.UtcNow<deadline){Pump();System.Threading.Thread.Sleep(5);}
  return !host.IsVisible;
 }
 static void Click(string name){Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
 static KeyEventArgs KeyPress(Key key,bool shift=false,bool up=false){var e=new KeyEventArgs(new FixtureKeyboard(shift),PresentationSource.FromVisual(window),Environment.TickCount,key){RoutedEvent=up?Keyboard.PreviewKeyUpEvent:Keyboard.PreviewKeyDownEvent};Find<TextBox>("CollabText").RaiseEvent(e);Pump();return e;}
 static void Composition(RoutedEvent kind){var box=Find<TextBox>("CollabText");box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,new TextComposition(InputManager.Current,box,"中文")){RoutedEvent=kind});Pump();}
 static Envelope Other(string id,long seq,string op,string name,string text=""){return RoomStore.Apply(room,new Command{id=id,name=name,seq=seq,op=op,minutes=60,text=text},RoomStore.Now());}
 static void Publish(){var value=Other(app.Collaboration.Settings.ClientId,0,"poll","甲");app.Collaboration.Link(target).Publish(json.DeserializeObject(json.Serialize(value)));app.Tick();Pump();}
 static void Performance(HostTarget host){var now=DateTime.UtcNow;for(int i=0;i<=120;i++){var value=Fields.Object("host","本地测试数据","cpu",24+i%11,"memory",Fields.Object("available",42.5,"total",64),"gpus",new[]{Fields.Object("index",0,"name","NVIDIA GeForce RTX 5080","util",60+i%17,"free",8192,"total",16384,"jobs",new object[0])},"processes",new object[0]);FramePublisher.Publish(app.Monitor.Store(host),value,now.AddSeconds((i-120)*5),"windows");}app.Tick();Pump();}
 static void Commit(){var command=app.Collaboration.Link(target).Pending();Check(command!=null,"operation submitted through existing collaboration hub");var result=RoomStore.Apply(room,command,RoomStore.Now());app.Collaboration.Link(target).Publish(json.DeserializeObject(json.Serialize(result)));app.Tick();Pump();}
 static void Shot(string name){Shot(window,name);}
 static void Shot(Window view,string name){view.UpdateLayout();Pump();var bitmap=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(Path.Combine(folder,name+".png")))encoder.Save(stream);}
 [STAThread]static int Main(string[] args){try{folder=args[1];room=Path.Combine(folder,"room");RoomStore.Initialize(room);
  target=new HostTarget{Id="ssh:ui-room",Kind="ssh",Alias="ui-room",Name="5080 训练主机"};
  var transport=new IdleTransport();using(app=new DashboardController(args[0],Path.Combine(folder,"settings.json"),5,null,transport,"Local\\UiCoop_"+Guid.NewGuid())){
   app.Settings.Theme="dark";app.Targets.Add(target);app.Collaboration.Configure(target,"甲",room,true,false);app.Window.Show();Pump();
   Other(peer,++peerSeq,"request","乙","正在训练模型，预计一小时。");Other(peer,++peerSeq,"start","乙");
   string c=Guid.NewGuid().ToString(),d=Guid.NewGuid().ToString();Other(c,1,"request","丙","完成一组推理对比");Other(d,1,"request","丁","测试显存占用");
   foreach(string note in new[]{"我正在跑最后一组训练，预计还需要半小时。","结果会保存在实验目录中，不影响大家的数据。","结束后我会在这里释放登记，大家可以先排队。"})Other(peer,++peerSeq,"message","乙",note);
   Publish();Performance(target);var link=app.Collaboration.Link(target);var card=(Button)Ui.Find<WrapPanel>(app.Window,"OverviewCards").Children[0];
   Check(app.Window.OwnedWindows.Count==0&&UsageText(card).Contains("乙正在使用 · 下一位 · 丙"),"overview shows cached usage before any collaboration window opens");
   Check(!UsageText(card).Contains("未同步"),"fresh connected room summary has no stale marker");Shot(app.Window,"usage-overview-active");
   app.Select(target);Pump();Check(UsageText(app.Window).Contains("乙正在使用 · 下一位 · 丙"),"detail reads the same usage cache");
   var usageControl=Ui.Find<ContentControl>(app.Window,"UsageSummary");var statusLabel=Ui.Find<TextBlock>(app.Window,"StatusLabel");
   Check(Math.Abs(usageControl.TranslatePoint(new Point(0,usageControl.ActualHeight/2),app.Window).Y-statusLabel.TranslatePoint(new Point(0,statusLabel.ActualHeight/2),app.Window).Y)<1,"usage capsules share the connection status row");
   foreach(string mode in new[]{"dark","light"}){app.Settings.Theme=mode;DashboardTheme.Apply(app.Window,mode);app.Tick();Pump();var pill=(Border)usageControl.Template.FindName("CurrentPill",usageControl);var name=(TextBlock)usageControl.Template.FindName("UsageName",usageControl);double a=Lum(pill.Background),b=Lum(name.Foreground);Check((Math.Max(a,b)+.05)/(Math.Min(a,b)+.05)>=4.5,"active usage capsule text contrast "+mode);}
   app.Settings.Theme="dark";DashboardTheme.Apply(app.Window,"dark");app.Tick();Pump();
   Shot(app.Window,"usage-detail-active");
   app.Collaboration.Submit(target,"message","收到，我会先排队，等你结束后再开始。",60,peer);Commit();
   window=app.Window;Ui.Find<Button>(window,"CollaborationButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
   var host=Ui.Find<ContentControl>(window,"CollaborationHost");var anchorButton=Ui.Find<Button>(window,"CollaborationButton");Check(host.IsVisible&&window.OwnedWindows.Count==0,"inline collaboration opens without another window");Check(Math.Abs(host.TranslatePoint(new Point(host.ActualWidth,0),window).X-anchorButton.TranslatePoint(new Point(anchorButton.ActualWidth,0),window).X)<2,"bubble follows the button right edge");
   anchorButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Check(Closed(host),"same button dismisses the bubble");
   app.ShowCollaboration(target);Pump();Find<TextBlock>("CollabOwner").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});Check(host.IsVisible,"click inside stays open");
   statusLabel.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});Pump();Check(Closed(host),"click on the dashboard dismisses the bubble");
   app.ShowCollaboration(target);Pump();Find<TabItem>("CollabRoomTab").RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump();Check(Closed(host),"Escape dismisses the bubble");
   app.ShowCollaboration(target);Pump();
   Check(Find<TabControl>("CollabPages").SelectedIndex==0,"configured room opens its room tab by default");
   Check(Find<TextBlock>("CollabOwnerPresenceText").Text=="在线"&&Find<Border>("CollabOwnerPresence").CornerRadius.TopLeft==12,"owner presence is a labeled rounded capsule");
   var firstQueue=(StackPanel)Find<ItemsControl>("CollabQueue").Items[0];Check(((Grid)firstQueue.Children[0]).Children.OfType<Border>().Any(x=>Convert.ToString(x.Tag)=="presence"&&((TextBlock)x.Child).Text=="在线"),"queue members use the same presence capsule");
   foreach(string mode in new[]{"dark","light"}){
    app.Settings.Theme=mode;Publish();Check(BadgeContrast(Find<Border>("CollabOwnerPresence"))>=4.5,"online badge text contrast "+mode);
    var offline=Other(app.Collaboration.Settings.ClientId,0,"poll","甲");offline.state.members.First(m=>m.id==peer).seen=offline.now-46;offline.state.members.First(m=>m.id==c).seen=offline.now-46;
    link.Publish(offline);app.Tick();Pump();Check(Find<TextBlock>("CollabOwnerPresenceText").Text=="离线"&&Find<TextBlock>("CollabOwner").Text.Contains("乙正在使用"),"offline badge preserves the registered owner "+mode);
    Check(BadgeContrast(Find<Border>("CollabOwnerPresence"))>=4.5,"offline badge text contrast "+mode);Shot("presence-"+mode);
   }
   Check(!Find<FrameworkElement>("CollabOfferDot").IsVisible,"registered owner keeps the queue dot off");
   link.Publish(new Envelope{error="模拟断线"});app.Tick();Pump();Check(Find<TextBlock>("CollabOwnerPresenceText").Text=="未同步","lost room connection does not falsely mark members offline");
   app.Settings.Theme="dark";Publish();
   Check(Find<Button>("CollabRequest").IsVisible&&!Find<Button>("CollabStart").IsVisible&&!Find<Button>("CollabFinish").IsVisible,"only the relevant primary action is visible");
   Check(new[]{"CollabName","CollabDirectory","CollabMinutes","CollabRequestNote","CollabText","CollabCandidates"}.All(n=>!String.IsNullOrEmpty(AutomationProperties.GetName(Find<FrameworkElement>(n)))),"all editable fields have accessible names");
   Page(1);var rows=Find<ItemsControl>("CollabMessages");Check(((FrameworkElement)rows.Items[0]).HorizontalAlignment==HorizontalAlignment.Left&&((FrameworkElement)rows.Items[rows.Items.Count-1]).HorizontalAlignment==HorizontalAlignment.Right,"peer bubbles align left and local identity aligns right even while peer owns the host");
   Other(c,2,"message","甲","和你同名的另一位成员。请按客户端身份区分我们。");Publish();Check(((FrameworkElement)rows.Items[rows.Items.Count-1]).HorizontalAlignment==HorizontalAlignment.Left,"same nickname never becomes the local identity");
   Filter(true);Check(rows.Items.Cast<FrameworkElement>().Any(x=>Equals(x.Tag,"activity"))&&rows.Items.Cast<FrameworkElement>().Where(x=>Convert.ToString(x.Tag)=="activity").All(x=>x.HorizontalAlignment==HorizontalAlignment.Center),"system events stay separate and centered");Filter(false);
   Find<TextBox>("CollabText").Text="聊天草稿";
   double composerY=Find<TextBox>("CollabText").TranslatePoint(new Point(),window).Y;
   Page(0);Click("CollabRequest");
   Check(Find<StackPanel>("CollabRequestForm").IsVisible&&!Find<TextBox>("CollabText").IsVisible,"queue form occupies only its tab");
   Page(1);Check(Math.Abs(Find<TextBox>("CollabText").TranslatePoint(new Point(),window).Y-composerY)<2,"switching tabs keeps message composer anchored");Page(0);
   var crowdedRoom=Other(app.Collaboration.Settings.ClientId,0,"poll","甲");
   for(int i=0;i<24;i++)crowdedRoom.state.queue.Add(new Ticket{id=Guid.NewGuid().ToString(),name="队员 "+i,minutes=30,text="等待使用"});
   link.Publish(crowdedRoom);app.Tick();Pump();
   Check(Find<ScrollViewer>("CollabQueueScroll").ScrollableHeight>0,"long queue scrolls inside its remaining space");
   Publish();
   var roomTab=Find<TabItem>("CollabRoomTab");
   var tabs=Find<TabControl>("CollabPages");
   var strip=(CollaborationTabStrip)tabs.Template.FindName("TabStrip",tabs);
   Check(strip.IsVisible&&strip.Columns==3&&roomTab.TranslatePoint(new Point(),host).Y>=Find<Button>("CollabClose").ActualHeight,"three equal tabs fit below the collaboration title");
   foreach(TabItem item in tabs.Items){
    var nav=(NavigationButton)item.Template.FindName("TabButton",item);
    Check(nav!=null&&Math.Abs(item.ActualWidth-roomTab.ActualWidth)<1,"collaboration tab has an equal-width release target");
    typeof(NavigationButton).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(nav,null);
    Pump();
    Check(tabs.SelectedItem==item&&strip.SelectedIndex==tabs.SelectedIndex&&FindVisual<System.Windows.Shapes.Path>(nav)!=null,"clicking the icon tab selects the matching page and underline");
   }
   double fixedHeight=host.ActualHeight;Page(1);Check(host.ActualHeight==fixedHeight&&Find<Button>("CollabMore").IsVisible,"chat keeps the same frame and exposes the menu");Page(2);
   Check(host.ActualHeight==fixedHeight&&!Find<Button>("CollabMore").IsVisible,"settings uses the same frame without a message menu");Page(0);
   foreach(string theme in new[]{"dark","light"}){
    app.Settings.Theme=theme;Publish();
    var button=Find<Button>("CollabRequestSubmit");button.ApplyTemplate();
    var face=(Border)button.Template.FindName("Face",button);
    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
    var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",flags).GetValue(null);
    var press=(DependencyPropertyKey)typeof(System.Windows.Controls.Primitives.ButtonBase).GetField("IsPressedPropertyKey",flags).GetValue(null);
    Check(face!=null&&Equals(face.Background,window.Resources["Accent"]),"collaboration action uses the theme face "+theme);
    button.SetValue(hover,true);Check(PointerMotion.GetState(face)==PointerFeedback.Hover,"action face lifts on hover "+theme);
    button.SetValue(press,true);Check(PointerMotion.GetState(face)==PointerFeedback.Pressed,"action face settles on press "+theme);
    button.ClearValue(press);button.ClearValue(hover);
    var closeButton=Find<Button>("CollabClose");
    var closeGlyph=(FrameworkElement)closeButton.Content;
    Check(closeButton.Width==33 && Math.Abs(closeButton.ActualWidth-33)<1 && closeGlyph.Width==10,
        "compact close keeps its hit target "+theme+" ("+closeButton.ActualWidth+" / "+closeGlyph.Width+")");
    var drawing=VisualTreeHelper.GetDrawing(strip);
    var marker=drawing.Children.OfType<GeometryDrawing>().Single();
    Check(marker.Bounds.Width==24&&marker.Bounds.Height==3&&Equals(marker.Brush,window.Resources["Accent"]),"current collaboration tab uses a short theme-colored underline "+theme);
    Shot("request-"+theme);
   }
   app.Settings.Theme="dark";Publish();
   Find<TextBox>("CollabRequestNote").Text=new string('长',500);Pump();
   Check(Find<TextBox>("CollabRequestNote").ActualHeight<=56,"long note stays in a bounded editor");Shot("request-long-note");
   window.Height=760;Pump();
   Check(host.ActualHeight<=window.ActualHeight,"queue fits the main window");Shot("request-short");
   window.MinHeight=420;window.Height=480;Pump();
   Check(Find<ScrollViewer>("CollabPageScroll").ScrollableHeight>0,"very short windows retain page scrolling as a fallback");
   Find<Button>("CollabRequestSubmit").BringIntoView();Pump();var submitPoint=Find<Button>("CollabRequestSubmit").TranslatePoint(new Point(),Find<ScrollViewer>("CollabPageScroll"));
   Check(submitPoint.Y>=0&&submitPoint.Y+Find<Button>("CollabRequestSubmit").ActualHeight<=Find<ScrollViewer>("CollabPageScroll").ActualHeight+1,"request submit remains reachable in a short window");
   window.MinWidth=600;window.Width=620;window.Height=560;Pump();Shot("request-narrow");
   double tabBottom=roomTab.TranslatePoint(new Point(0,roomTab.ActualHeight),host).Y;
   Check(tabBottom<=Find<ScrollViewer>("CollabPageScroll").TranslatePoint(new Point(),host).Y&&tabBottom<90,"narrow panel keeps tabs above the scrollable content");
   window.Width=1080;window.Height=800;Pump();Find<ScrollViewer>("CollabPageScroll").ScrollToTop();Pump();
   Check(host.ActualWidth<=416&&host.ActualHeight<=600,"desktop bubble stays bounded");
   Find<TextBox>("CollabRequestNote").Text="申请用于论文实验";Find<TextBox>("CollabMinutes").Text="abc";Click("CollabRequestSubmit");
   Check(app.Collaboration.Link(target).Pending()==null&&Find<TextBlock>("CollabFeedback").Text.Contains("1440"),"invalid duration stays in the request form");
   Check(Find<TextBlock>("CollabFeedback").IsVisible,"duration error remains visible in the queue");Shot("request-error");
   Find<TextBox>("CollabMinutes").Text="45";Click("CollabRequestSubmit");
   Check(!Find<Button>("CollabRequestSubmit").IsEnabled&&Find<Button>("CollabRequestSubmit").Content.ToString()=="提交中…","queue request shows busy feedback on the action");
   Check(app.Collaboration.Link(target).Pending().text=="申请用于论文实验"&&Find<TextBox>("CollabText").Text=="聊天草稿","application note and message draft are independent");Commit();
   Check(Find<TextBlock>("CollabMyStatus").Text.Contains("3")&&!Find<StackPanel>("CollabRequestForm").IsVisible&&Find<Button>("CollabCancel").IsVisible,"confirmed request becomes a queue position");
   var queue=Find<ItemsControl>("CollabQueue");var ownCancel=Find<Button>("CollabCancel");
   Check(Find<TextBlock>("CollabQueueTitle").Text=="等待队列 · 3 人"&&((StackPanel)queue.Items[2]).IsAncestorOf(ownCancel),"cancel action belongs to the local ticket in the multi-person queue");
   Check(!((Grid)((StackPanel)queue.Items[2]).Children[0]).Children.OfType<Border>().Any()&&Find<Border>("CollabQueueSection").BorderThickness.Top==0,"own row uses its action instead of a presence badge and the queue has no rule");Shot("queue-my-position");
   Page(1);Find<TextBox>("CollabText").Clear();
   var deadline=DateTime.UtcNow.AddSeconds(1);
   while(strip.HasAnimatedProperties&&DateTime.UtcNow<deadline){Thread.Sleep(8);Pump();}
   Check(!strip.HasAnimatedProperties&&strip.SelectedIndex==1,"underline settles at the message tab before capturing both themes");
   Shot("collaboration-dark");
   app.Settings.Theme="light";app.Tick();Shot("collaboration-light");
   for(int i=0;i<28;i++)Other(peer,++peerSeq,"message","乙","历史留言 "+(i+1)+"：正在测试模型，请保留训练结果。");Publish();
   var messages=Find<ItemsControl>("CollabMessages");var existing=messages.Items[0];Publish();Check(Object.ReferenceEquals(existing,messages.Items[0]),"heartbeat does not rebuild the transcript");
   var scroll=Find<ScrollViewer>("CollabMessageScroll");scroll.ScrollToTop();Pump();double offset=scroll.VerticalOffset;Other(peer,++peerSeq,"message","乙","新消息不会打断阅读。");Publish();
   Check(Object.ReferenceEquals(existing,messages.Items[0])&&Find<FrameworkElement>("CollabUnreadDot").IsVisible,"new peer message marks unread while reading history");
   Check(Math.Abs(scroll.VerticalOffset-offset)<1&&Find<Button>("CollabNewMessages").IsVisible,"new message preserves history position and shows an unread action");Click("CollabNewMessages");Pump();
   Check(scroll.ScrollableHeight-scroll.VerticalOffset<8&&!Find<FrameworkElement>("CollabUnreadDot").IsVisible,"reaching latest clears the unread dot");
   Find<TextBox>("CollabText").Text="中文输入法测试";Composition(TextCompositionManager.PreviewTextInputStartEvent);KeyPress(Key.Enter);
   Check(link.Pending()==null,"Enter during composition never sends");Composition(TextCompositionManager.PreviewTextInputEvent);KeyPress(Key.Enter);Check(link.Pending()==null,"candidate confirmation remains guarded until key release");KeyPress(Key.Enter,false,true);
   Check(!KeyPress(Key.ImeProcessed).Handled&&link.Pending()==null,"IME processed keys remain owned by the input method");KeyPress(Key.ImeProcessed,false,true);
   var input=Find<TextBox>("CollabText");input.Focus();input.Text="me@example";input.CaretIndex=input.Text.Length;Pump();
   Check(!Find<FrameworkElement>("CollabMentions").IsVisible,"email address leaves the mention picker closed");
   input.Text="@";input.CaretIndex=1;Pump();KeyPress(Key.Escape);Check(host.IsVisible&&!Find<FrameworkElement>("CollabMentions").IsVisible,"Escape dismisses the picker before the room");
   for(int i=0;i<12;i++) Other(Guid.NewGuid().ToString(),0,"poll","测试成员"+i);
   Publish();input.Text="@测";input.CaretIndex=input.Text.Length;Pump();
   var mentionList=Find<ListBox>("CollabCandidates");
   var listScroll=FindVisual<ScrollViewer>(mentionList);
   var listBar=(System.Windows.Controls.Primitives.ScrollBar)listScroll.Template.FindName("PART_VerticalScrollBar",listScroll);
   Check(listBar.IsVisible&&listBar.ActualWidth<=7&&Find<Border>("CollabMentions").ActualWidth<=180&&mentionList.ActualHeight<=100,"many mention candidates fit the compact list and thin scrollbar");
   for(int i=0;i<9;i++){KeyPress(Key.Down);KeyPress(Key.Down,false,true);}
   Check(mentionList.SelectedIndex==9&&listScroll.VerticalOffset>0,"keyboard selection scrolls through the compact mention list");
   Shot("mention-overflow");KeyPress(Key.Escape);
   input.Text="@乙";input.CaretIndex=input.Text.Length;Pump();
   Check(Find<ListBox>("CollabCandidates").IsVisible&&Find<ListBox>("CollabCandidates").Items.Count==1,"at-sign filters room members inline");Shot("mention-picker");Composition(TextCompositionManager.PreviewTextInputStartEvent);KeyPress(Key.Enter);Composition(TextCompositionManager.PreviewTextInputEvent);KeyPress(Key.Enter);Check(!Find<Button>("CollabMentionChip").IsVisible&&link.Pending()==null,"IME confirmation cannot pick a mention or send");KeyPress(Key.Enter,false,true);
   KeyPress(Key.Enter);KeyPress(Key.Enter);Check(link.Pending()==null&&Find<Button>("CollabMentionChip").IsVisible&&input.Text=="","Enter selects a mention without sending the draft");KeyPress(Key.Enter,false,true);
   var shiftEnter=KeyPress(Key.Enter,true);Check(!shiftEnter.Handled&&link.Pending()==null&&Find<TextBox>("CollabText").AcceptsReturn,"Shift Enter stays with the multiline editor");
   Find<TextBox>("CollabText").Text="谢谢，我已排队。\r\n训练结束后提醒我。";Check(KeyPress(Key.Enter).Handled&&link.Pending()!=null,"plain Enter sends the multiline draft");Check(link.Pending().to==peer,"mentioned member ID reaches the room command");var seq=link.Pending().seq;KeyPress(Key.Enter);Check(link.Pending().seq==seq,"repeated Enter cannot duplicate a pending send");
   Check(!link.ConfirmationTimedOut(DateTime.UtcNow.AddSeconds(29)),"confirmation is not timed out before thirty seconds");
   typeof(CollaborationLink).GetField("pendingSince",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(link,DateTime.UtcNow.AddSeconds(-31));
   app.Tick();Pump();
   Check(Find<Button>("CollabSend").Content.ToString()=="等待确认"&&!Find<Button>("CollabSend").IsEnabled&&Find<TextBlock>("CollabMessageFeedback").IsVisible&&Find<TextBlock>("CollabMessageFeedback").Text.Contains("超时"),"confirmation timeout replaces endless sending with an inline explanation");
   Check(link.Pending().seq==seq&&Find<TextBox>("CollabText").Text.Contains("谢谢"),"timeout retains the command identity and submitted draft");
   Shot("message-confirmation-timeout");
   app.Collaboration.Configure(target,"甲",room,true,false);Check(link.ConfirmationTimedOut(DateTime.UtcNow),"saving settings does not reset a pending confirmation deadline");
   // Constructor recovery is covered independently of this window's settings path.
   var restoredLink=new CollaborationLink(new CollaborationOptions{Pending=link.Pending()});
   Check(!restoredLink.ConfirmationTimedOut(DateTime.UtcNow)&&restoredLink.ConfirmationTimedOut(DateTime.UtcNow.AddSeconds(31)),"restored operations receive a bounded new confirmation window");
   Commit();Check(Find<TextBox>("CollabText").Text=="","successful send clears only the submitted draft");Check(!Find<TextBlock>("CollabMessageFeedback").IsVisible&&link.Feedback==""&&!link.ConfirmationTimedOut(DateTime.UtcNow.AddHours(1)),"late confirmation clears timeout without a success caption");
   Find<TextBox>("CollabText").Text="";KeyPress(Key.Enter);Check(link.Pending()==null&&!Find<TextBlock>("CollabMessageFeedback").IsVisible,"empty Enter does nothing");
   Find<TextBox>("CollabText").Text="失败后保留的草稿";KeyPress(Key.Enter);link.Publish(new Envelope{state=Other(peer,0,"poll","乙").state,ack=new Reply{seq=link.Pending().seq,ok=false,error="模拟写入失败，请稍后重试。"}});app.Tick();Pump();
   Check(Find<TextBox>("CollabText").Text=="失败后保留的草稿"&&Find<TextBlock>("CollabMessageFeedback").IsVisible,"failed send retains the draft and shows the reason");KeyPress(Key.Enter);Find<TextBox>("CollabText").Text="发送中另写的新草稿";Commit();Check(Find<TextBox>("CollabText").Text=="发送中另写的新草稿","late acknowledgement preserves a newer draft");Find<TextBox>("CollabText").Clear();
   Other(peer,++peerSeq,"message","乙",new string('长',500));Publish();Shot("collaboration-long-message");Check(Find<ItemsControl>("CollabMessages").ActualWidth<=Find<ScrollViewer>("CollabMessageScroll").ViewportWidth,"maximum-length message wraps inside the transcript");
   Page(0);Other(c,3,"cancel","丙");Other(d,2,"cancel","丁");Other(peer,++peerSeq,"finish","乙");Publish();
   Check(UsageText(app.Window).Contains("待你确认开始"),"usage summary follows queue-only updates without a resource frame");
   Check(Find<Button>("CollabStart").IsVisible&&Find<TextBlock>("CollabOwner").Text=="轮到你了"&&Equals(Find<System.Windows.Shapes.Path>("CollabStateIcon").Tag,"SeatWaiting"),"queue head receives a clear start action");
   Check(Find<TextBlock>("CollabQueueTitle").Text=="我的申请"&&((StackPanel)queue.Items[0]).IsAncestorOf(ownCancel)&&!Find<StackPanel>("CollabOwnerSection").IsAncestorOf(ownCancel),"the sole personal application keeps cancellation in its row");
   var toolbarDot=Ui.Find<FrameworkElement>(window,"CollaborationOfferDot");
   foreach(string theme in new[]{"light","dark"}){
    app.Settings.Theme=theme;Publish();
    Check(Find<FrameworkElement>("CollabOfferDot").IsVisible&&toolbarDot.IsVisible&&Find<Button>("CollabStart").IsEnabled,"both offer dots visible for my turn "+theme);
    Click("CollabClose");app.Tick();Pump();Check(toolbarDot.IsVisible,"toolbar still reminds while panel is closed "+theme);
    app.ShowCollaboration(target);Page(0);Publish();
   }
   var countdown=Find<TextBlock>("CollabOwnerMeta");
   var closeToDeadline=Other(peer,0,"poll","乙");closeToDeadline.now=closeToDeadline.state.offerAt+1;link.Publish(closeToDeadline);app.Tick();Pump();
   Check(countdown.Text.Contains("4 分 59 秒"),"offer countdown shows minutes and seconds");Shot("collaboration-offer");
   closeToDeadline.now=closeToDeadline.state.offerAt+255;link.Publish(closeToDeadline);app.Tick();Pump();
   Check(countdown.Text.Contains("45 秒")&&!countdown.Text.Contains("分"),"final minute uses seconds");
   closeToDeadline.now=closeToDeadline.state.offerAt+301;link.Publish(closeToDeadline);app.Tick();Pump();Check(!toolbarDot.IsVisible&&!Find<FrameworkElement>("CollabOfferDot").IsVisible&&!Find<Button>("CollabStart").IsEnabled,"expired offer hides both reminders and disables acceptance");
   link.Publish(new Envelope{error="模拟断线"});app.Tick();Pump();Check(!toolbarDot.IsVisible&&!Find<FrameworkElement>("CollabOfferDot").IsVisible&&!ownCancel.IsEnabled,"stale ticket cannot be cancelled");Publish();
   Click("CollabCancel");Check(link.Pending()!=null&&link.Pending().op=="cancel"&&!ownCancel.IsEnabled&&Equals(ownCancel.Content,"取消中…"),"row action submits cancellation once and shows pending feedback");
   Commit();Check(queue.Items.Count==0&&!Find<Border>("CollabQueueSection").IsVisible&&!ownCancel.IsVisible,"confirmed cancellation removes the row and hides the empty section");
   Click("CollabRequest");Click("CollabRequestSubmit");Commit();
   Click("CollabStart");Check(!toolbarDot.IsVisible&&!Find<FrameworkElement>("CollabOfferDot").IsVisible,"accepting clears both reminders immediately");Commit();Check(Find<Button>("CollabFinish").IsVisible&&!Find<Button>("CollabStart").IsVisible&&Equals(Find<System.Windows.Shapes.Path>("CollabStateIcon").Tag,"IconCheck"),"start switches to finish action");
   Check(app.Collaboration.Usage(target,DateTime.UtcNow).Summary=="你正在使用","summary distinguishes local owner and empty queue");
   Check(((Border)usageControl.Template.FindName("NextPill",usageControl)).Visibility==Visibility.Collapsed,"empty queue does not leave a second capsule");
   link.Publish(new Envelope{error="模拟协作中断"});app.Tick();Pump();Check(UsageText(app.Window).Contains("你正在使用 · 未同步"),"error envelopes preserve last valid usage and mark stale");Publish();
   Check(app.Collaboration.Usage(target,DateTime.UtcNow.AddSeconds(16)).Summary.EndsWith("未同步"),"expired collaboration state is marked stale");
   app.ShowOverview();app.ShowCollaboration(target);Pump();Check(!app.IsOverview&&Ui.Find<TextBlock>(window,"HostTitle").Text==target.Name&&host.IsVisible,"opening collaboration from overview selects the host in the dashboard");Check(transport.Starts==1&&app.Monitor.Sessions.Count==1,"summary rendering and window switching add no connections");
   Check(app.Monitor.Store(target).Read(true,DateTime.UtcNow).Samples.Length<=121,"summary updates retain the existing ten-minute resource cache");
   target.Enabled=false;app.Tick();Pump();Check(!Find<Button>("CollabFinish").IsEnabled&&Find<TextBlock>("CollabOwnerMeta").Text.Contains("上次登记 · 你正在使用")&&Equals(Find<System.Windows.Shapes.Path>("CollabStateIcon").Tag,"IconInfo"),"paused monitoring keeps usage visible and disables new operations");target.Enabled=true;Publish();
   Find<TextBox>("CollabText").Text="保留的新草稿";Click("CollabFinish");Commit();Check(!Find<FrameworkElement>("CollabOfferDot").IsVisible&&!Ui.Find<FrameworkElement>(window,"CollaborationOfferDot").IsVisible&&!Find<FrameworkElement>("CollabQueueSection").IsVisible,"empty queue keeps both reminders off");Check(Find<TextBlock>("CollabOwner").Text=="无人登记"&&Equals(Find<System.Windows.Shapes.Path>("CollabStateIcon").Tag,"SeatEmpty")&&Equals(Find<Button>("CollabRequest").Content,"申请使用"),"empty host shows available seat and request action");Check(Find<TextBox>("CollabText").Text=="保留的新草稿","usage actions never erase a message draft");
   foreach(string theme in new[]{"light","dark"}){
    app.Settings.Theme=theme;Page(1);Publish();
    var feed=Find<ItemsControl>("CollabMessages");Find<ScrollViewer>("CollabMessageScroll").ScrollToEnd();Pump();
    Other(peer,++peerSeq,"message","乙","来自左边");Publish();CheckArrival(feed,false,theme);
    Find<TextBox>("CollabText").Text="从下方出现";Click("CollabSend");Commit();CheckArrival(feed,true,theme);
    Page(0);Other(peer,++peerSeq,"message","乙","在其他页收到");Publish();Page(1);
    var history=(FrameworkElement)((StackPanel)feed.Items[feed.Items.Count-1]).Children[1];
    Check(!(history.RenderTransform is TransformGroup),"tab return shows missed history without entry motion "+theme);
   }
   Page(0);
   Check(app.Collaboration.Usage(target,DateTime.UtcNow).Summary=="无人登记使用","empty registration never claims the hardware is idle");
   window.Width=620;window.Height=560;Pump();app.Tick();Shot("collaboration-narrow");
   Page(1);Check(!Find<Grid>("CollabUsagePane").IsVisible&&Find<TextBox>("CollabText").IsVisible,"narrow panel keeps messages separate from the queue");
   Find<TabControl>("CollabPages").SelectedIndex=2;Find<UiDisclosure>("CollabConnection").IsExpanded=true;Pump();Shot("collaboration-settings-narrow");
   Page(1);
   Pump();var send=Find<Button>("CollabSend");var location=send.TranslatePoint(new Point(0,0),window);Check(location.X>=0&&location.X+send.ActualWidth<=window.ActualWidth,"send action fits the narrow window");
   Shot("collaboration-narrow-message");
   Check(rows.Items.Cast<FrameworkElement>().All(x=>x.ActualWidth<=Find<ScrollViewer>("CollabMessageScroll").ViewportWidth*0.79),"message bubbles fit the narrow transcript");
   app.ShowOverview();Pump();Check(!Ui.Find<ContentControl>(app.Window,"UsageSummary").IsVisible,"overview header hides the previous detail summary");Shot(app.Window,"usage-overview");app.Select(target);Pump();Shot(app.Window,"usage-detail");
   app.Collaboration.Configure(target,"甲",room,false,false);app.Tick();Pump();Check(!Ui.Find<ContentControl>(app.Window,"UsageSummary").IsVisible,"disabled collaboration takes no summary space");app.Collaboration.Configure(target,"甲",room,true,false);Publish();
   app.Window.Hide();Pump();Check(!window.IsVisible&&host.Visibility==Visibility.Collapsed,"hiding the dashboard collapses the collaboration bubble");
   app.Window.Show();app.ShowCollaboration(target);Pump();Check(host.IsVisible,"reopening restores the existing collaboration window");
   Page(1);var retained=Find<TextBox>("CollabText");retained.Focus();retained.Text="保留的新草稿 @乙";retained.CaretIndex=retained.Text.Length;Pump();KeyPress(Key.Enter);KeyPress(Key.Enter,false,true);retained.Text="保留的新草稿";Page(0);
   Other(peer,++peerSeq,"message","乙","另一条新消息");Publish();Check(Find<FrameworkElement>("CollabUnreadDot").IsVisible,"other tab announces peer messages");
   var savedUnread=new CollaborationHub(Path.Combine(folder,"settings.json")).Link(target).Options.UnreadMessage;Check(savedUnread>0,"unread message survives reopening the local settings");
   var second=new HostTarget{Id="ssh:second-ui",Kind="ssh",Alias="second-ui",Name="第二台主机"};app.Targets.Add(second);app.Collaboration.Configure(second,"甲",room,true,false);app.Select(second);Pump();Check(window.OwnedWindows.Count==0&&Find<TextBox>("CollabText").Text==""&&Ui.Find<TextBlock>(window,"HostTitle").Text==second.Name,"switching host retargets the bubble with its own draft");Find<TextBox>("CollabText").Text="第二台草稿";app.Select(target);Pump();Check(Find<FrameworkElement>("CollabUnreadDot").IsVisible&&Find<TextBox>("CollabText").Text=="保留的新草稿","first host retains its unread marker and draft");Page(1);Check(Find<Button>("CollabMentionChip").IsVisible&&Find<Button>("CollabMentionChip").Content.ToString().Contains("乙"),"first host restores its selected mention");app.Tick();Pump();Check(new CollaborationHub(Path.Combine(folder,"settings.json")).Link(target).Options.UnreadMessage==0,"reading this room saves its read position across restart");Click("CollabMentionChip");Check(!Find<Button>("CollabMentionChip").IsVisible,"mention chip can be removed");app.Select(second);Pump();Check(!Find<FrameworkElement>("CollabUnreadDot").IsVisible&&!Find<Button>("CollabMentionChip").IsVisible&&Find<TextBox>("CollabText").Text=="第二台草稿","other host isolates unread state, recipient and draft");
   app.Collaboration.Link(second).Publish(new Envelope{state=new RoomState{roomId="other",owner=new Ticket{id=peer,name=new string('乙',24)},queue=new System.Collections.Generic.List<Ticket>{new Ticket{id=c,name=new string('丙',24)}}}});Performance(second);app.ShowOverview();Pump();var otherCard=(Button)Ui.Find<WrapPanel>(app.Window,"OverviewCards").Children[1];Check(UsageText(otherCard).Contains(new string('丙',24))&&!UsageText(card).Contains(new string('乙',24)),"each host reads only its own room state");
   app.Window.Width=780;Pump();app.Tick();Shot(app.Window,"usage-overview-long-names");app.Select(second);Pump();Shot(app.Window,"usage-detail-long-names");   var bar=Ui.Find<Grid>(app.Window,"HostStatusBar");var longUsage=Ui.Find<ContentControl>(app.Window,"UsageSummary");var nextPill=(Border)longUsage.Template.FindName("NextPill",longUsage);
   Check(bar.ActualHeight<=28&&longUsage.TranslatePoint(new Point(longUsage.ActualWidth,0),bar).X<=bar.ActualWidth+1,"long nicknames stay in a single bounded status row");
   Check(nextPill.IsVisible&&nextPill.ActualWidth>70&&System.Windows.Automation.AutomationProperties.GetName(longUsage).Contains(new string('丙',24)),"long names retain the next participant capsule and full accessible name");
   app.Select(target);app.ShowCollaboration(target);Page(1);app.Remove(second);app.Tick();Pump();Check(host.IsVisible&&window.OwnedWindows.Count==0,"removing another host leaves current bubble usable");messages=Find<ItemsControl>("CollabMessages");scroll=Find<ScrollViewer>("CollabMessageScroll");
   for(int i=0;i<125;i++)Other(peer,++peerSeq,"message","乙","滚动保留测试 "+i);Publish();
   Check(messages.Items.Count<=120,"incremental transcript still obeys the room history limit");
   scroll.ScrollToVerticalOffset(scroll.ScrollableHeight/2);Pump();var anchor=messages.Items.Cast<FrameworkElement>().First(row=>row.TranslatePoint(new Point(0,row.ActualHeight),scroll).Y>0);double anchorBefore=anchor.TranslatePoint(new Point(),scroll).Y;
   for(int i=0;i<3;i++)Other(peer,++peerSeq,"message","乙","淘汰旧消息后继续阅读 "+i);Publish();
   Check(messages.Items.Contains(anchor)&&Math.Abs(anchor.TranslatePoint(new Point(),scroll).Y-anchorBefore)<2,"evicting expired messages preserves the visible reading anchor");
   window.Width=1080;window.Height=800;app.Settings.Theme="dark";app.Tick();Pump();int sessionsBeforeClear=transport.Starts;
   Find<TextBox>("CollabText").Text="清理时保留草稿";KeyPress(Key.Enter);var clearingPending=link.Pending();
   string roomBeforeClear=File.ReadAllText(Path.Combine(room,"nodeperch-state.json"));long cursorBeforeClear=link.Options.Cursor,sequenceBeforeClear=app.Collaboration.Settings.Sequence;
   var clearMenu=OpenMessageMenu();
   Check(!clearMenu.Items.OfType<Separator>().Any()&&clearMenu.FontSize==13,"compact message menu has no divider");
   Check(clearMenu.IsOpen&&MenuEntry(clearMenu,"清空本机显示").IsEnabled&&!MenuEntry(clearMenu,"恢复历史显示").IsEnabled,"message menu offers local clear with restore initially disabled");
   clearMenu.UpdateLayout();var menuImage=new RenderTargetBitmap((int)Math.Ceiling(clearMenu.ActualWidth),(int)Math.Ceiling(clearMenu.ActualHeight),96,96,PixelFormats.Pbgra32);menuImage.Render(clearMenu);var menuEncoder=new PngBitmapEncoder();menuEncoder.Frames.Add(BitmapFrame.Create(menuImage));using(var stream=File.Create(Path.Combine(folder,"message-options-dark.png")))menuEncoder.Save(stream);
   MenuEntry(clearMenu,"清空本机显示").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));clearMenu.IsOpen=false;Pump();
   Check(messages.Items.Count==0&&Find<TextBlock>("CollabEmptyTitle").Text=="已清空本机显示","local clearing renders an explicit empty state");
   Check(link.Pending()==clearingPending&&Find<TextBox>("CollabText").Text=="清理时保留草稿","local clearing preserves pending sends and the editor draft");
   Check(File.ReadAllText(Path.Combine(room,"nodeperch-state.json"))==roomBeforeClear&&link.Options.Cursor==cursorBeforeClear&&app.Collaboration.Settings.Sequence==sequenceBeforeClear,"local clearing writes no room data, command or notification cursor");
   long cleared=link.Options.ClearedThrough;string clearedRoom=link.Options.ClearedRoomId;
   var reopened=new CollaborationHub(Path.Combine(folder,"settings.json"));Check(reopened.Link(target).Options.MessageFloor(clearedRoom)==cleared,"local history cutoff survives restarting the client");
   Check(new CollaborationHub(Path.Combine(folder,"other-member.json")).Link(target).Options.MessageFloor(clearedRoom)==0,"another member has an independent history view");
   app.Collaboration.Configure(target,"甲",room,true,false);Check(link.Options.MessageFloor(clearedRoom)==cleared,"saving collaboration settings preserves the local cutoff");
   Publish();Check(messages.Items.Count==0,"heartbeat cannot restore cleared history");Filter(true);Check(messages.Items.Count==0,"switching to system activity cannot restore cleared history");Filter(false);
   Shot("messages-cleared-dark");app.Settings.Theme="light";app.Tick();Shot("messages-cleared-light");window.Width=620;window.Height=560;Pump();Shot("messages-cleared-narrow");
   Check(Find<Button>("CollabMore").ActualWidth>=36&&Find<Button>("CollabMore").TranslatePoint(new Point(36,0),window).X<=window.ActualWidth,"message options fit the narrow layout");
   Commit();Check(messages.Items.Count==1,"late confirmation after local clearing displays the newly committed message");
   Other(peer,++peerSeq,"message","乙","清理后的新留言");Publish();Check(messages.Items.Count==2,"new peer messages continue after clearing");
   var restoreMenu=OpenMessageMenu();Check(MenuEntry(restoreMenu,"恢复历史显示").IsEnabled,"cleared history can be restored");MenuEntry(restoreMenu,"恢复历史显示").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));restoreMenu.IsOpen=false;Pump();Check(messages.Items.Count>2&&link.Options.ClearedThrough==0,"restore redisplays room history still available in cache");
   using(var lockedPreferences=new FileStream(Path.Combine(folder,"settings.json.collaboration.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){
    int beforeCount=messages.Items.Count;var failedMenu=OpenMessageMenu();MenuEntry(failedMenu,"清空本机显示").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));failedMenu.IsOpen=false;Pump();
    Check(messages.Items.Count==beforeCount&&link.Options.ClearedThrough==0&&Find<TextBlock>("CollabMessageFeedback").Text.Contains("无法保存"),"failed local save keeps history visible and explains the failure");
   }
   Check(transport.Starts==sessionsBeforeClear,"clearing and restoring history never creates or reconnects a session");
   app.Collaboration.ClearMessages(target,new RoomState{roomId=clearedRoom,eventSeq=cleared});Check(link.Options.MessageFloor("replacement-room")==0,"a replacement room is not hidden by the previous cutoff");
   app.Collaboration.Configure(target,"甲",Path.Combine(folder,"other-room"),true,false);Check(app.Collaboration.Usage(target,DateTime.UtcNow).Summary=="协作未同步","changing room clears the previous room summary");
   Check(link.Options.ClearedThrough==0&&link.Options.ClearedRoomId=="","changing directory resets only that host's local history cutoff");
   app.Exit();
  }
  Console.WriteLine("PASS: "+count+" collaboration UI checks; "+folder);return 0;
 }catch(Exception e){Console.Error.WriteLine(e);if(app!=null)app.Dispose();return 1;}}
}
