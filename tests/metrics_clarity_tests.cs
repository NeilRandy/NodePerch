using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading;
using System.Windows;using System.Windows.Controls;using System.Windows.Controls.Primitives;using System.Windows.Input;using System.Windows.Media;using System.Windows.Media.Imaging;using System.Windows.Threading;
using NodePerchApp;
class MetricsClarityTests {
 static int checks;static string folder;
 static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
 static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
 static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T)yield return (T)child;foreach(var c in Children<T>(child))yield return c;}}
 static void Pointer(UIElement target){target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});Pump();}
 static DataGridRow Select(DataGrid grid){grid.UpdateLayout();var item=grid.Items.Cast<System.Data.DataRowView>().First(r=>!Equals(r["IsCategory"],true));grid.SelectedItem=item;grid.CurrentCell=new DataGridCellInfo(item,grid.Columns[0]);grid.ScrollIntoView(item);grid.UpdateLayout();return (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);}
 static void Shot(FrameworkElement root,string name){root.UpdateLayout();var b=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);b.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(b));using(var file=File.Create(Path.Combine(folder,name+".png")))png.Save(file);}
 sealed class Idle:IResourceTransport {public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> f,Action<string,string> s,string p){while(!c.Stop)Thread.Sleep(25);}}
 static object Frame(string model){return Fields.Object("updated",DateTimeOffset.UtcNow.ToString("o"),"host","资源展示测试","cpu_model",model,"cpu",32,"memory",Fields.Object("available",24,"total",64,"swap_used",1,"swap_total",8),"gpus",new[]{Fields.Object("index",0,"name","NVIDIA GeForce RTX 3080","util",50,"free",8192,"total",12288,"temperature",60,"power",120,"jobs",new[]{Fields.Object("pid",100,"name","gpu-worker","type","C","memory",1024)})},"processes",new[]{Fields.Object("pid",101,"name","cpu-worker","cpu",32,"rss_mib",2048),Fields.Object("pid",102,"name","python","cpu",12,"rss_mib",512)});}
 static void CheckSampleTimes(DashboardController app,string theme) {
  var window=(Window)Product.LoadView("dashboard.xaml");
  try {
   DashboardTheme.Apply(window,theme);
   var overview=new DashboardOverview(window,t=>{},app.Collaboration);
   var target=new HostTarget{Id="ssh:sample-age-"+theme,Kind="ssh",Alias="sample-age-"+theme,Enabled=true,SampleInterval=5};
   var cache=app.Monitor.Store(target);
   var start=new DateTime(2026,11,19,10,0,0,DateTimeKind.Utc);
   Action<int,string,string> expect=(seconds,expected,state)=>{
    overview.Update(new[]{target},app.Monitor,start.AddSeconds(seconds),5,false);
    var card=(FrameworkElement)Ui.Find<WrapPanel>(window,"OverviewCards").Children[0];
    Check(Ui.Find<TextBlock>(card,"UpdatedText").Text==expected&&Ui.Find<TextBlock>(card,"HostStatus").Text==state,theme+" / "+state+" / "+expected);
   };
   cache.SetStatus("error","");expect(0,"尚未采集","无法连接");
   FramePublisher.Publish(cache,Frame("fixture"),start,"windows");
   string stamp="更新于 "+start.ToLocalTime().ToString("HH:mm:ss");
   expect(15,stamp,"已连接");expect(16,"上次采样在 16 秒前","数据已过期");
   cache.SetStatus("error","");expect(59,"上次采样在 59 秒前","无法连接");
   expect(60,"上次采样在 1 分钟前","无法连接");
   cache.SetStatus("connecting","");expect(120,"上次采样在 2 分钟前","正在连接");
   target.Enabled=false;expect(3600,"上次采样在 1 小时前","已暂停");expect(86400,"上次采样在 1 天前","已暂停");
   target.Enabled=true;
   var resumed=start.AddDays(1).AddSeconds(5);
   var sample=(IDictionary<string,object>)Frame("fixture");sample["gpu_error"]="暂时无法读取";
   FramePublisher.Publish(cache,sample,resumed,"windows");
   expect(86405,"更新于 "+resumed.ToLocalTime().ToString("HH:mm:ss"),"已连接");
   FramePublisher.Publish(cache,Frame("fixture"),resumed.AddSeconds(5),"windows");
   expect(86410,"更新于 "+resumed.AddSeconds(5).ToLocalTime().ToString("HH:mm:ss"),"已连接");
  } finally {window.Close();}
 }
 [STAThread]static int Main(string[] args){try{folder=args[1];Directory.CreateDirectory(folder);using(var app=new DashboardController(args[0],Path.Combine(folder,"settings.json"),5,null,new Idle(),"Local\\MetricsTest_"+Guid.NewGuid()+"_")){
  foreach(string theme in new[]{"light","dark"})CheckSampleTimes(app,theme);
  var target=new HostTarget{Id="ssh:metrics-test",Kind="ssh",Alias="metrics-test",Name="资源展示测试"};app.Targets.Add(target);app.Window.ShowActivated=false;app.Window.Show();app.Tick();Pump();var cache=app.Monitor.Store(target);var now=DateTime.UtcNow;
  for(int i=0;i<=120;i++)FramePublisher.Publish(cache,Frame("13th Gen Intel(R) Core(TM) i7-13700K"),now.AddSeconds(-600+i*5),"windows");app.Select(target);app.Tick();Pump();
  var cpu=Ui.Find<DataGrid>(app.Window,"CpuTable");var gpu=Ui.Find<DataGrid>(app.Window,"GpuTable");
  Check(Ui.Find<TextBlock>(app.Window,"CpuCaption").Text.Contains("i7-13700K"),"detail shows CPU model from the frame");
  Check(Ui.Find<TextBlock>(app.Window,"MemoryValue").Text=="40.0 GiB"&&Ui.Find<TextBlock>(app.Window,"MemoryCaption").Text=="内存可用：24.0 GiB"&&System.Windows.Automation.AutomationProperties.GetHelpText(Ui.Find<TextBlock>(app.Window,"MemoryValue")).Contains("总容量：64.0 GiB"),"used memory, available caption and total accessible description are correct");
  Check(Ui.Find<TextBlock>(app.Window,"VramValue").Text=="4.0 GiB"&&Ui.Find<TextBlock>(app.Window,"VramCaption").Text=="显存可用：8.0 GiB"&&System.Windows.Automation.AutomationProperties.GetHelpText(Ui.Find<TextBlock>(app.Window,"VramValue")).Contains("总容量：12.0 GiB"),"VRAM falls back to total minus available");
  Check(new[]{"CPU 使用率","GPU 使用率","已用内存","已用显存"}.All(t=>Children<TextBlock>(app.Window).Any(x=>System.Windows.Automation.AutomationProperties.GetName(x)==t)),"compact metrics retain accessible names and hover explanations");
  Check(app.Window.FindName("SwapText")==null&&!Children<TextBlock>(app.Window).Any(t=>t.Text=="已用"||t.Text=="可用"),"detail has no swap text or extra prefix labels");
  foreach(var grid in new[]{cpu,gpu}){
   var row=Select(grid);Pointer(row);Check(grid.SelectedItem!=null,"row interaction retains selection: "+grid.Name);
   Pointer(Children<DataGridColumnHeader>(grid).First());Check(grid.SelectedItem!=null,"column header retains selection: "+grid.Name);
   Pointer(Children<ScrollBar>(grid).First());Check(grid.SelectedItem!=null,"scrollbar retains selection: "+grid.Name);
   Pointer(grid);Check(grid.SelectedItem==null&&grid.SelectedCells.Count==0&&!grid.CurrentCell.IsValid,"table blank clears row, cells and current item: "+grid.Name);
   Select(grid);Pointer(Ui.Find<TextBlock>(app.Window,"HostTitle"));Check(grid.SelectedItem==null,"page blank clears selection: "+grid.Name);
   Select(grid);Pointer(Ui.Find<ComboBox>(app.Window,"GpuPicker"));Check(grid.SelectedItem==null,"other control clears selection: "+grid.Name);
   Select(grid);Pointer(Ui.Find<Button>(app.Window,"ReconnectButton"));Check(grid.SelectedItem==null,"button pointer clears selection without executing it: "+grid.Name);
   app.View.Update(Frame("13th Gen Intel(R) Core(TM) i7-13700K"),DateTime.UtcNow);Check(grid.SelectedItem==null,"refresh does not restore dismissed selection: "+grid.Name);
  }
  Select(cpu);var gpuRow=Select(gpu);Pointer(gpuRow);Check(cpu.SelectedItem==null&&gpu.SelectedItem!=null,"moving between process tables clears only the previous table");
  cpu.Focus();Select(cpu);var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(cpu),Environment.TickCount,Key.Down){RoutedEvent=Keyboard.PreviewKeyDownEvent};cpu.RaiseEvent(key);Check(!key.Handled&&UiFocus.GetKeyboardNavigation(app.Window)&&cpu.SelectedItem!=null,"keyboard navigation retains its row and is not intercepted");Pointer(Ui.Find<TextBlock>(app.Window,"HostTitle"));
  foreach(string theme in new[]{"dark","light"})foreach(int width in new[]{1200,1000}){
   DashboardTheme.Apply(app.Window,theme);app.Window.Width=width;app.Window.Height=width==1000?720:850;app.Select(target);app.Tick();app.Window.UpdateLayout();Pump();
   Check(app.View.CpuPlot.ActualHeight>=60&&app.View.GpuPlot.ActualHeight>=60,"charts retain usable height at "+width+" / "+theme);
   Check(new[]{"CpuCaption","GpuCaption"}.All(n=>Ui.Find<TextBlock>(app.Window,n).FontSize==12&&Ui.Find<TextBlock>(app.Window,n).ActualWidth>0),"model labels remain small and bounded at "+width);
   var selected=Select(width==1000?cpu:gpu);Pump();
   var selection=app.Window.FindResource("Selection");
   Check(Children<Border>(selected).Any(b=>Equals(b.Background,selection)&&b.CornerRadius==new CornerRadius(6))&&
         Children<DataGridCell>(selected).All(c=>Equals(c.Background,Brushes.Transparent)),
         "one rounded highlight spans the selected process row at "+width+" / "+theme);
   Shot((FrameworkElement)app.Window.Content,"detail-"+theme+"-"+width);
   app.ShowOverview();app.Tick();app.Window.UpdateLayout();Pump();var cards=Ui.Find<WrapPanel>(app.Window,"OverviewCards");var card=(FrameworkElement)cards.Children[0];
   Check(Ui.Find<TextBlock>(card,"CpuName").Text.Contains("i7-13700K")&&System.Windows.Automation.AutomationProperties.GetHelpText(Ui.Find<TextBlock>(card,"CpuName")).Length>0,"overview shows CPU model and full accessible description");
   Check(Children<TextBlock>(card).Any(t=>t.Name=="GpuName"&&t.Text=="NVIDIA GeForce RTX 3080"&&t.FontSize==12),"overview GPU model shares the smaller text hierarchy");Shot(card,"overview-"+theme+"-"+width);
  }
  FramePublisher.Publish(cache,Frame(null),DateTime.UtcNow,"windows");app.Select(target);app.Tick();Check(Ui.Find<TextBlock>(app.Window,"CpuCaption").Text=="型号未提供"&&Ui.Find<TextBlock>(app.Window,"CpuValue").Text=="32 %","older collector without model still displays metrics");
  app.View.Update(Frame(new string('W',200)),DateTime.UtcNow);app.Window.UpdateLayout();Shot((FrameworkElement)app.Window.Content,"detail-long-model");Check(Ui.Find<TextBlock>(app.Window,"CpuCaption").TextTrimming==TextTrimming.CharacterEllipsis,"long CPU model stays on one line with full accessible description");
  var direct=Frame("Fixture CPU");var directGpu=(System.Collections.IDictionary)Fields.Items(Fields.Get(direct,"gpus"))[0];directGpu["used"]=3072;directGpu["free"]=7168;((System.Collections.IDictionary)Fields.Get(direct,"memory"))["available"]=16;
  app.View.Update(direct,DateTime.UtcNow);Check(Ui.Find<TextBlock>(app.Window,"VramValue").Text=="3.0 GiB"&&Ui.Find<TextBlock>(app.Window,"VramCaption").Text=="显存可用：7.0 GiB"&&Ui.Find<TextBlock>(app.Window,"MemoryValue").Text=="48.0 GiB","reported GPU use takes priority and available values refresh");
  var aux=Ui.Find<TextBlock>(app.Window,"GpuAux");
  directGpu["power"]=null;app.View.Update(direct,DateTime.UtcNow);Check(aux.Text=="60 °C","missing GPU power leaves only the temperature");
  directGpu["temperature"]=null;directGpu["power"]=0;app.View.Update(direct,DateTime.UtcNow);Check(aux.Text=="0 W","zero power is reported even without a temperature");
  app.View.Update(Fields.Object("cpu",null,"memory",null,"gpus",new object[0]),DateTime.UtcNow);Check(aux.Text==""&&Ui.Find<TextBlock>(app.Window,"MemoryValue").Text=="—"&&Ui.Find<TextBlock>(app.Window,"MemoryCaption").Text=="内存可用：—"&&Ui.Find<TextBlock>(app.Window,"VramCaption").Text=="显存可用：—","missing metrics are not presented as zero");
  app.View.Select(app.History(target));Check(System.Windows.Automation.AutomationProperties.GetHelpText(Ui.Find<TextBlock>(app.Window,"MemoryValue")).Contains("总容量：—"),"host switch clears old capacity accessible descriptions");
  Check(app.Monitor.Sessions.Count==1&&Object.ReferenceEquals(cache,app.Monitor.Store(target)),"presentation changes retain the original connection and history cache");
 }Console.WriteLine("PASS: "+checks+" metrics and selection checks; "+folder);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
