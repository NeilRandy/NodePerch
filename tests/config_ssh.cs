// Configuration-only OpenSSH fixture; deliberately refuses network commands.
using System;using System.Diagnostics;using System.Linq;using NodePerchApp;
class ConfigSsh {
    static int Main(string[] args){
        if(!args.Contains("-G"))return 95;
        string config=Environment.GetEnvironmentVariable("NODEPERCH_TEST_CONFIG");
        using(var p=Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("NODEPERCH_REAL_SSH"),"-F "+SshTransport.Quote(config)+" "+String.Join(" ",args.Select(SshTransport.Quote))){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
            var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();p.WaitForExit();Console.Write(output.Result);Console.Error.Write(error.Result);return p.ExitCode;
        }
    }
}
