using System;using System.IO;using System.Threading;using System.Linq;
using System.Windows;using System.Windows.Controls;using System.Windows.Controls.Primitives;using System.Windows.Input;using System.Windows.Threading;
using NodePerchApp;
class UiFocusTests {
 static int checks;static Window window;static StackPanel root;static Button action;static TextBlock blank;static TextBox editor;
 static void Check(bool value,string text){if(!value)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
 static void Pump(){var end=DateTime.UtcNow.AddMilliseconds(70);do{var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(5);}while(DateTime.UtcNow<end);}
 static KeyEventArgs PressKey(Key key){
  var target=Keyboard.FocusedElement as UIElement ?? window;
  var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(target),Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};target.RaiseEvent(e);
  if(!e.Handled){e.RoutedEvent=Keyboard.KeyDownEvent;target.RaiseEvent(e);}
  var up=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(target),Environment.TickCount,key){RoutedEvent=Keyboard.KeyUpEvent};target.RaiseEvent(up);Pump();return e;
 }
 static void Pointer(UIElement target,bool up=false){target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=up?Mouse.PreviewMouseUpEvent:Mouse.PreviewMouseDownEvent});}
 // Supply WPF's ordinary mouse-focus step, then exercise the real routed Click
 // handlers. Keyboard events below target only Keyboard.FocusedElement.
 static void Click(ButtonBase button){Pointer(button);button.Focus();Pointer(button,true);button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Pump();}
 static void KeyboardSelect(UIElement target){target.Focus();PressKey(Key.Tab);target.Focus();Pump();}
 [STAThread]static int Main(){try{
  new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  root=new StackPanel();blank=new TextBlock{Text="空白区域",Height=40};action=new Button{Content="协作排队",Height=40};editor=new TextBox{Height=40};root.Children.Add(blank);root.Children.Add(action);root.Children.Add(editor);
  window=new Window{Content=root,Width=500,Height=400,Title="NodePerch focus test"};UiFocus.Attach(window);UiFocus.Attach(window);window.Show();window.Activate();Pump();
  int actions=0;action.Click+=(s,e)=>actions++;
  Click(action);Check(actions==1&&Keyboard.FocusedElement==root,"mouse click executes once and moves focus to the neutral page");PressKey(Key.Enter);PressKey(Key.Space);Check(actions==1,"Enter and Space cannot replay the last mouse action");
  KeyboardSelect(action);Check(UiFocus.GetKeyboardNavigation(window),"Tab establishes intentional keyboard navigation");PressKey(Key.Enter);Check(actions==2&&action.IsKeyboardFocused,"keyboard-selected action accepts Enter and retains focus");PressKey(Key.Space);Check(actions==3,"keyboard-selected action accepts Space");
  Pointer(blank);Pump();PressKey(Key.Enter);Check(actions==3&&Keyboard.FocusedElement==root,"blank click clears a previously keyboard-selected action");
  Pointer(action);action.Focus();Check(PressKey(Key.Enter).Handled&&actions==3,"stale pointer focus cannot be promoted by Enter before deferred cleanup");Pointer(action,true);Pump();
  Pointer(editor);editor.Focus();Pump();Check(editor.IsKeyboardFocused&&!PressKey(Key.Enter).Handled,"mouse-focused editor retains its own Enter handling");
  Pointer(blank);Pump();Check(!editor.IsKeyboardFocused,"blank click also leaves the editor");
  action.Click+=(s,e)=>editor.Focus();Click(action);Check(editor.IsKeyboardFocused,"action which opens a form preserves the new editor focus");
  var tabs=new TabControl();var tab=new TabItem{Header="协作"};var inside=new Button{Content="保存"};tab.Content=inside;tabs.Items.Add(tab);root.Children.Add(tabs);Pump();int saved=0;inside.Click+=(s,e)=>saved++;
  Click(inside);PressKey(Key.Enter);Check(saved==1&&!inside.IsKeyboardFocused,"buttons within tab content release pointer focus too");
  var toggle=new ToggleButton{Content="设置开关"};root.Children.Add(toggle);Pump();int toggles=0;toggle.Click+=(s,e)=>toggles++;
  Click(toggle);PressKey(Key.Space);Check(toggles==1&&!toggle.IsKeyboardFocused,"mouse toggle cannot be repeated by Space");
  var combo=new ComboBox{ItemsSource=new[]{"甲","乙"},SelectedIndex=0};root.Children.Add(combo);Pump();Pointer(combo);combo.Focus();Pump();Check(combo.IsKeyboardFocusWithin,"selector retains its editing/navigation focus");
  var opener=new Button{Content="打开协作"};root.Children.Add(opener);Window child=null;TextBox childEditor=null;int opens=0;
  opener.Click+=(s,e)=>{opens++;childEditor=new TextBox();child=new Window{Owner=window,Content=new StackPanel{Children={childEditor}},Width=300,Height=180};UiFocus.Attach(child);child.Show();child.Activate();childEditor.Focus();};Pump();Click(opener);
  Check(childEditor.IsKeyboardFocused&&FocusManager.GetFocusedElement(window)==root,"opening a child clears remembered owner action without stealing child input");child.Close();window.Activate();Pump();PressKey(Key.Enter);Check(opens==1,"returning from child cannot reopen the previous mouse action");
  KeyboardSelect(opener);PressKey(Key.Enter);Check(opens==2,"keyboard navigation can still open the child");child.Close();window.Activate();Pump();Check(FocusManager.GetFocusedElement(window)==opener&&UiFocus.GetKeyboardNavigation(window),"keyboard-opened child retains the remembered keyboard selection");
  Pointer(blank);Pump();window.Hide();window.Show();window.Activate();Pump();PressKey(Key.Enter);Check(opens==2,"hide and restore do not resurrect a pointer action");
  var more=new Button{Content="更多"};root.Children.Add(more);ContextMenu menu=null;int chosen=0;more.Click+=(s,e)=>{menu=new ContextMenu{PlacementTarget=more};var item=new MenuItem{Header="清空本机显示"};item.Click+=(x,y)=>chosen++;menu.Items.Add(item);more.ContextMenu=menu;menu.IsOpen=true;};Pump();Click(more);var entry=(MenuItem)menu.Items[0];Check(menu.IsOpen&&FocusManager.GetFocusedElement(window)==more,"open menu retains its anchor until closing");entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));menu.IsOpen=false;window.Activate();Pump();PressKey(Key.Enter);Check(chosen==1&&!more.IsKeyboardFocused,"menu closes without leaving the More button as an Enter target");
  window.Close();Console.WriteLine("PASS: "+checks+" focus behavior checks");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);if(window!=null)window.Close();return 1;}}
}
