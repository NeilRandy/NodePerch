using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using System.Reflection;using System.Text;using System.Threading;using System.Web.Script.Serialization;
using NodePerchApp;using NodePerchSampling;using NodePerchCollaboration;

public sealed class SamplingPeer:IDisposable {
    public Process Process;public readonly List<Dictionary<string,object>> Packets=new List<Dictionary<string,object>>();public string Error="";
    public readonly string Id=Guid.NewGuid().ToString();public int Frames;public bool Exited;
    public SamplingPeer(string root,string sampling,string room,int interval,bool collaboration){
        string source="function Start-WindowsResourceCollector { param($IntervalSeconds,$Samples,$Control) while(-not $Control.StopRequested){ $started=[Diagnostics.Stopwatch]::StartNew(); $frame=@{updated=[DateTimeOffset]::UtcNow.ToString('o');host='fixture';cpu=20;gpus=@(@{index=0;util=40});processes=@();collector_pid=$PID}; [NodePerchSampling.Store]::Publish($Control.SharedDirectory,($frame|ConvertTo-Json -Depth 8 -Compress),$Control.IntervalSeconds); while(-not $Control.StopRequested -and $started.Elapsed.TotalSeconds -lt $Control.IntervalSeconds){Start-Sleep -Milliseconds 50} } }";
        var init=Fields.Object("interval",interval,"collector",source,"bridge",File.ReadAllText(Path.Combine(root,"src","Remote","collaboration_windows.ps1")),"store",File.ReadAllText(Path.Combine(root,"src","Remote","collaboration_store.cs")),"sharedStore",File.ReadAllText(Path.Combine(root,"src","Remote","shared_sampling.cs")),"samplingDirectory",sampling,"directory",room,"identity",Fields.Object("id",Id,"name","fixture"),"collaboration",collaboration);
        string command=(string)typeof(SshTransport).GetMethod("WindowsCollaborationCommand",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        int at=command.IndexOf(' ');Process=new Process{StartInfo=new ProcessStartInfo(command.Substring(0,at),command.Substring(at+1)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)}};
        Process.OutputDataReceived+=(s,e)=>{if(e.Data==null)return;try{var p=new JavaScriptSerializer{MaxJsonLength=16777216}.Deserialize<Dictionary<string,object>>(e.Data);lock(Packets){Packets.Add(p);if(p.ContainsKey("updated"))Frames++;if(Fields.Text(Fields.Get(p,"type"))=="sampling_error")Error=Fields.Text(Fields.Get(p,"error"));}}catch(Exception ex){Error=ex.Message;}};
        Process.ErrorDataReceived+=(s,e)=>{if(!String.IsNullOrEmpty(e.Data))Error+=e.Data;};Process.Start();Process.BeginOutputReadLine();Process.BeginErrorReadLine();Send(init);
    }
    public Dictionary<string,object> LastFrame(){lock(Packets)return Packets.LastOrDefault(p=>p.ContainsKey("updated"));}
    public Dictionary<string,object>[] All(){lock(Packets)return Packets.ToArray();}
    public void Send(object packet){byte[] bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(packet)+"\n");Process.StandardInput.BaseStream.Write(bytes,0,bytes.Length);Process.StandardInput.BaseStream.Flush();}
    public void Interval(int seconds){Send(Fields.Object("type","sampling","interval",seconds));}
    public int Collector {get{return Convert.ToInt32(Fields.Get(LastFrame(),"collector_pid",0));}}
    public int IntervalNow {get{return Convert.ToInt32(Fields.Get(LastFrame(),"shared_interval",0));}}
    public void Close(bool crash=false){if(Exited)return;Exited=true;if(crash)Process.Kill();else Process.StandardInput.Close();if(!Process.WaitForExit(10000)){Process.Kill();throw new Exception("Subscriber did not exit");}}
    public void Dispose(){try{Close();}finally{Process.Dispose();}}
}
public static class SharedSamplingTests {
    static int checks;static List<SamplingPeer> peers=new List<SamplingPeer>();
    static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS "+name);}
    static void Wait(Func<bool> condition,string name,int seconds=25){var deadline=DateTime.UtcNow.AddSeconds(seconds);while(!condition()){foreach(var p in peers.Where(p=>!p.Exited))if(p.Error!="")throw new Exception(p.Error);if(DateTime.UtcNow>deadline)throw new Exception("Timeout: "+name);Thread.Sleep(100);}Check(true,name);}
    static SamplingPeer Add(string root,string sample,string room,int interval,bool coop){var p=new SamplingPeer(root,sample,room,interval,coop);peers.Add(p);return p;}
    public static int Main(string[] args){try{Run(args[0],args[1]);Console.WriteLine("PASS: "+checks+" shared sampling checks");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{foreach(var p in peers)try{p.Dispose();}catch{}}}
    static void Run(string root,string folder){
        Directory.CreateDirectory(folder);string sample=Path.Combine(folder,"sampling"),room=Path.Combine(folder,"room");Directory.CreateDirectory(room);RoomStore.Initialize(room);
        Store.Prepare(sample);Store.Prepare(sample);string a=Guid.NewGuid().ToString(),b=Guid.NewGuid().ToString();Store.Heartbeat(sample,a,10);Check(Store.Heartbeat(sample,b,2)==2,"fastest live subscriber controls cadence");Store.Heartbeat(sample,b,2,true);Check(Store.Desired(sample)==10,"leaving subscriber releases fast demand");Store.Heartbeat(sample,a,10,true);
        using(var lease=Store.TryLeader(sample)){Check(lease!=null&&Store.TryLeader(sample)==null,"strong lease excludes duplicate collector");}
        using(var lease=Store.TryLeader(sample)){Check(lease!=null,"released lease can be acquired");}
        var policy=new IntervalPolicy(5);Check(policy.Update(2,0)==2&&policy.Update(10,1)==2&&policy.Update(10,10)==2&&policy.Update(10,11)==10,"immediate speedup and delayed slowdown");
        var first=Add(root,sample,room,10,false);Wait(()=>first.Frames>0,"non-collaboration subscriber receives samples");Check(!first.All().Any(p=>Fields.Text(Fields.Get(p,"type"))=="collaboration"),"disabled collaboration never joins a room");
        var second=Add(root,sample,room,5,true);var third=Add(root,sample,room,2,false);
        Wait(()=>first.IntervalNow==2&&second.IntervalNow==2&&third.IntervalNow==2,"mixed 10/5/2 requests share two-second sampling");
        Check(first.Collector==second.Collector&&first.Collector==third.Collector,"all three clients see one collector PID");
        var f=first.LastFrame();string cache=Fields.Text(Fields.Get(f,"shared_id"));long initialSeq=Convert.ToInt64(Fields.Get(f,"shared_seq"));
        Check(Fields.Items(Fields.Get(f,"shared_history")).Length>=2,"slow subscriber receives intermediate history points");
        var local=new ResourceHostCache();FramePublisher.Publish(local,f,DateTime.UtcNow,"windows");int points=local.Read(true,DateTime.UtcNow).Samples.Length;FramePublisher.Publish(local,f,DateTime.UtcNow,"windows");Check(local.Read(true,DateTime.UtcNow).Samples.Length==points,"client cache deduplicates replayed shared samples");
        Wait(()=>second.All().Any(p=>Fields.Get(p,"state")!=null),"collaboration poll remains independent");
        var roomPacket=second.All().Last(p=>Fields.Get(p,"state")!=null);string roomId=Fields.Text(Fields.Get(Fields.Get(roomPacket,"state"),"roomId"));
        second.Send(Fields.Object("id",second.Id,"name","fixture","op","message","seq",1,"roomId",roomId,"text","shared sampling test"));
        Wait(()=>second.All().Any(p=>Fields.Get(p,"ack")!=null),"message confirmation arrives through existing connection",5);
        Check(Convert.ToBoolean(Fields.Get(Fields.Get(second.All().Last(p=>Fields.Get(p,"ack")!=null),"ack"),"ok")),"message is committed successfully");
        int pid=first.Collector;third.Interval(10);Wait(()=>second.IntervalNow==5,"slowdown follows remaining fastest demand",25);Check(second.Collector==pid,"rate change does not replace collector");
        third.Interval(2);Wait(()=>third.IntervalNow==2,"hot speedup applies without SSH reconnect",8);
        first.Close();Wait(()=>second.Collector!=pid&&third.Collector==second.Collector,"leader departure hands off to exactly one follower",25);
        Check(Fields.Text(Fields.Get(second.LastFrame(),"shared_id"))==cache&&Convert.ToInt64(Fields.Get(second.LastFrame(),"shared_seq"))>initialSeq,"handoff preserves cache identity and sequence");
        third.Close();Wait(()=>second.IntervalNow==5,"remaining five-second client continues",25);
        var fourth=Add(root,sample,room,10,false);Wait(()=>fourth.Frames>0,"late subscriber reads existing shared history");
        int oldLeader=second.Collector;second.Close(true);Wait(()=>fourth.Collector!=oldLeader,"crashed leader lease releases for takeover",25);
        Wait(()=>fourth.IntervalNow==10,"expired crashed subscription no longer forces fast sampling",40);
        fourth.Close();using(var lease=Store.TryLeader(sample)){Check(lease!=null,"all clients exit without leaving a live sampler");}
        var subscribers=new JavaScriptSerializer().Deserialize<SubscriptionState>(File.ReadAllText(Path.Combine(sample,"subscribers.json")));Check(subscribers.clients.Count==0,"normal exits clean subscriptions and expired peers are pruned");
        string file=Path.Combine(sample,"samples.json");var json=new JavaScriptSerializer{MaxJsonLength=16777216};var saved=json.Deserialize<Samples>(File.ReadAllText(file));double now=Store.Now();saved.history=new List<Point>{new Point{seq=1,at=now-601},new Point{seq=2,at=now-599}};File.WriteAllText(file,json.Serialize(saved));Store.Publish(sample,"{\"updated\":\"fixture\",\"cpu\":1,\"gpus\":[]}",10);Check(json.Deserialize<Samples>(File.ReadAllText(file)).history.All(p=>p.at>=Store.Now()-600),"shared cache prunes samples older than ten minutes");
        File.WriteAllText(file,"not json");bool rejected=false;try{Store.Prepare(sample);}catch{rejected=true;}Check(rejected&&File.ReadAllText(file)=="not json","corrupt cache preserved instead of silently creating another collector");
    }
}
