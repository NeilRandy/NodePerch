// Local protocol fixture: never opens a network connection.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
class FakeSsh {
    static int Main(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);string root=Environment.GetEnvironmentVariable("NODEPERCH_FIXTURE_DIR");if(String.IsNullOrEmpty(root))return 99;
        int separator=Array.IndexOf(args,"--");if(separator<0||separator+2>=args.Length)return 98;string target=args[separator+1],command=args[separator+2];
        string id=Process.GetCurrentProcess().Id.ToString();File.WriteAllText(Path.Combine(root,"pid-"+id),target);File.WriteAllText(Path.Combine(root,"args-"+id+".json"),new JavaScriptSerializer().Serialize(args),Encoding.UTF8);
        bool windows=target.Contains("windows");if(command=="uname -s"){if(windows)return 1;Console.WriteLine("Linux");return 0;}if(command.Contains("OSVersion.Platform")){Console.WriteLine("Win32NT");return 0;}
        string handshake=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false)).ReadLine();File.WriteAllText(Path.Combine(root,"init-"+id+".json"),handshake,new UTF8Encoding(false));var init=new JavaScriptSerializer{MaxJsonLength=16777216}.Deserialize<System.Collections.Generic.Dictionary<string,object>>(handshake);string source=Convert.ToString(init["collector"]);File.WriteAllText(Path.Combine(root,"source-"+id+".txt"),source,new UTF8Encoding(false));
        if(windows!=command.StartsWith("powershell.exe")){Console.Error.WriteLine("unsupported collector");return 1;}
        string attempt=Path.Combine(root,"attempt-"+target+"-"+id);int count=Directory.GetFiles(root,"attempt-"+target+"-*").Length;File.WriteAllText(attempt,command,Encoding.UTF8);
        if(target.Contains("retry")&&count==0){Console.Error.WriteLine("Connection refused");return 255;}
        if(target.Contains("stall")){while(true)Thread.Sleep(100);}
        while(true){File.AppendAllText(Path.Combine(root,"frames-"+id+".txt"),DateTime.UtcNow.ToString("o")+Environment.NewLine);Console.WriteLine("{\"updated\":\""+DateTimeOffset.UtcNow.ToString("o")+"\",\"host\":\"fixture\",\"cpu\":25,\"gpus\":[{\"index\":0,\"util\":40}],\"processes\":[]}");Thread.Sleep(5000);}
    }
}
