using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NodePerchApp {
    public static class RetryPolicy {
        static readonly Random random = new Random();
        public static double Delay(int failures) {
            int step=Math.Min(4,Math.Max(0,failures-1)); double seconds=Math.Min(60,5*Math.Pow(2,step));
            lock(random)return seconds-(step==0?0:random.NextDouble()*Math.Min(3,seconds*0.1));
        }
    }
    public static class FramePublisher {
        public static void Publish(ResourceHostCache cache,object frame,DateTime at,string platform) {
            cache.ProcessIcons.SetScope(platform+":"+Fields.Text(Fields.Get(frame,"icon_boot_id")));
            string sharedId=Fields.Text(Fields.Get(frame,"shared_id"));
            if(sharedId!=""){
                double serverNow=Fields.Number(Fields.Get(frame,"shared_now"))??0;long sequence=Convert.ToInt64(Fields.Get(frame,"shared_seq"));
                var points=Fields.Items(Fields.Get(frame,"shared_history"));var samples=new List<ResourceHistorySample>();var ids=new List<long>();
                foreach(var p in points){var gpu=new Dictionary<string,double>();var map=Fields.Get(p,"gpus") as System.Collections.IDictionary;if(map!=null)foreach(System.Collections.DictionaryEntry e in map)gpu[Convert.ToString(e.Key)]=Fields.Number(e.Value)??Double.NaN;
                    double age=Math.Max(0,serverNow-(Fields.Number(Fields.Get(p,"at"))??serverNow));samples.Add(new ResourceHistorySample(at.AddSeconds(-age),Fields.Number(Fields.Get(p,"cpu"))??Double.NaN,gpu));ids.Add(Convert.ToInt64(Fields.Get(p,"seq")));}
                cache.PublishShared(frame,sharedId,sequence,ids.ToArray(),samples.ToArray(),at.AddSeconds(-Math.Max(0,serverNow-(Fields.Number(Fields.Get(frame,"shared_at"))??serverNow))),platform);return;
            }
            var gpus=Fields.Items(Fields.Get(frame,"gpus"));
            cache.Publish(frame,at,Fields.Number(Fields.Get(frame,"cpu"))??Double.NaN,
                gpus.Select(Fields.GpuKey).ToArray(),
                gpus.Select(g=>Fields.Number(Fields.Get(g,"util"))??Double.NaN).ToArray(),platform);
        }
    }
    public static class MonitorScheduler {
        public static string Key(object target) {
            if(String.Equals(Fields.Text(Fields.Get(target,"Kind")),"ssh",StringComparison.OrdinalIgnoreCase))return Fields.Text(Fields.Get(target,"Alias")).ToLowerInvariant();
            string text=Fields.Text(Fields.Get(target,"Address"))+"|"+Fields.Text(Fields.Get(target,"User"))+"|"+Fields.Text(Fields.Get(target,"Port"))+"|"+Fields.Text(Fields.Get(target,"IdentityFile"));
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
        }
    }
    // Mutex ownership and collection changes stay on the UI thread; workers publish only to Cache.
    public sealed class MonitorSession : IDisposable {
        public HostTarget Target {get;set;}
        public string Key {get;private set;}
        public ConnectionControl Control {get;private set;}
        public ResourceHostCache Cache {get;private set;}
        public Task Worker {get;private set;}
        Mutex mutex;bool owns,disposed;
        public static MonitorSession Start(HostTarget target,int interval,ResourceHostCache cache,IResourceTransport transport,string mutexName) {
            return Start(target,interval,cache,transport,mutexName,false);
        }
        internal static MonitorSession Start(HostTarget target,int interval,ResourceHostCache cache,IResourceTransport transport,string mutexName,bool confirmNewHost,bool validationOnly=false) {
            var s=new MonitorSession {Target=target,Key=MonitorScheduler.Key(target),Cache=cache,Control=new ConnectionControl{SampleInterval=interval,ConfirmNewHost=confirmNewHost,ValidationOnly=validationOnly,IconCache=cache.ProcessIcons}};
            try {
                if(interval<2||interval>300)throw new ArgumentOutOfRangeException("interval");
                s.mutex=new Mutex(false,mutexName);try{s.owns=s.mutex.WaitOne(0);}catch(AbandonedMutexException){s.owns=true;}
                if(!s.owns)throw new InvalidOperationException("该主机的监控已在其他窗口打开。");
                string platform=cache.Read(false,DateTime.UtcNow).Platform;cache.SetStatus("connecting","");
                // Capture a validated destination, so editing a UI object cannot redirect a running SSH session.
                HostTarget destination=target.Copy();
                s.Worker=Task.Factory.StartNew(delegate {
                    try {transport.Run(destination,interval,s.Control,f=>FramePublisher.Publish(cache,f,DateTime.UtcNow,s.Control.Platform),cache.SetStatus,platform);}
                    catch(Exception e){if(!s.Control.Stop)cache.SetStatus("error",e.Message);}
                },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                return s;
            }catch{s.Dispose();throw;}
        }
        public void RequestStop(){Control.Stop=true;Control.Interrupt();}
        public void Dispose(){
            if(disposed)return;disposed=true;
            try{RequestStop();if(Worker!=null)Worker.Wait(5000);}
            finally{if(mutex!=null){try{if(owns)mutex.ReleaseMutex();}finally{mutex.Dispose();}}}
        }
    }
    public sealed class MonitorCoordinator : IDisposable {
        public readonly Dictionary<string,MonitorSession> Sessions=new Dictionary<string,MonitorSession>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string,ResourceHostCache> Stores=new Dictionary<string,ResourceHostCache>(StringComparer.OrdinalIgnoreCase);
        readonly List<MonitorSession> retiring=new List<MonitorSession>();
        readonly List<MonitorSession> validations=new List<MonitorSession>();
        readonly Dictionary<string,DateTime> attempts=new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,int> failures=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        readonly IResourceTransport transport;readonly string mutexPrefix;bool disposed;
        public MonitorCoordinator(int interval,IResourceTransport transport=null,string mutexPrefix="Local\\SharedHostResources_"){this.transport=transport??new SshTransport();this.mutexPrefix=mutexPrefix;}
        public ResourceHostCache Store(HostTarget target){string key=MonitorScheduler.Key(target);ResourceHostCache cache;if(!Stores.TryGetValue(key,out cache)){cache=new ResourceHostCache();Stores.Add(key,cache);}return cache;}
        public MonitorSession Ensure(HostTarget target){return Ensure(target,false);}
        internal MonitorSession Ensure(HostTarget target,bool confirmNewHost){
            if(disposed)throw new ObjectDisposedException("MonitorCoordinator");string key=MonitorScheduler.Key(target);MonitorSession session;
            if(Sessions.TryGetValue(key,out session))return session;
            if(retiring.Any(s=>s.Key==key))throw new InvalidOperationException("正在结束该主机的采集，请稍后重试。");
            session=MonitorSession.Start(target,target.SampleInterval,Store(target),transport,mutexPrefix+key,confirmNewHost);Sessions.Add(key,session);return session;
        }
        internal MonitorSession ValidateConnection(HostTarget target){
            if(disposed)throw new ObjectDisposedException("MonitorCoordinator");
            // A draft can have the same alias as a running host. Give it a private cache and mutex.
            var session=MonitorSession.Start(target,target.SampleInterval,new ResourceHostCache(),transport,
                mutexPrefix+"Verify_"+Guid.NewGuid().ToString("N"),true,true);
            validations.Add(session);
            return session;
        }
        void Retry(string key,DateTime now){int count;failures.TryGetValue(key,out count);failures[key]=count=Math.Min(30,count+1);attempts[key]=now.AddSeconds(RetryPolicy.Delay(count));}
        public DateTime? RetryAt(HostTarget target){string key=MonitorScheduler.Key(target);MonitorSession s;DateTime at;if(Sessions.TryGetValue(key,out s))return s.Control.RetryAt;return attempts.TryGetValue(key,out at)?at:(DateTime?)null;}
        public void Tick(IEnumerable<HostTarget> targets,DateTime now){
            if(disposed)return;
            for(int i=validations.Count-1;i>=0;i--)if(validations[i].Control.Stop&&validations[i].Worker.IsCompleted){validations[i].Dispose();validations.RemoveAt(i);}
            for(int i=retiring.Count-1;i>=0;i--)if(retiring[i].Worker.IsCompleted){retiring[i].Dispose();retiring.RemoveAt(i);}
            foreach(var pair in Sessions.ToArray()){
                var s=pair.Value;if(s.Worker.IsCompleted){if(s.Cache.Read(false,now).Status!="error")s.Cache.SetStatus("error","采集已停止，正在重新连接。");Retry(pair.Key,now);s.Dispose();Sessions.Remove(pair.Key);}
                else if(s.Cache.Read(false,now).Status=="live"){attempts.Remove(pair.Key);failures.Remove(pair.Key);}
            }
            foreach(var target in targets){
                string key=MonitorScheduler.Key(target);DateTime at;
                if(!target.Enabled||Sessions.ContainsKey(key)||retiring.Any(s=>s.Key==key)||(attempts.TryGetValue(key,out at)&&at>now))continue;
                try{Ensure(target);}catch(Exception e){Store(target).SetStatus("error",e.Message);Retry(key,now);}break;
            }
        }
        public void Stop(string key){MonitorSession s;if(!Sessions.TryGetValue(key,out s))return;s.RequestStop();Sessions.Remove(key);retiring.Add(s);}
        public void SetInterval(HostTarget target){MonitorSession s;if(Sessions.TryGetValue(MonitorScheduler.Key(target),out s))s.Control.SampleInterval=target.SampleInterval;}
        public void Forget(string key){attempts.Remove(key);failures.Remove(key);ResourceHostCache cache;if(Stores.TryGetValue(key,out cache))cache.ProcessIcons.Clear();Stores.Remove(key);}
        public void Reconnect(HostTarget target){if(target==null||!target.Enabled)return;string key=MonitorScheduler.Key(target);attempts.Remove(key);failures.Remove(key);MonitorSession s;if(Sessions.TryGetValue(key,out s)){s.Control.Reconnect=true;s.Control.RetryAt=null;s.Control.FailureCount=0;s.Control.Interrupt();s.Cache.SetStatus("connecting","");}}
        public void Dispose(){if(disposed)return;disposed=true;var all=Sessions.Values.Concat(retiring).Concat(validations).ToArray();foreach(var s in all)s.RequestStop();try{foreach(var s in all)s.Dispose();}finally{Sessions.Clear();retiring.Clear();validations.Clear();}}
    }
}
