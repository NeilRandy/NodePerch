using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// Runs the real Windows SSH bridge in an isolated local PowerShell process.
// The pipes deliberately stand in for network SSH and allow byte accounting.
static class ProcessIconSshFixture {
    static void Record(string path,string type,int bytes) {
        File.AppendAllText(path,type+","+DateTime.UtcNow.Ticks+","+bytes+Environment.NewLine);
    }

    static bool CurrentProcess(string identity) {
        var parts=identity.Split(':');
        try{
            using(var process=Process.GetProcessById(Int32.Parse(parts[0])))
                return !process.HasExited&&process.StartTime.ToUniversalTime().Ticks==Int64.Parse(parts[1]);
        }catch(ArgumentException){return false;}
        catch(InvalidOperationException){return false;}
        catch(System.ComponentModel.Win32Exception){return false;}
    }

    static int Main(string[] args) {
        Console.OutputEncoding=new UTF8Encoding(false);
        Console.InputEncoding=new UTF8Encoding(false);
        string root=Environment.GetEnvironmentVariable("NODEPERCH_ICON_FIXTURE");
        int separator=Array.IndexOf(args,"--");
        if(root==null||separator<0||args.Length<=separator+2)return 98;
        string host=args[separator+1],command=args[separator+2];
        bool linux=host.Contains("linux");
        if(command=="uname -s"){if(linux)Console.WriteLine("Linux");return linux?0:1;}
        if(command.Contains("OSVersion.Platform")){Console.WriteLine("Win32NT");return 0;}
        var json=new JavaScriptSerializer{MaxJsonLength=1048576};
        string handshake=Console.ReadLine();
        var init=json.Deserialize<Dictionary<string,object>>(handshake);
        if(linux){
            File.WriteAllText(Path.Combine(root,"linux-init.json"),handshake);
            var sample=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(root,"sample.json")));
            sample["host"]="本机 Linux 协议夹具";
            string frame=json.Serialize(sample);
            var input=Task.Run(()=>{
                string line;
                while((line=Console.ReadLine())!=null){
                    File.AppendAllText(Path.Combine(root,"linux-input"),line+"\n");
                    var packet=json.Deserialize<Dictionary<string,object>>(line);
                    if(!packet.ContainsKey("type")||Convert.ToString(packet["type"])!="process_icons")continue;
                    var ids=(System.Collections.IList)packet["ids"];
                    var known=(System.Collections.IList)packet["known"];
                    string png=known.Contains("1")?"":Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root,"linux-fixture.png")));
                    var result=new List<object>();
                    foreach(string id in ids){
                        bool current=CurrentProcess(id);
                        result.Add(new{id=id,key=current?"1":"",png=current?png:""});
                        if(current)png="";
                    }
                    Console.WriteLine(json.Serialize(new{type="process_icons",seq=packet["seq"],items=result}));
                }
            });
            while(!input.IsCompleted) {
                Console.WriteLine(frame);
                Thread.Sleep(500);
            }
            return 0;
        }
        var info=new ProcessStartInfo("powershell.exe",command.Substring("powershell.exe ".Length)){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)
        };
        init["samplingDirectory"]=Path.Combine(root,"Sampling-"+host);
        init["collector"]=File.ReadAllText(Path.Combine(root,"sampler.ps1"),Encoding.UTF8);
        using(var child=Process.Start(info)) {
            File.WriteAllText(Path.Combine(root,host+"-bridge"),child.Id.ToString());
            string inbound=Path.Combine(root,host+"-in.csv"),outbound=Path.Combine(root,host+"-out.csv");
            var errors=Task.Run(()=>{
                string line;
                while((line=child.StandardError.ReadLine())!=null){
                    File.AppendAllText(Path.Combine(root,host+"-stderr.log"),line+Environment.NewLine);
                    Console.Error.WriteLine(line);
                }
            });
            var send=Task.Run(()=>{
                using(var writer=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true}){
                    writer.WriteLine(json.Serialize(init));
                    string line;
                    while((line=Console.ReadLine())!=null){
                        var commandJson=json.Deserialize<Dictionary<string,object>>(line);
                        object type;
                        Record(inbound,commandJson.TryGetValue("type",out type)?Convert.ToString(type):"collaboration",Encoding.UTF8.GetByteCount(line)+1);
                        writer.WriteLine(line);
                    }
                }
            });
            string output;
            while((output=child.StandardOutput.ReadLine())!=null){
                if(output.Contains("\"sampling_error\""))File.WriteAllText(Path.Combine(root,host+"-sampling-error.json"),output);
                if(output.Contains("\"updated\""))Record(outbound,"sample",Encoding.UTF8.GetByteCount(output)+1);
                if(output.Contains("\"process_icons\"")) {
                    string modePath=Path.Combine(root,host+"-mode");
                    string mode=File.Exists(modePath)?File.ReadAllText(modePath):"";
                    if(mode=="drop")continue;
                    if(mode=="invalid") {
                        var message=json.Deserialize<Dictionary<string,object>>(output);
                        foreach(Dictionary<string,object> item in (System.Collections.IList)message["items"]){
                            item["key"]="invalid";
                            item["png"]="bm90IGEgcG5n";
                        }
                        output=json.Serialize(message);
                    }
                    Record(outbound,"icon",Encoding.UTF8.GetByteCount(output)+1);
                    if(output.Contains("\"png\":\"iVBOR"))Record(outbound,"png",0);
                    File.WriteAllText(Path.Combine(root,host+"-last-icons.json"),output);
                }
                Console.WriteLine(output);
            }
            child.WaitForExit();
            errors.Wait(1000);
            GC.KeepAlive(send);
            return child.ExitCode;
        }
    }
}
