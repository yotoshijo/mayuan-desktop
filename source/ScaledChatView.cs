using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Mayuan {
    internal sealed class ScaledChatView : Form {
        [StructLayout(LayoutKind.Sequential)] struct Properties {
            public uint flags; public Win.Rect destination,source;public byte opacity;
            [MarshalAs(UnmanagedType.Bool)] public bool visible;
            [MarshalAs(UnmanagedType.Bool)] public bool clientOnly;
        }
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr thumbnail);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Properties value);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr w,out Win.Rect r);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr w,ref Point p);
        [DllImport("user32.dll")] internal static extern bool ScreenToClient(IntPtr w,ref Point p);
        [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr w,Point point,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder s,int n);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr w,uint message,IntPtr wp,IntPtr lp);
        IntPtr source,thumbnail,pressedChild;
        uint sourcePid;
        bool directTop;
        Rectangle drawn;
        Size pixels;
        readonly Action touched;
        readonly Action<IDataObject> drop;
        internal ScaledChatView(Action userInput,Action<IDataObject> onDrop) {
            touched=userInput;drop=onDrop;AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            BackColor=Color.FromArgb(30,32,29);AllowDrop=true;
            DragEnter+=(s,e)=>e.Effect=Supported(e.Data)?(e.AllowedEffect&DragDropEffects.Copy):DragDropEffects.None;
            DragDrop+=(s,e)=>{if(Supported(e.Data)&&source!=IntPtr.Zero)drop(e.Data);};
        }
        static bool Supported(IDataObject d) {return d!=null&&(d.GetDataPresent(DataFormats.FileDrop)||d.GetDataPresent(DataFormats.Bitmap)||d.GetDataPresent(DataFormats.UnicodeText));}
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;return cp;}}
        internal static Point Origin(IntPtr w) {var p=Point.Empty;ClientToScreen(w,ref p);return p;}
        internal static Size ClientPixels(IntPtr w) {Win.Rect r;return GetClientRect(w,out r)?new Size(r.right,r.bottom):Size.Empty;}
        internal static Rectangle Fit(Size input,Size frame) {
            if(input.Width<1||input.Height<1||frame.Width<1||frame.Height<1)return Rectangle.Empty;
            double ratio=Math.Min((double)frame.Width/input.Width,(double)frame.Height/input.Height);
            int w=Math.Max(1,(int)Math.Round(input.Width*ratio)),h=Math.Max(1,(int)Math.Round(input.Height*ratio));
            return new Rectangle((frame.Width-w)/2,(frame.Height-h)/2,w,h);
        }
        internal bool Display(Form owner,IntPtr peer,Rectangle box) {
            if(box.Width<8||box.Height<8){SuspendView();return false;}
            if(source!=peer||thumbnail==IntPtr.Zero) {
                SuspendView();
                if(DwmRegisterThumbnail(Handle,peer,out thumbnail)!=0){thumbnail=IntPtr.Zero;return false;}
                source=peer;sourcePid=Win.Pid(peer);directTop=TopLevelInput(peer);
            }
            var actual=ClientPixels(peer);if(actual.IsEmpty)return false;
            Rectangle target=Fit(actual,box.Size);
            if(Bounds!=box || drawn!=target || !Visible || actual!=pixels) {
                Bounds=box;pixels=actual;drawn=target;
                var cfg=new Properties{flags=1|4|8|16,opacity=255,visible=true,clientOnly=true,
                    destination=new Win.Rect{left=target.Left,top=target.Top,right=target.Right,bottom=target.Bottom}};
                if(DwmUpdateThumbnailProperties(thumbnail,ref cfg)!=0){SuspendView();return false;}
                if(!Visible)Show(owner);
            }
            return true;
        }
        internal void SuspendView() {
            if(Visible)Hide();
            if(thumbnail!=IntPtr.Zero)DwmUnregisterThumbnail(thumbnail);
            source=thumbnail=pressedChild=IntPtr.Zero;pixels=Size.Empty;drawn=Rectangle.Empty;Capture=false;directTop=false;
        }
        internal bool Map(Point local,out Point raw) {
            raw=Point.Empty;
            if(drawn.IsEmpty||!drawn.Contains(local))return false;
            raw=new Point(Math.Min(pixels.Width-1,(int)((long)(local.X-drawn.Left)*pixels.Width/drawn.Width)),
                          Math.Min(pixels.Height-1,(int)((long)(local.Y-drawn.Top)*pixels.Height/drawn.Height)));
            return true;
        }
        static IntPtr Packed(Point p){return (IntPtr)((p.X&65535)|((p.Y&65535)<<16));}
        static IntPtr ChildAt(IntPtr root,Point raw,out Point desktop) {
            desktop=raw;ClientToScreen(root,ref desktop);
            var current=root;
            for(int depth=0;depth<12;depth++) {
                var p=desktop;ScreenToClient(current,ref p);
                var child=ChildWindowFromPointEx(current,p,7);
                if(child==IntPtr.Zero||child==current||Win.Pid(child)!=Win.Pid(root))break;
                current=child;
            }
            return current;
        }
        // Chromium（Electron：QQ 9.9）把鼠标输入交给顶层 Chrome_WidgetWin_* 窗口处理，
        // 它下面的子窗口（Intermediate D3D Window / RenderWidgetHost）收到鼠标消息不会响应。
        static bool TopLevelInput(IntPtr window) {
            var name=new StringBuilder(64);
            if(GetClassName(window,name,name.Capacity)<=0) return false;
            return name.ToString().StartsWith("Chrome_WidgetWin",StringComparison.Ordinal);
        }
        internal static bool ClickSource(IntPtr root,Point raw) {
            if(!new Rectangle(Point.Empty,ClientPixels(root)).Contains(raw))return false;
            IntPtr target=root;
            Point p=raw;
            if(TopLevelInput(root)) {
                if(!PostMessage(root,0x200,IntPtr.Zero,Packed(raw)))return false;
            } else {
                Point screen;target=ChildAt(root,raw,out screen);
                p=screen;ScreenToClient(target,ref p);
            }
            bool down=PostMessage(target,0x201,(IntPtr)1,Packed(p));
            bool up=PostMessage(target,0x202,IntPtr.Zero,Packed(p));
            return down&&up;
        }
        protected override void WndProc(ref Message m) {
            int msg=m.Msg;
            if(source!=IntPtr.Zero && msg>=0x200 && msg<=0x20E && Win.Pid(source)==sourcePid) {
                long lp=m.LParam.ToInt64();
                var point=new Point((short)(lp&65535),(short)((lp>>16)&65535));
                bool wheel=msg==0x20A||msg==0x20E;
                if(wheel)point=PointToClient(point);
                Point raw;
                if(!Map(point,out raw)) {
                    if(pressedChild==IntPtr.Zero){base.WndProc(ref m);return;}
                    var edge=new Point(Math.Max(drawn.Left,Math.Min(drawn.Right-1,point.X)),Math.Max(drawn.Top,Math.Min(drawn.Bottom-1,point.Y)));
                    if(!Map(edge,out raw)){base.WndProc(ref m);return;}
                }
                bool down=msg==0x201||msg==0x204||msg==0x207||msg==0x203||msg==0x206||msg==0x209;
                bool up=msg==0x202||msg==0x205||msg==0x208;
                Point screen=raw;
                var hit=directTop?source:ChildAt(source,raw,out screen);
                if(directTop && wheel)ClientToScreen(source,ref screen);
                if(down){
                    touched();Win.SetForegroundWindow(source);pressedChild=hit;Capture=true;
                    if(directTop)PostMessage(source,0x200,IntPtr.Zero,Packed(raw));
                }
                var destination=pressedChild==IntPtr.Zero?hit:pressedChild;
                var p=screen;
                if(!wheel && !directTop)ScreenToClient(destination,ref p);
                if(Win.Pid(destination)==sourcePid)PostMessage(destination,(uint)msg,m.WParam,Packed(p));
                if(up){Capture=false;pressedChild=IntPtr.Zero;}
                m.Result=IntPtr.Zero;return;
            }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing){if(disposing)SuspendView();base.Dispose(disposing);}
    }
}
