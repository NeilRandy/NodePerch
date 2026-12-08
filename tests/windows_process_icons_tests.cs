using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NodePerchApp;
using NodePerchCollaboration;
using Color=System.Drawing.Color;
using Path=System.IO.Path;
using Image=System.Windows.Controls.Image;
using Brush=System.Windows.Media.Brush;

static class WindowsProcessIconTests {
    static string folder, compiler, productRoot;
    const string Primary="icon-windows";
    const string Secondary="second-windows";
    const string Invalid="invalid-windows";
    static readonly List<Process> fixtures=new List<Process>();
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    static readonly List<string> metrics=new List<string>();
    static int checks;
    static DashboardController running;
    static DateTime nextTick;
    static Action observe;

    static void Check(bool condition,string detail) {
        if(!condition)throw new InvalidOperationException(detail);
        checks++;
        Console.WriteLine("PASS "+detail);
    }

    [STAThread]
    static int Main(string[] args) {
        folder=args[0];compiler=args[1];productRoot=args[2];
        try {
            if(args.Length>3&&args[3]=="full-pass") {
                var sample=Json.DeserializeObject(File.ReadAllText(Path.Combine(folder,"sample.json")));
                var rows=Fields.Items(Fields.Get(sample,"processes")).ToList();
                FullListPass(Path.Combine(folder,"settings.json"),rows,rows.Select(process=>Fields.Text(Fields.Get(process,"name"))).ToList(),
                    args[4],args[5]=="baseline");
            }else if(args.Length>3&&args[3].StartsWith("full-",StringComparison.Ordinal))RunFullList(args[3]=="full-baseline",args[3]=="full-stress");
            else if(args.Length>3)RunLoadScenario(args[3]);else Run();
            Console.WriteLine("PASS: "+checks+" native icon checks");
            return 0;
        }catch(Exception error){
            Console.Error.WriteLine(error);
            return 1;
        }finally {
            foreach(var fixture in fixtures)using(fixture){if(!fixture.HasExited){fixture.Kill();fixture.WaitForExit(3000);}}
        }
    }

    static string Fixture(string directory,Color color) {
        string location=Path.Combine(folder,directory);
        Directory.CreateDirectory(location);
        string source=Path.Combine(location,"workload.cs");
        string icon=Path.Combine(location,"workload.ico");
        string exe=Path.Combine(location,"workload.exe");
        File.WriteAllText(source,"static class Fixture { static void Main() { System.Threading.Thread.Sleep(240000); } }");
        using(var image=new Bitmap(32,32,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using(var graphics=Graphics.FromImage(image))
        using(var fill=new SolidBrush(color))
        using(var mark=new SolidBrush(Color.FromArgb(230,248,255,248)))
        using(var png=new MemoryStream()){
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            graphics.FillEllipse(fill,3,3,26,26);
            graphics.FillRectangle(mark,12,8,7,4);
            image.Save(png,ImageFormat.Png);
            using(var file=new BinaryWriter(File.Create(icon))){
                file.Write((ushort)0);file.Write((ushort)1);file.Write((ushort)1);
                file.Write((byte)32);file.Write((byte)32);file.Write((byte)0);file.Write((byte)0);
                file.Write((ushort)1);file.Write((ushort)32);
                file.Write((int)png.Length);file.Write(22);file.Write(png.ToArray());
            }
        }
        using(var compile=Process.Start(new ProcessStartInfo(compiler,
            "/nologo /target:winexe /platform:x64 "+SshTransport.Quote("/win32icon:"+icon)+" "+
            SshTransport.Quote("/out:"+exe)+" "+SshTransport.Quote(source)){UseShellExecute=false,CreateNoWindow=true})){
            compile.WaitForExit();
            if(compile.ExitCode!=0)throw new IOException("Could not compile test icon executable");
        }
        return exe;
    }

    static Process Launch(string path) {
        var value=Process.Start(new ProcessStartInfo(path){UseShellExecute=false,CreateNoWindow=true});
        fixtures.Add(value);
        return value;
    }

    static object Job(Process process,string name,double cpu,int memory) {
        return Fields.Object("pid",process.Id,"start_ticks",process.StartTime.ToUniversalTime().Ticks,
            "name",name,"cpu",cpu,"rss_mib",memory*3,"type","C","memory",memory);
    }

    static void Pump(int milliseconds) {
        var until=DateTime.UtcNow.AddMilliseconds(milliseconds);
        do {
            var nested=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>nested.Continue=false));
            Dispatcher.PushFrame(nested);
            if(running!=null&&DateTime.UtcNow>=nextTick){
                nextTick=DateTime.UtcNow.AddMilliseconds(200);running.Tick();
                if(observe!=null)observe();
            }
            Thread.Sleep(15);
        }while(DateTime.UtcNow<until);
    }

    static bool Until(Func<bool> predicate,int milliseconds) {
        var clock=Stopwatch.StartNew();
        do {Pump(40);if(predicate())return true;}while(clock.ElapsedMilliseconds<milliseconds);
        return false;
    }

    static HostTarget Target(string alias,string name) {
        return new HostTarget{Id="ssh:"+alias,Kind="ssh",Alias=alias,Name=name,SampleInterval=2};
    }

    static void Fetching(DashboardController app,bool value) {
        typeof(DashboardController).GetField("FetchProcessIcons",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(app,value);
        app.Tick();
    }

    static void ExpandGroup(DataGrid grid) {
        var header=Row(grid,"nodeperch",true);
        grid.ScrollIntoView(header);grid.UpdateLayout();
        var cell=(ContentPresenter)grid.Columns[0].GetCellContent(header);
        var expand=(Button)cell.ContentTemplate.FindName("Expand",cell);
        expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void CheckBootAndExpiry(BitmapSource image) {
        const string id="47:100";
        var host=new ResourceHostCache();
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var cache=typeof(ResourceHostCache).GetField("ProcessIcons",flags).GetValue(host);
        var type=cache.GetType();
        var get=type.GetMethod("Get",flags);
        var put=type.GetMethod("Store",flags);
        var now=DateTime.UtcNow;
        FramePublisher.Publish(host,Fields.Object("icon_boot_id","boot-a"),now,"linux");
        var generation=type.GetProperty("Generation",flags).GetValue(cache,null);
        put.Invoke(cache,new object[]{id,image,now,generation});
        FramePublisher.Publish(host,Fields.Object("icon_boot_id","boot-a"),now,"linux");
        Check(ReferenceEquals(get.Invoke(cache,new object[]{id,now}),image),"same Linux boot retains cached icon");
        Check(get.Invoke(cache,new object[]{id,now.AddMinutes(31)})==null,"successful icons expire");
        FramePublisher.Publish(host,Fields.Object("icon_boot_id","boot-b"),now,"linux");
        put.Invoke(cache,new object[]{id,image,now,generation});
        Check(get.Invoke(cache,new object[]{id,now})==null,"different Linux boot discards old identities and late responses");
    }

    static DataRowView Row(DataGrid grid,string name,bool header=false) {
        return grid.Items.Cast<DataRowView>().FirstOrDefault(row=>Equals(row["Name"],name)&&Equals(row["IsHeader"],header));
    }

    static BitmapSource Icon(DataGrid grid,string name,bool header=false) {
        var row=Row(grid,name,header);
        return row==null?null:row["NativeIcon"] as BitmapSource;
    }

    static byte[] Pixels(BitmapSource source) {
        var format=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        var bytes=new byte[format.PixelWidth*format.PixelHeight*4];
        format.CopyPixels(bytes,format.PixelWidth*4,0);
        return bytes;
    }

    static Image Glyph(DataGrid grid,DataRowView row) {
        var cell=grid.Columns[0].GetCellContent(row) as ContentPresenter;
        return cell==null?null:(Image)cell.ContentTemplate.FindName("ProgramGlyph",cell);
    }

    static void Hover(DashboardController app,DataGrid grid,DataRowView item,BitmapSource icon,string screenshot) {
        var row=(DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
        var pointer=Mouse.PrimaryDevice;
        var previous=pointer.DirectlyOver;
        var change=typeof(MouseDevice).GetMethod("ChangeMouseOver",BindingFlags.Instance|BindingFlags.NonPublic);
        try {
            change.Invoke(pointer,new object[]{row,Environment.TickCount});
            Check(row.IsMouseOver&&ReferenceEquals(Glyph(grid,item).Source,icon),"hover keeps native icon in "+app.Window.Resources["DashboardEffectiveTheme"]);
            Capture(app.Window,screenshot);
        }finally {change.Invoke(pointer,new object[]{previous,Environment.TickCount});}
    }

    static void Capture(Window window,string label,double density=1) {
        window.UpdateLayout();
        var content=(FrameworkElement)window.Content;
        var bounds=new Rect(0,0,content.ActualWidth,content.ActualHeight);
        var visual=new DrawingVisual();
        using(var drawing=visual.RenderOpen()) {
            drawing.DrawRectangle((Brush)window.Resources["Bg"],null,bounds);
            drawing.DrawRectangle(new VisualBrush(content),null,bounds);
        }
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(bounds.Width*density),(int)Math.Ceiling(bounds.Height*density),96*density,96*density,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(Path.Combine(folder,label+".png")))encoder.Save(stream);
    }

    sealed class Trace {
        public string Type;
        public long At;
        public int Bytes;
    }

    static Trace[] ReadTrace(string host,string suffix) {
        string path=Path.Combine(folder,host+suffix+".csv");
        if(!File.Exists(path))return new Trace[0];
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
        using(var reader=new StreamReader(stream)){
            return reader.ReadToEnd().Split('\n').Select(line=>line.Split(','))
                .Where(fields=>fields.Length==3).Select(fields=>new Trace{Type=fields[0],At=Int64.Parse(fields[1]),Bytes=Int32.Parse(fields[2])}).ToArray();
        }
    }

    static int Requests(string host){return ReadTrace(host,"-in").Count(item=>item.Type=="process_icons");}

    static void Measure(string phase,Process bridge,int duration,Action action=null,Func<bool> ready=null) {
        long from=DateTime.UtcNow.Ticks;
        using(var client=Process.GetCurrentProcess()) {
        client.Refresh();bridge.Refresh();
        long memory=client.PrivateMemorySize64,peak=memory;
        var cpu=bridge.TotalProcessorTime;
        var timer=Stopwatch.StartNew();
        long first=-1;
        observe=()=>{client.Refresh();peak=Math.Max(peak,client.PrivateMemorySize64);};
        try{
            if(action!=null)action();
            if(ready!=null&&Until(ready,duration))first=timer.ElapsedMilliseconds;
            if(timer.ElapsedMilliseconds<duration)Pump((int)(duration-timer.ElapsedMilliseconds));
        }finally{observe=null;}
        long to=DateTime.UtcNow.Ticks;
        client.Refresh();bridge.Refresh();
        var outbound=ReadTrace(Primary,"-out").Where(point=>point.At>=from&&point.At<=to).ToArray();
        var inbound=ReadTrace(Primary,"-in").Where(point=>point.At>=from&&point.At<=to&&point.Type=="process_icons").ToArray();
        var samples=outbound.Where(point=>point.Type=="sample").ToArray();
        var intervals=samples.Zip(samples.Skip(1),(a,b)=>(b.At-a.At)/10000.0).ToArray();
        string result=String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:F3},{4:F3},{5:F1},{6},{7},{8},{9:F1}",
            phase,timer.ElapsedMilliseconds,first,(client.PrivateMemorySize64-memory)/1048576.0,(peak-memory)/1048576.0,
            (bridge.TotalProcessorTime-cpu).TotalMilliseconds,inbound.Length,
            inbound.Sum(i=>i.Bytes)+outbound.Where(i=>i.Type=="icon").Sum(i=>i.Bytes),samples.Length,intervals.Length==0?0:intervals.Max());
        metrics.Add(result);
        Console.WriteLine("METRIC "+result);
        }
    }

    static void WriteSamplingFixture(object sample) {
        File.WriteAllText(Path.Combine(folder,"sample.json"),Json.Serialize(sample));
        File.WriteAllText(Path.Combine(folder,"sampler.ps1"),
            "function Start-WindowsResourceCollector { param($IntervalSeconds,$Samples,$Control)\n"+
            "$file=Join-Path (Split-Path $Control.SharedDirectory) 'sample.json'\n"+
            "while(!$Control.StopRequested){$frame=[IO.File]::ReadAllText($file)|ConvertFrom-Json;\n"+
            "$frame.updated=[DateTimeOffset]::Now.ToString('o');[NodePerchSampling.Store]::Publish([string]$Control.SharedDirectory,($frame|ConvertTo-Json -Depth 8 -Compress),[int]$Control.IntervalSeconds);\n"+
            "$due=[DateTime]::UtcNow.AddSeconds($Control.IntervalSeconds);while(!$Control.StopRequested -and [DateTime]::UtcNow -lt $due){Start-Sleep -Milliseconds 50}}}\n");
    }

    static void RunFullList(bool baseline,bool stress) {
        var firstPath=Fixture("shared",Color.FromArgb(255,60,182,140));
        var otherPath=Fixture("other",Color.FromArgb(255,155,82,216));
        var rows=new List<object>();
        for(int i=0;i<32;i++) {
            string name=i>=28?"NodePerch.exe":String.Format(CultureInfo.InvariantCulture,"probe-icon-{0:00}.exe",i);
            rows.Add(Job(Launch(i==31?otherPath:firstPath),name,70-i,1440-i));
        }
        if(stress)for(int i=0;i<320;i++)
            rows.Add(Fields.Object("pid",1800000000+i,"start_ticks",1L,"name","unavailable-"+i,"cpu",1,"rss_mib",32));
        WriteSamplingFixture(Fields.Object("updated",DateTimeOffset.Now.ToString("o"),"host","full-list",
            "cpu",47,"memory",Fields.Object("available",25,"total",64),"top",rows.Take(8).ToArray(),"processes",rows,
            "gpus",new[]{Fields.Object("index",0,"name","GPU","util",68,"free",12000,"total",24000,"jobs",rows.Take(3).ToArray())}));
        var settings=Path.Combine(folder,"settings.json");
        HostSettings.Save(new DashboardSettings{Theme="light",Targets=new[]{Target(Primary,"full-list")}},settings);
        if(stress){StartFullListPass("stress",false);return;}
        StartFullListPass("cold",baseline);
        string unused=Path.Combine(folder,"process-icons-v1",new string('c',32)+"."+new string('d',32)+".icon");
        if(!baseline) {
            File.WriteAllBytes(unused,new byte[128]);
            File.SetLastWriteTimeUtc(unused,DateTime.UtcNow.AddDays(-31));
        }
        StartFullListPass("restart",baseline);
        if(!baseline) {
            Check(!File.Exists(unused),"opening the host cache prunes the expired entry of a different host");
            var disk=Path.Combine(folder,"process-icons-v1");
            var files=Directory.GetFiles(disk,"*.icon");
            Check(files.Length==2,"two applications persist as two files regardless of process count");
            foreach(var path in files)File.WriteAllBytes(path,new byte[(int)new FileInfo(path).Length]);
            StartFullListPass("corrupt",false);
            Check(Directory.GetFiles(disk,"*.icon").All(path=>File.ReadAllBytes(path).Any(value=>value!=0)),
                "invalid disk entries were replaced with validated PNGs");
        }
    }

    static void StartFullListPass(string phase,bool baseline) {
        string executable;
        using(var self=Process.GetCurrentProcess())executable=self.MainModule.FileName;
        var args=new[]{folder,compiler,productRoot,"full-pass",phase,baseline?"baseline":"optimized"};
        using(var child=Process.Start(new ProcessStartInfo(executable,String.Join(" ",args.Select(SshTransport.Quote))) {
            UseShellExecute=false
        })) {
            child.WaitForExit();
            if(child.ExitCode!=0)throw new InvalidOperationException("Full-list "+phase+" scenario failed");
        }
    }

    static void FullListPass(string settings,List<object> rows,List<string> names,string phase,bool baseline) {
        int previousRequests=ReadTrace(Primary,"-in").Length;
        int previousResponses=ReadTrace(Primary,"-out").Length;
        int previousPngs=ReadTrace(Primary,"-out").Count(point=>point.Type=="png");
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        using(var app=new DashboardController(folder,settings,null,null,new SshTransport(),"Local\\FullProcessIcons_"+Guid.NewGuid()+"_"))
        using(var client=Process.GetCurrentProcess()) {
            running=app;nextTick=DateTime.MinValue;
            Fetching(app,false);
            app.Window.ShowActivated=false;app.Window.Show();app.ShowOverview();
            var host=app.Targets[0];
            var store=app.Monitor.Store(host);
            Check(Until(()=>store.Read(false,DateTime.UtcNow).Status=="live",20000),"full-list fixture receives a first sample");
            var cache=typeof(ResourceHostCache).GetField("ProcessIcons",flags).GetValue(store);
            var get=cache.GetType().GetMethod("Get",flags);
            var ids=rows.Take(32).Select(process=>Fields.Get(process,"pid")+":"+Fields.Get(process,"start_ticks")).ToArray();
            Func<int,BitmapSource> cached=index=>(BitmapSource)get.Invoke(cache,new object[]{ids[index],DateTime.UtcNow});
            Func<int> ready=()=>Enumerable.Range(0,ids.Length).Count(i=>cached(i)!=null);
            var grid=Ui.Find<DataGrid>(app.Window,"CpuTable");
            client.Refresh();
            var startCpu=client.TotalProcessorTime;
            long startMemory=client.PrivateMemorySize64,peak=startMemory;
            observe=()=>{client.Refresh();peak=Math.Max(peak,client.PrivateMemorySize64);};
            var open=Stopwatch.StartNew();
            app.Select(host);Fetching(app,true);
            Check(Until(()=>cached(0)!=null,8000),"a first process icon is ready");
            long first=open.ElapsedMilliseconds;
            int[] viewport=new int[0];
            Check(Until(()=>{
                viewport=Enumerable.Range(0,28).Where(i=>{
                    var item=Row(grid,names[i]);
                    var container=item==null?null:grid.ItemContainerGenerator.ContainerFromItem(item) as DataGridRow;
                    if(container==null||!container.IsVisible)return false;
                    double top=container.TranslatePoint(new System.Windows.Point(0,0),grid).Y;
                    return top<grid.ActualHeight&&top+container.ActualHeight>0;
                }).ToArray();
                return viewport.Length>0;
            },2500),"first viewport has realized rows");
            Check(Until(()=>viewport.All(i=>cached(i)!=null),8000),"all initially visible process icons are ready");
            long screen=open.ElapsedMilliseconds;
            if(baseline)Pump(1400);
            else Check(Until(()=>ready()==32,10000),"all processes are cached without scrolling or expanding");
            int beforeScroll=ready();
            long all=beforeScroll==32?open.ElapsedMilliseconds:-1;
            if(phase=="stress") {
                string readPath=Path.Combine(folder,Primary+"-last-icons.json");
                // At least one 8-item request followed by batches of at most 24 for the other 344 rows.
                Check(Until(()=>Requests(Primary)>=16&&File.Exists(readPath),16000),"background visits hundreds of rows in bounded batches");
                Pump(1100);
            }
            var row=Row(grid,names[27]);
            Check(grid.ItemContainerGenerator.ContainerFromItem(row)==null,"near-bottom row is still virtual");
            int beforeScrollRequests=Requests(Primary);
            var scroll=Stopwatch.StartNew();
            grid.ScrollIntoView(row);grid.UpdateLayout();
            bool immediate=Icon(grid,names[27])!=null;
            if(!baseline)Check(immediate,"the first realization of a bottom row has its cached bitmap");
            Check(Until(()=>Icon(grid,names[27])!=null,8000),"bottom row shows its original icon");
            long scrolled=immediate?0:scroll.ElapsedMilliseconds;
            if(!baseline) {
                ExpandGroup(grid);grid.UpdateLayout();
                var group=Icon(grid,"nodeperch",true);
                var members=Enumerable.Range(28,4).ToDictionary(i=>Convert.ToInt32(Fields.Get(rows[i],"pid")),i=>i);
                var children=grid.Items.Cast<DataRowView>().Where(item=>Equals(item["IsChild"],true)&&Equals(item["Name"],"NodePerch.exe")).ToArray();
                Check(group!=null&&ReferenceEquals(group,cached(members[members.Keys.Min()]))&&
                    ReferenceEquals(cached(28),cached(30))&&!ReferenceEquals(cached(28),cached(31))&&children.Length==4&&
                    children.All(item=>ReferenceEquals(item["NativeIcon"],cached(members[(int)item["PID"]]))),
                    "matching children share decoded resources and different executables stay distinct on expansion");
                Pump(300);
                Check(Requests(Primary)==beforeScrollRequests,"scrolling and expanding warm rows sends no extra requests");
                if(phase=="restart")Check(ReadTrace(Primary,"-out").Count(point=>point.Type=="png")==previousPngs,
                    "new app cache and new SSH session reuse both confirmed disk resources without PNG transfer");
            }
            if(phase=="stress") {
                int settled=Requests(Primary);
                Pump(4200);
                Check(settled==Requests(Primary),"negative results stay quiet across two additional samples");
                var process=Job(Launch(Path.Combine(folder,"shared","workload.exe")),"new-offscreen.exe",0,1);
                var path=Path.Combine(folder,"sample.json");
                var frame=Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
                frame["processes"]=rows.Concat(new[]{process}).ToArray();
                File.WriteAllText(path+".next",Json.Serialize(frame));
                File.Replace(path+".next",path,null);
                var identity=Fields.Get(process,"pid")+":"+Fields.Get(process,"start_ticks");
                Check(Until(()=>ReferenceEquals(cached(0),get.Invoke(cache,new object[]{identity,DateTime.UtcNow})),8000),
                    "new off-screen process joins the queue and shares the already decoded application icon");
            }
            observe=null;client.Refresh();
            var requests=ReadTrace(Primary,"-in").Skip(previousRequests).Where(point=>point.Type=="process_icons").ToArray();
            var responses=ReadTrace(Primary,"-out").Skip(previousResponses).Where(point=>point.Type=="icon").ToArray();
            var disk=Path.Combine(folder,"process-icons-v1");
            long bytes=Directory.Exists(disk)?Directory.GetFiles(disk,"*.icon").Sum(path=>new FileInfo(path).Length):0;
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture,"FULL {0},{1},{2},{3},{4},{5},{6},{7},{8},{9:F1},{10:F3},{11},{12}",
                phase,first,screen,all,beforeScroll,scrolled,requests.Length,
                ReadTrace(Primary,"-out").Count(point=>point.Type=="png")-previousPngs,
                requests.Sum(point=>point.Bytes)+responses.Sum(point=>point.Bytes),
                (client.TotalProcessorTime-startCpu).TotalMilliseconds,(peak-startMemory)/1048576.0,bytes,viewport.Length));
            app.Window.Close();running=null;
        }
    }

    static void RunLoadScenario(string scenario) {
        var path=Fixture("app-00",Color.FromArgb(255,60,182,140));
        var rows=new List<object>();
        var names=new List<string>();
        for(int i=0;i<8;i++) {
            var name="icon-load-"+i+".exe";
            var executable=Path.Combine(folder,name);
            File.Copy(path,executable);
            names.Add(name);
            rows.Add(Job(Launch(executable),name,28-i,1440-i));
        }
        WriteSamplingFixture(Fields.Object("updated",DateTimeOffset.Now.ToString("o"),"host","icon-load",
            "cpu",47,"memory",Fields.Object("available",25,"total",64),"top",rows,"processes",rows,
            "gpus",new[]{Fields.Object("index",0,"name","GPU","util",68,"free",12000,"total",24000,"jobs",rows)}));
        var settings=Path.Combine(folder,"settings.json");
        HostSettings.Save(new DashboardSettings{Theme="light",Targets=new[]{Target(Primary,"icon-load")}},settings);
        using(var app=new DashboardController(folder,settings,null,null,new SshTransport(),"Local\\ProcessIconLoad_"+Guid.NewGuid()+"_"))
        using(var client=Process.GetCurrentProcess()) {
            running=app;nextTick=DateTime.MinValue;
            Fetching(app,false);
            app.Window.ShowActivated=false;app.Window.Show();app.ShowOverview();
            var host=app.Targets[0];
            Check(Until(()=>app.Monitor.Store(host).Read(false,DateTime.UtcNow).Status=="live",15000),"first sample arrives");
            var grid=Ui.Find<DataGrid>(app.Window,"CpuTable");
            var prefetchClock=Stopwatch.StartNew();
            client.Refresh();
            long memory=client.PrivateMemorySize64,peak=memory;
            var clientCpu=client.TotalProcessorTime;
            var start=DateTime.UtcNow.Ticks;
            observe=()=>{client.Refresh();peak=Math.Max(peak,client.PrivateMemorySize64);};
            using(var bridge=Process.GetProcessById(Int32.Parse(File.ReadAllText(Path.Combine(folder,Primary+"-bridge"))))) {
                bridge.Refresh();
                var bridgeCpu=bridge.TotalProcessorTime;
                if(scenario=="overview"){Fetching(app,true);Pump(1000);}
                var open=Stopwatch.StartNew();
                app.Select(host);
                if(scenario=="immediate")Fetching(app,true);
                Func<int> loaded=()=>names.Count(name=>Icon(grid,name)!=null);
                int onOpen=loaded();
                long first=onOpen>0?0:-1,complete=onOpen==names.Count?0:-1;
                int loadedCount=onOpen;
                while(complete<0&&open.ElapsedMilliseconds<12000) {
                    Pump(20);
                    loadedCount=loaded();
                    if(first<0&&loadedCount>0)first=open.ElapsedMilliseconds;
                    if(loadedCount==names.Count)complete=open.ElapsedMilliseconds;
                }
                Check(complete>=0,"all eight initial process icons are ready");
                Check(Until(()=>grid.ItemContainerGenerator.ContainerFromItem(Row(grid,names[0]))!=null,2000),
                    "detail transition realizes the initial rows");
                foreach(var name in names) {
                    var container=(DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(Row(grid,name));
                    Check(container!=null&&container.TranslatePoint(new System.Windows.Point(0,0),grid).Y<grid.ActualHeight,"initial screen includes "+name);
                }
                while(prefetchClock.ElapsedMilliseconds<8500)Pump(100);
                observe=null;
                client.Refresh();bridge.Refresh();
                var incoming=ReadTrace(Primary,"-in").Where(p=>p.At>=start&&p.Type=="process_icons").ToArray();
                var outgoing=ReadTrace(Primary,"-out").Where(p=>p.At>=start).ToArray();
                var samples=outgoing.Where(p=>p.Type=="sample").ToArray();
                string metrics=String.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5},{6:F3},{7:F1},{8:F1},{9},{10:F1}",
                    scenario,onOpen,first,complete,incoming.Length,
                    incoming.Sum(p=>p.Bytes)+outgoing.Where(p=>p.Type=="icon").Sum(p=>p.Bytes),
                    (peak-memory)/1048576.0,(client.TotalProcessorTime-clientCpu).TotalMilliseconds,
                    (bridge.TotalProcessorTime-bridgeCpu).TotalMilliseconds,samples.Length,
                    samples.Zip(samples.Skip(1),(a,b)=>(b.At-a.At)/10000.0).DefaultIfEmpty(0).Max());
                File.WriteAllLines(Path.Combine(folder,"load-performance.csv"),new[]{
                    "scenario,ready_on_open,first_ms,screen_ms,batches,icon_json_bytes,client_private_peak_delta_mib,client_cpu_ms,bridge_cpu_ms,samples,max_gap_ms",metrics});
                Console.WriteLine("LOAD "+metrics);
            }
            app.Window.Close();running=null;
        }
    }

    static void Run() {
        var green=Fixture("green",Color.FromArgb(255,60,182,140));
        var purple=Fixture("purple",Color.FromArgb(255,155,82,216));
        // Linux transport fixture uses a rectangular, larger RGBA PNG to exercise the shared decoder.
        using(var icon=new Bitmap(48,64,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using(var graphics=Graphics.FromImage(icon))
        using(var brush=new SolidBrush(Color.FromArgb(245,214,140,42))) {
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            graphics.FillEllipse(brush,3,11,42,42);
            icon.Save(Path.Combine(folder,"linux-fixture.png"),ImageFormat.Png);
        }
        var alpha=Launch(green);
        var same=Launch(green);
        var regular=Launch(green);
        var beta=Launch(purple);
        var missing=Launch(green);
        var stopped=Job(missing,"exited-fixture",70,128);
        var wrongStart=Fields.Object("pid",alpha.Id,"start_ticks",1L,"name","stale-identity.exe","cpu",9,"rss_mib",300);
        missing.Kill();missing.WaitForExit();
        var rows=new[]{Job(alpha,"NodePerch.exe",24,900),Job(same,"NodePerch.exe",12,400),
            Job(regular,"workload-a.exe",25,880),Job(beta,"workload-b.exe",28,1440),stopped,wrongStart};
        var sample=Fields.Object("updated",DateTimeOffset.Now.ToString("o"),"host","本机 Windows 桥接",
            "cpu",47,"cpu_model","模拟工作站","memory",Fields.Object("available",25,"total",64),
            "gpus",new[]{Fields.Object("index",0,"name","模拟 GPU","util",68,"free",12000,"total",24000,"jobs",rows)},"processes",rows);
        WriteSamplingFixture(sample);
        var settings=Path.Combine(folder,"settings.json");
        var primary=Target(Primary,"Windows 图标验证");
        var second=Target(Secondary,"Windows 超时验证");
        var linux=Target("icon-linux","Linux 图标验证");
        var invalid=Target(Invalid,"Windows 异常图标验证");
        HostSettings.Save(new DashboardSettings{Theme="light",Targets=new[]{primary,second,linux,invalid}},settings);
        File.WriteAllText(settings,File.ReadAllText(settings).Replace("\"Kind\":\"ssh\"","\"Kind\":\"ssh\",\"NativeProcessIcons\":false"));
        Check(HostSettings.Read(settings).Targets.Length==4,"legacy icon flags do not prevent loading saved hosts");

        using(var app=new DashboardController(folder,settings,null,null,new SshTransport(),"Local\\ProcessIconTests_"+Guid.NewGuid()+"_")) {
            running=app;
            primary=app.Targets[0];second=app.Targets[1];linux=app.Targets[2];invalid=app.Targets[3];
            Fetching(app,false);
            string room=Path.Combine(folder,"room");
            RoomStore.Initialize(room);
            app.Collaboration.Configure(primary,"测试成员",room,true,false);
            app.Window.ShowActivated=false;
            app.Window.Show();app.Select(primary);
            var cpu=Ui.Find<DataGrid>(app.Window,"CpuTable");
            var gpu=Ui.Find<DataGrid>(app.Window,"GpuTable");
            Check(Until(()=>Row(cpu,"workload-b.exe")!=null&&ReadTrace(Primary,"-out").Count(item=>item.Type=="sample")>=2,15000),"real Windows bridge sends regular sampled rows");
            Check(Icon(cpu,"workload-b.exe")==null,"feature off uses the existing icon");
            Capture(app.Window,"icons-off-light");
            int bridgeId=Int32.Parse(File.ReadAllText(Path.Combine(folder,Primary+"-bridge")));
            using(var bridge=Process.GetProcessById(bridgeId)) {
                metrics.Add("phase,duration_ms,first_icon_ms,client_private_delta_mib,client_private_peak_delta_mib,bridge_cpu_ms,icon_batches,icon_payload_bytes,samples,max_sample_gap_ms");
                Measure("off-2s",bridge,16500);
                Check(Requests(Primary)==0,"off produces no icon traffic");
                Measure("cold-2s",bridge,16500,()=>{
                    Fetching(app,true);
                    app.Collaboration.Submit(primary,"message","图标取图期间的协作测试",60);
                },()=>Icon(cpu,"workload-b.exe")!=null);
                Check(app.Collaboration.Link(primary).Pending()==null&&ReadTrace(Primary,"-in").Any(item=>item.Type=="collaboration"),
                    "collaboration receives acknowledgements while icon fetches are enabled");
                var native=Icon(cpu,"workload-b.exe");
                Check(native!=null&&native.IsFrozen&&native.PixelWidth==32&&native.PixelHeight==32,"PNG decoded at 32 px on a background thread");
                CheckBootAndExpiry(native);
                byte[] pixels=Pixels(native);
                var alphaBytes=pixels.Where((x,index)=>index%4==3).ToArray();
                Check(alphaBytes[0]==0&&alphaBytes.Any(x=>x>0&&x<255)&&alphaBytes.Any(x=>x==255),"transparent corners and partially transparent edges survive the full pipeline");
                var group=Icon(cpu,"nodeperch",true);
                Check(group!=null&&ReferenceEquals(group,Icon(cpu,"workload-a.exe"))&&ReferenceEquals(native,Icon(gpu,"workload-b.exe"))&&
                    !Pixels(group).SequenceEqual(pixels),"folded group and CPU/GPU share appropriate cache entries; same executable basename remains distinct");
                Check(Icon(cpu,"exited-fixture")==null&&Icon(cpu,"stale-identity.exe")==null&&Requests(Primary)>0,"exited process and reused PID keep fallback");
                var response=File.ReadAllText(Path.Combine(folder,Primary+"-last-icons.json"));
                Check(!response.Contains(folder),"icon response omits remote file paths");
                int count=Requests(Primary);
                int warmPngCount=ReadTrace(Primary,"-out").Count(item=>item.Type=="png");
                Measure("hot-2s",bridge,16500);
                Check(ReadTrace(Primary,"-out").Count(item=>item.Type=="png")==warmPngCount,
                    "steady visible rows do not retransfer successful icons when failed lookups expire");
                count=Requests(Primary);
                var selected=Row(cpu,"workload-b.exe");
                cpu.ScrollIntoView(selected);cpu.SelectedItem=selected;Pump(260);
                Check(Glyph(cpu,selected)!=null&&ReferenceEquals(Glyph(cpu,selected).Source,native),"selected process renders the shared icon");
                Capture(app.Window,"icons-on-light");
                Capture(app.Window,"windows-icons-light-150",1.5);
                Hover(app,cpu,selected,native,"icons-hover-light");
                app.Settings.Theme="dark";DashboardTheme.Apply(app.Window,"dark");Pump(350);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native)&&Requests(Primary)==count,"theme changes reuse the same frozen image");
                Capture(app.Window,"icons-on-dark");
                Capture(app.Window,"windows-icons-dark-150",1.5);
                Capture(app.Window,"windows-icons-dark-200",2);
                Hover(app,cpu,selected,native,"icons-hover-dark");
                app.Window.Hide();
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"hiding the window does not clear its displayed icons");
                app.Window.Show();
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"restoring the window has its icon before a timer tick");
                using(var lifetime=new DashboardLifetime(new Hashtable{{"Window",app.Window},{"Root",productRoot}},
                    new DispatcherTimer(),()=>{},app.Tick)){
                    app.Window.Close();
                    Check(!app.Window.IsVisible&&ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"closing to tray keeps its bound icon");
                    lifetime.Restore();
                    Check(app.Window.IsVisible&&ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"tray restore shows the cached icon immediately");
                }
                app.Window.WindowState=WindowState.Minimized;Pump(80);
                app.Window.WindowState=WindowState.Normal;
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"foreground restore retains the warm icon");
                app.ShowOverview();app.Select(primary);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"opening detail from overview binds cached icons synchronously");
                Check(Requests(Primary)==count,"warm foreground and overview transitions make no icon requests");
                ExpandGroup(cpu);
                Check(Until(()=>Icon(cpu,"NodePerch.exe")!=null,5000),"first expansion loads child icons");
                Pump(1100);
                count=Requests(Primary);
                int warmBytes=ReadTrace(Primary,"-out").Where(item=>item.Type=="icon").Sum(item=>item.Bytes);
                for(int index=0;index<4;index++){
                    ExpandGroup(cpu);
                    Check(ReferenceEquals(Icon(cpu,"nodeperch",true),group),"collapsed group icon remains bound");
                    ExpandGroup(cpu);
                    Check(ReferenceEquals(Icon(cpu,"NodePerch.exe"),group),"reopened child receives cached icon before a timer tick");
                }
                ExpandGroup(cpu);
                Pump(2400);
                Check(Requests(Primary)==count&&ReadTrace(Primary,"-out").Where(item=>item.Type=="icon").Sum(item=>item.Bytes)==warmBytes,
                    "METRIC warm UI transitions: zero duplicate requests and zero response bytes");
                File.WriteAllText(Path.Combine(folder,Secondary+"-mode"),"drop");
                app.Select(second);
                Check(Until(()=>Requests(Secondary)>0,3500)&&Icon(cpu,"workload-b.exe")==null,"second host has separate icon cache");
                Pump(4400);
                Check(Icon(cpu,"workload-b.exe")==null&&ReadTrace(Secondary,"-out").Count(item=>item.Type=="sample")>=3,"dropped replies keep fallback and Windows samples continue");
                File.WriteAllText(Path.Combine(folder,Invalid+"-mode"),"invalid");
                app.Select(invalid);
                string invalidReply=Path.Combine(folder,Invalid+"-last-icons.json");
                Check(Until(()=>Requests(Invalid)>0&&File.Exists(invalidReply)&&File.ReadAllText(invalidReply).Contains("bm90IGEgcG5n"),9000),
                    "invalid PNG reply arrives on the icon channel");
                Pump(450);
                Check(Icon(cpu,"workload-b.exe")==null,"invalid PNG retains fallback without a transport failure");
                Fetching(app,false);app.Select(linux);
                Check(Until(()=>Row(cpu,"workload-b.exe")!=null&&File.Exists(Path.Combine(folder,"linux-init.json")),4500)&&
                    Icon(cpu,"workload-b.exe")==null&&File.ReadAllText(Path.Combine(folder,"linux-init.json")).Contains("processIcons")&&
                    !File.Exists(Path.Combine(folder,"linux-input")),"internal off baseline sends no Linux requests");
                Fetching(app,true);
                Check(Until(()=>Icon(cpu,"workload-b.exe")!=null,5000),"Linux uses the same WPF icon request and display path");
                var linuxImage=Icon(cpu,"workload-b.exe");
                Check(linuxImage.PixelWidth==48&&linuxImage.PixelHeight==64&&Pixels(linuxImage)[3]==0&&
                    !ReferenceEquals(linuxImage,native),"non-square Linux PNG preserves its dimensions and transparent corner without reusing Windows icons");
                Check(Icon(cpu,"exited-fixture")==null&&Icon(cpu,"stale-identity.exe")==null,"Linux fixture failures retain the classification icon");
                Capture(app.Window,"linux-icons-dark-100");
                Capture(app.Window,"linux-icons-dark-150",1.5);
                Capture(app.Window,"linux-icons-dark-200",2);
                app.Settings.Theme="light";DashboardTheme.Apply(app.Window,"light");Pump(300);
                Check(ReferenceEquals(linuxImage,Icon(cpu,"workload-b.exe")),"Linux icon survives a theme switch");
                Capture(app.Window,"linux-icons-light-100");
                Capture(app.Window,"linux-icons-light-150",1.5);
                Capture(app.Window,"linux-icons-light-200",2);
                Pump(1150);
                string linuxTrace=Path.Combine(folder,"linux-input");
                int linuxRequests=File.ReadAllLines(linuxTrace).Length;
                Check(!File.ReadAllText(settings).Contains("NativeProcessIcons"),"obsolete icon setting is dropped on the next normal save");
                app.Select(primary);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"return to Windows restores its host cache immediately");
                app.Select(linux);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),linuxImage),"return to Linux restores its host cache immediately");
                Pump(1450);
                Check(File.ReadAllLines(linuxTrace).Length==linuxRequests,"warm Linux host switch sends no icon requests");
                app.Select(primary);
                Check(Requests(Primary)==count,"switching warm hosts does not resend icon requests");
                foreach(int interval in new[]{5,10}) {
                    app.SetSampleInterval(primary,interval);
                    string phase="hot-"+interval+"s";
                    Measure(phase,bridge,(interval*4+1)*1000);
                    Check(!bridge.HasExited&&Icon(cpu,"workload-b.exe")!=null,"icons coexist with "+interval+" second sampling");
                }
                app.SetSampleInterval(primary,2);
                var longRows=rows.Concat(Enumerable.Range(0,30).Select(i=>Fields.Object("pid",Int32.MaxValue-i,
                    "start_ticks",1L,"name","zz-fixture-"+i.ToString("00"),"cpu",1,"rss_mib",100))).ToArray();
                ((Dictionary<string,object>)sample)["processes"]=longRows;
                string samplePath=Path.Combine(folder,"sample.json"),tempPath=samplePath+".tmp";
                File.WriteAllText(tempPath,Json.Serialize(sample));
                File.Replace(tempPath,samplePath,null);
                // The preceding 10-second sampler may still be waiting for its old deadline.
                Check(Until(()=>Row(cpu,"zz-fixture-29")!=null,16000),"long list supports recycling after switching from 10-second sampling");
                for(int i=0;i<5;i++){
                    cpu.ScrollIntoView(Row(cpu,"zz-fixture-29"));Pump(55);
                    cpu.ScrollIntoView(Row(cpu,"workload-b.exe"));Pump(55);
                }
                selected=Row(cpu,"workload-b.exe");
                cpu.ScrollIntoView(selected);cpu.UpdateLayout();
                Check(Glyph(cpu,selected)!=null&&ReferenceEquals(Glyph(cpu,selected).Source,native),
                    "recycled row binds the correct cached image without waiting for a timer");
                int beforeReconnect=ReadTrace(Primary,"-out").Count(item=>item.Type=="png");
                var old=File.ReadAllText(Path.Combine(folder,Primary+"-bridge"));
                app.Monitor.Reconnect(primary);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"reconnecting keeps the existing host icon immediately");
                Check(Until(()=>File.ReadAllText(Path.Combine(folder,Primary+"-bridge"))!=old,12000),"SSH connection actually restarted");
                Pump(4500);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native)&&ReadTrace(Primary,"-out").Count(item=>item.Type=="png")==beforeReconnect,
                    "reconnected SSH session reuses cached bitmaps without retransferring them");
                var previousSession=app.Monitor.Sessions[MonitorScheduler.Key(primary)];
                app.SetEnabled(primary,false);
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native),"pausing monitoring keeps the cached icon");
                app.SetEnabled(primary,true);
                Check(Until(()=>app.Monitor.Sessions.ContainsKey(MonitorScheduler.Key(primary))&&
                    !ReferenceEquals(app.Monitor.Sessions[MonitorScheduler.Key(primary)],previousSession)&&
                    app.Monitor.Store(primary).Read(false,DateTime.UtcNow).Status=="live",12000),
                    "resuming monitoring establishes a new sampling session");
                Check(ReferenceEquals(Icon(cpu,"workload-b.exe"),native)&&ReadTrace(Primary,"-out").Count(item=>item.Type=="png")==beforeReconnect,
                    "a new sampling session uses the same host bitmap");
            }
            app.Window.Close();
            running=null;
        }
        File.WriteAllLines(Path.Combine(folder,"performance.csv"),metrics);
    }
}
