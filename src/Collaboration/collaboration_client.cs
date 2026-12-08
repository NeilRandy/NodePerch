using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using NodePerchCollaboration;

namespace NodePerchApp {
    public sealed class CollaborationUsage {
        public string Prefix {get;set;} public string Primary {get;set;} public string Suffix {get;set;} public string Next {get;set;}
        public bool Active {get;set;} public bool Stale {get;set;}
        public CollaborationUsage(){Prefix=Primary=Suffix=Next="";}
        public string Summary {get{return Prefix+Primary+Suffix+(Next==""?"":" · 下一位 · "+Next)+(Stale?" · 未同步":"");}}
    }
    public sealed class CollaborationOptions {
        public bool Enabled,Notify;public string Name="",Directory="",RoomId="";public long Cursor=-1;public Command Pending;
        public string ClearedRoomId="";public long ClearedThrough,UnreadMessage;
        public long MessageFloor(string roomId){return ClearedRoomId==roomId?ClearedThrough:0;}
    }
    public sealed class CollaborationSettings {
        public int Version=1;public string ClientId=Guid.NewGuid().ToString(),DefaultName="";public long Sequence;
        public Dictionary<string,CollaborationOptions> Hosts=new Dictionary<string,CollaborationOptions>();
    }
    public sealed class CollaborationLink {
        readonly object gate=new object();
        public CollaborationOptions Options;public string Feedback="",FeedbackKind="info";public Reply LastReply;
        Envelope latest;RoomState lastState;Reply ack;Command pending;DateTime received,pendingSince;long revision;
        internal bool HasUnread {get{return Options.UnreadMessage>Options.MessageFloor(Options.RoomId);}}
        public CollaborationLink(CollaborationOptions options){Options=options;SetPending(options.Pending);}
        public void Publish(object value){
            var json=new JavaScriptSerializer{MaxJsonLength=1048576};var e=json.Deserialize<Envelope>(json.Serialize(value));
            lock(gate){latest=e;received=DateTime.UtcNow;revision++;if(String.IsNullOrEmpty(e.error)){if(e.state!=null)lastState=e.state;if(e.ack!=null)ack=e.ack;}}
        }
        public Envelope Read(out DateTime at,out long version){lock(gate){at=received;version=revision;return latest;}}
        public RoomState ReadState(DateTime now,out bool fresh){lock(gate){fresh=latest!=null&&latest.state!=null&&String.IsNullOrEmpty(latest.error)&&(now-received).TotalSeconds<15;return lastState;}}
        public Reply TakeAck(){lock(gate){var a=ack;ack=null;return a;}}
        public Command Pending(){lock(gate)return pending;}
        public void Replace(CollaborationOptions options){lock(gate){if(Options.Name!=options.Name||Options.Enabled!=options.Enabled)latest=null;if(Options.Directory!=options.Directory){latest=null;lastState=null;ack=null;received=DateTime.MinValue;revision++;}Options=options;SetPending(options.Pending);}}
        public void ClearPending(){SetPending(null);}
        public void Invalidate(){lock(gate){latest=null;lastState=null;ack=null;received=DateTime.MinValue;revision++;}}
        public void SetPending(Command command){lock(gate){if(pending==null||command==null||pending.seq!=command.seq)pendingSince=DateTime.UtcNow;Options.Pending=command;pending=command;}}
        public bool ConfirmationTimedOut(DateTime now){lock(gate)return pending!=null&&(now-pendingSince).TotalSeconds>=30;}
    }
    public interface ICollaborationTransport {void Attach(CollaborationHub hub);}
    public sealed class CollaborationHub {
        readonly string path;readonly Dictionary<string,CollaborationLink> links=new Dictionary<string,CollaborationLink>();readonly object gate=new object();
        public CollaborationSettings Settings {get;private set;}public string Error {get;private set;}
        public event Action<string,string> Notification;
        public CollaborationHub(string settingsPath){
            path=Path.GetFullPath(settingsPath)+".collaboration.json";Error="";
            try{Settings=File.Exists(path)?new JavaScriptSerializer().Deserialize<CollaborationSettings>(File.ReadAllText(path,Encoding.UTF8)):new CollaborationSettings();
                Guid id;if(Settings==null||Settings.Version!=1||!Guid.TryParse(Settings.ClientId,out id)||Settings.Hosts==null||Settings.Sequence<0||Settings.Hosts.Values.Any(o=>o==null||o.Cursor < -1||o.UnreadMessage<0||o.ClearedThrough<0||o.ClearedRoomId==null||o.Directory==null||o.Name==null||(o.Pending!=null&&(o.Pending.id!=Settings.ClientId||o.Pending.seq<=0||o.Pending.seq>Settings.Sequence))))throw new IOException("协作设置格式不兼容。");
            }catch(Exception e){Settings=new CollaborationSettings();Error="协作设置无法读取，原文件已保留："+e.Message;}
        }
        public CollaborationLink Link(HostTarget target){string key=MonitorScheduler.Key(target);lock(gate){CollaborationLink link;if(!links.TryGetValue(key,out link)){CollaborationOptions options;if(!Settings.Hosts.TryGetValue(key,out options))options=new CollaborationOptions();link=new CollaborationLink(options);links.Add(key,link);}return link;}}
        public CollaborationLink EnabledLink(HostTarget target){var link=Link(target);return Error==""&&link.Options.Enabled?link:null;}
        public void MoveConnection(string oldKey,string newKey,Action saveConnection){
            if(oldKey==newKey){saveConnection();return;}
            lock(gate){
                CollaborationOptions options;bool configured=Settings.Hosts.TryGetValue(oldKey,out options);
                if(configured&&Settings.Hosts.ContainsKey(newKey))throw new IOException("新连接已有独立的协作设置，请先核对主机，避免覆盖。");
                if(configured){Settings.Hosts.Remove(oldKey);Settings.Hosts[newKey]=options;
                    try{Save();}catch{Settings.Hosts.Remove(newKey);Settings.Hosts[oldKey]=options;throw;}}
                try{saveConnection();}catch(Exception e){
                    if(configured){Settings.Hosts.Remove(newKey);Settings.Hosts[oldKey]=options;try{Save();}catch(Exception rollback){throw new IOException(e.Message+"\n恢复协作设置失败："+rollback.Message,e);}}
                    throw;
                }
                CollaborationLink link;if(links.TryGetValue(oldKey,out link)){links.Remove(oldKey);links[newKey]=link;link.Invalidate();}
            }
        }
        internal bool CanAccept(HostTarget target, DateTime now) {
            if (target == null || !target.Enabled || Error != "") return false;
            var link = Link(target);
            if (!link.Options.Enabled || link.Pending() != null) return false;
            DateTime received; long revision;
            var envelope = link.Read(out received, out revision);
            if (envelope == null || envelope.state == null || !String.IsNullOrEmpty(envelope.error)) return false;
            var state = envelope.state;
            double age = Math.Max(0, (now-received).TotalSeconds);
            return age < 15 && state.owner == null && state.queue.Count > 0
                && state.queue[0].id == Settings.ClientId && state.offerAt > 0
                && envelope.now + age < state.offerAt + 300;
        }
        public CollaborationUsage Usage(HostTarget target,DateTime now,bool connected=true){
            var link=Link(target);if(!link.Options.Enabled)return new CollaborationUsage();
            bool fresh;var state=link.ReadState(now,out fresh);fresh=fresh&&connected&&target.Enabled&&Error=="";
            if(state==null)return new CollaborationUsage{Primary="协作未同步"};
            var next=state.queue.FirstOrDefault();
            if(state.owner!=null)return new CollaborationUsage{Primary=Participant(state.owner),Suffix="正在使用",Next=next==null?"":Participant(next),Active=fresh,Stale=!fresh};
            if(next!=null)return new CollaborationUsage{Prefix="待",Primary=Participant(next),Suffix="确认开始",Stale=!fresh};
            return new CollaborationUsage{Primary="无人登记使用",Stale=!fresh};
        }
        string Participant(Ticket ticket){return ticket.id==Settings.ClientId?"你":ticket.name;}
        void Save(){
            if(Error!="")throw new IOException(Error);
            Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(Settings),new UTF8Encoding(false));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public static void ValidateConnection(string name,string directory){
            name=(name??"").Trim();directory=(directory??"").Trim();
            if(name.Length==0||name.Length>24||name.Any(Char.IsControl))throw new ArgumentException("请填写 1 到 24 字的协作昵称。");
            if(directory.Length==0)return; // Empty means the one shared default on the remote host, never a per-user fallback.
            if(directory.Length>512||directory.Any(Char.IsControl))throw new ArgumentException("协作目录过长或包含控制字符。");
            if(!(directory.StartsWith("/")||(directory.Length>2&&Char.IsLetter(directory[0])&&directory[1]==':'&&(directory[2]=='\\'||directory[2]=='/'))))throw new ArgumentException("目录必须为主机本地绝对路径，不能使用 ~、相对路径或网络共享。");
        }
        public void Configure(HostTarget target,string name,string directory,bool enabled,bool notify){
            name=(name??"").Trim();directory=(directory??"").Trim();
            if(enabled)ValidateConnection(name,directory);
            var link=Link(target);var old=link.Options;
            if(old.Pending!=null&&directory!=old.Directory)throw new InvalidOperationException("有尚未确认的操作，暂不能更换协作目录。");
            var next=new CollaborationOptions{Name=name,Directory=directory,Enabled=enabled,Notify=notify,RoomId=directory==old.Directory?old.RoomId:"",Cursor=directory==old.Directory?old.Cursor:-1,Pending=old.Pending,ClearedRoomId=directory==old.Directory?old.ClearedRoomId:"",ClearedThrough=directory==old.Directory?old.ClearedThrough:0};
            if(directory==old.Directory)next.UnreadMessage=old.UnreadMessage;
            lock(gate){string key=MonitorScheduler.Key(target);bool existed=Settings.Hosts.ContainsKey(key);Settings.Hosts[key]=next;string previousName=Settings.DefaultName;
                if(name.Length>0)Settings.DefaultName=name;
                try{Save();link.Replace(next);}catch{Settings.DefaultName=previousName;if(existed)Settings.Hosts[key]=old;else Settings.Hosts.Remove(key);throw;}}
        }
        internal void MarkRead(CollaborationLink link,string roomId,long through){
            var options=link.Options;
            if(options.RoomId!=roomId||options.UnreadMessage==0||options.UnreadMessage>through)return;
            options.UnreadMessage=0;
            try{Save();}catch(Exception ex){link.Feedback="已读状态未能保存到本机："+ex.Message;link.FeedbackKind="error";}
        }
        public void ClearMessages(HostTarget target,RoomState displayed){
            if(displayed==null||String.IsNullOrEmpty(displayed.roomId))throw new InvalidOperationException("还没有可清理的留言记录。");
            SetMessageView(target,displayed.roomId,displayed.eventSeq);
        }
        public void RestoreMessages(HostTarget target){SetMessageView(target,"",0);}
        void SetMessageView(HostTarget target,string roomId,long through){
            lock(gate){var options=Link(target).Options;string beforeRoom=options.ClearedRoomId;long before=options.ClearedThrough,unread=options.UnreadMessage;
                options.ClearedRoomId=roomId;options.ClearedThrough=through;
                if(roomId==options.RoomId&&through>=unread)options.UnreadMessage=0;
                try{Save();}catch(Exception ex){options.ClearedRoomId=beforeRoom;options.ClearedThrough=before;options.UnreadMessage=unread;throw new IOException("无法保存留言显示设置，请检查本机设置文件的写入权限。",ex);}
            }
        }
        public Command Submit(HostTarget target,string op,string text="",int minutes=60,string to=""){
            var link=EnabledLink(target);if(link==null)throw new InvalidOperationException("请先为此主机启用协作。");
            DateTime at;long rev;var e=link.Read(out at,out rev);
            if(!target.Enabled||e==null||e.state==null||e.error!=""||(DateTime.UtcNow-at).TotalSeconds>15)throw new InvalidOperationException("协作尚未连接，请等待状态同步后再操作。");
            if(link.Pending()!=null)throw new InvalidOperationException("上一项操作尚未确认，重连后会自动核对，请勿重复提交。");
            text=(text??"").Replace("\r\n","\n").Replace('\r','\n').Trim();if(text.Length>500||text.Any(c=>Char.IsControl(c)&&c!='\n'))throw new ArgumentException("留言最多 500 字，不能包含控制字符。");
            var command=new Command{id=Settings.ClientId,name=link.Options.Name,op=op,text=text,to=to??"",minutes=minutes,roomId=e.state.roomId,seq=checked(Settings.Sequence+1)};
            // The sender sees pending only after the sidecar has been saved successfully.
            long before=Settings.Sequence;Settings.Sequence=command.seq;link.Options.Pending=command;
            try{Save();}catch{Settings.Sequence=before;link.ClearPending();throw;}
            link.SetPending(command);
            link.Feedback="已提交，等待主机确认…";link.FeedbackKind="info";return command;
        }
        public object Handshake(CollaborationLink link,int interval,string collector,string bridge,string store){return Fields.Object("interval",interval,"collector",collector,"bridge",bridge,"store",store,"directory",link.Options.Directory,"identity",Fields.Object("id",Settings.ClientId,"name",link.Options.Name));}
        // Called even when the main window is hidden. No resource table or chart rendering here.
        public void Tick(IEnumerable<HostTarget> targets){
            foreach(var target in targets){var link=EnabledLink(target);if(link==null)continue;bool changed=false;var reply=link.TakeAck();
                if(reply!=null&&link.Options.Pending!=null&&reply.seq==link.Options.Pending.seq){bool message=link.Options.Pending.op=="message";link.ClearPending();link.LastReply=reply;link.Feedback=reply.ok?(message?"":"操作已确认。"):reply.error;link.FeedbackKind=reply.ok?"success":"error";changed=true;}
                if(link.ConfirmationTimedOut(DateTime.UtcNow)){link.Feedback="等待主机确认超时，仍在核对结果。可在资源页重新连接，无需重复发送。";link.FeedbackKind="error";}
                DateTime at;long revision;var e=link.Read(out at,out revision);
                if(e!=null&&e.state!=null&&String.IsNullOrEmpty(e.error)){var s=e.state;var options=link.Options;
                    if(options.RoomId!=s.roomId||options.Cursor<0){options.RoomId=s.roomId;options.Cursor=s.eventSeq;options.UnreadMessage=0;changed=true;}
                    else if(s.eventSeq>options.Cursor){
                        var incoming=s.events.Where(x=>x.id>options.Cursor&&x.author!=Settings.ClientId).ToArray();
                        foreach(var item in incoming)if(item.kind=="message")options.UnreadMessage=Math.Max(options.UnreadMessage,item.id);
                        var notices=incoming.Where(x=>(x.to==""||x.to==Settings.ClientId)&&(x.kind=="message"||x.kind=="offer"||x.kind=="request"||x.kind=="expired")).ToArray();
                        options.Cursor=s.eventSeq;changed=true;
                        if(options.Notify&&notices.Length>0&&Notification!=null){var last=notices.Last();Notification(target.Name,last.kind=="offer"?last.text:last.name+"："+(last.text==""?"有新的使用申请。":last.text));}
                    }
                }
                if(changed)try{Save();}catch(Exception ex){link.Feedback="协作状态已收到，但本地保存失败："+ex.Message;link.FeedbackKind="error";}
            }
        }
    }
}
