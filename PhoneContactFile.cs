using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WSNexus;

internal static class PhoneContactFile
{
    private static readonly string[] Headers=["手机位置","编号","所属角色","渠道"];
    private static readonly string[] Keys=["X-WS-DEVICE","X-WS-CODE","X-WS-ROLE","X-WS-CHANNEL"];

    internal static IEnumerable<Dictionary<string,string>> Read(string path)
    {
        IEnumerable<string> Lines(){
            string? pending=null;
            foreach(var line in File.ReadLines(path)){
                if(line.StartsWith(' ')||line.StartsWith('\t')){pending+=line[1..];continue;}
                if(pending!=null)yield return pending;
                pending=line;
            }
            if(pending!=null)yield return pending;
        }
        var numbers=new List<string>();var fields=new Dictionary<string,string>();bool inside=false;
        foreach(string line in Lines()){
            if(line.Equals("BEGIN:VCARD",StringComparison.OrdinalIgnoreCase)){inside=true;numbers.Clear();fields.Clear();continue;}
            if(!inside)continue;
            if(line.Equals("END:VCARD",StringComparison.OrdinalIgnoreCase)){
                foreach(var number in numbers)yield return new(fields,StringComparer.OrdinalIgnoreCase){["号码"]=number};
                inside=false;continue;
            }
            int colon=line.IndexOf(':');if(colon<0)continue;
            string key=line[..colon].Split(';')[0].Split('.')[^1].ToUpperInvariant();
            string value=line[(colon+1)..];
            if(key=="TEL")numbers.Add(value.StartsWith("tel:",StringComparison.OrdinalIgnoreCase)?value[4..]:value);
            int index=Array.IndexOf(Keys,key);
            if(index>=0){
                var decoded=new StringBuilder();
                for(int i=0;i<value.Length;i++){
                    if(value[i]=='\\' && i+1<value.Length){char c=value[++i];decoded.Append(c is 'n' or 'N'?'\n':c);}
                    else decoded.Append(value[i]);
                }
                fields[Headers[index]]=decoded.ToString();
            }
        }
        if(inside)throw new InvalidDataException("vCard 联系人记录不完整。");
    }
    internal static void Write(Stream stream,string[] headers,IEnumerable<string[]> rows)
    {
        using var writer=new StreamWriter(stream,new UTF8Encoding(false)){NewLine="\r\n"};
        string Escape(string s)=>s.Replace("\\","\\\\").Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\\n").Replace(",","\\,").Replace(";","\\;");
        foreach(var row in rows){
            var fields=headers.Zip(row).ToDictionary();
            string number=fields["号码"];
            writer.WriteLine("BEGIN:VCARD");writer.WriteLine("VERSION:3.0");
            writer.WriteLine("FN:"+Escape(number));writer.WriteLine("N:"+Escape(number)+";;;;");writer.WriteLine("TEL;TYPE=CELL:"+number);
            for(int i=0;i<Keys.Length;i++)if(fields.GetValueOrDefault(Headers[i]) is {Length:>0} value)writer.WriteLine(Keys[i]+":"+Escape(value));
            writer.WriteLine("END:VCARD");
        }
    }
}
