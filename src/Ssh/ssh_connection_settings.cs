using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NodePerchApp {
    // Resolve through OpenSSH, including Include, Host * and per-host inheritance.
    // Only paths are read; private key contents are never opened by NodePerch.
    public static class SshConnectionSettings {
        public static HostTarget Resolve(HostTarget target){
            if(target.Kind!="ssh")return target.Copy();
            string keyAlias;
            return ResolveEndpoint(target,out keyAlias);
        }
        internal static HostTarget ResolveEndpoint(HostTarget target,out string keyAlias){
            using(var p=new Process{StartInfo=new ProcessStartInfo(SshTransport.FindSsh(),"-G "+SshTransport.Arguments(target,"")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)}}){
                p.Start();var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(10000)){try{p.Kill();}catch(InvalidOperationException){}throw new IOException("读取 SSH 配置超时，请检查本机 SSH 配置后重试。");}
                if(!Task.WaitAll(new Task[]{output,error},2000))throw new IOException("无法读取 SSH 配置结果。");
                if(p.ExitCode!=0)throw new IOException("无法读取 SSH 配置，请检查配置文件语法。"+(String.IsNullOrWhiteSpace(error.Result)?"":"\n"+error.Result.Trim()));
                var alias=Regex.Match(output.Result,@"(?m)^hostkeyalias ([^\r\n]+)");
                keyAlias=alias.Success?alias.Groups[1].Value.Trim():null;
                return Parse(target,output.Result);
            }
        }
        public static HostTarget Parse(HostTarget target,string output){
            var values=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach(string line in output.Split('\n')){var m=Regex.Match(line.Trim(),@"^(\S+)\s+(.*)$");if(!m.Success)continue;List<string> list;if(!values.TryGetValue(m.Groups[1].Value,out list))values[m.Groups[1].Value]=list=new List<string>();list.Add(m.Groups[2].Value);}
            if(!values.ContainsKey("hostname")||!values.ContainsKey("user")||!values.ContainsKey("port"))throw new IOException("SSH 未返回完整的地址、用户名和端口。");
            var result=target.Copy();result.Address=values["hostname"][0];result.User=values["user"][0];
            int port;if(!Int32.TryParse(values["port"][0],out port)||port<1||port>65535)throw new IOException("SSH 返回了无效端口。");result.Port=port;
            var keys=values.ContainsKey("identityfile")?values["identityfile"].Where(k=>k!="none").Select(k=>ExpandKey(k,result)).ToArray():new string[0];
            // An explicitly selected key remains visible even if it has since been moved.
            result.IdentityFile=target.Overrides!=null&&!String.IsNullOrEmpty(target.Overrides.IdentityFile)?target.Overrides.IdentityFile:keys.FirstOrDefault(File.Exists)??keys.FirstOrDefault()??"";
            return result;
        }
        static string ExpandKey(string path,HostTarget target){
            if(path.Length>1&&path[0]=='"'&&path[path.Length-1]=='"')path=path.Substring(1,path.Length-2);
            string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(path.StartsWith("~/")||path.StartsWith("~\\"))path=Path.Combine(profile,path.Substring(2));
            path=Regex.Replace(path,@"%[%dhuprn]",m=>m.Value=="%%"?"%":m.Value=="%d"?profile:m.Value=="%h"?target.Address:m.Value=="%n"?target.Alias:m.Value=="%p"?target.Port.ToString():m.Value=="%r"?target.User:Environment.UserName);
            path=Regex.Replace(path,@"\$\{([^}]+)\}",m=>Environment.GetEnvironmentVariable(m.Groups[1].Value)??m.Value);
            return path;
        }
        public static HostTarget Edited(HostTarget original,HostTarget displayed,string name,string address,string user,string port,string key){
            // Unchanged inherited keys may be absent locally (agent-only login); validate a newly selected path only.
            bool changedKey=key!=displayed.IdentityFile;
            var values=HostSettings.Manual(name,address,user,port,key,!changedKey);
            if(original.Kind!="ssh"){values.Id=original.Id;return values;}
            if(values.User=="")throw new ArgumentException("请填写 SSH 用户名。");
            var result=original.Copy();result.Name=values.Name;var o=original.Overrides==null?new SshOverrides():original.Overrides.Copy();
            if(values.Address!=displayed.Address)o.Address=values.Address;
            if(values.User!=displayed.User)o.User=values.User;
            if(values.Port!=displayed.Port)o.Port=values.Port;
            if(changedKey)o.IdentityFile=values.IdentityFile==""?null:values.IdentityFile;
            result.Overrides=o.Any?o:null;return result;
        }
        public static bool ConnectionChanged(HostTarget a,HostTarget b){
            if(a.Kind!=b.Kind||a.Alias!=b.Alias)return true;
            if(a.Kind!="ssh")return a.Address!=b.Address||a.User!=b.User||a.Port!=b.Port||a.IdentityFile!=b.IdentityFile;
            var x=a.Overrides??new SshOverrides();var y=b.Overrides??new SshOverrides();
            return x.Address!=y.Address||x.User!=y.User||x.Port!=y.Port||x.IdentityFile!=y.IdentityFile;
        }
    }

    // Optional, conservative editing of one explicit Host block. Never rewrite shared patterns.
    public sealed class SshConfigEdit {
        readonly string path,alias;readonly byte[] original;byte[] written;string backup;
        public string BackupPath {get{return backup;}}
        public SshConfigEdit(string path,string alias){
            HostSettings.AssertAlias(alias);this.path=Path.GetFullPath(path);this.alias=alias;
            original=File.ReadAllBytes(this.path);Decode(original); // Fail before enabling sync for unsupported encodings.
        }
        static string Decode(byte[] bytes){
            int start=bytes.Length>=3&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191?3:0;
            try{return new UTF8Encoding(false,true).GetString(bytes,start,bytes.Length-start);}catch(DecoderFallbackException){throw new IOException("SSH 配置不是 UTF-8 编码，请先仅在 NodePerch 中保存。");}
        }
        public void Apply(HostTarget target){
            backup=null;written=null;
            var o=target.Overrides;if(o==null||!o.Any)return;
            string text=Decode(original),newline=text.Contains("\r\n")?"\r\n":"\n";
            var lines=Regex.Split(text,"(?<=\n)").ToList();int start=-1,end=lines.Count;
            for(int i=0;i<lines.Count;i++){
                var m=Regex.Match(lines[i],@"^\s*(Host|Match)(?:\s*=\s*|\s+)(.*?)\s*$",RegexOptions.IgnoreCase);if(!m.Success)continue;
                if(start>=0&&end==lines.Count)end=i;
                if(!m.Groups[1].Value.Equals("Host",StringComparison.OrdinalIgnoreCase))continue;
                var names=HostSettings.Tokens(m.Groups[2].Value);
                if(!names.Any(n=>n.Equals(alias,StringComparison.OrdinalIgnoreCase)))continue;
                if(names.Length!=1||start>=0)throw new IOException("此 SSH 别名存在共享或重复配置段，请取消同步，仅在 NodePerch 中修改。");
                start=i;end=lines.Count;
            }
            if(start<0)throw new IOException("未找到此主机独立的 SSH 配置段，请刷新配置，或取消同步后保存。");
            var changes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if(o.Address!=null)changes["HostName"]=o.Address;
            if(o.User!=null)changes["User"]=o.User;
            if(o.Port.HasValue)changes["Port"]=o.Port.Value.ToString();
            if(o.IdentityFile!=null)changes["IdentityFile"]=o.IdentityFile.Replace('\\','/');
            // Multiple keys deliberately form a list. Do not silently discard that list.
            if(changes.ContainsKey("IdentityFile")&&lines.Skip(start+1).Take(end-start-1).Count(l=>Regex.IsMatch(l,@"^\s*IdentityFile(?:\s|=)",RegexOptions.IgnoreCase))>1)
                throw new IOException("此主机配置了多把私钥，请取消同步，仅在 NodePerch 中选择优先使用的私钥。");
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=start+1;i<end;i++){
                var m=Regex.Match(lines[i],@"^(\s*)(\S+?)(\s*=\s*|\s+)([^\r\n]*)(\r?\n)?$");
                if(!m.Success||!changes.ContainsKey(m.Groups[2].Value))continue;
                string key=m.Groups[2].Value;string value=changes[key];seen.Add(key);
                string comment=Comment(m.Groups[4].Value);
                lines[i]=m.Groups[1].Value+key+m.Groups[3].Value+Quote(value)+comment+m.Groups[5].Value;
            }
            string insert=String.Concat(changes.Where(p=>!seen.Contains(p.Key)).Select(p=>"    "+p.Key+" "+Quote(p.Value)+newline));
            if(!lines[start].EndsWith("\n"))lines[start]+=newline;
            lines.Insert(start+1,insert);
            bool bom=original.Length>=3&&original[0]==239&&original[1]==187&&original[2]==191;
            var encoding=new UTF8Encoding(bom);written=encoding.GetPreamble().Concat(encoding.GetBytes(String.Concat(lines))).ToArray();
            if(!File.ReadAllBytes(path).SequenceEqual(original))throw new IOException("SSH 配置已被其他程序修改，请重新打开编辑连接，避免覆盖新内容。");
            string tmp=path+".nodeperch-"+Guid.NewGuid().ToString("N")+".tmp";
            backup=path+".nodeperch-backup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
            try{File.WriteAllBytes(tmp,written);File.Replace(tmp,path,backup);}finally{if(File.Exists(tmp))File.Delete(tmp);}
            if(!File.ReadAllBytes(backup).SequenceEqual(original)){Restore();backup=null;throw new IOException("SSH 配置在保存期间发生变化，已恢复最新原件，请重新打开编辑连接。");}
        }
        static string Quote(string value){if(value.Any(c=>c=='\r'||c=='\n'||c=='"'))throw new IOException("SSH 配置值包含无效字符。");return value.Any(c=>Char.IsWhiteSpace(c)||c=='#')?"\""+value+"\"":value;}
        static string Comment(string value){char quote='\0';for(int i=0;i<value.Length;i++){char c=value[i];if(quote!='\0'){if(c==quote)quote='\0';}else if(c=='\''||c=='"')quote=c;else if(c=='#')return " "+value.Substring(i);}return "";}
        public void Verify(HostTarget target){
            if(backup==null)return;
            var inherited=target.Copy();inherited.Overrides=null;var effective=SshConnectionSettings.Resolve(inherited);var o=target.Overrides;
            if((o.Address!=null&&!String.Equals(o.Address,effective.Address,StringComparison.OrdinalIgnoreCase))||(o.User!=null&&o.User!=effective.User)||(o.Port.HasValue&&o.Port!=effective.Port)||
                (o.IdentityFile!=null&&!String.Equals(Path.GetFullPath(o.IdentityFile),Path.GetFullPath(effective.IdentityFile),StringComparison.OrdinalIgnoreCase)))
                throw new IOException("其他 SSH 规则覆盖了这些修改，无法安全同步。请取消同步，仅在 NodePerch 中保存。");
        }
        public void Restore(){
            if(backup==null||!File.Exists(backup))return;
            if(!File.ReadAllBytes(path).SequenceEqual(written))throw new IOException("SSH 配置在保存期间再次发生变化，未覆盖新内容。原文件备份："+backup);
            string tmp=path+".nodeperch-restore-"+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(tmp,File.ReadAllBytes(backup));File.Replace(tmp,path,null);backup=null;}finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
