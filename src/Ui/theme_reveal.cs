using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace NodePerchApp {
    internal sealed class ThemeReveal {
        readonly Grid surface;
        readonly Button origin;
        readonly Window window;
        readonly DispatcherTimer timer;
        readonly Stopwatch watch=new Stopwatch(),pressAge=new Stopwatch();
        RevealLayer layer;
        WindowFrame pressedFrame;
        DispatcherOperation prepare;
        Point center;
        double radius,distance,deviceScale;
        public bool Active {get{return layer!=null;}}

        public ThemeReveal(Window window){
            this.window=window;
            surface=Ui.Find<Grid>(window,"WindowSurface");
            origin=Ui.Find<Button>(window,"ThemeToggle");
            timer=new DispatcherTimer(DispatcherPriority.Render,window.Dispatcher){Interval=TimeSpan.FromMilliseconds(15)};
            timer.Tick+=(s,e)=>Advance();
            origin.PreviewMouseLeftButtonDown+=(s,e)=>{
                DropPress();
                if(!SystemParameters.ClientAreaAnimation||Active)return;
                prepare=origin.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                    prepare=null;
                    if(Mouse.LeftButton!=MouseButtonState.Pressed||!origin.IsMouseOver||!surface.IsVisible||Active)return;
                    try{pressedFrame=WindowFrame.Capture(window,surface,null);pressAge.Restart();}
                    catch(Win32Exception){DropPress();}
                }));
            };
            origin.LostMouseCapture+=(s,e)=>{
                if(prepare!=null||pressedFrame!=null)
                    origin.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(DropPress));
            };
            surface.SizeChanged+=(s,e)=>Clear();
            window.IsVisibleChanged+=(s,e)=>{if(!window.IsVisible)Clear();};
            window.StateChanged+=(s,e)=>Clear();
        }
        public void Change(Action apply){
            var source=PresentationSource.FromVisual(window) as HwndSource;
            if(source==null||!window.IsVisible||window.WindowState==WindowState.Minimized||
                !SystemParameters.ClientAreaAnimation||surface.ActualWidth<1||surface.ActualHeight<1){
                Clear();apply();return;
            }
            WindowFrame frame=null;
            try{
                if(pressedFrame!=null&&pressAge.ElapsedMilliseconds<350){frame=pressedFrame;pressedFrame=null;}
                else frame=WindowFrame.Capture(window,surface,layer);
                Clear();
                var transform=source.CompositionTarget.TransformToDevice;
                deviceScale=transform.M11;
                center=origin.TranslatePoint(new Point(origin.ActualWidth/2,origin.ActualHeight/2),source.RootVisual as UIElement);
                var pixelCenter=transform.Transform(center);
                double dx=Math.Max(pixelCenter.X,frame.Width-pixelCenter.X),dy=Math.Max(pixelCenter.Y,frame.Height-pixelCenter.Y);
                distance=(Math.Sqrt(dx*dx+dy*dy)+2)/deviceScale;
                layer=new RevealLayer(source.Handle,frame,pixelCenter);
                frame=null; // Owned by the child until the reveal completes.
                radius=0;
            }catch(Win32Exception){Clear();}
            finally{if(frame!=null)frame.Dispose();}
            try{apply();}catch{Clear();throw;}
            if(layer!=null)timer.Start();
        }
        void Advance(){
            var source=PresentationSource.FromVisual(window);
            if(source==null||source.CompositionTarget.TransformToDevice.M11!=deviceScale){Clear();return;}
            if(!watch.IsRunning)watch.Start();
            double t=watch.Elapsed.TotalMilliseconds/620;
            if(t>=1){Clear();return;}
            radius=distance*(1-(1-t)*(1-t)*(1+.75*t));
            if(!layer.Reveal(radius*deviceScale))Clear();
        }
        void DropPress(){
            if(prepare!=null){prepare.Abort();prepare=null;}
            if(pressedFrame!=null){pressedFrame.Dispose();pressedFrame=null;}
            pressAge.Reset();
        }
        public void Clear(){
            DropPress();timer.Stop();watch.Reset();
            if(layer!=null){layer.DestroyHandle();layer=null;}
        }
    }

    // All coordinates in the temporary DC and child window are physical client pixels.
    // Capture this HWND only, so covering windows and desktop contents are never sampled.
    internal sealed class WindowFrame : IDisposable {
        public readonly int Width,Height;
        IntPtr dc,bitmap,original,pixels;
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfo {
            public uint size;public int width,height;public ushort planes,bits;
            public uint compression,bytes;public int xppm,yppm;public uint colors,important;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ClientRect {public int left,top,right,bottom;}
        [DllImport("user32")] static extern bool GetClientRect(IntPtr window,out ClientRect rect);
        [DllImport("user32")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr pixels,IntPtr section,uint offset);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc,int x,int y);
        [DllImport("gdi32")] internal static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern bool BitBlt(IntPtr dc,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint rop);
        [DllImport("gdi32")] static extern int SelectClipRgn(IntPtr dc,IntPtr region);
        [DllImport("user32")] static extern int GetWindowRgn(IntPtr window,IntPtr region);

        WindowFrame(int width,int height){
            Width=width;Height=height;
            var info=new BitmapInfo{size=40,width=width,height=-height,planes=1,bits=32};
            try{
                dc=CreateCompatibleDC(IntPtr.Zero);
                bitmap=CreateDIBSection(dc,ref info,0,out pixels,IntPtr.Zero,0);
                if(dc==IntPtr.Zero||bitmap==IntPtr.Zero)throw new Win32Exception();
                original=SelectObject(dc,bitmap);
                if(original==IntPtr.Zero||original==new IntPtr(-1))throw new Win32Exception();
            }catch{Dispose();throw;}
        }
        public static WindowFrame Capture(Window window,FrameworkElement surface,RevealLayer layer){
            var source=(HwndSource)PresentationSource.FromVisual(window);
            ClientRect bounds;
            if(!GetClientRect(source.Handle,out bounds)||bounds.right<1||bounds.bottom<1)throw new Win32Exception();
            var frame=new WindowFrame(bounds.right,bounds.bottom);
            try{
                // Some graphics drivers return a blank client for PrintWindow.
                if(!PrintWindow(source.Handle,frame.dc,3)||!frame.HasContent())
                    frame.Draw(surface);
                if(layer!=null){
                    // WM_PRINT may omit native children. Restore the currently visible
                    // part of the outgoing frame on reversal, without another resize.
                    var region=RevealLayer.CreateRectRgn(0,0,0,0);
                    try{
                        if(GetWindowRgn(layer.Handle,region)>0)SelectClipRgn(frame.dc,region);
                        layer.Frame.Paint(frame.dc,0,0,frame.Width,frame.Height);
                        SelectClipRgn(frame.dc,IntPtr.Zero);
                    }finally{DeleteObject(region);}
                }
                return frame;
            }catch{frame.Dispose();throw;}
        }
        // Render the dashboard at its destination size without changing the HWND or presenting
        // the temporary layout on screen. The caller commits the real size after this returns.
        public static WindowFrame RenderResize(FrameworkElement surface,int width,int height){
            var dpi=VisualTreeHelper.GetDpi(surface);
            var target=new Size(width/dpi.DpiScaleX,height/dpi.DpiScaleY);
            var previous=surface.RenderSize;
            var frame=new WindowFrame(width,height);
            try{
                try{
                    surface.Measure(target);
                    surface.Arrange(new Rect(target));
                    frame.Draw(surface);
                }finally{
                    surface.Measure(previous);
                    surface.Arrange(new Rect(previous));
                }
                return frame;
            }catch{frame.Dispose();throw;}
        }
        void Draw(FrameworkElement surface){
            var dpi=VisualTreeHelper.GetDpi(surface);
            var image=new RenderTargetBitmap(Width,Height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
            image.Render(surface);
            int stride=checked(Width*4);
            image.CopyPixels(Int32Rect.Empty,pixels,checked(stride*Height),stride);
        }
        bool HasContent(){
            uint first=GetPixel(dc,Width/16,Height/2);
            return GetPixel(dc,Width/2,Height/2)!=first||GetPixel(dc,Width*3/4,Height/8)!=first;
        }
        public void Paint(IntPtr destination,int x,int y,int width,int height){
            BitBlt(destination,x,y,width,height,dc,x,y,0x00CC0020);
        }
        public void PaintAt(IntPtr destination,int x,int y){
            BitBlt(destination,x,y,Width,Height,dc,0,0,0x00CC0020);
        }
        public void Dispose(){
            if(original!=IntPtr.Zero&&original!=new IntPtr(-1))SelectObject(dc,original);
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            if(dc!=IntPtr.Zero)DeleteDC(dc);
            dc=bitmap=original=pixels=IntPtr.Zero;
        }
    }

    internal sealed class RevealLayer : Forms.NativeWindow {
        public readonly WindowFrame Frame;
        readonly Point center;
        [StructLayout(LayoutKind.Sequential)]
        struct PaintInfo {
            public IntPtr dc;public int erase,left,top,right,bottom,restore,update;
            [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)]public byte[] reserved;
        }
        [DllImport("user32")] static extern IntPtr BeginPaint(IntPtr window,out PaintInfo paint);
        [DllImport("user32")] static extern bool EndPaint(IntPtr window,ref PaintInfo paint);
        [DllImport("user32")] static extern bool UpdateWindow(IntPtr window);
        [DllImport("user32")] static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
        [DllImport("gdi32")] internal static extern IntPtr CreateRectRgn(int x,int y,int right,int bottom);
        [DllImport("gdi32")] static extern IntPtr CreateEllipticRgn(int x,int y,int right,int bottom);
        [DllImport("gdi32")] static extern int CombineRgn(IntPtr dest,IntPtr a,IntPtr b,int mode);
        public RevealLayer(IntPtr parent,WindowFrame frame,Point center){
            Frame=frame;this.center=center;
            CreateHandle(new Forms.CreateParams{Parent=parent,Width=frame.Width,Height=frame.Height,
                Style=0x50000000,ExStyle=0x08000004});
            UpdateWindow(Handle);
        }
        public bool Reveal(double radius){
            var outer=CreateRectRgn(0,0,Frame.Width,Frame.Height);
            var hole=CreateEllipticRgn((int)Math.Floor(center.X-radius),(int)Math.Floor(center.Y-radius),
                (int)Math.Ceiling(center.X+radius),(int)Math.Ceiling(center.Y+radius));
            try{
                if(outer==IntPtr.Zero||hole==IntPtr.Zero||CombineRgn(outer,outer,hole,4)==0)return false;
                if(SetWindowRgn(Handle,outer,true)==0)return false;
                outer=IntPtr.Zero; // Windows owns the region after a successful SetWindowRgn.
                return true;
            }finally{if(outer!=IntPtr.Zero)WindowFrame.DeleteObject(outer);if(hole!=IntPtr.Zero)WindowFrame.DeleteObject(hole);}
        }
        protected override void WndProc(ref Forms.Message m){
            switch(m.Msg){
                case 0x84:m.Result=new IntPtr(-1);return; // Pass hit tests to the dashboard underneath.
                case 0x14:m.Result=new IntPtr(1);return;
                case 0x0f:
                    PaintInfo paint;
                    var dc=BeginPaint(m.HWnd,out paint);
                    try{if(dc!=IntPtr.Zero)Frame.Paint(dc,paint.left,paint.top,paint.right-paint.left,paint.bottom-paint.top);}
                    finally{EndPaint(m.HWnd,ref paint);}
                    return;
                default:base.WndProc(ref m);return;
            }
        }
        public override void DestroyHandle(){try{base.DestroyHandle();}finally{Frame.Dispose();}}
    }

    public static class RoundedClip {
        public static readonly DependencyProperty RadiusProperty=DependencyProperty.RegisterAttached("Radius",
            typeof(double),typeof(RoundedClip),new PropertyMetadata(0d,OnRadius));
        public static double GetRadius(DependencyObject element){return (double)element.GetValue(RadiusProperty);}
        public static void SetRadius(DependencyObject element,double value){element.SetValue(RadiusProperty,value);}
        static void OnRadius(DependencyObject d,DependencyPropertyChangedEventArgs e){
            var element=(FrameworkElement)d;
            element.SizeChanged-=Resize;
            if((double)e.NewValue<=0){element.Clip=null;return;}
            element.SizeChanged+=Resize;
            Update(element);
        }
        static void Resize(object sender,SizeChangedEventArgs e){Update((FrameworkElement)sender);}
        static void Update(FrameworkElement element){
            double r=GetRadius(element);
            var clip=new RectangleGeometry(new Rect(element.RenderSize),r,r);
            clip.Freeze();
            element.Clip=clip;
        }
    }
}
