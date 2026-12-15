using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Mayuan {
    internal sealed class DeskWindow : Form {
        const string Home="https://mayuan.example/index.html?v=8";
        readonly WebView2 desk=new WebView2();
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly WindowLayout layout;
        readonly ChatDock dock;
        readonly ChatSender placement;
        readonly Timer refresh=new Timer {Interval=100};
        ChatClient client=new ChatClient(),openedFromTray;
        ChatKind kind=ChatKind.WeChat;
        bool live,showNative,booted,updating,forceScan,wakeTray;
        int lastScan;
        double x,y,w,h;
        string lastStatus;

        [STAThread] static void Main(string[] args) {
            if(args.Length==1 && args[0]=="--restore-wechat"){DockGuard.Watch();return;}
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new DeskWindow());
        }
        internal DeskWindow() {
            Text="麻园桌面";
            AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterScreen;
            Rectangle area=Screen.PrimaryScreen.WorkingArea;
            ClientSize=new Size(Math.Min(1280,area.Width-48),Math.Min(720,area.Height-72));
            MinimumSize=new Size(500,350);BackColor=Color.FromArgb(40,36,42);
            desk.Dock=DockStyle.Fill;Controls.Add(desk);
            layout=new WindowLayout(this);dock=new ChatDock(this);
            placement=new ChatSender(this,dock,FinishDraft,Note);
            Shown+=async delegate { await Boot(); };
            refresh.Tick+=(s,e)=>UpdateChat();
            LocationChanged+=(s,e)=>UpdateChat(); ClientSizeChanged+=(s,e)=>UpdateChat();
            Activated+=(s,e)=>{if(live && IsHandleCreated) BeginInvoke((Action)UpdateChat);};
            FormClosing+=(s,e)=>EndClient(true);
            FormClosed+=(s,e)=>{refresh.Dispose();dock.Surface.Dispose();};
        }
        static void Log(string path,string text) {
            try {
                File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+"  "+text+Environment.NewLine,
                                   new UTF8Encoding(false));
            } catch {}
        }
        // WebView2 的用户数据目录同一时刻只能被一套浏览器进程使用：新版用独立目录，
        // 并按"带自动播放参数 → 不带参数 → 全新目录"退回，保证窗口一定能起来。
        static async System.Threading.Tasks.Task<CoreWebView2Environment> CreateEnvironment(string profile,string log) {
            try {
                var env=await CoreWebView2Environment.CreateAsync(null,profile,
                    new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
                Log(log,"environment: autoplay ok ("+profile+")");return env;
            } catch(Exception first) { Log(log,"environment autoplay failed: "+first.GetType().Name+" "+first.Message); }
            try {
                var env=await CoreWebView2Environment.CreateAsync(null,profile);
                Log(log,"environment: plain ok ("+profile+")");return env;
            } catch(Exception second) { Log(log,"environment plain failed: "+second.GetType().Name+" "+second.Message); }
            string fresh=profile+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
            try {
                var env=await CoreWebView2Environment.CreateAsync(null,fresh,
                    new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
                Log(log,"environment: fresh ok ("+fresh+")");return env;
            } catch(Exception third) { Log(log,"environment fresh failed: "+third.GetType().Name+" "+third.Message); }
            return null;
        }
        async System.Threading.Tasks.Task Boot() {
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MayuanDesk");
            string log=Path.Combine(root,"startup.log");
            string profile=Path.Combine(root,"WebView-dsh");
            string ui=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui");
            try { Directory.CreateDirectory(root); } catch {}
            try { if(File.Exists(log) && new FileInfo(log).Length>131072) File.Delete(log); } catch {}
            Log(log,"boot "+(Environment.Is64BitProcess?"x64":"x86")+" exe="+Application.ExecutablePath);
            try {
                var env=await CreateEnvironment(profile,log);
                if(env==null) { Fail(log,"WebView2 无法初始化。请关闭其它麻园窗口后重试。");return; }
                try {
                    await desk.EnsureCoreWebView2Async(env);
                    Log(log,"core ready");
                } catch(Exception ex) {
                    Log(log,"ensure failed: "+ex.GetType().Name+" "+ex.Message);
                    Fail(log,"WebView2 启动失败。请关闭其它麻园窗口后重试。");return;
                }
                var core=desk.CoreWebView2;
                if(!Directory.Exists(ui)) { Fail(log,"找不到程序旁的 ui 文件夹。");return; }
                try {
                    core.SetVirtualHostNameToFolderMapping("mayuan.example",ui,CoreWebView2HostResourceAccessKind.DenyCors);
                    Log(log,"mapping ok");
                } catch(Exception ex) {
                    Log(log,"mapping failed: "+ex.GetType().Name+" "+ex.Message);
                    Fail(log,"无法加载 ui 文件夹里的界面。");return;
                }
                core.Settings.IsStatusBarEnabled=false;core.Settings.IsZoomControlEnabled=false;
                core.Settings.AreBrowserAcceleratorKeysEnabled=false;
                core.NavigationStarting+=(s,e)=>{
                    Uri url;
                    if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out url) || url.Scheme!="https" || url.Host!="mayuan.example") {e.Cancel=true;return;}
                    if(booted) EndClient();
                };
                core.NavigationCompleted+=(s,e)=>Log(log,"navigation success="+e.IsSuccess+" status="+e.WebErrorStatus);
                core.NewWindowRequested+=(s,e)=>{e.Handled=true;};
                core.WebMessageReceived+=DeskMessage;core.Navigate(Home);
            } catch(Exception ex) {
                Log(log,"boot failed: "+ex.GetType().Name+" "+ex.Message);
                Fail(log,"启动失败。");
            }
        }
        void Fail(string log,string message) {
            Log(log,"fatal: "+message);
            if(IsDisposed) return;
            MessageBox.Show(message+"\n\n诊断日志："+log+"\n也可以打开 ui 目录里的 index.html 试打和听音乐。",Text);
            Close();
        }
        void Notify(object data) {
            if(!Disposing && !IsDisposed && desk.CoreWebView2!=null)
                desk.CoreWebView2.PostWebMessageAsJson(json.Serialize(data));
        }
        void Note(string message) { Notify(new {type="client-note",message}); }
        void FinishDraft(int id,bool sent,string message) {
            Notify(new{type="draft-done",id,sent,message});
            if(!IsDisposed && live && showNative && Win.GetForegroundWindow()==Handle)desk.Focus();
        }
        void SubmitDraft(Dictionary<string,object> data) {
            object number;
            if(!data.TryGetValue("id",out number) || !(number is int))return;
            int id=(int)number;
            string client=Str(data,"kind");
            // A visibility update can park the native surface while a request is in the queue.
            // Always reply with the request id, including when no editor is available.
            if(!live || !showNative || (client!=null && client!=ChatClient.Code(kind))) {
                FinishDraft(id,false,"聊天窗口已切换或收起，文字留在打字条。");
                return;
            }
            object timestamp;
            if(data.TryGetValue("created",out timestamp) && timestamp is long) {
                long now=(DateTime.UtcNow.Ticks-621355968000000000L)/TimeSpan.TicksPerMillisecond;
                if(now-(long)timestamp>7500) {
                    FinishDraft(id,false,"请求已过期，文字留在打字条。");
                    return;
                }
            }
            placement.Send(id,Str(data,"text"));
        }
        static string Str(Dictionary<string,object> d,string key) {
            object v;return d.TryGetValue(key,out v) ? v as string : null;
        }
        static double Unit(Dictionary<string,object> d,string key) {
            object v;
            if(!d.TryGetValue(key,out v) || !(v is decimal || v is double || v is int)) return 0;
            return Math.Max(0,Math.Min(1,Convert.ToDouble(v)));
        }
        void ChangeMode(string mode) {
            if(mode!=layout.Mode && (mode=="standard" || mode=="borderless" || mode=="fullscreen")) {
                bool wasUpdating=updating;updating=true;
                try{placement.Cancel();layout.Apply(mode);}
                finally{updating=wasUpdating;}
            }
            Notify(new {type="display",mode=layout.Mode,previous=layout.ReturnMode});
            UpdateChat();
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x84 && layout!=null) {
                long raw=m.LParam.ToInt64();
                int hit=layout.ResizeHit(PointToClient(new Point((short)(raw&65535),(short)((raw>>16)&65535))));
                if(hit!=0) { m.Result=(IntPtr)hit;return; }
            }
            base.WndProc(ref m);
            if(m.Msg==0x7E && layout!=null && layout.Mode=="fullscreen") Bounds=Screen.FromHandle(Handle).Bounds;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(key==Keys.F11 && layout!=null) { ChangeMode(layout.Mode=="fullscreen"?layout.ReturnMode:"fullscreen");return true; }
            if(key==Keys.Escape && layout!=null && layout.Mode=="fullscreen") { ChangeMode(layout.ReturnMode);return true; }
            return base.ProcessCmdKey(ref msg,key);
        }
        void DeskMessage(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
            if(!String.Equals(Home,e.Source,StringComparison.OrdinalIgnoreCase)) return;
            Dictionary<string,object> d;
            try { d=json.Deserialize<Dictionary<string,object>>(e.WebMessageAsJson); }
            catch(ArgumentException){return;} catch(InvalidOperationException){return;}
            if(d==null) return;
            switch(Str(d,"type")) {
                case "init":
                    booted=true;
                    if(Str(d,"previous")=="borderless" && Str(d,"mode")=="fullscreen") layout.Apply("borderless");
                    ChangeMode(Str(d,"mode"));break;
                case "display": ChangeMode(Str(d,"mode"));break;
                case "toggle-full": ChangeMode(layout.Mode=="fullscreen"?layout.ReturnMode:"fullscreen");break;
                case "exit-full": if(layout.Mode=="fullscreen") ChangeMode(layout.ReturnMode);break;
                case "move":
                    if(layout.Mode=="borderless" && WindowState==FormWindowState.Normal) {
                        Win.ReleaseCapture();Win.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);
                    }
                    break;
                case "minimize": WindowState=FormWindowState.Minimized;break;
                case "quit": Close();break;
                case "client-connect": {
                    ChatKind want=ChatClient.Parse(Str(d,"kind"));
                    if(live && want!=kind) EndClient();
                    kind=want;placement.Kind=kind;
                    live=true;forceScan=true;wakeTray=true;lastStatus=null;refresh.Start();UpdateChat();break;
                }
                case "client-close": EndClient();break;
                case "client-open":
                    if(!live) break;
                    forceScan=true;dock.RequestResume();UpdateChat();
                    if(!client.Connected) {
                        OpenInstalledClient();
                    }
                    break;
                case "draft-start": if(live && showNative)placement.BeginDraft();break;
                case "draft-cancel": placement.Cancel();break;
                case "client-draft": SubmitDraft(d);break;
                case "bounds":
                    object shown;
                    bool visible=d.TryGetValue("visible",out shown) && Object.Equals(shown,true);
                    if(visible && !showNative) dock.RequestResume();
                    showNative=visible;
                    x=Unit(d,"x");y=Unit(d,"y");w=Unit(d,"w");h=Unit(d,"h");
                    UpdateChat();break;
            }
        }
        void OpenInstalledClient() {
            if(!client.Ambiguous && client.Program!=null && !client.Connected && openedFromTray==null) openedFromTray=client;
            try{Note(client.Open());}catch(System.ComponentModel.Win32Exception){Note("请打开本机"+ChatClient.Label(kind)+"后重试。");}
        }
        void EndClient(bool exiting=false) {
            live=false;showNative=false;refresh.Stop();placement.Reset();
            dock.Restore(exiting);client=new ChatClient();openedFromTray=null;wakeTray=false;lastStatus=null;
        }
        void Status(string state) {
            if(lastStatus==state) return;
            if(state=="ready" && kind==ChatKind.QQ)QqChat.WarmUp(dock.Window);
            lastStatus=state;Notify(new{type="client-state",state,kind=ChatClient.Code(kind)});
        }
        void UpdateChat() {
            if(!live || updating || IsDisposed || Disposing || dock==null) return;
            updating=true;
            try {
                if(!showNative || !Visible || WindowState==FormWindowState.Minimized || Win.IsIconic(Handle) || w<=0 || h<=0) {
                    placement.Cancel();dock.Park();return;
                }
                if(!dock.Alive || !client.Connected) {
                    if(dock.Active){placement.Cancel();dock.SuspendView();}
                    int now=Environment.TickCount;
                    if(forceScan || unchecked(now-lastScan)>=1000) {
                        lastScan=now;forceScan=false;
                        var found=ChatClient.Discover(kind);
                        if(dock.Active && (!dock.Alive || (found.Connected && dock.Window!=found.Handle))) dock.Restore();
                        client=found;
                        if(client.Connected) {
                            string error=dock.Attach(client,openedFromTray);
                            if(error!=null){Status(error);return;}
                            openedFromTray=null;
                        } else if(wakeTray && client.Program!=null && !client.Ambiguous) {
                            OpenInstalledClient();
                        }
                        wakeTray=false;
                    }
                    if(!dock.Alive || !client.Connected) {
                        Status(client.Ambiguous?"multiple":client.Connected?"busy":client.Program==null?"closed":"tray");
                        return;
                    }
                }
                var sz=desk.ClientSize;
                var rect=desk.RectangleToScreen(Rectangle.FromLTRB(
                    (int)Math.Ceiling(x*sz.Width),(int)Math.Ceiling(y*sz.Height),
                    (int)Math.Floor((x+w)*sz.Width),(int)Math.Floor((y+h)*sz.Height)));
                string state=dock.Place(rect,layout.Mode=="fullscreen");
                Status(state);
            } finally {updating=false;}
        }
    }
}
