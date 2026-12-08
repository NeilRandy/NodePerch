// Shared Windows coordinator; also compiled into the client for offline multi-client tests.
// Automatic preparation is opt-in and confined to one host-wide directory; existing rooms remain intact.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace NodePerchCollaboration {
    public sealed class Ticket { public string id,name,text; public int minutes; public double at; }
    public sealed class Reply { public long seq; public bool ok; public string error; }
    public sealed class Member { public string id,name; public double seen; public long lastSeq; public Reply reply; }
    public sealed class RoomEvent { public long id; public double at; public string kind,author,name,to,text; }
    public sealed class RoomState {
        public int schema=1; public string roomId; public long eventSeq; public double offerAt;
        public Ticket owner; public List<Ticket> queue=new List<Ticket>();
        public List<Member> members=new List<Member>(); public List<RoomEvent> events=new List<RoomEvent>();
    }
    public sealed class Command { public string id,name,op,text,to,roomId; public long seq; public int minutes; }
    public sealed class Envelope { public string type="collaboration",error=""; public RoomState state; public Reply ack; public double now; }
    public static class RoomStore {
        public static string DefaultDirectory {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NodePerch","Collaboration");}}
        static void LocalDirectory(string directory){
            if(!Path.IsPathRooted(directory)||directory.StartsWith(@"\\"))throw new IOException("请使用主机本地磁盘的绝对目录。");
            for(var part=new DirectoryInfo(directory);part!=null;part=part.Parent)
                if(part.Exists&&(part.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("协作目录及其上级目录不能是符号链接或目录联接。");
        }
        public static string Prepare(string directory){
            LocalDirectory(directory);directory=Path.GetFullPath(directory);Directory.CreateDirectory(directory);LocalDirectory(directory);
            string marker=Path.Combine(directory,"nodeperch-room.json"),state=Path.Combine(directory,"nodeperch-state.json"),lockPath=Path.Combine(directory,"nodeperch.lock");
            Regular(lockPath);FileStream lease=null;
            for(int i=0;i<40&&lease==null;i++){try{lease=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){if(i==39)throw new IOException("协作目录忙或无写入权限，请检查目录权限后重新连接。");Thread.Sleep(25);}}
            using(lease){
                if(File.Exists(marker)){
                    var existing=Json().Deserialize<RoomState>(Read(marker));Guid id;
                    if(existing==null||existing.schema!=1||!Guid.TryParse(existing.roomId,out id))throw new IOException("协作空间标识损坏，原文件已保留，请联系管理员。");
                }else{
                    if(File.Exists(state))throw new IOException("协作空间缺少标识文件，已有记录已保留，请联系管理员恢复。");
                    string tmp=marker+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{WriteDefinition(tmp);File.Move(tmp,marker);}
                    finally{if(File.Exists(tmp))File.Delete(tmp);}
                }
            }
            return directory;
        }
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=1048576};}
        public static double Now(){return (DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds;}
        static string Clean(string s,int max,bool required){s=(s??"").Trim();if(s.Length>max||(required&&s.Length==0)||s.Any(c=>Char.IsControl(c)&&c!='\n'))throw new InvalidOperationException("文字为空、过长或含控制字符。");return s;}
        static void Regular(string path){if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("协作文件不能是符号链接。");}
        public static void Initialize(string directory){
            if(!Path.IsPathRooted(directory)||directory.StartsWith(@"\\"))throw new IOException("请使用主机本地磁盘的绝对目录。");
            directory=Path.GetFullPath(directory);Directory.CreateDirectory(directory);
            if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException("协作目录不能是符号链接。");
            string marker=Path.Combine(directory,"nodeperch-room.json");
            WriteDefinition(marker);
        }
        static void WriteDefinition(string path){
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] bytes=Encoding.UTF8.GetBytes(Json().Serialize(new RoomState{roomId=Guid.NewGuid().ToString()}));f.Write(bytes,0,bytes.Length);f.Flush(true);
            }
        }
        static string Read(string file){Regular(file);if(new FileInfo(file).Length>1048576)throw new IOException("协作数据超过大小限制。");return File.ReadAllText(file,Encoding.UTF8);}
        static void Save(string path,RoomState state){
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {byte[] bytes=Encoding.UTF8.GetBytes(Json().Serialize(state));if(bytes.Length>1048576)throw new IOException("协作数据超过大小限制。");
                using(var f=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);
            }finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        static void Event(RoomState s,double now,string kind,Member m,string to,string text){s.events.Add(new RoomEvent{id=++s.eventSeq,at=now,kind=kind,author=m==null?"":m.id,name=m==null?"系统":m.name,to=to??"",text=text??""});while(s.events.Count>120)s.events.RemoveAt(0);}
        static void Offer(RoomState s,double now,string oldHead){
            if(s.owner!=null||s.queue.Count==0){s.offerAt=0;return;}
            if(s.offerAt==0||s.queue[0].id!=oldHead){s.offerAt=now;Event(s,now,"offer",null,s.queue[0].id,"轮到你了，请在五分钟内确认开始使用。");}
        }
        public static Envelope Apply(string directory,Command command,double now){
            var response=new Envelope{now=now};
            try {
                if(command==null)throw new InvalidOperationException("缺少请求。");
                Guid client;if(!Guid.TryParse(command.id,out client))throw new InvalidOperationException("客户端身份无效。");
                command.name=Clean(command.name,24,true);
                if(!Path.IsPathRooted(directory)||directory.StartsWith(@"\\")||!Directory.Exists(directory))throw new IOException("协作目录不存在，请联系管理员初始化。");
                if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException("协作目录不能是符号链接。");
                string marker=Path.Combine(directory,"nodeperch-room.json"),path=Path.Combine(directory,"nodeperch-state.json"),lockPath=Path.Combine(directory,"nodeperch.lock");
                if(!File.Exists(marker))throw new IOException("此目录尚未初始化 NodePerch 协作，请联系管理员。");
                var definition=Json().Deserialize<RoomState>(Read(marker));Guid room;
                if(definition==null||definition.schema!=1||!Guid.TryParse(definition.roomId,out room))throw new IOException("协作目录版本或标识无效。");
                Regular(lockPath);FileStream lease=null;
                for(int i=0;i<40&&lease==null;i++){try{lease=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){if(i==39)throw new IOException("协作目录忙，请稍后重试。");Thread.Sleep(25);}}
                using(lease){
                    var s=File.Exists(path)?Json().Deserialize<RoomState>(Read(path)):new RoomState{roomId=definition.roomId};
                    if(s==null||s.schema!=1||s.roomId!=definition.roomId||s.queue==null||s.members==null||s.events==null||s.members.Count>256||s.queue.Count>256)throw new IOException("协作状态损坏或版本不兼容；原文件已保留，请联系管理员。");
                    if(command.op!="poll"&&!String.IsNullOrEmpty(command.roomId)&&command.roomId!=s.roomId){response.state=s;response.ack=new Reply{seq=command.seq,ok=false,error="协作空间已更换，旧操作未执行。请核对新状态后重新操作。"};return response;}
                    bool changed=!File.Exists(path);string oldHead=s.queue.Count>0?s.queue[0].id:"";
                    if(s.owner==null&&s.queue.Count>0&&s.offerAt>0&&now-s.offerAt>=300){var expired=s.queue[0];s.queue.RemoveAt(0);Event(s,now,"expired",null,expired.id,"到号后五分钟未确认，本次排队已取消。");changed=true;}
                    var m=s.members.FirstOrDefault(x=>x.id==command.id);
                    if(m==null){if(s.members.Count>=256)throw new IOException("协作成员记录已满，请联系管理员。");m=new Member{id=command.id,name=command.name};s.members.Add(m);changed=true;}
                    if(now-m.seen>=15||m.name!=command.name){m.seen=now;m.name=command.name;changed=true;}
                    if(command.op!="poll"){
                        if(command.seq<=0)throw new InvalidOperationException("请求序号无效。");
                        if(command.seq==m.lastSeq){response.ack=m.reply;}
                        else if(command.seq<m.lastSeq){response.ack=new Reply{seq=command.seq,ok=false,error="此请求已过期，请查看最新状态后操作。"};}
                        else {
                            var reply=new Reply{seq=command.seq,ok=true,error=""};
                            try {
                                string text=Clean(command.text,500,false);
                                if(command.op=="request"){
                                    if(s.owner!=null&&s.owner.id==m.id)throw new InvalidOperationException("你已经登记使用此主机。");
                                    if(s.queue.Any(x=>x.id==m.id))throw new InvalidOperationException("你已经在队列中。");
                                    if(command.minutes<1||command.minutes>1440)throw new InvalidOperationException("预计时长须为 1 到 1440 分钟。");
                                    s.queue.Add(new Ticket{id=m.id,name=m.name,text=text,minutes=command.minutes,at=now});Event(s,now,"request",m,s.owner==null?"":s.owner.id,text);
                                }else if(command.op=="start"){
                                    if(s.owner!=null)throw new InvalidOperationException("主机仍有人登记使用，请等待对方结束。");
                                    if(s.queue.Count==0||s.queue[0].id!=m.id)throw new InvalidOperationException("请先申请并等待轮到你。");
                                    s.owner=s.queue[0];s.queue.RemoveAt(0);Event(s,now,"start",m,"","已确认开始使用。");
                                }else if(command.op=="finish"){
                                    if(s.owner==null||s.owner.id!=m.id)throw new InvalidOperationException("只能结束自己的使用登记。");
                                    s.owner=null;Event(s,now,"finish",m,"","已结束使用登记。");
                                }else if(command.op=="cancel"){
                                    if(s.queue.RemoveAll(x=>x.id==m.id)>0)Event(s,now,"cancel",m,"","已取消排队。");
                                }else if(command.op=="message"){
                                    if(text.Length==0)throw new InvalidOperationException("请填写留言。");
                                    if(!String.IsNullOrEmpty(command.to)&&!s.members.Any(x=>x.id==command.to))throw new InvalidOperationException("收件成员不存在。");
                                    Event(s,now,"message",m,command.to,text);
                                }else throw new InvalidOperationException("未知协作操作。");
                            }catch(InvalidOperationException e){reply.ok=false;reply.error=e.Message;}
                            m.lastSeq=command.seq;m.reply=reply;response.ack=reply;changed=true;
                        }
                    }
                    long eventsBefore=s.eventSeq;Offer(s,now,oldHead);if(s.eventSeq!=eventsBefore)changed=true;
                    if(changed)Save(path,s);response.state=s;
                }
            }catch(Exception e){response.error=e.Message;response.ack=null;response.state=null;}
            return response;
        }
        public static string Exchange(string path,string json){return Json().Serialize(Apply(path,Json().Deserialize<Command>(json),Now()));}
    }
    // Keep input off the polling loop, using the bootstrap's pipe-aware reader.
    public sealed class BridgeInput {
        readonly System.Collections.Concurrent.ConcurrentQueue<string> queue=new System.Collections.Concurrent.ConcurrentQueue<string>();
        public volatile bool Done;public string Error="";public void Start(TextReader reader){var t=new Thread(()=>{try{string line;while((line=reader.ReadLine())!=null){if(line.Length>8192||queue.Count>=16){Error="协作输入超过限制。";break;}queue.Enqueue(line);}}catch(IOException e){Error=e.Message;}catch(ObjectDisposedException){}finally{Done=true;}});t.IsBackground=true;t.Start();}
        public string Next(){string value;return queue.TryDequeue(out value)?value:null;}
    }
}
