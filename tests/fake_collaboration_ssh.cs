// Local subprocess bridge fixture. Never contacts any network endpoint.
using System;using System.Diagnostics;using System.IO;using System.Text;using System.Threading.Tasks;using System.Web.Script.Serialization;
class FakeCollaborationSsh {
 static int Main(string[] args){
  Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
  string folder=Environment.GetEnvironmentVariable("NODEPERCH_COOP_FIXTURE"),python=Environment.GetEnvironmentVariable("NODEPERCH_COOP_PYTHON"),script=Environment.GetEnvironmentVariable("NODEPERCH_COOP_LINUX");
  if(String.IsNullOrEmpty(folder))return 99;int split=Array.IndexOf(args,"--");if(split<0)return 98;string target=args[split+1],command=args[split+2];bool linux=target.Contains("linux");
  if(command=="uname -s"){if(linux){Console.WriteLine("Linux");return 0;}return 1;}
  if(command.Contains("OSVersion.Platform")){Console.WriteLine("Win32NT");return 0;}
  string pid=Process.GetCurrentProcess().Id.ToString();File.WriteAllText(Path.Combine(folder,"session-"+target+"-"+pid),command);
  var info=new ProcessStartInfo{FileName=linux?python:"powershell.exe",Arguments=linux?"-I -u \""+script+"\"":command.Substring("powershell.exe ".Length),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)};
  using(var child=Process.Start(info)){
   File.WriteAllText(Path.Combine(folder,"child-"+pid),child.Id.ToString());
   var input=Task.Run(()=>{try{string packet;while((packet=Console.ReadLine())!=null){File.AppendAllText(Path.Combine(folder,"input-"+target),packet.Length+"\n");if(!linux){var serializer=new JavaScriptSerializer{MaxJsonLength=1048576};var parsed=serializer.Deserialize<System.Collections.Generic.Dictionary<string,object>>(packet);if(parsed.ContainsKey("store")){parsed["samplingDirectory"]=Path.Combine(folder,"SamplingWindows");parsed["store"]=Convert.ToString(parsed["store"]).Replace("Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)","@\""+folder.Replace("\"","\"\"")+"\"");packet=serializer.Serialize(parsed);}}byte[] bytes=Encoding.UTF8.GetBytes(packet+"\n");child.StandardInput.BaseStream.Write(bytes,0,bytes.Length);child.StandardInput.BaseStream.Flush();}child.StandardInput.Close();}catch(Exception e){File.WriteAllText(Path.Combine(folder,"input-error-"+target),e.ToString());}});
   var errors=Task.Run(()=>{string line;while((line=child.StandardError.ReadLine())!=null){File.AppendAllText(Path.Combine(folder,"error-"+target+"-"+pid),line+"\n",Encoding.UTF8);Console.Error.WriteLine(line);}});
   string value;while((value=child.StandardOutput.ReadLine())!=null){
    if(value.Contains("\"type\":\"collaboration\""))File.WriteAllText(Path.Combine(folder,"last-state-"+target),value,Encoding.UTF8);
    if(value.Contains("\"updated\""))File.AppendAllText(Path.Combine(folder,"samples-"+target),DateTime.UtcNow.Ticks+"\n");
    string drop=Path.Combine(folder,"drop-next-ack");if(System.Text.RegularExpressions.Regex.IsMatch(value,"\"ack\"\\s*:\\s*\\{")&&File.Exists(drop)){try{File.Delete(drop);continue;}catch(IOException){}}
    Console.WriteLine(value);
   }child.WaitForExit();errors.Wait(2000);return child.ExitCode;
  }
 }
}
