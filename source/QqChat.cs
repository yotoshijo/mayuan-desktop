using System;
using System.Drawing;
using System.Runtime.InteropServices;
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
        internal bool Enabled,Focused;
        internal string Text;
        string replyPrefix;
        bool hasQuote;
        string title;
        IntPtr window,renderer;
        internal bool SameChat(QqChat other) {
            return other!=null && window==other.window && renderer==other.renderer &&
                   !String.IsNullOrEmpty(title) && title==other.title;
        }
        internal bool Empty {get{return !Enabled && Text=="";}}
        internal bool CanType {get{return Empty || replyPrefix!=null;}}
        internal bool SameInput(QqChat other) {
            return SameChat(other) && CanType && other.CanType && replyPrefix==other.replyPrefix;
        }
        internal bool MatchesPaste(QqChat after,string text) {
            if(!SameChat(after) || !CanType || !after.Enabled || !after.Focused)return false;
            if(replyPrefix==null)return after.Text==Normalize(text);
            return after.hasQuote && after.Text==Normalize(replyPrefix+text);
        }
        internal static string Normalize(string s) {
            return s==null?null:s.Replace("\r\n","\n").Replace('\r','\n').Trim();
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
        static IAccessible Child(IAccessible parent,int index) {
            return parent==null?null:parent.get_accChild(index) as IAccessible;
        }
        // QQNT represents a quote as a card in the first paragraph. The next
        // paragraph can contain an atomic @mention followed by a space. A plain
        // text draft resembling "name: ... @name" must never qualify.
        void InspectQuote(IAccessible editor,Point origin,Rectangle field,string value,double scale) {
            if(String.IsNullOrEmpty(value))return;
            value=value.Replace("\r\n","\n").Replace('\r','\n');
            int end=value.IndexOf('\n');
            if(end<2 || (value[end-1]!=':' && value[end-1]!='：'))return;
            int paragraphs=editor.accChildCount;
            if(paragraphs<2)return;
            var row=Child(editor,1);
            if(row==null || row.accChildCount!=1)return;
            var card=Child(row,1);
            if(card==null || Role(card)!=AccessibleRole.Grouping || card.accChildCount<2)return;
            var header=Child(card,1);
            int parts=header==null?0:header.accChildCount;
            if(parts<2)return;
            var colon=Child(header,parts);
            if(colon==null || colon.get_accName(0)!=value.Substring(end-1,1))return;
            hasQuote=true;
            if(paragraphs!=2)return;
            var body=Child(editor,2);
            if(body==null)return;
            int count=body.accChildCount;
            if(count>2)return;
            var bounds=Rectangle.Intersect(field,Box(body,origin));
            if(bounds.Height<4*scale || bounds.Width<60*scale)return;
            string mention=null;
            for(int i=1;i<=count;i++){
                var part=Child(body,i);
                if(part==null)return;
                var role=Role(part);
                // With no automatic mention (e.g. quoting your own message),
                // QQNT exposes the empty paragraph as a WhiteSpace line break.
                // Accept it only in the verified body of a disabled composer.
                if(role==AccessibleRole.WhiteSpace && !Enabled && count==1 &&
                   String.IsNullOrWhiteSpace(part.get_accName(0)))continue;
                if(role==AccessibleRole.StaticText && String.IsNullOrWhiteSpace(part.get_accName(0)))continue;
                if(i!=1 || role!=AccessibleRole.Grouping || part.accChildCount!=1)return;
                var chip=Child(part,1);
                if(chip==null || Role(chip)!=AccessibleRole.StaticText)return;
                mention=chip.get_accName(0);
                if(String.IsNullOrEmpty(mention) || mention[0]!='@' || mention.Length<2)return;
            }
            if(mention!=null) {
                if(!value.TrimEnd().EndsWith("\n"+mention,StringComparison.Ordinal))return;
                replyPrefix=value.TrimEnd('\n');
            } else {
                if(Enabled || !value.EndsWith("\n",StringComparison.Ordinal))return;
                replyPrefix=value.TrimEnd('\n')+"\n";
            }
            // Keep the caret after the mention, away from the quote and its X.
            Editor=new Point(bounds.Right-(int)Math.Round(8*scale),bounds.Top+bounds.Height/2);
        }
        static IAccessible EditorAt(IAccessible root,Point origin,Size size,double scale) {
            int y=size.Height-(int)Math.Round(78*scale);
            foreach(int percent in new[]{60,54,70}) {
                var a=Hit(root,origin,size.Width*percent/100,y);
                for(int depth=0;depth<5 && a!=null;depth++,a=a.accParent as IAccessible) {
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
        static QqChat Inspect(IntPtr window,uint pid) {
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
                result.InspectQuote(editor,origin,field,value,scale);
                if(Win.Pid(window)!=pid || ScaledChatView.Origin(window)!=origin ||
                   ScaledChatView.ClientPixels(window)!=size)return null;
                return result;
            } catch(COMException){} catch(InvalidCastException){} catch(ArgumentException){}
              catch(InvalidOperationException){} catch(NotImplementedException){}
            return null;
        }
        internal static async Task<QqChat> Read(IntPtr window) {
            uint pid=Win.Pid(window);
            var work=Task.Run(()=>Inspect(window,pid));
            return await Task.WhenAny(work,Task.Delay(Win.GetForegroundWindow()==window?2400:1400))==work ? await work : null;
        }
    }
}
