using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

public class Entry {
    public DateTime When, Utc;
    public string Body, Title, Kind, Phase, SessionId;
    public static bool Matches(string kind,string phase,string filter) {
        if(filter=="全部分类") return true;
        if(filter=="仅看重点") return kind!=phase;
        if(filter=="进度") return phase=="进度";
        if(filter=="回复 / 答复") return phase=="回复" || phase=="答复";
        return filter==kind;
    }
}
public class Session {
    public string Id, Stamp;
    public bool Clipped, Incomplete;
    public List<Entry> Rows = new List<Entry>();
}
public class Result {
    public int Total, Page;
    public List<Session> Options = new List<Session>();
    public Session Current;
    public string Alert = "";
}
public partial class Reader {
    const int Limit = 2097152;
    readonly bool cx;
    readonly string root;
    Dictionary<string,Session> cache = new Dictionary<string,Session>();
    readonly JavaScriptSerializer parser = new JavaScriptSerializer { MaxJsonLength=Limit, RecursionLimit=64 };
    static readonly string[] kinds = {"修正","关注","决策","核验"};
    static readonly string[] rules = {
        "纠正|更正|撤回|改为|修正|之前.{0,10}有误",
        "风险|异常|阻塞|失败|未核实|暂停|需要确认|冲突|报错",
        "决定|选择|建议|计划|优先|采用|改用|暂不|不再|我会|我先|接下来|下一步",
        "核验|验证|复算|实测|已确认|已完成|通过检查|巡检"
    };
    public Reader(bool codex,string home) {
        cx=codex;
        root=Path.Combine(home,cx ? @".codex\sessions" : @".gemini\antigravity\brain");
    }
    static string S(Map m,string key) {
        object o;
        return m!=null && m.TryGetValue(key,out o) ? o as string : null;
    }
    static string Cut(string s,int n,string suffix) {
        if(s.Length<=n) return s;
        if(char.IsHighSurrogate(s[n-1])) n--;
        return s.Substring(0,n)+suffix;
    }
    static void Summarize(Entry e) {
        bool code=false;
        string first=null;
        foreach(string raw in e.Body.Split('\n')) {
            string line=raw.Trim();
            if(line.StartsWith("```") || line.StartsWith("~~~")) { code=!code; continue; }
            if(code || line=="" || line.StartsWith("|") || line.StartsWith(">") || line.StartsWith("![") || line.StartsWith("---")) continue;
            line=Regex.Replace(line,@"\[([^\]\[]{1,500})\]\([^)]+\)","$1").TrimStart('#','*','-',' ').Replace("**","").Replace("`","");
            if(line=="") continue;
            if(first==null || (first.Length<12 && line.Length>=12)) first=line;
            foreach(string part in Regex.Split(line,"(?<=[。！？])")) {
                string sample=Regex.Replace(Cut(part,180,""),@"(?:无|没有|零|未见|未发现|0\s*(?:个|次)?)\s*(?:异常|失败|报错|冲突|风险)","");
                for(int i=0;i<rules.Length;i++) {
                    if(!Regex.IsMatch(sample,rules[i])) continue;
                    e.Kind=kinds[i];
                    e.Title=Cut(part.Trim(),180,"…");
                    return;
                }
            }
        }
        e.Title=Cut(first??"展开查看消息",180,"…");
    }
    public Entry Parse(string line,bool full=false,bool summarize=true) {
        if(!line.Contains(cx ? "\"output_text\"" : "\"PLANNER_RESPONSE\"")) return null;
        Map m=parser.DeserializeObject(line) as Map;
        string text=null,phase="回复";
        if(cx) {
            if(S(m,"type")!="response_item" || !m.ContainsKey("payload")) return null;
            Map p=m["payload"] as Map;
            if(S(p,"type")!="message" || S(p,"role")!="assistant" || S(p,"status")!="completed") return null;
            if(S(p,"phase")=="commentary") phase="进度";
            else if(S(p,"phase")=="final_answer") phase="答复";
            else return null;
            object[] content=p.ContainsKey("content") ? p["content"] as object[] : null;
            if(content==null) return null;
            text=String.Join("\n",content.OfType<Map>().Where(x=>S(x,"type")=="output_text").Select(x=>S(x,"text")));
        } else {
            if(S(m,"source")!="MODEL" || S(m,"type")!="PLANNER_RESPONSE" || S(m,"status")!="DONE") return null;
            text=S(m,"content");
        }
        DateTimeOffset dt;
        string stamp=S(m,cx?"timestamp":"created_at");
        if(String.IsNullOrWhiteSpace(text) || stamp==null || !Regex.IsMatch(stamp,@"(Z|[+-]\d\d:\d\d)$") ||
           !DateTimeOffset.TryParse(stamp,CultureInfo.InvariantCulture,DateTimeStyles.None,out dt)) return null;
        Entry e=new Entry{When=dt.LocalDateTime,Utc=dt.UtcDateTime,Body=Cut(text,12000,"\n…（仅展示前 12000 字）"),Phase=phase,Kind=phase};
        if(summarize) Summarize(e);
        if(full) e.Body=text;
        return e;
    }
    Session Load(FileInfo f,string id) {
        string signature=f.LastWriteTimeUtc.Ticks+"-"+f.Length;
        Session session;
        if(cache.TryGetValue(f.FullName,out session) && session.Stamp==signature) return session;
        session=new Session{Id=id,Stamp=signature};
        using(var fs=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            long start=Math.Max(0,fs.Length-Limit);
            session.Clipped=start>0;
            fs.Position=start;
            using(var reader=new BinaryReader(fs)) {
                string[] lines=Encoding.UTF8.GetString(reader.ReadBytes(Limit)).Split('\n');
                for(int i=lines.Length-1;i>=(start>0?1:0) && session.Rows.Count<30;i--) {
                    try {
                        Entry e=Parse(lines[i]);
                        if(e!=null) session.Rows.Add(e);
                    } catch(ArgumentException) {session.Incomplete=true;}
                      catch(InvalidOperationException) {session.Incomplete=true;}
                      catch(FormatException) {session.Incomplete=true;}
                      catch(OverflowException) {session.Incomplete=true;}
                }
            }
        }
        return session;
    }
    IEnumerable<FileInfo> Files() {
        var dirs=new DirectoryInfo(root).EnumerateDirectories();
        if(cx) {
            foreach(var year in dirs.Where(d=>Regex.IsMatch(d.Name,@"^\d{4}$")))
            foreach(var month in year.EnumerateDirectories("??"))
            foreach(var day in month.EnumerateDirectories("??"))
            foreach(var file in day.EnumerateFiles("rollout-*.jsonl")) yield return file;
        } else {
            foreach(var dir in dirs) {
                var f=new FileInfo(Path.Combine(dir.FullName,@".system_generated\logs\transcript.jsonl"));
                if(f.Exists) yield return f;
            }
        }
    }
    string Id(FileInfo f) {
        string s=cx?Path.GetFileNameWithoutExtension(f.Name):f.Directory.Parent.Parent.Name;
        if(cx && s.Length>36) s=s.Substring(s.Length-36);
        Guid id;
        return Guid.TryParseExact(s,"D",out id)?s:null;
    }
    public Result Scan(string pin) {
        Result r=new Result();
        if(!Directory.Exists(root)) { r.Alert="未找到日志目录"; return r; }
        var next=new Dictionary<string,Session>();
        try {
            var files=Files().OrderByDescending(f=>f.LastWriteTimeUtc);
            int count=0;
            foreach(var f in files) {
                string id=Id(f);
                if(id==null || (++count>8 && id!=pin)) continue;
                try {
                    var item=Load(f,id);
                    r.Options.Add(item);
                    next[f.FullName]=item;
                } catch(IOException) {r.Alert="部分日志暂不可读";}
                  catch(UnauthorizedAccessException) {r.Alert="部分日志无读取权限";}
            }
            cache=next;
            r.Current=pin==null ? r.Options.OrderByDescending(x=>x.Rows.Count==0 ? DateTime.MinValue : x.Rows[0].When).FirstOrDefault()
                                : r.Options.FirstOrDefault(x=>x.Id==pin);
            if(r.Current==null) r.Alert=pin==null?"未找到会话":"固定会话暂不可读";
            else if(r.Current.Incomplete) r.Alert="部分记录不完整";
        } catch(IOException) {r.Alert="日志目录暂不可读";}
          catch(UnauthorizedAccessException) {r.Alert="日志目录无读取权限";}
        return r;
    }
}
