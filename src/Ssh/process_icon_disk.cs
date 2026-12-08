using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace NodePerchApp {
    // Only validated PNGs and opaque keys live here. Process identities are always verified again.
    internal sealed class ProcessIconDisk {
        const long Capacity=16*1024*1024;
        const int SweepEvery=32, MaxFiles=2048;
        readonly string root, mutexName;
        int writes;

        internal ProcessIconDisk(string settingsPath) {
            root=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)),"process-icons-v1");
            mutexName="Local\\NodePerchProcessIcons_"+Digest(root.ToUpperInvariant());
        }

        internal static string Digest(string value) {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value)),0,16).Replace("-","").ToLowerInvariant();
        }

        internal static bool IsKey(string value) {
            return value!=null&&value.Length==32&&value.All(c=>(c>='0'&&c<='9')||(c>='a'&&c<='f'));
        }

        string FileName(string host,string key){return Path.Combine(root,host+"."+key+".icon");}
        static bool Fresh(FileInfo file,DateTime now){return file.Length>=65&&file.Length<=8224&&file.LastWriteTimeUtc>now.AddDays(-30);}
        bool IsLocalDirectory(){
            return Directory.Exists(root)&&(File.GetAttributes(root)&FileAttributes.ReparsePoint)==0;
        }
        static bool IconFile(FileInfo file){
            return file.Name.Length==70&&file.Name[32]=='.'&&
                IsKey(file.Name.Substring(0,32))&&IsKey(file.Name.Substring(33,32))&&
                (file.Attributes&FileAttributes.ReparsePoint)==0;
        }

        internal string[] Known(string host) {
            string[] keys=new string[0];
            TryIo(()=>{
                if(!IsLocalDirectory())return;
                var now=DateTime.UtcNow;
                keys=new DirectoryInfo(root).EnumerateFiles(host+".*.icon")
                    .Where(file=>IconFile(file)&&Fresh(file,now))
                    // Keep the first request below the bridge's 8 KiB input bound.
                    .OrderByDescending(file=>file.LastWriteTimeUtc).Take(192)
                    .Select(file=>file.Name.Substring(33,32)).Where(IsKey).ToArray();
                Sweep(now);
            });
            return keys;
        }

        internal byte[] Read(string host,string key) {
            if(!IsKey(key))return null;
            byte[] bytes=null;
            TryIo(()=>{
                var path=FileName(host,key);
                if(!IsLocalDirectory()||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)) {
                    if(stream.Length<65||stream.Length>8224)return;
                    using(var reader=new BinaryReader(stream)) {
                        var expected=reader.ReadBytes(32);
                        var png=reader.ReadBytes((int)stream.Length-32);
                        using(var sha=SHA256.Create())if(expected.SequenceEqual(sha.ComputeHash(png)))bytes=png;
                    }
                }
                if(bytes!=null&&File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddDays(-1))
                    File.SetLastWriteTimeUtc(path,DateTime.UtcNow);
            });
            return bytes;
        }

        internal void Write(string host,string key,byte[] png) {
            if(!IsKey(key))return;
            TryIo(()=>{
                Directory.CreateDirectory(root);
                if(!IsLocalDirectory())return;
                var path=FileName(host,key);
                var temp=Path.Combine(root,Guid.NewGuid().ToString("N")+".tmp");
                try {
                    using(var writer=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))) {
                        using(var sha=SHA256.Create())writer.Write(sha.ComputeHash(png));
                        writer.Write(png);
                    }
                    if(File.Exists(path)) {
                        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
                        File.Replace(temp,path,null);
                    }
                    else File.Move(temp,path);
                    if(Interlocked.Increment(ref writes)%SweepEvery==0)Sweep(DateTime.UtcNow);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            });
        }

        void Sweep(DateTime now) {
            using(var mutex=new Mutex(false,mutexName)) {
                try{if(!mutex.WaitOne(0))return;}catch(AbandonedMutexException){}
                try {
                    long budget=Capacity-SweepEvery*8224L;
                    int slots=MaxFiles-SweepEvery;
                    var files=new DirectoryInfo(root);
                    foreach(var file in files.EnumerateFiles("*.icon").Where(IconFile).OrderByDescending(file=>file.LastWriteTimeUtc)) {
                        long size=file.Length;
                        if(Fresh(file,now)&&slots>0&&size<=budget){budget-=size;slots--;}
                        else TryIo(()=>file.Delete());
                    }
                    foreach(var file in files.EnumerateFiles("*.tmp"))
                        if(file.Name.Length==36&&IsKey(file.Name.Substring(0,32))&&
                            (file.Attributes&FileAttributes.ReparsePoint)==0&&file.LastWriteTimeUtc<now.AddDays(-1))TryIo(()=>file.Delete());
                }finally{mutex.ReleaseMutex();}
            }
        }

        static void TryIo(Action action) {
            try{action();}
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(System.Security.SecurityException){}
        }
    }
}
