using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mayuan {
    // The pipe closes even if Windows terminates the desk. The small helper then
    // restores only the same official client process and window that it was given.
    internal sealed class DockGuard : IDisposable {
        Process helper;
        internal void TrackFullscreen(bool marked) {
            if(helper==null)return;
            try {
                helper.StandardInput.WriteLine(marked?"fullscreen":"windowed");
                helper.StandardInput.Flush();
            }catch(IOException){}catch(InvalidOperationException){}
        }
        internal static DockGuard Start(IntPtr window,uint pid,Win.Placement p,bool tray,bool top,ChatKind kind) {
            var guard=new DockGuard();
            try {
                long started;
                using(var peer=Process.GetProcessById((int)pid))started=peer.StartTime.ToUniversalTime().Ticks;
                var start=new ProcessStartInfo(Application.ExecutablePath,"--restore-wechat") {
                    UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardInput=true
                };
                guard.helper=Process.Start(start);
                guard.helper.StandardInput.WriteLine(String.Join(" ",new object[]{window.ToInt64(),pid,started,
                    p.flags,p.show,p.min.x,p.min.y,p.max.x,p.max.y,p.normal.left,p.normal.top,p.normal.right,p.normal.bottom,
                    tray?1:0,top?1:0,kind==ChatKind.QQ?1:0}));
                guard.helper.StandardInput.Flush();
                return guard;
            } catch(System.ComponentModel.Win32Exception){}catch(IOException){}catch(InvalidOperationException){}
            guard.Dispose();return null;
        }
        internal static void Watch() {
            try {
                var line=Console.ReadLine();if(line==null)return;
                var fields=line.Split(' ');if(fields.Length!=16)return;
                var n=Array.ConvertAll(fields,s=>Int64.Parse(s,CultureInfo.InvariantCulture));
                var window=(IntPtr)n[0];uint pid=(uint)n[1];
                var kind=n[15]==1 ? ChatKind.QQ : ChatKind.WeChat;
                bool marked=false;
                string command;
                while((command=Console.ReadLine())!=null) {
                    if(command=="restored")return;
                    if(command=="fullscreen")marked=true;
                    if(command=="windowed")marked=false;
                }
                if(Win.Pid(window)!=pid)return;
                using(var p=Process.GetProcessById((int)pid))
                    if(p.StartTime.ToUniversalTime().Ticks!=n[2]||!ChatClient.OfficialWindow(kind,window,p))return;
                if(marked && kind==ChatKind.QQ)ShellFullscreen.Mark(window,false);
                var saved=new Win.Placement{length=Marshal.SizeOf(typeof(Win.Placement)),flags=(int)n[3],show=(int)n[4],
                    min=new Win.PointI{x=(int)n[5],y=(int)n[6]},max=new Win.PointI{x=(int)n[7],y=(int)n[8]},
                    normal=new Win.Rect{left=(int)n[9],top=(int)n[10],right=(int)n[11],bottom=(int)n[12]}};
                ChatDock.RestorePlacement(window,kind,saved);
                if(n[14]==1)Win.SetWindowPos(window,(IntPtr)(-1),0,0,0,0,0x213);
                if(n[13]==1)Win.ShowWindowAsync(window,0);
            }catch(Exception){}
        }
        public void Dispose() {
            if(helper==null)return;
            try{helper.StandardInput.WriteLine("restored");helper.StandardInput.Close();}
            catch(IOException){}catch(InvalidOperationException){}
            helper.Dispose();helper=null;
        }
    }
}
