using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Neon {
    sealed class Dock {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int left,top,right,bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Data {
            public int size; public IntPtr hwnd; public uint callback,edge; public Rect rect; public IntPtr param;
        }
        [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message,ref Data data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        static bool hasWindowDpi=true;
        internal static uint WindowDpi(Control window) {
            if(hasWindowDpi) {
                try { uint dpi=GetDpiForWindow(window.Handle); if(dpi!=0) return dpi; }
                catch(EntryPointNotFoundException) { hasWindowDpi=false; }
            }
            using(var graphics=window.CreateGraphics()) return (uint)Math.Max(96,Math.Round(graphics.DpiX));
        }
        public readonly int Message=(int)RegisterWindowMessage("NeonTelemetryBar_Position");
        public readonly int TaskbarCreated=(int)RegisterWindowMessage("TaskbarCreated");
        readonly Form form;
        bool registered, repositioning;
        Rectangle lastProposed;
        public Dock(Form form) { this.form=form; }
        Data GetData() { return new Data{size=Marshal.SizeOf(typeof(Data)),hwnd=form.Handle,callback=(uint)Message,edge=1}; }
        public void Unregister() {
            if(!registered) return;
            registered=false;
            var d=GetData(); SHAppBarMessage(1,ref d); lastProposed=Rectangle.Empty;
        }
        public void ShellRestarted() { registered=false; lastProposed=Rectangle.Empty; }
        public void Set(Screen screen,int height,bool reserve) {
            if(repositioning) return;
            repositioning=true;
            try {
                if(!reserve) Unregister();
                var d=GetData();
                if(reserve && !registered) { registered=SHAppBarMessage(0,ref d)!=UIntPtr.Zero; lastProposed=Rectangle.Empty; }
                var r=screen.Bounds;
                d.rect=new Rect{left=r.Left,top=r.Top,right=r.Right,bottom=r.Top+height};
                if(registered) {
                    SHAppBarMessage(2,ref d); d.rect.bottom=d.rect.top+height;
                    var request=Rectangle.FromLTRB(d.rect.left,d.rect.top,d.rect.right,d.rect.bottom);
                    if(request!=lastProposed || form.Bounds!=request) { SHAppBarMessage(3,ref d); lastProposed=request; }
                }
                var rect=Rectangle.FromLTRB(d.rect.left,d.rect.top,d.rect.right,d.rect.bottom);
                if(form.Bounds!=rect) form.Bounds=rect;
            } finally { repositioning=false; }
        }
        public void Notify(uint message) { if(registered) { var d=GetData(); SHAppBarMessage(message,ref d); } }
    }
}
