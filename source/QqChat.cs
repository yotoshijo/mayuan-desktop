using System;
using System.Drawing;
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
            if(!SameChat(after) || !after.Enabled || !after.Focused)return false;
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
        static QqChat Inspect(IntPtr window,uint pid,QqChat focusTarget,CancellationToken token) {
            try {
                if(window==IntPtr.Zero || pid==0 || Win.Pid(window)!=pid)return null;
                IntPtr renderer=FindWindowEx(window,IntPtr.Zero,"Chrome_RenderWidgetHostHWND",null);
                if(renderer==IntPtr.Zero || Win.Pid(renderer)!=pid)return null;
                var iid=typeof(IAccessible).GUID;IAccessible root;
                if(AccessibleObjectFromWindow(renderer,0xFFFFFFFCu,ref iid,out root)!=0 || root==null)return null;
                var origin=ScaledChatView.Origin(window);
                var size=ScaledChatView.ClientPixels(window);
                double scale=Math.Max(1,ChatDock.GetDpiForWindow(window)/96.0);
                var editor=EditorAt(root,origin,size,scale);
                if(editor==null)return null;
                var field=Box(editor,origin);
                var send=SendAt(root,origin,field,size,scale);
                if(send==null)return null;
                var title=ChatTitle(root,origin,field,scale);
                if(String.IsNullOrEmpty(title))return null;
                string value=editor.get_accValue(0);
                var result=new QqChat {
                    window=window,renderer=renderer,title=title,Editor=Center(field),Send=Center(Box(send,origin)),
                    Enabled=(State(send)&AccessibleStates.Unavailable)==0,
                    Focused=(State(editor)&AccessibleStates.Focused)!=0,Text=Normalize(value)
                };
                if(Win.Pid(window)!=pid || ScaledChatView.Origin(window)!=origin ||
                   ScaledChatView.ClientPixels(window)!=size)return null;
                if(!result.Focused && Win.GetForegroundWindow()==window)
                    result.FocusPoint=TextPoint(root,origin,field,scale);
                if(focusTarget!=null) {
                    if(token.IsCancellationRequested || !focusTarget.SameChat(result) ||
                       Win.GetForegroundWindow()!=window)return null;
                    // Focus the editor itself without clicking a card, link, or mention.
                    if(!result.Focused)editor.accSelect(1,0); // SELFLAG_TAKEFOCUS, CHILDID_SELF
                }
                return result;
            } catch(COMException){} catch(InvalidCastException){} catch(ArgumentException){}
              catch(InvalidOperationException){} catch(NotImplementedException){}
            return null;
        }
        internal static Task<QqChat> Read(IntPtr window) {
            return Find(window,null,CancellationToken.None);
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
                return finished==work ? await work : null;
            }
        }
    }
}
