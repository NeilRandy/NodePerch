using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NodePerchCollaboration;

namespace NodePerchApp {
    public sealed class CollaborationView {
        readonly DashboardController app;readonly CollaborationHub hub;readonly CollaborationLink link;
        public readonly FrameworkElement Root;
        public readonly HostTarget Target;
        internal sealed class Draft {
            public string Message,Recipient,RecipientName,RecipientRoom,SubmittedRecipient,Note,Minutes,SubmittedOperation,SubmittedText,FeedbackArea;
            public long SubmittedSequence;
        }
        readonly CollaborationComposer mentions;
        string renderedRoom;
        long renderedThrough=-1;
        public int Page {get{return Find<TabControl>("CollabPages").SelectedIndex;}set{Find<TabControl>("CollabPages").SelectedIndex=value;}}
        RoomState lastState;DateTime lastReceived;double serverNow;
        string queueSignature=null,messageSignature,theme="",feedbackArea="CollabFeedback";
        long eventSequence=-1,submittedSequence;string submittedOperation="",submittedText="",submittedRecipient="";
        bool requestOpen,showActivity,composing,imeEnterHeld,syncingSettings;int messageGeneration, motionEpoch;
        string SuggestedName {get{return String.IsNullOrWhiteSpace(link.Options.Name)?hub.Settings.DefaultName??"":link.Options.Name;}}
        readonly Dictionary<long,FrameworkElement> messageRows=new Dictionary<long,FrameworkElement>();
        internal CollaborationView(DashboardController app,HostTarget target,Draft draft) {
            this.app=app;Target=target;hub=app.Collaboration;link=hub.Link(target);
            Root=(FrameworkElement)Product.LoadView("collaboration.xaml");
            var cancel=new Button{Name="CollabCancel",Content="取消排队",FontSize=13,MinHeight=32,Padding=new Thickness(8,3,8,3)}; cancel.SetResourceReference(FrameworkElement.StyleProperty,"CollabQuietAction");
            cancel.SetResourceReference(Control.ForegroundProperty,"CoopMuted");
            Root.RegisterName(cancel.Name,cancel);
            mentions=new CollaborationComposer(Root,hub.Settings.ClientId);
            if(draft!=null){
                Box("CollabText").Text=draft.Message;mentions.SelectRecipient(draft.Recipient,draft.RecipientName,draft.RecipientRoom);submittedRecipient=draft.SubmittedRecipient;
                Box("CollabRequestNote").Text=draft.Note;Box("CollabMinutes").Text=draft.Minutes;
                submittedSequence=draft.SubmittedSequence;submittedOperation=draft.SubmittedOperation;submittedText=draft.SubmittedText;feedbackArea=draft.FeedbackArea;
            }
            Find<Button>("CollabClose").Click+=(s,e)=>app.HideCollaboration(true);
            Box("CollabName").Text=SuggestedName;Box("CollabDirectory").Text=link.Options.Directory;
            SyncSettings();Find<TabControl>("CollabPages").SelectedIndex=link.Options.Enabled?0:2;
            Find<UiSwitch>("CollabEnabled").Checked+=(s,e)=>ToggleSetting(true);
            Find<UiSwitch>("CollabEnabled").Unchecked+=(s,e)=>ToggleSetting(true);
            Find<UiSwitch>("CollabNotify").Checked+=(s,e)=>ToggleSetting(false);
            Find<UiSwitch>("CollabNotify").Unchecked+=(s,e)=>ToggleSetting(false);
            Find<UiDisclosure>("CollabConnection").Expanded+=(s,e)=>{
                Box("CollabName").Text=SuggestedName;Box("CollabDirectory").Text=link.Options.Directory;
                Visible("CollabSavedName",false);
            };
            Find<UiDisclosure>("CollabConnection").Collapsed+=(s,e)=>{
                Visible("CollabSavedName",true);
                var connection=Find<UiDisclosure>("CollabConnection");var header=connection.Template==null?null:connection.Template.FindName("PART_Header",connection) as System.Windows.Controls.Primitives.ToggleButton;
                if(header!=null&&connection.IsVisible)header.Focus();
            };
            Bind("CollabDiscard","CollabConnectionFeedback",()=>{ClearFeedback();Find<UiDisclosure>("CollabConnection").IsExpanded=false;});
            Bind("CollabApply","CollabConnectionFeedback",()=>{
                CollaborationHub.ValidateConnection(Box("CollabName").Text,Box("CollabDirectory").Text);
                Configure(Box("CollabName").Text,Box("CollabDirectory").Text,link.Options.Enabled,link.Options.Notify);
                Find<UiDisclosure>("CollabConnection").IsExpanded=false;
                if(link.Options.Enabled)Find<TabControl>("CollabPages").SelectedIndex=0;
            });
            Bind("CollabRequest","CollabFeedback",()=>{requestOpen=true;Box("CollabMinutes").Focus();});
            Bind("CollabRequestBack","CollabFeedback",()=>{requestOpen=false;});
            Bind("CollabRequestSubmit","CollabFeedback",()=>{
                int minutes;if(!Int32.TryParse(Box("CollabMinutes").Text,out minutes)||minutes<1||minutes>1440)throw new ArgumentException("请输入 1 到 1440 分钟的预计使用时长。");
                Submit("request",Box("CollabRequestNote").Text,minutes,"");
            });
            Bind("CollabStart","CollabFeedback",()=>Submit("start","",60,""));
            Bind("CollabFinish","CollabFeedback",()=>Submit("finish","",60,""));
            Bind("CollabCancel","CollabFeedback",()=>Submit("cancel","",60,""));
            Bind("CollabSend","CollabMessageFeedback",()=>{
                if(String.IsNullOrWhiteSpace(Box("CollabText").Text))throw new ArgumentException("请先填写留言。");
                if(!mentions.CanAddress())throw new ArgumentException("提醒的成员已离开房间，请移除或重新选择。");
                submittedRecipient=mentions.Recipient??"";Submit("message",Box("CollabText").Text,60,submittedRecipient);
            });
            var composer=Box("CollabText");
            composer.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,new TextCompositionEventHandler((s,e)=>composing=true),true);
            composer.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent,new TextCompositionEventHandler((s,e)=>composing=true),true);
            composer.AddHandler(TextCompositionManager.PreviewTextInputEvent,new TextCompositionEventHandler((s,e)=>{
                if(composing&&Keyboard.IsKeyDown(Key.Enter))imeEnterHeld=true;composing=false;
            }),true);
            // IME-owned keys must reach the editor. A held candidate-confirmation key cannot send on repeat.
            composer.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.ImeProcessed){if(e.ImeProcessedKey==Key.Enter)imeEnterHeld=true;return;}
                if(composing){if(e.Key==Key.Enter)imeEnterHeld=true;return;}
                if(imeEnterHeld&&e.Key==Key.Enter){e.Handled=true;return;}
                if(e.KeyboardDevice.Modifiers==ModifierKeys.None&&mentions.HandleKey(e.Key)){e.Handled=true;if(e.Key==Key.Enter)imeEnterHeld=true;return;}
                if(e.Key!=Key.Enter||e.KeyboardDevice.Modifiers!=ModifierKeys.None)return;
                e.Handled=true;
                if(imeEnterHeld||e.IsRepeat||!Find<Button>("CollabSend").IsEnabled||String.IsNullOrWhiteSpace(composer.Text))return;
                Find<Button>("CollabSend").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            composer.AddHandler(Keyboard.PreviewKeyUpEvent,new KeyEventHandler((s,e)=>{
                if(e.Key==Key.Enter||e.Key==Key.ImeProcessed)imeEnterHeld=false;
            }),true);
            composer.LostKeyboardFocus+=(s,e)=>{composing=false;imeEnterHeld=false;};
            Find<Button>("CollabNewMessages").Click+=(s,e)=>ScrollLatest();
            Find<Button>("CollabMore").Click+=(s,e)=>ShowMessageMenu();
            Find<ScrollViewer>("CollabMessageScroll").ScrollChanged+=(s,e)=>{var scroll=Find<ScrollViewer>("CollabMessageScroll");if(scroll.ScrollableHeight-scroll.VerticalOffset<8){Visible("CollabNewMessages",false);ReadVisibleMessages();}};
            Find<ScrollViewer>("CollabMessageScroll").SizeChanged+=(s,e)=>SizeMessages();
            Root.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape&&!composing){
                    if(mentions.Dismiss()){e.Handled=true;return;}
                    if(Find<TabControl>("CollabPages").SelectedIndex==2&&Find<UiDisclosure>("CollabConnection").IsExpanded){Find<UiDisclosure>("CollabConnection").IsExpanded=false;ClearFeedback();Refresh();}
                    else if(Find<TabControl>("CollabPages").SelectedIndex==0&&requestOpen){requestOpen=false;Refresh();}else app.HideCollaboration(true);e.Handled=true;
                }
            };
            var pages=Find<TabControl>("CollabPages");
            pages.SelectionChanged+=(s,e)=>{
                if(!ReferenceEquals(e.Source,pages))return;
                Visible("CollabMore",Page==1);
                if(Page==1)Refresh(false);
            };
            if(!IdentityReady)Find<UiDisclosure>("CollabConnection").IsExpanded=true;
            Refresh();
        }
        internal Draft SaveDraft(){
            return new Draft{Message=Box("CollabText").Text,Recipient=mentions.Recipient,RecipientName=mentions.RecipientName,RecipientRoom=mentions.RecipientRoom,SubmittedRecipient=submittedRecipient,
                Note=Box("CollabRequestNote").Text,Minutes=Box("CollabMinutes").Text,SubmittedSequence=submittedSequence,SubmittedOperation=submittedOperation,SubmittedText=submittedText,FeedbackArea=feedbackArea};
        }
        T Find<T>(string name) where T:class {return Ui.Find<T>(Root,name);}
        TextBox Box(string name){return Find<TextBox>(name);}
        void ClearFeedback(){link.Feedback="";link.FeedbackKind="info";}
        bool IdentityReady {get{try{CollaborationHub.ValidateConnection(link.Options.Name,link.Options.Directory);return true;}catch(ArgumentException){return false;}}}
        void SyncSettings(){
            syncingSettings=true;
            try{Find<UiSwitch>("CollabEnabled").IsChecked=link.Options.Enabled;Find<UiSwitch>("CollabNotify").IsChecked=link.Options.Notify;}
            finally{syncingSettings=false;}
            bool editable=app.Targets.Contains(Target)&&hub.Error=="";
            Visible("CollabSwitches",IdentityReady);Find<UiSwitch>("CollabEnabled").IsEnabled=editable&&IdentityReady;
            Find<UiSwitch>("CollabNotify").IsEnabled=editable&&link.Options.Enabled;
            Find<Button>("CollabApply").IsEnabled=editable;
            Ui.Text(Root,"CollabSavedName",String.IsNullOrWhiteSpace(link.Options.Name)?"尚未设置昵称":link.Options.Name);
        }
        void Configure(string name,string directory,bool enabled,bool notify){
            if(!app.Targets.Contains(Target))throw new InvalidOperationException("主机已移除，无法保存设置。");
            var before=link.Options;
            hub.Configure(Target,name,directory,enabled,notify);
            var after=link.Options;
            bool changed=before.Name!=after.Name||before.Directory!=after.Directory;
            if(before.Directory!=after.Directory){lastState=null;queueSignature=null;eventSequence=-1;messageSignature=null;}
            if(before.Enabled!=after.Enabled||(changed&&(before.Enabled||after.Enabled))){app.Monitor.Reconnect(Target);}
            ClearFeedback();SyncSettings();
        }
        void ToggleSetting(bool enable){
            if(syncingSettings)return;
            feedbackArea="CollabSettingsFeedback";
            try{
                bool value=Find<UiSwitch>(enable?"CollabEnabled":"CollabNotify").IsChecked==true;
                if(enable&&value&&!IdentityReady){SyncSettings();return;}
                Configure(link.Options.Name,link.Options.Directory,enable?value:link.Options.Enabled,enable?link.Options.Notify:value);
                if(enable&&value)Find<TabControl>("CollabPages").SelectedIndex=0;
            }catch(Exception ex){SyncSettings();link.Feedback=ex.Message;link.FeedbackKind="error";}
            Refresh();
        }
        void Visible(string name,bool value){var element=Find<FrameworkElement>(name);bool reveal=value&&element.Visibility!=Visibility.Visible;Ui.Visible(element,value);if(reveal&&name=="CollabRequestForm")UiMotion.For(app.Window).Reveal(element);}
        void Bind(string name,string area,Action action){Find<Button>(name).Click+=(s,e)=>{
            feedbackArea=area;try{action();}catch(Exception ex){link.Feedback=ex.Message;link.FeedbackKind="error";}Refresh();
            if(name=="CollabRequest"&&requestOpen){Box("CollabMinutes").BringIntoView();Box("CollabMinutes").Focus();}
        };}
        void Submit(string op,string text,int minutes,string to){var command=hub.Submit(Target,op,text,minutes,to);submittedSequence=command.seq;submittedOperation=op;submittedText=text;}
        void ChangeFilter(bool value){showActivity=value;eventSequence=-1;Refresh();}
        void ShowMessageMenu(){
            var button=Find<Button>("CollabMore");var menu=new ContextMenu{Resources=app.Window.Resources,PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            var filter=new MenuItem{Header="显示系统动态",IsCheckable=true,IsChecked=showActivity};
            filter.Click+=(s,e)=>ChangeFilter(filter.IsChecked);
            menu.Items.Add(filter);
            var displayed=lastState;
            long floor=displayed==null?0:link.Options.MessageFloor(displayed.roomId);
            var clear=new MenuItem{Header="清空本机显示",IsEnabled=displayed!=null&&displayed.events.Any(x=>x.id>floor)};
            var restore=new MenuItem{Header="恢复历史显示",IsEnabled=floor>0};
            Action<bool> apply=hide=>{feedbackArea="CollabMessageFeedback";try{if(!app.Targets.Contains(Target))throw new InvalidOperationException("主机已移除，无法保存设置。");if(hide)hub.ClearMessages(Target,displayed);else hub.RestoreMessages(Target);eventSequence=-1;messageSignature=null;ClearFeedback();Visible("CollabNewMessages",false);}catch(Exception ex){link.Feedback=ex.Message;link.FeedbackKind="error";}Refresh();};
            clear.Click+=(s,e)=>apply(true);restore.Click+=(s,e)=>apply(false);
            menu.FontSize=13;menu.Items.Add(clear);menu.Items.Add(restore);
            foreach(MenuItem item in menu.Items){item.FontSize=13;item.Padding=new Thickness(8,4,5,4);}
            clear.Margin=new Thickness(0,3,0,0);
            menu.Closed+=(s,e)=>{if(ReferenceEquals(button.ContextMenu,menu))button.ContextMenu=null;};button.ContextMenu=menu;menu.IsOpen=true;
        }
        void ScrollLatest(){Find<ScrollViewer>("CollabMessageScroll").ScrollToEnd();Visible("CollabNewMessages",false);}
        void ApplyTheme(){
            string effective=DashboardTheme.Apply(app.Window,app.Settings.Theme);if(theme==effective)return;theme=effective;
            Root.Resources["CoopMuted"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#B6A6BE":"#586A62"));
            Root.Resources["CoopIncoming"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#3A3040":"#E9EEEB"));
            Root.Resources["CoopOutgoing"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#60466F":"#CFE8DA"));
            Root.Resources["CoopOnlineSurface"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#21372C":"#E3F0E7"));
            Root.Resources["CoopOnlineText"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#B1D8BA":"#246443"));
            Root.Resources["CoopOfflineSurface"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#43242E":"#FBE7E9"));
            Root.Resources["CoopOfflineText"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme=="dark"?"#FFB8C0":"#A92E42"));
        }
        static string Presence(RoomState state,string id,double now,bool live){if(!live)return "未同步";var m=state.members.FirstOrDefault(x=>x.id==id);return m!=null&&now-m.seen<45?"在线":"离线";}
        void UpdatePresence(Border badge,string status){
            string tone=status=="在线"?"CoopOnline":status=="离线"?"CoopOffline":"";
            badge.SetResourceReference(Border.BackgroundProperty,tone==""?"Track":tone+"Surface");
            var text=(TextBlock)badge.Child;text.Text=status;text.SetResourceReference(TextBlock.ForegroundProperty,tone==""?"CoopMuted":tone+"Text");
            System.Windows.Automation.AutomationProperties.SetHelpText(badge,status=="离线"?"近期未收到此成员的在线记录，使用登记仍保留。":status=="未同步"?"连接恢复后确认成员的在线状态。":"此成员近期保持协作连接。");
            System.Windows.Automation.AutomationProperties.SetName(badge,"成员状态："+status);
        }
        Border PresenceLabel(string status){var badge=new Border{Child=new TextBlock{FontSize=12},Tag="presence"};badge.SetResourceReference(FrameworkElement.StyleProperty,"PresenceBadge");UpdatePresence(badge,status);return badge;}
        public void Refresh(){Refresh(true);}
        internal void Refresh(bool animateMessages){
            if(!animateMessages)motionEpoch++;
            ApplyTheme();SyncSettings();DateTime at;long revision;var e=link.Read(out at,out revision);
            bool attached=app.Targets.Contains(Target);
            bool live=attached&&Target.Enabled&&link.Options.Enabled&&e!=null&&e.state!=null&&String.IsNullOrEmpty(e.error)&&(DateTime.UtcNow-at).TotalSeconds<15;
            if(e!=null&&e.state!=null&&String.IsNullOrEmpty(e.error)){
                if(lastState==null||lastState.roomId!=e.state.roomId){queueSignature=null;eventSequence=-1;messageSignature=null;}
                lastState=e.state;lastReceived=at;serverNow=e.now;
            }
            string status=hub.Error!=""?hub.Error:!attached?"主机已移除":!link.Options.Enabled?"请在设置中启用协作":!Target.Enabled?"监控已暂停":e==null?"正在连接协作房间…":!String.IsNullOrEmpty(e.error)?"协作不可用："+e.error:!live?"协作未同步":"";
            Ui.Text(Root,"CollabSettingsError",hub.Error);Visible("CollabSettingsError",!String.IsNullOrEmpty(hub.Error));
            Ui.Text(Root,"CollabChatStatus",status);Visible("CollabChatStatus",status!="");
            var reply=link.LastReply;
            if(submittedSequence>0&&reply!=null&&reply.seq==submittedSequence){
                if(reply.ok){if(submittedOperation=="message"&&Box("CollabText").Text==submittedText&&(mentions.Recipient??"")==submittedRecipient){Box("CollabText").Clear();mentions.SelectRecipient(null,null,null);}
                    if(submittedOperation=="request"){requestOpen=false;Box("CollabRequestNote").Clear();}}
                submittedSequence=0;
            }
            var state=lastState;string me=hub.Settings.ClientId;bool pending=link.Pending()!=null;
            if(pending&&String.IsNullOrEmpty(link.Feedback)){link.Feedback="正在核对上一项操作，请稍候。";link.FeedbackKind="info";}
            int position=state==null?-1:state.queue.FindIndex(t=>t.id==me);
            bool owns=state!=null&&state.owner!=null&&state.owner.id==me,offered=state!=null&&state.owner==null&&position==0;
            mentions.UpdateRoom(state);
            bool accept = live && hub.CanAccept(Target, DateTime.UtcNow);
            SetDot("CollabOfferDot","CollabRoomTab",accept,"排队","排队，轮到你接受使用");
            if (!app.IsOverview && ReferenceEquals(app.ActiveTarget,Target)) app.ShowOfferIndicator(accept);
            UpdateUnread();
            Visible("CollabQueueSection",state!=null&&state.queue.Count>0);
            bool canRequest=!owns&&position<0;
            if(!canRequest)requestOpen=false;
            SetAction("CollabRequest",canRequest&&!requestOpen,live&&!pending);
            SetAction("CollabStart",offered,accept);SetAction("CollabFinish",owns,live&&!pending);SetAction("CollabCancel",position>=0,live&&!pending);
            Visible("CollabRequestForm",requestOpen);Find<Button>("CollabRequestSubmit").IsEnabled=live&&!pending;
            mentions.SetCanSend(live&&!pending);
            var command=link.Pending();
            bool timedOut=link.ConfirmationTimedOut(DateTime.UtcNow);
            string activeFeedback=timedOut?(command.op=="message"?"CollabMessageFeedback":"CollabFeedback"):feedbackArea;
            foreach(var action in new[]{new[]{"CollabSend","message","发送","发送中…"},new[]{"CollabRequestSubmit","request","提交申请","提交中…"},new[]{"CollabStart","start","接受使用","确认中…"},new[]{"CollabFinish","finish","结束使用","结束中…"},new[]{"CollabCancel","cancel","取消排队","取消中…"}})
                Find<Button>(action[0]).Content=command!=null&&command.op==action[1]?(timedOut?"等待确认":action[3]):action[2];
            foreach(string name in new[]{"CollabFeedback","CollabMessageFeedback","CollabSettingsFeedback","CollabConnectionFeedback"}){
                bool show=name==activeFeedback&&!String.IsNullOrEmpty(link.Feedback)&&link.FeedbackKind!="success"&&!(name=="CollabMessageFeedback"&&link.FeedbackKind!="error");Visible(name,show);
                if(show){Ui.Text(Root,name,link.Feedback);Find<TextBlock>(name).SetResourceReference(TextBlock.ForegroundProperty,link.FeedbackKind=="error"?"Warning":link.FeedbackKind=="success"?"Positive":"CoopMuted");}
            }
            double now=serverNow+(live?Math.Max(0,(DateTime.UtcNow-lastReceived).TotalSeconds):0);
            Visible("CollabOwnerPresence",state!=null&&state.owner!=null);
            if(state!=null&&state.owner!=null)UpdatePresence(Find<Border>("CollabOwnerPresence"),Presence(state,state.owner.id,now,live));
            bool waiting=state!=null&&state.owner==null&&state.queue.Count>0;
            string icon=!live?"IconInfo":owns?"IconCheck":state.owner!=null?"SeatOccupied":waiting?"SeatWaiting":"SeatEmpty";
            string foreground=!live?"CoopMuted":waiting?"Warning":state.owner!=null?"Accent":"CoopOnlineText";
            string background=!live||waiting?"Track":state.owner!=null?"Selection":"CoopOnlineSurface";
            var glyph=Find<System.Windows.Shapes.Path>("CollabStateIcon");
            if(!Equals(glyph.Tag,icon)){
                glyph.Tag=icon;
                glyph.SetResourceReference(System.Windows.Shapes.Path.DataProperty,icon);
                glyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,foreground);
                Find<Border>("CollabStateTile").SetResourceReference(Border.BackgroundProperty,background);
            }
            string owner=state!=null&&state.owner!=null?(owns?"你":state.owner.name)+"正在使用":"无人登记";
            string title=!live?status:waiting?(offered?"轮到你了":"等待 "+state.queue[0].name+" 开始"):owner;
            string details="";
            if(!live&&state!=null)details="上次登记 · "+(waiting?"等待 "+state.queue[0].name+" 开始":owner);
            else if(live&&state.owner!=null)details="申报时长 "+state.owner.minutes+" 分钟";
            else if(live&&offered){
                int seconds=(int)Math.Max(0,Math.Min(300,Math.Ceiling(300-(now-state.offerAt))));
                string remaining=seconds+" 秒";
                if(seconds>=60)remaining=(seconds/60)+(seconds%60==0?" 分钟":" 分 "+(seconds%60)+" 秒");
                details=seconds>0?"请在 "+remaining+"内确认":"正在核对到号状态";
            }
            Ui.Text(Root,"CollabOwner",title);Ui.Text(Root,"CollabOwnerMeta",details);
            Visible("CollabOwnerDetails",details!="");
            Ui.Text(Root,"CollabMyStatus","你排在第 "+(position+1)+" 位");Visible("CollabMyStatus",live&&position>=0&&!offered);
            Find<Button>("CollabRequest").Content=live&&state.owner==null&&!waiting?"申请使用":"申请排队";
            string note=state==null||state.owner==null?"":state.owner.text??"";
            Ui.Text(Root,"CollabOwnerNote",note);Visible("CollabOwnerNote",note!="");
            if(state==null){
                Ui.Text(Root,"CollabQueueTitle","等待队列");
                ClearQueue();Find<ItemsControl>("CollabMessages").Items.Clear();messageRows.Clear();
                Ui.Text(Root,"CollabEmptyTitle","还没有留言");Ui.Text(Root,"CollabEmptyHint","可以询问使用安排，或给其他成员留个消息。");Visible("CollabMessagesEmpty",true);return;
            }
            RenderQueue(state,now,live);if(Page==1){RenderMessages(state,animateMessages && live && app.IsCollaborationOpen && Root.IsVisible);ReadVisibleMessages();}
        }
        void SetAction(string name,bool visible,bool enabled){Visible(name,visible);Find<Button>(name).IsEnabled=enabled;}
        TextBlock Text(string value,double size,string color,bool bold=false){var t=new TextBlock{Text=value,FontSize=size,TextWrapping=TextWrapping.Wrap,FontWeight=bold?FontWeights.Medium:FontWeights.Normal};t.SetResourceReference(TextBlock.ForegroundProperty,color);return t;}
        void ClearQueue(){
            var cancel=Find<Button>("CollabCancel");
            var line=cancel.Parent as Grid;
            if(line!=null)line.Children.Remove(cancel);
            Find<ItemsControl>("CollabQueue").Items.Clear();
        }
        void RenderQueue(RoomState state,double now,bool live){
            string signature=String.Join("|",state.queue.Select(t=>t.id+":"+t.name+":"+t.minutes+":"+t.text+":"+Presence(state,t.id,now,live)));
            bool mineOnly=state.queue.Count==1&&state.queue[0].id==hub.Settings.ClientId;
            Ui.Text(Root,"CollabQueueTitle",mineOnly?"我的申请":"等待队列 · "+state.queue.Count+" 人");
            if(signature==queueSignature)return;queueSignature=signature;var items=Find<ItemsControl>("CollabQueue");
            var cancel=Find<Button>("CollabCancel");bool restoreFocus=cancel.IsKeyboardFocused;ClearQueue();
            for(int i=0;i<state.queue.Count;i++){var ticket=state.queue[i];var row=new StackPanel{Margin=new Thickness(0,5,0,6)};
                var line=new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition());line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                bool mine=ticket.id==hub.Settings.ClientId;
                var name=Text((mineOnly?"":(i+1)+". ")+ticket.name+(mine?"（我）":""),14,"Text",true);
                name.VerticalAlignment=VerticalAlignment.Center;
                name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;line.Children.Add(name);
                var duration=Text(ticket.minutes+" 分钟",12,"CoopMuted");duration.VerticalAlignment=VerticalAlignment.Center;duration.Margin=new Thickness(6,0,8,0);
                Grid.SetColumn(duration,1);line.Children.Add(duration);
                FrameworkElement action=mine?(FrameworkElement)cancel:PresenceLabel(Presence(state,ticket.id,now,live));
                Grid.SetColumn(action,2);line.Children.Add(action);row.Children.Add(line);
                if(!String.IsNullOrEmpty(ticket.text)){var memo=Text(ticket.text,13,"CoopMuted");memo.Margin=new Thickness(0,4,0,0);row.Children.Add(memo);}items.Items.Add(row);
            }
            if(restoreFocus&&cancel.IsVisible&&cancel.IsEnabled)cancel.Focus();
        }
        void SetDot(string dot,string tab,bool on,string normal,string marked){
            var indicator=Find<FrameworkElement>(dot);var header=Find<TabItem>(tab);
            if((indicator.Visibility==Visibility.Visible)==on)return;
            Ui.Visible(indicator,on);System.Windows.Automation.AutomationProperties.SetName(header,on?marked:normal);
        }
        void UpdateUnread(){SetDot("CollabUnreadDot","CollabChatTab",link.Options.Enabled&&link.HasUnread,"留言","留言，有未读消息");}
        void ReadVisibleMessages(){
            if(!link.HasUnread||Page!=1||!app.IsCollaborationOpen||!Root.IsVisible||!app.RefreshAllowed||!app.Window.IsActive||lastState==null||renderedRoom!=lastState.roomId)return;
            var scroll=Find<ScrollViewer>("CollabMessageScroll");
            if(scroll.IsArrangeValid&&scroll.IsVisible&&scroll.ViewportHeight>0&&scroll.ScrollableHeight-scroll.VerticalOffset<8){
                hub.MarkRead(link,renderedRoom,renderedThrough);UpdateUnread();
            }
        }
        void RenderMessages(RoomState state,bool animate){
            if(eventSequence==state.eventSeq)return;
            bool first=eventSequence<0;long previousSequence=eventSequence;eventSequence=state.eventSeq;
            long floor=link.Options.MessageFloor(state.roomId);
            var events=state.events.Where(x=>x.id>floor&&(showActivity||x.kind=="message")).ToArray();
            Ui.Text(Root,"CollabEmptyTitle",floor>0?"已清空本机显示":"还没有留言");
            Ui.Text(Root,"CollabEmptyHint",floor>0?"新留言会继续显示。":"可以询问使用安排，或给其他成员留个消息。");
            string signature=String.Join("|",events.Select(x=>x.id));if(!first&&signature==messageSignature)return;messageSignature=signature;
            var scroll=Find<ScrollViewer>("CollabMessageScroll");
            bool follow=first||scroll.ScrollableHeight-scroll.VerticalOffset<8||
                (animate&&events.Any(item=>item.id>previousSequence&&item.kind=="message"&&item.author==hub.Settings.ClientId));double offset=scroll.VerticalOffset;
            var items=Find<ItemsControl>("CollabMessages");
            if(first){items.Items.Clear();messageRows.Clear();}
            var ids=new HashSet<long>(events.Select(x=>x.id));
            var removed=new HashSet<FrameworkElement>(messageRows.Where(pair=>!ids.Contains(pair.Key)).Select(pair=>pair.Value));
            double removedHeight=items.Items.Cast<FrameworkElement>().TakeWhile(row=>removed.Contains(row)).Sum(row=>row.ActualHeight+row.Margin.Top+row.Margin.Bottom);
            foreach(var id in messageRows.Keys.Where(id=>!ids.Contains(id)).ToArray()){items.Items.Remove(messageRows[id]);messageRows.Remove(id);}
            var arrivals=new List<FrameworkElement>();int index=0;
            foreach(var item in events){
                FrameworkElement existing;if(messageRows.TryGetValue(item.id,out existing)){if(items.Items.IndexOf(existing)!=index){items.Items.Remove(existing);items.Items.Insert(index,existing);}index++;continue;}
                bool message=item.kind=="message",mine=message&&item.author==hub.Settings.ClientId;
                var row=new StackPanel{Margin=new Thickness(0,0,0,message?16:12),HorizontalAlignment=message?(mine?HorizontalAlignment.Right:HorizontalAlignment.Left):HorizontalAlignment.Center,Tag=message?"message":"activity"};
                var time=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(item.at).ToLocalTime();var recipient=state.members.FirstOrDefault(m=>m.id==item.to);
                var heading=Text(message?(mine?"我":item.name)+" · "+time.ToString("MM-dd HH:mm"):"系统动态 · "+time.ToString("MM-dd HH:mm"),12,"CoopMuted");heading.TextAlignment=mine?TextAlignment.Right:message?TextAlignment.Left:TextAlignment.Center;row.Children.Add(heading);
                string body=message?item.text:item.name+" · "+Kind(item.kind)+(recipient==null?"":" → "+recipient.name)+(String.IsNullOrEmpty(item.text)?"":"\n"+item.text);
                var content=Text(body,message?14:12,message?"Text":"CoopMuted");
                if(message){var bubble=new Border{CornerRadius=mine?new CornerRadius(14,14,4,14):new CornerRadius(14,14,14,4),Padding=new Thickness(14,10,14,10),Margin=new Thickness(0,6,0,0),Child=content};bubble.SetResourceReference(Border.BackgroundProperty,mine?"CoopOutgoing":"CoopIncoming");row.Children.Add(bubble);}
                else{content.Margin=new Thickness(0,4,0,0);content.TextAlignment=TextAlignment.Center;row.Children.Add(content);}
                if(message&&recipient!=null){var to=Text("@"+recipient.name,12,"CoopMuted");to.Margin=new Thickness(0,4,0,0);to.TextAlignment=mine?TextAlignment.Right:TextAlignment.Left;row.Children.Add(to);}
                items.Items.Insert(index++,row);messageRows[item.id]=row;
                if(animate&&!first&&follow&&message&&item.id>previousSequence)arrivals.Add((FrameworkElement)row.Children[1]);
            }
            SizeMessages();
            Visible("CollabMessagesEmpty",events.Length==0);int generation=++messageGeneration, epoch=motionEpoch;
            Root.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                if (generation != messageGeneration) return;
                renderedRoom = state.roomId;
                renderedThrough = state.eventSeq;
                if (!Root.IsVisible) return;
                if (!follow) {
                    scroll.ScrollToVerticalOffset(Math.Max(0,offset-removedHeight));
                    Visible("CollabNewMessages",true);
                    return;
                }
                ScrollLatest();
                ReadVisibleMessages();
                if (arrivals.Count == 0 || epoch != motionEpoch || !scroll.IsVisible || !app.IsCollaborationOpen || Page != 1) return;
                scroll.UpdateLayout();
                var motion = UiMotion.For(app.Window);
                foreach (var bubble in arrivals) {
                    var row = (FrameworkElement)bubble.Parent;
                    double top = bubble.TranslatePoint(new Point(),scroll).Y;
                    if (top < scroll.ActualHeight && top+bubble.ActualHeight > 0)
                        motion.MessageArrival(bubble,row.HorizontalAlignment == HorizontalAlignment.Right);
                }
            }));
        }
        void SizeMessages(){var items=Find<ItemsControl>("CollabMessages");double width=Math.Max(1,Find<ScrollViewer>("CollabMessageScroll").ViewportWidth-8);
            if(width<=1)return;foreach(FrameworkElement row in items.Items)row.MaxWidth=width*(Convert.ToString(row.Tag)=="message"?0.78:1);
        }
        static string Kind(string kind){switch(kind){case "request":return "申请排队";case "start":return "开始使用";case "finish":return "结束使用";case "cancel":return "取消排队";case "offer":return "到号";case "expired":return "排队超时";default:return "留言";}}
    }
}
