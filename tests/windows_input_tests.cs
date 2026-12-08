using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using NodePerchCollaboration;
class WindowsInputTests {
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetStdHandle(int n,IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafePipeHandle CreateNamedPipe(string name,uint openMode,uint pipeMode,uint instances,uint outputSize,uint inputSize,uint timeout,IntPtr security);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool ConnectNamedPipe(SafePipeHandle pipe,IntPtr overlapped);
    static int Main(){
        var previous=GetStdHandle(-10);
        try {
            foreach(var mode in new[]{PipeOptions.Asynchronous,PipeOptions.None}){
                string name="NodePerchInput_"+Guid.NewGuid().ToString("N");
                // Create the OS handle without binding it to .NET's completion
                // port first, just as an inherited sshd handle arrives.
                using(var pipe=CreateNamedPipe(@"\\.\pipe\"+name,1u|(mode==PipeOptions.Asynchronous?0x40000000u:0),0,1,4096,4096,0,IntPtr.Zero))
                using(var sender=new NamedPipeClientStream(".",name,PipeDirection.Out)){
                    if(pipe.IsInvalid)throw new Exception("CreateNamedPipe failed");sender.Connect(2000);
                    if(!ConnectNamedPipe(pipe,IntPtr.Zero)&&Marshal.GetLastWin32Error()!=535)throw new Exception("ConnectNamedPipe failed");
                    if(!SetStdHandle(-10,pipe.DangerousGetHandle()))throw new Exception("SetStdHandle failed");
                    using(var reader=WindowsInput.Open()){
                        for(int i=0;i<3;i++){
                            string expected="中文留言 😀 "+i;
                            var read=Task.Run(()=>reader.ReadLine());
                            Thread.Sleep(150);
                            byte[] bytes=Encoding.UTF8.GetBytes(expected+"\n");
                            // Split inside multibyte UTF-8; keep the pipe open between messages.
                            sender.Write(bytes,0,2);sender.Flush();Thread.Sleep(50);sender.Write(bytes,2,bytes.Length-2);sender.Flush();
                            if(!read.Wait(3000)||read.Result!=expected)throw new Exception("Continuous input stalled: "+mode);
                        }
                        sender.Dispose();var eof=Task.Run(()=>reader.ReadLine());if(!eof.Wait(3000)||eof.Result!=null)throw new Exception("EOF did not release reader");
                    }
                }
                Console.WriteLine("PASS "+mode+" pipe: three split UTF-8 packets and EOF");
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{SetStdHandle(-10,previous);}
    }
}
