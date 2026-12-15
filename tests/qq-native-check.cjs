const fs=require('node:fs'),path=require('node:path');
const read=f=>fs.readFileSync(path.join(process.argv[2],'source',f),'utf8');
const sender=read('ChatSender.cs');
const model=read('QqChat.cs');
function take(src,a,b){
  const start=src.indexOf(a),end=src.indexOf(b,start);
  if(start<0||end<0)throw Error(a+' to '+b);
  return src.slice(start,end);
}
let compiled=[
take(sender,'using System;','        [StructLayout'),
take(sender,'        readonly Form owner;','        static Input Key'),
take(sender,'        bool Focused(IntPtr','        async Task<bool> FocusEditor'),
take(sender,'        async Task<QqChat> ReadActiveQq','        static bool Shortcut'),
take(sender,'        async void SendQQ','        async void Drop'),
'        internal void Send(int id,string text){SendQQ(id,text);}',
'        static bool Shortcut(ushort key,bool extended){return Lab.End(key,extended);}',
'        static bool Paste(object data,Func<bool> valid){return valid() && Lab.Paste((string)data);}',
'        void Drop(IDataObject data){}',
'    }',
'    internal sealed class QqChat {',
take(model,'        internal Point Editor,Send;', '        static Rectangle Box'),
'        internal static Task<QqChat> Read(IntPtr w){if(Lab.BeginCold>0){Lab.BeginCold--;return Task.FromResult<QqChat>(null);}return Task.FromResult(Current());}',
'        internal static Task<QqChat> RequestEditorFocus(IntPtr w,QqChat target,CancellationToken token){return Read(w);}',
'        internal static Task<QqChat> ReadCurrent(IntPtr w,CancellationToken token){if(Lab.Stall)return Stall(token);if(Lab.Cold-->0)return Task.FromResult<QqChat>(null);return Read(w);}',
'        static async Task<QqChat> Stall(CancellationToken t){await Task.Delay(20000,t);return null;}',
'        static QqChat Current(){return new QqChat {window=(IntPtr)1,renderer=Lab.Renderer,title=Lab.Title,Text=Normalize(Lab.Text),Focused=Lab.Focused,Enabled=Lab.Text!="",FocusPoint=Lab.Editor,Send=Lab.Submit};}',
'    }',
fs.readFileSync(path.join(__dirname,'qq-native-mocks.inc'),'utf8'),
'}'
].join('\n');
if(/DllImport|SendInput|Clipboard\.|\.exe\b|Process\.|PostMessage/.test(compiled))throw Error("test must use local fakes");
fs.writeFileSync(process.argv[3],compiled);
