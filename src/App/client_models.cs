using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace NodePerchApp {
    public sealed class SshOverrides {
        public string Address {get;set;} public string User {get;set;} public int? Port {get;set;} public string IdentityFile {get;set;}
        [System.Web.Script.Serialization.ScriptIgnore] public bool Any {get{return Address!=null||User!=null||Port.HasValue||IdentityFile!=null;}}
        public SshOverrides Copy(){return new SshOverrides{Address=Address,User=User,Port=Port,IdentityFile=IdentityFile};}
    }
    public sealed class HostStatus : INotifyPropertyChanged {
        string text="等待连接",color=null,tip="";
        public string State {get{return lastState??"等待连接";}}
        public string Text {get{return text;}set{if(text!=value){text=value;Changed("Text");}}}
        public string Color {get{return color;}set{if(color!=value){color=value;Changed("Color");}}}
        public string Tip {get{return tip;}set{if(tip!=value){tip=value;Changed("Tip");}}}
        string lastName,lastState,lastMessage;
        DateTime lastReceived;
        int lastRetry=-1;
        internal void Refresh(string name,string state,string message,DateTime received,int retrySeconds) {
            if(lastState!=state||lastRetry!=retrySeconds)
                Text=retrySeconds<0?state:state+" · "+retrySeconds+" 秒后重试";
            if(lastState!=state||lastRetry!=retrySeconds||lastName!=name||lastMessage!=message||lastReceived!=received) {
                Tip=name+" · "+Text+(received!=DateTime.MinValue?"\n最近采样："+received.ToLocalTime().ToString("HH:mm:ss"):"")+
                    (!String.IsNullOrEmpty(message)?"\n"+message:"");
                bool stateChanged=lastState!=state;
                lastName=name;lastState=state;lastRetry=retrySeconds;lastMessage=message;lastReceived=received;
                if(stateChanged)Changed("State");
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name){var handler=PropertyChanged;if(handler!=null)handler(this,new PropertyChangedEventArgs(name));}
    }
    public sealed class HostTarget : INotifyPropertyChanged {
        string name="", sidebarName="", sidebarIcon=""; bool enabled=true;
        public string Id {get;set;} public string Kind {get;set;} public string Alias {get;set;}
        public string Address {get;set;} public string User {get;set;} public int Port {get;set;}
        public string IdentityFile {get;set;} public string Source {get;set;}
        public SshOverrides Overrides {get;set;}
        public const int DefaultSampleInterval = 2;
        public int SampleInterval {get;set;}
        public string Name {get{return name;}set{name=value??"";Changed("Name");Changed("ShortName");Changed("Description");}}
        public bool Enabled {get{return enabled;}set{enabled=value;Changed("Enabled");Changed("Description");}}
        public string SidebarName {get{return sidebarName;}set{sidebarName=(value??"").Trim();Changed("SidebarName");Changed("ShortName");}}
        public string SidebarIcon {get{return sidebarIcon;}set{sidebarIcon=value??"";Changed("SidebarIcon");}}
        public string ShortName {
            get {
                if (SidebarName.Length!=0) return SidebarName;
                string caption=Name.Trim();
                if (caption.Length>2 && caption.EndsWith("主机",StringComparison.Ordinal)) caption=caption.Substring(0,caption.Length-2).TrimEnd();
                return caption;
            }
        }
        public string Description {get{return (Enabled?"":"已暂停 · ")+(Kind=="ssh"?(Name==Alias?"SSH 配置":"SSH · "+Alias):Address);}}
        public HostStatus Status {get;private set;}
        public HostTarget(){Id=Kind=Alias=Address=User=IdentityFile=Source="";Port=22;SampleInterval=DefaultSampleInterval;Status=new HostStatus();}
        public HostTarget Copy(){return new HostTarget {Id=Id,Name=Name,SidebarName=SidebarName,SidebarIcon=SidebarIcon,Kind=Kind,Alias=Alias,Address=Address,User=User,Port=Port,IdentityFile=IdentityFile,Source=Source,Enabled=Enabled,Overrides=Overrides==null?null:Overrides.Copy(),SampleInterval=SampleInterval};}
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name){var handler=PropertyChanged;if(handler!=null)handler(this,new PropertyChangedEventArgs(name));}
    }
    public sealed class DashboardSettings {
        public int Version {get;set;} public string Theme {get;set;} public bool Collapsed {get;set;}
        public HostTarget[] Targets {get;set;} public string LastTargetId {get;set;}
        public DashboardSettings(){Version=1;Theme="dark";Targets=new HostTarget[0];LastTargetId="";}
    }
    public sealed class HostHistory {
        public ResourceHostCache Store {get;private set;}
        public string GpuId="",GpuSort="Name ASC, PID ASC",CpuSort="Name ASC, PID ASC";
        public string PreferredGpuId="";
        public int GpuFilter,CpuFilter;
        public readonly HashSet<string> ExpandedCpu=new HashSet<string>(), ExpandedGpu=new HashSet<string>();
        public Dictionary<string,DateTime> CpuActivity=new Dictionary<string,DateTime>();
        public HostHistory(ResourceHostCache store){Store=store;}
    }
}
