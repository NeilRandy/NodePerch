using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NodePerchCollaboration {
    // Windows OpenSSH supplies an overlapped pipe. Console.In uses synchronous
    // ReadFile calls, which can stall after the first packet on that handle.
    public static class WindowsInput {
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern IntPtr GetStdHandle(int handle);
        [StructLayout(LayoutKind.Sequential)]
        struct IoStatus { public IntPtr Status,Information; }
        [DllImport("ntdll.dll")]
        static extern int NtQueryInformationFile(SafeFileHandle handle,out IoStatus status,out uint mode,uint length,int informationClass);
        public static TextReader Open() {
            var handle=new SafeFileHandle(GetStdHandle(-10),false);
            IoStatus status;uint mode;
            int result=NtQueryInformationFile(handle,out status,out mode,4,16); // FileModeInformation
            if(result!=0)throw new IOException("无法识别协作输入管道模式：0x"+result.ToString("X8"));
            // FILE_SYNCHRONOUS_IO_ALERT / FILE_SYNCHRONOUS_IO_NONALERT.
            // FileStream does not validate isAsync for pipes; inspect the handle
            // explicitly instead of relying on a constructor exception.
            var stream=new FileStream(handle,FileAccess.Read,4096,(mode&0x30)==0);
            return new StreamReader(stream,new UTF8Encoding(false),true,4096);
        }
    }
}
