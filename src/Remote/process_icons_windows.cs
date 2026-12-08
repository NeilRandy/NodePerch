using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

namespace NodePerchRemote {
    public sealed class ProcessIcons {
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetExitCodeProcess(SafeProcessHandle process,out uint exitCode);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle process,int flags,StringBuilder name,ref int size);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern uint ExtractIconEx(string path,int index,IntPtr[] large,IntPtr[] small,uint count);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out FileTimes times,int size);

        [StructLayout(LayoutKind.Sequential)]
        struct FileTimes {
            internal long Created,Accessed,Written,Changed;
            internal uint Attributes;
        }

        sealed class Entry {
            internal string Key,Png;
        }
        readonly Dictionary<string,Entry> files=new Dictionary<string,Entry>(StringComparer.Ordinal);
        readonly HashSet<string> delivered=new HashSet<string>(StringComparer.Ordinal);
        readonly string scope;
        readonly bool persistent;

        public ProcessIcons() {
            try {
                string machine=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography","MachineGuid",null));
                Guid guid;
                using(var account=WindowsIdentity.GetCurrent())
                    if(Guid.TryParse(machine,out guid)&&account.User!=null){scope=guid.ToString("N")+":"+account.User.Value;persistent=true;}
            }catch(System.Security.SecurityException){}
            catch(UnauthorizedAccessException){}
            if(scope==null)scope=Guid.NewGuid().ToString("N");
        }

        public string Read(long sequence,string[] ids,string[] known,string[] force) {
            var items=new List<object>();
            foreach(var key in known.Take(192))if(key!=null&&key.Length<=33)delivered.Add(key);
            foreach(var key in force.Take(24))delivered.Remove(key);
            var resolved=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
            foreach(var id in ids.Take(24).Distinct()) {
                var entry=ReadIcon(id,resolved);
                string png="";
                if(entry!=null&&!delivered.Contains(entry.Key)&&entry.Png!=null) {
                    png=entry.Png;
                    if(delivered.Count<4096)delivered.Add(entry.Key);
                }
                items.Add(new {id=id,key=entry==null?"":entry.Key,png=png});
            }
            return new JavaScriptSerializer().Serialize(new {type="process_icons",seq=sequence,items=items});
        }

        Entry ReadIcon(string identity,Dictionary<string,Entry> resolved) {
            try {
                var id=identity.Split(':');
                int pid;
                long ticks;
                if(id.Length!=2||!Int32.TryParse(id[0],out pid)||pid<=0||!Int64.TryParse(id[1],out ticks)||ticks<=0)return null;
                var path=Executable(pid,ticks);
                Entry entry;
                if(path==null||path.Length<4||path[1]!=':'||path[2]!='\\')return null;
                if(resolved.TryGetValue(path,out entry))return entry;
                resolved[path]=null;
                if(new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)return null;
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    FileTimes times;
                    if(!GetFileInformationByHandleEx(file.SafeFileHandle,0,out times,Marshal.SizeOf(typeof(FileTimes))))return null;
                    string key=Version(path,file.Length,times);
                    if(delivered.Contains(key))entry=new Entry{Key=key};
                    else if(!files.TryGetValue(key,out entry)) {
                        string png=Extract(path);
                        // A replacement at the same path may race with the shell extractor.
                        using(var current=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                            FileTimes verified;
                            if(!GetFileInformationByHandleEx(current.SafeFileHandle,0,out verified,Marshal.SizeOf(typeof(FileTimes)))||
                                Version(path,current.Length,verified)!=key)return null;
                        }
                        entry=png==null?null:new Entry{Key=key,Png=png};
                        if(files.Count>=512)files.Remove(files.Keys.First());
                        files[key]=entry;
                    }
                }
                resolved[path]=entry;
                return entry;
            }catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}
            catch(ArgumentException){return null;}
            catch(System.Security.SecurityException){return null;}
            catch(ExternalException){return null;}
            catch(OutOfMemoryException){return null;}
        }

        string Version(string path,long length,FileTimes times) {
            string input=String.Format(CultureInfo.InvariantCulture,"nodeperch-win-icon-1\n{0}\n{1}\n{2:x}:{3:x}:{4:x}:{5:x}",
                scope,path.ToUpperInvariant(),length,times.Created,times.Written,times.Changed);
            using(var sha=SHA256.Create())
                return (persistent?"":"~")+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(input)),0,16).Replace("-","").ToLowerInvariant();
        }

        static string Executable(int pid,long ticks) {
            using(var handle=OpenProcess(0x1000,false,pid)) {
                long started,exited,kernel,user;
                uint code;
                if(handle.IsInvalid||!GetProcessTimes(handle,out started,out exited,out kernel,out user)||
                    DateTime.FromFileTimeUtc(started).Ticks!=ticks||!GetExitCodeProcess(handle,out code)||code!=259)return null;
                var path=new StringBuilder(32768);
                int length=path.Capacity;
                return QueryFullProcessImageName(handle,0,path,ref length)?path.ToString():null;
            }
        }

        static string Extract(string path) {
            var handles=new IntPtr[1];
            try {
                if(ExtractIconEx(path,0,handles,null,1)!=1||handles[0]==IntPtr.Zero)return null;
                using(var icon=Icon.FromHandle(handles[0]))
                using(var source=icon.ToBitmap())
                using(var image=new Bitmap(32,32,PixelFormat.Format32bppArgb))
                using(var graphics=Graphics.FromImage(image))
                using(var attributes=new ImageAttributes())
                using(var stream=new MemoryStream()) {
                    graphics.CompositingMode=CompositingMode.SourceCopy;
                    graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    double scale=32.0/Math.Max(source.Width,source.Height);
                    int width=Math.Max(1,(int)Math.Round(source.Width*scale)),height=Math.Max(1,(int)Math.Round(source.Height*scale));
                    graphics.DrawImage(source,new Rectangle((32-width)/2,(32-height)/2,width,height),
                        0,0,source.Width,source.Height,GraphicsUnit.Pixel,attributes);
                    image.Save(stream,ImageFormat.Png);
                    return stream.Length<=8192?Convert.ToBase64String(stream.ToArray()):null;
                }
            }finally{if(handles[0]!=IntPtr.Zero)DestroyIcon(handles[0]);}
        }
    }
}
