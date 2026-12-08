using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using NodePerchApp;
class NativeSshTests {
    static int checks;static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);checks++;}
    static void Until(Func<bool> condition,int seconds){var until=DateTime.UtcNow.AddSeconds(seconds);while(!condition()){if(DateTime.UtcNow>until)throw new TimeoutException("Fixture did not reach expected state");Thread.Sleep(30);}}
    static HostTarget Target(string alias){return new HostTarget{Id="ssh:"+alias,Kind="ssh",Alias=alias,Name=alias};}
    static bool Alive(int pid){try{return !Process.GetProcessById(pid).HasExited;}catch(ArgumentException){return false;}}
    static int Main(string[] args){string path=Environment.GetEnvironmentVariable("PATH"),fixture=Environment.GetEnvironmentVariable("NODEPERCH_FIXTURE_DIR");try{
        string root=args[0],fake=args[1],data=args[2];Directory.CreateDirectory(data);Environment.SetEnvironmentVariable("PATH",fake);Environment.SetEnvironmentVariable("NODEPERCH_FIXTURE_DIR",data);
        Check(Path.GetDirectoryName(SshTransport.FindSsh())==fake,"fixture SSH overrides PATH locally");HostTarget linux=Target("fixture-linux"),windows=Target("fixture-windows");
        using(var monitor=new MonitorCoordinator(5,null,"Local\\NodePerchSshTests_"+Guid.NewGuid()+"_")){
            var one=monitor.Ensure(linux);var two=monitor.Ensure(windows);Until(()=>one.Cache.Read(false,DateTime.UtcNow).Sequence>=3&&two.Cache.Read(false,DateTime.UtcNow).Sequence>=3,20);
            Check(monitor.Sessions.Count==2,"two simultaneous native SSH streams");foreach(var s in new[]{one,two}){var snapshot=s.Cache.Read(true,DateTime.UtcNow);Check(snapshot.Samples.Length==3,"three samples retained for "+s.Target.Alias);double delta=(snapshot.Samples[2].At-snapshot.Samples[1].At).TotalSeconds;Check(delta>=4.7&&delta<6,"real five-second cadence "+s.Target.Alias);}
            Check(one.Cache.Read(false,DateTime.UtcNow).Platform=="linux"&&two.Cache.Read(false,DateTime.UtcNow).Platform=="windows","platform detection and publication");
            var sources=Directory.GetFiles(data,"source-*.txt").Select(File.ReadAllText).ToArray();Check(sources.Contains(File.ReadAllText(Path.Combine(root,"src","Remote","collector.py"),Encoding.UTF8)),"Linux handshake includes current collector");
            string command=File.ReadAllText(Directory.GetFiles(data,"attempt-fixture-windows-*").Single());string encoded=Regex.Match(command,"FromBase64String\\('([^']+)'\\)").Groups[1].Value;string decoded;using(var gzip=new GZipStream(new MemoryStream(Convert.FromBase64String(encoded)),CompressionMode.Decompress))using(var reader=new StreamReader(gzip,Encoding.UTF8))decoded=reader.ReadToEnd();Check(sources.Contains(File.ReadAllText(Path.Combine(root,"src","Remote","collector_windows.ps1"),Encoding.UTF8)),"Windows handshake includes current collector");Check(decoded.Contains("WindowsInput")&&command.Length<8191,"Windows shared bridge bootstrap and command limit");
            long sequence=one.Cache.Read(false,DateTime.UtcNow).Sequence;monitor.Reconnect(linux);Until(()=>one.Cache.Read(false,DateTime.UtcNow).Sequence>sequence,5);Check(Directory.GetFiles(data,"attempt-fixture-linux-*").Length==2,"manual reconnect starts exactly one replacement");Check(Directory.GetFiles(data,"attempt-fixture-windows-*").Length==1,"other host not reconnected");
            var retry=monitor.Ensure(Target("fixture-retry"));Until(()=>retry.Control.RetryAt.HasValue,5);Check(retry.Control.FailureCount==1&&retry.Cache.Read(false,DateTime.UtcNow).Message.Contains("连接失败"),"offline failure includes actionable error and retry deadline");var stopwatch=Stopwatch.StartNew();monitor.Reconnect(retry.Target);Until(()=>retry.Cache.Read(false,DateTime.UtcNow).Sequence>0,5);Check(stopwatch.Elapsed.TotalSeconds<4&&retry.Control.FailureCount==0,"manual retry interrupts delay and success resets failures");
            var stalled=monitor.Ensure(Target("fixture-stall"));Until(()=>stalled.Control.Phase=="sampling",5);stopwatch.Restart();monitor.Stop(stalled.Key);Until(()=>stalled.Worker.IsCompleted,4);Check(stopwatch.Elapsed.TotalSeconds<3,"stop interrupts blocked reader and kills owned process");
            var fallbackTarget=Target("fixture-fallback");monitor.Store(fallbackTarget).SetPlatform("windows");var fallback=monitor.Ensure(fallbackTarget);Until(()=>fallback.Cache.Read(false,DateTime.UtcNow).Sequence>0,5);Check(fallback.Cache.Read(false,DateTime.UtcNow).Platform=="linux","cached platform failure redetects once");
        }
        int[] pids=Directory.GetFiles(data,"pid-*").Select(f=>Int32.Parse(Path.GetFileName(f).Substring(4))).ToArray();Until(()=>pids.All(p=>!Alive(p)),4);Check(pids.All(p=>!Alive(p)),"exit removes every owned fake SSH process");Console.WriteLine("PASS: "+checks+" native SSH checks; no network");return 0;
    }catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{Environment.SetEnvironmentVariable("PATH",path);Environment.SetEnvironmentVariable("NODEPERCH_FIXTURE_DIR",fixture);}}
}
