enum ChatKind {WeChat,QQ}
    class Form {
        internal event EventHandler Deactivate;
        internal IntPtr Handle=(IntPtr)2;
        internal bool IsDisposed=false;
    }
    class Control {internal static Keys ModifierKeys=Keys.None;}
    class ChatDock {
        internal event Action Touched;
        internal event Action<IDataObject> Dropped;
        internal bool Alive=true,CanUse=true,IsDeskOrClientForeground=true;
        internal IntPtr Window=(IntPtr)1;
        internal uint ProcessId=4;
    }
    class ChatControls {internal static ChatControls Inspect(IntPtr p){throw new Exception();}}
    static class Win {
        static IntPtr foreground=(IntPtr)2;
        internal static bool SetForegroundWindow(IntPtr w){foreground=w;return true;}
        internal static IntPtr GetForegroundWindow(){return foreground;}
    }
    static class ScaledChatView {
        internal static bool ClickSource(IntPtr root,Point point) {
            if(point==Lab.Editor){Lab.ClickCalls++;Lab.Focused=true;return true;}
            if(point!=Lab.Submit)throw new Exception("unexpected click");
            Lab.ClickCalls++;
            Lab.Clicks++;
            Lab.Received=Lab.Text;
            if(Lab.Ack)Lab.Text="";
            return true;
        }
    }
    static class Lab {
        internal static IntPtr Renderer;
        internal static string Title,Text,Received,Message;
        internal static bool Focused,Ack,Stall;
        internal static int Cold,BeginCold,Clicks,ClickCalls,Pastes,Ends;
        internal static Point Editor=new Point(501,450),Submit=new Point(690,500);
        static bool tail,changeAtEnd;
        static TaskCompletionSource<bool> finished;
        static int callbacks;
        static ChatSender sender;
        static ChatDock dock;
        internal static bool End(ushort k,bool ext){
            Ends++;
            if(k!=0x23 || !ext || !Focused)return false;
            tail=true;
            if(changeAtEnd)Title="新会话";
            return true;
        }
        internal static bool Paste(string data){
            if(!tail||!Focused)throw new Exception("not at tail");
            Pastes++;Text+=data;tail=false;return true;
        }
        static void Setup(string old,bool missInitialRead=false){
            Text=old;Title="模拟";Received=null;Message=null;Cold=Clicks=ClickCalls=Pastes=Ends=callbacks=0;
            Focused=Ack=true;Stall=changeAtEnd=tail=false;Renderer=(IntPtr)3;
            BeginCold=missInitialRead?1:0;
            dock=new ChatDock();
            sender=new ChatSender(new Form(),dock,(id,ok,note)=>{callbacks++;Message=note;finished.TrySetResult(ok);},s=>{});
            sender.Kind=ChatKind.QQ;
            sender.BeginDraft();
        }
        static async Task<bool> Run(){
            finished=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            sender.Send(1,"收到");
            if(await Task.WhenAny(finished.Task,Task.Delay(8500))!=finished.Task)throw new Exception("hung");
            return await finished.Task;
        }
        static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
        static async Task Suite(){
            foreach(string old in new[]{"","草稿","群友：\n引用\n@群友 ","第一行\r\n第二行","图片\ufffc ", "收到"}){
                Setup(old);
                Check(await Run() && Received==old+"收到" && Clicks==1 && Pastes==1 && callbacks==1 && Text=="","one local send with prefix length "+old.Length);
            }
            Setup("现有草稿");
            Focused=false;Cold=3;Renderer=(IntPtr)5;
            Check(await Run() && Received=="现有草稿收到" && Clicks==1 && Pastes==1,"renderer wake, focus fallback");
            Setup("原文");changeAtEnd=true;
            Check(!await Run() && Pastes==0 && Clicks==0 && Text=="原文","switch during append cancels");
            Setup("原文");Title="新会话";
            Check(!await Run() && Pastes==0 && Clicks==0,"changed chat before submit");
            Setup("原文");Ack=false;
            Check(!await Run() && Clicks==1 && Text=="原文收到","uncertain send returns");
            Check(!await Run() && Clicks==1 && Pastes==1 && Text=="原文收到","retry cannot duplicate pending text");
            Setup("");Stall=true;
            Check(!await Run() && Pastes==0 && Clicks==0 && callbacks==1,"hung editor cancelled at 6.5 s");
            Stall=false;
            Check(await Run() && Clicks==1 && Pastes==1,"new submission works after timeout");
            await FirstReadNull();
            await RendererRebind();
        }
        static async Task FirstReadNull(){
            Setup("原文",true);
            bool first=await Run();
            Check(!first && Ends==0 && Pastes==0 && Clicks==0 && ClickCalls==0 && Text=="原文" && Received==null &&
                Message!=null && Message.Contains("核对") && callbacks==1,
                "missing first draft read asks for review before End, Paste or Click");
            Check(await Run() && Received=="原文收到" && Text=="" && Ends==1 && Pastes==1 && Clicks==1 &&
                ClickCalls==1 && callbacks==2,"second confirmation sends exactly once");
        }
        static async Task RendererRebind(){
            Setup("原文");Ack=false;
            Check(!await Run() && Received=="原文收到" && Text=="原文收到" && Pastes==1 && Clicks==1,
                "first unacknowledged send keeps appended text");
            Renderer=(IntPtr)9;
            bool retry=await Run();
            Check(!retry && Received=="原文收到" && Text=="原文收到" && Pastes==1 && Clicks==1,
                "renderer change keeps appended draft without another Paste or Click");
        }
        static int Main(string[] args){
            try { RunSuite(args);return 0; }
            catch(Exception ex){Console.Error.WriteLine("FAIL "+ex.Message);return 1;}
        }
        static void RunSuite(string[] args){
            if(args.Length==0){Suite().GetAwaiter().GetResult();return;}
            foreach(string arg in args){
                if(arg=="--first-read-null")FirstReadNull().GetAwaiter().GetResult();
                else if(arg=="--renderer-retry")RendererRebind().GetAwaiter().GetResult();
                else throw new Exception("unknown test argument: "+arg);
            }
        }
    }
