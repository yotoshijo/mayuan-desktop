        static readonly IntPtr main=(IntPtr)10,child=(IntPtr)11;
        static IAccessible frame,legacy,doc,editorNode,sendNode,header;
        static IntPtr direct;
        static int failures;
        static class Win {
            internal static uint Pid(IntPtr h){return h==main||h==child ? 7u:0u;}
            internal static bool IsIconic(IntPtr h){return false;}
            internal static bool IsWindowVisible(IntPtr h){return Pid(h)!=0;}
            internal static IntPtr GetForegroundWindow(){return main;}
        }
        static class ScaledChatView {
            internal static Point Origin(IntPtr w){return new Point(1919,-724);}
            internal static Size ClientPixels(IntPtr w){return new Size(1308,725);}
        }
        static class ChatDock {internal static uint GetDpiForWindow(IntPtr h){return 120;}}
        static IntPtr FindWindowEx(IntPtr p,IntPtr a,string cls,string title){return direct;}
        static int AccessibleObjectFromWindow(IntPtr h,uint id,ref Guid iid,out IAccessible result){
            result=h==main?frame:legacy;return result==null?-1:0;
        }
        static int WindowFromAccessibleObject(IAccessible node,out IntPtr h){h=node.owner;return 0;}
        class IAccessible {
            internal IntPtr owner=main;
            internal Rectangle area;
            internal AccessibleRole role;
            internal AccessibleStates state;
            internal string name="";
            internal List<IAccessible> kids=new List<IAccessible>();
            internal int accChildCount{get{if(role==AccessibleRole.Document)throw new Exception("entered message tree");return kids.Count;}}
            internal object get_accChild(int i){return kids[i-1];}
            internal object accParent {get{return null;}}
            internal object get_accRole(int i){return role;}
            internal object get_accState(int i){return state;}
            internal string get_accValue(int i){return "";}
            internal string get_accName(int i){return name;}
            internal void accSelect(int flag,int i){throw new Exception("read attempted focus");}
            internal void accLocation(out int x,out int y,out int w,out int h,int i){
                x=area.X+1919;y=area.Y-724;w=area.Width;h=area.Height;
            }
            internal object accHitTest(int x,int y){
                if(role!=AccessibleRole.Document)return null;
                foreach(var a in new[]{editorNode,sendNode,header})if(a.area.Contains(x-1919,y+724))return a;
                return null;
            }
        }
        static IAccessible Frame(int depth,params IAccessible[] nodes){
            var a=new IAccessible{role=AccessibleRole.Pane};
            a.kids.AddRange(nodes);
            for(int n=1;n<depth;n++){
                var p=new IAccessible{role=AccessibleRole.Pane};
                p.kids.Add(a);a=p;
            }
            return a;
        }
        static void Reset(){
            direct=IntPtr.Zero;legacy=null;
            doc=new IAccessible{role=AccessibleRole.Document,area=new Rectangle(-1,-1,1309,725),state=AccessibleStates.ReadOnly|AccessibleStates.Focusable};
            frame=Frame(7,new IAccessible{role=AccessibleRole.Client},doc);
            editorNode=new IAccessible{role=AccessibleRole.Grouping,state=AccessibleStates.Focusable|AccessibleStates.Focused,area=new Rectangle(377,554,701,95)};
            sendNode=new IAccessible{role=AccessibleRole.PushButton,name="发送",area=new Rectangle(955,666,36,36),state=AccessibleStates.Unavailable};
            header=new IAccessible{role=AccessibleRole.StaticText,name="local",area=new Rectangle(400,70,281,26)};
        }
        static void Test(string label,bool expected){
            var q=Read(main).GetAwaiter().GetResult();
            bool ok=expected ? q!=null && q.Editor==new Point(727,601) && q.Send==new Point(973,684) && q.Focused && q.Empty && q.title=="local":q==null;
            Console.WriteLine((ok?"PASS ":"FAIL ")+label);
            if(!ok)failures++;
        }
        static int Main(){
            Reset();direct=child;legacy=doc;frame=null;Test("direct renderer",true);
            Reset();Test("unparented renderer, valid main document at 125% DPI",true);
            Reset();direct=child;legacy=Frame(1);Test("stale child, valid main document",true);
            Reset();var a=Read(main).GetAwaiter().GetResult();
            direct=child;legacy=doc;var b=Read(main).GetAwaiter().GetResult();
            direct=IntPtr.Zero;var c=Read(main).GetAwaiter().GetResult();
            if(a!=null && a.SameChat(b) && a.SameChat(c))Console.WriteLine("PASS stable document across detach-attach-detach");
            else {failures++;Console.WriteLine("FAIL stable document across detach-attach-detach");}
            Reset();doc.area=Rectangle.Empty;Test("zero-sized document rejected",false);
            Reset();doc.owner=(IntPtr)999;Test("foreign document rejected",false);
            Reset();frame=Frame(2,doc,doc);Test("ambiguous documents rejected",false);
            Reset();doc.state|=AccessibleStates.Invisible;Test("hidden document rejected",false);
            Reset();doc.area=new Rectangle(80,80,1308,725);Test("stale coordinates rejected",false);
            Reset();frame=Frame(14,doc);Test("depth limit",false);
            Reset();sendNode.name="other";Test("wrong button rejected",false);
            Reset();header.name="";Test("missing conversation rejected",false);
            Reset();editorNode.state|=AccessibleStates.ReadOnly;Test("non-editable control rejected",false);
            Reset();frame=Frame(2);Test("no document fails closed",false);
            return failures==0?0:1;
        }
