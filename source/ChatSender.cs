using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mayuan {
    internal sealed class ChatSender {
        [StructLayout(LayoutKind.Sequential)] struct KeyData {public ushort key,scan;public uint flags,time;public UIntPtr extra;}
        [StructLayout(LayoutKind.Explicit,Size=40)] struct Input {
            [FieldOffset(0)]public uint type;[FieldOffset(8)]public KeyData key;
        }
        [DllImport("user32.dll")] static extern uint SendInput(uint n,Input[] inputs,int size);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        readonly Form owner;readonly ChatDock dock;
        readonly Action<int,bool,string> complete;
        readonly Action<string> note;
        CancellationTokenSource pending;
        ChatControls target;
        // A closing quote menu or an occluded QQ renderer can temporarily
        // obscure the editor. Track focus while the first snapshot is missing.
        Task<QqChat> qqTarget;
        IntPtr draftWindow;
        uint draftPid;
        bool draftInterrupted;
        internal ChatKind Kind=ChatKind.WeChat;
        internal ChatSender(Form owner,ChatDock dock,Action<int,bool,string> done,Action<string> status) {
            this.owner=owner;this.dock=dock;complete=done;note=status;
            dock.Touched+=()=>{InterruptDraft();Cancel();};dock.Dropped+=Drop;
            owner.Deactivate+=(s,e)=>{if(pending==null)InterruptDraft();};
        }
        internal void BeginDraft(){
            ClearDraft();
            if(!dock.CanUse)return;
            BindDraft();
            if(Kind==ChatKind.QQ)qqTarget=QqChat.Read(dock.Window);
            else target=ChatControls.Inspect(dock.Window);
        }
        void InterruptDraft(){draftInterrupted=true;}
        void BindDraft(){
            draftWindow=dock.Window;draftPid=dock.ProcessId;draftInterrupted=false;
        }
        bool StayedInDraft(IntPtr peer){
            return peer!=IntPtr.Zero && !draftInterrupted && draftWindow==peer && draftPid==dock.ProcessId;
        }
        void ClearDraft(){target=null;qqTarget=null;draftWindow=IntPtr.Zero;draftPid=0;draftInterrupted=false;}
        internal void Cancel(){if(pending!=null)pending.Cancel();}
        internal void Reset(){Cancel();ClearDraft();}
        static Input Key(ushort k,bool up){return new Input{type=1,key=new KeyData{key=k,flags=up?2u:0u}};}
        bool Focused(IntPtr peer){return dock.Alive&&dock.Window==peer&&dock.CanUse&&Win.GetForegroundWindow()==peer;}
        async Task<bool> ActivateClient(IntPtr peer,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if(!dock.CanUse||dock.Window!=peer||Control.ModifierKeys!=Keys.None)return false;
            if(Win.GetForegroundWindow()!=peer && !Win.SetForegroundWindow(peer))return false;
            for(int i=0;i<8&&!Focused(peer);i++)await Task.Delay(25,token);
            token.ThrowIfCancellationRequested();
            return Focused(peer);
        }
        async Task<bool> FocusEditor(IntPtr peer,Point editor,CancellationToken token) {
            if(!await ActivateClient(peer,token)||!ScaledChatView.ClickSource(peer,editor))return false;
            await Task.Delay(60,token);return Focused(peer);
        }
        async Task<ChatControls> ReadWeChat(IntPtr peer,CancellationToken token) {
            for(int i=0;i<4;i++){
                token.ThrowIfCancellationRequested();
                if(!dock.CanUse || dock.Window!=peer)return null;
                var state=ChatControls.Inspect(peer);
                if(state!=null)return state;
                if(i!=3)await Task.Delay(55,token);
            }
            return null;
        }
        async Task<QqChat> ReadActiveQq(IntPtr peer,CancellationToken token,bool requireEditorFocus=false) {
            // Wait for Chromium to reattach its renderer and to publish the new
            // bounds. Retry only reads, never the paste or the Send click.
            int start=Environment.TickCount;
            for(int i=0;i<8;i++){
                token.ThrowIfCancellationRequested();
                if(!Focused(peer))return null;
                var info=await QqChat.Read(peer);
                token.ThrowIfCancellationRequested();
                if(!Focused(peer))return null;
                if(info!=null && (!requireEditorFocus || info.Focused))return info;
                if(unchecked(Environment.TickCount-start)>=1000)break;
                await Task.Delay(35+i*15,token);
            }
            return null;
        }
        static bool Paste(object data,Func<bool> valid) {
            if(!valid())return false;
            Clipboard.SetDataObject(data,true,3,25);
            uint sequence=GetClipboardSequenceNumber();
            if(!valid() || Control.ModifierKeys!=Keys.None || sequence!=GetClipboardSequenceNumber())return false;
            Input[] keys={Key(0x11,false),Key(0x56,false),Key(0x56,true),Key(0x11,true)};
            uint sent=SendInput(4,keys,Marshal.SizeOf(typeof(Input)));
            if(sent>0&&sent<4)SendInput(2,new[]{Key(0x56,true),Key(0x11,true)},Marshal.SizeOf(typeof(Input)));
            return sent==4;
        }
        internal void Send(int id,string text) {
            if(Kind==ChatKind.QQ) SendQQ(id,text);
            else SendWeChat(id,text);
        }

        // 微信：定位原生发送按钮，点输入框、粘贴、点发送，并用按钮的可用状态确认结果。
        async void SendWeChat(int id,string text) {
            if(pending!=null||String.IsNullOrWhiteSpace(text)||text.Length>30000){
                complete(id,false,"请等本次发送完成后再试。");return;
            }
            string message="请先在显示器内选一个微信会话。";bool accepted=false,clicked=false;
            var work=new CancellationTokenSource();pending=work;
            var token=work.Token;IntPtr peer=dock.Window;
            try {
                if(!dock.CanUse)return;
                var before=await ReadWeChat(peer,token);
                if(before==null){message="没有识别到当前会话的发送按钮。请先打开单聊或群聊。";return;}
                if(target==null ? !StayedInDraft(peer) : !before.SameChat(target) || (target.Quoting&&!before.Quoting)){
                    target=before;BindDraft();message="微信会话或引用已变化，请核对后再按 Enter。";return;
                }
                target=before;
                if(before.Enabled){message="微信输入框已有草稿。请先处理，再从麻园发送。";return;}
                if(!await FocusEditor(peer,before.Editor,token)){message="微信焦点已变化，文字保留在打字条。";return;}
                var now=await ReadWeChat(peer,token);
                if(!before.SameChat(now)||before.Quoting!=now.Quoting||now.Enabled){message="微信会话、引用或草稿已变化，文字保留在打字条。";return;}
                if(!Paste(text,()=>!token.IsCancellationRequested&&Focused(peer))){message="微信没有接收粘贴，文字保留在打字条。";return;}
                message="还未确认微信接收文字，请查看原生输入框。";
                for(int i=0;i<12;i++){
                    await Task.Delay(60,token);if(!Focused(peer))return;
                    now=ChatControls.Inspect(peer);if(now==null)continue;
                    if(!before.SameChat(now)||before.Quoting!=now.Quoting)return;
                    if(!now.Enabled)continue;
                    token.ThrowIfCancellationRequested();
                    if(!Focused(peer))return;
                    clicked=ScaledChatView.ClickSource(peer,now.Send);
                    if(!clicked)return;
                    break;
                }
                if(!clicked)return;
                message="已点击微信发送，请核对会话中的消息。";
                for(int i=0;i<10;i++){
                    await Task.Delay(70,token);
                    if(!Focused(peer))break;
                    now=ChatControls.Inspect(peer);
                    if(now==null)continue;
                    if(!before.SameChat(now))break;
                    if(!now.Enabled&&!now.Quoting){accepted=true;ClearDraft();message="微信已接收发送操作。";break;}
                }
            } catch(OperationCanceledException){message=clicked?"已点击微信发送，请核对消息。":"发送已中止，请核对当前草稿。";}
              catch(ExternalException){message="微信或剪贴板暂时不可用，请核对草稿。";}
            finally {
                if(pending==work)pending=null;work.Dispose();
                if(Focused(peer)&&!owner.IsDisposed)Win.SetForegroundWindow(owner.Handle);
                if(!owner.IsDisposed)complete(id,accepted,message);
            }
        }

        // QQNT receives clicks in the same client coordinates as the thumbnail.
        // Never move the system cursor or press Enter in an unverified field.
        async void SendQQ(int id,string text) {
            if(pending!=null || String.IsNullOrWhiteSpace(text) || text.Length>30000){
                complete(id,false,"请等本次发送完成后再试。");return;
            }
            var work=new CancellationTokenSource();pending=work;
            var token=work.Token;var peer=dock.Window;
            bool accepted=false,submitted=false;
            string message="请先在 QQ 打开一个会话，或直接在 QQ 输入框里打字。";
            try {
                var initial=qqTarget;
                bool uninterrupted=initial!=null && StayedInDraft(peer);
                if(!await ActivateClient(peer,token)){
                    message="QQ 未能获得焦点，文字保留在打字条。";return;
                }
                var bound=initial==null?null:await initial;
                var before=await ReadActiveQq(peer,token);
                if(before==null)return;
                // A missing snapshot is not a changed conversation. If focus left
                // the pad or the user touched QQ, require explicit confirmation.
                bool confirm=bound!=null ? !before.SameChat(bound) : !uninterrupted;
                BindDraft();qqTarget=Task.FromResult(before);
                if(confirm) {
                    message="请核对当前 QQ 会话，确认后再按 Enter 发送。";return;
                }
                if(!before.CanType){message="QQ 输入框已有正文或无法确认内容，请先检查。";return;}
                if(bound!=null && bound.CanType && !bound.Empty && !bound.SameInput(before)){
                    message="QQ 引用已变化，请核对后再按 Enter。";return;
                }
                message="QQ 会话或焦点已变化，文字保留在打字条。";
                if(!await FocusEditor(peer,before.Editor,token))return;
                var current=await ReadActiveQq(peer,token,true);
                if(!before.SameInput(current)||!current.Focused||!Focused(peer))return;
                if(!Paste(text,()=>!token.IsCancellationRequested&&Focused(peer))){
                    message="QQ 没有接收粘贴，文字保留在打字条。";return;
                }
                message="请在 QQ 输入框里核对草稿，尚未点击发送。";
                for(int i=0;i<5;i++){
                    await Task.Delay(80,token);
                    if(!Focused(peer))return;
                    current=await QqChat.Read(peer);
                    token.ThrowIfCancellationRequested();
                    if(!Focused(peer))return;
                    if(current==null)continue;
                    if(!before.SameChat(current)||!current.Focused)return;
                    if(!before.MatchesPaste(current,text))continue;
                    submitted=ScaledChatView.ClickSource(peer,current.Send);
                    break;
                }
                if(!submitted)return;
                message="已点击 QQ 发送，请核对消息，避免重复提交。";
                for(int i=0;i<5;i++){
                    await Task.Delay(110,token);
                    if(!Focused(peer))return;
                    current=await QqChat.Read(peer);
                    if(current==null)continue;
                    if(!before.SameChat(current))return;
                    if(current.Empty){
                        accepted=true;ClearDraft();message="QQ 已接收发送操作。";break;
                    }
                }
            } catch(OperationCanceledException){message=submitted?"已点击 QQ 发送，请核对消息。":"发送已中止，请核对当前草稿。";}
              catch(ExternalException){message="QQ 或剪贴板暂时不可用，请核对草稿。";}
            finally {
                if(pending==work)pending=null;work.Dispose();
                if(Focused(peer)&&!owner.IsDisposed)Win.SetForegroundWindow(owner.Handle);
                if(!owner.IsDisposed)complete(id,accepted,message);
            }
        }

        async void Drop(IDataObject data) {
            if(pending!=null||!dock.CanUse)return;
            var peer=dock.Window;
            string label=ChatClient.Label(Kind);
            var work=new CancellationTokenSource();pending=work;
            try {
                // The drag object's lifetime can end on return to the message loop.
                var local=new DataObject();
                string fmt=data.GetDataPresent(DataFormats.FileDrop)?DataFormats.FileDrop:
                           data.GetDataPresent(DataFormats.Bitmap)?DataFormats.Bitmap:DataFormats.UnicodeText;
                var value=data.GetData(fmt);if(value==null)return;local.SetData(fmt,value);
                bool ready;
                if(Kind==ChatKind.QQ) {
                    if(!await ActivateClient(peer,work.Token))return;
                    var qq=await ReadActiveQq(peer,work.Token);
                    if(qq==null || !qq.Empty){note("请先打开 QQ 会话并检查输入框里的草稿。");return;}
                    if(!await FocusEditor(peer,qq.Editor,work.Token))return;
                    var now=await ReadActiveQq(peer,work.Token,true);
                    ready=qq.SameChat(now)&&now.Focused&&now.Empty;
                } else {
                    var state=ChatControls.Inspect(peer);
                    if(state==null){note("请先选中要接收附件的微信会话。");return;}
                    ready=await FocusEditor(peer,state.Editor,work.Token)&&state.SameChat(ChatControls.Inspect(peer));
                }
                work.Token.ThrowIfCancellationRequested();
                if(ready && Paste(local,()=>Focused(peer)&&!work.IsCancellationRequested))
                    note("请在"+label+"中确认拖入的内容。");
                else note(label+"未接收拖入的内容，请核对当前会话。");
            }catch(OperationCanceledException){}catch(ExternalException){note(label+"未接收拖入的内容。");}
            finally{if(pending==work)pending=null;work.Dispose();}
        }
    }
}
