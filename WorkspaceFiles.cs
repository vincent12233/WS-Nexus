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
    internal static Task<string?> PickTableDestination(string name)=>PickDestination(name,TabularFiles.OutputTypes);
    internal static Task<string?> PickPhoneDestination(string name)=>PickDestination(name,[..TabularFiles.OutputTypes,".vcf"]);
    private static async Task<string?> PickDestination(string name,string[] extensions)
    {
        var picker=new FileSavePicker{SuggestedFileName=name};
        WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
        foreach(var ext in extensions)picker.FileTypeChoices.Add(ext[1..].ToUpperInvariant(),new List<string>{ext});
        return (await picker.PickSaveFileAsync())?.Path;
    }
    public static async Task Export(string name,string[] headers,IEnumerable<string[]> rows,Func<string,Task<string?>>? destination=null)
    {
        var path=await (destination??PickTableDestination)(name);
        if(path!=null)await Task.Run(()=>TabularFiles.Write(path,headers,rows));
    }
    public static List<Dictionary<string,string>> Read(string path)=>ReadRows(path).ToList();
    internal static IEnumerable<Dictionary<string,string>> ReadRows(string path)=>TabularFiles.Read(path);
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

