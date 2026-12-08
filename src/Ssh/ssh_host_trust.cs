using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NodePerchApp {
    internal sealed class HostTrustRequest {
        internal string Address, Fingerprint;
        internal int Port;
        internal readonly TaskCompletionSource<bool> Decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // OpenSSH runs the same executable as SSH_ASKPASS. Only its new-host question is accepted.
    public sealed class SshHostTrust : IDisposable {
        const string PipeVariable="NODEPERCH_HOST_TRUST_PIPE";
        const string Question="Are you sure you want to continue connecting (yes/no/[fingerprint])?";
        static readonly Regex NewKey=new Regex(@"\AThe authenticity of host '(?<host>[^'\s()]+) \([^'\r\n]*\)' can't be established\.\r?\n[A-Za-z0-9@._-]+ key fingerprint is (?<fp>SHA256:[A-Za-z0-9+/]{43})\.\r?\n",RegexOptions.CultureInvariant);
        readonly string name="NodePerch.Trust."+Guid.NewGuid().ToString("N");
        readonly NamedPipeServerStream pipe;
        readonly ConnectionControl control;
        readonly HostTarget target;
        readonly object gate=new object();
        bool closed;
        internal SshHostTrust(ConnectionControl control,HostTarget target){
            this.control=control;this.target=target;
            var security=new PipeSecurity();
            security.SetAccessRuleProtection(true,false);
            using(var identity=WindowsIdentity.GetCurrent())
                security.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,1024,1024,security);
            Serve();
        }
        internal void Configure(ProcessStartInfo info){
            // Windows OpenSSH 9.5 may misencode non-ASCII paths in SSH_ASKPASS.
            // Anchor an explicitly relative helper path in our own program directory.
            info.WorkingDirectory=Path.GetDirectoryName(typeof(SshHostTrust).Assembly.Location);
            info.EnvironmentVariables["SSH_ASKPASS"]="./NodePerch.exe";
            info.EnvironmentVariables["SSH_ASKPASS_REQUIRE"]="force";
            info.EnvironmentVariables[PipeVariable]=name;
        }
        public static bool IsHelper {get{return Environment.GetEnvironmentVariable(PipeVariable)!=null;}}
        static Match Parse(string prompt){
            if(prompt==null||prompt.Length>16384||!prompt.TrimEnd().EndsWith(Question,StringComparison.Ordinal))return Match.Empty;
            return NewKey.Match(prompt);
        }
        public static int AnswerPrompt(string[] args){
            try{
                var m=args.Length==1?Parse(args[0]):Match.Empty;
                if(!m.Success)return 1;
                using(var client=new NamedPipeClientStream(".",Environment.GetEnvironmentVariable(PipeVariable),PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
                    client.Connect(2000);
                    var writer=new StreamWriter(client,new UTF8Encoding(false)){AutoFlush=true};
                    writer.WriteLine(m.Groups["host"].Value);
                    string fp=m.Groups["fp"].Value;writer.WriteLine(fp);
                    if(new StreamReader(client).ReadLine()!=fp)return 1;
                    // OpenSSH compares this answer with the key on the live connection.
                    byte[] reply=Encoding.ASCII.GetBytes(fp+"\n");
                    using(var stdout=Console.OpenStandardOutput())stdout.Write(reply,0,reply.Length);
                    return 0;
                }
            }catch{return 1;}
        }
        async void Serve(){
            HostTrustRequest request=null;
            try{
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                var reader=new StreamReader(pipe);
                var lookup=await reader.ReadLineAsync().ConfigureAwait(false);
                var fp=await reader.ReadLineAsync().ConfigureAwait(false);
                if(!Regex.IsMatch(fp??"",@"\ASHA256:[A-Za-z0-9+/]{43}\z"))return;
                string alias;
                var endpoint=SshConnectionSettings.ResolveEndpoint(target,out alias);
                string expected=alias??(endpoint.Port==22?endpoint.Address:"["+endpoint.Address+"]:"+endpoint.Port);
                if(!String.Equals(lookup,expected,StringComparison.OrdinalIgnoreCase))return;
                request=new HostTrustRequest{Address=endpoint.Address,Port=endpoint.Port,Fingerprint=fp};
                lock(gate){if(closed)return;control.PendingTrust=request;}
                if(await request.Decision.Task.ConfigureAwait(false)){
                    var writer=new StreamWriter(pipe,new UTF8Encoding(false)){AutoFlush=true};
                    writer.WriteLine(fp);
                }
            }catch(Exception e){
                lock(gate){if(!closed)control.TrustError=e is IOException?"无法核对主机身份，请重试。":"无法读取主机指纹。";}
            }finally{
                lock(gate){control.PendingTrust=null;pipe.Dispose();}
            }
        }
        public void Dispose(){
            lock(gate){
                closed=true;
                var request=control.PendingTrust;
                if(request!=null)request.Decision.TrySetResult(false);
                pipe.Dispose();
            }
        }
    }
}
