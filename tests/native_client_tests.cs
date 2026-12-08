using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using NodePerchApp;

public sealed class FixtureTransport:IResourceTransport {
    public int Starts,Stops,Active,MaxActive;public readonly List<int> Intervals=new List<int>();
    public void Run(HostTarget target,int interval,ConnectionControl c,Action<object> frame,Action<string,string> status,string known){Interlocked.Increment(ref Starts);int active=Interlocked.Increment(ref Active);lock(Intervals){Intervals.Add(interval);MaxActive=Math.Max(MaxActive,active);}try{c.Platform="windows";while(!c.Stop){frame(NativeTests.Frame(12));DateTime until=DateTime.UtcNow.AddSeconds(interval);while(DateTime.UtcNow<until&&!c.Stop&&!c.Reconnect)Thread.Sleep(20);c.Reconnect=false;}}finally{Interlocked.Increment(ref Stops);Interlocked.Decrement(ref Active);}}
}
public static class NativeTests {
    static int checks;static string folder,root;
    static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);checks++;Console.WriteLine("PASS "+name);}
    static void Reject(Action action,string name){bool threw=false;try{action();}catch{threw=true;}Check(threw,name);}
    static object Obj(params object[] pairs){return Fields.Object(pairs);}
    public static object Frame(double cpu){return Obj("updated",DateTimeOffset.Now.ToString("o"),"host","测试工作站","cpu",cpu,"memory",Obj("available",28.5,"total",64,"swap_used",0,"swap_total",8),"network",Obj("interface","Ethernet","rx_bps",1048576,"tx_bps",1024),"disks",new[]{Obj("paths",new[]{"C:\\"},"free",256,"total",1024)},"gpus",new[]{Obj("index",0,"name","NVIDIA GeForce RTX 3080","util",48,"free",6144,"total",10240,"temperature",49,"power",125,"jobs",new[]{Obj("pid",100,"name","python.exe","type","C","memory",2048,"memory_source","windows","start_ticks",1),Obj("pid",101,"name","unknown.exe","type","G","memory",null)})},"processes",new[]{Obj("pid",100,"start_ticks",1,"name","python.exe","cpu",cpu,"rss_mib",1234),Obj("pid",101,"start_ticks",1,"name","idle.exe","cpu",0.01,"rss_mib",5000),Obj("pid",102,"start_ticks",1,"name","unknown.exe","cpu",null,"rss_mib",null)});}
    static void CheckGroups(DashboardController app,HostTarget first,HostTarget second) {
        var sample=Obj("processes",new[]{Obj("pid",1,"name","chrome.exe","cpu",3,"rss_mib",10),
            Obj("pid",2,"name","chrome.exe","cpu",5,"rss_mib",20),Obj("pid",3,"name","python","cpu",2),
            Obj("pid",4,"name","python","cpu",1),Obj("pid",5,"name","svchost.exe","cpu",18,"rss_mib",300),Obj("pid",6,"name","unclassified.exe","cpu",2,"rss_mib",5)},"gpus",new[]{Obj("index",0,"name","GPU","total",1000,
                "jobs",new[]{Obj("pid",1,"name","WeChat.exe","type","G","memory",40),Obj("pid",2,"name","WeChatAppEx.exe","type","C")})});
        var filter=Ui.Find<ComboBox>(app.Window,"CpuProcessFilter");
        var gpuFilter=Ui.Find<ComboBox>(app.Window,"ProcessFilter");
        var grid=Ui.Find<DataGrid>(app.Window,"CpuTable");
        var gpuGrid=Ui.Find<DataGrid>(app.Window,"GpuTable");
        app.View.Update(sample,DateTime.Now);
        app.View.Sort("Cpu","Name");
        app.View.Sort("Gpu","Name");
        Check(filter.Template.FindName("LayoutSwitch",filter)==null,"filter contains only process filters");
        var rows=(System.Data.DataView)grid.ItemsSource;
        var header=rows.Cast<System.Data.DataRowView>().Single(r=>(bool)r["IsHeader"]);
        Check(rows.Count==8&&String.Join("|",rows.Cast<System.Data.DataRowView>().Where(r=>Equals(r["IsCategory"],true)).Select(r=>(string)r["DisplayName"]))=="应用和计算任务|其他进程|后台进程"&&(double)header["CPU"]==8&&(double)header["MemoryMiB"]==30,"application totals and independent Python jobs");
        grid.ScrollIntoView(header);grid.UpdateLayout();
        var cell=(ContentPresenter)grid.Columns[0].GetCellContent(header);
        cell.ApplyTemplate();
        var expand=(Button)cell.ContentTemplate.FindName("Expand",cell);
        var firstGlyph=(Image)cell.ContentTemplate.FindName("ProgramGlyph",cell);
        var topX=firstGlyph.TranslatePoint(new Point(),grid).X;
        var plain=rows.Cast<System.Data.DataRowView>().First(r=>Equals(r["Name"],"python"));
        grid.ScrollIntoView(plain);grid.UpdateLayout();
        var plainCell=(ContentPresenter)grid.Columns[0].GetCellContent(plain);
        var plainGlyph=(Image)plainCell.ContentTemplate.FindName("ProgramGlyph",plainCell);
        Check(Math.Abs(plainGlyph.TranslatePoint(new Point(),grid).X-topX)<.8,"single programs align with expandable applications");
        grid.ScrollIntoView(header);grid.UpdateLayout();
        cell=(ContentPresenter)grid.Columns[0].GetCellContent(header);cell.ApplyTemplate();
        expand=(Button)cell.ContentTemplate.FindName("Expand",cell);
        expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        app.View.Update(sample,DateTime.Now);
        Check(rows.Count==10&&rows.Cast<System.Data.DataRowView>().Count(r=>(bool)r["IsChild"])==2,"expanded PIDs survive sampling");
        app.View.Sort("Gpu","MemoryMiB");
        var gpuRows=(System.Data.DataView)gpuGrid.ItemsSource;
        Check(gpuRows.Count==1&&gpuRows[0].Row.IsNull("MemoryMiB"),"GPU helper aliases grouped with unknown total preserved");
        gpuFilter.SelectedIndex=2;
        Check(gpuRows.Count==1&&!(bool)gpuRows[0]["IsHeader"]&&(int)gpuRows[0]["PID"]==1,"GPU filter precedes grouping");
        app.Select(second);Check(app.History(second).GpuSort.StartsWith("Name"),"new hosts start in category order");
        app.Select(first);app.View.Update(sample,DateTime.Now);
        Check(rows.Count==10,"returning to host restores expanded application");
        app.View.Sort("Cpu","CPU");Check(rows.Count==7&&Equals(rows[0]["Name"],"svchost.exe")&&(double)rows[1]["CPU"]==8,"busy background process outranks the aggregated application");
        app.View.Sort("Cpu","CPU");Check((double)rows[0]["CPU"]==1,"repeated metric reverses ordering");
        app.View.Sort("Cpu","Name");Check(Equals(rows[0]["DisplayName"],"应用和计算任务")&&rows.Count==10,"program restores category titles and expanded children");
        gpuFilter.SelectedIndex=0;
    }
    static HostTarget Host(string id,bool enabled=true){return new HostTarget{Id="ssh:"+id,Alias=id,Name="测试主机 "+id,Kind="ssh",Enabled=enabled};}
    static void Pump(int milliseconds){DateTime until=DateTime.UtcNow.AddMilliseconds(milliseconds);do{var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(10);}while(DateTime.UtcNow<until);}
    static void Shot(Window w,string name){Pump(120);w.UpdateLayout();var element=(FrameworkElement)w.Content;var bitmap=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){var rect=new Rect(0,0,element.ActualWidth,element.ActualHeight);dc.DrawRectangle((Brush)w.Resources["Bg"],null,rect);dc.DrawRectangle(new VisualBrush(element),null,rect);}bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(folder,name+".png")))encoder.Save(file);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CommandLineToArgvW(string command,out int count);
    [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr ptr);
    static string[] Split(string command){int count;IntPtr ptr=CommandLineToArgvW(command,out count);try{return Enumerable.Range(0,count).Select(i=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr,i*IntPtr.Size))).ToArray();}finally{LocalFree(ptr);}}
    [STAThread]public static int Main(string[] args){try{root=args[0];folder=args[1];Directory.CreateDirectory(folder);Run();Console.WriteLine("PASS: "+checks+" native client checks");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
    static void Run(){
        Check(!typeof(Product).Assembly.GetReferencedAssemblies().Any(assembly=>assembly.Name=="System.Management.Automation"),"runtime has no PowerShell dependency");
        foreach(string file in new[]{"collector.py","collector_windows.ps1"})using(var resource=typeof(Product).Assembly.GetManifestResourceStream("NodePerch."+file))using(var memory=new MemoryStream()){resource.CopyTo(memory);Check(memory.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(root,"src","Remote",file))),"embedded collector unchanged: "+file);}
        foreach(string value in new[]{"","abc","a b","C:\\a b\\","x\"y","a\\\"b","中文 路径"})Check(Split("ssh.exe "+SshTransport.Quote(value))[1]==value,"SSH argument roundtrip "+value);
        var manual=HostSettings.Manual("手动主机","[::1]","user",2222,"",false);Check(manual.Address=="::1"&&manual.Port==2222,"manual IPv6 validation");Reject(()=>HostSettings.Manual("bad","-oProxyCommand=bad","u",22,"",false),"reject SSH argument injection");
        string win=(string)typeof(SshTransport).GetMethod("WindowsCollaborationCommand",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,null);Check(win.Length<8000,"actual Windows bootstrap command under 8K; collector uses standard input");
        Check(RetryPolicy.Delay(1)==5&&RetryPolicy.Delay(2)>=9&&RetryPolicy.Delay(2)<=10&&RetryPolicy.Delay(10)>=57&&RetryPolicy.Delay(10)<=60,"bounded retry backoff");
        var cache=new ResourceHostCache();DateTime now=DateTime.UtcNow;for(int i=0;i<=121;i++)FramePublisher.Publish(cache,Frame(i),now.AddSeconds(i*5),"windows");var snap=cache.Read(true,now.AddSeconds(605));Check(snap.Samples.Length==121&&snap.Samples[0].At==now.AddSeconds(5),"ten-minute rolling history");cache.SetStatus("disconnected","");FramePublisher.Publish(cache,Frame(1),now.AddSeconds(610),"windows");Check(Double.IsNaN(cache.Read(true,now.AddSeconds(610)).Samples.Last(s=>s.At<now.AddSeconds(610)).Cpu),"reconnect gap retained");
        string settings=Path.Combine(folder,"settings.json");HostTarget a=Host("native-a"),b=Host("native-b"),paused=Host("native-paused",false);Check(a.SampleInterval==2&&manual.SampleInterval==2,"new hosts use two seconds");a.SampleInterval=b.SampleInterval=5;
        File.WriteAllText(settings,"{\"Version\":1,\"Targets\":[{\"Kind\":\"ssh\",\"Alias\":\"legacy\",\"Name\":\"legacy\"}]}");Check(HostSettings.Read(settings).Targets.Single().SampleInterval==5,"old host without interval keeps five seconds");
        HostSettings.Save(new DashboardSettings{Targets=new[]{a,b,paused}},settings);var loaded=HostSettings.Read(settings);Check(loaded.Targets.Length==3&&!loaded.Targets[2].Enabled,"settings roundtrip and paused state");Check(!File.ReadAllText(settings).Contains("Status"),"only persisted fields saved");
        string sshDir=Path.Combine(folder,"profile",".ssh");Directory.CreateDirectory(Path.Combine(sshDir,"parts"));File.WriteAllText(Path.Combine(sshDir,"config"),"Host Alpha beta *.internal !blocked\nInclude parts/*.conf\nMatch all\nInclude ignored\nHost after\n");File.WriteAllText(Path.Combine(sshDir,"parts","one.conf"),"Host gamma\nInclude ../config\n");string profile=Environment.GetEnvironmentVariable("USERPROFILE");try{Environment.SetEnvironmentVariable("USERPROFILE",Path.GetDirectoryName(sshDir));var discovery=HostSettings.Discover(Path.Combine(sshDir,"config"));Check(String.Join(",",discovery.Select(t=>t.Alias))=="Alpha,beta,gamma,after","SSH include discovery and wildcard host exclusion");}finally{Environment.SetEnvironmentVariable("USERPROFILE",profile);}
        string intervalSettings=Path.Combine(folder,"intervals.json");
        var saved=Host("saved",false);saved.SampleInterval=10;
        HostSettings.Save(new DashboardSettings{Targets=new[]{saved}},intervalSettings);
        using(var defaults=new DashboardController(root,intervalSettings,(int?)null,"fresh",new FixtureTransport())){
            Check(defaults.Targets[0].SampleInterval==10&&defaults.Targets[1].SampleInterval==2,"ordinary launch preserves saved interval and gives new SSH host two seconds");
        }
        using(var requested=new DashboardController(root,intervalSettings,(int?)5,null,new FixtureTransport())){
            Check(requested.Targets.All(t=>t.SampleInterval==5),"explicit five-second launch interval overrides saved intervals");
        }
        var transport=new FixtureTransport();using(var app=new DashboardController(root,settings,5,null,transport,"Local\\NodePerchNativeTest_"+Guid.NewGuid()+"_")){
            app.Window.ShowActivated=false;app.Window.Show();app.Tick();Pump(150);app.Tick();Pump(150);app.Tick();Check(transport.Starts==2&&app.Monitor.Sessions.Count==2,"start all enabled hosts only");Check(transport.Intervals.All(i=>i==5),"five-second interval passed unchanged");
            var first=app.Targets[0];var second=app.Targets[1];var firstSession=app.Monitor.Sessions[MonitorScheduler.Key(first)];var firstStore=app.Monitor.Store(first);var secondStore=app.Monitor.Store(second);
            foreach(string theme in new[]{"dark","light"}){
                DashboardTheme.Apply(app.Window,theme);
                var menu=(ContextMenu)typeof(DashboardController).GetMethod("HostMenu",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(app,new object[]{first});menu.PlacementTarget=app.Window;menu.IsOpen=true;Pump(80);
                var rates=menu.Items.OfType<MenuItem>().Single(m=>Convert.ToString(m.Header)=="采样间隔");rates.IsSubmenuOpen=true;Pump(80);rates.ApplyTemplate();
                var popup=(Popup)rates.Template.FindName("PART_Popup",rates);Check(popup!=null&&popup.IsOpen&&((FrameworkElement)popup.Child).ActualHeight>60,"sampling submenu renders in "+theme);
                var five=(MenuItem)rates.Items[1];five.ApplyTemplate();Check(five.IsChecked&&((FrameworkElement)five.Template.FindName("CheckMark",five)).IsVisible,"current sampling option has visible checkmark in "+theme);
                var element=(FrameworkElement)popup.Child;var bitmap=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(element);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(folder,"sampling-menu-"+theme+".png")))png.Save(file);
                typeof(MenuItem).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke((MenuItem)rates.Items[0],null);Pump(100);Check(first.SampleInterval==2&&firstSession.Control.SampleInterval==2,"menu click changes the existing worker in "+theme);menu.IsOpen=false;app.SetSampleInterval(first,5);
            }
            app.SetSampleInterval(first,2);Check(first.SampleInterval==2&&firstSession.Control.SampleInterval==2&&HostSettings.Read(settings).Targets[0].SampleInterval==2,"two-second preference persists and reaches existing worker");
            Check(ReferenceEquals(firstSession,app.Monitor.Sessions[MonitorScheduler.Key(first)])&&ReferenceEquals(firstStore,app.Monitor.Store(first))&&ReferenceEquals(secondStore,app.Monitor.Store(second)),"sampling change reuses both connection and history");
            app.SetSampleInterval(first,10);Check(firstSession.Control.SampleInterval==10&&second.SampleInterval==5,"per-host ten-second preference leaves other host unchanged");app.SetSampleInterval(first,5);
            app.Select(first);app.Tick();Check(app.View.Cpu.Rows.Count==3&&app.View.Cpu.DefaultView.Count==2,"active CPU default retains unknown");Check(app.View.Gpu.Rows.Count==2&&app.View.Gpu.Rows.Find("0:100:1")["MemoryTip"].ToString().Contains("Windows 专用显存"),"Windows process VRAM provenance");
            app.View.Update(Frame(12),now);var row=app.View.Cpu.Rows.Find("100:1");app.View.Update(Frame(0),now.AddSeconds(5));Check(ReferenceEquals(row,app.View.Cpu.Rows.Find("100:1")),"process rows updated in place");app.View.Update(Frame(0),now.AddSeconds(16));Check(app.View.Cpu.DefaultView.Count==1,"CPU grace window expires");
            app.View.Sort("Cpu","MemoryMiB");Check(app.View.Cpu.DefaultView.Count==3&&!Ui.Find<ComboBox>(app.Window,"CpuProcessFilter").IsEnabled,"memory sort reveals all processes");app.View.Sort("Cpu","CPU");Check(app.View.Cpu.DefaultView.Count==1&&Ui.Find<ComboBox>(app.Window,"CpuProcessFilter").SelectedIndex==0,"CPU sort restores preferred filter");
            app.View.Sort("Cpu","MemoryMiB");app.Select(second);app.Select(first);Check(app.View.Cpu.DefaultView.Sort.StartsWith("MemoryKnown"),"per-host sorting restored");app.View.Sort("Cpu","CPU");
            CheckGroups(app,first,second);
            for(int i=0;i<6;i++){app.ShowOverview();app.Select(i%2==0?first:second);app.Tick();}Check(transport.Starts==2&&ReferenceEquals(firstStore,app.Monitor.Store(first)),"navigation reuses connection and cache");
            app.ShowOverview();Pump(100);app.Tick();Shot(app.Window,"overview-light");DashboardTheme.Apply(app.Window,"dark");Shot(app.Window,"overview-dark");app.Select(first);Shot(app.Window,"detail-dark");DashboardTheme.Apply(app.Window,"light");Shot(app.Window,"detail-light");
            using(var dialog=app.OpenTargetEditor(first)){Pump(80);Shot(app.Window,"edit-connection");Check(dialog.Root.IsVisible&&app.Window.FindName("EntryMore")==null,"editing opens a direct connection form without a separate terminal action");dialog.Close();}
            Ui.Find<Button>(app.Window,"AboutButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(200);
            var about=(FrameworkElement)Ui.Find<ContentControl>(app.Window,"CollaborationHost").Content;Shot(app.Window,"about");
            var license=Ui.Find<RichTextBox>(about,"LicenseBody");
            var paragraphs=license.Document.Blocks.Cast<Paragraph>()
                .Select(p=>new TextRange(p.ContentStart,p.ContentEnd).Text.TrimEnd('\r','\n')).ToArray();
            var expectedParagraphs=Regex.Split(Product.ReadLicense().Trim(),@"\r?\n[ \t]*\r?\n")
                .Select(p=>Regex.Replace(p,@"\s+"," ")).ToArray();
            Check(app.Window.OwnedWindows.Count==0&&Ui.Find<TextBlock>(about,"ProductAuthor").Text.Contains("RandyNeil")
                && license.IsReadOnly && paragraphs.SequenceEqual(expectedParagraphs),
                "inline license retains the author and every selectable paragraph without hard wraps");
            Check(Ui.Find<TextBlock>(about,"ProductVersion").Text=="版本 0.5.0"
                && Ui.Find<TextBlock>(about,"LicenseSummary").Text.Contains("MIT License")
                && paragraphs[0]=="MIT License",
                "about shows the stable version and MIT license");
            var repository=Ui.Find<System.Windows.Documents.Hyperlink>(about,"RepositoryLink");
            Check(repository.NavigateUri.AbsoluteUri=="https://github.com/NeilRandy/NodePerch"&&repository.Focusable,
                "about repository link targets GitHub and supports keyboard focus");
            foreach(string theme in new[]{"dark","light"}){
                DashboardTheme.Apply(app.Window,theme);
                app.Window.UpdateLayout();
                Check(((SolidColorBrush)repository.Foreground).Color==((SolidColorBrush)app.Window.Resources["Accent"]).Color
                    && license.ActualHeight>0,"about link and license render in "+theme);
            }
            Ui.Find<Button>(about,"AboutClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(140);
            long seq=secondStore.Read(false,DateTime.UtcNow).Sequence;app.Window.Hide();int rendered=app.RenderCount;DateTime until=DateTime.UtcNow.AddSeconds(5.3);while(DateTime.UtcNow<until){app.Tick();Pump(50);}Check(secondStore.Read(false,DateTime.UtcNow).Sequence>seq,"hidden host sampling continues");Check(app.RenderCount==rendered,"hidden window does not refresh UI");app.Window.Show();app.Tick();
            app.Rename(first,"重命名测试");Check(first.Name=="重命名测试"&&ReferenceEquals(firstSession,app.Monitor.Sessions[MonitorScheduler.Key(first)]),"rename keeps connection");
            app.SetEnabled(first,false);Pump(100);app.Tick();Check(!first.Enabled&&app.Monitor.Sessions.Count==1&&ReferenceEquals(secondStore,app.Monitor.Store(second)),"pause stops only selected host");Check(first.Status.Color==((SolidColorBrush)app.Window.Resources["Offline"]).Color.ToString(),"paused host uses the red disconnected dot");
            app.SetEnabled(first,true);Pump(100);app.Tick();Check(first.Enabled&&app.Monitor.Sessions.Count==2,"resume reconnects");
            var replacement=Host("native-c");var changed=app.Edit(first,replacement);Pump(100);app.Tick();Check(!ReferenceEquals(firstStore,app.Monitor.Store(changed)),"edited destination gets fresh cache");Check(ReferenceEquals(secondStore,app.Monitor.Store(second)),"editing one host keeps other cache");
            app.Remove(changed);Pump(100);app.Tick();Check(app.Targets.Count==2&&!app.Monitor.Sessions.ContainsKey("native-c"),"remove cleans only selected connection");
            var pausedTarget=app.Targets.First(t=>!t.Enabled);app.Edit(pausedTarget,Host("paused-edited"));Check(!app.Targets.Last().Enabled,"editing preserves pause");
            using(var cancelled=app.OpenTargetEditor(null)){
                cancelled.Begin(Host("cancelled-add"));cancelled.Cancel();Pump(80);app.Tick();
                Check(!app.Targets.Any(t=>t.Alias=="cancelled-add")&&!app.Monitor.Sessions.ContainsKey("cancelled-add"),"cancelled addition releases candidate only");
                Check(app.Monitor.Sessions.ContainsKey(second.Alias),"cancelled addition preserves existing host");cancelled.Close();
            }
            using(var addition=app.OpenTargetEditor(null)){
                app.Window.UpdateLayout();addition.Begin(Host("added-native"));var deadline=DateTime.UtcNow.AddSeconds(5);
                while(addition.Root.IsVisible&&DateTime.UtcNow<deadline){addition.Check();Pump(30);}
                Check(!addition.Root.IsVisible,"connection page returns to dashboard");
                Check(app.Targets.Any(t=>t.Alias=="added-native"&&t.Enabled),"successful first sample adds enabled host");
                Check(HostSettings.Read(settings).Targets.Any(t=>t.Alias=="added-native"),"new host persisted only after first sample");
            }
            int starts=transport.Starts;
            using(var existing=app.OpenTargetEditor(null)){
                app.Window.UpdateLayout();existing.Begin(second);var deadline=DateTime.UtcNow.AddSeconds(5);
                while(existing.Root.IsVisible&&DateTime.UtcNow<deadline){existing.Check();Pump(30);}
                Check(!existing.Root.IsVisible,"connection page returns to dashboard");
                Check(transport.Starts==starts&&app.Targets.Count(t=>t.Alias==second.Alias)==1,"adding existing host reuses session without duplicates");
            }
            string original=File.ReadAllText(settings);File.Delete(settings);Directory.CreateDirectory(settings);string prior=second.Name;Reject(()=>app.Rename(second,"cannot-save"),"failed settings write surfaces error");Check(second.Name==prior&&app.Targets.Contains(second),"failed save leaves active model intact");
            int targetCount=app.Targets.Count;
            string previousTheme=app.Settings.Theme;string previousThemeLabel=System.Windows.Automation.AutomationProperties.GetName(Ui.Find<Button>(app.Window,"ThemeToggle"));
            Ui.Find<Button>(app.Window,"ThemeToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(app.Settings.Theme==previousTheme&&System.Windows.Automation.AutomationProperties.GetName(Ui.Find<Button>(app.Window,"ThemeToggle"))==previousThemeLabel,"failed theme save restores visible selection");
            using(var failed=app.OpenTargetEditor(null)){
                failed.Begin(Host("failed-save-add"));Pump(100);failed.Check();
                Check(app.Targets.Count==targetCount&&!app.Monitor.Sessions.ContainsKey("failed-save-add"),"new-host save failure rolls back candidate and connection");
                Check(Ui.Find<TextBlock>(failed.Root,"DialogError").Visibility==Visibility.Visible,"save failure remains visible in connection dialog");failed.Close();
            }
            Directory.Delete(settings);File.WriteAllText(settings,original);
            app.Window.Close();
        }
        Check(transport.Active==0&&transport.Stops==transport.Starts,"exit cleans every background task");
        using(var empty=new DashboardController(root,Path.Combine(folder,"empty.json"),5,null,new FixtureTransport(),"Local\\EmptyTest_"+Guid.NewGuid())){empty.Window.Show();empty.Tick();Pump(60);Check(empty.Targets.Count==0&&Ui.Find<StackPanel>(empty.Window,"EmptyState").Visibility==Visibility.Visible,"first launch empty-state guidance");Shot(empty.Window,"empty-light");empty.Window.Close();}
        string corrupt=Path.Combine(folder,"corrupt.json");File.WriteAllText(corrupt,"broken configuration");
        using(var invalid=new DashboardController(root,corrupt,5,null,new FixtureTransport(),"Local\\InvalidTest_"+Guid.NewGuid())){invalid.Window.Show();invalid.Tick();Check(invalid.Targets.Count==0&&Ui.Find<Border>(invalid.Window,"NoticeBox").Visibility==Visibility.Visible,"corrupt settings shown without silently resetting file");invalid.Window.Close();}
        Check(File.ReadAllText(corrupt)=="broken configuration","corrupt configuration preserved");
        var sharedTransport=new FixtureTransport();using(var shared=new MonitorCoordinator(5,sharedTransport,"Local\\SharedTest_"+Guid.NewGuid())){var m1=HostSettings.Manual("one","localhost","u",22,"",false);var m2=HostSettings.Manual("two","localhost","u",22,"",false);var s1=shared.Ensure(m1);var s2=shared.Ensure(m2);Check(ReferenceEquals(s1,s2)&&ReferenceEquals(shared.Store(m1),shared.Store(m2)),"identical manual connections share worker and cache");}
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(x=>x.GetName().Name=="System.Management.Automation"),"no PowerShell engine loaded after UI and sampling");
    }
}
