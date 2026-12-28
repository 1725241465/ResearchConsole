using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

partial class ConsoleWindow {
    readonly Grid views=new Grid();
    readonly UniformGrid columns;
    readonly Button switchMap;
    ConversationMap map;
    string layoutFile=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ResearchConsole","map-layout.bin");
    void ToggleMap() {
        if(map==null) {
            map=new ConversationMap(layoutFile);
            views.Children.Add(map);
        }
        bool show=columns.Visibility==Visibility.Visible;
        if(!show) map.FlushLayout();
        columns.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        map.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        switchMap.Content=show?"返回双栏":"对话导图";
        switchMap.Foreground=B(show?Mint:Paper);
        UpdateMap();
    }
    void UpdateMap() {
        if(map==null || map.Visibility!=Visibility.Visible) return;
        map.Display(ag.VisibleResult,cx.VisibleResult,category,query);
    }

    class ConversationMap : DockPanel {
        const string Purple="#C4A5FF", Blue="#75CBFF";
        class Node {
            public string Id,Label,Color,Session;
            public Entry Message;
            public bool Right;
            public Point Pos;
            public Border Box;
            public double W,H;
            public HashSet<string> Words=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        class Edge {
            public Node A,B;
            public Path Curve;
            public bool Timeline;
        }
        readonly List<Node> nodes=new List<Node>();
        readonly List<Edge> links=new List<Edge>();
        readonly MapLayout layout;
        readonly System.Windows.Threading.DispatcherTimer saveDelay=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
        readonly TextBlock saved=T("",Mint,12);
        bool dirty,restore;
        readonly Canvas world=new Canvas();
        readonly Grid viewport=new Grid{ClipToBounds=true,Cursor=Cursors.SizeAll};
        readonly MatrixTransform transform=new MatrixTransform();
        readonly TextBlock status=T("",Gray,12),zoom=T("100%",Gray,12);
        readonly Border detail=new Border{Background=B("#101A26"),Padding=new Thickness(14),BorderBrush=B("#3A5066"),
            BorderThickness=new Thickness(1),Width=350,CornerRadius=new CornerRadius(8),HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(8),Visibility=Visibility.Collapsed};
        readonly Grid stage=new Grid();
        readonly TextBlock empty=T("",Gray,15);
        readonly Button count;
        int limit=4;
        string signature,keyword="",selected;
        Result left,right;
        string category;
        Node drag;
        Point origin,basePos;
        Matrix start;
        bool down,shifted,autoFit=true;
        public ConversationMap(string file) {
            layout=new MapLayout(file);
            limit=layout.Limit;
            restore=layout.Scale>0;
            saveDelay.Tick+=delegate{FlushLayout();};
            SaveStatus(layout.Positions.Count>0?"布局已载入":"自动保存");
            var toolbar=new DockPanel{Height=39,Margin=new Thickness(0,0,0,6)};
            var reset=Btn("重排",ResetLayout);
            reset.ToolTip="清除所有已记住的节点位置并自动排列";
            Add(toolbar,reset,Dock.Right);
            Add(toolbar,Btn("适配",delegate{Fit();Remember();}),Dock.Right);
            Add(toolbar,Btn("+",delegate{Zoom(Center(),1.18);}),Dock.Right);
            zoom.Width=56;zoom.TextAlignment=TextAlignment.Center;
            Add(toolbar,zoom,Dock.Right);
            Add(toolbar,Btn("−",delegate{Zoom(Center(),1/1.18);}),Dock.Right);
            count=Btn("每侧 "+limit+" 条",delegate{
                limit=limit==4?8:4;
                count.Content="每侧 "+limit+" 条";
                signature=null;
                Display(left,right,category,keyword);
                Fit();Remember();
            });
            Add(toolbar,count,Dock.Right);
            saved.Margin=new Thickness(6,0,8,0);
            Add(toolbar,saved,Dock.Right);
            status.TextTrimming=TextTrimming.CharacterEllipsis;
            toolbar.Children.Add(status);
            Add(this,toolbar,Dock.Top);
            var help=T("拖动节点  ·  拖空白处平移  ·  滚轮缩放  ·  单击查看  ·  实线连接共同词，虚线连接同会话相邻消息",Gray,12);
            help.Margin=new Thickness(0,0,0,8);
            Add(this,help,Dock.Top);
            var dots=new DrawingGroup();
            dots.Children.Add(new GeometryDrawing(B("#0B121B"),null,new RectangleGeometry(new Rect(0,0,22,22))));
            dots.Children.Add(new GeometryDrawing(B("#253549"),null,new EllipseGeometry(new Point(11,11),1,1)));
            viewport.Background=new DrawingBrush(dots){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,22,22)};
            world.RenderTransform=transform;
            viewport.Children.Add(world);
            empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.IsHitTestVisible=false;
            viewport.Children.Add(empty);
            stage.Children.Add(viewport);
            stage.Children.Add(detail);
            Children.Add(stage);
            viewport.SizeChanged+=delegate{ApplyView();};
            viewport.MouseWheel+=(s,e)=>{if(!down) Zoom(e.GetPosition(viewport),e.Delta>0?1.13:1/1.13);e.Handled=true;};
            viewport.MouseLeftButtonDown+=(s,e)=>{
                var obj=e.OriginalSource as DependencyObject;
                drag=null;
                while(obj!=null && obj!=viewport) {
                    var b=obj as Border;
                    if(b!=null && b.Tag is Node) {drag=(Node)b.Tag;break;}
                    obj=obj is Visual?VisualTreeHelper.GetParent(obj):LogicalTreeHelper.GetParent(obj);
                }
                if(drag!=null) {basePos=drag.Pos;Panel.SetZIndex(drag.Box,10);}
                origin=e.GetPosition(viewport);start=transform.Matrix;
                shifted=false;down=viewport.CaptureMouse();e.Handled=true;
            };
            viewport.MouseMove+=(s,e)=>{
                if(!down) return;
                Vector delta=e.GetPosition(viewport)-origin;
                if(!shifted && delta.Length<4) return;
                shifted=true;autoFit=false;
                if(drag==null) {var m=start;m.Translate(delta.X,delta.Y);transform.Matrix=m;}
                else MoveNode(drag,basePos+delta/start.M11);
            };
            viewport.MouseLeftButtonUp+=delegate{
                if(!down) return;
                var n=drag;
                down=false;viewport.ReleaseMouseCapture();
                if(shifted) Remember();
                else Select(n==null || selected==n.Id?null:n);
                Display(left,right,category,keyword);
            };
            viewport.LostMouseCapture+=delegate{if(down && shifted) Remember();down=false;drag=null;};
        }
        void SaveStatus(string label) {
            saved.Text=layout.Problem==null?label:"布局异常";
            saved.Foreground=B(layout.Problem==null?Mint:"#FFB576");
            saved.ToolTip=layout.Problem??"拖动后自动保存在本机，最多记住 200 个节点";
        }
        void ResetLayout() {
            layout.Clear();restore=false;Select(null);Rebuild();Fit();Remember();
        }
        void Remember(bool later=false) {
            restore=false;
            layout.Limit=limit;
            layout.Scale=autoFit?0:transform.Matrix.M11;
            var center=Center();
            layout.Offset=new Point(transform.Matrix.OffsetX-center.X,transform.Matrix.OffsetY-center.Y);
            dirty=true;
            saveDelay.Stop();
            if(later) saveDelay.Start(); else FlushLayout();
        }
        public void FlushLayout() {
            saveDelay.Stop();
            if(!dirty) return;
            dirty=!layout.Save();
            SaveStatus("布局已保存");
        }
        void ApplyView() {
            if(viewport.ActualWidth<1 || viewport.ActualHeight<1 || nodes.Count==0) return;
            if(restore) {
                restore=false;
                var center=Center();
                double z=layout.Scale;
                var m=new Matrix(z,0,0,z,center.X+layout.Offset.X,center.Y+layout.Offset.Y);
                var area=new Rect(viewport.RenderSize);
                if(nodes.Any(n=>area.Contains(m.Transform(n.Pos)))) {
                    transform.Matrix=m;autoFit=false;
                    zoom.Text=z.ToString("0%");
                    return;
                }
            }
            if(autoFit) Fit();
        }
        Point Center() {return new Point(viewport.ActualWidth/2,viewport.ActualHeight/2);}
        void Zoom(Point anchor,double factor) {
            Matrix m=transform.Matrix;
            double scale=Math.Max(.18,Math.Min(3,m.M11*factor));
            factor=scale/m.M11;
            m.ScaleAt(factor,factor,anchor.X,anchor.Y);
            transform.Matrix=m;autoFit=false;
            zoom.Text=scale.ToString("0%");
            Remember(true);
        }
        void Fit() {
            autoFit=true;
            if(nodes.Count==0 || viewport.ActualWidth<1 || viewport.ActualHeight<1) return;
            var rect=Rect.Empty;
            foreach(var n in nodes) rect.Union(new Rect(n.Pos.X-n.W/2,n.Pos.Y-n.H/2,n.W,n.H));
            double scale=Math.Min(1.22,Math.Min(viewport.ActualWidth/(rect.Width+76),viewport.ActualHeight/(rect.Height+36)));
            var center=Center();
            transform.Matrix=new Matrix(scale,0,0,scale,center.X-(rect.Left+rect.Width/2)*scale,center.Y-(rect.Top+rect.Height/2)*scale);
            zoom.Text=scale.ToString("0%");
        }
        IEnumerable<Node> Recent(Result data,bool isRight) {
            if(data==null || data.Current==null) yield break;
            int i=0;
            foreach(var e in data.Current.Rows) {
                if(!Entry.Matches(e.Kind,e.Phase,category) || e.Body.IndexOf(keyword,StringComparison.OrdinalIgnoreCase)<0) continue;
                if(i++>=limit) break;
                string session=e.SessionId??data.Current.Id;
                var id=MapLayout.Key((isRight?"C":"A")+session+":"+e.Utc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    +":"+e.Body.Substring(0,Math.Min(e.Body.Length,256)));
                yield return new Node{Id=id,Message=e,Session=session,Right=isRight,Color=isRight?Blue:Purple,
                    Label=Snippet(e,keyword),W=310,H=100};
            }
        }
        public void Display(Result a,Result c,string filter,string key) {
            left=a;right=c;category=filter;keyword=key;
            if(down) return;
            var batch=Recent(a,false).Concat(Recent(c,true)).ToList();
            string check=String.Join("|",batch.Select(x=>x.Id+":"+x.Message.Body.GetHashCode()))+"#"+key+"#"+filter+"#"+(a==null?"":a.Alert)+(c==null?"":c.Alert);
            if(check==signature) return;
            signature=check;
            nodes.Clear();nodes.AddRange(batch);
            Rebuild();
        }
        static readonly Regex terms=new Regex(@"[A-Za-z][A-Za-z0-9_+-]{2,28}|科研终端|思维导图|对话导图|关键词|高亮|可视化|时间范围|历史记录|历史消息|归档|私有仓库|仓库|对话|会话|日志|搜索|筛选|分类|复算|患者|分割|体素|基线|预处理|重采样|后处理|消融|训练|推理|显存|梯度|损失|学习率|检查点|数据集|测试集|验证集|性能|速度|评测|巡检|磁盘|配置|备份|启动|编译|源码|上传|下载|快捷方式|浏览器|刷新|窗口|桌面|版本|页面|双栏|模型|实验|任务|测试");
        static readonly HashSet<string> ignore=new HashSet<string>("the and for with from that this https http com www not are true false null var new string return text div class button span".Split(' '),StringComparer.OrdinalIgnoreCase);
        void Rebuild() {
            world.Children.Clear();links.Clear();
            nodes.RemoveAll(n=>n.Message==null);
            var cards=nodes.ToArray();
            foreach(var side in cards.GroupBy(n=>n.Right)) {
                int row=0;
                var prev=new Dictionary<string,Node>();
                foreach(var n in side) {
                    n.Pos=new Point(n.Right?366:-366,(row++-(side.Count()-1)/2.0)*124);
                    Node last;
                    if(prev.TryGetValue(n.Session,out last)) Connect(last,n,true);
                    prev[n.Session]=n;
                    n.Words.Clear();
                    string sample=n.Label+" "+n.Message.Body.Substring(0,Math.Min(n.Message.Body.Length,360));
                    foreach(Match m in terms.Matches(sample)) if(!ignore.Contains(m.Value)) n.Words.Add(m.Value);
                    if(keyword.Length>0) n.Words.Add(keyword);
                }
            }
            var topics=cards.SelectMany(n=>n.Words).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(w=>new {Word=w,Items=cards.Where(n=>n.Words.Contains(w)).ToList()})
                .Where(x=>x.Items.Count>=2)
                .OrderByDescending(x=>x.Word.Equals(keyword,StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x=>x.Items.Any(n=>n.Right) && x.Items.Any(n=>!n.Right))
                .ThenByDescending(x=>x.Items.Count(n=>n.Label.IndexOf(x.Word,StringComparison.OrdinalIgnoreCase)>=0))
                .ThenByDescending(x=>x.Items.Count).ThenByDescending(x=>x.Word.Length).ThenBy(x=>x.Word,StringComparer.Ordinal);
            var hubs=new List<Node>();
            foreach(var t in topics) {
                if(hubs.Count>=limit+1) break;
                var members=t.Items.Where(n=>links.Count(l=>!l.Timeline && l.A==n)<2).ToList();
                if(members.Count<2) continue;
                var hub=new Node{Id=MapLayout.Key("T:"+t.Word.ToUpperInvariant()),Label=t.Word,W=154,H=48,Color=Mint,
                    Pos=new Point(0,members.Average(n=>n.Pos.Y))};
                hubs.Add(hub);
                foreach(var member in members) Connect(member,hub,false);
            }
            int j=0;
            foreach(var h in hubs.OrderBy(n=>n.Pos.Y)) {
                h.Pos=new Point(0,(j++-(hubs.Count-1)/2.0)*92);nodes.Add(h);
            }
            var moved=layout.Positions;
            foreach(var n in nodes.Where(x=>moved.ContainsKey(x.Id))) n.Pos=moved[n.Id];
            var placed=nodes.Where(x=>moved.ContainsKey(x.Id)).ToList();
            foreach(var n in nodes.Where(x=>!moved.ContainsKey(x.Id))) {
                while(placed.Any(p=>Math.Abs(n.Pos.X-p.Pos.X)<(n.W+p.W)/2+5 && Math.Abs(n.Pos.Y-p.Pos.Y)<(n.H+p.H)/2+5))
                    n.Pos+=new Vector(0,n.H+20);
                placed.Add(n);
            }
            foreach(var n in nodes) DrawNode(n);
            foreach(var edge in links) Route(edge);
            status.Text=String.Format("当前页  ·  {0} 条消息   /   {1} 个共同词",cards.Length,hubs.Count);
            if((left!=null && left.Alert!="") || (right!=null && right.Alert!="")) status.Text+="  ·  日志有提示，请查看双栏";
            empty.Text=cards.Length==0?"当前筛选下没有消息":"";
            Select(nodes.FirstOrDefault(n=>n.Id==selected));
            ApplyView();
        }
        void DrawNode(Node n) {
            bool topic=n.Message==null;
            var panel=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var box=new Border{Width=n.W,Height=n.H,CornerRadius=new CornerRadius(topic?24:10),Child=panel,
                BorderThickness=new Thickness(1.3),Padding=new Thickness(14,0,14,0),Tag=n,Cursor=Cursors.Hand,
                Background=B(topic?"#10352F":n.Right?"#10263A":"#221D36"),ToolTip=n.Label};
            n.Box=box;
            if(!topic) {
                var meta=T((n.Right?"Codex":"Antigravity")+"   "+n.Message.When.ToString("MM/dd HH:mm")+"   "+n.Message.Kind,n.Color,13);
                meta.Margin=new Thickness(0,0,0,6);panel.Children.Add(meta);
            }
            var text=T("",topic?Mint:Paper,topic?16:14);
            if(topic) {text.Text=n.Label;text.TextAlignment=TextAlignment.Center;text.FontWeight=FontWeights.SemiBold;}
            else Highlight(text.Inlines,n.Label,keyword);
            text.TextWrapping=topic?TextWrapping.NoWrap:TextWrapping.Wrap;
            text.TextTrimming=TextTrimming.CharacterEllipsis;
            text.LineHeight=22;text.MaxHeight=topic?24:45;
            panel.Children.Add(text);
            world.Children.Add(box);Position(n);
        }
        void Position(Node n) {
            Canvas.SetLeft(n.Box,n.Pos.X-n.W/2);Canvas.SetTop(n.Box,n.Pos.Y-n.H/2);
        }
        void MoveNode(Node n,Point point) {
            layout.Put(n.Id,point);n.Pos=point;Position(n);
            foreach(var e in links.Where(x=>x.A==n || x.B==n)) Route(e);
        }
        void Connect(Node a,Node b,bool time) {
            var path=new Path{Stroke=B(time?a.Color:Mint),StrokeThickness=time?1.6:2,IsHitTestVisible=false};
            if(time) path.StrokeDashArray=new DoubleCollection{3,4};
            var link=new Edge{A=a,B=b,Curve=path,Timeline=time};
            links.Add(link);world.Children.Add(path);
        }
        void Route(Edge e) {
            Point p=e.A.Pos,q=e.B.Pos;
            var d=new StreamGeometry();
            using(var ctx=d.Open()) {
                ctx.BeginFigure(p,false,false);
                if(e.Timeline) {
                    double x=p.X+(e.A.Right?1:-1)*(e.A.W/2+82);
                    ctx.BezierTo(new Point(x,p.Y),new Point(x,q.Y),q,true,false);
                } else {
                    double x=(p.X+q.X)/2;
                    ctx.BezierTo(new Point(x,p.Y),new Point(x,q.Y),q,true,false);
                }
            }
            d.Freeze();e.Curve.Data=d;
        }
        void Select(Node selectedNode) {
            selected=selectedNode==null?null:selectedNode.Id;
            var neighbors=new List<Node>();
            foreach(var edge in links) {
                bool hit=edge.A==selectedNode || edge.B==selectedNode;
                if(hit) neighbors.Add(edge.A==selectedNode?edge.B:edge.A);
                edge.Curve.Opacity=hit?1:selectedNode==null?.55:.1;
                edge.Curve.StrokeThickness=hit?3:1.7;
            }
            foreach(var n in nodes) {
                n.Box.Opacity=selectedNode==null || n==selectedNode || neighbors.Contains(n)?1:.36;
                n.Box.BorderBrush=B(n==selectedNode?"#FFFFFF":n.Color);
                Panel.SetZIndex(n.Box,n==selectedNode?5:1);
            }
            detail.Visibility=Visibility.Collapsed;
            detail.Child=null;
            if(selectedNode==null) return;
            var item=selectedNode.Message;
            var content=new DockPanel();
            var header=new DockPanel{Margin=new Thickness(0,0,0,10)};
            Add(header,Btn("关闭",delegate{Select(null);}),Dock.Right);
            var name=T(item==null?"共同词  ·  "+selectedNode.Label:(selectedNode.Right?"Codex":"Antigravity")+"  /  "+item.Kind,selectedNode.Color,16);
            name.TextTrimming=TextTrimming.CharacterEllipsis;
            header.Children.Add(name);
            Add(content,header,Dock.Top);
            if(item!=null) {
                Add(content,T(item.When.ToString("yyyy/MM/dd HH:mm:ss")+"  #"+selectedNode.Session.Substring(0,Math.Min(8,selectedNode.Session.Length)),Gray,12),Dock.Top);
                var body=BodyView(item.Body,keyword);body.Margin=new Thickness(0,10,0,0);
                body.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;content.Children.Add(body);
            } else {
                var rows=new StackPanel();
                foreach(var n in neighbors) {
                    var label=T((n.Right?"Codex":"Antigravity")+"   "+n.Message.When.ToString("MM/dd HH:mm"),n.Color,13);
                    var desc=T("",Paper,14);desc.TextWrapping=TextWrapping.Wrap;
                    Highlight(desc.Inlines,Snippet(n.Message,selectedNode.Label),selectedNode.Label);
                    var block=new StackPanel{Margin=new Thickness(0,10,0,10),Cursor=Cursors.Hand,Background=B(Surface)};
                    block.Children.Add(label);block.Children.Add(desc);
                    block.MouseLeftButtonUp+=delegate{Select(n);};
                    rows.Children.Add(block);
                }
                content.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            }
            detail.Child=content;
            detail.HorizontalAlignment=transform.Transform(selectedNode.Pos).X>viewport.ActualWidth/2?HorizontalAlignment.Left:HorizontalAlignment.Right;
            detail.Visibility=Visibility.Visible;
        }
    }
}
