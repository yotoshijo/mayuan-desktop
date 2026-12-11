using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Mayuan {
    internal static class Win {
        [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] internal struct PointI { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] internal struct Placement {
            public int length, flags, show; public PointI min, max; public Rect normal;
        }
        internal delegate bool EnumProc(IntPtr window, IntPtr context);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc cb, IntPtr arg);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr w, uint cmd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr w, int show);
        [DllImport("user32.dll")] internal static extern bool GetWindowPlacement(IntPtr w, ref Placement p);
        [DllImport("user32.dll")] internal static extern bool SetWindowPlacement(IntPtr w, ref Placement p);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] internal static extern bool ReleaseCapture();
        [DllImport("user32.dll")] internal static extern IntPtr SendMessage(IntPtr w, int message, IntPtr wp, IntPtr lp);
        internal static uint Pid(IntPtr w) { uint id; GetWindowThreadProcessId(w,out id); return id; }
    }

    internal enum ChatKind { WeChat, QQ }

    internal sealed class ChatClient {
        internal ChatKind Kind;
        internal IntPtr Handle;
        internal uint Pid;
        internal string Program;
        internal readonly Dictionary<IntPtr,Win.Placement> Hidden=new Dictionary<IntPtr,Win.Placement>();
        internal bool Ambiguous;
        internal bool Connected { get { return Handle!=IntPtr.Zero && Win.Pid(Handle)==Pid && Win.IsWindowVisible(Handle); } }
        static readonly string[] WeChatNames={"Weixin","WeChat"};
        static readonly string[] QqNames={"QQ"};

        internal static string[] ProcessNames(ChatKind kind) { return kind==ChatKind.WeChat ? WeChatNames : QqNames; }
        internal static string Label(ChatKind kind) { return kind==ChatKind.WeChat ? "微信" : "QQ"; }
        internal static string Code(ChatKind kind) { return kind==ChatKind.WeChat ? "wechat" : "qq"; }
        internal static ChatKind Parse(string code) {
            return String.Equals(code,"qq",StringComparison.OrdinalIgnoreCase) ? ChatKind.QQ : ChatKind.WeChat;
        }

        static bool TencentClient(string path) {
            if (String.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            string filename=Path.GetFileNameWithoutExtension(path);
            if (!Array.Exists(ProcessNames(ChatKind.WeChat),n=>String.Equals(n,filename,StringComparison.OrdinalIgnoreCase))
                && !Array.Exists(QqNames,n=>String.Equals(n,filename,StringComparison.OrdinalIgnoreCase))) return false;
            try {
                string maker=FileVersionInfo.GetVersionInfo(path).CompanyName ?? "";
                return maker.IndexOf("Tencent",StringComparison.OrdinalIgnoreCase)>=0 || maker.Contains("腾讯");
            } catch (IOException) { return false; }
        }
        // WeChat and QQ keep the same main-window titles across their desktop clients.
        static string Title(IntPtr w) {
            var text=new StringBuilder(128); Win.GetWindowText(w,text,text.Capacity);
            return text.ToString().Trim();
        }
        static bool MainTitle(ChatKind kind, IntPtr w) {
            string title=Title(w);
            if (kind==ChatKind.QQ) return title.StartsWith("QQ",StringComparison.Ordinal);
            return title=="微信" || String.Equals(title,"Weixin",StringComparison.OrdinalIgnoreCase)
                              || String.Equals(title,"WeChat",StringComparison.OrdinalIgnoreCase);
        }
        internal static bool OfficialWindow(ChatKind kind, IntPtr w, Process p) {
            return Win.Pid(w)==(uint)p.Id && TencentClient(p.MainModule.FileName) && MainTitle(kind,w);
        }
        internal static ChatClient Discover(ChatKind kind) {
            var found=new ChatClient { Kind=kind };
            var ids=new Dictionary<uint,string>();
            int session;
            using(var self=Process.GetCurrentProcess()) session=self.SessionId;
            foreach(string name in ProcessNames(kind)) foreach(var proc in Process.GetProcessesByName(name)) {
                using(proc) try {
                    if(proc.SessionId!=session) continue;
                    string path=proc.MainModule.FileName;
                    if(!TencentClient(path)) continue;
                    ids[(uint)proc.Id]=path; found.Program=path;
                } catch (System.ComponentModel.Win32Exception) {} catch (InvalidOperationException) {}
            }
            if(ids.Count==0) return found;
            var candidates=new List<IntPtr>();
            Win.EnumWindows(delegate(IntPtr w,IntPtr unused) {
                if(!ids.ContainsKey(Win.Pid(w)) || Win.GetWindow(w,4)!=IntPtr.Zero) return true;
                if(!MainTitle(kind,w))return true;
                if(Win.IsWindowVisible(w)) candidates.Add(w);
                else {
                    var p=new Win.Placement{length=Marshal.SizeOf(typeof(Win.Placement))};
                    if(Win.GetWindowPlacement(w,ref p)) found.Hidden[w]=p;
                }
                return true;
            }, IntPtr.Zero);
            if(candidates.Count==0) return found;
            if(kind==ChatKind.QQ){
                // Prefer the actual main window even when minimized. A full-size file
                // viewer or image preview must not take its place.
                var exact=candidates.FindAll(w=>Title(w)=="QQ");
                if(exact.Count>0)candidates=exact;
            }
            IntPtr chosen=Win.GetForegroundWindow();
            if(!candidates.Contains(chosen)) {
                var shown=candidates.FindAll(w=>!Win.IsIconic(w));
                if(kind==ChatKind.QQ) {
                    // QQ opens helper windows from the same process; the main window is the largest.
                    chosen=shown.Count>0 ? Largest(shown) : candidates[0];
                } else if(shown.Count==1) chosen=shown[0];
                else if(candidates.Count==1) chosen=candidates[0];
                else { found.Ambiguous=true; return found; }
            }
            found.Handle=chosen; found.Pid=Win.Pid(chosen); found.Program=ids[found.Pid]; return found;
        }
        static IntPtr Largest(List<IntPtr> windows) {
            IntPtr best=windows[0]; long area=0;
            foreach(var w in windows) {
                var r=ChatDock.BoundsOf(w);
                long size=(long)r.Width*r.Height;
                if(size>area) { area=size; best=w; }
            }
            return best;
        }
        static string InstalledProgram(ChatKind kind) {
            foreach(var name in ProcessNames(kind)) {
                string file=name+".exe";
                foreach(string root in new[]{"HKEY_CURRENT_USER","HKEY_LOCAL_MACHINE"}) {
                    var value=Registry.GetValue(root+@"\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"+file,"",null) as string;
                    if(TencentClient(value)) return value;
                }
            }
            // QQ is often installed to a custom folder (for example D:\qq), so fall back to its uninstall entry.
            string registered=FromUninstall(kind);
            if(registered!=null) return registered;
            foreach(var where in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
                                       Environment.SpecialFolder.LocalApplicationData}) {
                if(kind==ChatKind.WeChat) {
                    foreach(var name in WeChatNames) {
                        string value=Path.Combine(Environment.GetFolderPath(where),"Tencent",name,name+".exe");
                        if(TencentClient(value)) return value;
                    }
                } else {
                    foreach(var folder in new[]{"Tencent\\QQ","Tencent\\QQNT","Tencent\\QQ\\Bin"}) {
                        string value=Path.Combine(Environment.GetFolderPath(where),folder,"QQ.exe");
                        if(TencentClient(value)) return value;
                    }
                }
            }
            return null;
        }
        static string FromUninstall(ChatKind kind) {
            foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}) {
                try {
                    using(var baseKey=RegistryKey.OpenBaseKey(hive,view))
                    using(var uninstall=baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")) {
                        if(uninstall==null) continue;
                        foreach(string sub in uninstall.GetSubKeyNames()) {
                            using(var entry=uninstall.OpenSubKey(sub)) {
                                if(entry==null) continue;
                                string name=entry.GetValue("DisplayName") as string;
                                if(!MatchesUninstall(kind,name)) continue;
                                string path=CleanPath(entry.GetValue("DisplayIcon") as string);
                                if(TencentClient(path)) return path;
                                string folder=CleanPath(entry.GetValue("InstallLocation") as string);
                                if(!String.IsNullOrEmpty(folder)) {
                                    path=Path.Combine(folder,kind==ChatKind.QQ ? "QQ.exe" : "Weixin.exe");
                                    if(TencentClient(path)) return path;
                                }
                            }
                        }
                    }
                } catch (Exception) {}
            }
            return null;
        }
        static bool MatchesUninstall(ChatKind kind, string name) {
            if(String.IsNullOrEmpty(name)) return false;
            if(kind==ChatKind.WeChat) return name=="微信" || name=="WeChat" || name=="Weixin";
            return name=="QQ" || name=="QQNT" || name.StartsWith("QQ ",StringComparison.Ordinal);
        }
        static string CleanPath(string value) {
            if(String.IsNullOrEmpty(value)) return null;
            string path=value.Trim().Trim('"');
            int comma=path.LastIndexOf(',');
            if(comma>0) path=path.Substring(0,comma).Trim().Trim('"');
            return path;
        }
        internal string Open() {
            string label=Label(Kind);
            if(Connected) {
                if(Win.IsIconic(Handle)) Win.ShowWindowAsync(Handle,9);
                return Win.SetForegroundWindow(Handle) ? "已切到"+label+"客户端。" : "可以在任务栏点"+label+"，进入当前会话。";
            }
            if(Ambiguous) return Kind==ChatKind.QQ ? "有多个QQ窗口。请把要连接的主窗口留在桌面，其余窗口最小化，然后重试。"
                                                   : "有多个微信主窗口。请把要连接的那个留在桌面，其余窗口最小化，然后重试。";
            string path=TencentClient(Program) ? Program : InstalledProgram(Kind);
            if(path==null) return Kind==ChatKind.QQ ? "请先打开电脑上安装的QQ，再回到这里连接。"
                                                    : "请先打开电脑上安装的微信，再回到这里连接。";
            using(var launched=Process.Start(new ProcessStartInfo(path){UseShellExecute=true})) {}
            return Kind==ChatKind.QQ ? "正在打开QQ。" : "正在打开本机微信。";
        }
    }
}
