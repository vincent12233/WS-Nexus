using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ExcelDataReader;
using Windows.Storage.Pickers;

namespace WSNexus;

internal static class WorkspaceFiles
{
    public static async Task<string?> Pick(params string[] types)
    {
        var picker=new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
        foreach(var t in types)picker.FileTypeFilter.Add(t);
        return (await picker.PickSingleFileAsync())?.Path;
    }
    internal static async Task<string?> PickCsvDestination(string name)
    {
        var picker=new FileSavePicker{SuggestedFileName=name};
        WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
        picker.FileTypeChoices.Add("CSV 表格",new List<string>{".csv"});
        return (await picker.PickSaveFileAsync())?.Path;
    }
    public static async Task Export(string name,string[] headers,string[][] rows,Func<string,Task<string?>>? destination=null)
    {
        var path=await (destination??PickCsvDestination)(name);
        if(path==null)return;
        string Escape(string value)
        {
            if(value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@')value="'"+value;
            return "\""+value.Replace("\"","\"\"")+"\"";
        }
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var writer=new StreamWriter(temp,false,new UTF8Encoding(true)))
                foreach(var row in rows.Prepend(headers))await writer.WriteLineAsync(string.Join(",",row.Select(Escape)));
            File.Move(temp,path,true);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    public static List<Dictionary<string,string>> Read(string path)=>ReadRows(path).ToList();

    internal static IEnumerable<Dictionary<string,string>> ReadRows(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string ext=Path.GetExtension(path).ToLowerInvariant();
        using var stream=File.OpenRead(path);
        using var reader=ext is ".csv" or ".tsv" ? ExcelReaderFactory.CreateCsvReader(stream,new ExcelReaderConfiguration{
            AutodetectSeparators = [ext==".csv"?',':'\t'],FallbackEncoding=Encoding.UTF8}) : ExcelReaderFactory.CreateReader(stream);
        bool hasRows=false;
        do
        {
            if(!reader.Read())continue;
            var headers=Enumerable.Range(0,reader.FieldCount).Select(i=>Convert.ToString(reader.GetValue(i))?.Trim()??"").ToArray();
            if(headers.Where(h=>h!="").GroupBy(h=>h,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
                throw new InvalidDataException("表头重复，请为每列使用唯一名称。");
            while(reader.Read())
            {
                var row=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<headers.Length;i++)
                {
                    if(headers[i].Length==0)continue;
                    row[headers[i]]=Convert.ToString(reader.GetValue(i),CultureInfo.InvariantCulture)?.Trim()??"";
                }
                if(row.Values.Any(v=>v.Length>0))
                {
                    hasRows=true;
                    yield return row;
                }
            }
        } while(reader.NextResult());
        if(!hasRows)throw new InvalidDataException("没有找到数据行。");
    }
    public static string Field(Dictionary<string,string> row,params string[] aliases)
    {
        foreach(var key in aliases)if(row.TryGetValue(key,out string? value)&&value.Length>0)return value;
        return "";
    }
    internal static string Phone(Dictionary<string,string> row)
    {
        var phone=Field(row,"原始号码","号码","标准号码","phone","raw");
        return phone.StartsWith("'+",StringComparison.Ordinal)?phone[1..]:phone;
    }
}

