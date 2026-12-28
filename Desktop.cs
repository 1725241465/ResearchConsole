using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Reflection;
[assembly: AssemblyTitle("科研终端")]
[assembly: AssemblyProduct("Research Console")]
[assembly: AssemblyVersion("1.3.1.0")]

partial class ConsoleWindow : Window {
    const string Mint="#64E5B2", Gray="#99ABBF", Paper="#DFE8F3", Surface="#101720", Line="#243141";
    static Brush B(string color) {
        var b=(Brush)new BrushConverter().ConvertFromString(color);
        b.Freeze();
        return b;
    }
    static TextBlock T(string text,string color,double size) {
        return new TextBlock{Text=text,Foreground=B(color),FontSize=size,VerticalAlignment=VerticalAlignment.Center};
    }
    static void Add(DockPanel parent,UIElement child,Dock side) {
        DockPanel.SetDock(child,side);
        parent.Children.Add(child);
    }
    static Button Btn(string text,Action click) {
        var b=new Button{Content=text,Background=B(Line),Foreground=B(Paper),FontSize=13,Padding=new Thickness(13,7,13,7),
            BorderThickness=new Thickness(0),Cursor=Cursors.Hand,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,0,0)};
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        b.Template=new ControlTemplate(typeof(Button)){VisualTree=border};
        b.MouseEnter+=delegate{b.Opacity=.78;};
        b.MouseLeave+=delegate{b.Opacity=1;};
        b.Click+=delegate{click();};
        return b;
    }
    static string Snippet(Entry e,string key) {
        if(key.Length==0 || e.Title.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0) return e.Title;
        int pos=e.Body.IndexOf(key,StringComparison.OrdinalIgnoreCase);
        if(pos<0) return e.Title;
        int start=Math.Max(0,pos-56),end=Math.Min(e.Body.Length,pos+key.Length+108);
        if(start>0 && char.IsLowSurrogate(e.Body[start])) start--;
        if(end<e.Body.Length && char.IsLowSurrogate(e.Body[end])) end++;
        return (start==0?"":"…")+e.Body.Substring(start,end-start).Replace('\r',' ').Replace('\n',' ')+(end==e.Body.Length?"":"…");
    }
    static readonly Brush Gold=B("#FFD46B"),Ink=B("#171B24");
    static void Highlight(InlineCollection target,string text,string key) {
        int at=0;
        while(key.Length!=0 && at<text.Length) {
            int hit=text.IndexOf(key,at,StringComparison.OrdinalIgnoreCase);
            if(hit<0) break;
            if(hit>at) target.Add(new Run(text.Substring(at,hit-at)));
            at=hit+key.Length;
            target.Add(new Run(text.Substring(hit,key.Length)){Background=Gold,Foreground=Ink});
        }
        if(at<text.Length) target.Add(new Run(text.Substring(at)));
    }
    static TextBoxBase BodyView(string text,string key) {
        TextBoxBase view;
        if(key.Length==0) view=new TextBox{Text=text,TextWrapping=TextWrapping.Wrap};
        else {
            var paragraph=new Paragraph{Margin=new Thickness(0)};
            Highlight(paragraph.Inlines,text,key);
            var doc=new FlowDocument(paragraph){PagePadding=new Thickness(0),FontSize=14,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI")};
            view=new RichTextBox(doc);
        }
        view.IsReadOnly=true;
        view.Background=B("#090E15");
        view.Foreground=B(Paper);
        view.FontSize=14;
        view.BorderThickness=new Thickness(0);
        view.Margin=new Thickness(12,0,12,12);
        view.Padding=new Thickness(12);
        view.IsUndoEnabled=false;
        return view;
    }
    class Pane : Border {
        public Reader Source;
        public string Pin;
        public int Page;
        readonly DockPanel pager=new DockPanel{Height=44,Margin=new Thickness(10,0,10,0),Visibility=Visibility.Collapsed};
        readonly TextBlock position=T("",Gray,13);
        readonly Button previous,next;
        public Button Pick;
        Result last;
        public Result VisibleResult { get { return last; } }
        string shownCategory,shownQuery;
        DateTime shownAt;
        readonly TextBlock info=T("",Gray,12);
        readonly StackPanel feed=new StackPanel();
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly string accent;
        readonly ConsoleWindow app;
        public Pane(ConsoleWindow win,bool cx) {
            app=win;
            Source=new Reader(cx,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            accent=cx?"#74CAFF":"#BEA2FF";
            Background=B(Surface);
            BorderBrush=B(Line);
            BorderThickness=new Thickness(1);
            CornerRadius=new CornerRadius(6);
            var dock=new DockPanel();
            Child=dock;
            var head=new DockPanel{Height=58,Margin=new Thickness(16,0,12,0)};
            var name=T(cx?"Codex":"Antigravity",accent,19);
            name.FontWeight=FontWeights.Bold;
            Add(head,name,Dock.Left);
            Pick=Btn("自动跟随  ▾",Choose);
            Add(head,Pick,Dock.Right);
            info.Margin=new Thickness(12,0,0,0);
            info.TextTrimming=TextTrimming.CharacterEllipsis;
            head.Children.Add(info);
            Add(dock,head,Dock.Top);
            Add(dock,new Border{Background=B(accent),Height=2,Opacity=.7},Dock.Top);
            previous=Btn("上一页",delegate{Page--;app.Reload();});
            next=Btn("下一页",delegate{Page++;app.Reload();});
            Add(pager,previous,Dock.Left);
            Add(pager,next,Dock.Right);
            position.HorizontalAlignment=HorizontalAlignment.Center;
            pager.Children.Add(position);
            Add(dock,pager,Dock.Bottom);
            scroll.Content=feed;
            dock.Children.Add(scroll);
        }
        void Choose() {
            var menu=new ContextMenu{PlacementTarget=Pick,Placement=PlacementMode.Bottom};
            Action<string,string> option=(key,label)=>{
                var mi=new MenuItem{Header=label,IsChecked=Pin==key,Padding=new Thickness(8,5,8,5)};
                mi.Click+=delegate{Pin=key; Page=0; app.Reload();};
                menu.Items.Add(mi);
            };
            option(null,app.hours==0?"自动跟随":"全部会话");
            if(last!=null) foreach(var s in last.Options) {
                var e=s.Rows.FirstOrDefault();
                option(s.Id,"#"+s.Id.Substring(0,8)+"    "+(e==null?"暂无消息":e.When.ToString("MM/dd  HH:mm")));
            }
            menu.IsOpen=true;
        }
        void Notice(string str,string color) {
            var t=T(str,color,13);
            t.Margin=new Thickness(16);
            feed.Children.Add(t);
        }
        public void ShowData(Result r,bool force) {
            if(app.hours!=0 && last!=null && last.Current!=null && r.Current!=null &&
                shownAt==app.until && shownCategory==app.category && shownQuery==app.query && last.Page==r.Page &&
                last.Current.Id==r.Current.Id && last.Alert==r.Alert) return;
            shownAt=app.hours==0?DateTime.MinValue:app.until;
            shownCategory=app.category;
            shownQuery=app.query;
            bool changed=last==null || last.Alert!=r.Alert || last.Current!=r.Current;
            bool same=last!=null && last.Current!=null && r.Current!=null && last.Current.Id==r.Current.Id;
            last=r;
            bool history=app.hours!=0;
            Pick.Content=Pin==null?(history?"全部会话  ▾":"自动跟随  ▾"):"已固定  ▾";
            if(!force && !changed) return;
            var session=r.Current;
            pager.Visibility=history?Visibility.Visible:Visibility.Collapsed;
            if(history) {
                Page=r.Page;
                int pages=Math.Max(1,(r.Total+Reader.PageSize-1)/Reader.PageSize);
                position.Text=String.Format("{0} / {1} 页  ·  {2} 条",Page+1,pages,r.Total);
                previous.IsEnabled=Page>0;
                next.IsEnabled=Page+1<pages;
                previous.Opacity=previous.IsEnabled?1:.35;
                next.Opacity=next.IsEnabled?1:.35;
                info.Text=Pin==null?r.Options.Count+" 个会话":"#"+Pin.Substring(0,8);
            } else info.Text=session==null?"":"#"+session.Id.Substring(0,8);
            var expanded=feed.Children.OfType<Border>().Where(x=>x.Tag!=null).Select(x=>x.Tag).ToArray();
            feed.Children.Clear();
            if(!same || force) scroll.ScrollToTop();
            if(r.Alert!="") Notice(r.Alert,"#FFB576");
            if(session==null) return;
            int count=0;
            foreach(var e in session.Rows) {
                if(!Entry.Matches(e.Kind,e.Phase,app.category)) continue;
                if(app.query.Length!=0 && e.Body.IndexOf(app.query,StringComparison.OrdinalIgnoreCase)<0) continue;
                string id=e.SessionId+":"+e.When.Ticks+e.Body;
                feed.Children.Add(Card(e,count++==0,same && expanded.Contains(id),id));
            }
            if(!history) info.Text+="   "+count+" 条";
            if(count==0) Notice(app.query.Length!=0?"当前范围内没有匹配关键词的消息":history?"该时段和分类下没有匹配消息":session.Rows.Count==0?"等待公开消息写入日志…":"暂无匹配的消息",Gray);
            if(session.Clipped) Notice("仅读取日志末尾 2 MiB",Gray);
        }
        Border Card(Entry e,bool first,bool open,string id) {
            var wrap=new StackPanel();
            var box=new Border{Child=wrap,Background=B(first?"#182332":Surface),BorderBrush=B(Line),BorderThickness=new Thickness(0,0,0,1)};
            var head=new StackPanel{Background=Brushes.Transparent,Cursor=Cursors.Hand,Margin=new Thickness(16,12,16,14)};
            var meta=new DockPanel();
            Add(meta,T(e.When.ToString(e.SessionId==null?"MM/dd  HH:mm:ss":"yyyy/MM/dd HH:mm:ss")+"   ",Gray,13),Dock.Left);
            var kindColor=e.Kind=="修正"?"#FF99B5":e.Kind=="关注"?"#FFC184":e.Kind=="核验"?Mint:accent;
            Add(meta,T("[ "+e.Kind+" ]",kindColor,13),Dock.Left);
            var sign=T("",Gray,16);
            Add(meta,sign,Dock.Right);
            var detail=T(e.SessionId!=null?"   #"+e.SessionId.Substring(0,8):e.Phase==e.Kind?"":"   "+e.Phase,Gray,12);
            detail.TextTrimming=TextTrimming.CharacterEllipsis;
            detail.ToolTip=e.SessionId;
            meta.Children.Add(detail);
            head.Children.Add(meta);
            string key=app.query;
            var title=T("",Paper,14);
            Highlight(title.Inlines,Snippet(e,key),key);
            title.TextWrapping=TextWrapping.Wrap;
            title.LineHeight=24;
            title.Margin=new Thickness(0,6,0,0);
            head.Children.Add(title);
            wrap.Children.Add(head);
            Action<bool> expand=on=>{
                box.Tag=on?id:null;
                sign.Text=on?"−":"+";
                if(!on && wrap.Children.Count>1) wrap.Children.RemoveAt(1);
                if(on) wrap.Children.Add(BodyView(e.Body,key));
            };
            expand(open);
            head.MouseLeftButtonUp+=delegate{expand(box.Tag==null);};
            return box;
        }
        public void Filter() { if(last!=null && shownAt==DateTime.MinValue) ShowData(last,true); }
    }
    readonly Pane ag,cx;
    readonly Button filter,pause,range;
    readonly TextBlock state=T("连接中",Mint,13);
    bool paused,busy,pending;
    int hours;
    string category="全部分类";
    string query="";
    readonly TextBox search=new TextBox();
    readonly DispatcherTimer delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(420)};
    void ApplySearch() {
        delay.Stop();
        string next=search.Text.Trim();
        if(next==query) return;
        query=next;
        ag.Page=cx.Page=0;
        if(hours==0) {ag.Filter();cx.Filter();UpdateMap();}
        else Reload();
    }
    void ClearSearch() {
        search.Clear();
        ApplySearch();
    }
    DateTime until;
    CancellationTokenSource running;
    static readonly string[] ranges={"实时","近 1 小时","近 6 小时","近 24 小时","近 7 天","全部历史"};
    static readonly int[] durations={0,1,6,24,168,-1};
    static readonly string[] categories={"全部分类","仅看重点","决策","核验","关注","修正","进度","回复 / 答复"};
    static void SelectMenu(Button b,string[] labels,int selected,Action<int> choose) {
        var menu=new ContextMenu{PlacementTarget=b,Placement=PlacementMode.Bottom};
        for(int i=0;i<labels.Length;i++) {
            int k=i;
            var item=new MenuItem{Header=labels[k],IsChecked=k==selected,Padding=new Thickness(8,5,10,5)};
            item.Click+=delegate{choose(k);};
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void TimeMenu() {
        SelectMenu(range,ranges,Array.IndexOf(durations,hours),SetRange);
    }
    void SetRange(int i) {
            hours=durations[i];
            range.Content=ranges[i]+"  ▾";
            range.Foreground=B(hours==0?Paper:Mint);
            paused=false;
            pause.Content=hours==0?"Ⅱ  暂停刷新":"刷新历史";
            ag.Pick.IsEnabled=cx.Pick.IsEnabled=true;
            state.Foreground=B(Mint);
            if(hours==0) timer.Start(); else timer.Stop();
            NewSnapshot();
    }
    void CategoryMenu() {
        SelectMenu(filter,categories,Array.IndexOf(categories,category),SetCategory);
    }
    void SetCategory(int i) {
            category=categories[i];
            filter.Content=category+"  ▾";
            filter.Foreground=B(i==0?Paper:Mint);
            if(hours==0) {ag.Filter();cx.Filter();UpdateMap();}
            else {ag.Page=cx.Page=0;Reload();}
    }
    void NewSnapshot() {
        until=DateTime.UtcNow;
        ag.Page=cx.Page=0;
        Reload();
    }
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    public ConsoleWindow() {
        Title="科研终端  ·  Research Console  v1.3.1";
        FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");
        Width=Math.Min(1180,SystemParameters.WorkArea.Width);
        Height=Math.Min(780,SystemParameters.WorkArea.Height);
        MinWidth=740; MinHeight=400;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=B("#090E14");
        var dock=new DockPanel{Margin=new Thickness(18,0,18,0)};
        Content=dock;
        var top=new DockPanel{Height=68};
        Add(top,T(">_  ",Mint,23),Dock.Left);
        var title=T("Research Console",Paper,20);
        title.FontWeight=FontWeights.Bold;
        Add(top,title,Dock.Left);
        pause=Btn("Ⅱ  暂停刷新",Toggle);
        Add(top,pause,Dock.Right);
        filter=Btn("全部分类  ▾",CategoryMenu);
        Add(top,filter,Dock.Right);
        range=Btn("实时  ▾",TimeMenu);
        Add(top,range,Dock.Right);
        state.HorizontalAlignment=HorizontalAlignment.Right;
        state.Margin=new Thickness(0,0,16,0);
        top.Children.Add(state);
        Add(dock,top,Dock.Top);
        var bar=new DockPanel{Margin=new Thickness(0,0,0,12)};
        switchMap=Btn("对话导图",ToggleMap);
        switchMap.Margin=new Thickness(0,0,14,0);
        Add(bar,switchMap,Dock.Left);
        Add(bar,T("关键词   ",Gray,13),Dock.Left);
        Add(bar,Btn("清空",ClearSearch),Dock.Right);
        Add(bar,Btn("搜索",ApplySearch),Dock.Right);
        search.FontSize=14;
        search.Padding=new Thickness(9,5,9,5);
        search.Foreground=B(Paper);
        search.Background=B(Surface);
        search.CaretBrush=B(Mint);
        search.BorderBrush=B(Line);
        search.ToolTip="在当前范围及分类内搜索公开消息，英文不区分大小写。Enter 搜索，Esc 清空";
        search.TextChanged+=delegate{delay.Stop();delay.Start();};
        delay.Tick+=delegate{ApplySearch();};
        bar.Children.Add(search);
        Add(dock,bar,Dock.Top);
        var foot=new DockPanel{Height=36};
        Add(foot,T("只读  /  公开消息摘录  /  标签由关键词匹配",Gray,12),Dock.Left);
        var hint=T("Ctrl+F 搜索    Esc 清空    Space 暂停实时刷新",Gray,12);
        hint.HorizontalAlignment=HorizontalAlignment.Right;
        foot.Children.Add(hint);
        Add(dock,foot,Dock.Bottom);
        columns=new UniformGrid{Columns=2,Rows=1};
        ag=new Pane(this,false){Margin=new Thickness(0,0,7,0)};
        cx=new Pane(this,true){Margin=new Thickness(7,0,0,0)};
        columns.Children.Add(ag); columns.Children.Add(cx);
        views.Children.Add(columns);
        dock.Children.Add(views);
        PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {
                e.Handled=true;search.Focus();search.SelectAll();
            } else if(e.Key==Key.Escape && search.Text.Length>0) {
                e.Handled=true;ClearSearch();
            } else if(search.IsKeyboardFocusWithin) {
                if(e.Key==Key.Enter) {e.Handled=true;ApplySearch();}
            } else if(hours==0 && e.Key==Key.Space) {e.Handled=true;if(!e.IsRepeat) Toggle();}
        };
        timer.Tick+=delegate{Refresh();};
        Loaded+=delegate{
            if(Environment.GetCommandLineArgs().Contains("--map") && map==null) ToggleMap();
            Refresh();timer.Start();
        };
        Closed+=delegate{delay.Stop();timer.Stop();pending=false;if(running!=null) running.Cancel();if(map!=null) map.FlushLayout();};
    }
    void Toggle() {
        if(hours!=0) {NewSnapshot();return;}
        paused=!paused;
        ag.Pick.IsEnabled=cx.Pick.IsEnabled=!paused;
        pause.Content=paused?"▶  继续刷新":"Ⅱ  暂停刷新";
        state.Text=paused?"Ⅱ  已暂停":"刷新中";
        state.Foreground=B(paused?"#FFC184":Mint);
        if(!paused) Refresh();
    }
    void Reload() {
        if(busy) {pending=true;running.Cancel();return;}
        Refresh();
    }
    async void Refresh() {
        if(busy || paused) return;
        busy=true;
        string a=ag.Pin,c=cx.Pin;
        int span=hours,ap=ag.Page,cp=cx.Page;
        string kind=category,key=query;
        DateTime at=until;
        running=new CancellationTokenSource();
        var token=running.Token;
        if(span!=0) state.Text=key.Length==0?"正在读取历史…":"正在搜索…";
        try {
            var rows=await Task.Run(()=>{
                if(span!=0) return new[]{ag.Source.History(at,span,kind,a,ap,token,key),cx.Source.History(at,span,kind,c,cp,token,key)};
                ag.Source.DropHistory(); cx.Source.DropHistory();
                return new[]{ag.Source.Scan(a),cx.Source.Scan(c)};
            });
            if(paused || token.IsCancellationRequested) return;
            ag.ShowData(rows[0],span!=0); cx.ShowData(rows[1],span!=0);
            UpdateMap();
            state.Text=span==0?"●  监听中   "+DateTime.Now.ToString("HH:mm:ss"):"截至 "+at.ToLocalTime().ToString("HH:mm:ss");
            state.ToolTip=null;
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            state.Text=span==0?"读取异常 · 重试中":"历史读取失败，请刷新";
            state.ToolTip=ex.Message;
        } finally {
            running.Dispose();running=null;busy=false;
            if(pending) {pending=false;Refresh();}
        }
    }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [STAThread] public static void Main() {
        bool first;
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ResearchConsole.Desktop.v1",out first)) {
            if(!first) {signal.Set();return;}
            var app=new Application();
            var win=new ConsoleWindow();
            var wait=ThreadPool.RegisterWaitForSingleObject(signal,delegate{
                win.Dispatcher.BeginInvoke(new Action(delegate{
                    if(win.WindowState==WindowState.Minimized) win.WindowState=WindowState.Normal;
                    win.Activate();
                    SetForegroundWindow(new WindowInteropHelper(win).Handle);
                }));
            },null,Timeout.Infinite,false);
            app.Run(win);
            wait.Unregister(null);
        }
    }
}
