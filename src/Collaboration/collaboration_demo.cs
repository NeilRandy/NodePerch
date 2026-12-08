using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using NodePerchCollaboration;

namespace NodePerchApp {
    // Real shared-room transactions with synthetic performance frames; never starts ssh.exe.
    public sealed class CollaborationDemoTransport : IResourceTransport,ICollaborationTransport {
        CollaborationHub hub;public void Attach(CollaborationHub value){hub=value;}
        public void Run(HostTarget target,int interval,ConnectionControl control,Action<object> frame,Action<string,string> status,string knownPlatform){
            control.Platform="demo";control.Phase="sampling";var json=new JavaScriptSerializer();DateTime sample=DateTime.MinValue,poll=DateTime.MinValue;long sent=0;int number=0;
            while(!control.Stop){
                if(control.Reconnect){control.Reconnect=false;sample=poll=DateTime.MinValue;sent=0;}
                var link=hub.EnabledLink(target);DateTime now=DateTime.UtcNow;
                if(link!=null){var pending=link.Pending();if(pending!=null&&pending.seq!=sent){link.Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(link.Options.Directory,pending,RoomStore.Now()))));sent=pending.seq;}
                    if((now-poll).TotalSeconds>=5){link.Publish(json.DeserializeObject(json.Serialize(RoomStore.Apply(link.Options.Directory,new Command{id=hub.Settings.ClientId,name=link.Options.Name,op="poll"},RoomStore.Now()))));poll=now;}}
                if((now-sample).TotalSeconds>=control.SampleInterval){sample=now;number++;
                    frame(Fields.Object("updated",DateTimeOffset.UtcNow.ToString("o"),"host","本地协作演示（虚构数据）","cpu",25+15*Math.Sin(number/4.0),
                        "memory",Fields.Object("available",28.5,"total",64,"swap_used",0,"swap_total",8),"gpus",new[]{Fields.Object("index",0,"name","演示 GPU","util",50+30*Math.Sin(number/6.0),"free",16384,"total",24576,"temperature",42,"power",75,"jobs",new object[0])},
                        "processes",new object[0],"disks",new object[0],"network",Fields.Object("interface","演示","rx_bps",0,"tx_bps",0)));
                    status("live","");
                }Thread.Sleep(100);
            }
        }
    }
    public static class CollaborationDemo {
        public static int Run(string root,string user){
            user=(user??"").Trim();if(user.Length==0||user.Length>24||user.Any(Char.IsControl))throw new ArgumentException("演示昵称须为 1 到 24 字。");
            string key;using(var hash=SHA256.Create())key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(user))).Replace("-","").Substring(0,20);
            string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NodePerchDemo"),room=Path.Combine(home,"room"),settings=Path.Combine(home,key,"settings.json"),title="NodePerch · 本地演示 · "+user;
            using(var mutex=new Mutex(false,"Local\\NodePerchDemo_"+key)){
                bool owns;try{owns=mutex.WaitOne(0);}catch(AbandonedMutexException){owns=true;}
                if(!owns){MonitorSshJob.FocusWindow(title);return 0;}
                try{
                    Directory.CreateDirectory(room);
                    if(!File.Exists(Path.Combine(room,"nodeperch-room.json")))try{RoomStore.Initialize(room);}catch(IOException){if(!File.Exists(Path.Combine(room,"nodeperch-room.json")))throw;}
                    if(!File.Exists(settings))HostSettings.Save(new DashboardSettings{Targets=new[]{new HostTarget{Id="ssh:nodeperch-demo",Kind="ssh",Alias="nodeperch-demo",Name="共享演示主机",Enabled=true}}},settings);
                    using(var app=new DashboardController(root,settings,5,null,new CollaborationDemoTransport(),"Local\\NodePerchDemoHost_"+key+"_")){
                        var target=app.Targets.FirstOrDefault();if(target!=null){var options=app.Collaboration.Link(target).Options;app.Collaboration.Configure(target,user,room,true,options.Notify);app.Select(target);}
                        app.Window.Title=title;Ui.Find<Button>(app.Window,"AddTargetButton").IsEnabled=false;app.Run();
                    }return 0;
                }finally{mutex.ReleaseMutex();}
            }
        }
    }
}
