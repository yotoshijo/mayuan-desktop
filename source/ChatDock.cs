using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mayuan {
    // The source renders at its native resolution. The owned surface fits that image to the game CRT.
    // Only the DWM thumbnail occupies the monitor. Each client keeps its own minimum size.
    internal sealed class ChatDock {
        [StructLayout(LayoutKind.Sequential)] struct MinMax {
            public Win.PointI reserved,maximum,position,minimumTrack,maximumTrack;
        }
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window,out Win.Rect bounds);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr w);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr w);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window,ref Point point);
        [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr w,int index);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int size);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(
            IntPtr window,uint message,IntPtr wp,ref MinMax sizes,uint flags,uint timeout,out IntPtr reply);
        const uint NoChangeOrder=0x214, NoMoveOrSize=0x213;
        readonly Form owner;
        internal readonly ScaledChatView Surface;
        DockGuard guard;
        internal event Action Touched;
        internal event Action<IDataObject> Dropped;
        Win.Placement original;
        IntPtr peer, lastDialog;
        uint pid, minimumDpi;
        Mutex lease;
        bool parked, resume, positioned, returnToTray, wasTopmost, fullscreenMarked;
        int? restoredAt,wokeAt;
        internal Size Minimum {get;private set;}
        internal Rectangle Viewport {get;private set;}
        internal ChatKind Kind {get;private set;}
        internal bool Active {get{return peer!=IntPtr.Zero;}}
        internal bool Alive {get{return Active && Win.Pid(peer)==pid;}}
        internal IntPtr Window {get{return peer;}}
        internal uint ProcessId {get{return pid;}}
        internal ChatDock(Form form) {
            owner=form;
            Surface=new ScaledChatView(()=>{if(Touched!=null)Touched();},data=>{if(Dropped!=null)Dropped(data);});
        }

        internal static Rectangle BoundsOf(IntPtr w) {
            Win.Rect r;
            return GetWindowRect(w,out r)?Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom):Rectangle.Empty;
        }
        internal static Point ClientPoint(IntPtr w,Point screen) {
            var point=screen;
            ScreenToClient(w,ref point);
            return point;
        }
        static bool Topmost(IntPtr w) {return w!=IntPtr.Zero && (GetWindowLongPtr(w,-20).ToInt64()&8)!=0;}
        internal static Size MinimumOf(IntPtr w) {
            var sizes=new MinMax(); IntPtr result;
            if(SendMessageTimeout(w,0x24,IntPtr.Zero,ref sizes,2,180,out result)!=IntPtr.Zero &&
               sizes.minimumTrack.x>0 && sizes.minimumTrack.y>0)
                return new Size(sizes.minimumTrack.x,sizes.minimumTrack.y);
            return new Size(360,280);
        }
        internal string Attach(ChatClient client,ChatClient openedFromTray=null) {
            if(Alive && peer==client.Handle) return null;
            Restore();
            if(!client.Connected) return "closed";
            var gate=new Mutex(false,@"Local\Mayuan.ChatDock."+ChatClient.Code(client.Kind)+"."+client.Pid+"."+client.Handle.ToInt64());
            bool acquired;
            try {acquired=gate.WaitOne(0);} catch(AbandonedMutexException){acquired=true;}
            if(!acquired){gate.Dispose();return "busy";}
            lease=gate;
            original=new Win.Placement {length=Marshal.SizeOf(typeof(Win.Placement))};
            if(!Win.GetWindowPlacement(client.Handle,ref original)){Restore();return "unavailable";}
            peer=client.Handle;pid=client.Pid;Kind=client.Kind;Minimum=MinimumOf(peer);resume=true;
            minimumDpi=GetDpiForWindow(peer);
            wasTopmost=Topmost(peer);
            if(openedFromTray!=null) {
                Win.Placement hidden;
                if(openedFromTray.Hidden.TryGetValue(peer,out hidden)) original=hidden;
                returnToTray=String.Equals(client.Program,openedFromTray.Program,StringComparison.OrdinalIgnoreCase);
            }
            guard=DockGuard.Start(peer,pid,original,returnToTray,wasTopmost,Kind);
            if(guard==null){Restore();return "unavailable";}
            return null;
        }
        internal void RequestResume() {resume=true;}
        void SetQqFullscreen(bool value) {
            if(Kind!=ChatKind.QQ || value==fullscreenMarked)return;
            if(!Alive){fullscreenMarked=false;return;}
            // Only the source gets keyboard focus. Tell Explorer it belongs to
            // this fullscreen session without changing either window's Z order.
            if(value && guard!=null)guard.TrackFullscreen(true);
            if(!ShellFullscreen.Mark(peer,value))return;
            fullscreenMarked=value;
            if(!value && guard!=null)guard.TrackFullscreen(false);
        }
        internal void SuspendView() {
            wokeAt=null;
            SetQqFullscreen(false);
            Surface.SuspendView();
        }
        internal void Park() {
            SuspendView();
            if(!Alive || parked) return;
            Viewport=Rectangle.Empty;lastDialog=IntPtr.Zero;
            if(!positioned) return;
            if(!Win.IsIconic(peer)) {
                // SW_SHOWMINNOACTIVE keeps the handle discoverable when the music panel closes.
                Win.ShowWindowAsync(peer,7);
                parked=true;
            }
        }
        internal static Point QqOrigin(Rectangle[] displays,int height) {
            // QQNT stops repainting when the entire window is outside the desktop.
            // Keep one pixel on the uppermost monitor with the rightmost edge, including
            // stacked and negative-coordinate layouts. The rest is outside every display.
            var edge=displays[0];
            foreach(var r in displays)
                if(r.Right>edge.Right || (r.Right==edge.Right && r.Top<edge.Top))edge=r;
            return new Point(edge.Right-1,edge.Top-height+1);
        }
        static void AlignQqRenderer(IntPtr window) {
            // A minimize/restore during a GPU resize can leave QQNT's D3D child at
            // the old desktop coordinates. DWM then gets a blank or partial frame.
            // Only correct the misplaced direct drawing child, never its size or Z order.
            var draw=FindWindowEx(window,IntPtr.Zero,"Intermediate D3D Window",null);
            if(draw==IntPtr.Zero || GetAncestor(draw,1)!=window)return;
            var rect=BoundsOf(draw);
            if(rect.IsEmpty)return;
            var offset=ClientPoint(window,rect.Location);
            if(Math.Abs(offset.X)>2 || Math.Abs(offset.Y)>2)
                Win.SetWindowPos(draw,IntPtr.Zero,0,0,0,0,NoChangeOrder|1);
        }
        internal static void RestorePlacement(IntPtr window,ChatKind kind,Win.Placement saved) {
            Win.SetWindowPlacement(window,ref saved);
            if(kind!=ChatKind.QQ)return;
            // Some QQ builds cache the last live rectangle while minimizing. Verify
            // the saved normal position as well, so reopening from the taskbar works.
            if(Win.IsIconic(window)) {
                var now=new Win.Placement{length=Marshal.SizeOf(typeof(Win.Placement))};
                if(Win.GetWindowPlacement(window,ref now) && !now.normal.Equals(saved.normal))
                    Win.SetWindowPlacement(window,ref saved);
            }
            AlignQqRenderer(window);
        }
        Rectangle Stage(Rectangle box) {
            uint dpi=GetDpiForWindow(peer);
            if(dpi!=minimumDpi){Minimum=MinimumOf(peer);minimumDpi=dpi;}
            double scale=Math.Max(1,dpi/96.0);
            double aspect=Math.Max(1.15,Math.Min(2.15,(double)box.Width/box.Height));
            int height=Math.Max(Minimum.Height,(int)Math.Ceiling(490*scale));
            int width=Math.Max(Minimum.Width,(int)Math.Round(height*aspect));
            if(width>(int)Math.Round(height*aspect)) height=(int)Math.Ceiling(width/aspect);
            var at=Kind==ChatKind.QQ
                ? QqOrigin(Array.ConvertAll(Screen.AllScreens,s=>s.Bounds),height)
                : new Point(SystemInformation.VirtualScreen.Right+64,Screen.FromHandle(owner.Handle).WorkingArea.Top+24);
            return new Rectangle(at,new Size(width,height));
        }
        internal string Place(Rectangle box,bool fullscreen=false) {
            if(!Alive) return "closed";
            if(box.Width<8 || box.Height<8){Park();return "small";}
            if(!Win.IsWindowVisible(peer) && !resume){SuspendView();return "tray";}
            if(Win.IsIconic(peer) && !parked && !resume){SuspendView();return "minimized";}
            var stage=Stage(box);
            SetQqFullscreen(fullscreen && Screen.FromHandle(owner.Handle).Bounds.Contains(stage.Left,stage.Bottom-1));
            if(parked || Win.IsIconic(peer) || IsZoomed(peer) || !Win.IsWindowVisible(peer)) {
                var normal=original;normal.show=1;normal.flags=0;
                if(!Win.SetWindowPlacement(peer,ref normal)){SuspendView();return "unavailable";}
                if(Kind==ChatKind.QQ)restoredAt=Environment.TickCount;
            }
            if(!positioned && wasTopmost)Win.SetWindowPos(peer,(IntPtr)(-2),0,0,0,0,NoMoveOrSize);
            parked=false;resume=false;positioned=true;
            if(BoundsOf(peer)!=stage && !Win.SetWindowPos(peer,IntPtr.Zero,stage.X,stage.Y,stage.Width,stage.Height,NoChangeOrder)) {
                Restore();
                return "unavailable";
            }
            if(Kind==ChatKind.QQ)AlignQqRenderer(peer);
            // Register only after the source finishes its restore animation. Otherwise
            // DWM can keep displaying the minimized preview while input is live.
            if(restoredAt.HasValue){
                if(unchecked(Environment.TickCount-restoredAt.Value)<220)return "loading";
                restoredAt=null;
            }
            // Chromium may suppress its first frame when QQ was maximized
            // behind the full-screen desk. Wake it once on attachment, after
            // positioning, and give focus back before accepting any input.
            if(wokeAt.HasValue) {
                if(unchecked(Environment.TickCount-wokeAt.Value)<370)return "loading";
                wokeAt=null;
                if(Win.GetForegroundWindow()==peer)Win.SetForegroundWindow(owner.Handle);
            } else if(Kind==ChatKind.QQ && fullscreenMarked && !Surface.Visible &&
                      Win.GetForegroundWindow()==owner.Handle && BoundsOf(peer)==stage &&
                      Win.SetForegroundWindow(peer)) {
                wokeAt=Environment.TickCount;
                return "loading";
            }
            Viewport=box;
            if(!Surface.Display(owner,peer,box)){Restore();return "unavailable";}
            PlaceDialog();
            return "ready";
        }
        internal bool IsDeskOrClientForeground {
            get{var fg=Win.GetForegroundWindow();return fg==owner.Handle||fg==peer||fg==Surface.Handle;}
        }
        internal bool CanUse {
            get{return Alive && !Viewport.IsEmpty && Surface.Visible && Win.IsWindowVisible(peer) && !Win.IsIconic(peer) && IsWindowEnabled(peer) && IsDeskOrClientForeground;}
        }
        void PlaceDialog() {
            var fg=Win.GetForegroundWindow();
            if(fg==peer || fg==owner.Handle){lastDialog=IntPtr.Zero;return;}
            if(fg==IntPtr.Zero || fg==lastDialog || Win.Pid(fg)!=pid || GetAncestor(fg,3)!=peer)return;
            var name=new StringBuilder(100);GetClassName(fg,name,name.Capacity);
            var cls=name.ToString();
            // Native dialogs, Qt popups (WeChat) and extra Chromium windows (QQ previews, pickers).
            if(cls!="#32770" && cls!="#32768" && !cls.StartsWith("Qt") && !cls.StartsWith("Chrome_WidgetWin"))return;
            var r=BoundsOf(fg);if(r.Width<12||r.Height<12)return;
            var space=Screen.FromHandle(owner.Handle).WorkingArea;
            if(space.Contains(r)){lastDialog=fg;return;}
            lastDialog=fg;bool menu=cls=="#32768"||cls.IndexOf("Popup",StringComparison.OrdinalIgnoreCase)>=0;
            Point origin=menu?Cursor.Position:new Point(Viewport.Left+(Viewport.Width-r.Width)/2,Viewport.Top+(Viewport.Height-r.Height)/2);
            int x=Math.Max(space.Left,Math.Min(origin.X,space.Right-r.Width));
            int y=Math.Max(space.Top,Math.Min(origin.Y,space.Bottom-r.Height));
            Win.SetWindowPos(fg,IntPtr.Zero,x,y,0,0,NoChangeOrder|1);
        }
        internal void Restore(bool hideToTray=false) {
            try {
                bool keepDesk=!hideToTray && Alive && owner.Visible && owner.WindowState!=FormWindowState.Minimized &&
                              IsDeskOrClientForeground;
                SuspendView();
                if(Alive && (positioned || returnToTray)) {
                    RestorePlacement(peer,Kind,original);
                    if(wasTopmost && positioned) Win.SetWindowPos(peer,(IntPtr)(-1),0,0,0,0,NoMoveOrSize);
                    // A previously maximized client may be raised by SetWindowPlacement.
                    // Keep it behind the desk when switching between clients or leaving.
                    if(keepDesk && !wasTopmost && !Win.IsIconic(peer)){
                        Win.SetWindowPos(peer,owner.Handle,0,0,0,0,NoMoveOrSize);
                        if(Win.GetForegroundWindow()==peer)Win.SetForegroundWindow(owner.Handle);
                    }
                    // 只有真正退出程序时才把从托盘拉起的客户端收回去；切换客户端时必须留在桌面上，
                    // 否则切回来会找不到窗口。
                    if(returnToTray && hideToTray) Win.ShowWindowAsync(peer,0);
                }
            } finally {
                if(guard!=null){guard.Dispose();guard=null;}
                peer=IntPtr.Zero;pid=0;lastDialog=IntPtr.Zero;Viewport=Rectangle.Empty;restoredAt=null;
                parked=resume=positioned=returnToTray=wasTopmost=fullscreenMarked=false;
                if(lease!=null){lease.ReleaseMutex();lease.Dispose();lease=null;}
            }
        }
    }
}
