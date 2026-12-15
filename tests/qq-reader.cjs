// Compile the production reader against an offline MSAA tree, never the real desktop.
const fs=require('fs'),path=require('path');
let code=fs.readFileSync(path.join(process.argv[2],'source','QqChat.cs'),'utf8')
    .replace('using Accessibility;', 'using System.Collections.Generic;')
    .replace(/        \[DllImport[\s\S]*?        internal Point Editor,Send;/,
      fs.readFileSync(path.join(__dirname,'qq-reader.inc'),'utf8')+'\n        internal Point Editor,Send;')
    .replace(/        static readonly object logLock[\s\S]*?        static QqChat Inspect/,'        static void Trace(string s){}\n        static QqChat Inspect');
if(/DllImport|System\.IO\.File|File\.|SendInput|PostMessage|Clipboard\.|Process\./.test(code))throw Error('offline only');
fs.writeFileSync(process.argv[3],code);
