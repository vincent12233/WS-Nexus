using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml;
using ExcelDataReader;

namespace WSNexus;

internal static class TabularFiles
{
    internal static readonly string[] InputTypes = [".xlsx",".xls",".xlsm",".xlsb",".csv",".tsv",".txt",".json"];
    internal static readonly string[] OutputTypes = [".xlsx",".csv",".tsv",".txt",".json"];

    internal static IEnumerable<Dictionary<string,string>> Read(string path,bool phoneList=false)
    {
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(phoneList && ext==".vcf"){foreach(var record in PhoneContactFile.Read(path))yield return record;yield break;}
        if(ext==".json"){
            using var input=File.OpenRead(path);
            using var doc=JsonDocument.Parse(input);
            if(doc.RootElement.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("JSON 须为记录数组。");
            foreach(var item in doc.RootElement.EnumerateArray()){
                if(phoneList && item.ValueKind==JsonValueKind.String){yield return Phone(item.GetString()!);continue;}
                if(item.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("每条记录须为字段对象。");
                var row=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach(var p in item.EnumerateObject()){
                    if(p.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object || !row.TryAdd(p.Name,p.Value.ValueKind==JsonValueKind.Null?"":p.Value.ToString()))
                        throw new InvalidDataException("存在重复字段或嵌套数据。");
                }
                yield return row;
            }
            yield break;
        }
        if(phoneList && ext is (".txt" or ".csv" or ".tsv")){
            string? first=File.ReadLines(path).FirstOrDefault(s=>s.Trim().Length>0);
            if(first!=null && first.All(c=>char.IsDigit(c)||"+ ()-".Contains(c))){
                foreach(string line in File.ReadLines(path))if(line.Trim().Length>0)yield return Phone(line.Trim());
                yield break;
            }
        }
        if(!InputTypes.Contains(ext))throw new InvalidDataException("不支持此文件类型。");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream=File.OpenRead(path);
        using var reader=ext is ".csv" or ".tsv" or ".txt" ? ExcelReaderFactory.CreateCsvReader(stream,new ExcelReaderConfiguration{
            AutodetectSeparators=ext==".csv"?[',',';']:ext==".txt"?['\t',',']:['\t'],FallbackEncoding=Encoding.UTF8}) : ExcelReaderFactory.CreateReader(stream);
        bool hasRows=false;
        do{
            if(!reader.Read())continue;
            var headers=Enumerable.Range(0,reader.FieldCount).Select(i=>Convert.ToString(reader.GetValue(i))?.Trim()??"").ToArray();
            if(headers.Where(h=>h!="").GroupBy(h=>h,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))throw new InvalidDataException("表头重复。");
            while(reader.Read()){
                var row=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<headers.Length;i++){
                    if(headers[i].Length==0)continue;
                    var value=reader.GetValue(i);
                    row[headers[i]]=value is DateTime day?day.ToString(headers[i] is "登记日期" or "回表日期" || day.TimeOfDay==TimeSpan.Zero?"yyyy-MM-dd":"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture):Convert.ToString(value,CultureInfo.InvariantCulture)?.Trim()??"";
                }
                if(row.Values.Any(v=>v.Length>0)){hasRows=true;yield return row;}
            }
        }while(reader.NextResult());
        if(!hasRows)throw new InvalidDataException("没有找到数据行。");
    }

    private static Dictionary<string,string> Phone(string number)=>new(StringComparer.OrdinalIgnoreCase){["号码"]=number};

    internal static void Write(string path,string[] headers,IEnumerable<string[]> rows)
    {
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                switch(Path.GetExtension(path).ToLowerInvariant()){
                    case ".vcf" when headers.Contains("号码"): PhoneContactFile.Write(stream,headers,rows);break;
                    case ".xlsx": WriteWorkbook(stream,headers,rows);break;
                    case ".json":
                        using(var json=new Utf8JsonWriter(stream,new(){Indented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})){
                            json.WriteStartArray();
                            foreach(var row in rows){
                                json.WriteStartObject();
                                for(int i=0;i<headers.Length;i++)json.WriteString(headers[i],row[i]);
                                json.WriteEndObject();json.Flush();
                            }
                            json.WriteEndArray();
                        }
                        break;
                    case ".csv": case ".tsv": case ".txt":
                        string separator=Path.GetExtension(path).Equals(".csv",StringComparison.OrdinalIgnoreCase)?",":"\t";
                        using(var writer=new StreamWriter(stream,new UTF8Encoding(true)))
                            foreach(var row in rows.Prepend(headers))writer.WriteLine(string.Join(separator,row.Select(Quote)));
                        break;
                    default: throw new InvalidDataException("不支持此导出格式。");
                }
            }
            File.Move(temp,path,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private static string Quote(string value){
        if(value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@')value="'"+value;
        return "\""+value.Replace("\"","\"\"")+"\"";
    }
    private static void WriteWorkbook(Stream stream,string[] headers,IEnumerable<string[]> rows)
    {
        using var zip=new ZipArchive(stream,ZipArchiveMode.Create,true);
        void Part(string name,string xml){using var writer=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false));writer.Write(xml);}
        const string rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string sheet="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Part("[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
        void Link(string path,string type,string target)=>Part(path,$"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{rel}/{type}\" Target=\"{target}\"/></Relationships>");
        Link("_rels/.rels","officeDocument","xl/workbook.xml");
        Link("xl/_rels/workbook.xml.rels","worksheet","worksheets/sheet1.xml");
        Part("xl/workbook.xml",$"<workbook xmlns=\"{sheet}\" xmlns:r=\"{rel}\"><sheets><sheet name=\"客户数据\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        using var part=zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
        using var xml=XmlWriter.Create(part,new(){Encoding=new UTF8Encoding(false)});
        xml.WriteStartElement("worksheet",sheet);xml.WriteStartElement("sheetData",sheet);
        int count=0;
        foreach(var row in rows.Prepend(headers)){
            if(++count>1048576)throw new InvalidDataException("超出 Excel 行数上限，请选择 CSV 或 JSON。");
            xml.WriteStartElement("row",sheet);
            foreach(var cell in row){
                if(cell.Length>32767)throw new InvalidDataException("字段过长，无法写入 Excel，请使用 JSON。");
                xml.WriteStartElement("c",sheet);xml.WriteAttributeString("t","inlineStr");
                xml.WriteStartElement("is",sheet);xml.WriteStartElement("t",sheet);
                xml.WriteAttributeString("xml","space",null,"preserve");xml.WriteString(cell);
                xml.WriteEndElement();xml.WriteEndElement();xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();xml.WriteEndElement();
    }
}
