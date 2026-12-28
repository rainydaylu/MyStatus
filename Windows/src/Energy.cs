using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Globalization;

namespace MyStatus
{
    internal sealed class Energy
    {
        internal sealed class Record
        {
            internal DateTime Time;
            internal double Percent;
            internal bool Ac;
            internal Dictionary<string,double> Shares=new Dictionary<string,double>();
            internal string Serialize(){
                return Time.ToBinary()+"|"+Percent.ToString("R",CultureInfo.InvariantCulture)+"|"+(Ac?"1":"0")+"|"+
                    string.Join(";",Shares.Select(e=>Convert.ToBase64String(Encoding.UTF8.GetBytes(e.Key))+":"+e.Value.ToString("R",CultureInfo.InvariantCulture)));
            }
            internal static Record Read(string line){
                var f=line.Split('|');var r=new Record{Time=DateTime.FromBinary(long.Parse(f[0])),Percent=double.Parse(f[1],CultureInfo.InvariantCulture),Ac=f[2]=="1"};
                foreach(var pair in f[3].Split(';'))if(pair.Length>0){
                    var t=pair.Split(':');r.Shares[Encoding.UTF8.GetString(Convert.FromBase64String(t[0]))]=double.Parse(t[1],CultureInfo.InvariantCulture);}
                return r;
            }
        }
        readonly List<Record> records=new List<Record>();
        readonly Dictionary<string,double> factors=new Dictionary<string,double>();
        internal string PathName;
        internal DateTime LastFit=DateTime.MinValue;
        internal int Windows;
        internal bool StoreError;
        internal double Global=1;
        int written;
        internal Energy(string folder)
        {
            PathName=Path.Combine(folder,"battery.tsv");
            try{if(File.Exists(PathName))foreach(var line in File.ReadLines(PathName))
                try{var r=Record.Read(line);if(r.Time>DateTime.UtcNow.AddDays(-14))records.Add(r);}catch(Exception){}
            }catch(IOException){StoreError=true;}catch(UnauthorizedAccessException){StoreError=true;}
            if(records.Count>0)Fit();
        }
        internal int Count{get{return records.Count;}}
        internal int Factors{get{return factors.Count;}}
        internal Record[] Recent {get{return records.Skip(Math.Max(0,records.Count-120)).ToArray();}}
        internal double Factor(string name,bool precise){double v;return precise&&factors.TryGetValue(name,out v)?v:Global;}
        internal static void Normalize(Record r)
        {
            double total=r.Shares.Values.Sum();if(total<=100)return;
            foreach(var k in r.Shares.Keys.ToArray())r.Shares[k]*=100/total;
        }
        internal void Add(Record r,bool persist)
        {
            if(double.IsNaN(r.Percent)||r.Percent<0||r.Percent>100)return;
            Normalize(r);
            if(records.Count>0&&(r.Time-records.Last().Time).TotalSeconds<55)return;
            records.Add(r);records.RemoveAll(t=>t.Time<r.Time.AddDays(-14));
            if(persist)
            {
                try{
                    Directory.CreateDirectory(Path.GetDirectoryName(PathName));
                    if(written++%1440==0)File.WriteAllLines(PathName,records.Select(q=>q.Serialize()));
                    else File.AppendAllText(PathName,r.Serialize()+Environment.NewLine);
                    StoreError=false;
                }catch(Exception){StoreError=true;}
            }
            if(LastFit.Date<r.Time.Date)Fit();
        }
        internal void Fit()
        {
            LastFit=DateTime.UtcNow;
            double sum=0,weight=0;Windows=0;factors.Clear();
            var denom=new Dictionary<string,double>();var numerator=new Dictionary<string,double>();
            // Non-overlapping, continuous 15-minute discharge windows. Fit only whole-device
            // discharge against activity. Per-app coefficients are shrunk toward the global mean.
            for(int i=15;i<records.Count;i++)
            {
                var first=records[i-15];var last=records[i];var minutes=(last.Time-first.Time).TotalMinutes;
                if(minutes<13||minutes>17||first.Ac||last.Ac)continue;
                double drop=first.Percent-last.Percent;
                if(drop<0||drop>15)continue;
                var shares=new Dictionary<string,double>();bool valid=true;
                for(int j=i-14;j<=i;j++)
                {
                    var r=records[j];var prev=records[j-1];
                    if(r.Ac||r.Percent>prev.Percent+.03||(r.Time-prev.Time).TotalSeconds>92){valid=false;break;}
                    foreach(var e in r.Shares){double t;shares.TryGetValue(e.Key,out t);shares[e.Key]=t+e.Value/15;}
                }
                if(!valid||shares.Count==0)continue;
                double observed=drop*60/minutes,activity=2+shares.Values.Sum();
                sum+=observed;weight+=activity;Windows++;
                foreach(var entry in shares)
                {
                    string key=entry.Key;
                    if(!denom.ContainsKey(key)){denom[key]=0;numerator[key]=0;}
                    denom[key]+=entry.Value;numerator[key]+=entry.Value*observed/activity;
                }
                i+=14;
            }
            if(Windows<3||sum<=0||weight<=0){Global=1;return;}
            Global=Math.Max(.05,Math.Min(4,sum/weight));
            foreach(var e in denom)if(e.Value>5)factors[e.Key]=Math.Max(Global*.35,Math.Min(Global*2.5,
                (numerator[e.Key]+Global*30)/(e.Value+30)));
        }
        internal void Clear()
        {
            if(File.Exists(PathName))File.Delete(PathName);
            records.Clear();factors.Clear();Windows=0;Global=1;LastFit=DateTime.MinValue;
        }
    }
}
