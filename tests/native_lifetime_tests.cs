using System;using System.IO;using System.Reflection;using System.Windows;using System.Windows.Threading;using NodePerchApp;
class NativeLifetimeTests {
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr handle,int attribute,out int value,int size);
    [STAThread]static int Main(string[] args){DashboardController app=null;Exception failure=null;int stage=0,checks=0;try{
        var transport=new FixtureTransport();string settings=Path.Combine(args[1],"lifetime-"+Guid.NewGuid()+".json");HostSettings.Save(new DashboardSettings{Targets=new[]{new HostTarget{Id="ssh:lifetime",Kind="ssh",Alias="lifetime",Name="生命周期测试"}}},settings);
        app=new DashboardController(args[0],settings,5,null,transport,"Local\\LifetimeTest_"+Guid.NewGuid());app.Window.Title="NodePerch lifecycle test";
        var hidden=new System.Diagnostics.Stopwatch();long hiddenSequence=0;int hiddenRenders=0;
        var drive=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};drive.Tick+=(s,e)=>{try{
            var lifetime=(DashboardLifetime)typeof(DashboardController).GetField("lifetime",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(app);
            var tray=(ResourceDashboardTray)typeof(DashboardLifetime).GetField("tray",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(lifetime);
            if(stage==0){if(transport.Starts==0)return;if(tray.Menu.Items.Count!=2||tray.Menu.Items[0].Text!="打开看板"||tray.Menu.Items[1].Text!="退出")throw new Exception("tray menu changed");checks++;
                var menu=tray.Menu;
                menu.Show(new System.Drawing.Point(100,100));
                if(menu.Region==null){
                    int corners;
                    if(DwmGetWindowAttribute(menu.Handle,33,out corners,sizeof(int))!=0||corners!=2)
                        throw new Exception("missing system menu corners");
                }else if(menu.Region.IsVisible(0,0)||menu.Region.IsVisible(menu.Width-1,0)||
                         menu.Region.IsVisible(0,menu.Height-1)||menu.Region.IsVisible(menu.Width-1,menu.Height-1)||
                         !menu.Region.IsVisible(menu.Width/2,menu.Height/2))throw new Exception("rounded menu outline");
                string captures=Path.Combine(args[1],"tray-"+Guid.NewGuid());Directory.CreateDirectory(captures);
                for(int item=0;item<menu.Items.Count;item++){
                    menu.Items[item].Select();
                    using(var bmp=new System.Drawing.Bitmap(menu.Width,menu.Height)){
                        menu.DrawToBitmap(bmp,menu.ClientRectangle);bmp.Save(Path.Combine(captures,"item-"+item+".png"));
                    }
                }
                Console.WriteLine("Tray captures: "+captures);
                menu.Close();checks++;app.Select(app.Targets[0]);if(app.View.Frame==null)return;Ui.Find<System.Windows.Controls.Button>(app.Window,"CloseWindow").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));stage++;}
            else if(stage==1){if(app.Window.IsVisible||!tray.IconVisible||transport.Active!=1)throw new Exception("close did not preserve tray and sampling");checks++;
                if(app.View.Cpu.Rows.Count!=3||app.View.CpuPlot.SampleCount==0)throw new Exception("short hide released detail data");checks++;
                tray.Menu.Items[0].PerformClick();stage++;}
            else if(stage==2){if(!app.Window.IsVisible)throw new Exception("tray open failed");checks++;Ui.Find<System.Windows.Controls.Button>(app.Window,"MinimizeWindow").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));stage++;}
            else if(stage==3){if(app.RefreshAllowed||!app.Window.IsVisible)throw new Exception("minimize behavior changed");checks++;tray.Menu.Items[0].PerformClick();stage++;}
            else if(stage==4){
                if(app.Window.WindowState==WindowState.Minimized)throw new Exception("restore did not restore window state");checks++;
                app.View.Sort("Cpu","MemoryMiB");app.Window.Close();hidden.Start();
                hiddenSequence=app.Monitor.Store(app.ActiveTarget).Read(false,DateTime.UtcNow).Sequence;hiddenRenders=app.RenderCount;stage++;
            }
            else if(stage==5){
                if(hidden.Elapsed.TotalSeconds<65)return;
                if(app.View.Frame==null||app.View.Cpu.Rows.Count!=3||app.View.Gpu.Rows.Count!=2||app.View.CpuPlot.SampleCount==0)throw new Exception("long tray stay discarded detail data");checks++;
                var snap=app.Monitor.Store(app.ActiveTarget).Read(true,DateTime.UtcNow);
                if(snap.Sequence<=hiddenSequence||snap.Samples.Length<2||app.RenderCount!=hiddenRenders||transport.Starts!=1)throw new Exception("background sampling or hidden rendering");checks++;
                tray.Menu.Items[0].PerformClick();stage++;
            }
            else{
                if(!app.Window.IsVisible||app.IsOverview||app.View.Cpu.Rows.Count!=3||app.View.Gpu.Rows.Count!=2||app.View.CpuPlot.SampleCount<2||!app.View.Cpu.DefaultView.Sort.Contains("MemoryMiB"))throw new Exception("detail restore lost data or preferences");
                checks++;drive.Stop();tray.Menu.Items[1].PerformClick();
            }
        }catch(Exception ex){failure=ex;drive.Stop();app.Exit();}};drive.Start();app.Run();if(failure!=null)throw failure;if(transport.Active!=0||transport.Stops!=transport.Starts)throw new Exception("tray exit leaked worker");checks++;Console.WriteLine("PASS: "+checks+" native tray menu/lifetime checks");return 0;
    }catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{if(app!=null)app.Dispose();}}
}
