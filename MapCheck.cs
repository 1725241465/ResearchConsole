using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Reflection;
using System.Collections;
using System.Linq;
using System.IO;

class MapCheck {
    const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Get(object o,string field) {return o.GetType().GetField(field,flags).GetValue(o);}
    static void Do(object o,string method,params object[] args) {o.GetType().GetMethod(method,flags).Invoke(o,args);}
    static void Test(bool ok,string message) {if(!ok) throw new Exception(message);}
    static Result Sample(string id,params string[] labels) {
        var r=new Result{Current=new Session{Id=id}};
        var dt=new DateTime(2026,12,28,10,30,0);
        foreach(var label in labels) {
            var pair=label.Split('|');
            r.Current.Rows.Add(new Entry{When=dt,Utc=dt,Body=pair[1],Title=pair[1],Kind=pair[0],Phase="回复"});
            dt=dt.AddMinutes(-6);
        }
        return r;
    }
    [STAThread] static int Main(string[] args) {
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".layout");
        try {
            var win=(Window)Activator.CreateInstance(typeof(Reader).Assembly.GetType("ConsoleWindow"));
            bool persistence=args.Length==2;
            if(persistence && !new[]{"write","read","reset"}.Contains(args[0])) throw new Exception("Bad test mode");
            win.GetType().GetField("layoutFile",flags).SetValue(win,persistence?args[1]:temp);
            var root=(FrameworkElement)win.Content;
            ((Panel)root).Background=win.Background;
            ((TextBlock)Get(win,"state")).Text="示例数据";
            var a=Sample("aaaaaaaa","核验|已复算 Dice 和 HD95，正在检查边界误差。","决策|优先核对重采样，再比较分割结果。","关注|GPU 显存升高，需要复查训练参数。","进度|整理训练记录，准备下一轮分析。");
            var c=Sample("bbbbbbbb","修正|已修正 HD95 的体素间距。","核验|核对重采样前后空间方向与原点。","核验|完成 GPU 峰值显存测试。","决策|先固定训练配置，再跑对照实验。");
            Do(win,"ToggleMap");
            var m=Get(win,"map");
            Do(m,"Display",a,c,"全部分类","");
            root.Measure(new Size(1150,720));root.Arrange(new Rect(0,0,1150,720));root.UpdateLayout();
            var nodes=(IList)Get(m,"nodes");
            var links=(IList)Get(m,"links");
            Test(nodes.Count>8 && links.Count>6,"missing topics");
            var hub=nodes.Cast<object>().First(x=>(string)Get(x,"Label")=="HD95");
            Test(links.Cast<object>().Count(x=>Get(x,"B")==hub)==2,"missing shared term");
            var view=(Grid)Get(m,"viewport");
            var matrix=(MatrixTransform)Get(m,"transform");
            if(persistence) {
                var point1=new Point(-302.25,-157.5);
                var point2=new Point(23.75,-97.25);
                if(args[0]=="write") {
                    if(File.Exists(args[1])) throw new Exception("Expected isolated test file");
                    ((Button)Get(m,"count")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    hub=nodes.Cast<object>().First(x=>(string)Get(x,"Label")=="HD95");
                    Do(m,"MoveNode",nodes[0],point1);
                    Do(m,"MoveNode",hub,point2);
                    Do(m,"Remember",false);
                    Test(new FileInfo(args[1]).Length==100,"wrong layout size");
                    Do(m,"Zoom",new Point(100,110),1.25);
                    matrix.Matrix=new Matrix(1.1,0,0,1.1,view.ActualWidth/2+47,view.ActualHeight/2-31);
                    Do(m,"Remember",true);
                    Do(win,"ToggleMap");
                } else if(args[0]=="read") {
                    Test((Point)Get(nodes[0],"Pos")==point1 && (Point)Get(hub,"Pos")==point2,"restart coordinates");
                    Test((int)Get(m,"limit")==8,"lost limit");
                    Test(Math.Abs(matrix.Matrix.M11-1.1)<1e-7 && Math.Abs(matrix.Matrix.OffsetX-view.ActualWidth/2-47)<1e-6 &&
                         Math.Abs(matrix.Matrix.OffsetY-view.ActualHeight/2+31)<1e-6,"restart view");
                    Do(m,"ResetLayout");
                } else {
                    Test((Point)Get(nodes[0],"Pos")!=point1 && (Point)Get(hub,"Pos")!=point2,"reset failed");
                    Test(new FileInfo(args[1]).Length==36,"reset file");
                }
                win.Close();Console.WriteLine(args[0]+" PASS");return 0;
            }
            Do(m,"Fit");
            foreach(var node in nodes) {
                var point=matrix.Transform((Point)Get(node,"Pos"));
                var hit=VisualTreeHelper.HitTest(view,point);
                var target=hit==null?null:hit.VisualHit;
                while(target!=null && !(target is Border))
                    target=target is Visual?VisualTreeHelper.GetParent(target):LogicalTreeHelper.GetParent(target);
                Test(target==Get(node,"Box"),"hit test failed: "+point+" actual="+target+" visible="+view.IsVisible+" size="+view.RenderSize+" world="+((Canvas)Get(m,"world")).RenderSize);
            }
            if(args.Length==1) {
                var bmp=new RenderTargetBitmap(1150,720,96,96,PixelFormats.Pbgra32);
                bmp.Render(root);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                using(var output=File.Create(args[0])) encoder.Save(output);
            }
            var path=(System.Windows.Shapes.Path)Get(links[0],"Curve");
            string initial=path.Data.ToString();
            Point destination=new Point(-200,90);
            Do(m,"MoveNode",nodes[0],destination);
            Test(path.Data.ToString()!=initial,"route did not change");
            Do(m,"Zoom",new Point(100,110),1.25);
            Do(m,"Select",hub);
            var detail=(Border)Get(m,"detail");
            Test(detail.Visibility==Visibility.Visible,"topic detail");
            Do(m,"Select",nodes[0]);
            Test(((DockPanel)detail.Child).Children.OfType<TextBox>().Single().Text==a.Current.Rows[0].Body,"message detail");
            c.Current.Rows[0].Body+="更新";
            Do(m,"Display",a,c,"全部分类","");
            Test((Point)Get(nodes[0],"Pos")==destination,"position lost");
            Do(m,"Display",a,c,"核验","GPU");
            Test(nodes.Count==1,"filters");
            Do(m,"Display",a,c,"全部分类","NEVER_FOUND");
            Test(nodes.Count==0 && links.Count==0,"empty filter");
            Do(win,"ToggleMap");win.Close();
            var storage=Get(m,"layout");
            Do(storage,"Clear");
            for(int i=0;i<210;i++) {
                var key=new byte[16];key[0]=(byte)i;
                Do(storage,"Put",Convert.ToBase64String(key),new Point(i,-i));
            }
            Do(storage,"Save");
            Test(new FileInfo(temp).Length==6436,"layout cap");
            var capped=Activator.CreateInstance(storage.GetType(),new object[]{temp});
            Test(((IDictionary)Get(capped,"Positions")).Count==200,"reload cap");
            File.WriteAllText(temp,"bad data");
            var invalid=Activator.CreateInstance(storage.GetType(),new object[]{temp});
            Test(Get(invalid,"Problem")!=null && ((IDictionary)Get(invalid,"Positions")).Count==0,"invalid file");
            Console.WriteLine("MAP PASS");return 0;
        } catch(Exception e) {Console.WriteLine(e);return 1;}
          finally {if(File.Exists(temp)) File.Delete(temp);}
    }
}


