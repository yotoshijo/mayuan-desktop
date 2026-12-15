using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Accessibility;

namespace Mayuan {
    // QQNT exposes its editable area as an accessible grouping, not a Win32 edit.
    // Query the renderer at a few points instead of walking the entire message history.
    // A point is only used for discovery. Clicks require the actual control's bounds.
    internal sealed class QqChat {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("oleacc.dll")]
        static extern int AccessibleObjectFromWindow(IntPtr window,uint id,ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)]out IAccessible result);
        [DllImport("oleacc.dll")]
        static extern int WindowFromAccessibleObject(IAccessible node,out IntPtr window);

        internal Point Editor,Send;
        internal Point? FocusPoint;
        internal bool Enabled,Focused;
        internal string Text;
        string title;
        IntPtr window,renderer;
        internal bool SameConversation(QqChat other) {
            return other!=null && window==other.window && !String.IsNullOrEmpty(title) && title==other.title;
        }
        internal bool SameChat(QqChat other) {
            return SameConversation(other) && renderer==other.renderer;
        }
        internal bool Empty {get{return !Enabled && Text=="";}}
        internal bool MatchesAppend(QqChat after,string text) {
            return SameChat(after) && after.Enabled && after.Focused && ContainsAppend(after,text);
        }
        // A renderer change must never authorize a click. It also must not
        // defeat duplicate detection after a paste with no acknowledgement.
        internal bool ContainsAppend(QqChat after,string text) {
            if(!SameConversation(after))return false;
            var addition=Normalize(text);
            if(String.IsNullOrEmpty(addition) || String.IsNullOrEmpty(after.Text) || after.Text==Text ||
               !after.Text.EndsWith(addition,StringComparison.Ordinal))return false;
            // MSAA only exposes the text it can represent. Compare any exposed
            // prefix as a whole and leave rich content in QQ's own editor.
            return Text==null ||
                   after.Text.Substring(0,after.Text.Length-addition.Length).TrimEnd()==Text;
        }
        internal static string Normalize(string s) {
            return s==null?null:s.Replace("\r\n","\n").Replace('\r','\n').Replace('\u00a0',' ').Trim();
        }
        static Rectangle Box(IAccessible a,Point origin) {
            int x,y,w,h;
            a.accLocation(out x,out y,out w,out h,0);
            return new Rectangle(x-origin.X,y-origin.Y,w,h);
        }
        static AccessibleRole Role(IAccessible a){return (AccessibleRole)Convert.ToInt32(a.get_accRole(0));}
        static AccessibleStates State(IAccessible a){return (AccessibleStates)Convert.ToInt32(a.get_accState(0));}
        static IAccessible Hit(IAccessible root,Point origin,int x,int y) {
            return root.accHitTest(origin.X+x,origin.Y+y) as IAccessible;
        }
        static Point Center(Rectangle r){return new Point(r.X+r.Width/2,r.Y+r.Height/2);}
        // Only click a point that resolves to the editor or ordinary text.
        // Cards, buttons and links can be interactive even inside a composer.
        static Point? TextPoint(IAccessible root,Point origin,Rectangle field,double scale) {
            int inset=(int)Math.Round(14*scale);
            foreach(int y in new[]{field.Bottom-inset,field.Top+field.Height/2}) {
                var point=new Point(field.Right-inset,y);
                var node=Hit(root,origin,point.X,point.Y);
                for(int depth=0;node!=null && depth<6;depth++,node=node.accParent as IAccessible) {
                    var role=Role(node);
                    if((role==AccessibleRole.Grouping || role==AccessibleRole.Text) &&
                       Box(node,origin)==field && (State(node)&AccessibleStates.Focusable)!=0)return point;
                    if(role!=AccessibleRole.StaticText && role!=AccessibleRole.WhiteSpace &&
                       role!=AccessibleRole.Grouping && role!=AccessibleRole.Text)break;
                }
            }
            return null;
        }
        static IAccessible EditorAt(IAccessible root,Point origin,Size size,double scale) {
            foreach(int offset in new[]{78,60,95})
            foreach(int percent in new[]{60,54,70,47,78}) {
                int y=size.Height-(int)Math.Round(offset*scale);
                var a=Hit(root,origin,size.Width*percent/100,y);
                for(int depth=0;depth<8 && a!=null;depth++,a=a.accParent as IAccessible) {
                    var role=Role(a);
                    if(role!=AccessibleRole.Grouping && role!=AccessibleRole.Text)continue;
                    var r=Box(a,origin);
                    if(r.Left<size.Width/6 || r.Width<125*scale || r.Height<20*scale ||
                       r.Top<size.Height/4 || r.Bottom>size.Height-24*scale)continue;
                    var state=State(a);
                    if((state&AccessibleStates.Focusable)!=0 &&
                       (state&(AccessibleStates.ReadOnly|AccessibleStates.Unavailable))==0)return a;
                }
            }
            return null;
        }
        static IAccessible SendAt(IAccessible root,Point origin,Rectangle editor,Size size,double scale) {
            int y=size.Height-(int)Math.Round(33*scale);
            foreach(int offset in new[]{84,76,95,65}) {
                var a=Hit(root,origin,editor.Right-(int)Math.Round(offset*scale),y);
                for(int depth=0;depth<3 && a!=null;depth++,a=a.accParent as IAccessible) {
                    if(Role(a)!=AccessibleRole.PushButton)continue;
                    string name=(a.get_accName(0)??"").Trim();
                    if(name!="发送" && name!="发送(S)" && name!="Send")continue;
                    var r=Box(a,origin);
                    if(r.Width>10 && r.Height>10 && r.Top>=editor.Bottom-2*scale &&
                       r.Left>=editor.Left && r.Right<=editor.Right+2*scale && r.Bottom<=size.Height)
                        return a;
                }
            }
            return null;
        }
        static string ChatTitle(IAccessible root,Point origin,Rectangle editor,double scale) {
            // The title sits immediately to the right of the conversation list. Some
            // QQ layouts have a separate account bar above the chat header.
            foreach(int row in new[]{65,26}) {
                var a=Hit(root,origin,editor.Left+(int)Math.Round(22*scale),(int)Math.Round(row*scale));
                if(a==null)continue;
                var role=Role(a);
                if(role!=AccessibleRole.StaticText && role!=AccessibleRole.PushButton)continue;
                var r=Box(a,origin);
                if(r.Left<editor.Left || r.Left>editor.Left+40*scale || r.Height>45*scale)continue;
                var value=(a.get_accName(0)??"").Trim();
                if(value.Length>0)return value;
            }
            return null;
        }
        static IAccessible Client(IntPtr handle) {
            var iid=typeof(IAccessible).GUID;IAccessible root;
            return AccessibleObjectFromWindow(handle,0xFFFFFFFCu,ref iid,out root)==0?root:null;
        }
        // QQ can park its legacy HWND on a hidden host while the live document
        // remains under the attached window. Only follow that window's MSAA
        // containers. Never enumerate other QQ windows or descend into messages.
        static bool FitsViewport(Rectangle box,Size size) {
            return box.Width>0 && box.Height>0 && Math.Abs(box.Left)<=4 && Math.Abs(box.Top)<=4 &&
                   Math.Abs(box.Right-size.Width)<=4 && Math.Abs(box.Bottom-size.Height)<=4;
        }
        static bool CollectDocument(IAccessible node,IntPtr window,Point origin,Size size,
                                    int depth,ref int budget,ref IAccessible document,CancellationToken token) {
            if(token.IsCancellationRequested || depth>12 || --budget<0)return false;
            var role=Role(node);
            if(role==AccessibleRole.Document) {
                var box=Box(node,origin);
                if((State(node)&AccessibleStates.Invisible)!=0 || box.Width==0 || box.Height==0)return true;
                IntPtr owner;
                if(document!=null || !FitsViewport(box,size) ||
                   WindowFromAccessibleObject(node,out owner)!=0 || owner!=window)return false;
                document=node;
                return true;
            }
            if(role!=AccessibleRole.Pane && role!=AccessibleRole.Client &&
               role!=AccessibleRole.Window && role!=AccessibleRole.Grouping)return true;
            int count=node.accChildCount;
            if(count>8)return false;
            for(int i=1;i<=count;i++) {
                var child=node.get_accChild(i) as IAccessible;
                if(child!=null && !CollectDocument(child,window,origin,size,depth+1,ref budget,ref document,token))
                    return false;
            }
            return true;
        }
        static readonly object logLock=new object();
        static string lastStage;
        static void Trace(string stage) {
            // Stage codes only. No names, editor values or clipboard data.
            lock(logLock) {
                if(stage==lastStage)return;
                try {
                    var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MayuanDesk");
                    var path=Path.Combine(dir,"qq-bridge.log");
                    var line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+stage+Environment.NewLine;
                    if(File.Exists(path) && new FileInfo(path).Length>=131072)File.WriteAllText(path,line);
                    else File.AppendAllText(path,line);
                    lastStage=stage;
                } catch(IOException){} catch(UnauthorizedAccessException){}
            }
        }
        static QqChat Inspect(IntPtr window,uint pid,QqChat focusTarget,CancellationToken token) {
            string route="window",stage="check";
            try {
                if(token.IsCancellationRequested || window==IntPtr.Zero || pid==0 || Win.Pid(window)!=pid ||
                   !Win.IsWindowVisible(window) || Win.IsIconic(window))return null;
                var origin=ScaledChatView.Origin(window);
                var size=ScaledChatView.ClientPixels(window);
                double scale=Math.Max(1,ChatDock.GetDpiForWindow(window)/96.0);
                // Prefer a stable document throughout focus, paste and confirmation.
                // Chromium can detach and reattach the child in the same keystroke.
                IntPtr renderer=window;
                IAccessible root=null;
                route="main";stage="document";
                try {
                    var frame=Client(window);
                    int budget=32;
                    if(frame!=null && !CollectDocument(frame,window,origin,size,0,ref budget,ref root,token))
                        return null;
                } catch(COMException){root=null;}
                if(token.IsCancellationRequested)return null;
                if(root==null) {
                    // Older builds may expose a document only on the direct child.
                    // Its WS_VISIBLE flag can be false even when the document is live.
                    renderer=FindWindowEx(window,IntPtr.Zero,"Chrome_RenderWidgetHostHWND",null);
                    if(renderer==IntPtr.Zero || Win.Pid(renderer)!=pid)return null;
                    route="child";stage="client";
                    root=Client(renderer);
                    if(root==null || !FitsViewport(Box(root,origin),size))return null;
                }
                if(token.IsCancellationRequested)return null;
                stage="editor";
                var editor=EditorAt(root,origin,size,scale);
                if(editor==null)return null;
                var field=Box(editor,origin);
                stage="send";
                var send=SendAt(root,origin,field,size,scale);
                if(send==null)return null;
                stage="title";
                var title=ChatTitle(root,origin,field,scale);
                if(String.IsNullOrEmpty(title))return null;
                stage="value";
                string value=editor.get_accValue(0);
                var result=new QqChat {
                    window=window,renderer=renderer,title=title,Editor=Center(field),Send=Center(Box(send,origin)),
                    Enabled=(State(send)&AccessibleStates.Unavailable)==0,
                    Focused=(State(editor)&AccessibleStates.Focused)!=0,Text=Normalize(value)
                };
                stage="changed";
                if(token.IsCancellationRequested || Win.Pid(window)!=pid || Win.Pid(renderer)!=pid ||
                   !Win.IsWindowVisible(window) || Win.IsIconic(window) || ScaledChatView.Origin(window)!=origin ||
                   ScaledChatView.ClientPixels(window)!=size || !FitsViewport(Box(root,origin),size))return null;
                stage="focus";
                if(!result.Focused && Win.GetForegroundWindow()==window)
                    result.FocusPoint=TextPoint(root,origin,field,scale);
                if(focusTarget!=null) {
                    if(token.IsCancellationRequested || !focusTarget.SameChat(result) ||
                       Win.GetForegroundWindow()!=window)return null;
                    // Focus the editor itself without clicking a card, link, or mention.
                    if(!result.Focused)editor.accSelect(1,0); // SELFLAG_TAKEFOCUS, CHILDID_SELF
                }
                stage="ready";
                return result;
            } catch(COMException){} catch(InvalidCastException){} catch(ArgumentException){}
              catch(InvalidOperationException){} catch(NotImplementedException){}
              finally { if(!token.IsCancellationRequested)Trace(route+"/"+stage); }
            return null;
        }
        internal static Task<QqChat> Read(IntPtr window) {
            return Find(window,null,CancellationToken.None);
        }
        // An idle renderer may initially publish a 0x0 document. Let MSAA
        // initialize when QQ is placed. Never bind a draft to this early read.
        internal static async void WarmUp(IntPtr window) {
            try { await Read(window); }
            catch(ExternalException){Trace("warm/unavailable");}
            catch(InvalidOperationException){Trace("warm/changed");}
        }
        internal static Task<QqChat> ReadCurrent(IntPtr window,CancellationToken token) {
            return Find(window,null,token);
        }
        internal static Task<QqChat> RequestEditorFocus(IntPtr window,QqChat target,CancellationToken token) {
            return Find(window,target,token);
        }
        static async Task<QqChat> Find(IntPtr window,QqChat focusTarget,CancellationToken token) {
            uint pid=Win.Pid(window);
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                var stop=limit.Token;
                var work=Task.Run(()=>Inspect(window,pid,focusTarget,stop),stop);
                var timeout=Task.Delay(Win.GetForegroundWindow()==window?1250:800,stop);
                var finished=await Task.WhenAny(work,timeout);
                limit.Cancel();
                token.ThrowIfCancellationRequested();
                if(finished!=work)Trace("read/timeout");
                return finished==work ? await work : null;
            }
        }
    }
}
