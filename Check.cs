using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
class Check {
    static void Require(bool ok,string message) {
        if(!ok) throw new Exception(message);
    }
    static void Main() {
        foreach(bool cx in new[]{true,false}) {
            var reader=new Reader(cx,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            var r=reader.Scan(null);
            if(r.Current==null || r.Current.Rows.Count==0 || r.Alert!="") throw new Exception("Read failed "+r.Alert);
            Console.WriteLine("{0} {1} {2} {3}",cx,r.Current.Id,r.Current.Rows.Count,r.Options.Count);
            foreach(var s in r.Options) if(reader.Scan(s.Id).Current.Id!=s.Id) throw new Exception("Pin failed");
            var now=DateTime.UtcNow;
            var clock=Stopwatch.StartNew();
            foreach(int hours in new[]{1,6,24,168,-1}) {
                var h=reader.History(now,hours,"全部分类",null,0,CancellationToken.None);
                Console.WriteLine("range={0} total={1} sessions={2} ms={3} alert={4}",hours,h.Total,h.Options.Count,clock.ElapsedMilliseconds,h.Alert);
                clock.Restart();
                Require(h.Current.Rows.All(e=>e.Utc<=now && (hours<0 || e.Utc>=now.AddHours(-hours))),"Range mismatch");
                if(hours!=-1) continue;
                int seen=0;
                DateTime prior=DateTime.MaxValue;
                for(int i=0;i*Reader.PageSize<h.Total;i++) {
                    var pg=reader.History(now,hours,"全部分类",null,i,CancellationToken.None);
                    foreach(var entry in pg.Current.Rows) {
                        Require(entry.Utc<=prior,"Sort failed");
                        prior=entry.Utc;
                        seen++;
                    }
                }
                Require(seen==h.Total,"Missing page");
                clock.Restart();
                var hits=reader.History(now,hours,"全部分类",null,0,CancellationToken.None,"gpu");
                Console.WriteLine("gpu hits={0} ms={1}",hits.Total,clock.ElapsedMilliseconds);
                int checkedRows=0;
                for(int i=0;i*Reader.PageSize<hits.Total;i++) {
                    var page=reader.History(now,hours,"全部分类",null,i,CancellationToken.None,"GPU");
                    Require(page.Total==hits.Total && page.Alert=="","Cache mismatch");
                    foreach(var hit in page.Current.Rows) {
                        Require(hit.Body.IndexOf("GPU",StringComparison.OrdinalIgnoreCase)>=0,"Invalid hit");
                        checkedRows++;
                    }
                }
                Require(checkedRows==hits.Total,"Missing hits");
                foreach(string kind in new[]{"决策","核验","关注","修正","进度","回复 / 答复","仅看重点"}) {
                    var group=reader.History(now,hours,kind,null,0,CancellationToken.None);
                    Require(group.Current.Rows.All(e=>Entry.Matches(e.Kind,e.Phase,kind)),"Category mismatch");
                    Console.WriteLine("filter={0} total={1}",kind,group.Total);
                }
                var id=h.Options.Last().Id;
                var pinned=reader.History(now,hours,"全部分类",id,0,CancellationToken.None);
                Require(pinned.Total>0 && pinned.Current.Rows.All(e=>e.SessionId==id),"History pin failed");
            }
        }
        var ag=new Reader(false,"");
        var json=@"{""type"":""PLANNER_RESPONSE"",""status"":""DONE"",""source"":""MODEL"",""created_at"":""2026-12-01T12:00:00Z"",""content"":""巡检零报错"",""thinking"":""PRIVATE""}";
        var item=ag.Parse(json);
        if(item.Body!="巡检零报错" || item.Kind!="核验" || ag.Parse(json.Replace("content","other"))!=null ||
            ag.Parse(json.Replace("PLANNER_RESPONSE","GENERIC"))!=null) throw new Exception("AG filter failed");
        var codex=new Reader(true,"");
        var msg=@"{""type"":""response_item"",""timestamp"":""2026-12-01T12:00:00Z"",""payload"":{""role"":""assistant"",""type"":""message"",""phase"":""commentary"",""status"":""completed"",""content"":[{""type"":""output_text"",""text"":""我先检查源码""}]}}";
        if(codex.Parse(msg).Kind!="决策" || codex.Parse(msg.Replace("assistant","user"))!=null) throw new Exception("CX filter failed");
        var tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        var folder=Path.Combine(tmp,@".codex\sessions\2026\12\01");
        var path=Path.Combine(folder,"rollout-"+Guid.NewGuid()+".jsonl");
        Directory.CreateDirectory(folder);
        try {
            var f=new Reader(true,tmp);
            File.WriteAllText(path,msg.Substring(0,msg.Length-1));
            if(f.Scan(null).Current.Rows.Count!=0) throw new Exception("Partial input");
            File.AppendAllText(path,"}\n");
            if(f.Scan(null).Current.Rows.Count!=1) throw new Exception("Update failed");
            var end=new DateTime(2026,12,1,13,0,0,DateTimeKind.Utc);
            File.AppendAllText(path,msg.Replace("12:00:00Z","11:59:59Z")+"\n"+msg.Replace("12:00:00Z","13:00:01Z")+"\n");
            File.AppendAllText(path,new string(' ',2097000)+"\n"+msg.Replace("12:00:00Z","13:00:00Z").Replace("我先检查源码","巡检正常"));
            var window=f.History(end,1,"全部分类",null,0,CancellationToken.None);
            Require(window.Total==2 && window.Current.Rows.Count==2 && window.Current.Rows[0].Kind=="核验","Inclusive window");
            Require(f.History(end,1,"决策",null,0,CancellationToken.None).Total==1,"Decision filter");
            Require(f.History(end,1,"修正",null,0,CancellationToken.None).Total==0,"Empty category");
            Require(f.History(end,-1,"全部分类",null,0,CancellationToken.None).Total==3,"All history excludes future");
            File.AppendAllText(path,"\n"+msg);
            Require(f.History(end.AddSeconds(2),-1,"全部分类",null,0,CancellationToken.None).Total==5,"Refresh failed");
            string large=msg.Replace("我先检查源码","我先检查源码。"+new string('x',12500)+" Dice [v.2]+");
            File.AppendAllText(path,"\n"+large+"\n"+large.Replace("assistant","user"));
            var stamp=end.AddSeconds(3);
            var id2=window.Current.Rows[0].SessionId;
            var deep=f.History(stamp,6,"决策",id2,0,CancellationToken.None,"dice [V.2]+");
            Require(deep.Total==1 && deep.Current.Rows.Single().Body.Contains("Dice [v.2]+"),"Full text search failed");
            Require(f.History(stamp,1,"决策",id2,0,CancellationToken.None,"Dice").Total==0,"Time exclusion");
            Require(f.History(stamp,6,"核验",id2,0,CancellationToken.None,"Dice").Total==0,"Category exclusion");
            Require(f.History(stamp,6,"决策","other",0,CancellationToken.None,"Dice").Total==0,"Pin exclusion");
            Require(f.History(stamp,6,"核验",id2,0,CancellationToken.None,"巡检").Total==1,"Chinese match");
            Require(f.History(stamp,6,"全部分类",null,0,CancellationToken.None,"output_text").Total==0,"Metadata matched");
            Require(f.History(stamp,6,"全部分类",null,0,CancellationToken.None).Total==6,"Clear failed");
        } finally { File.Delete(path); Directory.Delete(folder); }
        Console.WriteLine("PASS");
    }
}
