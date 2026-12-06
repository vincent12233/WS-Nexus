using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string ResetGenerationKey="workspace.reset.generation";
    internal const string ResetPhrase="清空当前资料库";
    private string? resetGeneration;
    internal string RuntimeIdentity=>string.IsNullOrEmpty(resetGeneration)?WorkspaceId:resetGeneration;

    private static string ReadResetGeneration(SqliteConnection db){
        var value=Scalar(db,"SELECT value FROM preference WHERE name=$p0",ResetGenerationKey) as string;
        if(value==null)return "";
        if(!Guid.TryParseExact(value,"N",out _))throw new InvalidDataException("工作区运行标识无效。");
        return value;
    }
    private void RequireCurrentGeneration(SqliteConnection db){
        if(ReadResetGeneration(db)!=resetGeneration)throw new InvalidOperationException("资料库已清空，请重新打开工作区。");
    }

    // Called before the shell, feed watchers or linked-device sessions have been started.
    internal void ResetWorkspace(string confirmedIdentity,string confirmation,bool backupFirst=false){
        if(WorkspaceKind!="普通" || confirmedIdentity!=RuntimeIdentity || confirmation!=ResetPhrase)
            throw new InvalidOperationException("清空确认与当前本地资料库不匹配。");
        using var gate=LockWorkspace();
        CrmQaWorkspace.ValidateFolder(root);
        using(var pooled=Open())SqliteConnection.ClearPool(pooled);
        using(var reader=Open(readOnly:true))SqliteConnection.ClearPool(reader);
        try{using var exclusive=File.Open(DatabasePath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException ex){throw new IOException("资料库仍在使用，请先退出打开此工作区的其他 WS Nexus 窗口。",ex);}
        using var target=Open();
        RequireCurrentGeneration(target);
        if(Convert.ToInt32(Scalar(target,"PRAGMA user_version"))!=CurrentVersion || !Equals(Scalar(target,"SELECT kind FROM workspace_origin WHERE id=$p0",WorkspaceId),WorkspaceKind))
            throw new InvalidDataException("目标资料库的身份已改变。");
        using var empty=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=":memory:",Password=password,ForeignKeys=true,Pooling=false
        }.ToString());
        empty.Open();
        UpgradeThrough26(empty,0,false);
        UpgradeDeviceSeats(empty);
        string next=Guid.NewGuid().ToString("N");
        Run(empty,"INSERT INTO preference VALUES($p0,$p1)",ResetGenerationKey,next);
        ValidateBackup(empty);
        if(!Equals(Scalar(empty,"SELECT kind FROM workspace_origin WHERE id=$p0",WorkspaceId),WorkspaceKind))
            throw new InvalidDataException("空资料库初始化失败。");
        if(backupFirst)Backup();
        // SQLite commits the replacement as a single destination transaction.
        empty.BackupDatabase(target);
        resetGeneration=next;
    }
}
