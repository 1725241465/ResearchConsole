using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;

public partial class Reader {
    public const int PageSize=30;
    class Pointer {
        public long Offset;
        public int Length;
        public DateTime Utc;
        public string Id,Path,Kind,Phase;
    }
    class FileIndex {
        public long Size,Ticks;
        public bool Partial;
        public List<Pointer> Entries=new List<Pointer>();
    }
    Dictionary<string,FileIndex> index=new Dictionary<string,FileIndex>();
    DateTime? snapshotAt;
    string snapshotAlert;
    string lastQuery="";
    readonly Dictionary<Pointer,bool> found=new Dictionary<Pointer,bool>();
    public void DropHistory() { index.Clear(); snapshotAt=null; lastQuery=""; found.Clear(); }
    static FileStream Open(string path) {
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    static bool Contains(byte[] data,int start,int end,byte[] key) {
        while(start<=end-key.Length) {
            int found=Array.IndexOf(data,key[0],start,end-start);
            if(found<0 || found>end-key.Length) return false;
            int j=1;
            while(j<key.Length && data[found+j]==key[j]) j++;
            if(j==key.Length) return true;
            start=found+1;
        }
        return false;
    }
    Entry Decode(byte[] bytes,int start,int length,FileIndex file,bool full=false,bool summarize=true) {
        try {
            return Parse(Encoding.UTF8.GetString(bytes,start,length).TrimStart('\uFEFF'),full,summarize);
        } catch(ArgumentException) {file.Partial=true;}
          catch(InvalidOperationException) {file.Partial=true;}
          catch(FormatException) {file.Partial=true;}
          catch(OverflowException) {file.Partial=true;}
        return null;
    }
    // Store byte positions, never raw transcript lines. File timestamps only invalidate cache.
    FileIndex Build(FileInfo file,string id,byte[] buffer,byte[] key,CancellationToken stop) {
        long size=file.Length,ticks=file.LastWriteTimeUtc.Ticks;
        var idx=new FileIndex{Size=size,Ticks=ticks};
        using(var stream=Open(file.FullName)) {
            long offset=0;
            int used=0;
            bool oversized=false;
            while(stream.Position<size) {
                stop.ThrowIfCancellationRequested();
                int n=stream.Read(buffer,used,(int)Math.Min(buffer.Length-used,size-stream.Position));
                if(n==0) {idx.Partial=true;break;}
                used+=n;
                int start=0;
                while(start<used) {
                    int end=Array.IndexOf(buffer,(byte)10,start,used-start);
                    if(end<0) {
                        if(stream.Position<size) break;
                        end=used;
                    }
                    stop.ThrowIfCancellationRequested();
                    bool candidate=Contains(buffer,start,end,key);
                    if(oversized && candidate) idx.Partial=true;
                    if(!oversized && candidate) {
                        var e=Decode(buffer,start,end-start,idx);
                        if(e!=null) idx.Entries.Add(new Pointer{Offset=offset+start,Length=end-start,
                            Id=id,Path=file.FullName,Utc=e.Utc,Kind=e.Kind,Phase=e.Phase});
                    }
                    oversized=false;
                    start=Math.Min(end+1,used);
                }
                if(start==0 && used==buffer.Length) {
                    if(Contains(buffer,0,used,key)) idx.Partial=true;
                    oversized=true;
                    // Retain enough overlap to detect a key across block boundaries.
                    start=used-key.Length+1;
                }
                used-=start;
                if(used>0 && start>0) Buffer.BlockCopy(buffer,start,buffer,0,used);
                offset+=start;
            }
        }
        return idx;
    }
    void Reindex(DateTime untilUtc,CancellationToken stop) {
        string alert="";
        var fresh=new Dictionary<string,FileIndex>();
        byte[] buffer=null;
        var key=Encoding.ASCII.GetBytes(cx?"output_text":"PLANNER_RESPONSE");
        try {
            foreach(var f in Files()) {
                stop.ThrowIfCancellationRequested();
                string id=Id(f);
                if(id==null) continue;
                try {
                    FileIndex idx;
                    if(!index.TryGetValue(f.FullName,out idx) || idx.Size!=f.Length || idx.Ticks!=f.LastWriteTimeUtc.Ticks || idx.Partial) {
                        if(buffer==null) buffer=new byte[Limit+1];
                        idx=Build(f,id,buffer,key,stop);
                    }
                    fresh[f.FullName]=idx;
                    if(idx.Partial) alert="有不完整或超过 2 MiB 的记录，结果可能不全";
                } catch(IOException) {alert="部分日志暂不可读";}
                  catch(UnauthorizedAccessException) {alert="部分日志无读取权限";}
            }
        } catch(IOException) {alert="部分目录暂不可读";}
          catch(UnauthorizedAccessException) {alert="部分目录无读取权限";}
        index=fresh;
        found.Clear();
        snapshotAt=untilUtc;
        snapshotAlert=alert;
    }
    // Cache only yes/no for the current keyword. Search public text after scope filtering.
    List<Pointer> Search(List<Pointer> scope,string query,Result result,CancellationToken stop) {
        if(!String.Equals(lastQuery,query,StringComparison.OrdinalIgnoreCase)) {
            found.Clear();
            lastQuery=query;
        }
        if(query.Length==0) return scope;
        foreach(var group in scope.Where(p=>!found.ContainsKey(p)).GroupBy(p=>p.Path)) {
            stop.ThrowIfCancellationRequested();
            try {
                using(var stream=Open(group.Key))
                using(var input=new BinaryReader(stream)) {
                    foreach(var p in group.OrderBy(x=>x.Offset)) {
                        stop.ThrowIfCancellationRequested();
                        stream.Position=p.Offset;
                        var bytes=input.ReadBytes(p.Length);
                        var e=bytes.Length==p.Length?Decode(bytes,0,p.Length,index[p.Path],true,false):null;
                        if(e==null || e.Utc!=p.Utc || e.Phase!=p.Phase) {
                            index[p.Path].Partial=true;
                            result.Alert="日志已变化，请刷新历史";
                            continue;
                        }
                        found[p]=e.Body.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                    }
                }
            } catch(IOException) {result.Alert="部分日志暂不可读";}
              catch(UnauthorizedAccessException) {result.Alert="部分日志无读取权限";}
        }
        return scope.Where(p=>found.ContainsKey(p) && found[p]).ToList();
    }
    public Result History(DateTime untilUtc,int hours,string category,string pin,int page,CancellationToken stop,string query="") {
        stop.ThrowIfCancellationRequested();
        DateTime from=hours<0?DateTime.MinValue:untilUtc.AddHours(-hours);
        var result=new Result{Current=new Session{Id=pin??"*"}};
        if(!Directory.Exists(root)) {result.Alert="未找到日志目录";return result;}
        if(snapshotAt!=untilUtc) Reindex(untilUtc,stop);
        result.Alert=snapshotAlert;
        var window=index.Values.SelectMany(f=>f.Entries).Where(x=>x.Utc>=from && x.Utc<=untilUtc)
            .OrderByDescending(x=>x.Utc).ThenBy(x=>x.Id,StringComparer.Ordinal).ThenByDescending(x=>x.Offset).ToList();
        foreach(var group in window.GroupBy(x=>x.Id)) {
            var option=new Session{Id=group.Key};
            option.Rows.Add(new Entry{When=group.First().Utc.ToLocalTime()});
            result.Options.Add(option);
        }
        var matches=window.Where(x=>(pin==null || x.Id==pin) && Entry.Matches(x.Kind,x.Phase,category)).ToList();
        matches=Search(matches,query,result,stop);
        result.Total=matches.Count;
        result.Page=Math.Max(0,Math.Min(page,(result.Total-1)/PageSize));
        foreach(var p in matches.Skip(result.Page*PageSize).Take(PageSize)) {
            stop.ThrowIfCancellationRequested();
            try {
                using(var stream=Open(p.Path))
                using(var input=new BinaryReader(stream)) {
                    stream.Position=p.Offset;
                    var bytes=input.ReadBytes(p.Length);
                    var e=bytes.Length==p.Length?Decode(bytes,0,p.Length,index[p.Path],query.Length>0):null;
                    if(e==null || e.Utc!=p.Utc || e.Kind!=p.Kind || e.Phase!=p.Phase ||
                        (query.Length>0 && e.Body.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)) {
                        index[p.Path].Partial=true;
                        result.Alert="日志已变化，请刷新历史";
                        continue;
                    }
                    e.SessionId=p.Id;
                    result.Current.Rows.Add(e);
                }
            } catch(IOException) {result.Alert="部分日志暂不可读";}
              catch(UnauthorizedAccessException) {result.Alert="部分日志无读取权限";}
        }
        return result;
    }
}
