using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace NodePerchApp {
    public sealed class ConnectionControl {
        public volatile bool Stop,Reconnect;
        public volatile string Platform="",Phase="";
        public volatile int FailureCount;
        public volatile int SampleInterval=5;
        long retryTicks;
        public DateTime? RetryAt {get{long t=Interlocked.Read(ref retryTicks);return t==0?(DateTime?)null:new DateTime(t,DateTimeKind.Utc);}set{Interlocked.Exchange(ref retryTicks,value.HasValue?value.Value.Ticks:0);}}
        internal readonly object Gate=new object();
        internal MonitorSshJob Job;
        internal bool ConfirmNewHost;
        internal bool ValidationOnly;
        internal ProcessIconCache IconCache;
        internal volatile ProcessIconRequests Icons;
        internal volatile HostTrustRequest PendingTrust;
        internal volatile string TrustError;
        public void Interrupt(){lock(Gate){if(Job!=null)Job.Dispose();}}
    }
    public interface IResourceTransport {void Run(HostTarget target,int interval,ConnectionControl control,Action<object> frame,Action<string,string> status,string knownPlatform);}
    public sealed class SshTransport : IResourceTransport,ICollaborationTransport {
        CollaborationHub collaboration;
        ProcessIconDisk iconDisk;
        public void Attach(CollaborationHub hub){collaboration=hub;}
        internal void UseIconStorage(string settingsPath) {
            try{iconDisk=new ProcessIconDisk(settingsPath);}
            catch(ArgumentException){}
            catch(NotSupportedException){}
            catch(System.Security.SecurityException){}
        }
        public static string FindSsh() {
            var directories=(Environment.GetEnvironmentVariable("PATH")??"").Split(';').ToList();
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","OpenSSH"));
            foreach(string directory in directories)try{string path=Path.Combine(directory.Trim('"'),"ssh.exe");if(File.Exists(path))return Path.GetFullPath(path);}catch(ArgumentException){}
            throw new InvalidOperationException("未找到 OpenSSH 客户端。请在 Windows“设置 → 可选功能”中安装 OpenSSH 客户端，再重新连接。");
        }
        public static string Quote(string value) {
            value=value??"";if(value.Length>0&&!Regex.IsMatch(value,"[\\s\"]"))return value;
            return "\""+Regex.Replace(Regex.Replace(value,"(\\\\*)\"","$1$1\\\""),"(\\\\+)$","$1$1")+"\"";
        }
        public static string Arguments(HostTarget target,string command,bool interactive=false) {
            return Arguments(target,command,interactive,false);
        }
        static string Arguments(HostTarget target,string command,bool interactive,bool confirmNewHost) {
            var args=new List<string>();
            if(!interactive){
                args.AddRange(new[]{"-T","-o","ConnectTimeout=8","-o","ServerAliveInterval=10","-o","ServerAliveCountMax=2"});
                if(confirmNewHost)args.AddRange(new[]{"-o","BatchMode=no","-o","StrictHostKeyChecking=ask","-o","FingerprintHash=sha256","-o","PasswordAuthentication=no","-o","KbdInteractiveAuthentication=no","-o","NumberOfPasswordPrompts=0"});
                else args.AddRange(new[]{"-o","BatchMode=yes","-o","StrictHostKeyChecking=yes"});
            }
            string destination;
            if(target.Kind=="manual"){
                var clean=HostSettings.Manual(target.Name,target.Address,target.User,target.Port,target.IdentityFile,false);
                args.AddRange(new[]{"-p",clean.Port.ToString()});if(clean.User!="")args.AddRange(new[]{"-l",clean.User});if(clean.IdentityFile!="")args.AddRange(new[]{"-i",clean.IdentityFile});destination=clean.Address;
            }else{HostSettings.AssertAlias(target.Alias);destination=target.Alias;
                var o=target.Overrides;if(o!=null){
                    // Keep the alias as the destination, so ProxyJump and other inherited options still apply.
                    if(o.Address!=null)args.AddRange(new[]{"-o","HostName="+o.Address});
                    if(o.User!=null&&o.User!="")args.AddRange(new[]{"-l",o.User});
                    if(o.Port.HasValue)args.AddRange(new[]{"-p",o.Port.Value.ToString()});
                    if(!String.IsNullOrEmpty(o.IdentityFile))args.AddRange(new[]{"-i",o.IdentityFile});
                }
            }
            args.Add("--");args.Add(destination);if(!String.IsNullOrEmpty(command))args.Add(command);
            return String.Join(" ",args.Select(Quote));
        }
        public static string Error(string detail,string name) {
            if(Regex.IsMatch(detail,"REVOKED HOST KEY",RegexOptions.IgnoreCase))return "主机密钥已吊销，请联系管理员。";
            if(Regex.IsMatch(detail,"REMOTE HOST IDENTIFICATION HAS CHANGED|Offending .* key",RegexOptions.IgnoreCase))return "主机指纹已变，请联系管理员。";
            if(Regex.IsMatch(detail,"Host key verification failed",RegexOptions.IgnoreCase))return "未能验证主机指纹，请在终端核实。";
            if(Regex.IsMatch(detail,"Permission denied",RegexOptions.IgnoreCase))return "登录失败，请检查用户名和密钥。";
            if(detail.Contains("Could not resolve hostname"))return "找不到主机，请检查地址。";
            if(Regex.IsMatch(detail,"Connection refused|timed out|No route",RegexOptions.IgnoreCase))return "连接失败，请检查网络和端口。";
            if(Regex.IsMatch(detail,"python3.*(not found|No such file)",RegexOptions.IgnoreCase))return "服务器缺少 /usr/bin/python3，无法运行采集脚本。";
            if(Regex.IsMatch(detail,"powershell.*(not found|not recognized)",RegexOptions.IgnoreCase))return "远端无法启动 Windows PowerShell 采集器。";
            return "与 "+name+" 的 SSH 连接或采集已中断。";
        }
        static string Collector(string name){using(var stream=typeof(SshTransport).Assembly.GetManifestResourceStream("NodePerch."+name)){if(stream==null)throw new InvalidOperationException("采集资源缺失，请重新获取完整程序。");using(var reader=new StreamReader(stream,Encoding.UTF8))return reader.ReadToEnd();}}
        public static string WindowsCommand(string source){
            string script="$ResourceDashboardCollector=1;$ErrorActionPreference=\"Stop\";$ProgressPreference=\"SilentlyContinue\";[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false);$ResourceDashboardControl=@{WatchSsh=$true};try{"+source+";[Environment]::Exit(0)}catch{[Console]::Out.WriteLine((@{type='sampling_error';error=('公共采集无法运行：'+$_.Exception.Message)}|ConvertTo-Json -Compress));[Environment]::Exit(1)}";
            string encoded;using(var memory=new MemoryStream()){using(var gzip=new GZipStream(memory,CompressionMode.Compress,true)){byte[] b=Encoding.UTF8.GetBytes(script);gzip.Write(b,0,b.Length);}encoded=Convert.ToBase64String(memory.ToArray());}
            return "powershell.exe -NoLogo -NoProfile -NonInteractive -Command \"[scriptblock]::Create(([IO.StreamReader]::new([IO.Compression.GZipStream]::new([IO.MemoryStream]::new([Convert]::FromBase64String('"+encoded+"')),[IO.Compression.CompressionMode]::Decompress))).ReadToEnd()).Invoke()\"";
        }
        static readonly object inputEncodingGate=new object();
        static void StartWithUtf8Input(Process process){
            // Framework creates and flushes its stdin writer inside Process.Start,
            // before the caller can write to BaseStream. Keep UTF-8's code page
            // but suppress its preamble during that constructor.
            lock(inputEncodingGate){
                var previous=Console.InputEncoding;
                if(previous.CodePage!=Encoding.UTF8.CodePage || previous.GetPreamble().Length==0){
                    process.Start();
                    return;
                }
                try{Console.InputEncoding=new UTF8Encoding(false);}
                catch(IOException){
                    // A detached desktop process may have no console to configure.
                    // Both remote readers accept an initial UTF-8 signature.
                    process.Start();
                    return;
                }
                try{process.Start();}
                finally{Console.InputEncoding=previous;}
            }
        }
        static Process Start(string ssh,string arguments,ConnectionControl control,SshHostTrust trust=null){
            var process=new Process {StartInfo=new ProcessStartInfo(ssh,arguments){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)}};
            if(trust!=null)trust.Configure(process.StartInfo);
            try{StartWithUtf8Input(process);lock(control.Gate){control.Job=new MonitorSshJob();control.Job.Attach(process.Handle);}return process;}
            catch{control.Interrupt();try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}catch(Win32Exception){}process.Dispose();throw;}
        }
        static string WindowsCollaborationCommand(){
            string source=Convert.ToBase64String(Encoding.UTF8.GetBytes(Collector("collaboration_input.cs")));
            // Use the same reader for the handshake and subsequent packets, so
            // read-ahead cannot strand an immediately retried pending command.
            return WindowsCommand("Add-Type -TypeDefinition ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('"+source+"')));$reader=[NodePerchCollaboration.WindowsInput]::Open();try{$i=$reader.ReadLine()|ConvertFrom-Json;& ([scriptblock]::Create($i.bridge)) $i $reader}finally{$reader.Dispose()}");
        }
        static bool Wait(Task task,ConnectionControl c,int seconds,string error){DateTime deadline=DateTime.UtcNow.AddSeconds(seconds);while(!task.IsCompleted){if(c.Stop||c.Reconnect)return false;if(c.PendingTrust!=null)deadline=DateTime.UtcNow.AddSeconds(seconds);if(DateTime.UtcNow>deadline)throw new IOException(error);Thread.Sleep(50);}return !c.Stop&&!c.Reconnect;}
        static void Cleanup(Process process,ConnectionControl control){
            lock(control.Gate){if(control.Job!=null){control.Job.Dispose();control.Job=null;}}
            if(process!=null){try{if(!process.HasExited)process.Kill();process.WaitForExit(2000);}catch(InvalidOperationException){}catch(Win32Exception){}finally{process.Dispose();}}
        }
        sealed class Probe {public int Code;public string Output,Detail;}
        static Probe Detect(string ssh,HostTarget target,string command,ConnectionControl c,bool confirm=false){
            using(var trust=confirm?new SshHostTrust(c,target):null){
                Process p=null;
                try{
                    p=Start(ssh,Arguments(target,command,false,confirm),c,trust);
                    p.StandardInput.Close();
                    var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
                    if(!Wait(Task.WhenAll(output,error),c,15,"识别主机系统超时。"))return null;
                    if(!p.WaitForExit(1000))throw new IOException("识别主机系统超时。");
                    return new Probe {Code=p.ExitCode,Output=output.Result.Trim(),Detail=error.Result};
                }finally{Cleanup(p,c);}
            }
        }
        static string Platform(string ssh,HostTarget target,ConnectionControl c){
            bool confirm=c.ConfirmNewHost;c.ConfirmNewHost=false;
            var p=Detect(ssh,target,"uname -s",c,confirm);if(p==null)return "";
            if(confirm&&p.Detail.IndexOf("Failed to add the host to the list of known hosts",StringComparison.OrdinalIgnoreCase)>=0)throw new IOException("无法保存指纹，请检查 SSH 文件权限。");
            if(p.Code==255)throw new IOException(c.TrustError??Error(p.Detail,target.Name));
            if(p.Code==0&&p.Output=="Linux")return "linux";
            p=Detect(ssh,target,"powershell.exe -NoLogo -NoProfile -NonInteractive -Command \"[Environment]::OSVersion.Platform\"",c);if(p==null)return "";if(p.Code==255)throw new IOException(Error(p.Detail,target.Name));if(p.Code==0&&p.Output=="Win32NT")return "windows";
            throw new IOException("无法识别远端系统，当前支持 Linux 和 Windows。");
        }
        public void Run(HostTarget target,int interval,ConnectionControl c,Action<object> frame,Action<string,string> status,string knownPlatform){
            string ssh=FindSsh(),platform=c.ConfirmNewHost?"":knownPlatform??"";bool cached=platform!="";int received=0,failures=0;
            var json=new JavaScriptSerializer {MaxJsonLength=Int32.MaxValue};
            Arguments(target,"");
            while(!c.Stop){
                if(c.Reconnect)failures=0;c.Reconnect=false;c.RetryAt=null;c.FailureCount=failures;
                Process p=null;Task<string> stderr=null;string problem="";Task sender=null;var sending=new CancellationTokenSource();
                status("connecting","正在连接 "+target.Name+"…");
                try{
                    c.Phase="detecting";if(platform=="")platform=Platform(ssh,target,c);if(c.Stop||c.Reconnect)continue;
                    string source=Collector(platform=="windows"?"collector_windows.ps1":"collector.py");
                    var coop=collaboration==null||c.ValidationOnly?null:collaboration.EnabledLink(target);
                    string command=platform=="windows"?
                        WindowsCollaborationCommand():
                        "/usr/bin/python3 -I -u -c \"import sys,json,io; sys.stdin=io.TextIOWrapper(sys.stdin.detach(),encoding='utf-8-sig'); sys.stdout=io.TextIOWrapper(sys.stdout.detach(),encoding='utf-8',line_buffering=True); i=json.loads(sys.stdin.readline()); n={'__name__':'nodeperch_bridge'}; exec(i['bridge'],n); n['bridge'](i)\"";
                    p=Start(ssh,Arguments(target,command),c);c.Phase="sending";stderr=p.StandardError.ReadToEndAsync();
                    var init=(Dictionary<string,object>)(coop!=null?collaboration.Handshake(coop,c.SampleInterval,source,Collector(platform=="windows"?"collaboration_windows.ps1":"collaboration_linux.py"),platform=="windows"?Collector("collaboration_store.cs"):""):
                        Fields.Object("interval",c.SampleInterval,"collector",source,"bridge",Collector(platform=="windows"?"collaboration_windows.ps1":"collaboration_linux.py"),"store",platform=="windows"?Collector("collaboration_store.cs"):"","directory","","identity",Fields.Object("id",Guid.NewGuid().ToString(),"name","")));
                    init["collaboration"]=coop!=null;init["sharedStore"]=platform=="windows"?Collector("shared_sampling.cs"):"";init["shared"]=platform=="windows"?"":Collector("shared_sampling.py");
                    var icons=!c.ValidationOnly?new ProcessIconRequests(c.IconCache??new ProcessIconCache(),iconDisk,
                        iconDisk==null?null:ProcessIconDisk.Digest(Arguments(target,"")+"|"+platform)):null;
                    if(icons!=null)init["processIcons"]=Collector(platform=="linux"?"process_icons_linux.py":"process_icons_windows.cs");
                    byte[] bytes=Encoding.UTF8.GetBytes(json.Serialize(init)+"\n");
                    var write=p.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length);
                    if(!Wait(write,c,15,"连接超时，正在重新连接。"))continue;write.GetAwaiter().GetResult();
                    c.Icons=icons;
                    {
                        var stream=p.StandardInput.BaseStream;var token=sending.Token;
                        sender=Task.Factory.StartNew(()=>{var encoder=new JavaScriptSerializer();long sent=0;int sentInterval=Convert.ToInt32(init["interval"]);DateTime last=DateTime.MinValue;
                            while(!token.IsCancellationRequested&&!c.Stop&&!c.Reconnect){
                                int wanted=c.SampleInterval;if(wanted!=sentInterval){byte[] request=Encoding.UTF8.GetBytes(encoder.Serialize(Fields.Object("type","sampling","interval",wanted))+"\n");stream.Write(request,0,request.Length);stream.Flush();sentInterval=wanted;}
                                var pending=coop==null?null:coop.Pending();if(pending!=null&&(pending.seq!=sent||(DateTime.UtcNow-last).TotalSeconds>=5)){
                                    byte[] packet=Encoding.UTF8.GetBytes(encoder.Serialize(pending)+"\n");stream.Write(packet,0,packet.Length);stream.Flush();sent=pending.seq;last=DateTime.UtcNow;
                                 }
                                 var iconRequest=icons==null?null:icons.Take(DateTime.UtcNow) as Dictionary<string,object>;
                                 if(iconRequest!=null){
                                     byte[] packet=Encoding.UTF8.GetBytes(encoder.Serialize(iconRequest)+"\n");
                                     stream.Write(packet,0,packet.Length);stream.Flush();
                                 }
                                 if(icons==null)token.WaitHandle.WaitOne(100);
                                 else icons.WaitForWork(token);}
                        },token,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                    }
                    c.Phase="sampling";DateTime lastSample=DateTime.UtcNow;
                    while(!c.Stop&&!c.Reconnect){
                        var line=p.StandardOutput.ReadLineAsync();if(!Wait(line,c,Math.Max(30,interval+15),"采集超时，正在重新连接。"))break;
                        string text=line.GetAwaiter().GetResult();if(text==null)break;
                        if(sender!=null&&sender.IsFaulted)throw new IOException("协作发送中断，正在重新连接。",sender.Exception);
                        if((DateTime.UtcNow-lastSample).TotalSeconds>Math.Max(30,interval+15))throw new IOException("性能采集超时，正在重新连接。");
                        object value=json.DeserializeObject(text);
                        if(Fields.Text(Fields.Get(value,"type"))=="sampling_error")throw new IOException(Fields.Text(Fields.Get(value,"error")));
                        if(Fields.Text(Fields.Get(value,"type"))=="process_icons"){if(icons!=null)icons.Receive(value);continue;}
                        if(coop!=null&&Fields.Text(Fields.Get(value,"type"))=="collaboration"){coop.Publish(value);continue;}
                        if(Fields.Text(Fields.Get(value,"updated"))=="")throw new IOException("收到的数据不完整，正在重新连接。");
                        lastSample=DateTime.UtcNow;
                        c.Platform=platform;failures=0;c.FailureCount=0;frame(value);
                        if(icons!=null)icons.ObserveSample(value);
                        status("live","");received++;
                    }
                }catch(Exception e){problem=e.Message;}
                finally{
                    c.Icons=null;
                    sending.Cancel();Cleanup(p,c);if(sender!=null)try{sender.Wait(2000);}catch(AggregateException){}sending.Dispose();
                    if(stderr!=null&&stderr.Status==TaskStatus.RanToCompletion&&!String.IsNullOrWhiteSpace(stderr.Result))problem=Error(stderr.Result,target.Name);
                }
                if(c.Stop)return;if(c.Reconnect){failures=0;continue;}
                if(cached&&received==0){platform="";cached=false;continue;}
                if(problem=="")problem="采集连接已结束。";
                failures=Math.Min(30,failures+1);c.FailureCount=failures;c.RetryAt=DateTime.UtcNow.AddSeconds(RetryPolicy.Delay(failures));status("disconnected",problem);c.Phase="waiting";
                try{while(c.RetryAt>DateTime.UtcNow&&!c.Stop&&!c.Reconnect)Thread.Sleep(100);}finally{c.RetryAt=null;}
            }
        }
    }
}
