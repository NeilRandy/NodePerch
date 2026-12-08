using System;using System.IO;using System.Linq;using System.Threading;
using System.Windows;using System.Windows.Controls;using System.Windows.Controls.Primitives;using System.Windows.Input;using System.Windows.Media;using System.Windows.Media.Imaging;using System.Windows.Threading;
using System.Windows.Automation.Peers;using System.Windows.Automation.Provider;
using NodePerchApp;
class UiRefreshTests {
 sealed class IdleTransport:IResourceTransport {public int Starts;public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> f,Action<string,string> s,string p){Interlocked.Increment(ref Starts);while(!c.Stop)Thread.Sleep(20);}}
 static int checks;static Window window;static string folder;
 static T Find<T>(string name)where T:class{return Ui.Find<T>((FrameworkElement)Ui.Find<ContentControl>(window,"CollaborationHost").Content,name);}
 static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
 static void Pump(int ms=30){var end=DateTime.UtcNow.AddMilliseconds(ms);do{var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(5);}while(DateTime.UtcNow<end);}
 static void Click(string name){Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(260);}
 static void Toggle(string name){var peer=new ToggleButtonAutomationPeer(Find<UiSwitch>(name));((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();Pump(340);}
 static void Shot(Window w,string name){Pump(280);w.UpdateLayout();var image=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(w);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(Path.Combine(folder,name+".png")))png.Save(file);}
 static void Space(UiSwitch control){control.Focus();control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Space){RoutedEvent=Keyboard.KeyDownEvent});control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Space){RoutedEvent=Keyboard.KeyUpEvent});Pump(340);}
 static void FocusRing(Control control,string part,string label,bool usesVisibility=false){
  control.Focus();control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump(40);
  var border=control.Template.FindName(part,control) as Border;Check(border!=null,label+" has a focus border");
  Check(usesVisibility?border.Visibility==Visibility.Visible:border.BorderBrush==window.Resources["Accent"],label+" shows keyboard focus");
  control.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});Pump(40);
  Check(usesVisibility?border.Visibility!=Visibility.Visible:border.BorderBrush!=window.Resources["Accent"],label+" clears the ring after mouse input");
 }
 [STAThread]static int Main(string[] args){
  var environment=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  environment.DispatcherUnhandledException+=(s,e)=>{Console.Error.WriteLine(e.Exception.GetType().Name+": "+e.Exception.Message);e.Handled=true;Environment.Exit(1);};
  try{folder=args[1];Directory.CreateDirectory(folder);string settings=Path.Combine(folder,"settings.json"),room=Path.Combine(folder,"room");
   var transport=new IdleTransport();using(var app=new DashboardController(args[0],settings,5,null,transport,"Local\\UiRefresh_"+Guid.NewGuid())){
    var target=new HostTarget{Id="ssh:refresh-a",Kind="ssh",Alias="refresh-a",Name="3080 工作站"};var other=new HostTarget{Id="ssh:refresh-b",Kind="ssh",Alias="refresh-b",Name="另一台主机"};
    app.Targets.Add(target);app.Targets.Add(other);app.Collaboration.Configure(target,"RandyNeil",room,true,false);app.Settings.Theme="dark";app.Window.Show();app.Tick();Pump();app.Tick();
    var session=app.Monitor.Sessions[MonitorScheduler.Key(target)];var otherSession=app.Monitor.Sessions[MonitorScheduler.Key(other)];var cache=app.Monitor.Store(target);var link=app.Collaboration.Link(target);
    app.ShowCollaboration(target);Pump(300);window=app.Window;Find<TabControl>("CollabPages").SelectedIndex=2;Pump(300);
    var enable=Find<UiSwitch>("CollabEnabled");var notify=Find<UiSwitch>("CollabNotify");var disclosure=Find<UiDisclosure>("CollabConnection");
    Check(enable.IsChecked==true&&notify.IsChecked==false&&!disclosure.IsExpanded,"saved room uses collapsed connection summary and independent switches");
    Check(enable.ActualHeight>=48&&enable.ActualHeight<=52&&notify.ActualHeight>=56&&notify.ActualHeight<=60&&enable.ActualWidth>260,"switch hit target spans the setting row");Shot(window,"settings-dark");
    FocusRing(enable,"Row","collaboration switch");FocusRing(Find<TabItem>("CollabSettings"),"FocusRing","settings tab",true);
    FocusRing((ToggleButton)disclosure.Template.FindName("PART_Header",disclosure),"Frame","identity disclosure");
    Toggle("CollabNotify");Check(link.Options.Notify&&new CollaborationHub(settings).Link(target).Options.Notify,"notification toggle persists immediately");
    Check(!session.Control.Reconnect&&!otherSession.Control.Reconnect&&app.Monitor.Sessions.Count==2,"notification toggle adds no connection or reconnect");
    Check(String.IsNullOrEmpty(link.Feedback)&&!Find<TextBlock>("CollabSettingsFeedback").IsVisible,"successful toggle needs no confirmation caption");
    Space(notify);Check(!link.Options.Notify&&!notify.HasActiveTransition,"keyboard Space turns the preference off and clears animation");
    using(var locked=File.Open(settings+".collaboration.json",FileMode.Open,FileAccess.ReadWrite,FileShare.None)){Toggle("CollabNotify");Check(!link.Options.Notify&&notify.IsChecked==false&&Find<TextBlock>("CollabSettingsFeedback").IsVisible,"failed persistence restores switch and shows an inline error");}
    Check(!new CollaborationHub(settings).Link(target).Options.Notify,"failed save preserves the settings file");
    Toggle("CollabNotify");Check(link.Options.Notify&&!Find<TextBlock>("CollabSettingsFeedback").IsVisible,"retry clears the previous settings error");
    Toggle("CollabEnabled");Check(!link.Options.Enabled&&notify.IsChecked==true&&!notify.IsEnabled,"disabling collaboration retains and disables the notification preference");
    Check(session.Control.Reconnect&&!otherSession.Control.Reconnect&&Object.ReferenceEquals(cache,app.Monitor.Store(target)),"disabling switches only the existing host session and retains resource cache");session.Control.Reconnect=false;
    disclosure.IsExpanded=true;Pump(280);Find<TextBox>("CollabName").Text="未保存的修改";Click("CollabDiscard");disclosure.IsExpanded=true;Pump(280);
    Check(Find<TextBox>("CollabName").Text=="RandyNeil","cancel discards only the connection draft");
    Find<TextBox>("CollabName").Text="Esc 放弃的内容";
    Find<TextBox>("CollabName").RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump(260);
    Check(window.IsVisible&&!disclosure.IsExpanded&&link.Options.Name=="RandyNeil","Escape cancels connection editing without closing the room");
    disclosure.IsExpanded=true;Pump(260);
    Find<TextBox>("CollabName").Text="小周";Find<TextBox>("CollabDirectory").Text="relative-room";Click("CollabApply");Check(disclosure.IsExpanded&&link.Options.Name=="RandyNeil"&&Find<TextBlock>("CollabConnectionFeedback").Text.Contains("绝对"),"invalid directory is rejected even while collaboration is off");
    Find<TextBox>("CollabDirectory").Text=room;Click("CollabApply");Check(link.Options.Name=="小周"&&!disclosure.IsExpanded&&!session.Control.Reconnect,"disabled connection edit saves without reconnecting monitoring");
    Toggle("CollabEnabled");Check(link.Options.Enabled&&notify.IsEnabled&&link.Options.Notify&&session.Control.Reconnect&&!otherSession.Control.Reconnect,"reenabling restores reminder choice and reconnects only this host");session.Control.Reconnect=false;
    Find<TabControl>("CollabPages").SelectedIndex=2;disclosure.IsExpanded=true;Pump(260);Click("CollabApply");Check(!session.Control.Reconnect,"saving unchanged connection information does not reconnect");
    Find<TabControl>("CollabPages").SelectedIndex=2;disclosure.IsExpanded=true;Pump(260);Find<TextBox>("CollabName").Text="RandyNeil";Click("CollabApply");Check(session.Control.Reconnect&&!otherSession.Control.Reconnect,"changing an enabled identity reconnects only its existing session");session.Control.Reconnect=false;
    Find<TabControl>("CollabPages").SelectedIndex=2;disclosure.IsExpanded=true;Pump(260);Find<TextBox>("CollabName").Text="正在编辑";Toggle("CollabNotify");Check(Find<TextBox>("CollabName").Text=="正在编辑"&&link.Options.Name=="RandyNeil","instant switches never save or overwrite an unfinished connection draft");Click("CollabDiscard");
    for(int i=0;i<7;i++){disclosure.IsExpanded=!disclosure.IsExpanded;Pump(20);}Pump(280);Check(!disclosure.HasActiveTransition,"rapid disclosure changes leave no animation clocks");
    Shot(window,"settings-expanded-dark");
    app.Settings.Theme="light";app.Tick();Pump(300);Check(((SolidColorBrush)enable.ActiveBrush).Color.ToString()=="#FF367B64","visible controls follow the live application theme");Shot(window,"settings-expanded-light");disclosure.IsExpanded=false;Pump(280);Shot(window,"settings-light");
    window.Width=560;window.Height=600;disclosure.IsExpanded=true;Pump(280);Find<Button>("CollabApply").BringIntoView();Pump(100);Shot(window,"settings-small");var save=Find<Button>("CollabApply");var point=save.TranslatePoint(new Point(),window);
    Check(point.X>=0&&point.X+save.ActualWidth<=window.ActualWidth&&point.Y+save.ActualHeight<window.ActualHeight,"connection actions remain reachable in a small window");
    notify.IsChecked=!notify.IsChecked;window.WindowState=WindowState.Minimized;Check(!notify.HasActiveTransition&&!disclosure.HasActiveTransition,"minimizing cancels both control animations");window.WindowState=WindowState.Normal;Pump(200);
    notify.IsChecked=!notify.IsChecked;window.Hide();Check(!notify.HasActiveTransition&&!disclosure.HasActiveTransition,"hiding clears switch and disclosure clocks");window.Show();Pump(200);
    app.ShowCollaboration(other);Pump(300);window=app.Window;
    Check(Find<TabControl>("CollabPages").SelectedIndex==2&&Find<UiDisclosure>("CollabConnection").IsExpanded,"an unconfigured host opens the editable settings page");
    Check(Find<TextBox>("CollabName").Text=="RandyNeil"&&!Find<UiDisclosure>("CollabAdvanced").IsExpanded&&Find<TextBox>("CollabDirectory").Text=="","next host prefills the nickname and hides optional location settings");
    var initialSave=Find<Button>("CollabApply");var settingsViewport=Find<ScrollViewer>("CollabSettingsScroll");
    Check(initialSave.TranslatePoint(new Point(0,initialSave.ActualHeight),settingsViewport).Y<=settingsViewport.ActualHeight,"first setup save action is visible without scrolling at the default window size");Shot(window,"first-setup");
    Check(!Find<UiSwitch>("CollabEnabled").IsVisible&&!Find<UiSwitch>("CollabEnabled").IsEnabled&&!Find<UiSwitch>("CollabNotify").IsVisible,"first setup shows identity before any collaboration switch");
    Click("CollabDiscard");Check(!Find<UiDisclosure>("CollabConnection").IsExpanded&&!app.Collaboration.Link(other).Options.Enabled,"cancel leaves an unconfigured host disabled");
    Find<UiDisclosure>("CollabConnection").IsExpanded=true;Pump(260);Find<TextBox>("CollabName").Text="";Click("CollabApply");Check(Find<TextBlock>("CollabConnectionFeedback").IsVisible&&!Find<Border>("CollabSwitches").IsVisible,"invalid identity never exposes enable switches");
    Find<TextBox>("CollabName").Text="第二位成员";Find<TextBox>("CollabDirectory").Text="";
    using(var locked=File.Open(settings+".collaboration.json",FileMode.Open,FileAccess.ReadWrite,FileShare.None)){Click("CollabApply");Check(app.Collaboration.Link(other).Options.Name==""&&!Find<Border>("CollabSwitches").IsVisible,"failed identity save leaves setup editable without enabling collaboration");}
    Click("CollabApply");
    Check(!app.Collaboration.Link(other).Options.Enabled&&Find<UiSwitch>("CollabEnabled").IsVisible&&Find<UiSwitch>("CollabEnabled").IsEnabled&&!Find<UiDisclosure>("CollabConnection").IsExpanded,"saving identity exposes enable without turning it on");
    Check(Find<TabControl>("CollabPages").SelectedIndex==2&&app.Collaboration.Link(other).Options.Directory==""&&!otherSession.Control.Reconnect,"saving identity stays in settings and leaves monitoring connected");
    Check(new CollaborationHub(settings).Link(other).Options.Name=="第二位成员"&&!new CollaborationHub(settings).Link(other).Options.Enabled,"saved identity survives restart independently of enabled state");
    Check(Find<UiDisclosure>("CollabConnection").TranslatePoint(new Point(),window).Y<Find<UiSwitch>("CollabEnabled").TranslatePoint(new Point(),window).Y,"saved identity appears above collaboration switches");Shot(window,"identity-saved");
    Toggle("CollabEnabled");Check(app.Collaboration.Link(other).Options.Enabled&&Find<TabControl>("CollabPages").SelectedIndex==0&&otherSession.Control.Reconnect,"enabling after identity save opens the room on the existing host session");
    Find<TabControl>("CollabPages").SelectedIndex=2;window.Hide();window.Show();app.ShowCollaboration(other);Pump(240);
    Check(window.IsVisible&&Find<TabControl>("CollabPages").SelectedIndex==2,"returning to the same host preserves its settings tab");
    Check(app.Monitor.Sessions.Count==2&&transport.Starts==2&&Object.ReferenceEquals(otherSession,app.Monitor.Sessions[MonitorScheduler.Key(other)]),"all settings operations reuse the two original monitoring sessions");
    app.Exit();Check(!Find<UiSwitch>("CollabEnabled").HasActiveTransition,"closing the dashboard leaves no switch animation");
   }
   Console.WriteLine("PASS: "+checks+" UI refresh checks; "+folder);return 0;
  }catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message+"\n"+ex.StackTrace);return 1;}
 }
}
