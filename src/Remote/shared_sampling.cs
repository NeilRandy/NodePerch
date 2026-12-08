using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace NodePerchSampling {
    public sealed class Subscriber {public string id;public int interval;public double seen;}
    public sealed class SubscriptionState {public int schema=1;public List<Subscriber> clients=new List<Subscriber>();}
    public sealed class Point {public long seq;public double at;public double? cpu;public Dictionary<string,double?> gpus=new Dictionary<string,double?>();}
    public sealed class Samples {public int schema=1;public string id=Guid.NewGuid().ToString();public long seq;public double at;public int interval;public Dictionary<string,object> frame;public List<Point> history=new List<Point>();}
    public sealed class IntervalPolicy {
        public int Current {get;private set;}int pending;double since;
        public IntervalPolicy(int initial){Current=initial;}
        public int Update(int wanted,double now){
            if(wanted<=Current){Current=wanted;pending=0;}else if(pending!=wanted){pending=wanted;since=now;}else if(now-since>=10){Current=wanted;pending=0;}
            return Current;
        }
    }
    public static class Store {
        public static string DefaultDirectory {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NodePerch","Sampling");}}
        public static double Now(){return (DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds;}
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=16777216};}
        static void Check(string path){if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("公共采集文件不能是符号链接。");}
        static void DirectoryCheck(string path){
            if(!Path.IsPathRooted(path)||path.StartsWith(@"\\"))throw new IOException("公共采集目录必须是本地绝对路径。");
            for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("公共采集目录不能是目录联接或符号链接。");
        }
        public static void Prepare(string directory){DirectoryCheck(directory);Directory.CreateDirectory(directory);DirectoryCheck(directory);using(Gate(directory)){
            string file=Path.Combine(directory,"subscribers.json");if(!File.Exists(file))Save(file,new SubscriptionState());else Subscriptions(file);
            string samples=Path.Combine(directory,"samples.json");if(File.Exists(samples))ReadSamples(samples);
        }}
        static FileStream OpenLock(string path){Check(path);return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        static FileStream Gate(string directory){for(int i=0;;i++){try{return OpenLock(Path.Combine(directory,"state.lock"));}catch(IOException){if(i>=39)throw new IOException("公共采集目录忙或无访问权限，请检查共享读写权限。");Thread.Sleep(25);}}}
        public static FileStream TryLeader(string directory){try{return OpenLock(Path.Combine(directory,"leader.lock"));}catch(IOException){return null;}}
        static T Read<T>(string file){Check(file);if(new FileInfo(file).Length>16777216)throw new IOException("公共采集缓存过大。");return Json().Deserialize<T>(File.ReadAllText(file,Encoding.UTF8));}
        static SubscriptionState Subscriptions(string file){var s=Read<SubscriptionState>(file);if(s==null||s.schema!=1||s.clients==null||s.clients.Count>256||s.clients.Any(c=>c==null||!new[]{2,5,10}.Contains(c.interval)))throw new IOException("公共采集订阅格式不兼容，原文件已保留。");return s;}
        static Samples ReadSamples(string file){var s=Read<Samples>(file);Guid id;if(s==null||s.schema!=1||!Guid.TryParse(s.id,out id)||s.history==null||s.history.Count>602)throw new IOException("公共采集缓存格式不兼容，原文件已保留。");return s;}
        static void Save(string file,object value){Check(file);string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";try{
            byte[] bytes=Encoding.UTF8.GetBytes(Json().Serialize(value));if(bytes.Length>16777216)throw new IOException("公共采集数据超过大小限制。");
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}}
        public static int Heartbeat(string directory,string id,int interval,bool leave=false){
            Guid parsed;if(!Guid.TryParse(id,out parsed)||!new[]{2,5,10}.Contains(interval))throw new ArgumentException("采样间隔须为 2、5 或 10 秒。");
            using(Gate(directory)){string file=Path.Combine(directory,"subscribers.json");var s=Subscriptions(file);double now=Now();s.clients.RemoveAll(c=>now-c.seen>15||c.id==id);
                if(!leave){if(s.clients.Count>=256)throw new IOException("公共采集订阅数量已满。");s.clients.Add(new Subscriber{id=id,interval=interval,seen=now});}
                Save(file,s);return s.clients.Count==0?10:s.clients.Min(c=>c.interval);
            }
        }
        public static int Desired(string directory){using(Gate(directory)){double now=Now();var active=Subscriptions(Path.Combine(directory,"subscribers.json")).clients.Where(c=>now-c.seen<=15).ToArray();return active.Length==0?10:active.Min(c=>c.interval);}}
        static double? Number(object value){if(value==null)return null;double d=Convert.ToDouble(value,System.Globalization.CultureInfo.InvariantCulture);return Double.IsNaN(d)||Double.IsInfinity(d)?(double?)null:d;}
        public static void Publish(string directory,string json,int interval){
            var frame=Json().Deserialize<Dictionary<string,object>>(json);if(frame==null||!frame.ContainsKey("updated"))throw new IOException("采集结果不完整。");
            using(Gate(directory)){string file=Path.Combine(directory,"samples.json");var s=File.Exists(file)?ReadSamples(file):new Samples();double now=Now();
                s.history.RemoveAll(p=>p.at<now-600);
                if(s.history.Count>0&&now-s.at>Math.Max(3,s.interval*2+2))s.history.Add(new Point{seq=++s.seq,at=now-.001});
                var point=new Point{seq=++s.seq,at=now,cpu=frame.ContainsKey("cpu")?Number(frame["cpu"]):null};
                object raw;
                if(frame.TryGetValue("gpus",out raw) && raw is System.Collections.IEnumerable){
                    foreach(var gpu in ((System.Collections.IEnumerable)raw).OfType<Dictionary<string,object>>()){
                        if(!gpu.ContainsKey("index"))continue;
                        double? util=gpu.ContainsKey("util")?Number(gpu["util"]):null;
                        point.gpus[Convert.ToString(gpu["index"])]=util;
                        object device;
                        if(gpu.TryGetValue("device_id",out device) && !String.IsNullOrEmpty(device as string))
                            point.gpus[(string)device]=util;
                    }
                }
                s.history.Add(point);while(s.history.Count>602)s.history.RemoveAt(0);s.at=now;s.interval=interval;s.frame=frame;Save(file,s);
            }
        }
        public static string ReadFrame(string directory,long after,string cacheId=""){using(Gate(directory)){
            string file=Path.Combine(directory,"samples.json");if(!File.Exists(file))return "";var s=ReadSamples(file);double now=Now();
            if(cacheId!=s.id)after=0;
            if(s.frame==null||s.seq<=after||now-s.at>Math.Max(30,s.interval*3))return "";
            var frame=new Dictionary<string,object>(s.frame);frame["shared_id"]=s.id;frame["shared_seq"]=s.seq;frame["shared_now"]=now;frame["shared_at"]=s.at;frame["shared_interval"]=s.interval;
            frame["shared_history"]=s.history.Where(p=>p.seq>after&&p.at>=now-600).ToArray();return Json().Serialize(frame);
        }}
    }
}
