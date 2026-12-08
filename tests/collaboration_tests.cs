using System;using System.IO;using System.Linq;using System.Diagnostics;using System.Threading;using System.Web.Script.Serialization;
using System.Windows;using System.Windows.Controls;using System.Windows.Media;using System.Windows.Media.Imaging;using System.Windows.Threading;
using NodePerchApp;using NodePerchCollaboration;
class CollaborationTests {
 static int checks;static readonly JavaScriptSerializer json=new JavaScriptSerializer();
 static void Check(bool value,string label){if(!value)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
 static Command Cmd(string id,long seq,string op,string text=""){return new Command{id=id,name=id.Substring(0,5),seq=seq,op=op,text=text,minutes=60};}
 static void Pump(){var f=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>f.Continue=false));Dispatcher.PushFrame(f);}
 [STAThread]static int Main(string[] args){try{
  if(args[0]=="prepare"){RoomStore.Prepare(args[1]);return 0;}
  if(args[0]=="worker"){var result=RoomStore.Apply(args[1],Cmd(args[2],1,"request"),1000);return result.error==""&&result.ack.ok?0:2;}
  string root=args[0],folder=args[1];Directory.CreateDirectory(folder);string room=Path.Combine(folder,"room");RoomStore.Initialize(room);
  string a=Guid.NewGuid().ToString(),b=Guid.NewGuid().ToString();double now=1000;
  string automatic=Path.Combine(folder,"automatic");
  var creators=Enumerable.Range(0,6).Select(i=>Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"prepare "+SshTransport.Quote(automatic)){UseShellExecute=false,CreateNoWindow=true})).ToArray();
  foreach(var p in creators){Check(p.WaitForExit(10000)&&p.ExitCode==0,"concurrent automatic preparation succeeds");p.Dispose();}
  string marker=Path.Combine(automatic,"nodeperch-room.json"),originalMarker=File.ReadAllText(marker);
  RoomStore.Apply(automatic,Cmd(a,0,"poll"),now);var joined=RoomStore.Apply(automatic,Cmd(b,0,"poll"),now);
  Check(joined.state.members.Count==2&&joined.state.queue.Count==0&&joined.state.owner==null,"automatic room shares presence without joining a queue");
  RoomStore.Prepare(automatic);Check(File.ReadAllText(marker)==originalMarker,"automatic preparation preserves the existing room identity");
  string originalState=File.ReadAllText(Path.Combine(automatic,"nodeperch-state.json"));File.WriteAllText(marker,"broken");bool rejected=false;try{RoomStore.Prepare(automatic);}catch{rejected=true;}
  Check(rejected&&File.ReadAllText(marker)=="broken"&&File.ReadAllText(Path.Combine(automatic,"nodeperch-state.json"))==originalState,"automatic preparation preserves corrupt markers and existing records");
  File.Delete(marker);rejected=false;try{RoomStore.Prepare(automatic);}catch{rejected=true;}
  Check(rejected&&!File.Exists(marker),"missing marker with existing state never starts a replacement room");
  var r=RoomStore.Apply(room,Cmd(a,0,"poll"),now);Check(r.error==""&&r.state.owner==null,"initialized room joins without claiming resource");
  r=RoomStore.Apply(room,Cmd(a,1,"request","试验"),now);Check(r.ack.ok&&r.state.queue.Count==1&&r.state.offerAt==now,"request creates queue and five-minute offer");
  r=RoomStore.Apply(room,Cmd(a,1,"request","试验"),now+1);Check(r.ack.ok&&r.state.queue.Count==1,"replayed request is idempotent");
  r=RoomStore.Apply(room,Cmd(b,1,"request"),now+2);Check(r.state.queue[1].id==b,"second participant follows server order");
  r=RoomStore.Apply(room,Cmd(b,2,"start"),now+3);Check(!r.ack.ok&&r.state.owner==null,"non-head participant cannot start");
  r=RoomStore.Apply(room,Cmd(a,2,"start"),now+4);Check(r.ack.ok&&r.state.owner.id==a,"queue head starts explicitly");
  r=RoomStore.Apply(room,Cmd(b,3,"finish"),now+5);Check(!r.ack.ok&&r.state.owner.id==a,"other participant cannot release owner");
  r=RoomStore.Apply(room,Cmd(b,0,"poll"),now+5000);Check(r.state.owner.id==a&&r.state.queue[0].id==b,"owner remains registered across disconnection and long inactivity");
  r=RoomStore.Apply(room,Cmd(a,3,"finish"),now+5001);Check(r.ack.ok&&r.state.offerAt==now+5001&&r.state.queue[0].id==b,"finish offers the next participant");
  r=RoomStore.Apply(room,Cmd(a,0,"poll"),now+5302);Check(r.state.queue.Count==0&&r.state.events.Last().kind=="expired","unaccepted offer expires after five minutes");
  r=RoomStore.Apply(room,Cmd(a,4,"message","中文回复"),now+5303);long seq=r.state.eventSeq;
  r=RoomStore.Apply(room,Cmd(a,4,"message","中文回复"),now+5304);Check(r.state.eventSeq==seq&&r.ack.ok,"message retry never duplicates a committed message");
  r=RoomStore.Apply(room,Cmd(a,1,"request"),now+5305);Check(!r.ack.ok&&r.state.queue.Count==0,"older command is rejected instead of repeated");
  var stale=Cmd(a,5,"message","old room");stale.roomId=Guid.NewGuid().ToString();r=RoomStore.Apply(room,stale,now+5306);Check(!r.ack.ok&&!r.state.events.Any(e=>e.text=="old room"),"pending command cannot be replayed into a replacement room");
  string missing=Path.Combine(folder,"uninitialized");Directory.CreateDirectory(missing);r=RoomStore.Apply(missing,Cmd(a,0,"poll"),now);Check(r.error!=""&&Directory.GetFiles(missing).Length==0,"uninitialized directories are never written");
  string statePath=Path.Combine(room,"nodeperch-state.json"),good=File.ReadAllText(statePath);File.WriteAllText(statePath,"invalid");r=RoomStore.Apply(room,Cmd(a,0,"poll"),now);Check(r.error!=""&&File.ReadAllText(statePath)=="invalid","corrupt state is preserved without reset");File.WriteAllText(statePath,good);
  using(var locked=new FileStream(Path.Combine(room,"nodeperch.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){r=RoomStore.Apply(room,Cmd(a,0,"poll"),now);Check(r.error!="","lock contention is bounded and leaves state intact");}
  using(var lockedState=new FileStream(statePath,FileMode.Open,FileAccess.Read,FileShare.Read)){r=RoomStore.Apply(room,Cmd(a,5,"message","保存失败"),now+5307);Check(r.error!=""&&r.ack==null&&r.state==null&&File.ReadAllText(statePath)==good,"failed disk commit never acknowledges an operation");}
  string parallel=Path.Combine(folder,"parallel");RoomStore.Initialize(parallel);var workers=Enumerable.Range(0,8).Select(i=>Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"worker "+SshTransport.Quote(parallel)+" "+Guid.NewGuid()){UseShellExecute=false,CreateNoWindow=true})).ToArray();
  foreach(var p in workers){Check(p.WaitForExit(10000)&&p.ExitCode==0,"concurrent process commits request");p.Dispose();}
  r=RoomStore.Apply(parallel,Cmd(a,0,"poll"),now+1);Check(r.state.queue.Count==8&&r.state.queue.Select(x=>x.id).Distinct().Count()==8,"concurrent writers lose no requests");Check(r.state.queue.Select(x=>x.id).SequenceEqual(r.state.events.Where(x=>x.kind=="request").Select(x=>x.author)),"queue order matches serialized request events");
  var target=new HostTarget{Id="ssh:test-room",Kind="ssh",Alias="test-room",Name="测试协作主机"};string cfg=Path.Combine(folder,"user","settings.json");
  var hub=new CollaborationHub(cfg);hub.Configure(target,"甲",room,true,false);var link=hub.Link(target);
  CollaborationHub.ValidateConnection("乙","");Check(new CollaborationHub(cfg).Settings.DefaultName=="甲","saved nickname is available for the next host and automatic location is valid");
  link.Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(room,new Command{id=hub.Settings.ClientId,name="甲",op="poll"},RoomStore.Now()))));hub.Tick(new[]{target});
  var pending=hub.Submit(target,"message","持久请求\r\n第二行");var restarted=new CollaborationHub(cfg);Check(restarted.Link(target).Pending().seq==pending.seq&&pending.text=="持久请求\n第二行","pending multiline command persists before sending");
  link.Publish(json.DeserializeObject(json.Serialize(new Envelope{error="write failed",ack=new Reply{seq=pending.seq,ok=true}})));hub.Tick(new[]{target});Check(link.Pending()!=null,"error envelope cannot clear a pending operation");
  var answer=RoomStore.Apply(room,pending,RoomStore.Now());link.Publish(json.DeserializeObject(json.Serialize(answer)));link.Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(room,new Command{id=hub.Settings.ClientId,name="甲",op="poll"},RoomStore.Now()))));hub.Tick(new[]{target});Check(link.Pending()==null,"poll after acknowledgement cannot lose the acknowledgement");
  int notifications=0;hub.Notification+=(t,m)=>notifications++;RoomStore.Apply(room,Cmd(b,4,"message","关闭提醒测试"),RoomStore.Now());link.Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(room,new Command{id=hub.Settings.ClientId,name="甲",op="poll"},RoomStore.Now()))));hub.Tick(new[]{target});Check(notifications==0,"notifications are off by default and cursor still advances");
  hub.Configure(target,"甲",room,true,true);RoomStore.Apply(room,Cmd(b,5,"message","开启提醒测试"),RoomStore.Now());link.Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(room,new Command{id=hub.Settings.ClientId,name="甲",op="poll"},RoomStore.Now()))));hub.Tick(new[]{target});hub.Tick(new[]{target});Check(notifications==1,"opt-in notification delivered once for a new event");
  var restored=new CollaborationHub(cfg);restored.Notification+=(t,m)=>notifications++;restored.Link(target).Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(room,new Command{id=restored.Settings.ClientId,name="甲",op="poll"},RoomStore.Now()))));restored.Tick(new[]{target});Check(notifications==1,"notification cursor survives restart");
  using(var lockedSettings=new FileStream(cfg+".collaboration.json",FileMode.Open,FileAccess.Read,FileShare.Read)){long before=hub.Settings.Sequence;bool failed=false;try{hub.Submit(target,"message","本地保存失败");}catch(IOException){failed=true;}Check(failed&&link.Pending()==null&&hub.Settings.Sequence==before,"failed local persistence never exposes a command to the sender");}
  using(var app=new DashboardController(root,Path.Combine(folder,"ui-settings.json"),5,null,new CollaborationDemoTransport(),"Local\\CoopTest_"+Guid.NewGuid())){
   app.Targets.Add(target);app.Collaboration.Configure(target,"界面测试",room,true,false);app.Select(target);app.Window.Show();Pump();app.Tick();Thread.Sleep(800);app.Tick();
   app.ShowCollaboration(target);Pump();var panel=(FrameworkElement)Ui.Find<ContentControl>(app.Window,"CollaborationHost").Content;Check(Ui.Find<Button>(panel,"CollabRequest").IsEnabled,"collaboration dialog renders live controls");
   foreach(string theme in new[]{"dark","light"}){DashboardTheme.Apply(app.Window,theme);app.Window.UpdateLayout();Pump();var bitmap=new RenderTargetBitmap((int)app.Window.ActualWidth,(int)app.Window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(app.Window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var f=File.Create(Path.Combine(folder,"collaboration-"+theme+".png")))png.Save(f);}
   app.Window.Hide();int renders=app.RenderCount;app.Collaboration.Configure(target,"界面测试",room,true,true);int hidden=0;app.Collaboration.Notification+=(t,m)=>hidden++;
   RoomStore.Apply(room,Cmd(b,6,"message","隐藏窗口测试"),RoomStore.Now());Thread.Sleep(5500);app.Tick();Check(hidden==1&&app.RenderCount==renders,"hidden window processes notifications without rendering resources");
   Check(app.Monitor.Sessions.Count==1&&app.Monitor.Store(target).Read(true,DateTime.UtcNow).Samples.Length>=2,"collaboration keeps a single five-second sampling session");app.Exit();
  }
  Console.WriteLine("PASS: "+checks+" collaboration checks; screenshots: "+folder);return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
