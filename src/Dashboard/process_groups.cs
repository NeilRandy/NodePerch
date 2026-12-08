using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NodePerchApp {
    internal sealed class ProcessGroups {
        static readonly Dictionary<string,string> products=new Dictionary<string,string> {
            {"chrome","Chrome"},{"msedge","Microsoft Edge"},{"firefox","Firefox"},{"wechat","微信"},{"qq","QQ"},
            {"chatgpt","ChatGPT"},{"code","VS Code"},{"code-insiders","VS Code Insiders"},{"codex","Codex"},
            {"baidunetdisk","百度网盘"},{"gameviewer","GameViewer"},{"flclash","FlClash"},
            {"dingtalk","钉钉"},{"winword","Word"},{"excel","Excel"},{"powerpnt","PowerPoint"},
            {"mailmaster","网易邮箱大师"},{"haoyongbianqian","好用便签"},{"wps","WPS"},{"nodeperch","NodePerch"},{"everything","Everything"},{"translucenttb","TranslucentTB"}
        };
        sealed class Section {
            public DataRow Row;
            public string Key;
            public List<DataRow> Members;
            public int FirstPid,Category;
        }
        readonly DataTable source,display,summaries;
        readonly DataGrid grid;
        HashSet<string> expanded;
        string scope;
        internal ProcessIconCache IconCache {get;set;}
        public ProcessGroups(DataTable source,DataGrid grid) {
            this.source=source;
            this.grid=grid;
            summaries=source.Clone();
            display=source.Clone();
            display.Columns.Add("Position",typeof(int));
            foreach(string field in new[]{"Arrow","ActionLabel","GroupKey","DisplayName"})display.Columns.Add(field);
            display.Columns.Add("IsHeader",typeof(bool));
            display.Columns.Add("IsChild",typeof(bool));
            display.Columns.Add("IsCategory",typeof(bool)).DefaultValue=false;
            display.Columns.Add("NativeIcon",typeof(ImageSource));
            display.DefaultView.Sort="Position ASC";
            grid.ItemsSource=display.DefaultView;
            grid.LoadingRow+=(s,e)=>{
                var item=e.Row.Item as DataRowView;
                if(item!=null&&item.Row.Table==display&&DashboardView.SetCell(item.Row,"NativeIcon",
                    CachedIcon(item["IconIdentity"] as string,DateTime.UtcNow)))DashboardView.FinishRow(item.Row);
            };
            grid.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(Toggle));
            grid.ContextMenuOpening+=OpenProcessMenu;
        }
        ImageSource CachedIcon(string identity,DateTime now) {
            if(IconCache==null||String.IsNullOrEmpty(identity))return null;
            if(identity.IndexOf('|')<0)return IconCache.Get(identity,now);
            foreach(string id in identity.Split('|')){
                var icon=IconCache.Get(id,now);
                if(icon!=null)return icon;
            }
            return null;
        }
        static IEnumerable<DataGridRow> RealizedRows(DependencyObject visual) {
            var row=visual as DataGridRow;
            if(row!=null){if(row.IsVisible)yield return row;yield break;}
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(visual);i++)
                foreach(var child in RealizedRows(VisualTreeHelper.GetChild(visual,i)))yield return child;
        }
        internal void UpdateIcons(List<string> wanted,DateTime now) {
            if(IconCache==null||!grid.IsVisible)return;
            foreach(var container in RealizedRows(grid)) {
                var item=container.Item as DataRowView;
                if(item==null||item.Row.Table!=display||Equals(item["IsCategory"],true))continue;
                double top=container.TranslatePoint(new Point(0,0),grid).Y;
                if(top>=grid.ActualHeight||top+container.ActualHeight<=0)continue;
                var identity=item["IconIdentity"] as string;
                var icon=CachedIcon(identity,now);
                if(icon==null&&identity!=null&&wanted!=null) {
                    var candidate=identity.Split('|').FirstOrDefault(id=>IconCache.NeedsRequest(id,now,true));
                    if(candidate!=null)wanted.Add(candidate);
                }
                if(DashboardView.SetCell(item.Row,"NativeIcon",icon))DashboardView.FinishRow(item.Row);
            }
        }
        void OpenProcessMenu(object sender,ContextMenuEventArgs e) {
            var origin=e.OriginalSource as DependencyObject;
            var row=origin==null?null:ItemsControl.ContainerFromElement(grid,origin) as DataGridRow;
            bool keyboard=e.CursorLeft<0 && e.CursorTop<0;
            if(row==null && keyboard && origin==grid)
                row=grid.ItemContainerGenerator.ContainerFromItem(grid.CurrentItem) as DataGridRow;
            var item=row==null?null:row.Item as DataRowView;
            if(item==null||Equals(item["IsHeader"],true)||Equals(item["IsCategory"],true)||!(item["PID"] is int))return;

            // Rows can be recycled by the next sample while the menu is open.
            string pid=((int)item["PID"]).ToString(CultureInfo.InvariantCulture);
            var window=Window.GetWindow(grid);
            var menu=new ContextMenu{Resources=window.Resources,PlacementTarget=row,
                Placement=keyboard?PlacementMode.Bottom:PlacementMode.MousePoint};
            var copy=new MenuItem{Header="复制 PID "+pid};
            copy.Click+=(s,args)=>{
                try{System.Windows.Forms.Clipboard.SetDataObject(pid,true,5,20);}
                catch(System.Runtime.InteropServices.ExternalException){
                    MessageBox.Show(window,"剪贴板正被占用，请稍后再复制。","NodePerch",MessageBoxButton.OK,MessageBoxImage.Information);
                }
            };
            menu.Items.Add(copy);
            e.Handled=true;
            menu.IsOpen=true;
        }
        void Toggle(object sender,RoutedEventArgs e) {
            var button=e.OriginalSource as Button;
            var row=button==null?null:button.DataContext as DataRowView;
            if(expanded==null||row==null||row.Row.Table!=display||!Equals(row["IsHeader"],true))return;
            string key=scope+(string)row["GroupKey"];
            if(!expanded.Remove(key))expanded.Add(key);
            Refresh(expanded,scope);
            e.Handled=true;
        }
        public void Refresh(HashSet<string> expansion,string scope) {
            DateTime now=DateTime.UtcNow;
            this.expanded=expansion;
            this.scope=scope;
            bool categorized=source.DefaultView.Sort.StartsWith("Name ",StringComparison.Ordinal);
            var sections=new List<Section>();
            var buckets=new Dictionary<string,Section>();
            foreach(DataRowView item in source.DefaultView) {
                var row=item.Row;
                string key=ProcessIconConverter.ProductKey((string)row["Name"]);
                if(!products.ContainsKey(key)){sections.Add(new Section{Row=row,FirstPid=(int)row["PID"],Category=categorized?Category(key,row):0});continue;}
                Section section;
                if(!buckets.TryGetValue(key,out section)){
                    section=new Section{Key=key,Row=row,FirstPid=(int)row["PID"],Members=new List<DataRow>()};
                    buckets.Add(key,section);
                    sections.Add(section);
                }
                section.Members.Add(row);
                section.FirstPid=Math.Min(section.FirstPid,(int)row["PID"]);
            }
            foreach(var section in buckets.Values)if(section.Members.Count>1)section.Row=Summary(section);
            var sort=source.DefaultView.Sort.Split(',').Select(part=>part.Trim().Split(' ')).ToArray();
            sections.Sort((a,b)=>{
                int categoryOrder=a.Category.CompareTo(b.Category);
                if(categoryOrder!=0)return categoryOrder;
                foreach(var term in sort){
                    string field=term[0];
                    int order=field=="PID"?a.FirstPid.CompareTo(b.FirstPid):Compare(a.Row[field],b.Row[field]);
                    if(order!=0)return term.Length>1&&term[1]=="DESC"?-order:order;
                }
                return a.FirstPid.CompareTo(b.FirstPid);
            });
            int pos=0;
            var seen=new HashSet<string>();
            int lastCategory=-1;
            foreach(var section in sections) {
                if(categorized&&lastCategory!=section.Category){
                    lastCategory=section.Category;
                    string id="category:"+lastCategory;
                    var title=display.Rows.Find(id)??display.NewRow();
                    DashboardView.SetCell(title,"Identity",id);
                    DashboardView.SetCell(title,"IsCategory",true);
                    DashboardView.SetCell(title,"IsHeader",false);
                    DashboardView.SetCell(title,"IsChild",false);
                    DashboardView.SetCell(title,"Position",pos++);
                    DashboardView.SetCell(title,"DisplayName",categoryNames[lastCategory]);
                    DashboardView.FinishRow(title);
                    seen.Add(id);
                }
                bool header=section.Members!=null&&section.Members.Count>1;
                bool open=header&&expanded.Contains(scope+section.Key);
                Write(section.Row,pos++,header?section:null,false,open,seen,now);
                if(open)foreach(var row in section.Members)Write(row,pos++,null,true,false,seen,now);
            }
            for(int i=display.Rows.Count-1;i>=0;i--)if(!seen.Contains((string)display.Rows[i]["Identity"]))display.Rows.RemoveAt(i);
        }
        static readonly string[] categoryNames={"应用和计算任务","其他进程","后台进程"};
        static readonly HashSet<string> applications=new HashSet<string>{
            "taskmgr","mstsc","explorer","systemsettings","cmd","powershell","wsl",
            "matlab","blender","ffmpeg","julia","rstudio"
        };
        static readonly HashSet<string> background=new HashSet<string>{
            "dwm","xorg","gnome-shell","defender","msedgewebview2","nvdisplay.container","crashpad_handler","onedrive.sync.service"
        };
        static int Category(string key,DataRow row){
            if(applications.Contains(key)||ProcessIconConverter.IsPython(key))return 0;
            if(background.Contains(key)||ProcessIconConverter.IsSystem(key))return 2;
            return Equals(row["Kind"],"计算")?0:1;
        }
        static int Compare(object a,object b) {
            if(Equals(a,b))return 0;
            if(a==DBNull.Value)return -1;
            if(b==DBNull.Value)return 1;
            var text=a as string;
            return text==null?((IComparable)a).CompareTo(b):StringComparer.CurrentCultureIgnoreCase.Compare(text,(string)b);
        }
        DataRow Summary(Section section) {
            string id="group:"+section.Key;
            var row=summaries.Rows.Find(id);
            if(row==null){
                row=summaries.NewRow();
                row["Identity"]=id;
                summaries.Rows.Add(row);
            }
            row["Name"]=section.Key;
            row["IconIdentity"]=String.Join("|",section.Members.Where(member=>!member.IsNull("IconIdentity"))
                .OrderByDescending(member=>String.Equals((string)member["Name"],section.Key,StringComparison.OrdinalIgnoreCase)||
                    String.Equals((string)member["Name"],section.Key+".exe",StringComparison.OrdinalIgnoreCase))
                .ThenBy(member=>(int)member["PID"]).Select(member=>(string)member["IconIdentity"]).Take(3));
            if((string)row["IconIdentity"]=="")row["IconIdentity"]=DBNull.Value;
            var kinds=section.Members.Select(r=>r["Kind"]).Distinct().ToArray();
            row["Kind"]=kinds.Length==1?kinds[0]:"混合";
            foreach(string field in new[]{"MemoryMiB","CPU","Ratio"}){
                row[field]=section.Members.All(r=>!r.IsNull(field))?(object)section.Members.Sum(r=>(double)r[field]):DBNull.Value;
            }
            row["MemoryKnown"]=row.IsNull("MemoryMiB")?0:1;
            row["CpuKnown"]=row.IsNull("CPU")?0:1;
            row["CpuText"]=row.IsNull("CPU")?"—":Ui.Metric(row["CPU"]);
            row["RatioText"]=row.IsNull("Ratio")?"—":Ui.Metric(row["Ratio"]," %");
            row["MemoryText"]=row.IsNull("MemoryMiB")?"—":Ui.Metric(row["MemoryMiB"],"",0);
            return row;
        }
        void Write(DataRow data,int position,Section header,bool child,bool open,HashSet<string> seen,DateTime now) {
            string id=(string)data["Identity"];
            seen.Add(id);
            var row=display.Rows.Find(id)??display.NewRow();
            DashboardView.SetCell(row,"NativeIcon",CachedIcon(data["IconIdentity"] as string,now));
            foreach(DataColumn field in source.Columns)DashboardView.SetCell(row,field.ColumnName,data[field.Ordinal]);
            DashboardView.SetCell(row,"Position",position);
            DashboardView.SetCell(row,"IsChild",child);
            DashboardView.SetCell(row,"IsHeader",header!=null);
            DashboardView.SetCell(row,"GroupKey",header==null?null:header.Key);
            DashboardView.SetCell(row,"Arrow",header==null?"":open?"▾":"▸");
            DashboardView.SetCell(row,"ActionLabel",header==null?"":(open?"收起":"展开")+products[header.Key]+"进程");
            DashboardView.SetCell(row,"DisplayName",header==null?data["Name"]:products[header.Key]+" ("+header.Members.Count+")");
            DashboardView.FinishRow(row);
        }
    }
}
