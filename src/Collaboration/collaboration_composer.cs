using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NodePerchCollaboration;

namespace NodePerchApp {
    internal sealed class CollaborationComposer {
        readonly TextBox editor;
        readonly Button chip,send;
        readonly ListBox candidates;
        readonly FrameworkElement panel,noMatch;
        readonly TextBlock placeholder;
        static bool shortcutShown;
        bool canSend;
        readonly string me;
        RoomState room;
        string selectedRoom,selectedName,query;
        int trigger=-1;
        bool changing;
        public string Recipient {get;private set;}
        public string RecipientName {get{return selectedName;}}
        public string RecipientRoom {get{return selectedRoom;}}

        public CollaborationComposer(FrameworkElement root,string me){
            this.me=me;
            editor=Ui.Find<TextBox>(root,"CollabText");chip=Ui.Find<Button>(root,"CollabMentionChip");
            panel=Ui.Find<FrameworkElement>(root,"CollabMentions");candidates=Ui.Find<ListBox>(root,"CollabCandidates");
            send=Ui.Find<Button>(root,"CollabSend");placeholder=Ui.Find<TextBlock>(root,"CollabPlaceholder");noMatch=Ui.Find<FrameworkElement>(root,"CollabNoMatch");
            editor.TextChanged+=(s,e)=>{ShowPlaceholder();SetCanSend(canSend);UpdateQuery();};
            editor.SelectionChanged+=(s,e)=>UpdateQuery();
            editor.GotKeyboardFocus+=(s,e)=>{
                if(!shortcutShown&&editor.Text.Length==0){shortcutShown=true;placeholder.Text="回车发送 · Shift+回车换行";}
                UpdateQuery();
            };
            editor.LostKeyboardFocus+=(s,e)=>{ShowPlaceholder();Dismiss();};
            chip.Click+=(s,e)=>{SelectRecipient(null,null,null);editor.Focus();};
            candidates.PreviewMouseLeftButtonDown+=(s,e)=>{
                var row=ItemsControl.ContainerFromElement(candidates,e.OriginalSource as DependencyObject) as ListBoxItem;
                if(row==null)return;
                Accept(row.Content as Candidate);e.Handled=true;
            };
        }
        void ShowPlaceholder(){placeholder.Text="写留言…  @ 提醒成员";Ui.Visible(placeholder,editor.Text.Length==0);}
        public void SetCanSend(bool value){canSend=value;send.IsEnabled=value&&!String.IsNullOrWhiteSpace(editor.Text);}
        public void SelectRecipient(string id,string name,string roomId){
            Recipient=id??"";selectedName=name;selectedRoom=roomId;
            chip.Content="@"+name+"  ×";
            System.Windows.Automation.AutomationProperties.SetName(chip,"移除提醒对象 "+name);
            Ui.Visible(chip,Recipient.Length>0);
        }
        public void UpdateRoom(RoomState state){
            if(ReferenceEquals(state,room))return;
            room=state;
            if(state!=null&&!String.IsNullOrEmpty(Recipient)&&selectedRoom!=state.roomId)SelectRecipient(null,null,null);
            if(panel.Visibility==Visibility.Visible)UpdateMatches();
        }
        public bool CanAddress(){
            return String.IsNullOrEmpty(Recipient)||(room!=null&&room.members.Any(m=>m.id==Recipient));
        }
        public bool Dismiss(){
            bool open=panel.Visibility==Visibility.Visible;
            Ui.Visible(panel,false);trigger=-1;query=null;return open;
        }
        void UpdateQuery(){
            if(changing||!editor.IsKeyboardFocused||editor.SelectionLength!=0||room==null){Dismiss();return;}
            string value=editor.Text;
            int end=editor.CaretIndex,start=end;
            while(start>0&&value[start-1]!='@'&&!Char.IsWhiteSpace(value[start-1]))start--;
            if(start==0||value[start-1]!='@'){Dismiss();return;}
            int at=start-1;
            if(at>0&&value[at-1]<128&&(Char.IsLetterOrDigit(value[at-1])||"._-".Contains(value[at-1]))){Dismiss();return;}
            string prefix=value.Substring(start,end-start);
            if(trigger==at&&query==prefix)return;
            trigger=at;query=prefix;UpdateMatches();
        }
        void UpdateMatches(){
            var matches=(room==null?Enumerable.Empty<Member>():room.members.Where(m=>m.id!=me))
                .Where(m=>(m.name??"").IndexOf(query??"",StringComparison.CurrentCultureIgnoreCase)>=0)
                .Select(m=>new Candidate{Id=m.id,Name=m.name,Suffix=room.members.Any(other=>other.id!=m.id&&other.name==m.name)
                    ?" · "+m.id.Substring(0,Math.Min(8,m.id.Length)):""}).ToArray();
            var previous=candidates.SelectedValue as Candidate;
            candidates.ItemsSource=matches;
            candidates.SelectedItem=matches.FirstOrDefault(m=>previous!=null&&m.Id==previous.Id)??matches.FirstOrDefault();
            Ui.Visible(noMatch,matches.Length==0);Ui.Visible(panel,true);
        }
        public bool HandleKey(Key key){
            if(panel.Visibility!=Visibility.Visible){
                if(key==Key.Back&&editor.CaretIndex==0&&editor.SelectionLength==0&&!String.IsNullOrEmpty(Recipient)){
                    SelectRecipient(null,null,null);return true;
                }
                return false;
            }
            if(key==Key.Enter){Accept(candidates.SelectedItem as Candidate);return true;}
            if(key!=Key.Down&&key!=Key.Up)return false;
            int index=candidates.SelectedIndex+(key==Key.Down?1:-1);
            if(candidates.Items.Count>0){candidates.SelectedIndex=Math.Max(0,Math.Min(index,candidates.Items.Count-1));candidates.ScrollIntoView(candidates.SelectedItem);}
            return true;
        }
        void Accept(Candidate person){
            if(person==null||trigger<0||room==null)return;
            int start=trigger,length=query.Length+1;
            changing=true;
            try{
                editor.Select(start,length);editor.SelectedText="";editor.CaretIndex=start;
                SelectRecipient(person.Id,person.Name,room.roomId);Dismiss();
            }finally{changing=false;}
        }
        public sealed class Candidate {public string Id;public string Name{get;set;}public string Suffix{get;set;}public string Label{get{return Name+Suffix;}}}
    }
}
