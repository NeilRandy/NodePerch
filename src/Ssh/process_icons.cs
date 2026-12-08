using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace NodePerchApp {
    // Owned by the monitored host, independent of the detail page and SSH connection.
    internal sealed class ProcessIconCache {
        sealed class Entry {
            internal BitmapSource Icon;
            internal string Key;
            internal DateTime Until;
        }
        readonly object gate=new object();
        readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>();
        readonly Dictionary<string,BitmapSource> images=new Dictionary<string,BitmapSource>();
        string scope;
        int generation;
        internal int Generation {get{lock(gate)return generation;}}
        internal bool HasResults {get{lock(gate)return entries.Count!=0;}}

        internal BitmapSource Image(string key) {
            BitmapSource image;
            lock(gate)return images.TryGetValue(key,out image)?image:null;
        }

        internal string[] ImageKeys() {
            lock(gate)return images.Keys.Where(ProcessIconDisk.IsKey).Take(192).ToArray();
        }

        internal void Clear() {
            lock(gate){entries.Clear();images.Clear();scope=null;generation++;}
        }

        internal void SetScope(string value) {
            lock(gate) {
                if(scope==value)return;
                if(scope!=null){entries.Clear();images.Clear();generation++;}
                scope=value;
            }
        }

        internal BitmapSource Get(string id,DateTime now) {
            Entry entry;
            lock(gate)return id!=null&&entries.TryGetValue(id,out entry)&&entry.Until>now?EntryImage(entry):null;
        }

        BitmapSource EntryImage(Entry entry) {
            BitmapSource icon;
            return entry.Key==null?entry.Icon:images.TryGetValue(entry.Key,out icon)?icon:null;
        }

        internal bool NeedsRequest(string id,DateTime now,bool reloadEvicted=false) {
            Entry entry;
            lock(gate)return !entries.TryGetValue(id,out entry)||entry.Until<=now||
                (reloadEvicted&&entry.Key!=null&&!images.ContainsKey(entry.Key));
        }

        internal void Store(string id,BitmapSource icon,DateTime now,int expected) {
            lock(gate) {
                if(generation!=expected)return;
                StoreEntry(id,null,icon,now,icon==null?1:30);
            }
        }

        internal void StoreBatch(Dictionary<string,string> icons,Dictionary<string,BitmapSource> decoded,DateTime now,int expected) {
            lock(gate) {
                if(generation!=expected)return;
                foreach(var asset in decoded) {
                    if(!images.ContainsKey(asset.Key)&&images.Count>=512)images.Remove(images.Keys.First());
                    images[asset.Key]=asset.Value;
                }
                foreach(var icon in icons)StoreEntry(icon.Key,icon.Value,null,now,icon.Value==null?10:30);
            }
        }

        internal void Prune(HashSet<string> live) {
            lock(gate) {
                foreach(var id in entries.Keys.Where(id=>!live.Contains(id)).ToArray())entries.Remove(id);
            }
        }

        void StoreEntry(string id,string key,BitmapSource icon,DateTime now,int minutes) {
            Entry current;
            if(key==null&&icon==null&&entries.TryGetValue(id,out current)&&EntryImage(current)!=null&&current.Until>now)return;
            entries[id]=new Entry{Key=key,Icon=icon,Until=now.AddMinutes(minutes)};
        }
    }

    // Queues belong to one SSH connection. Verified resources belong to the monitored host.
    internal sealed class ProcessIconRequests {
        const int BatchSize=8, BackgroundSize=24, MaxPngBytes=8192;
        readonly object gate=new object();
        readonly ProcessIconCache cache;
        readonly SemaphoreSlim senderWake=new SemaphoreSlim(0,1);
        readonly ProcessIconDisk disk;
        readonly string hostKey;
        readonly Dictionary<string,string> repair=new Dictionary<string,string>();
        static readonly string[] empty=new string[0];
        string[] visible=empty, background=empty,pending;
        HashSet<string> forceSent=new HashSet<string>();
        bool receiving,prefetchEnabled,detailEnabled,warmSent,knownSent;
        object recentFrame,queuedFrame;
        Task<string[]> known;
        DateTime knownUntil,nextBackgroundCheck;
        int prefetchGeneration=-1,backgroundIndex;
        long sequence;
        int pendingGeneration;
        DateTime expires,retryAt;
        internal event Action<ProcessIconRequests> BatchReady;

        internal ProcessIconRequests(ProcessIconCache cache,ProcessIconDisk disk,string hostKey) {
            this.cache=cache;this.disk=disk;this.hostKey=hostKey;
        }

        internal static string Identity(object process) {
            long pid,started;
            return Int64.TryParse(Fields.Text(Fields.Get(process,"pid")),out pid)&&pid>0&&pid<=Int32.MaxValue&&
                Int64.TryParse(Fields.Text(Fields.Get(process,"start_ticks")),out started)&&started>0?
                pid.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+started.ToString(System.Globalization.CultureInfo.InvariantCulture):null;
        }

        internal void ObserveSample(object frame){Volatile.Write(ref recentFrame,frame);WakeSender();}

        internal void WaitForWork(CancellationToken token){senderWake.Wait(100,token);}

        void WakeSender() {
            if(senderWake.CurrentCount!=0)return;
            try{senderWake.Release();}catch(SemaphoreFullException){}
        }

        void LoadKnown() {
            if(known!=null||disk==null)return;
            knownUntil=DateTime.UtcNow.AddMilliseconds(180);
            known=Task.Run(()=>disk.Known(hostKey));
            known.ContinueWith(_=>WakeSender(),TaskScheduler.Default);
        }

        internal void SetPrefetch(bool enabled) {
            lock(gate) {
                if(prefetchEnabled==enabled)return;
                prefetchEnabled=enabled;
                if(enabled)LoadKnown();
            }
            WakeSender();
        }

        internal void SetDetail(bool enabled) {
            lock(gate) {
                if(detailEnabled==enabled)return;
                detailEnabled=enabled;
                if(enabled)LoadKnown();
            }
            WakeSender();
        }

        static IEnumerable<object> GpuJobs(object frame) {
            return Fields.Items(Fields.Get(frame,"gpus")).SelectMany(device=>Fields.Items(Fields.Get(device,"jobs")));
        }

        static string[] PrefetchCandidates(object frame) {
            var cpu=Fields.Items(Fields.Get(frame,"top"));
            if(cpu.Length==0)cpu=Fields.Items(Fields.Get(frame,"processes"))
                .OrderByDescending(process=>Fields.Number(Fields.Get(process,"cpu"))).Take(20).ToArray();
            var gpu=GpuJobs(frame)
                .OrderByDescending(process=>Fields.Number(Fields.Get(process,"memory"))).Take(4);
            // Prefer distinct apps for coverage. Names only rank candidates; they never establish icon identity.
            return gpu.Concat(cpu).Where(process=>Identity(process)!=null)
                .GroupBy(process=>Fields.Text(Fields.Get(process,"name")),StringComparer.OrdinalIgnoreCase)
                .Select(group=>Identity(group.First())).Distinct().Take(BatchSize).ToArray();
        }

        internal void SetVisible(IEnumerable<string> ids) {
            var next=ids.Where(id=>!String.IsNullOrEmpty(id)).Distinct().Take(32).ToArray();
            lock(gate) {
                if(visible.SequenceEqual(next))return;
                visible=next;
            }
            WakeSender();
        }

        internal object Take(DateTime now) {
            lock(gate) {
                if(pending!=null) {
                    if(now<expires)return null;
                    foreach(var id in pending)cache.Store(id,null,now,pendingGeneration);
                    pending=null;
                    retryAt=now.AddMilliseconds(500);
                }
                if(now<retryAt||(!detailEnabled&&!prefetchEnabled))return null;
                var frame=Volatile.Read(ref recentFrame);
                if(frame==null) {
                    if(warmSent||cache.HasResults)return null;
                    warmSent=true;
                    return Request(empty,empty,empty,now);
                }
                if(!knownSent&&known!=null&&!known.IsCompleted&&now<knownUntil)return null;
                if(detailEnabled&&!ReferenceEquals(frame,queuedFrame)) {
                    background=Fields.Items(Fields.Get(frame,"top")).Concat(GpuJobs(frame))
                        .Concat(Fields.Items(Fields.Get(frame,"processes"))).Select(Identity)
                        .Where(id=>id!=null).Distinct().ToArray();
                    var live=new HashSet<string>(background);
                    cache.Prune(live);
                    foreach(var id in repair.Keys.Where(id=>!live.Contains(id)).ToArray())repair.Remove(id);
                    backgroundIndex=0;
                    nextBackgroundCheck=DateTime.MinValue;
                    queuedFrame=frame;
                }
                var wanted=visible.Where(id=>cache.NeedsRequest(id,now,true)).Concat(repair.Keys)
                    .Distinct().Take(BatchSize).ToArray();
                if(wanted.Length==0&&detailEnabled&&now>=nextBackgroundCheck) {
                    int limit=knownSent?BackgroundSize:BatchSize;
                    var batch=new List<string>(limit);
                    while(backgroundIndex<background.Length&&batch.Count<limit) {
                        var id=background[backgroundIndex++];
                        if(cache.NeedsRequest(id,now))batch.Add(id);
                    }
                    wanted=batch.ToArray();
                    if(backgroundIndex==background.Length) {
                        nextBackgroundCheck=now.AddSeconds(2);
                        backgroundIndex=0;
                    }
                }
                if(wanted.Length==0&&prefetchEnabled) {
                    int generation=cache.Generation;
                    if(frame!=null&&prefetchGeneration!=generation) {
                        var candidates=PrefetchCandidates(frame);
                        if(candidates.Length!=0) {
                            prefetchGeneration=generation;
                            wanted=candidates.Where(id=>cache.NeedsRequest(id,now)).ToArray();
                        }
                    }
                }
                if(wanted.Length==0)return null;
                var onDisk=known!=null&&known.Status==TaskStatus.RanToCompletion?known.Result:empty;
                var available=knownSent?empty:cache.ImageKeys().Concat(onDisk).Distinct().Take(192).ToArray();
                knownSent=true;warmSent=true;
                var force=wanted.Where(repair.ContainsKey).Select(id=>repair[id]).Distinct().ToArray();
                foreach(var id in wanted)repair.Remove(id);
                return Request(wanted,available,force,now);
            }
        }

        object Request(string[] ids,string[] available,string[] force,DateTime now) {
            pending=ids;
            forceSent=new HashSet<string>(force);
            pendingGeneration=cache.Generation;
            receiving=false;
            expires=now.AddSeconds(4);
            return Fields.Object("type","process_icons","seq",++sequence,"ids",ids,"known",available,"force",force);
        }

        internal void Receive(object response) {
            long seq;
            if(!Int64.TryParse(Fields.Text(Fields.Get(response,"seq")),out seq))return;
            lock(gate) {
                if(pending==null||receiving||seq!=sequence||DateTime.UtcNow>=expires)return;
                receiving=true;
            }
            ThreadPool.QueueUserWorkItem(_=>Complete(seq,response));
        }

        void Complete(long seq,object response) {
            string[] expected;
            int generation;
            lock(gate){if(pending==null||seq!=sequence)return;expected=pending;generation=pendingGeneration;}
            var decoded=new Dictionary<string,BitmapSource>();
            var newPngs=new Dictionary<string,byte[]>();
            var results=new Dictionary<string,string>();
            var missing=new Dictionary<string,string>();
            var items=Fields.Items(Fields.Get(response,"items")).Take(expected.Length)
                .Where(item=>expected.Contains(Fields.Text(Fields.Get(item,"id"))))
                .GroupBy(item=>Fields.Text(Fields.Get(item,"id"))).ToDictionary(group=>group.Key,group=>group.First());
            var payloads=items.Values.Where(item=>Fields.Text(Fields.Get(item,"png")).Length!=0)
                .GroupBy(item=>Fields.Text(Fields.Get(item,"key"))).ToDictionary(group=>group.Key,group=>Fields.Text(Fields.Get(group.First(),"png")));
            bool changed=false;
            foreach(var id in expected) {
                object item;items.TryGetValue(id,out item);
                string key=Fields.Text(Fields.Get(item,"key"));
                BitmapSource image=null;
                if(key.Length>0&&key.Length<=33) {
                    if(!decoded.TryGetValue(key,out image)) {
                        image=cache.Image(key);
                        if(image==null) {
                            string text;
                            bool hasPng=payloads.TryGetValue(key,out text);
                            byte[] bytes=hasPng?Base64Png(text):disk==null?null:disk.Read(hostKey,key);
                            image=Decode(bytes);
                            if(image!=null&&hasPng)newPngs[key]=bytes;
                        }
                        decoded[key]=image;
                    }
                    if(image==null&&!payloads.ContainsKey(key)) {
                        missing[id]=key;
                        continue;
                    }
                }
                results[id]=image==null?null:key;
                changed|=image!=null;
            }
            lock(gate) {
                DateTime now=DateTime.UtcNow;
                if(pending==null||seq!=sequence||now>=expires)return;
                if(cache.Generation==generation) {
                    foreach(var hit in missing) {
                        if(forceSent.Contains(hit.Value))results[hit.Key]=null;
                        else repair[hit.Key]=hit.Value;
                    }
                    cache.StoreBatch(results,decoded.Where(pair=>pair.Value!=null)
                        .ToDictionary(pair=>pair.Key,pair=>pair.Value),now,generation);
                }else{
                    changed=false;newPngs.Clear();repair.Clear();
                }
                pending=null;
            }
            var ready=BatchReady;
            if(changed&&ready!=null)ready(this);
            WakeSender();
            if(disk!=null)foreach(var png in newPngs)disk.Write(hostKey,png.Key,png.Value);
        }

        static byte[] Base64Png(string text) {
            if(text.Length>((MaxPngBytes+2)/3)*4)return null;
            try{return Convert.FromBase64String(text);}catch(FormatException){return null;}
        }

        static BitmapSource Decode(byte[] bytes) {
            try {
                if(bytes==null||bytes.Length<33||bytes.Length>MaxPngBytes||
                    bytes[0]!=137||bytes[1]!=80||bytes[2]!=78||bytes[3]!=71||
                    bytes[4]!=13||bytes[5]!=10||bytes[6]!=26||bytes[7]!=10||
                    bytes[8]!=0||bytes[9]!=0||bytes[10]!=0||bytes[11]!=13||
                    bytes[12]!=73||bytes[13]!=72||bytes[14]!=68||bytes[15]!=82||
                    bytes[16]!=0||bytes[17]!=0||bytes[18]!=0||bytes[19]==0||bytes[19]>96||
                    bytes[20]!=0||bytes[21]!=0||bytes[22]!=0||bytes[23]==0||bytes[23]>96)return null;
                using(var stream=new MemoryStream(bytes,false)) {
                    var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    if(decoder.Frames.Count!=1)return null;
                    var image=decoder.Frames[0];
                    if(image.PixelWidth!=bytes[19]||image.PixelHeight!=bytes[23])return null;
                    image.Freeze();
                    return image;
                }
            }catch(FormatException){return null;}
            catch(ArgumentException){return null;}
            catch(IOException){return null;}
            catch(NotSupportedException){return null;}
            catch(System.Runtime.InteropServices.COMException){return null;}
            catch(InvalidOperationException){return null;}
        }
    }
}
