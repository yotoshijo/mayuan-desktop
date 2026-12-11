using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mayuan {
    // ITaskbarList2 marks a specific HWND. It never hides the system taskbar
    // globally or changes the user's taskbar preferences.
    internal static class ShellFullscreen {
        [ComImport,Guid("602D4995-B13A-429B-A66E-1935E44F4317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList2 {
            void HrInit();
            void AddTab(IntPtr window);
            void DeleteTab(IntPtr window);
            void ActivateTab(IntPtr window);
            void SetActiveAlt(IntPtr window);
            void MarkFullscreenWindow(IntPtr window,[MarshalAs(UnmanagedType.Bool)]bool fullscreen);
        }
        static readonly Guid TaskbarList=new Guid("56FDF344-FD6D-11D0-958A-006097C9A090");
        internal static bool Mark(IntPtr window,bool fullscreen) {
            if(window==IntPtr.Zero)return false;
            ITaskbarList2 shell=null;
            try {
                shell=(ITaskbarList2)Activator.CreateInstance(Type.GetTypeFromCLSID(TaskbarList,true));
                shell.HrInit();
                shell.MarkFullscreenWindow(window,fullscreen);
                return true;
            } catch(COMException){} catch(InvalidCastException){} catch(UnauthorizedAccessException){}
              catch(TypeLoadException){} catch(System.Reflection.TargetInvocationException){}
            finally {if(shell!=null)Marshal.ReleaseComObject(shell);}
            return false;
        }
    }

    internal sealed class WindowLayout {
        readonly Form form;
        Rectangle beforeFull;
        FormWindowState beforeFullState;
        internal string Mode="standard", ReturnMode="standard";
        internal WindowLayout(Form window) { form=window; }
        internal void Apply(string mode) {
            if(mode==Mode || (mode!="standard" && mode!="borderless" && mode!="fullscreen")) return;
            var monitor=Screen.FromHandle(form.Handle);
            Rectangle restore=form.WindowState==FormWindowState.Normal ? form.Bounds : form.RestoreBounds;
            var state=form.WindowState;
            if(mode=="fullscreen") {
                ReturnMode=Mode;beforeFull=restore;beforeFullState=state;
            } else if(Mode=="fullscreen") {
                restore=beforeFull;state=beforeFullState;
                if(!Array.Exists(Screen.AllScreens,s=>s.WorkingArea.IntersectsWith(restore)))
                    restore=new Rectangle(monitor.WorkingArea.Location,restore.Size);
            }
            Mode=mode;
            form.SuspendLayout();
            try {
                form.WindowState=FormWindowState.Normal;
                form.FormBorderStyle=mode=="standard" ? FormBorderStyle.Sizable : FormBorderStyle.None;
                int edge=0;
                if(mode=="borderless") using(var g=form.CreateGraphics()) edge=Math.Max(5,(int)Math.Ceiling(g.DpiX/16));
                form.Padding=new Padding(edge);
                form.Bounds=mode=="fullscreen" ? monitor.Bounds : restore;
                if(mode!="fullscreen" && state==FormWindowState.Maximized) form.WindowState=state;
            } finally { form.ResumeLayout(true); }
        }
        internal int ResizeHit(Point point) {
            if(Mode!="borderless" || form.WindowState!=FormWindowState.Normal) return 0;
            int edge=form.Padding.Left;
            bool l=point.X<edge,r=point.X>=form.ClientSize.Width-edge;
            bool t=point.Y<edge,b=point.Y>=form.ClientSize.Height-edge;
            if(t) return l?13:r?14:12;
            if(b) return l?16:r?17:15;
            return l?10:r?11:0;
        }
    }
}
