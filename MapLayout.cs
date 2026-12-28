using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Windows;

// The only persisted identifiers are fixed-size fingerprints, never transcripts or search strings.
sealed class MapLayout {
    const int Magic=0x52434D31, MaxNodes=200;
    public readonly Dictionary<string,Point> Positions=new Dictionary<string,Point>();
    readonly List<string> order=new List<string>();
    readonly string path;
    public int Limit=4;
    public double Scale;
    public Point Offset;
    public string Problem;
    public static string Key(string id) {
        using(var hash=SHA256.Create())
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(id)),0,16);
    }
    public MapLayout(string file) {
        path=file;
        if(!File.Exists(path)) return;
        try {
            using(var input=new BinaryReader(File.OpenRead(path))) {
                if(input.ReadInt32()!=Magic) throw new InvalidDataException();
                Limit=input.ReadInt32();
                Scale=input.ReadDouble();
                Offset=ReadPoint(input);
                int count=input.ReadInt32();
                if((Limit!=4 && Limit!=8) || !(Scale>=0 && Scale<=3.001) ||
                   count<0 || count>MaxNodes || input.BaseStream.Length!=36+count*32)
                    throw new InvalidDataException();
                for(int i=0;i<count;i++) {
                    string id=Convert.ToBase64String(input.ReadBytes(16));
                    if(Positions.ContainsKey(id)) throw new InvalidDataException();
                    Put(id,ReadPoint(input));
                }
            }
        } catch(Exception ex) {
            Clear(); Limit=4;
            Problem="布局读取失败，已使用默认布局。"+ex.Message;
        }
    }
    static Point ReadPoint(BinaryReader input) {
        double x=input.ReadDouble(),y=input.ReadDouble();
        if(!(Math.Abs(x)<=1e8 && Math.Abs(y)<=1e8)) throw new InvalidDataException();
        return new Point(x,y);
    }
    public void Put(string id,Point point) {
        if(Positions.ContainsKey(id)) order.Remove(id);
        if(order.Count>=MaxNodes) {
            Positions.Remove(order[0]); order.RemoveAt(0);
        }
        order.Add(id);
        Positions[id]=point;
    }
    public void Clear() {
        Positions.Clear();order.Clear();Scale=0;Offset=new Point();
    }
    public bool Save() {
        string temp=null;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var output=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))) {
                output.Write(Magic);output.Write(Limit);output.Write(Scale);
                output.Write(Offset.X);output.Write(Offset.Y);
                output.Write(order.Count);
                foreach(var id in order) {
                    output.Write(Convert.FromBase64String(id));
                    output.Write(Positions[id].X);output.Write(Positions[id].Y);
                }
                output.Flush();
            }
            if(File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
            Problem=null;return true;
        } catch(Exception ex) {
            Problem="保存布局失败。"+ex.Message;
            return false;
        } finally {
            if(temp!=null && File.Exists(temp)) {
                try {File.Delete(temp);}
                catch(IOException) {}
                catch(UnauthorizedAccessException) {}
            }
        }
    }
}
