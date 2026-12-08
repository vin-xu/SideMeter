using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Neon {
    sealed class Dock {
        const uint ABM_NEW=0, ABM_REMOVE=1, ABM_QUERYPOS=2, ABM_SETPOS=3;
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
        bool? registered; // Unknown for a new HWND or after a TaskbarCreated notification.
        bool repositioning;
        Rectangle lastProposed;
        public Dock(Form form) { this.form=form; }
        Data GetData() { return new Data{size=Marshal.SizeOf(typeof(Data)),hwnd=form.Handle,callback=(uint)Message,edge=1}; }
        public void InvalidateRegistration() { registered=null; lastProposed=Rectangle.Empty; }
        public void Unregister() {
            registered=false;
            lastProposed=Rectangle.Empty;
            if(form.IsHandleCreated) { var d=GetData(); SHAppBarMessage(ABM_REMOVE,ref d); }
        }
        public void Set(Screen screen,int height,bool reserve) {
            if(repositioning || (!reserve && registered==false)) return;
            repositioning=true;
            try {
                var d=GetData();
                var r=screen.Bounds;
                var top=new Rect{left=r.Left,top=r.Top,right=r.Right,bottom=r.Top+height};
                if(!reserve && registered!=false) {
                    if(!registered.HasValue && screen.WorkingArea.Top>r.Top) {
                        // Explorer can keep a dead window's work area until a nonempty position
                        // changes. Negotiate the smallest band on this monitor, then remove only ours.
                        SHAppBarMessage(ABM_NEW,ref d);
                        d.rect=top;
                        if(SHAppBarMessage(ABM_QUERYPOS,ref d)!=UIntPtr.Zero) {
                            d.rect.bottom=d.rect.top+1;
                            SHAppBarMessage(ABM_SETPOS,ref d);
                        }
                    }
                    Unregister();
                }
                if(!reserve) return;
                if(registered!=true) {
                    // Explorer can retain our HWND across TaskbarCreated notifications.
                    // ABM_NEW returns FALSE for an already registered window.
                    registered=SHAppBarMessage(ABM_NEW,ref d)!=UIntPtr.Zero;
                    if(registered==false) {
                        Unregister();
                        registered=SHAppBarMessage(ABM_NEW,ref d)!=UIntPtr.Zero;
                    }
                }
                d.rect=top;
                if(registered==true) {
                    SHAppBarMessage(ABM_QUERYPOS,ref d); d.rect.bottom=d.rect.top+height;
                    var request=Rectangle.FromLTRB(d.rect.left,d.rect.top,d.rect.right,d.rect.bottom);
                    if((request!=lastProposed || form.Bounds!=request) && SHAppBarMessage(ABM_SETPOS,ref d)!=UIntPtr.Zero) lastProposed=request;
                }
                var rect=Rectangle.FromLTRB(d.rect.left,d.rect.top,d.rect.right,d.rect.bottom);
                if(form.Bounds!=rect) form.Bounds=rect;
            } finally { repositioning=false; }
        }
        public void Notify(uint message) { if(registered==true) { var d=GetData(); SHAppBarMessage(message,ref d); } }
    }
}
