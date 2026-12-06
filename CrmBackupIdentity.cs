using Microsoft.Data.Sqlite;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal sealed record BackupInfo(string Id,string Kind,int Version,string Digest)
    {
        internal string Summary => $"{Kind}工作区 {Id} · 数据库 v{Version}\nSHA-256 {Digest}";
    }
    // Tests use a sibling trust directory in their own temporary sandbox.
    internal static string? TestReceiptDirectory {get;set;}
    private static string ReceiptDirectory => TestReceiptDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WSNexus-V5","BackupReceipts");
    private static string FileDigest(string path)
    {
        using var file=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }
    private void RememberExport(string path)
    {
        using var stream=File.OpenRead(path);
        var digest=Convert.ToHexString(SHA256.HashData(stream));
        Directory.CreateDirectory(ReceiptDirectory);
        var stamp=ProtectedData.Protect(Encoding.UTF8.GetBytes(digest+"|"+WorkspaceKind+"|"+WorkspaceId),null,DataProtectionScope.CurrentUser);
        var target=Path.Combine(ReceiptDirectory,digest);
        var temp=target+"."+Guid.NewGuid().ToString("N");
        try{File.WriteAllBytes(temp,stamp);File.Move(temp,target,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private void LogRestoreRejection(Exception error)
    {
        using var gate=LockWorkspace();
        File.AppendAllText(Path.Combine(root,"restore-audit.jsonl"),System.Text.Json.JsonSerializer.Serialize(
            new{utc=DateTimeOffset.UtcNow,target=WorkspaceId,operation="拒绝恢复",reason=error.GetType().Name})+Environment.NewLine);
    }
    internal BackupInfo InspectBackup(string path,string? passphrase=null,string? trustedDigest=null)
    {
        try{
            using var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            using var db=Open(path,true,passphrase??password);
            return InspectSource(db,locked,passphrase!=null,trustedDigest);
        }catch(Exception ex){LogRestoreRejection(ex);throw;}
    }
    private BackupInfo InspectSource(SqliteConnection db,Stream stream,bool portable,string? trustedDigest)
    {
        ValidateBackup(db);
        int version=Convert.ToInt32(Scalar(db,"PRAGMA user_version"));
        var digest=Convert.ToHexString(SHA256.HashData(stream));
        if(version<8 && portable)throw new InvalidDataException("旧换机包缺少可验证的工作区来源。请从原工作区重新导出。");
        string id=version<8?WorkspaceId:(Scalar(db,"SELECT id FROM workspace_origin WHERE singleton=1") as string??"");
        string kind=version<8?WorkspaceKind:(Scalar(db,"SELECT kind FROM workspace_origin WHERE singleton=1") as string??"");
        if(id.Length!=32 || kind!=WorkspaceKind || (!portable && id!=WorkspaceId))
            throw new InvalidDataException("备份来源与目标工作区不兼容。");
        if(kind=="普通" && Scalar(db,"SELECT 1 FROM preference WHERE name='demo-seeded'")!=null)
            throw new InvalidDataException("普通工作区不能恢复演示资料。");
        if(portable && !string.Equals(digest,trustedDigest?.Trim(),StringComparison.OrdinalIgnoreCase))
        {
            var receipt=Path.Combine(ReceiptDirectory,digest);
            if(!File.Exists(receipt) || Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(receipt),null,DataProtectionScope.CurrentUser))!=digest+"|"+kind+"|"+id)
                throw new InvalidDataException("此设备无法确认资料包来源。请从来源设备的导出记录独立核对并输入 SHA-256。");
        }
        ValidateAccountRows(db);
        if(version>=8 && Scalar(db,"""
            SELECT 1 FROM receipt r
            WHERE r.status NOT IN ('已读','已送达','明确未读')
               OR NOT EXISTS(SELECT 1 FROM tracked t WHERE t.account=r.account AND t.group_id=r.group_id AND t.message_id=r.message_id)
               OR NOT EXISTS(SELECT 1 FROM member m WHERE m.account=r.account AND m.group_id=r.group_id AND m.customer_id=r.customer_id)
            LIMIT 1
            """)!=null)throw new InvalidDataException("备份包含缺少归属或状态异常的阅读回执。");
        if(version>=9 && (Scalar(db,"SELECT 1 FROM group_inbox i LEFT JOIN account a ON a.name=i.account WHERE a.kind IS NULL OR a.kind<>'专用 WS' LIMIT 1")!=null ||
            Scalar(db,"SELECT 1 FROM receipt r WHERE NOT EXISTS(SELECT 1 FROM tracking_target x WHERE x.account=r.account AND x.group_id=r.group_id AND x.message_id=r.message_id AND x.customer_id=r.customer_id) LIMIT 1")!=null))
            throw new InvalidDataException("备份的事件归属或阅读名单不完整。");
        return new(id,kind,version,digest);
    }
    private static void ValidateAccountRows(SqliteConnection db)
    {
        foreach(var table in new[]{"message","draft"})
            if(Scalar(db,$"SELECT 1 FROM {table} r LEFT JOIN account a ON a.name=r.account WHERE a.kind IS NULL OR a.kind<>'普通 WS' LIMIT 1")!=null)
                throw new InvalidDataException("资料中含有账号权限不兼容的私聊资料。");
        foreach(var table in GroupTables)
        {
            if(Scalar(db,"SELECT 1 FROM sqlite_schema WHERE type='table' AND name=$p0",table)==null)continue;
            if(Scalar(db,$"SELECT 1 FROM {table} r LEFT JOIN account a ON a.name=r.account WHERE a.kind IS NULL OR a.kind<>'专用 WS' LIMIT 1")!=null)
                throw new InvalidDataException("资料中含有账号权限不兼容的群组资料。");
        }
    }
}
