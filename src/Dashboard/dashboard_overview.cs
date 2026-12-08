using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NodePerchApp {
    // Use the current viewport width in the same layout pass as the animated sidebar.
    public sealed class OverviewCardPanel : WrapPanel {
        const double gap=16, minimumCardWidth=320;

        protected override Size MeasureOverride(Size available) {
            double width=Double.IsInfinity(available.Width)?minimumCardWidth:available.Width;
            return new Size(width,LayoutRows(width,false));
        }
        protected override Size ArrangeOverride(Size finalSize) {
            LayoutRows(finalSize.Width,true);
            return finalSize;
        }
        double LayoutRows(double width,bool arrange) {
            int fittingColumns=(int)Math.Floor((width+gap)/(minimumCardWidth+gap));
            int columns=Math.Max(1,Math.Min(InternalChildren.Count,fittingColumns));
            double stride=(width+gap)/columns, top=0;
            for(int first=0;first<InternalChildren.Count;first+=columns) {
                int count=Math.Min(columns,InternalChildren.Count-first);
                double height=0;
                for(int i=0;i<count;i++) {
                    UIElement card=InternalChildren[first+i];
                    if(!arrange)card.Measure(new Size(stride-gap,Double.PositiveInfinity));
                    height=Math.Max(height,card.DesiredSize.Height);
                }
                if(arrange)for(int i=0;i<count;i++)
                    InternalChildren[first+i].Arrange(new Rect(i*stride,top,stride-gap,height));
                top+=height+gap;
            }
            return top;
        }
    }
    public sealed class DashboardOverview {
        sealed class GpuRow {public FrameworkElement Root;public ResourceTrendPlot Plot;}
        sealed class Card {public Button Root;public TextBlock UpdatedText;public HostTarget Target;public ResourceTrendPlot Cpu;public GpuRow Placeholder;public readonly Dictionary<string,GpuRow> Gpus=new Dictionary<string,GpuRow>();public string Name,Status,Message;public long Sequence=-1,PlotSequence=-1;public DateTime DrawnAt=DateTime.MinValue;public bool WasVisible;}
        readonly Window window;readonly WrapPanel panel;readonly ScrollViewer scroll;readonly Action<HostTarget> select;readonly CollaborationHub collaboration;
        readonly Dictionary<string,Card> cards=new Dictionary<string,Card>();
        public DashboardOverview(Window window,Action<HostTarget> select,CollaborationHub collaboration){
            this.window=window;this.select=select;this.collaboration=collaboration;
            panel=Ui.Find<WrapPanel>(window,"OverviewCards");scroll=Ui.Find<ScrollViewer>(window,"OverviewArea");
            scroll.IsVisibleChanged+=(s,e)=>{if(!scroll.IsVisible)ResetPulseVisibility();};
        }
        static GpuRow CreateGpuRow(Button card){var root=(FrameworkElement)((DataTemplate)card.Resources["OverviewGpuRow"]).LoadContent();return new GpuRow{Root=root,Plot=Ui.Plot(Ui.Find<Grid>(root,"GpuChartHost"))};}
        Card Add(HostTarget target){var root=(Button)Product.LoadView("overview_card.xaml");var card=new Card{Root=root,UpdatedText=Ui.Find<TextBlock>(root,"UpdatedText"),Target=target,Cpu=Ui.Plot(Ui.Find<Grid>(root,"CpuChartHost")),Placeholder=CreateGpuRow(root)};Ui.Find<ContentControl>(root,"GpuPlaceholder").Content=card.Placeholder.Root;root.Click+=(s,e)=>select(card.Target);panel.Children.Add(root);return card;}
        bool InViewport(FrameworkElement element){
            if(!element.IsVisible||element.ActualHeight<=0||scroll.ViewportHeight<=0)return false;
            double top=element.TranslatePoint(new Point(),scroll).Y;
            return top<scroll.ViewportHeight&&top+element.ActualHeight>0;
        }
        public void ResetPulseVisibility(){
            foreach(var card in cards.Values){
                card.WasVisible=false;
                card.Cpu.StopPulse();
                foreach(var row in card.Gpus.Values)row.Plot.StopPulse();
            }
        }
        void Gpus(Card card,object frame){var gpus=Fields.Items(Ui.Get(frame,"gpus"));if(gpus.Length==0&&Ui.Str(frame,"gpu_error")!=""&&card.Gpus.Count>0){foreach(var row in card.Gpus.Values){Ui.Text(row.Root,"GpuValue","—");Ui.Text(row.Root,"VramValue","—");}return;}
            var ids=new HashSet<string>(gpus.Select(Fields.GpuKey));var rows=Ui.Find<StackPanel>(card.Root,"GpuRows");foreach(string id in card.Gpus.Keys.ToArray())if(!ids.Contains(id)){rows.Children.Remove(card.Gpus[id].Root);card.Gpus.Remove(id);}
            var repeatedModels = new HashSet<string>(gpus.Select(g => Ui.Str(g,"name").Trim())
                .GroupBy(name => name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count()>1)
                .Select(group => group.Key), StringComparer.OrdinalIgnoreCase);
            int index=0;foreach(var gpu in gpus){string id=Fields.GpuKey(gpu);GpuRow row;if(!card.Gpus.TryGetValue(id,out row)){row=CreateGpuRow(card.Root);card.Gpus[id]=row;}
                if(rows.Children.IndexOf(row.Root)!=index){rows.Children.Remove(row.Root);rows.Children.Insert(index,row.Root);}row.Root.Margin=new Thickness(0,index==0?0:14,0,0);index++;
                string model=Ui.Str(gpu,"name").Trim();
                if(repeatedModels.Contains(model))model="#" + Ui.Str(gpu,"index") + " · " + (model.Length==0?"型号未提供":model);
                Ui.Model(row.Root,"GpuName",model,"型号未提供");Ui.Text(row.Root,"GpuValue",Ui.Metric(Ui.Get(gpu,"util")," %",0));Ui.Text(row.Root,"VramValue",Ui.Metric(Ui.Num(gpu,"free")/1024," GiB"));
            }
            Ui.Visible(Ui.Find<ContentControl>(card.Root,"GpuPlaceholder"),card.Gpus.Count==0);
            string empty=frame==null?"等待采样":Ui.Str(frame,"gpu_error")!=""?"GPU 数据不可用":"未检测到 NVIDIA 显卡";
            if(card.Placeholder.Plot.EmptyMessage!=empty){card.Placeholder.Plot.EmptyMessage=empty;}
        }
        static string SampleCaption(ResourceHostSnapshot sample, DateTime now, bool live) {
            if (sample.Frame == null) return "尚未采集";
            if (live) return "更新于 " + sample.ReceivedAt.ToLocalTime().ToString("HH:mm:ss");

            var age = now - sample.ReceivedAt;
            if (age.TotalSeconds < 1) return "刚刚采样";
            string elapsed;
            if (age.TotalMinutes < 1) elapsed = age.Seconds + " 秒";
            else if (age.TotalHours < 1) elapsed = age.Minutes + " 分钟";
            else if (age.TotalDays < 1) elapsed = age.Hours + " 小时";
            else elapsed = age.Days + " 天";
            return "上次采样在 " + elapsed + "前";
        }

        public void Update(IEnumerable<HostTarget> targets,MonitorCoordinator monitor,DateTime now,int interval,bool force){
            int count=0;
            foreach(var target in targets){count++;Card c;if(!cards.TryGetValue(target.Id,out c)){c=Add(target);cards.Add(target.Id,c);}if(!Object.ReferenceEquals(c.Target,target)){c.Target=target;c.Sequence=-1;c.PlotSequence=-1;}
                if(panel.Children[count-1]!=c.Root){panel.Children.Remove(c.Root);panel.Children.Insert(count-1,c.Root);}
                var store=monitor.Store(target);
                var snap=store.Read(false,now);
                bool visible=InViewport(c.Root);
                bool draw=visible&&(force||c.PlotSequence!=snap.Sequence||(now-c.DrawnAt).TotalSeconds>=target.SampleInterval);
                if(draw)snap=store.Read(true,now);
                string status=Ui.Status(target,snap,now,target.SampleInterval);
                bool live=status=="已连接";
                bool pulse=visible&&c.WasVisible&&!force&&live&&c.Sequence>=0&&snap.Sequence>c.Sequence;
                c.WasVisible=visible;
                Ui.Usage(c.Root,collaboration.Usage(target,now,live));
                if(c.Name!=target.Name) {
                    c.Name=target.Name;Ui.Text(c.Root,"HostName",c.Name);
                    AutomationProperties.SetName(c.Root,c.Name+"，查看详情");
                }
                if (!live || force || c.Sequence != snap.Sequence || c.Status != status) {
                    string caption = SampleCaption(snap, now, live);
                    if (c.UpdatedText.Text != caption) c.UpdatedText.Text = caption;
                }
                if(c.Status!=status) {
                    c.Status=status;
                    var label=Ui.Find<TextBlock>(c.Root,"HostStatus");
                    label.Text=status;
                    label.SetResourceReference(TextBlock.ForegroundProperty,!target.Enabled?"Paused":live?"Positive":status=="正在连接"?"Accent":"Offline");
                }
                if(c.Message!=snap.Message){c.Message=snap.Message;System.Windows.Automation.AutomationProperties.SetHelpText(Ui.Find<TextBlock>(c.Root,"HostStatus"),c.Message);}
                var metrics=Ui.Find<StackPanel>(c.Root,"MetricsArea");
                double opacity=snap.Frame!=null&&!live?.55:1;
                if(metrics.Opacity!=opacity)metrics.Opacity=opacity;
                if(force||c.Sequence!=snap.Sequence){object f=snap.Frame;Ui.Model(c.Root,"CpuName",Ui.Str(f,"cpu_model"),f==null?"等待采样":"型号未提供");Ui.Text(c.Root,"HostIdentity",Ui.Str(f,"host")==""?target.Description:Ui.Str(f,"host"));System.Windows.Automation.AutomationProperties.SetHelpText(Ui.Find<TextBlock>(c.Root,"HostIdentity"),target.Description);Ui.Text(c.Root,"CpuValue",Ui.Metric(Ui.Get(f,"cpu")," %",0));Ui.Text(c.Root,"MemoryValue",Ui.Metric(Ui.Get(Ui.Get(f,"memory"),"available")," GiB"));Gpus(c,f);c.Sequence=snap.Sequence;}
                if(draw){
                    Ui.Trend(c.Cpu,snap,null,now,target.SampleInterval,pulse&&InViewport(c.Cpu));
                    foreach(var pair in c.Gpus)
                        Ui.Trend(pair.Value.Plot,snap,pair.Key,now,target.SampleInterval,pulse&&InViewport(pair.Value.Plot));
                    c.PlotSequence=snap.Sequence;c.DrawnAt=now;
                }
            }
            if(cards.Count>count) {
                var ids=new HashSet<string>(targets.Select(t=>t.Id));
                foreach(string removed in cards.Keys.Where(id=>!ids.Contains(id)).ToArray()) {
                    panel.Children.Remove(cards[removed].Root);cards.Remove(removed);
                }
            }
            Ui.Visible(Ui.Find<StackPanel>(window,"EmptyState"),count==0);
        }
        public void Focus(string id){Card card;if(id!=null&&cards.TryGetValue(id,out card))card.Root.Focus();}
    }
}
