using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace NodePerchApp {
    internal sealed class WindowResize : Forms.IWin32Window {
        const int Left=10, Top=12, TopLeft=13, TopRight=14, BottomLeft=16;
        const int WM_NCLBUTTONDOWN=0xA1, WM_MOUSEMOVE=0x200, WM_LBUTTONUP=0x202,
            WM_CAPTURECHANGED=0x215, WM_CANCELMODE=0x1F, WM_SIZING=0x214,
            WM_ENTERSIZEMOVE=0x231, WM_EXITSIZEMOVE=0x232;
        const uint SWP_NOZORDER=0x4, SWP_NOACTIVATE=0x10, SWP_NOCOPYBITS=0x100;
        readonly Window window;
        HwndSource source;
        int edge;
        bool nativeSizing;
        Point press;
        Rectangle original;
        Size minimum, maximum;
        Outline guide;
        IntPtr Forms.IWin32Window.Handle { get { return source.Handle; } }
        public bool Active { get { return edge!=0 || nativeSizing; } }

        public WindowResize(Window window) {
            this.window=window;
            window.SourceInitialized+=(s,e)=>{
                // The tray creates the handle before Show attaches the window to the visual tree.
                source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                source.AddHook(OnMessage);
            };
            window.PreviewKeyDown+=(s,e)=>{
                if(edge!=0 && e.Key==Key.Escape){Cancel();e.Handled=true;}
            };
            window.Deactivated+=(s,e)=>Cancel();
            window.StateChanged+=(s,e)=>Cancel();
            window.IsVisibleChanged+=(s,e)=>{if(!window.IsVisible)Cancel();};
            window.Closed+=(s,e)=>Cancel();
        }

        IntPtr OnMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled) {
            switch(message) {
                case WM_NCLBUTTONDOWN:
                    int hit=wp.ToInt32();
                    if((hit==Left||hit==Top||hit==TopLeft||hit==TopRight||hit==BottomLeft)
                        && window.WindowState==WindowState.Normal)
                        handled=Begin(hwnd,hit,Coordinates(lp));
                    break;
                case WM_MOUSEMOVE:
                case WM_LBUTTONUP:
                    if(edge==0)break;
                    Point pointer=Coordinates(lp);
                    if(!ClientToScreen(hwnd,ref pointer)){Cancel();break;}
                    var target=BoundsAt(pointer);
                    if(message==WM_LBUTTONUP){
                        Commit(hwnd,target);
                    }else if(target!=original || guide.Visible){
                        guide.Preview(target);
                        Forms.Cursor.Current=edge==Left?Forms.Cursors.SizeWE:edge==Top?Forms.Cursors.SizeNS:
                            edge==TopLeft?Forms.Cursors.SizeNWSE:Forms.Cursors.SizeNESW;
                    }
                    handled=true;
                    break;
                case WM_CAPTURECHANGED:
                    if(edge!=0)Cancel();
                    break;
                case WM_CANCELMODE:
                case 0x007E: // WM_DISPLAYCHANGE
                case 0x02E0: // WM_DPICHANGED
                    Cancel();
                    break;
                case WM_SIZING: nativeSizing=true;break;
                case WM_EXITSIZEMOVE: nativeSizing=false;break;
            }
            return IntPtr.Zero;
        }

        static Point Coordinates(IntPtr value) {
            long bits=value.ToInt64();
            return new Point(unchecked((short)bits),unchecked((short)(bits>>16)));
        }

        void Commit(IntPtr hwnd,Rectangle target) {
            if(target==original){Cancel();return;}
            var preview=guide;
            bool applied=false;
            try {
                preview.Preview(target);
                // Paint at final size before moving the underlying HWND. The compositor can
                // otherwise expose the old client surface at both the old and the new origin.
                preview.ShowDashboard((FrameworkElement)window.Content);
                if(guide!=preview)return;
                SendMessage(hwnd,WM_ENTERSIZEMOVE,IntPtr.Zero,IntPtr.Zero);
                try {
                    applied=SetWindowPos(hwnd,IntPtr.Zero,target.X,target.Y,target.Width,target.Height,
                        SWP_NOZORDER|SWP_NOACTIVATE|SWP_NOCOPYBITS);
                } finally { SendMessage(hwnd,WM_EXITSIZEMOVE,IntPtr.Zero,IntPtr.Zero); }
            } finally {
                EndCapture();
                if(guide==preview){
                    if(applied)window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                        if(guide!=preview)return;
                        DwmFlush();
                        CloseGuide();
                    }));
                    else CloseGuide();
                }
            }
        }

        bool Begin(IntPtr hwnd,int hit,Point pointer) {
            NativeRect rect;
            if(edge!=0 || !GetWindowRect(hwnd,out rect))return false;
            CloseGuide();
            // Start with system tracking limits and let WPF apply the window's Min/Max dimensions.
            var limits=new MinMaxInfo {MinTrack=Forms.SystemInformation.MinWindowTrackSize,
                MaxTrack=Forms.SystemInformation.MaxWindowTrackSize};
            SendMessage(hwnd,0x24,IntPtr.Zero,ref limits);
            minimum=limits.MinTrack;maximum=limits.MaxTrack;
            original=Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
            SetCapture(hwnd);
            if(GetCapture()!=hwnd)return false;
            press=pointer;
            edge=hit;
            var brush=(System.Windows.Media.SolidColorBrush)window.FindResource("Accent");
            var ink=brush.Color;
            guide=new Outline(this,BoundsForSize(maximum.Width,maximum.Height),
                Color.FromArgb(ink.R,ink.G,ink.B),source.CompositionTarget.TransformToDevice.M11);
            return true;
        }

        Rectangle BoundsAt(Point pointer) {
            int dx=pointer.X-press.X,dy=pointer.Y-press.Y;
            int width=Math.Max(minimum.Width,Math.Min(maximum.Width,original.Width+(edge==TopRight?dx:-dx)));
            int height=Math.Max(minimum.Height,Math.Min(maximum.Height,original.Height+(edge==BottomLeft?dy:-dy)));
            return BoundsForSize(width,height);
        }

        Rectangle BoundsForSize(int width,int height) {
            if(edge==Top)width=original.Width;
            if(edge==Left)height=original.Height;
            bool left=edge==Left||edge==TopLeft||edge==BottomLeft;
            bool top=edge==Top||edge==TopLeft||edge==TopRight;
            return new Rectangle(left?original.Right-width:original.Left,top?original.Bottom-height:original.Top,width,height);
        }

        public void Cancel() {
            EndCapture();
            CloseGuide();
        }
        void EndCapture() {
            if(edge==0)return;
            edge=0;
            if(GetCapture()==source.Handle)ReleaseCapture();
        }
        void CloseGuide() {
            var previous=guide;
            guide=null;
            if(previous!=null)previous.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)] struct NativeRect {public int Left,Top,Right,Bottom;}
        [StructLayout(LayoutKind.Sequential)] struct MinMaxInfo {
            public Point Reserved,MaxSize,MaxPosition;
            public Size MinTrack,MaxTrack;
        }
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out NativeRect rect);
        [DllImport("user32")] static extern bool ClientToScreen(IntPtr h,ref Point point);
        [DllImport("user32")] static extern IntPtr SetCapture(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetCapture();
        [DllImport("user32")] static extern bool ReleaseCapture();
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr wp,ref MinMaxInfo info);
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("dwmapi")] static extern int DwmFlush();

        // A thin ring while tracking, then a full-size, click-through frame during the handoff.
        sealed class Outline : Forms.Form {
            readonly Forms.IWin32Window owner;
            readonly int thickness,radius;
            WindowFrame frame;
            Rectangle target;
            public Outline(Forms.IWin32Window owner,Rectangle canvas,Color color,double scale) {
                this.owner=owner;
                thickness=Math.Max(1,(int)Math.Round(1.5*scale));
                radius=Math.Max(thickness+1,(int)Math.Round(10*scale));
                FormBorderStyle=Forms.FormBorderStyle.None;
                StartPosition=Forms.FormStartPosition.Manual;
                AutoScaleMode=Forms.AutoScaleMode.None;
                ShowInTaskbar=false;
                BackColor=color;
                // A single desktop coordinate system for the entire drag. Moving a shaped
                // HWND after replacing its region briefly draws the new ring at the old origin.
                Bounds=canvas;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override Forms.CreateParams CreateParams {
                get {
                    var p=base.CreateParams;
                    p.ExStyle|=0x08000000|0x80|0x20; // NOACTIVATE | TOOLWINDOW | TRANSPARENT
                    return p;
                }
            }
            protected override void WndProc(ref Forms.Message msg) {
                if(msg.Msg==0x84){msg.Result=new IntPtr(-1);return;}
                base.WndProc(ref msg);
            }
            public void ShowDashboard(FrameworkElement surface) {
                WindowFrame next;
                try{next=WindowFrame.RenderResize(surface,target.Width,target.Height);}
                // If the graphics buffer is unavailable, still apply the size using the outline.
                catch(System.ComponentModel.Win32Exception){return;}
                catch(COMException){return;}
                catch(OutOfMemoryException){return;}
                if(IsDisposed){next.Dispose();return;}
                frame=next;
                using(var outer=Rounded(target,radius))Region=new Region(outer);
                Refresh();
            }
            protected override void OnPaintBackground(Forms.PaintEventArgs e) {
                if(frame==null){base.OnPaintBackground(e);return;}
                var dc=e.Graphics.GetHdc();
                try{frame.PaintAt(dc,target.X,target.Y);}
                finally{e.Graphics.ReleaseHdc(dc);}
            }
            protected override void Dispose(bool disposing) {
                if(disposing && frame!=null){frame.Dispose();frame=null;}
                base.Dispose(disposing);
            }
            public void Preview(Rectangle bounds) {
                bounds.Offset(-Left,-Top);
                if(Visible&&bounds==target)return;
                target=bounds;
                using(var outer=Rounded(target,radius)){
                    var region=new Region(outer);
                    bounds.Inflate(-thickness,-thickness);
                    using(var inner=Rounded(bounds,radius-thickness))region.Exclude(inner);
                    Region=region;
                }
                if(!Visible)Show(owner);
            }
            static GraphicsPath Rounded(Rectangle box,int radius) {
                int d=Math.Min(2*radius,Math.Min(box.Width,box.Height));
                var path=new GraphicsPath();
                path.AddArc(box.Left,box.Top,d,d,180,90);
                path.AddArc(box.Right-d,box.Top,d,d,270,90);
                path.AddArc(box.Right-d,box.Bottom-d,d,d,0,90);
                path.AddArc(box.Left,box.Bottom-d,d,d,90,90);
                path.CloseFigure();
                return path;
            }
        }
    }
}
