using System;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Diagnostics;
using System.Windows.Documents;
using System.Linq;

class ViewCheck {
    const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Field(object o,string name) { return o.GetType().GetField(name,flags).GetValue(o); }
    static object Call(object o,string name,params object[] args) {return o.GetType().GetMethod(name,flags).Invoke(o,args);}
    static void Wait(Window win) {
        var watch=Stopwatch.StartNew();
        while((bool)Field(win,"busy")) {
            if(watch.ElapsedMilliseconds>15000) throw new Exception("timeout");
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));
            Thread.Sleep(10);
        }
        win.Measure(new Size(1150,730));
        win.Arrange(new Rect(0,0,1150,730));
        string state=((TextBlock)Field(win,"state")).Text;
        if(!state.Contains("截至") && !state.Contains("监听中")) throw new Exception(state);
    }
    [STAThread] static int Main() {
        try {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var win=(Window)Activator.CreateInstance(typeof(Reader).Assembly.GetType("ConsoleWindow"));
            Call(win,"Refresh");Wait(win);
            Call(win,"ToggleMap");
            var map=Field(win,"map");
            Console.WriteLine(((TextBlock)Field(map,"status")).Text);
            if(((System.Collections.IList)Field(map,"nodes")).Count==0) throw new Exception("live map empty");
            foreach(int i in new[]{1,2,3,4,5}) {
                Call(win,"SetRange",i);Wait(win);
                foreach(string pane in new[]{"ag","cx"}) {
                    var p=Field(win,pane);
                    var data=(Result)Field(p,"last");
                    if(data.Alert!="" || ((Panel)Field(p,"pager")).Visibility!=Visibility.Visible) throw new Exception("pager "+data.Alert);
                    Console.WriteLine("{0} {1} {2}",i,pane,data.Total);
                }
            }
            var ag=Field(win,"ag");
            var box=(TextBox)Field(win,"search");
            box.Text="  gpu  ";
            Call(win,"ApplySearch");Wait(win);
            if((string)Field(win,"query")!="gpu") throw new Exception("Trim failed");
            var feed=(StackPanel)Field(ag,"feed");
            var card=(StackPanel)feed.Children.OfType<Border>().First().Child;
            var title=(TextBlock)((StackPanel)card.Children[0]).Children[1];
            if(!title.Inlines.OfType<Run>().Any(x=>x.Background!=null && x.Text.ToLowerInvariant()=="gpu")) throw new Exception("Missing snippet highlight");
            var body=(RichTextBox)win.GetType().GetMethod("BodyView",BindingFlags.NonPublic|BindingFlags.Static)
                .Invoke(null,new object[]{"Gpu 1, gpu 2, GPU 3","gpu"});
            var para=(Paragraph)body.Document.Blocks.FirstBlock;
            if(para.Inlines.OfType<Run>().Count(x=>x.Background!=null)!=3) throw new Exception("Missing full text highlights");
            box.Text="NO_MATCH_0fd8873e";
            Call(win,"ApplySearch");Wait(win);
            if(((Result)Field(ag,"last")).Total!=0) throw new Exception("Empty search failed");
            if(((System.Collections.IList)Field(map,"nodes")).Count!=0) throw new Exception("stale map");
            Call(win,"ToggleMap");
            Call(win,"ClearSearch");Wait(win);
            ((Button)Field(ag,"next")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(win);
            if(((Result)Field(ag,"last")).Page!=1) throw new Exception("next failed");
            foreach(int k in new[]{2,3,4,5,6,7,1,0}) {
                Call(win,"SetCategory",k);Wait(win);
                if(((Result)Field(ag,"last")).Page!=0) throw new Exception("filter page failed");
            }
            Call(win,"SetRange",2);
            Call(win,"SetRange",5);
            Call(win,"SetRange",0);
            Call(win,"SetCategory",3);
            Wait(win);
            if(((Panel)Field(ag,"pager")).Visibility!=Visibility.Collapsed) throw new Exception("live failed");
            win.Close();
            Console.WriteLine("WPF PASS");
            return 0;
        } catch(Exception ex) { Console.WriteLine(ex);return 1; }
    }
}

