using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Neon {
    // Store logical pixels relative to the monitor's work area, including on monitors left of the primary.
    sealed class WindowPlacement {
        public string Display { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Maximized { get; set; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);

        internal static int ScreenDpi(Screen screen) {
            var area=screen.Bounds;
            var center=new Point(area.Left+area.Width/2,area.Top+area.Height/2);
            uint x,y;
            try { if(GetDpiForMonitor(MonitorFromPoint(center,2),0,out x,out y)==0 && x>0) return (int)x; }
            catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(g.DpiX);
        }
        internal static int Pixels(int logical,int dpi) { return (int)Math.Round(logical*(double)dpi/96); }
        static int Logical(int pixels,int dpi) { return (int)Math.Round(pixels*96.0/dpi); }
        internal static Size Minimum(int dpi) { return new Size(Pixels(300,dpi),Pixels(190,dpi)); }
        internal static WindowPlacement Capture(Rectangle rect,bool maximized) {
            var screen=Screen.FromRectangle(rect);
            var work=screen.WorkingArea;
            int dpi=ScreenDpi(screen);
            return new WindowPlacement {Display=screen.DeviceName,X=Logical(rect.Left-work.Left,dpi),
                Y=Logical(rect.Top-work.Top,dpi),Width=Logical(rect.Width,dpi),Height=Logical(rect.Height,dpi),Maximized=maximized};
        }
        internal static Rectangle Restore(WindowPlacement saved,Screen screen,int dpi) {
            var area=screen.WorkingArea;
            bool valid=saved!=null && saved.Width>0 && saved.Height>0;
            int width=Math.Min(area.Width,Pixels(Math.Max(300,Math.Min(valid?saved.Width:740,32000)),dpi));
            int height=Math.Min(area.Height,Pixels(Math.Max(190,Math.Min(valid?saved.Height:480,32000)),dpi));
            bool same=valid && saved.Display==screen.DeviceName;
            int x=same?Pixels(Math.Max(-32000,Math.Min(32000,saved.X)),dpi):(area.Width-width)/2;
            int y=same?Pixels(Math.Max(-32000,Math.Min(32000,saved.Y)),dpi):(area.Height-height)/2;
            return new Rectangle(area.Left+Math.Max(0,Math.Min(area.Width-width,x)),
                area.Top+Math.Max(0,Math.Min(area.Height-height,y)),width,height);
        }
    }
}
