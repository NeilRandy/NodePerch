using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Reflection;using System.Threading;
using System.Windows;using System.Windows.Controls;using System.Windows.Input;using System.Windows.Media;using System.Windows.Media.Imaging;using System.Windows.Threading;
using NodePerchApp;

public static class TrendInteractionTests {
 static int checks;static string folder;static DateTime now=DateTime.UtcNow;
 static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Check(bool ok,string text){if(!ok)throw new Exception("FAIL "+text);checks++;Console.WriteLine("PASS "+text);}
 static void Hover(ResourceTrendPlot p,Point point){typeof(ResourceTrendPlot).GetMethod("UpdateHover",Private).Invoke(p,new object[]{point});}
 static void Clear(ResourceTrendPlot p){typeof(ResourceTrendPlot).GetMethod("ClearHover",Private).Invoke(p,null);}
 static T Field<T>(ResourceTrendPlot p,string name){return (T)typeof(ResourceTrendPlot).GetField(name,Private).GetValue(p);}
 static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
 static RenderTargetBitmap Render(FrameworkElement p,double scale=1){p.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(p.ActualWidth*scale),(int)Math.Ceiling(p.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);bitmap.Render(p);return bitmap;}
 static void Shot(FrameworkElement p,string name,double scale=1){var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(Render(p,scale)));using(var file=File.Create(Path.Combine(folder,name+".png")))png.Save(file);}
 static byte Alpha(RenderTargetBitmap b,int x,int y){byte[] pixel=new byte[4];b.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);return pixel[3];}
 static ResourceTrendPlot Plot(double width=636,double height=130){var p=new ResourceTrendPlot{LineBrush=Brushes.Red,GridBrush=Brushes.Transparent,LabelBrush=Brushes.Transparent};p.Measure(new Size(width,height));p.Arrange(new Rect(0,0,width,height));return p;}
 static IEnumerable<Geometry> Lines(Drawing drawing){var g=drawing as GeometryDrawing;if(g!=null&&g.Pen!=null&&g.Geometry is StreamGeometry)yield return g.Geometry;var group=drawing as DrawingGroup;if(group!=null)foreach(var child in group.Children)foreach(var line in Lines(child))yield return line;}
 static void Samples(ResourceTrendPlot p,double value){var times=Enumerable.Range(0,121).Select(i=>now.AddSeconds(-600+i*5)).ToArray();p.SetSamples(times,times.Select(t=>value).ToArray(),now,22);}
 static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var c=VisualTreeHelper.GetChild(root,i);if(c is T)yield return (T)c;foreach(var d in Descendants<T>(c))yield return d;}}
 [STAThread]public static int Main(string[] args){try{folder=args[1];Directory.CreateDirectory(folder);Geometry();Integration(args[0]);Console.WriteLine("PASS: "+checks+" chart interaction checks; "+folder);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
 static void Geometry(){
  var p=Plot();p.SetSamples(new[]{now.AddSeconds(-304),now.AddSeconds(-302),now.AddSeconds(-300)},new[]{90.0,100,90},now,22);
  foreach(double scale in new[]{1.0,1.5,2.0}){var b=Render(p,scale);bool outside=false;for(int y=0;y<8*scale;y++)for(int x=(int)(315*scale);x<345*scale;x++)outside|=Alpha(b,x,y)>0;Check(!outside,"sharp peak stays below 100% boundary at scale "+scale);}
  p.SetSamples(new[]{now.AddSeconds(-304),now.AddSeconds(-302),now.AddSeconds(-300)},new[]{10.0,0,10},now,22);var lower=Render(p);bool overflow=false;for(int y=123;y<130;y++)for(int x=315;x<345;x++)overflow|=Alpha(lower,x,y)>0;Check(!overflow,"zero-percent valley stays inside the plotting area");
  p.SetSamples(new[]{now.AddSeconds(-5),now},new[]{-20.0,120},now,22);Check(Field<double[]>(p,"sampleValues").SequenceEqual(new[]{0.0,100.0}),"existing 0-100 value guard preserved");
  Samples(p,50);Render(p);var originalLines=Lines(VisualTreeHelper.GetDrawing(p)).ToArray();Hover(p,new Point(332,100));var bitmap=Render(p);Check(Field<int>(p,"hoverIndex")==60&&p.HoverText.Contains("50.0%"),"hover snaps to the actual sample and value");
  Check(!Enumerable.Range(10,50).Any(y=>Alpha(bitmap,332,y)>0),"guide never extends above its selected curve point");var overlay=new RenderTargetBitmap(636,130,96,96,PixelFormats.Pbgra32);overlay.Render(Field<DrawingVisual>(p,"hoverVisual"));int lit=Enumerable.Range(70,50).Count(y=>Alpha(overlay,332,y)>0);Check(lit>5&&lit<45,"guide below the point is dashed");
  Rect first=Field<Rect>(p,"hoverBox");Hover(p,new Point(362,100));Render(p);Check(Field<Rect>(p,"hoverBox").X!=first.X,"tooltip follows mouse movement");
  for(int i=0;i<100;i++)Hover(p,new Point(100+i*3,100));Render(p);Check(originalLines.Length>0&&originalLines.SequenceEqual(Lines(VisualTreeHelper.GetDrawing(p))),"100 hover updates retain the original history geometry");Check(p.ToolTip==null,"native delayed tooltip is not duplicated");
  Hover(p,new Point(332,100));Samples(p,80);Check(p.HoverText.Contains("80.0%"),"stationary hover updates when new data arrive");
  p.SetSamples(new[]{now.AddSeconds(-450),now.AddSeconds(-440),now.AddSeconds(-160),now.AddSeconds(-150)},new[]{50.0,50,50,50},now,22);Hover(p,new Point(332,80));Check(Field<int>(p,"hoverIndex")==-1&&p.HoverText=="该时段未采集","long gap has no fabricated sample or guide");
  Hover(p,new Point(34+161.0/600*596,80));Check(Field<int>(p,"hoverIndex")==-1,"even near a gap edge does not borrow an old sample");
  p.SetSamples(new[]{now.AddSeconds(-305),now.AddSeconds(-300),now.AddSeconds(-295)},new[]{50.0,Double.NaN,50},now,22);Hover(p,new Point(332,80));Check(Field<int>(p,"hoverIndex")==-1,"explicit missing-value marker remains a gap");
  p.SetSamples(new DateTime[0],new double[0],now,22);Hover(p,new Point(332,80));Check(p.HoverText=="等待采样","empty state shows its actual reason");p.EmptyMessage="GPU 数据不可用";Check(p.HoverText=="GPU 数据不可用","empty reason updates under a stationary mouse");p.EmptyMessage=null;
  foreach(double level in new[]{0.0,100.0}){Samples(p,level);Hover(p,new Point(332,80));Check(Field<int>(p,"hoverIndex")>=0&&p.HoverText.Contains(level.ToString("0.0")+"%"),"edge percentage remains selectable: "+level);Render(p);}
  foreach(var size in new[]{new Size(248,88),new Size(480,130)}){var small=Plot(size.Width,size.Height);Samples(small,65);foreach(var point in new[]{new Point(35,9),new Point(size.Width-7,9),new Point(35,size.Height-9),new Point(size.Width-7,size.Height-9)}){Hover(small,point);Rect box=Field<Rect>(small,"hoverBox");Check(!box.IsEmpty&&new Rect(1,1,size.Width-2,size.Height-2).Contains(box),"tooltip stays inside chart at "+size+" / "+point);}}
  Hover(p,new Point(332,80));p.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseLeaveEvent});Check(p.HoverText==""&&Field<int>(p,"hoverIndex")==-1&&Field<Rect>(p,"hoverBox").IsEmpty,"mouse leave clears the whole hover layer");Hover(p,new Point(332,80));Hover(p,new Point(10,80));Check(!Field<bool>(p,"hoverActive"),"axis label area does not retain the tooltip");
 }
 sealed class Idle:IResourceTransport {public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> f,Action<string,string> s,string p){while(!c.Stop)Thread.Sleep(25);}}
 static object Frame(double cpu,double gpu){return Fields.Object("updated",DateTimeOffset.UtcNow.ToString("o"),"host","曲线交互测试","cpu",cpu,"memory",Fields.Object("available",24,"total",64),"gpus",new[]{Fields.Object("index",0,"name","NVIDIA GeForce RTX 3080","util",gpu,"free",8192,"total",12288,"jobs",new object[0])},"processes",new object[0]);}
 static void Integration(string root){using(var app=new DashboardController(root,Path.Combine(folder,"settings.json"),5,null,new Idle(),"Local\\NodePerchChartTest_"+Guid.NewGuid()+"_")){
  var target=new HostTarget{Id="ssh:chart-test",Kind="ssh",Alias="chart-test",Name="曲线交互测试"};app.Targets.Add(target);app.Window.Width=1120;app.Window.Height=850;app.Window.ShowActivated=false;app.Window.Show();app.Tick();Pump();
  var cache=app.Monitor.Store(target);now=DateTime.UtcNow;for(int i=0;i<=120;i++)FramePublisher.Publish(cache,Frame(45+35*Math.Sin(i*.25),55+40*Math.Cos(i*.3)),now.AddSeconds(-600+i*5),"windows");
  foreach(string theme in new[]{"dark","light"}){DashboardTheme.Apply(app.Window,theme);app.Select(target);app.Tick();app.Window.UpdateLayout();
   foreach(var chart in new[]{app.View.CpuPlot,app.View.GpuPlot}){Hover(chart,new Point(chart.ActualWidth*.6,chart.ActualHeight*.75));Check(Field<int>(chart,"hoverIndex")>=0,"detail "+chart.MetricLabel+" responds in "+theme);Check(chart.HoverForeground==app.Window.Resources["Text"]&&chart.HoverBackground==app.Window.Resources["Surface"],"hover colors use existing "+theme+" resources");}
   Shot((FrameworkElement)app.Window.Content,"detail-"+theme);Clear(app.View.GpuPlot);Clear(app.View.CpuPlot);
   app.ShowOverview();app.Tick();app.Window.UpdateLayout();Pump();var cards=Ui.Find<System.Windows.Controls.WrapPanel>(app.Window,"OverviewCards");var card=(FrameworkElement)cards.Children[0];var plots=Descendants<ResourceTrendPlot>(card).Where(p=>p.IsVisible).ToArray();Check(plots.Length==2&&plots.All(p=>p is ResourceTrendPlot),"overview CPU and GPU use the shared hover control");foreach(var chart in plots){Hover(chart,new Point(chart.ActualWidth-12,chart.ActualHeight*.7));Check(Field<int>(chart,"hoverIndex")>=0,"overview "+chart.MetricLabel+" responds near right edge");}Shot(card,"overview-"+theme);if(theme=="dark")Shot(card,"overview-dark-200",2);
   app.Window.Hide();Check(plots.All(p=>!Field<bool>(p,"hoverActive")),"hiding window clears active overview overlays");app.Window.Show();Pump();
  }
  Check(app.Monitor.Sessions.Count==1&&Object.ReferenceEquals(cache,app.Monitor.Store(target)),"hover, theme and page switches retain the original connection and cache");
 }}
}
