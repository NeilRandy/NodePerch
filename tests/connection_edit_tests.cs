using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using System.Threading;
using System.Windows;using System.Windows.Controls;using System.Windows.Threading;using System.Windows.Media;using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using NodePerchApp;using NodePerchCollaboration;

public sealed class EditTransport:IResourceTransport {
    public readonly List<HostTarget> Started=new List<HostTarget>();public int Active,MaxForOne;readonly Dictionary<string,int> counts=new Dictionary<string,int>();
    public readonly ManualResetEventSlim ReleaseDraft=new ManualResetEventSlim(false);
    public volatile int DraftStarts,DraftsFinished;
    public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> frame,Action<string,string> status,string known){
        if(interval!=5)throw new Exception("Wrong interval");string key=MonitorScheduler.Key(t);
        var address=t.Kind=="ssh"?(t.Overrides==null?"":t.Overrides.Address):t.Address;
        if(address=="192.0.2.97"||address=="192.0.2.98"||address=="192.0.2.99"){
            Interlocked.Increment(ref DraftStarts);
            try{
                if(address=="192.0.2.97"){status("disconnected","测试连接被拒绝");return;}
                while(!c.Stop&&(address=="192.0.2.98"||!ReleaseDraft.Wait(20))){if(address=="192.0.2.98")Thread.Sleep(20);}
                if(!c.Stop)frame(NativeTests.Frame(12));
            }finally{Interlocked.Increment(ref DraftsFinished);}
            return;
        }
        lock(Started){Started.Add(t.Copy());int count;counts.TryGetValue(key,out count);counts[key]=count+1;MaxForOne=Math.Max(MaxForOne,count+1);Active++;}
        try{c.Platform="windows";while(!c.Stop){frame(NativeTests.Frame(12));DateTime end=DateTime.UtcNow.AddSeconds(interval);while(DateTime.UtcNow<end&&!c.Stop)Thread.Sleep(10);}}
        finally{lock(Started){counts[key]--;Active--;}}
    }
}
public static class ConnectionEditTests {
    static int checks;static string folder;static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS "+name);}
    static void Reject(Action action,string name){try{action();}catch{Check(true,name);return;}Check(false,name);}
    static void Pump(int ms){var until=DateTime.UtcNow.AddMilliseconds(ms);do{var f=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>f.Continue=false));Dispatcher.PushFrame(f);Thread.Sleep(10);}while(DateTime.UtcNow<until);}
    static void Until(Func<bool> condition){var until=DateTime.UtcNow.AddSeconds(15);while(!condition()){if(DateTime.UtcNow>until)throw new Exception("Timed out");Pump(30);}}
    static void Shot(Window w,string name){w.UpdateLayout();var e=(FrameworkElement)w.Content;var b=new RenderTargetBitmap((int)e.ActualWidth,(int)e.ActualHeight,96,96,PixelFormats.Pbgra32);var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){var r=new Rect(0,0,e.ActualWidth,e.ActualHeight);dc.DrawRectangle((Brush)w.Resources["Bg"],null,r);dc.DrawRectangle(new VisualBrush(e),null,r);}b.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(b));using(var f=File.Create(Path.Combine(folder,name+".png")))encoder.Save(f);}
    static HostTarget Host(string alias,string source){return new HostTarget{Kind="ssh",Id="ssh:"+alias,Alias=alias,Name=alias=="sample"?"3080 测试主机":"另一台测试主机",Source=source};}
    static DashboardController.TargetEditor OpenFromHostMenu(DashboardController app,HostTarget target){
        const System.Reflection.BindingFlags members=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var menu=(ContextMenu)typeof(DashboardController).GetMethod("HostMenu",members).Invoke(app,new object[]{target});
        var edit=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"编辑连接"));
        edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        return (DashboardController.TargetEditor)typeof(DashboardController).GetField("dialog",members).GetValue(app);
    }
    static void SaveDialog(DashboardController app,string address,bool sync,bool shouldFail=false){
        using(var dialog=app.OpenTargetEditor(app.Targets[0])){
            Until(()=>Ui.Find<Button>(dialog.Root,"ConnectTargetButton").IsEnabled);
            Ui.Find<TextBox>(dialog.Root,"AddressInput").Text=address;
            Ui.Find<ToggleButton>(dialog.Root,"SyncSshConfig").IsChecked=sync;
            Submit(dialog);
            if(Ui.Find<TextBlock>(dialog.Root,"SshSyncStatus").Visibility==Visibility.Visible)Submit(dialog);
            Until(()=>{app.Tick();return !dialog.Root.IsVisible||Ui.Find<TextBlock>(dialog.Root,"DialogError").IsVisible;});
            Check(shouldFail?dialog.Root.IsVisible:!dialog.Root.IsVisible,shouldFail?"failed save stays on page with error":"save returns to dashboard");
            dialog.Close();
        }
    }
    static void Submit(DashboardController.TargetEditor dialog){Ui.Find<Button>(dialog.Root,"ConnectTargetButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    [STAThread]public static int Main(string[] args){try{folder=args[1];Directory.CreateDirectory(folder);Run(args[0]);Console.WriteLine("PASS: "+checks+" connection edit checks");return 0;}catch(Exception e){Console.Error.WriteLine(e.GetType().FullName);Console.Error.WriteLine(e.Message);Console.Error.WriteLine(e.StackTrace);return 1;}}
    static void Run(string root){
        string config=Environment.GetEnvironmentVariable("NODEPERCH_TEST_CONFIG"),key=Path.Combine(folder,"sample key");File.WriteAllText(key,"fixture, not a key");
        string original="# fixture\r\nHost sample # keep host comment\r\n    HostName 192.0.2.10 # keep address comment\r\n    User tester\r\n    IdentityFile \""+key.Replace('\\','/')+"\"\r\n    ServerAliveInterval 30\r\nHost other\r\n    HostName 192.0.2.20\r\n    User someone\r\nHost *\r\n    Port 2222\r\n";
        File.WriteAllText(config,original,new UTF8Encoding(true));byte[] before=File.ReadAllBytes(config);var host=Host("sample",config);
        var resolved=SshConnectionSettings.Resolve(host);Check(resolved.Address=="192.0.2.10"&&resolved.User=="tester"&&resolved.Port==2222&&Path.GetFullPath(resolved.IdentityFile)==key,"OpenSSH resolves address, user, inherited port and spaced key path");
        var unchanged=SshConnectionSettings.Edited(host,resolved,host.Name,resolved.Address,resolved.User,"2222",resolved.IdentityFile);Check(unchanged.Overrides==null,"unchanged form does not freeze inherited options");
        var edited=SshConnectionSettings.Edited(host,resolved,host.Name,"192.0.2.11","newuser","2200",resolved.IdentityFile);
        Check(edited.Id==host.Id&&edited.Alias==host.Alias&&edited.Overrides.IdentityFile==null,"editing retains alias identity and untouched key inheritance");
        var effective=SshConnectionSettings.Resolve(edited);Check(effective.Address=="192.0.2.11"&&effective.User=="newuser"&&effective.Port==2200,"local overrides really reach OpenSSH");
        Check(File.ReadAllBytes(config).SequenceEqual(before),"local overrides leave SSH config byte-for-byte unchanged");
        string setting=Path.Combine(folder,"roundtrip.json");HostSettings.Save(new DashboardSettings{Targets=new[]{edited}},setting);Check(HostSettings.Read(setting).Targets[0].Overrides.Port==2200,"local overrides survive settings reload");
        Reject(()=>SshConnectionSettings.Edited(host,resolved,host.Name,"-oProxyCommand=bad","user","22",resolved.IdentityFile),"reject address option injection");
        Reject(()=>SshConnectionSettings.Edited(host,resolved,host.Name,"host","user","0",resolved.IdentityFile),"reject invalid port");
        Reject(()=>SshConnectionSettings.Edited(host,resolved,host.Name,"host","user","22",Path.Combine(folder,"missing-key")),"reject newly selected missing key");
        var plan=new SshConfigEdit(config,"sample");plan.Apply(edited);plan.Verify(edited);
        string after=File.ReadAllText(config);Check(File.ReadAllBytes(plan.BackupPath).SequenceEqual(before),"sync creates exact recoverable backup");
        Check(after.Contains("# keep address comment")&&after.Contains("ServerAliveInterval 30")&&after.Substring(after.IndexOf("Host other"))==original.Substring(original.IndexOf("Host other")),"sync preserves comments, other hosts and unrelated options");
        Check(File.ReadAllBytes(config).Take(3).SequenceEqual(new byte[]{239,187,191})&&!after.Replace("\r\n","").Contains("\n"),"sync preserves BOM and CRLF");
        plan.Restore();Check(File.ReadAllBytes(config).SequenceEqual(before),"save failure can restore exact original config");
        plan=new SshConfigEdit(config,"sample");File.AppendAllText(config,"# concurrent change\r\n");Reject(()=>plan.Apply(edited),"concurrent file changes are rejected");Check(File.ReadAllText(config).EndsWith("# concurrent change\r\n"),"concurrent user edits are preserved");
        File.WriteAllText(config,"Host sample other\n HostName old\n");Reject(()=>new SshConfigEdit(config,"sample").Apply(edited),"shared host block cannot be rewritten");
        File.WriteAllText(config,"Host sample\n HostName old\nHost sample\n User old\n");Reject(()=>new SshConfigEdit(config,"sample").Apply(edited),"duplicate host blocks cannot be rewritten");
        File.WriteAllText(config,"Host sample\n IdentityFile a\n IdentityFile b\n");var keyEdit=edited.Copy();keyEdit.Overrides.IdentityFile=key;Reject(()=>new SshConfigEdit(config,"sample").Apply(keyEdit),"multiple inherited keys cannot be silently discarded");
        File.WriteAllText(config,"Host *\n HostName 192.0.2.99\n"+original);plan=new SshConfigEdit(config,"sample");plan.Apply(edited);Reject(()=>plan.Verify(edited),"earlier SSH rules overriding synced changes are detected");plan.Restore();
        File.WriteAllBytes(config,before);
        string settings=Path.Combine(folder,"settings.json");HostSettings.Save(new DashboardSettings{Targets=new[]{host,Host("other",config)},Theme="dark"},settings);
        var transport=new EditTransport();using(var app=new DashboardController(root,settings,(int?)5,null,transport,"Local\\ConnectionEdit_"+Guid.NewGuid()+"_")){
            app.Window.Show();app.Tick();Pump(100);app.Tick();Until(()=>transport.Active==2);var first=app.Targets[0];var other=app.Targets[1];var otherSession=app.Monitor.Sessions[MonitorScheduler.Key(other)];var otherStore=app.Monitor.Store(other);
            app.Collaboration.Configure(first,"测试成员","/shared/room",true,true);var opts=app.Collaboration.Link(first).Options;opts.RoomId=Guid.NewGuid().ToString();opts.Cursor=12;opts.ClearedRoomId=opts.RoomId;opts.ClearedThrough=8;
            opts.Pending=new Command{id=app.Collaboration.Settings.ClientId,seq=1,op="message",roomId=opts.RoomId,text="pending"};app.Collaboration.Settings.Sequence=1;app.Collaboration.Link(first).SetPending(opts.Pending);
            using(var dialog=OpenFromHostMenu(app,first)){
                Check(dialog!=null,"existing host context menu opens the connection editor");
                var plate=Ui.Find<Border>(app.Window,"EntryFormPlate");
                var slide=(TranslateTransform)plate.RenderTransform;
                double top=Canvas.GetTop(plate);
                if(SystemParameters.ClientAreaAnimation){
                    Pump(25);
                    Check(slide.X<0&&Math.Abs(slide.Y)<.01&&Canvas.GetTop(plate)==top&&plate.Opacity<1&&
                        Math.Abs(plate.Clip.Bounds.Height-plate.Height)<.01,"edit enters from the left at full height and fades in at a fixed vertical position");
                }
                Until(()=>Ui.Find<Button>(dialog.Root,"ConnectTargetButton").IsEnabled);
                Pump(240);
                Check(Math.Abs(slide.X)<.01&&Math.Abs(slide.Y)<.01&&plate.Opacity==1,"edit settles fully visible at its anchor");
                var canvas=Ui.Find<Canvas>(app.Window,"EntryCanvas");
                var row=(ListBoxItem)Ui.Find<ListBox>(app.Window,"HostList").ItemContainerGenerator.ContainerFromItem(first);
                Check(plate.IsVisible&&plate.ActualWidth<=362&&(FrameworkElement)Ui.Find<ContentControl>(app.Window,"EntryEditor").Content==dialog.Root&&
                    Ui.Find<Grid>(app.Window,"DashboardPage").IsVisible&&!Ui.Find<ContentControl>(app.Window,"ConnectionPage").IsVisible&&
                    app.Window.OwnedWindows.Count==0&&Math.Abs(Canvas.GetLeft(plate)-row.TranslatePoint(new Point(row.ActualWidth,0),canvas).X-10)<2,
                    "edit is a narrow in-window panel anchored beside its host");
                Check(Ui.Find<TextBlock>(app.Window,"EntryTitle").Text=="编辑连接"&&Ui.Find<Button>(app.Window,"EntryClose").IsVisible&&
                    !Ui.Find<Button>(app.Window,"EntryBack").IsVisible&&!Ui.Find<Border>(app.Window,"EntryMenuPlate").IsVisible,
                    "edit opens the manual form directly with a close action");
                Check(Ui.Find<TextBox>(dialog.Root,"AddressInput").Text==resolved.Address&&Ui.Find<TextBox>(dialog.Root,"UserInput").Text==resolved.User,"edit dialog prefills actual connection values");
                var sync=Ui.Find<ToggleButton>(dialog.Root,"SyncSshConfig");
                var submit=Ui.Find<Button>(dialog.Root,"ConnectTargetButton");
                var status=Ui.Find<TextBlock>(dialog.Root,"SshSyncStatus");
                Check(sync.IsVisible&&sync.IsEnabled&&sync.IsChecked!=true&&!status.IsVisible,"SSH sync defaults off with a quiet footer");
                Check(submit.ActualWidth==36&&submit.ContentTemplate!=null&&submit.ToolTip==null&&sync.ToolTip==null&&
                      Ui.Find<Button>(app.Window,"EntryClose").ToolTip==null&&app.Window.FindName("EntryMore")==null&&
                      sync.TranslatePoint(new Point(sync.ActualWidth,0),submit).X<0,"the opt-in icon sits immediately before the named connect icon");
                Shot(app.Window,"edit-dark");
                double height=plate.ActualHeight;
                var address=Ui.Find<TextBox>(dialog.Root,"AddressInput");
                address.Text="192.0.2.98";
                byte[] saved=File.ReadAllBytes(settings);
                Submit(dialog);
                Check(status.Visibility==Visibility.Visible&&status.Text.Contains("是否同步")&&transport.DraftStarts==0&&
                      ReferenceEquals(app.Targets[0],first)&&File.ReadAllBytes(settings).SequenceEqual(saved),"first click asks for scope without connecting or saving");
                if(SystemParameters.ClientAreaAnimation)Check(submit.ContentTemplate==dialog.Root.FindResource("CompactSpinnerIcon"),"the first click starts a short rotation");
                Pump(390);
                Check(submit.ContentTemplate==dialog.Root.FindResource("CompactConfirmIcon")&&plate.ActualHeight==height,"confirmation becomes a check without changing panel height");
                sync.IsChecked=true;Pump(40);
                Check(status.Text.Contains("将同步写入")&&((FrameworkElement)sync.Template.FindName("SyncMark",sync)).IsVisible,"sync choice changes the confirmation text");
                Shot(app.Window,"edit-dark-confirm");
                sync.IsChecked=false;address.Text="192.0.2.97";Pump(40);
                Check(!status.IsVisible,"editing the draft resets confirmation");
                Submit(dialog);Submit(dialog);
                Until(()=>{app.Tick();return Ui.Find<TextBlock>(dialog.Root,"DialogError").IsVisible;});
                Check(address.Text=="192.0.2.97"&&ReferenceEquals(app.Targets[0],first)&&File.ReadAllBytes(settings).SequenceEqual(saved)&&
                      File.ReadAllBytes(config).SequenceEqual(before),"failed draft verification keeps fields, the live host and both files");
                address.Text="192.0.2.98";Submit(dialog);Submit(dialog);
                Until(()=>transport.DraftStarts==2);
                Check(ReferenceEquals(app.Monitor.Sessions[MonitorScheduler.Key(first)].Target,first)&&
                      Ui.Find<TextBlock>(dialog.Root,"DialogProgress").IsVisible,"validation waits for a fresh sample while the old alias keeps running");
                Ui.Find<Button>(app.Window,"EntryClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(()=>!dialog.Root.IsVisible&&transport.DraftsFinished==2);
                Check(ReferenceEquals(app.Targets[0],first)&&File.ReadAllBytes(config).SequenceEqual(before),"closing the panel discards unsaved edits");
            }
            var changed=app.Edit(first,edited);Until(()=>{app.Tick();return transport.Started.Count>=3;});
            Check(transport.Started.Last().Overrides.Address=="192.0.2.11","new worker uses edited destination");Check(transport.MaxForOne==1,"old worker exits before replacement starts");
            Check(ReferenceEquals(otherSession,app.Monitor.Sessions[MonitorScheduler.Key(other)])&&ReferenceEquals(otherStore,app.Monitor.Store(other)),"other host connection and history remain untouched");
            var kept=app.Collaboration.Link(changed).Options;Check(ReferenceEquals(kept,opts)&&kept.Name=="测试成员"&&kept.Enabled&&kept.Notify&&kept.Directory=="/shared/room"&&kept.Pending!=null&&kept.ClearedThrough==8,"collaboration identity, preferences and pending operation retained");
            int starts=transport.Started.Count;app.Edit(changed,changed.Copy());Pump(100);app.Tick();Check(transport.Started.Count==starts,"unchanged save does not reconnect");
            app.SetEnabled(app.Targets[0],false);Pump(100);app.Tick();var paused=app.Targets[0].Copy();paused.Overrides.Address="192.0.2.12";app.Edit(app.Targets[0],paused);Pump(100);app.Tick();Check(!app.Targets[0].Enabled&&transport.Active==1,"editing paused host keeps it paused");
            transport.ReleaseDraft.Set();
            SaveDialog(app,"192.0.2.99",false);Check(app.Targets[0].Overrides.Address=="192.0.2.99"&&!app.Targets[0].Enabled&&File.ReadAllBytes(config).SequenceEqual(before),"a fresh sample enables local save while keeping an edited paused host paused");
            using(var dialog=app.OpenTargetEditor(app.Targets[0])){
                Until(()=>Ui.Find<Button>(dialog.Root,"ConnectTargetButton").IsEnabled);
                var address=Ui.Find<TextBox>(dialog.Root,"AddressInput");
                string originalAddress=address.Text;
                address.Text="192.0.2.98";
                address.Text=originalAddress;
                Ui.Find<ToggleButton>(dialog.Root,"SyncSshConfig").IsChecked=true;
                int probes=transport.DraftStarts;
                byte[] saved=File.ReadAllBytes(settings);
                Submit(dialog);
                Until(()=>!dialog.Root.IsVisible);
                Check(transport.DraftStarts==probes&&File.ReadAllBytes(config).SequenceEqual(before)&&File.ReadAllBytes(settings).SequenceEqual(saved),
                      "reverted address with a preexisting override skips sync, validation and both writes");
            }
            SaveDialog(app,"192.0.2.14",true);Check(app.Targets[0].Overrides==null&&SshConnectionSettings.Resolve(app.Targets[0]).Address=="192.0.2.14","sync button updates config then returns to inheritance");
            byte[] syncedConfig=File.ReadAllBytes(config),savedSettings=File.ReadAllBytes(settings);File.Delete(settings);Directory.CreateDirectory(settings);
            try{SaveDialog(app,"192.0.2.15",true,true);Check(File.ReadAllBytes(config).SequenceEqual(syncedConfig),"local save failure rolls SSH config back");Check(SshConnectionSettings.Resolve(app.Targets[0]).Address=="192.0.2.14","failed sync does not redirect current host");}
            finally{Directory.Delete(settings);File.WriteAllBytes(settings,savedSettings);}
            File.WriteAllBytes(config,before);
            var manual=HostSettings.Manual("manual","192.0.2.1","user",22,"",false);app.Collaboration.Configure(manual,"成员","",true,false);var manualNext=manual.Copy();manualNext.Address="192.0.2.2";
            app.Targets.Add(manual);
            Ui.Find<Button>(app.Window,"ToggleSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(340);
            using(var dialog=OpenFromHostMenu(app,manual)){
                Until(()=>Ui.Find<Button>(dialog.Root,"ConnectTargetButton").IsEnabled);
                Pump(240);
                Check(Ui.Find<TextBox>(dialog.Root,"AddressInput").Text=="192.0.2.1"&&!Ui.Find<ToggleButton>(dialog.Root,"SyncSshConfig").IsVisible&&
                    Math.Abs(Ui.Find<Border>(app.Window,"SidebarSurface").ActualWidth-68)<1&&Ui.Find<Border>(app.Window,"EntryFormPlate").IsVisible,
                    "manual host edits use the same compact form from the collapsed sidebar");
                Shot(app.Window,"edit-folded-manual");
            }
            app.Targets.Remove(manual);
            app.Collaboration.MoveConnection(MonitorScheduler.Key(manual),MonitorScheduler.Key(manualNext),()=>{});Check(app.Collaboration.Link(manualNext).Options.Name=="成员","manual destination edits can retain collaboration settings");
            app.Window.Close();
        }
        Check(transport.Active==0,"exit releases all test sessions");Check(File.ReadAllBytes(config).SequenceEqual(before),"UI checks did not modify SSH fixture config");
    }
}
