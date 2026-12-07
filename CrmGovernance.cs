using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal const int CurrentVersion=31;
    private const string GovernanceSchema="""
        CREATE TABLE customer_ops(customer_id INTEGER PRIMARY KEY REFERENCES customer,origin TEXT NOT NULL DEFAULT '历史主档',
            owner TEXT NOT NULL DEFAULT '',stage TEXT NOT NULL DEFAULT '',qualification TEXT NOT NULL DEFAULT '');
        CREATE TABLE cleared_message(message_id INTEGER PRIMARY KEY REFERENCES message,cleared_at TEXT NOT NULL);
        CREATE TABLE archived(customer_id INTEGER PRIMARY KEY REFERENCES customer,at TEXT NOT NULL,reason TEXT NOT NULL);
        CREATE VIEW current_customer AS SELECT c.* FROM customer c WHERE NOT EXISTS (SELECT 1 FROM archived a WHERE a.customer_id=c.id);
        CREATE VIEW reporting_customer AS SELECT c.* FROM current_customer c WHERE NOT EXISTS (SELECT 1 FROM excluded e WHERE e.phone=c.phone);
        CREATE INDEX message_retention ON message(account,at,id);
        CREATE TABLE group_observation(account TEXT NOT NULL,group_id TEXT NOT NULL,at TEXT NOT NULL,PRIMARY KEY(account,group_id));
        CREATE TABLE snapshot_event(account TEXT NOT NULL,group_id TEXT NOT NULL,source_id TEXT NOT NULL,at TEXT NOT NULL,complete INTEGER NOT NULL,PRIMARY KEY(account,group_id,source_id));
        CREATE INDEX identity_lookup ON identity_event(account,identity,at);
        CREATE INDEX events_by_customer ON member_event(customer_id,at);
        CREATE TRIGGER initialize_customer_ops AFTER INSERT ON customer BEGIN INSERT INTO customer_ops(customer_id) VALUES(NEW.id); END;
        """;
    private static void UpgradeGovernance(SqliteConnection db)
    {
        Run(db,GovernanceSchema);
        Run(db,"INSERT INTO customer_ops(customer_id) SELECT id FROM customer");
        Run(db,"PRAGMA user_version=3");
    }
    internal sealed record OperationalFields(string Origin,string Owner,string Stage,string Qualification);
    internal OperationalFields OperationalProfile(int id)
    {
        var r=Query("SELECT origin,owner,stage,qualification FROM customer_ops WHERE customer_id=$p0",id).Single();
        return new(r[0],r[1],r[2],r[3]);
    }
    internal void SaveOperationalFields(int id,OperationalFields before,string owner,string stage,string qualification)=>Write(db=>{
        if(Run(db,"""
            UPDATE customer_ops SET owner=$p1,stage=$p2,qualification=$p3
            WHERE customer_id=$p0 AND owner=$p4 AND stage=$p5 AND qualification=$p6
            """,id,owner.Trim(),stage.Trim(),qualification.Trim(),before.Owner,before.Stage,before.Qualification)!=1)
            throw new InvalidOperationException("归属信息已变化，请重新打开主档。");
        foreach(var (label,oldValue,newValue) in new[]{("负责人",before.Owner,owner.Trim()),("运营阶段",before.Stage,stage.Trim()),("客户资质",before.Qualification,qualification.Trim())})
            if(oldValue!=newValue)RecordHistory(db,id,label,oldValue+" → "+newValue);
        Audit(db,"人工维护归属",id.ToString());
    });
    private static void FirstSource(SqliteConnection db,string phone,string source)
    {
        Run(db,"UPDATE customer_ops SET origin=$p1 WHERE customer_id=(SELECT id FROM customer WHERE phone=$p0)",phone,source);
    }

    internal void ArchiveCustomer(int id,string reason,bool restore)=>Write(db=>{
        if(restore)
        {
            if(Run(db,"DELETE FROM archived WHERE customer_id=$p0",id)==0)throw new InvalidOperationException("此档案已恢复。");
        }
        else
        {
            if(string.IsNullOrWhiteSpace(reason))throw new ArgumentException("请填写封存原因。");
            if(Run(db,"INSERT OR IGNORE INTO archived VALUES($p0,$p1,$p2)",id,Now,reason.Trim())==0)throw new InvalidOperationException("此档案已封存。");
        }
        RecordHistory(db,id,restore?"恢复主档":"封存主档",reason.Trim());
        Audit(db,restore?"恢复主档":"封存主档",id.ToString());
    });
    private static void RequireActive(SqliteConnection db,int id)
    {
        if(Scalar(db,"SELECT 1 FROM current_customer WHERE id=$p0",id)==null)throw new InvalidOperationException("档案已封存或不存在。");
    }

    private sealed class WriteLock : IDisposable
    {
        private readonly Mutex mutex;
        internal WriteLock(string name)
        {
            mutex=new Mutex(false,name);
            try{mutex.WaitOne();}catch(AbandonedMutexException){}
        }
        public void Dispose(){mutex.ReleaseMutex();mutex.Dispose();}
    }
    private IDisposable LockWorkspace()=>new WriteLock(@"Local\WSNexus-"+Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(DatabasePath.ToUpperInvariant()))));

    private static void VerifySchema(SqliteConnection db,int version)
    {
        using var expected=ExpectedSchema(version);
        static string[] Definitions(SqliteConnection source)
        {
            using var cmd=Command(source,"SELECT type,name,sql FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' ORDER BY type,name");
            using var reader=cmd.ExecuteReader();var rows=new List<string>();
            while(reader.Read())rows.Add(reader.GetString(0)+"|"+reader.GetString(1)+"|"+reader.GetString(2).ReplaceLineEndings("\n"));
            return rows.ToArray();
        }
        if(!Definitions(expected).SequenceEqual(Definitions(db)))throw new InvalidDataException("备份的资料表、索引或触发器与版本不符。");
    }
    // The schema a database of the given version must have; also used by the regression fixtures that rebuild old databases.
    internal static SqliteConnection ExpectedSchema(int version)
    {
        var expected=new SqliteConnection("Data Source=:memory:");expected.Open();
        Run(expected,Schema);Run(expected,OperationsSchema);
        if(version>=3)Run(expected,GovernanceSchema);
        if(version>=4)Run(expected,MasterSchema);
        if(version>=5)Run(expected,AvatarJobSchema);
        if(version>=6)Run(expected,DepositReviewSchema);
        if(version>=7)Run(expected,AutomationSchema);
        if(version>=8)CreateGuards(expected);
        if(version>=9)Run(expected,GroupSchema);
        if(version>=10)Run(expected,LedgerSchema);
        if(version>=11)Run(expected,BusinessLinkSchema);
        if(version>=12)Run(expected,ConversationEvidenceSchema);
        if(version>=13)Run(expected,GroupExclusionSchema);
        if(version>=14)Run(expected,DeviceRosterSchema);
        if(version>=15)Run(expected,CrossJoinSchema);
        if(version>=16)Run(expected,PrivateDeskSchema);
        if(version>=17)Run(expected,PrivateDirectorySchema);
        if(version>=18)Run(expected,PrivateMediaSchema);
        if(version>=19)Run(expected,ChatCategorySchema);
        if(version>=20)Run(expected,GroupInboxSchema);
        if(version>=21)Run(expected,UnreadSchema);
        if(version>=22)Run(expected,GroupDraftSchema);
        if(version>=23)Run(expected,GroupReportSchema);
        if(version>=24)Run(expected,CustomerListsSchema);
        if(version>=25)Run(expected,GroupSpeechSchema);
        if(version>=26)Run(expected,RegistrySchema);
        if(version>=27)UpgradeDeviceSeats(expected);
        if(version>=28)Run(expected,GroupOutputSchema);
        if(version>=29)Run(expected,CustomerBirthSchema);
        if(version>=30)Run(expected,MessageStatusSchema);
        if(version>=31)Run(expected,MessageActionsSchema);
        return expected;
    }
    private void SaveSnapshot(string path,string key,bool portable)
    {
        var staging=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var source=Open())
            using(var copy=Open(staging,false,key))
            {
                source.BackupDatabase(copy);
                if(portable)
                {
                    Run(copy,"UPDATE account SET folder=''; DELETE FROM feed_state;");
                    Audit(copy,"生成换机副本","已解除本机目录绑定");
                }
                ValidateBackup(copy);
            }
            File.Move(staging,path,true);
            if(portable)RememberExport(path);
            Write(db=>Audit(db,portable?"导出加密资料包":"创建工作区备份",WorkspaceId+" / "+Path.GetFileName(path)+(portable?" / "+FileDigest(path):"")));
        }
        finally {if(File.Exists(staging))File.Delete(staging);}
    }
    internal void ExportPortable(string path,string passphrase)
    {
        if(passphrase.Length<12)throw new ArgumentException("换机口令至少需要 12 个字符。");
        if(!Path.GetExtension(path).Equals(".wsbackup",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("请使用 .wsbackup 文件。");
        using var gate=LockWorkspace();
        SaveSnapshot(path,passphrase,true);
    }
    internal void ImportPortable(string path,string passphrase,string? trustedDigest=null,BackupInfo? confirmed=null)=>RestoreSnapshot(path,passphrase,true,trustedDigest,confirmed);
    private void RestoreSnapshot(string path,string key,bool portable,string? trustedDigest=null,BackupInfo? confirmed=null)
    {
        using var gate=LockWorkspace();
        var staging=Path.Combine(root,"restore-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using var staged=Open(staging,false,password);
            using var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            using(var source=Open(path,true,key)){
                var origin=InspectSource(source,locked,portable,trustedDigest);
                if(confirmed!=null && confirmed!=origin)throw new InvalidDataException("备份自确认后已改变。");
                source.BackupDatabase(staged);
            }
            int version=Convert.ToInt32(Scalar(staged,"PRAGMA user_version"));
            if(version<3)UpgradeGovernance(staged);
            if(version<4)UpgradeMaster(staged);
            if(version<5)UpgradeAvatarJobs(staged);
            if(version<6)UpgradeDepositReview(staged);
            if(version<7)UpgradeAutomation(staged);
            if(version<8)InstallGuards(staged,WorkspaceId,WorkspaceKind);
            if(version<9)UpgradeGroups(staged);
            if(version<10)Run(staged,LedgerSchema);
            if(version<11)Run(staged,BusinessLinkSchema);
            if(version<12)Run(staged,ConversationEvidenceSchema);
            if(version<13)Run(staged,GroupExclusionSchema);
                if(version<14)Run(staged,DeviceRosterSchema);
                if(version<15)Run(staged,CrossJoinSchema);
                if(version<16)Run(staged,PrivateDeskSchema);
                if(version<17)Run(staged,PrivateDirectorySchema);
                if(version<18)Run(staged,PrivateMediaSchema);
                if(version<19)Run(staged,ChatCategorySchema);
                if(version<20)Run(staged,GroupInboxSchema);
                if(version<21)Run(staged,UnreadSchema);
                if(version<22)Run(staged,GroupDraftSchema);
                if(version<23)Run(staged,GroupReportSchema);
                if(version<24)Run(staged,CustomerListsSchema);
                if(version<25)Run(staged,GroupSpeechSchema);
                if(version<26)Run(staged,RegistrySchema);
                if(version<27)UpgradeDeviceSeats(staged);
                if(version<28)Run(staged,GroupOutputSchema);
                if(version<29)Run(staged,CustomerBirthSchema);
                if(version<30)Run(staged,MessageStatusSchema);
                if(version<31)Run(staged,MessageActionsSchema);
            // A restore keeps the active workspace session boundary, even for an older backup.
            if(!string.IsNullOrEmpty(resetGeneration))Run(staged,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",ResetGenerationKey,resetGeneration);
            else Run(staged,"DELETE FROM preference WHERE name=$p0",ResetGenerationKey);
            Run(staged,"UPDATE workspace_origin SET id=$p0,kind=$p1 WHERE singleton=1",WorkspaceId,WorkspaceKind);
            if(portable)Run(staged,"UPDATE account SET folder=''; DELETE FROM feed_state;");
            ValidateBackup(staged);
            Audit(staged,portable?"从口令加密副本换机恢复":"还原本机备份",Path.GetFileName(path));
            Backup();
            using var destination=Open();
            RequireCurrentGeneration(destination);
            staged.BackupDatabase(destination);
        }
        catch(Exception ex) { LogRestoreRejection(ex); throw; }
        finally {if(File.Exists(staging))File.Delete(staging);}
    }
}
