using System;using System.Diagnostics;using System.IO;using System.Linq;using System.Threading;
using NodePerchApp;using NodePerchCollaboration;
class CollaborationTransportTests {
 sealed class TraceTransport:IResourceTransport {
  readonly SshTransport inner=new SshTransport();readonly string path;
  public TraceTransport(CollaborationHub hub,string path){inner.Attach(hub);this.path=path;}
  public void Run(HostTarget t,int i,ConnectionControl c,Action<object> f,Action<string,string> s,string p){inner.Run(t,i,c,f,(state,message)=>{File.AppendAllText(path,state+": "+message+Environment.NewLine);s(state,message);},p);}
 }
 static int checks;static CollaborationHub a,b;static HostTarget ta,tb;static MonitorCoordinator ma,mb;
 static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
 static Envelope State(CollaborationHub hub,HostTarget target){DateTime at;long n;return hub.Link(target).Read(out at,out n);}
 static void Pump(){ma.Tick(new[]{ta},DateTime.UtcNow);mb.Tick(new[]{tb},DateTime.UtcNow);a.Tick(new[]{ta});b.Tick(new[]{tb});Thread.Sleep(100);}
 static void Wait(Func<bool> test,string label,int seconds=45){DateTime end=DateTime.UtcNow.AddSeconds(seconds);while(!test()&&DateTime.UtcNow<end)Pump();if(!test()){Console.WriteLine("A: "+ma.Store(ta).Read(false,DateTime.UtcNow).Message+" / "+(State(a,ta)==null?"no collaboration":State(a,ta).error));Console.WriteLine("B: "+mb.Store(tb).Read(false,DateTime.UtcNow).Message+" / "+(State(b,tb)==null?"no collaboration":State(b,tb).error));}Check(test(),label);}
 static void Submit(CollaborationHub hub,HostTarget target,string op,string text=""){hub.Submit(target,op,text);Wait(()=>hub.Link(target).Pending()==null,"acknowledged "+op);Check(hub.Link(target).LastReply.ok,"successful "+op);}
 static int Main(string[] args){try{
  string folder=args[0],room="";
  ta=new HostTarget{Id="ssh:fixture-coop-windows",Alias="fixture-coop-windows",Kind="ssh",Name="Windows 协议",SampleInterval=5};tb=new HostTarget{Id="ssh:fixture-coop-linux",Alias="fixture-coop-linux",Kind="ssh",Name="Linux 协议",SampleInterval=5};
  a=new CollaborationHub(Path.Combine(folder,"a","settings.json"));b=new CollaborationHub(Path.Combine(folder,"b","settings.json"));
  a.Configure(ta,"甲",room,true,false);b.Configure(tb,"乙",room,true,false);
  var x=new TraceTransport(a,Path.Combine(folder,"status-windows.log"));var y=new TraceTransport(b,Path.Combine(folder,"status-linux.log"));
  ma=new MonitorCoordinator(5,x,"Local\\CoopWireA_"+Guid.NewGuid());mb=new MonitorCoordinator(5,y,"Local\\CoopWireB_"+Guid.NewGuid());
  try{
   Wait(()=>State(a,ta)!=null&&State(a,ta).state!=null&&State(b,tb)!=null&&State(b,tb).state!=null,"both real subprocess bridges return room state");
   Check(State(a,ta).state.roomId==State(b,tb).state.roomId&&State(a,ta).state.queue.Count==0&&State(b,tb).state.owner==null,"blank directories automatically join one shared room without claiming use");
   Wait(()=>ma.Store(ta).Read(true,DateTime.UtcNow).Samples.Length>=2&&mb.Store(tb).Read(true,DateTime.UtcNow).Samples.Length>=2,"telemetry continues alongside bidirectional coordination");
   var windowsFrame=ma.Store(ta).Read(false,DateTime.UtcNow).Frame as System.Collections.IDictionary;
   Check(windowsFrame!=null&&windowsFrame.Contains("cpu_model")&&windowsFrame["cpu_model"] is string,"Windows CPU metadata, including unavailable values, survives shared sampling and the duplex bridge");
   Submit(a,ta,"message","Windows 中文留言\n第二行 😀");Submit(a,ta,"message","Windows 连续留言");
   Wait(()=>State(b,tb).state.events.Any(e=>e.text=="Windows 中文留言\n第二行 😀")&&State(b,tb).state.events.Count(e=>e.text=="Windows 连续留言")==1,"Windows messages preserve UTF-8 and consecutive packets");
   Submit(a,ta,"request","需要训练一小时");Submit(a,ta,"start");Submit(b,tb,"request","排队等待");Submit(b,tb,"message","请问什么时候结束？");
   Wait(()=>State(a,ta).state.events.Any(e=>e.text=="请问什么时候结束？"),"message delivered to the other client");
   File.WriteAllText(Path.Combine(folder,"drop-next-ack"),"1");var pending=b.Submit(tb,"message","断线重试只留一条");
   Wait(()=>!File.Exists(Path.Combine(folder,"drop-next-ack")),"fixture drops one acknowledgement");
   mb.Reconnect(tb);Wait(()=>b.Link(tb).Pending()==null,"pending operation reconciles after real reconnect");
   Wait(()=>State(a,ta).state.events.Count(e=>e.text=="断线重试只留一条")==1,"lost acknowledgement does not duplicate message");
   Check(Directory.GetFiles(folder,"session-fixture-coop-windows-*").Length==1,"other client never reconnects during queue and message operations");
   Submit(a,ta,"finish");Wait(()=>State(b,tb).state.owner==null&&State(b,tb).state.queue[0].id==b.Settings.ClientId,"handoff is delivered");Submit(b,tb,"start");
   Wait(()=>File.ReadAllLines(Path.Combine(folder,"samples-fixture-coop-windows")).Length>=4,"four Windows telemetry frames received");
   // The unchanged collector's first frame includes slow inventory queries. Check
   // steady-state delivery after that warm-up, while retaining the measured gaps.
   var times=File.ReadAllLines(Path.Combine(folder,"samples-fixture-coop-windows")).Select(Int64.Parse).ToArray();var gaps=times.Skip(1).Zip(times,(next,prev)=>(next-prev)/(double)TimeSpan.TicksPerSecond).ToArray();
   Console.WriteLine("Windows frame gaps (seconds): "+String.Join(", ",gaps.Select(t=>t.ToString("F3"))));Check(gaps.Length>=3&&gaps.Skip(1).All(t=>t>=4&&t<=8),"five-second telemetry cadence is preserved after initial inventory");
   var old=State(b,tb).state.owner.id;
   Wait(()=>State(a,ta).state.owner!=null&&State(a,ta).state.owner.id==old,"other client observes the new owner");
   File.WriteAllText(Path.Combine(folder,"drop-next-ack"),"1");a.Submit(ta,"message","Windows 握手后恢复待确认留言");
   Wait(()=>!File.Exists(Path.Combine(folder,"drop-next-ack")),"fixture drops a Windows acknowledgement");
   ma.Reconnect(ta);Wait(()=>a.Link(ta).Pending()==null,"Windows handshake and immediate pending retry share one reader");
   Wait(()=>State(b,tb).state.events.Count(e=>e.text=="Windows 握手后恢复待确认留言")==1,"Windows lost acknowledgement does not duplicate a message");
   Check(Directory.GetFiles(folder,"session-fixture-coop-windows-*").Length==2,"Windows creates only the explicitly requested replacement session");
   mb.Stop(MonitorScheduler.Key(tb));tb.Enabled=false;double previousPoll=State(a,ta).now;
   Wait(()=>State(a,ta).now>previousPoll,"remaining client polls after peer disconnect");Check(State(a,ta).state.owner!=null&&State(a,ta).state.owner.id==old,"disconnect does not release registered owner");
   b.Configure(tb,"乙",Path.Combine(folder,"missing-room"),true,false);tb.Enabled=true;mb.Reconnect(tb);
   Wait(()=>State(b,tb)!=null&&!String.IsNullOrEmpty(State(b,tb).error),"unavailable coordination reports its own error");long before=mb.Store(tb).Read(false,DateTime.UtcNow).Sequence;Wait(()=>mb.Store(tb).Read(false,DateTime.UtcNow).Sequence>before,"coordination errors do not stop performance sampling");
  }finally{ma.Dispose();mb.Dispose();}
  Thread.Sleep(700);foreach(string file in Directory.GetFiles(folder,"child-*")){int id=Int32.Parse(File.ReadAllText(file));bool alive=false;try{using(var p=Process.GetProcessById(id))alive=!p.HasExited;}catch(ArgumentException){}Check(!alive,"owned bridge process exits "+id);}
  Console.WriteLine("PASS: "+checks+" duplex transport checks (Windows real collector, Linux Python protocol fixture; no network)");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);if(ma!=null)ma.Dispose();if(mb!=null)mb.Dispose();return 1;}}
}
