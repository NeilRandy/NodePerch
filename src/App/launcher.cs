using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

internal static class NodePerch {
    [STAThread]
    static int Main(string[] args) {
        try { return Run(args); }
        catch(Exception error){MessageBox.Show("无法打开 NodePerch："+error.Message,"NodePerch",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string[] args){
        if(NodePerchApp.SshHostTrust.IsHelper)return NodePerchApp.SshHostTrust.AnswerPrompt(args);
        string sshHost=null,demoUser=null,settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SharedResourceDashboard","settings.json");int? interval=null;
        for(int i=0;i<args.Length;i++){
            string option=args[i].ToLowerInvariant();if(option!="-sshhost"&&option!="-settingspath"&&option!="-intervalseconds"&&option!="-demouser")throw new ArgumentException("无法识别参数："+args[i]);
            if(++i>=args.Length)throw new ArgumentException("参数缺少取值："+args[i-1]);
            if(option=="-sshhost")sshHost=args[i];else if(option=="-settingspath")settings=args[i];else if(option=="-demouser")demoUser=args[i];else interval=Int32.Parse(args[i],CultureInfo.InvariantCulture);
        }
        if(interval.HasValue&&interval!=2&&interval!=5&&interval!=10)throw new ArgumentException("采样间隔须为 2、5 或 10 秒。");
        if(demoUser!=null)return NodePerchApp.CollaborationDemo.Run(AppDomain.CurrentDomain.BaseDirectory,demoUser);
        using(var mutex=new Mutex(false,"Local\\SharedResourceDashboard")){
            bool owns;try{owns=mutex.WaitOne(0);}catch(AbandonedMutexException){owns=true;}
            if(!owns){for(int i=0;i<30;i++){if(MonitorSshJob.FocusWindow("NodePerch"))return 0;Thread.Sleep(100);}throw new InvalidOperationException("看板正在启动，请稍后重试。");}
            try{using(var app=new NodePerchApp.DashboardController(AppDomain.CurrentDomain.BaseDirectory,settings,interval,sshHost))app.Run();}
            finally{mutex.ReleaseMutex();}
        }
        return 0;
    }
}
