using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WSNexus;

internal static class CrmQaWorkspace
{
    internal static string? Root { get; private set; }
    internal static string? Identity { get; private set; }
    internal static bool Required => Environment.GetEnvironmentVariable("WSNEXUS_QA_ONLY")=="1";
    internal static string Data => Path.Combine(Root ?? throw new InvalidOperationException("缺少隔离工作区。"), "data");
    private static readonly StringComparison Comparison=StringComparison.OrdinalIgnoreCase;

    internal static void NewInteractiveDemo()
    {
        string id=Guid.NewGuid().ToString("N");
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Temp","WSNexusQA-"+id);
        Directory.CreateDirectory(path);
        using(var marker=new StreamWriter(new FileStream(Path.Combine(path,"qa.identity"),FileMode.CreateNew)))marker.Write("WSNexusQA/1 "+id);
        Bind(new[]{"--qa-workspace",path,"--qa-id",id});
    }

    internal static string[] Bind(string[] args)
    {
        int index=Array.IndexOf(args,"--qa-workspace");
        if(index<0 || index+4!=args.Length || args[index+2]!="--qa-id" || !Guid.TryParseExact(args[index+3],"N",out var id))
            throw new InvalidDataException("验收需要明确的目录与身份。");
        string parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Temp");
        string expected=Path.Combine(parent,"WSNexusQA-"+id.ToString("N"));
        if(!string.Equals(args[index+1],expected,Comparison))throw new InvalidDataException("验收目录与身份不匹配。");
        CheckPath(expected);
        string marker=Path.Combine(expected,"qa.identity");
        CheckFile(marker);
        if(File.ReadAllText(marker).Trim()!="WSNexusQA/1 "+id.ToString("N"))throw new InvalidDataException("验收身份无效。");
        Root=expected;
        Identity=id.ToString("N");
        ValidateFolder(Data);
        return args[..index];
    }

    internal static void ValidateFolder(string path)
    {
        if(Root is null){if(Required)throw new InvalidDataException("禁止回退到真实工作区。");return;}
        string full=Path.GetFullPath(path);
        if(full.IndexOf(':',2)>=0 || Array.Exists(full.Split(Path.DirectorySeparatorChar),part=>part.EndsWith(" ",StringComparison.Ordinal)||part.EndsWith(".",StringComparison.Ordinal)))throw new InvalidDataException("验收路径含有歧义的 Windows 名称。");
        if(!full.StartsWith(Root+Path.DirectorySeparatorChar,Comparison) || !string.Equals(full,path,Comparison))
            throw new InvalidDataException("数据库不在当前验收工作区。");
        CheckPath(full);
        foreach(string name in new[]{"workspace.db","workspace.key","workspace.db-wal","workspace.db-shm","workspace.db-journal"})
            CheckFile(Path.Combine(full,name));
    }

    internal static void VerifyPrimary(string folder,string kind,bool initialize)
    {
        if(Root==null || !(folder.Equals(Data,Comparison) || folder.Equals(Path.Combine(Data,"restart-ordinary"),Comparison)))return;
        string key=Path.Combine(folder,"workspace.key");
        string pin=Path.Combine(folder,"qa.store");
        CheckFile(pin);
        if(!File.Exists(key))
        {
            if(File.Exists(pin) || File.Exists(Path.Combine(folder,"workspace.db")))throw new InvalidDataException("验收库缺少绑定密钥。");
            return;
        }
        string binding=Identity+" "+kind+" "+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(key)));
        if(initialize && !File.Exists(pin)){using var writer=new StreamWriter(new FileStream(pin,FileMode.CreateNew));writer.Write(binding);return;}
        if(!File.Exists(pin) || File.ReadAllText(pin)!=binding)throw new InvalidDataException("验收数据库身份不匹配。");
    }
    internal static void ValidateInputFile(string path)
    {
        if(Root==null)return;
        string full=Path.GetFullPath(path);
        if(full.IndexOf(':',2)>=0 || Array.Exists(full.Split(Path.DirectorySeparatorChar),part=>part.EndsWith(" ",StringComparison.Ordinal)||part.EndsWith(".",StringComparison.Ordinal)))throw new InvalidDataException("验收路径含有歧义的 Windows 名称。");
        if(!full.StartsWith(Root+Path.DirectorySeparatorChar,Comparison) || !string.Equals(full,path,Comparison))
            throw new InvalidDataException("验收进程只能使用当前隔离目录中的文件。");
        CheckPath(Path.GetDirectoryName(full)!);
        CheckFile(full);
    }
    private static void CheckPath(string path)
    {
        for(var item=new DirectoryInfo(path);item!=null;item=item.Parent)
            if((item.Exists || item.LinkTarget!=null) && (item.Attributes & FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("验收路径不允许目录重定向。");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdentity
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        public uint Volume,SizeHigh,SizeLow,LinkCount,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileIdentity identity);
    private static void CheckFile(string path)
    {
        var file=new FileInfo(path);
        if(file.LinkTarget!=null || (file.Exists && (file.Attributes&FileAttributes.ReparsePoint)!=0))
            throw new InvalidDataException("验收文件被重定向。");
        if(!file.Exists)return;
        using var handle=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(!GetFileInformationByHandle(handle,out var info) || info.LinkCount!=1)throw new InvalidDataException("验收文件身份不唯一。");
    }
    internal static void Evidence(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory,"qa-workspace.json"),System.Text.Json.JsonSerializer.Serialize(new {root=Root,id=Identity,data=CrmStore.PreviewDataFolder??Data}));
    }
}
