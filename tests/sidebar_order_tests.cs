using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NodePerchApp;

internal static class SidebarOrderTests {
    sealed class Idle : IResourceTransport {
        public void Run(HostTarget t,int interval,ConnectionControl c,Action<object> frame,Action<string,string> status,string known){
            while(!c.Stop)System.Threading.Thread.Sleep(20);
        }
    }
    [StructLayout(LayoutKind.Sequential)]struct Pixel{public int X,Y;}
    [DllImport("user32.dll")]static extern bool GetCursorPos(out Pixel p);
    [DllImport("user32.dll")]static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Pixel p);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")]static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    [DllImport("user32.dll")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    static bool holding;
    static Window w;
    static ListBox list;
    static void Pump(int ms){
        var loop=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();loop.Continue=false;};timer.Start();Dispatcher.PushFrame(loop);
        w.UpdateLayout();
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static ListBoxItem Row(HostTarget t){return (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(t);}
    static Point Center(HostTarget t){var r=Row(t);return r.TranslatePoint(new Point(r.ActualWidth/2,r.ActualHeight/2),w);}
    static void MouseAt(int msg,Point p,int flags){
        var pixel=w.PointToScreen(p);
        var at=new Pixel{X=(int)pixel.X,Y=(int)pixel.Y};
        if(GetAncestor(WindowFromPoint(at),2)!=new WindowInteropHelper(w).Handle)throw new Exception("Test window is not under the pointer target");
        SetCursorPos(at.X,at.Y);
        if(msg==0x201||msg==0x202){holding=msg==0x201;mouse_event(holding?2u:4u,0,0,0,UIntPtr.Zero);}
        Pump(16);
    }
    static void Click(Point p){MouseAt(0x200,p,0);MouseAt(0x201,p,1);MouseAt(0x202,p,0);Pump(350);}
    static void ClickHostCommand(HostTarget target,string title){
        MouseAt(0x200,Center(target),0);
        mouse_event(8,0,0,0,UIntPtr.Zero);
        try{Pump(80);}finally{mouse_event(16,0,0,0,UIntPtr.Zero);}
        Pump(120);
        var menu=PresentationSource.CurrentSources.OfType<HwndSource>().Select(source=>Find<ContextMenu>(source.RootVisual))
            .SingleOrDefault(m=>m!=null&&m.IsOpen);
        Check(menu!=null,"right-click opens the native host context menu for "+title);
        ClickMenuCommand(menu,title);
        Check(Ui.Find<Border>(w,"EntryFormPlate").IsVisible&&Ui.Find<TextBlock>(w,"EntryTitle").Text==title&&
              Ui.Find<Grid>(w,"DashboardPage").IsVisible&&w.OwnedWindows.Count==0,
              "real click opens the in-window form for "+title);
    }
    static void ClickMenuCommand(ContextMenu menu,string title){
        var item=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,title));
        var point=item.PointToScreen(new Point(item.ActualWidth/2,item.ActualHeight/2));
        var pixel=new Pixel{X=(int)point.X,Y=(int)point.Y};
        Check(GetAncestor(WindowFromPoint(pixel),2)==((HwndSource)PresentationSource.FromVisual(menu)).Handle,
              "the menu command is under the pointer for "+title);
        SetCursorPos(pixel.X,pixel.Y);Pump(65);
        holding=true;mouse_event(2,0,0,0,UIntPtr.Zero);Pump(25);
        mouse_event(4,0,0,0,UIntPtr.Zero);holding=false;Pump(380);
    }
    static T Find<T>(DependencyObject root) where T:DependencyObject {
        if(root==null)return null;
        if(root is T)return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=Find<T>(VisualTreeHelper.GetChild(root,i));
            if(child!=null)return child;
        }
        return null;
    }
    static void CheckScrollBar(){
        var viewer=Find<ScrollViewer>(list);
        var bar=(SidebarScrollBar)viewer.Template.FindName("PART_VerticalScrollBar",viewer);
        var track=(Track)bar.Template.FindName("PART_Track",bar);
        var face=Find<Border>(track.Thumb);
        var rail=Ui.Find<Border>(w,"SidebarSurface");
        double gap=rail.ActualWidth-face.TranslatePoint(new Point(face.ActualWidth,0),rail).X;
        Check(bar.IsVisible&&Math.Abs(bar.ActualWidth-12)<1&&Math.Abs(face.ActualWidth-4)<1&&
              Math.Abs(face.ActualHeight-76)<1&&Math.Abs(gap-3)<1,
            "short four-DIP thumb sits close to the right edge with a wider hit area");
        var away=list.TranslatePoint(new Point(list.ActualWidth+12,40),w);
        var near=bar.TranslatePoint(new Point(1,20),w);
        MouseAt(0x200,away,0);Pump(420);
        Check(bar.Opacity==0,"scrollbar rests fully hidden");
        MouseAt(0x200,near,0);
        if(SystemParameters.ClientAreaAnimation)
            Check(bar.Opacity<1,"approaching the thumb starts a fade instead of showing it immediately");
        Pump(205);Check(bar.Opacity==1,"hovering the surrounding hit area reveals the thumb (opacity="+bar.Opacity+", hover="+bar.IsMouseOver+")");
        MouseAt(0x200,away,0);Pump(55);
        if(SystemParameters.ClientAreaAnimation)
            Check(bar.Opacity>0&&bar.Opacity<1,"moving away produces a visible intermediate fade");
        double partial=bar.Opacity;
        MouseAt(0x200,near,0);
        if(SystemParameters.ClientAreaAnimation)
            Check(bar.Opacity>=partial-.08&&bar.Opacity<1,"re-entering continues from the visible opacity");
        Pump(205);Check(bar.Opacity==1,"reversed fade reaches full visibility");
        var thumb=track.Thumb.TranslatePoint(new Point(track.Thumb.ActualWidth/2,track.Thumb.ActualHeight/2),w);
        var lower=Point.Add(thumb,new Vector(0,55));
        Grab(thumb,lower);Pump(100);
        Check(track.Thumb.IsMouseCaptured&&viewer.VerticalOffset>55&&bar.Opacity==1,"visible thumb drags the list");
        var bottom=track.TranslatePoint(new Point(track.ActualWidth/2,track.ActualHeight-2),w);
        MouseAt(0x200,bottom,1);Pump(120);
        Check(Math.Abs(viewer.VerticalOffset-viewer.ScrollableHeight)<1,"short thumb reaches the last row");
        var top=track.TranslatePoint(new Point(track.ActualWidth/2,2),w);
        MouseAt(0x200,top,1);Pump(120);
        Check(viewer.VerticalOffset==0,"short thumb reaches the first row");
        MouseAt(0x202,top,0);
        MouseAt(0x200,away,0);Pump(1080);
        Check(viewer.VerticalOffset==0&&bar.Opacity==0,"returning to the top settles and hides the thumb");
        var wheel=list.TranslatePoint(new Point(25,42),w);
        MouseAt(0x200,wheel,0);
        mouse_event(0x0800,0,0,unchecked((uint)-120),UIntPtr.Zero);
        Pump(220);Check(viewer.VerticalOffset>0&&bar.Opacity==1,"wheel scrolling reveals the thumb away from its hit area");
        Pump(500);
        if(SystemParameters.ClientAreaAnimation)
            Check(bar.Opacity>0&&bar.Opacity<1,"scrolling keeps the thumb briefly visible before fading out");
        Pump(410);Check(bar.Opacity==0,"scrollbar fades fully after the list stops moving");
        viewer.ScrollToTop();Pump(160);
    }
    static void Grab(Point p,Point q){MouseAt(0x200,p,0);MouseAt(0x201,p,1);MouseAt(0x200,q,1);}
    static void Drop(Point p){MouseAt(0x202,p,0);Pump(950);}
    static void Escape(){
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
    }
    [STAThread] public static int Main(string[] args){
        Pixel original;GetCursorPos(out original);
        try{
            var folder=Directory.CreateDirectory(args[1]).FullName;
            var settings=Path.Combine(folder,Guid.NewGuid()+".json");
            HostSettings.Save(new DashboardSettings{Targets=Enumerable.Range(1,22).Select(i=>new HostTarget{Kind="ssh",Alias="fixture-"+i,Id="ssh:fixture-"+i,Name="主机 "+i}).ToArray()},settings);
            using(var app=new DashboardController(args[0],settings,5,null,new Idle(),"Local\\Order_"+Guid.NewGuid())){
                w=app.Window;w.Topmost=true;w.Show();w.Activate();w.Width=1000;w.Height=720;list=Ui.Find<ListBox>(w,"HostList");Pump(160);
                CheckScrollBar();
                var a=app.Targets[0];var b=app.Targets[1];var c=app.Targets[2];
                Click(Center(a));Check(app.ActiveTarget==a&&!app.IsOverview,"ordinary host click opens the matching detail");
                var store=app.Monitor.Store(a);
                var p=Center(b);var above=Center(a);var below=Center(c);
                Grab(p,above);
                Check(list.IsMouseCaptured&&SidebarOrder.GetLifted(Row(b)),"six-DIP drag threshold captures the list and lifts the correct row");
                Pump(120);Check(Center(a).Y>above.Y,"neighbour yields while the held row is over its slot");
                MouseAt(0x200,below,1);Drop(below);
                Check(app.Targets[1]==c&&app.Targets[2]==b&&list.SelectedItem==a&&app.ActiveTarget==a,"reversal commits the last slot and preserves the active detail");
                Check(app.Monitor.Store(a)==store&&HostSettings.Read(settings).Targets[2].Id==b.Id,"sampling cache survives and the order is saved");
                app.ShowOverview();Pump(350);
                var cards=Ui.Find<WrapPanel>(w,"OverviewCards");
                Check(Ui.Find<TextBlock>((Button)cards.Children[1],"HostName").Text==c.Name,"overview cards follow the committed order");
                Ui.Find<Button>(w,"ToggleSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(380);
                p=Center(b);above=Center(a);Grab(p,above);Escape();Drop(above);
                Check(app.IsOverview&&app.Targets[2]==b&&!list.IsMouseCaptured,"Escape cancels a compact drag without opening a detail");
                p=Center(b);above=Center(a);Grab(p,above);Drop(above);
                Check(app.Targets[0]==b&&app.IsOverview,"compact drag commits without leaving overview");
                Row(b).Focus();Pump(80);
                Check(GetForegroundWindow()==new WindowInteropHelper(w).Handle,"isolated test window owns keyboard focus");
                keybd_event(0x12,0,0,UIntPtr.Zero);
                try{keybd_event(0x28,0,1,UIntPtr.Zero);Pump(30);}
                finally{keybd_event(0x28,0,3,UIntPtr.Zero);keybd_event(0x12,0,2,UIntPtr.Zero);}
                Pump(100);Check(app.Targets[1]==b,"Alt+Down moves the focused host one slot");
                var savedOrder=app.Targets.ToArray();
                using(var locked=File.Open(settings,FileMode.Open,FileAccess.Read,FileShare.None)){
                    var from=Center(b);var to=Center(c);Grab(from,to);Drop(to);
                    Check(app.Targets.SequenceEqual(savedOrder),"saving failure returns all rows to their original order");
                }
                var edge=list.TranslatePoint(new Point(list.ActualWidth/2,list.ActualHeight-2),w);
                Grab(Center(b),edge);Pump(1500);Drop(edge);
                Check(app.Targets.IndexOf(b)>8,"holding at the viewport edge reorders beyond the original visible rows");
                Check(HostSettings.Read(settings).Targets.Select(t=>t.Id).SequenceEqual(app.Targets.Select(t=>t.Id)),"long list order survives a fresh read");
                var footer=Ui.Find<ListBoxItem>(w,"AddTargetRow");var add=Ui.Find<Button>(w,"AddTargetButton");
                list.ScrollIntoView(footer);Pump(150);
                var addCenter=add.TranslatePoint(new Point(add.ActualWidth/2,add.ActualHeight/2),w);
                var finalOrder=app.Targets.ToArray();var selected=list.SelectedItem;
                Click(addCenter);
                Check(Ui.Find<Button>(w,"EntryManual").IsVisible&&app.Targets.SequenceEqual(finalOrder)&&list.SelectedItem==selected,
                    "last-row add click opens choices without selecting or reordering a host");
                Click(addCenter);
                list.ScrollIntoView(a);Pump(150);
                ClickHostCommand(a,"编辑连接");
                var entryEditor=Ui.Find<ContentControl>(w,"EntryEditor");
                var connection=(FrameworkElement)entryEditor.Content;
                var connect=Ui.Find<Button>(connection,"ConnectTargetButton");
                Ui.Find<TextBox>(connection,"PortInput").Text="0";
                Click(connect.TranslatePoint(new Point(connect.ActualWidth/2,connect.ActualHeight/2),w));
                Check(connection.IsVisible&&Ui.Find<TextBlock>(connection,"DialogError").IsVisible&&a.Port!=0,
                      "the connect icon validates invalid fields without saving the draft");
                ClickHostCommand(a,"名称与图标");
                var form=(FrameworkElement)entryEditor.Content;
                var name=Ui.Find<TextBox>(form,"DisplayNameInput");
                Check(name.IsKeyboardFocused&&name.SelectionLength==name.Text.Length,"the appearance form is ready for typing after the menu closes");
                name.Text="未保存";
                keybd_event(0x1B,0,0,UIntPtr.Zero);keybd_event(0x1B,0,2,UIntPtr.Zero);Pump(250);
                Check(!form.IsVisible&&a.Name!="未保存","Escape dismisses the appearance form and discards the draft");
                app.Exit();
            }
            using(var app=new DashboardController(args[0],settings,5,null,new Idle(),"Local\\Order_"+Guid.NewGuid())){
                Check(app.Targets[0].Alias=="fixture-1"&&app.Targets.IndexOf(app.Targets.Single(t=>t.Alias=="fixture-2"))>8,"fresh controller restores the saved host order");
                app.Exit();
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{if(holding)mouse_event(4,0,0,0,UIntPtr.Zero);SetCursorPos(original.X,original.Y);}
    }
}
