using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace NodePerchApp {
    public static class Ui {
        public static T Find<T>(FrameworkElement root,string name) where T:class {var value=root.FindName(name) as T;if(value==null)throw new InvalidOperationException("界面缺少控件："+name);return value;}
        public static void Text(FrameworkElement root,string name,string text){Find<TextBlock>(root,name).Text=text;}
        public static void Model(FrameworkElement root,string name,string model,string fallback){
            var text=Find<TextBlock>(root,name);string full=String.IsNullOrWhiteSpace(model)?fallback:model.Trim();
            string compact=Regex.Replace(full,@"\(R\)|\(TM\)|®|™","",RegexOptions.IgnoreCase);
            compact=Regex.Replace(compact,@"^\d+(?:st|nd|rd|th) Gen\s+","",RegexOptions.IgnoreCase);
            compact=Regex.Replace(compact,@"\s+\d+-Core Processor$","",RegexOptions.IgnoreCase);
            text.Text=Regex.Replace(compact,@"\s+"," ").Trim();System.Windows.Automation.AutomationProperties.SetHelpText(text,full);
        }
        public static void Visible(UIElement element,bool visible){var value=visible?Visibility.Visible:Visibility.Collapsed;if(element.Visibility!=value)element.Visibility=value;}
        public static void Usage(FrameworkElement root,CollaborationUsage usage){
            var control=Find<ContentControl>(root,"UsageSummary");usage=usage??new CollaborationUsage();
            var previous=control.Content as CollaborationUsage;
            if(previous!=null&&previous.Primary==usage.Primary&&previous.Prefix==usage.Prefix&&previous.Suffix==usage.Suffix&&
                previous.Next==usage.Next&&previous.Stale==usage.Stale&&previous.Active==usage.Active)return;
            control.Content=usage;
            System.Windows.Automation.AutomationProperties.SetName(control,usage.Summary);Visible(control,usage.Primary!="");
        }
        public static object Get(object value,string key){return Fields.Get(value,key);}
        public static string Str(object value,string key){return Fields.Text(Get(value,key));}
        public static double? Num(object value,string key){return Fields.Number(Get(value,key));}
        public static string Metric(object value,string unit="",int decimals=1){double? n=Fields.Number(value);return n.HasValue?n.Value.ToString("F"+decimals,CultureInfo.InvariantCulture)+unit:"—";}
        public static double? Percent(object used,object total){var u=Fields.Number(used);var t=Fields.Number(total);return t>0?100*u/t:null;}
        public static ResourceTrendPlot Plot(Grid host){var p=new ResourceTrendPlot{ShowSamplePulse=true,MetricLabel=host.Name=="CpuChartHost"?"CPU":"GPU"};p.SetResourceReference(ResourceTrendPlot.LineBrushProperty,"Accent");p.SetResourceReference(ResourceTrendPlot.GridBrushProperty,"Line");p.SetResourceReference(ResourceTrendPlot.LabelBrushProperty,"Muted");p.SetResourceReference(ResourceTrendPlot.HoverBackgroundProperty,"Surface");p.SetResourceReference(ResourceTrendPlot.HoverForegroundProperty,"Text");p.SetResourceReference(ResourceTrendPlot.HoverBorderBrushProperty,"Line");host.Children.Add(p);return p;}
        public static void Trend(ResourceTrendPlot plot,ResourceHostSnapshot snapshot,string gpu,DateTime now,int interval,bool pulse=false) {
            if(Fields.Get(snapshot.Frame,"shared_interval")!=null)interval=10;
            var samples=snapshot.Samples;
            int count=samples==null?0:samples.Length;
            var times=new DateTime[count];
            var values=new double[count];
            for(int i=0;i<count;i++) {
                var point=samples[i];
                times[i]=point.At;
                if(gpu==null)values[i]=point.Cpu;
                else if(!point.Gpus.TryGetValue(gpu,out values[i]))values[i]=Double.NaN;
            }
            DateTime previous=plot.LastSampleTime;
            plot.SetHistorySeries(times,values,now,2*interval+2);
            if(pulse&&plot.LastSampleTime>previous&&(now-plot.LastSampleTime).TotalSeconds<=2*interval+2)plot.PulseLatest();
        }
        public static string Rate(object value){double? n=Fields.Number(value);return n>=1048576?Metric(n/1048576," MiB/s"):n>=1024?Metric(n/1024," KiB/s"):Metric(n," B/s",0);}
        public static string Status(HostTarget target,ResourceHostSnapshot s,DateTime now,int interval){interval=target.SampleInterval;if(!target.Enabled)return "已暂停";if(s.Status=="live")return (now-s.ReceivedAt).TotalSeconds>(2*interval+5)?"数据已过期":"已连接";if(s.Status=="connecting")return "正在连接";return s.Status=="error"?"无法连接":"连接中断";}
    }
    public sealed class DashboardView {
        public readonly Window Window;
        public readonly DataTable Cpu=Table(false),Gpu=Table(true);
        public readonly ResourceTrendPlot CpuPlot,GpuPlot;
        public HostHistory History {get;private set;}
        public object Frame {get;private set;}
        bool updating;string gpuSignature="",displayedStatus;
        readonly ObservableCollection<DiskRow> diskRows=new ObservableCollection<DiskRow>();
        readonly ProcessGroups cpuGroups,gpuGroups;
        ProcessIconRequests iconRequests;
        readonly List<string> visibleIcons=new List<string>();
        readonly ComboBox gpuPicker,cpuFilter,gpuFilter;
        public DashboardView(Window window){
            Window=window;gpuPicker=Ui.Find<ComboBox>(window,"GpuPicker");cpuFilter=Ui.Find<ComboBox>(window,"CpuProcessFilter");gpuFilter=Ui.Find<ComboBox>(window,"ProcessFilter");
            Ui.Find<ItemsControl>(window,"DiskItems").ItemsSource=diskRows;
            cpuGroups=new ProcessGroups(Cpu,Ui.Find<DataGrid>(window,"CpuTable"));
            gpuGroups=new ProcessGroups(Gpu,Ui.Find<DataGrid>(window,"GpuTable"));
            UiFocus.TrackProcessSelection(window,Ui.Find<DataGrid>(window,"CpuTable"),Ui.Find<DataGrid>(window,"GpuTable"));
            CpuPlot=Ui.Plot(Ui.Find<Grid>(window,"CpuChartHost"));GpuPlot=Ui.Plot(Ui.Find<Grid>(window,"GpuChartHost"));
            CpuPlot.CompactAxisLabels=GpuPlot.CompactAxisLabels=true;
            foreach(string kind in new[]{"Cpu","Gpu"}){string captured=kind;Ui.Find<DataGrid>(window,kind+"Table").Sorting+=(sender,e)=>{e.Handled=true;Sort(captured,e.Column.SortMemberPath);};}
            cpuFilter.SelectionChanged+=(s,e)=>{if(!updating&&History!=null){History.CpuFilter=cpuFilter.SelectedIndex;FilterCpu();}};
            gpuFilter.SelectionChanged+=(s,e)=>{if(!updating&&History!=null){History.GpuFilter=gpuFilter.SelectedIndex;UpdateGpu();}};
            gpuPicker.SelectionChanged+=(s,e)=>{if(!updating&&History!=null){GpuPlot.StopPulse();var selected=gpuPicker.SelectedItem as GpuChoice;History.GpuId=selected==null?"":selected.Id;History.PreferredGpuId=History.GpuId;UpdateGpu();if(RefreshRequested!=null)RefreshRequested();}};
        }
        void RefreshCpuGroups(){cpuGroups.Refresh(History.ExpandedCpu,"");}
        void RefreshGpuGroups(){gpuGroups.Refresh(History.ExpandedGpu,History.GpuId+":");}
        public event Action RefreshRequested;
        public sealed class GpuChoice {public string Id {get;set;}public string Label {get;set;}}
        static DataTable Table(bool gpu){var t=new DataTable();foreach(string name in new[]{"Identity","IconIdentity","Name","Kind","MemoryText","CpuText","RatioText","MemoryTip"})t.Columns.Add(name,typeof(string));t.Columns.Add("PID",typeof(int));t.Columns.Add("MemoryKnown",typeof(int));t.Columns.Add("CpuKnown",typeof(int));t.Columns.Add("CpuActive",typeof(bool));foreach(string name in new[]{"MemoryMiB","CPU","Ratio"})t.Columns.Add(name,typeof(double));t.PrimaryKey=new[]{t.Columns["Identity"]};t.DefaultView.Sort=gpu?"MemoryKnown DESC, MemoryMiB DESC, PID ASC":"CpuKnown DESC, CPU DESC, PID ASC";return t;}
        internal void UpdateProcessIcons(ProcessIconRequests requests,DateTime now) {
            if(!ReferenceEquals(iconRequests,requests)) {
                if(iconRequests!=null) {
                    iconRequests.BatchReady-=ApplyIconBatch;
                    iconRequests.SetDetail(false);
                    iconRequests.SetVisible(new string[0]);
                }
                iconRequests=requests;
                if(requests!=null)requests.BatchReady+=ApplyIconBatch;
            }
            if(requests==null)return;
            visibleIcons.Clear();
            cpuGroups.UpdateIcons(visibleIcons,now);
            gpuGroups.UpdateIcons(visibleIcons,now);
            requests.SetVisible(visibleIcons);
            requests.SetDetail(true);
        }
        void ApplyIconBatch(ProcessIconRequests source) {
            if(Window.Dispatcher.HasShutdownStarted)return;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.DataBind,new Action(()=>{
                if(ReferenceEquals(iconRequests,source))UpdateProcessIcons(source,DateTime.UtcNow);
            }));
        }
        static Match SortInfo(DataTable table){return Regex.Match(table.DefaultView.Sort,@"(?:^|,\s*)\[?(MemoryMiB|CPU|PID|Name|Kind|Ratio)\b\]?\s*(ASC|DESC)?",RegexOptions.IgnoreCase);}
        public void Sort(string kind,string member){
            if(History==null||!new[]{"MemoryMiB","CPU","PID","Name","Kind","Ratio"}.Contains(member))return;
            var table=kind=="Cpu"?Cpu:Gpu;
            var current=SortInfo(table);
            string direction=member=="Kind"?"ASC":"DESC";
            if(current.Groups[1].Value==member)direction=current.Groups[2].Value=="DESC"?"ASC":"DESC";
            if(member=="Name")direction="ASC";
            table.DefaultView.Sort=(member=="MemoryMiB"?"MemoryKnown DESC, ":member=="CPU"?"CpuKnown DESC, ":"")+member+" "+direction+(member=="PID"?"":", PID ASC");
            History.CpuSort=Cpu.DefaultView.Sort;History.GpuSort=Gpu.DefaultView.Sort;Indicators();if(kind=="Gpu")RefreshGpuGroups();else FilterCpu();
        }
        void Indicators(){foreach(string kind in new[]{"Cpu","Gpu"}){var info=SortInfo(kind=="Cpu"?Cpu:Gpu);foreach(var c in Ui.Find<DataGrid>(Window,kind+"Table").Columns)c.SortDirection=info.Success&&info.Groups[1].Value==c.SortMemberPath?(info.Groups[2].Value=="DESC"?ListSortDirection.Descending:ListSortDirection.Ascending):(ListSortDirection?)null;}}
        public void Select(HostHistory history){Select(history,false);}
        internal void Select(HostHistory history,bool cached){
            StopPulses();
            cpuGroups.IconCache=gpuGroups.IconCache=history.Store.ProcessIcons;
            History=history;Frame=null;gpuSignature="";updating=true;
            try{
                gpuPicker.Items.Clear();gpuPicker.IsEnabled=false;cpuFilter.SelectedIndex=history.CpuFilter;gpuFilter.SelectedIndex=history.GpuFilter;if(cached){
                    Ui.Find<DataGrid>(Window,"CpuTable").UnselectAll();
                    Ui.Find<DataGrid>(Window,"GpuTable").UnselectAll();
                }else{Cpu.Clear();Gpu.Clear();}
                Cpu.DefaultView.Sort=history.CpuSort;Gpu.DefaultView.Sort=history.GpuSort;}
            finally{updating=false;}
            if(cached)return;
            RefreshGpuGroups();
            foreach(string name in new[]{"CpuValue","GpuValue","NetworkDown","NetworkUp"})Ui.Text(Window,name,"—");
            foreach(string name in new[]{"GpuCaption","NetworkInterface"})Ui.Text(Window,name,"等待采集");
            Ui.Model(Window,"CpuCaption","","等待采集");
            Capacity("Vram","显存",null,null);Capacity("Memory","内存",null,null);
            Ui.Text(Window,"GpuAux","");Ui.Find<Run>(Window,"GpuCount").Text="";Ui.Find<Run>(Window,"CpuCount").Text="";
            Ui.Text(Window,"GpuEmpty","等待 GPU 进程信息");Ui.Visible(Ui.Find<TextBlock>(Window,"GpuEmpty"),true);FilterCpu();
            diskRows.Clear();Ui.Text(Window,"UpdatedLabel","尚未采集");
            CpuPlot.SetSamples(new DateTime[0],new double[0],DateTime.UtcNow,12);GpuPlot.SetSamples(new DateTime[0],new double[0],DateTime.UtcNow,12);Indicators();
        }
        static DataRow ProcessRow(DataTable table,string id) {
            var row=table.Rows.Find(id);
            if(row!=null)return row;
            row=table.NewRow();
            row["Identity"]=id;
            return row;
        }
        internal static bool SetCell(DataRow row,string field,object value) {
            value=value??DBNull.Value;
            if(Equals(row[field],value))return false;
            if(!row.HasVersion(DataRowVersion.Proposed))row.BeginEdit();
            row[field]=value;
            return true;
        }
        internal static void FinishRow(DataRow row) {
            if(row.RowState==DataRowState.Detached)row.Table.Rows.Add(row);
            else if(row.HasVersion(DataRowVersion.Proposed))row.EndEdit();
        }
        static void RemoveMissing(DataTable table,HashSet<string> seen) {
            for(int i=table.Rows.Count-1;i>=0;i--)
                if(!seen.Contains((string)table.Rows[i]["Identity"]))table.Rows.RemoveAt(i);
        }
        public void FilterCpu(){
            if(History==null)return;bool memory=SortInfo(Cpu).Groups[1].Value=="MemoryMiB";int mode=memory?1:History.CpuFilter;
            updating=true;try{cpuFilter.SelectedIndex=mode;}finally{updating=false;}
            cpuFilter.IsEnabled=!memory;System.Windows.Automation.AutomationProperties.SetHelpText(cpuFilter,memory?"按内存排序时显示全部进程":"活跃：单核 CPU ≥ 0.5%，回落后保留 15 秒；未知值仍显示");
            string filter=mode==0?"CpuActive = true":"";if(Cpu.DefaultView.RowFilter!=filter)Cpu.DefaultView.RowFilter=filter;
            RefreshCpuGroups();
            Ui.Find<Run>(Window,"CpuCount").Text=Cpu.DefaultView.Count+" / "+Cpu.Rows.Count+" 项";Ui.Visible(Ui.Find<TextBlock>(Window,"CpuEmpty"),Cpu.DefaultView.Count==0);
            Ui.Text(Window,"CpuEmpty",Fields.Items(Ui.Get(Frame,"errors")).Any(e=>Fields.Text(e)=="processes unavailable")?"CPU 进程不可用":Frame==null?"等待进程采样":Cpu.Rows.Count>0&&mode==0?"暂无活跃进程":"暂无进程数据");
        }
        void Capacity(string prefix,string label,double? total,double? available,double? reportedUsed=null){
            double? used=reportedUsed??(total>=0&&available>=0&&available<=total?total-available:null);
            if(used<0)used=null;
            var value=Ui.Find<TextBlock>(Window,prefix+"Value");var caption=Ui.Find<TextBlock>(Window,prefix+"Caption");
            value.Text=Ui.Metric(used," GiB");caption.Text=label+"可用："+Ui.Metric(available," GiB");
            string tip="已用"+label+"："+value.Text+"\n总容量："+Ui.Metric(total," GiB");
            System.Windows.Automation.AutomationProperties.SetHelpText(value,tip);System.Windows.Automation.AutomationProperties.SetHelpText(caption,tip);
        }
        public void UpdateGpu(){
            if(Frame==null||History==null)return;object gpu=Fields.Items(Ui.Get(Frame,"gpus")).FirstOrDefault(g=>Fields.GpuKey(g)==History.GpuId);
            Ui.Text(Window,"GpuValue",Ui.Metric(Ui.Get(gpu,"util")," %",0));Ui.Text(Window,"GpuCaption",gpu!=null?Ui.Str(gpu,"name"):Ui.Str(Frame,"gpu_error")!=""?"GPU 不可用":"未检测到 NVIDIA 显卡");
            Capacity("Vram","显存",Ui.Num(gpu,"total")/1024,Ui.Num(gpu,"free")/1024,Ui.Num(gpu,"used")/1024);
            var temperature=Ui.Num(gpu,"temperature");
            var power=Ui.Num(gpu,"power");
            var readings=new List<string>(2);
            if(temperature.HasValue)readings.Add(Ui.Metric(temperature," °C",0));
            if(power.HasValue)readings.Add(Ui.Metric(power," W",0));
            Ui.Text(Window,"GpuAux",String.Join("  ·  ",readings));
            var jobs=Fields.Items(Ui.Get(gpu,"jobs"));
            var seen=new HashSet<string>();
            foreach(object job in jobs) {
                string id=History.GpuId+":"+Ui.Str(job,"pid")+":"+Ui.Str(job,"start_ticks");
                seen.Add(id);
                var row=ProcessRow(Gpu,id);
                string type=Ui.Str(job,"type");
                string kind=type.Contains("C")?(type.Contains("G")?"计算＋图形":"计算"):type.Contains("G")?"图形":"未知";
                double? memory=Ui.Num(job,"memory"),ratio=Ui.Percent(memory,Ui.Get(gpu,"total"));
                SetCell(row,"PID",Convert.ToInt32(Ui.Get(job,"pid")));
                SetCell(row,"IconIdentity",ProcessIconRequests.Identity(job));
                SetCell(row,"Name",Ui.Str(job,"name"));SetCell(row,"Kind",kind);
                SetCell(row,"MemoryMiB",memory);SetCell(row,"MemoryKnown",memory.HasValue?1:0);
                SetCell(row,"MemoryText",Ui.Metric(memory,"",0));SetCell(row,"Ratio",ratio);
                SetCell(row,"RatioText",Ui.Metric(ratio," %"));
                SetCell(row,"MemoryTip",!memory.HasValue?"未能读取进程显存":(Ui.Str(job,"memory_source")=="windows"?"Windows 专用显存；":"")+"占整卡 "+Ui.Metric(ratio," %"));
                FinishRow(row);
            }
            RemoveMissing(Gpu,seen);string filter=History.GpuFilter==1?"Kind LIKE '*计算*'":History.GpuFilter==2?"Kind LIKE '*图形*'":"";if(Gpu.DefaultView.RowFilter!=filter)Gpu.DefaultView.RowFilter=filter;
            RefreshGpuGroups();
            Ui.Find<Run>(Window,"GpuCount").Text=Gpu.DefaultView.Count+" / "+jobs.Length+" 项";Ui.Visible(Ui.Find<TextBlock>(Window,"GpuEmpty"),Gpu.DefaultView.Count==0);Ui.Text(Window,"GpuEmpty",Ui.Str(Frame,"gpu_error")!=""||Ui.Str(gpu,"process_error")!=""?"GPU 进程不可用":gpu==null?"未检测到 NVIDIA 显卡":jobs.Length>0?"没有匹配的进程":"无 GPU 进程");
        }
        public void Update(object frame,DateTime at){
            if(History==null)return;Frame=frame;Ui.Model(Window,"CpuCaption",Ui.Str(frame,"cpu_model"),"型号未提供");object memory=Ui.Get(frame,"memory");Ui.Text(Window,"CpuValue",Ui.Metric(Ui.Get(frame,"cpu")," %",0));Capacity("Memory","内存",Ui.Num(memory,"total"),Ui.Num(memory,"available"));DateTimeOffset updated;Ui.Text(Window,"UpdatedLabel",DateTimeOffset.TryParse(Ui.Str(frame,"updated"),out updated)?"更新于 "+updated.ToLocalTime().ToString("HH:mm:ss"):"更新时间不可用");
            var gpus=Fields.Items(Ui.Get(frame,"gpus"));
            string signature=String.Join("|",gpus.Select(g=>Fields.GpuKey(g)+"/"+Ui.Str(g,"index")));
            if(signature!=gpuSignature){
                updating=true;
                try{
                    gpuPicker.Items.Clear();
                    foreach(var g in gpus)
                        gpuPicker.Items.Add(new GpuChoice{Id=Fields.GpuKey(g),Label="GPU "+Ui.Str(g,"index")});
                    var choices=gpuPicker.Items.Cast<GpuChoice>();
                    var choice=choices.FirstOrDefault(g=>g.Id==History.PreferredGpuId)
                        ?? choices.FirstOrDefault(g=>g.Id==History.GpuId) ?? choices.FirstOrDefault();
                    gpuPicker.SelectedItem=choice;
                    if(choice!=null){
                        History.GpuId=choice.Id;
                        if(History.PreferredGpuId=="")History.PreferredGpuId=choice.Id;
                    }
                    gpuPicker.IsEnabled=gpus.Length>1;
                    gpuSignature=signature;
                }finally{updating=false;}
            }
            UpdateGpu();
            var seen=new HashSet<string>();
            foreach(var process in Fields.Items(Fields.Get(frame,"processes",Ui.Get(frame,"top")))) {
                string id=Ui.Str(process,"pid")+":"+Ui.Str(process,"start_ticks");
                seen.Add(id);
                double? cpu=Ui.Num(process,"cpu"),rss=Ui.Num(process,"rss_mib");
                bool active=!cpu.HasValue;
                DateTime recent;
                if(cpu>=0.5){History.CpuActivity[id]=at;active=true;}
                else if(History.CpuActivity.TryGetValue(id,out recent))active=active||(at>=recent&&(at-recent).TotalSeconds<=15);
                var row=ProcessRow(Cpu,id);
                SetCell(row,"PID",Convert.ToInt32(Ui.Get(process,"pid")));SetCell(row,"Name",Ui.Str(process,"name"));
                SetCell(row,"IconIdentity",ProcessIconRequests.Identity(process));
                if(SetCell(row,"CPU",cpu)||row.IsNull("CpuText"))SetCell(row,"CpuText",Ui.Metric(cpu));
                if(SetCell(row,"MemoryMiB",rss)||row.IsNull("MemoryText"))SetCell(row,"MemoryText",Ui.Metric(rss,"",0));
                SetCell(row,"CpuKnown",cpu.HasValue?1:0);SetCell(row,"MemoryKnown",rss.HasValue?1:0);
                SetCell(row,"CpuActive",active);
                FinishRow(row);
            }
            RemoveMissing(Cpu,seen);foreach(string id in History.CpuActivity.Keys.ToArray())if(!seen.Contains(id)||(at-History.CpuActivity[id]).TotalSeconds>15)History.CpuActivity.Remove(id);FilterCpu();
            UpdateDisks(frame);
            object network=Ui.Get(frame,"network");Ui.Text(Window,"NetworkInterface",Ui.Str(network,"interface")==""?"—":Ui.Str(network,"interface"));Ui.Text(Window,"NetworkDown",Ui.Rate(Ui.Get(network,"rx_bps")));Ui.Text(Window,"NetworkUp",Ui.Rate(Ui.Get(network,"tx_bps")));
            Indicators();
        }
        void UpdateDisks(object frame){
            var disks=Fields.Items(Ui.Get(frame,"disks"));
            int count=Math.Max(1,disks.Length);
            for(int i=0;i<count;i++){
                var disk=disks.Length==0?null:disks[i];
                var paths=Fields.Items(Ui.Get(disk,"paths"));
                string label=disk==null?"磁盘数据不可用":paths.Length>0?String.Join(" · ",paths.Select(Fields.Text)):Ui.Str(disk,"path");
                double? free=Ui.Num(disk,"free"),total=Ui.Num(disk,"total");
                string capacity="—";
                if(free.HasValue&&total.HasValue)
                    capacity=total>=1024?"可用 "+Ui.Metric(free/1024,"",2)+" / "+Ui.Metric(total/1024," TiB",2)
                        :"可用 "+Ui.Metric(free)+" / "+Ui.Metric(total," GiB");
                var row=i<diskRows.Count?diskRows[i]:new DiskRow();
                row.Update(label,capacity,Ui.Percent(free,total)??0);
                if(i==diskRows.Count)diskRows.Add(row);
            }
            while(diskRows.Count>count)diskRows.RemoveAt(diskRows.Count-1);
        }
        public sealed class DiskRow : INotifyPropertyChanged {
            public string Paths{get;private set;}
            public string CapacityText{get;private set;}
            public double Percent{get;private set;}
            public event PropertyChangedEventHandler PropertyChanged;
            internal void Update(string paths,string capacity,double percent){
                if(Paths!=paths){Paths=paths;Changed("Paths");}
                if(CapacityText!=capacity){CapacityText=capacity;Changed("CapacityText");}
                if(Percent!=percent){Percent=percent;Changed("Percent");}
            }
            void Changed(string name){if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(name));}
        }
        public void StopPulses(){CpuPlot.StopPulse();GpuPlot.StopPulse();}
        public void Trends(ResourceHostSnapshot snapshot,DateTime now,int interval,bool pulse=false){Ui.Trend(CpuPlot,snapshot,null,now,interval,pulse);Ui.Trend(GpuPlot,snapshot,History.GpuId,now,interval,pulse&&History.GpuId!=null);}
        public void Status(HostTarget target,ResourceHostSnapshot snapshot,DateTime now,int interval) {
            ShowStatus(target,snapshot,Ui.Status(target,snapshot,now,interval));
        }
        internal void ShowStatus(HostTarget target,ResourceHostSnapshot snapshot,string text) {
            if(displayedStatus!=text) {
                var label=Ui.Find<TextBlock>(Window,"StatusLabel");
                label.Text=text;
                label.SetResourceReference(TextBlock.ForegroundProperty,text=="已连接"?"Positive":"Warning");
                displayedStatus=text;
            }
            var reconnect=Ui.Find<Button>(Window,"ReconnectButton");
            bool connecting=target.Enabled&&snapshot.Status=="connecting";
            bool enabled=target.Enabled&&!connecting;
            if(reconnect.IsEnabled!=enabled)reconnect.IsEnabled=enabled;
            string caption=connecting?"正在连接…":"重新连接";
            if(System.Windows.Automation.AutomationProperties.GetName(reconnect)!=caption){
                System.Windows.Automation.AutomationProperties.SetName(reconnect,caption);
                Ui.Find<System.Windows.Shapes.Path>(Window,"ReconnectIcon").SetResourceReference(
                    System.Windows.Shapes.Path.DataProperty,connecting?"IconConnecting":"IconReconnect");
            }
            var area=Ui.Find<Grid>(Window,"DataArea");
            double opacity=snapshot.Frame!=null&&text!="已连接"?.55:1;
            if(area.Opacity!=opacity)area.Opacity=opacity;
            var notice=Ui.Find<TextBlock>(Window,"NoticeText");
            if(notice.Text!=snapshot.Message)notice.Text=snapshot.Message;
            Ui.Visible(Ui.Find<Border>(Window,"NoticeBox"),!String.IsNullOrEmpty(snapshot.Message)&&(snapshot.Status=="error"||snapshot.Status=="disconnected"));
        }
    }
}
