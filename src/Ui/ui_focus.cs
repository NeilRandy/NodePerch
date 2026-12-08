using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace NodePerchApp {
    public static class UiFocus {
        public static readonly DependencyProperty KeyboardNavigationProperty=DependencyProperty.RegisterAttached("KeyboardNavigation",typeof(bool),typeof(UiFocus),new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.Inherits));
        public static bool GetKeyboardNavigation(DependencyObject target){return (bool)target.GetValue(KeyboardNavigationProperty);}
        public static void SetKeyboardNavigation(DependencyObject target,bool value){target.SetValue(KeyboardNavigationProperty,value);}
        static readonly ConditionalWeakTable<Window,Scope> scopes=new ConditionalWeakTable<Window,Scope>();
        public static void Attach(Window window){scopes.GetValue(window,w=>new Scope(w));}
        public static void TrackProcessSelection(Window window,params DataGrid[] tables){scopes.GetValue(window,w=>new Scope(w)).ProcessTables=tables;}

        sealed class Scope {
            readonly Window window;
            public DataGrid[] ProcessTables=new DataGrid[0];
            bool mouseAction,queued,closed;
            public Scope(Window window){
                this.window=window;
                window.AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler(MouseDown),true);
                window.AddHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler(MouseUp),true);
                window.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(Click),true);
                window.AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler(KeyDown),true);
                window.Activated+=Activated;window.Closed+=Closed;
            }
            static DependencyObject Parent(DependencyObject value){
                if(value is Visual||value is Visual3D)return VisualTreeHelper.GetParent(value);
                var content=value as FrameworkContentElement;
                return content==null?LogicalTreeHelper.GetParent(value):content.Parent;
            }
            static bool InsideSelectorOrScroll(DependencyObject value){
                for(var p=Parent(value);p!=null&&!(p is Window);p=Parent(p))
                    if(p is ComboBox||p is ScrollBar||p is Thumb)return true;
                return false;
            }
            static bool Action(DependencyObject value){return value is ButtonBase&&!InsideSelectorOrScroll(value);}
            bool Interactive(DependencyObject source){
                for(var p=source;p!=null&&!(p is Window)&&!ReferenceEquals(p,window.Content);p=Parent(p)){
                    var element=p as UIElement;var content=p as ContentElement;
                    if((element!=null&&element.Focusable)||(content!=null&&content.Focusable))return true;
                    if(p is ScrollBar||p is Thumb)return true;
                }
                return false;
            }
            void Neutral(bool actionsOnly=false){
                var root=window.Content as UIElement;if(root==null)return;
                root.Focusable=true;KeyboardNavigation.SetIsTabStop(root,false);
                // Update remembered focus even while an owned window is active.
                // Never activate the owner or steal focus from the child editor.
                bool within=window.IsKeyboardFocusWithin&&(!actionsOnly||Action(Keyboard.FocusedElement as DependencyObject));
                FocusManager.SetFocusedElement(window,root);
                if(within)Keyboard.Focus(root);
            }
            void ReleaseActions(){
                if(closed||GetKeyboardNavigation(window))return;
                var remembered=FocusManager.GetFocusedElement(window) as DependencyObject;
                var focused=Keyboard.FocusedElement as DependencyObject;
                var anchor=remembered as FrameworkElement;
                if(anchor!=null&&anchor.ContextMenu!=null&&anchor.ContextMenu.IsOpen)return;
                if(Action(remembered)||(window.IsKeyboardFocusWithin&&Action(focused)))Neutral(true);
            }
            void ScheduleRelease(){
                if(queued||closed)return;queued=true;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{queued=false;if(!mouseAction)ReleaseActions();}));
            }
            void MouseDown(object sender,MouseButtonEventArgs e){
                SetKeyboardNavigation(window,false);
                var source=e.OriginalSource as DependencyObject;
                // A process selection belongs to its table, not to later page actions.
                // Keep it during row clicks, sorting, scrolling and column resizing.
                DataGrid inside=null;bool tableAction=false;
                for(var p=source;p!=null&&!(p is Window);p=Parent(p)){
                    if(p is DataGridRow||p is DataGridColumnHeader||p is ScrollBar||p is Thumb)tableAction=true;
                    if(p is DataGrid){inside=(DataGrid)p;break;}
                }
                foreach(var table in ProcessTables)if(!ReferenceEquals(table,inside)||!tableAction){
                    table.UnselectAllCells();table.UnselectAll();table.CurrentCell=new DataGridCellInfo();
                }
                mouseAction=false;
                for(var p=source;p!=null&&!(p is Window);p=Parent(p))if(Action(p)){mouseAction=true;break;}
                if(!Interactive(source))Neutral();
            }
            void MouseUp(object sender,MouseButtonEventArgs e){bool release=mouseAction;mouseAction=false;if(release)ScheduleRelease();}
            void Click(object sender,RoutedEventArgs e){
                if(!GetKeyboardNavigation(window)&&Action(e.OriginalSource as DependencyObject)){
                    mouseAction=false;
                    var button=e.OriginalSource as FrameworkElement;var menu=button==null?null:button.ContextMenu;
                    if(menu!=null&&menu.IsOpen){
                        RoutedEventHandler finished=null;finished=(s,args)=>{menu.Closed-=finished;ScheduleRelease();};menu.Closed+=finished;
                    }
                    ScheduleRelease();
                }
            }
            void KeyDown(object sender,KeyEventArgs e){
                if(e.Key==Key.Tab||e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Up||e.Key==Key.Down||e.Key==Key.Home||e.Key==Key.End||(e.Key==Key.System&&(Keyboard.Modifiers&ModifierKeys.Alt)!=0)){
                    mouseAction=false;SetKeyboardNavigation(window,true);
                }
                // Enter/Space alone must not turn stale pointer focus into a
                // deliberate keyboard selection. Editors retain their own keys.
                if((e.Key==Key.Enter||e.Key==Key.Space)&&!GetKeyboardNavigation(window)&&Action(e.OriginalSource as DependencyObject)){
                    e.Handled=true;mouseAction=false;Neutral();
                }
            }
            void Activated(object sender,EventArgs e){ScheduleRelease();}
            void Closed(object sender,EventArgs e){
                closed=true;
                window.RemoveHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler(MouseDown));
                window.RemoveHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler(MouseUp));
                window.RemoveHandler(ButtonBase.ClickEvent,new RoutedEventHandler(Click));
                window.RemoveHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler(KeyDown));
                window.Activated-=Activated;window.Closed-=Closed;scopes.Remove(window);
            }
        }
    }
}
