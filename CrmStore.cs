using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private readonly string root;
    private readonly string password;
    internal string DatabasePath => Path.Combine(root,"workspace.db");
    internal string BackupFolder => Path.Combine(root,"备份");
    internal static string? PreviewDataFolder {get;set;}
    internal static bool DemoMode { get; set; }
    internal static string LocalFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WSNexus-V5", "Workspace");
    private static readonly object CurrentLock = new();
    private static CrmStore? current;
    private static CrmStore OpenCurrent()
    {
        if(Environment.GetEnvironmentVariable("WSNEXUS_QA_ONLY")=="1" && PreviewDataFolder==null)
            throw new InvalidOperationException("验收进程缺少隔离工作区。");
        var folder = PreviewDataFolder ?? (DemoMode ? Path.Combine(Path.GetDirectoryName(LocalFolder)!, "DemoWorkspace") : LocalFolder);
        var store = new CrmStore(folder, seedCustomers: DemoMode);
        if (DemoMode) { store.SeedDemo(); if(!CrmQaWorkspace.Required) store.SeedDemoChat(); }
        return store;
    }
    public static CrmStore Current
    {
        get { lock (CurrentLock) return current ??= OpenCurrent(); }
    }
    internal string WorkspaceKind { get; }
    internal string WorkspaceId { get; }
    public CrmStore(string folder, bool seedCustomers = true, bool? demoWorkspace = null)
    {
        WorkspaceKind = (demoWorkspace ?? seedCustomers) ? "演示" : "普通";
        if(seedCustomers && WorkspaceKind=="普通")throw new ArgumentException("普通工作区禁止演示种子。");
        CrmQaWorkspace.ValidateFolder(folder);
        root = Directory.CreateDirectory(folder).FullName;
        SQLitePCL.Batteries_V2.Init();
        var keyFile = Path.Combine(root,"workspace.key");
        using var initLock = new System.Threading.Mutex(false,@"Local\WSNexus-Workspace-Initialize");
        try { initLock.WaitOne(); } catch (System.Threading.AbandonedMutexException) { }
        try
        {
            CrmQaWorkspace.VerifyPrimary(root,WorkspaceKind,false);
            if (!File.Exists(keyFile))
            {
                if (File.Exists(DatabasePath)) throw new InvalidDataException("缺少此资料库的 Windows 密钥。");
                var temp = keyFile+"."+Guid.NewGuid().ToString("N");
                File.WriteAllBytes(temp,ProtectedData.Protect(RandomNumberGenerator.GetBytes(32),null,DataProtectionScope.CurrentUser));
                File.Move(temp,keyFile);
                CrmQaWorkspace.VerifyPrimary(root,WorkspaceKind,true);
            }
            password = Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(keyFile),null,DataProtectionScope.CurrentUser));
            WorkspaceId = Convert.ToHexString(SHA256.HashData(Convert.FromHexString(password)))[..32];
            using var db = Open();
            if (Scalar(db,"PRAGMA cipher_version") is not string) throw new InvalidOperationException("SQLCipher 加密组件未加载。");
            var version = Convert.ToInt32(Scalar(db,"PRAGMA user_version"));
            if (version > CurrentVersion) throw new InvalidDataException("此资料库由更新版本创建。");
            if(version>=8 && version<CurrentVersion){
                if(!Equals(Scalar(db,"SELECT kind FROM workspace_origin WHERE id=$p0",WorkspaceId),WorkspaceKind))throw new InvalidDataException("升级前工作区身份不匹配。");
                Directory.CreateDirectory(BackupFolder);
                var file=Path.Combine(BackupFolder,"pre-v"+(version+1)+"-"+Guid.NewGuid().ToString("N")+".db");
                using var snapshot=Open(file,false,password);
                db.BackupDatabase(snapshot);
                ValidateBackup(snapshot);
            }
            if(version<CurrentVersion)Write(target=>UpgradeThrough26(target,version,seedCustomers));
            if(version<27){using var deviceGate=LockWorkspace();UpgradeDeviceSeats(db);}
            // Device seats stamp v27 themselves, so the group translation table is added afterwards.
            if(version<28)Write(target=>Run(target,GroupOutputSchema));
            // The creation marker is appended after v28 so existing databases keep their data untouched.
            if(version<29)Write(target=>Run(target,CustomerBirthSchema));
            if(version<30)Write(target=>Run(target,MessageStatusSchema));
            if(version<31)Write(target=>Run(target,MessageActionsSchema));
            if (!Equals(Scalar(db,"SELECT kind FROM workspace_origin WHERE id=$p0",WorkspaceId),WorkspaceKind))
                throw new InvalidDataException("工作区身份或类型与密钥不一致。");
            resetGeneration=ReadResetGeneration(db);
        }
        finally { initLock.ReleaseMutex(); }
    }

    private void UpgradeThrough26(SqliteConnection target,int version,bool seedCustomers)
    {
        if(version==0){Run(target,Schema);if(seedCustomers)Seed(target);Run(target,"PRAGMA user_version=1");}
        if(version<2){Run(target,OperationsSchema);Run(target,"PRAGMA user_version=2");}
        if(version<3)UpgradeGovernance(target);
        if(version<4)UpgradeMaster(target);
        if(version<5)UpgradeAvatarJobs(target);
        if(version<6)UpgradeDepositReview(target);
        if(version<7)UpgradeAutomation(target);
        if(version<8)InstallGuards(target,WorkspaceId,WorkspaceKind);
        if(version<9)UpgradeGroups(target);
        if(version<10)Run(target,LedgerSchema);
        if(version<11)Run(target,BusinessLinkSchema);
        if(version<12)Run(target,ConversationEvidenceSchema);
        if(version<13)Run(target,GroupExclusionSchema);
        if(version<14)Run(target,DeviceRosterSchema);
        if(version<15)Run(target,CrossJoinSchema);
        if(version<16)Run(target,PrivateDeskSchema);
        if(version<17)Run(target,PrivateDirectorySchema);
        if(version<18)Run(target,PrivateMediaSchema);
        if(version<19)Run(target,ChatCategorySchema);
        if(version<20)Run(target,GroupInboxSchema);
        if(version<21)Run(target,UnreadSchema);
        if(version<22)Run(target,GroupDraftSchema);
        if(version<23)Run(target,GroupReportSchema);
        if(version<24)Run(target,CustomerListsSchema);
        if(version<25)Run(target,GroupSpeechSchema);
        if(version<26)Run(target,RegistrySchema);
    }

    private SqliteConnection Open(string? path=null, bool readOnly=false,string? passphrase=null)
    {
        if(path!=null)CrmQaWorkspace.ValidateInputFile(path);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=path ?? DatabasePath, Password=passphrase??password, Pooling=path==null, ForeignKeys=true,
            Mode=readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,DefaultTimeout=8 }.ToString());
        try { db.Open(); return db; } catch { db.Dispose(); throw; }
    }

    private static SqliteCommand Command(SqliteConnection db,string sql,params object?[] values)
    {
        var cmd=db.CreateCommand();
        cmd.CommandText=sql;
        for(int i=0;i<values.Length;i++) cmd.Parameters.AddWithValue("$p"+i,values[i] ?? DBNull.Value);
        return cmd;
    }
    private static int Run(SqliteConnection db,string sql,params object?[] values)
    { using var cmd=Command(db,sql,values); return cmd.ExecuteNonQuery(); }
    private static object? Scalar(SqliteConnection db,string sql,params object?[] values)
    { using var cmd=Command(db,sql,values); return cmd.ExecuteScalar(); }
    private void Write(Action<SqliteConnection> action)
    {
        using var gate=LockWorkspace();
        using var db=Open();
        Run(db,"BEGIN IMMEDIATE");
        try { if(resetGeneration!=null)RequireCurrentGeneration(db); action(db); Run(db,"COMMIT"); } catch { Run(db,"ROLLBACK"); throw; }
    }
    private static string Now => DateTimeOffset.UtcNow.ToString("O");
    private static void Audit(SqliteConnection db,string action,string detail) =>
        Run(db,"INSERT INTO audit(at,action,detail) VALUES($p0,$p1,$p2)",Now,action,detail);

    private const string CustomerBirthSchema="""
        CREATE TABLE IF NOT EXISTS customer_created(customer_id INTEGER PRIMARY KEY REFERENCES customer,at TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS mark_customer_created AFTER INSERT ON customer BEGIN
            INSERT OR IGNORE INTO customer_created(customer_id,at) VALUES(NEW.id,strftime('%Y-%m-%d %H:%M:%S','now','localtime'));
        END;
        PRAGMA user_version=29;
        """;
    private const string Schema="""
        CREATE TABLE customer(id INTEGER PRIMARY KEY,name TEXT NOT NULL,raw TEXT NOT NULL,phone TEXT NOT NULL UNIQUE,
            profession TEXT,city TEXT,age INTEGER CHECK(age BETWEEN 0 AND 120),investor INTEGER,years INTEGER CHECK(years>=0),
            notes TEXT NOT NULL DEFAULT '',active INTEGER NOT NULL DEFAULT 0,vip INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE entry(ref TEXT PRIMARY KEY,customer_id INTEGER NOT NULL REFERENCES customer,kind INTEGER NOT NULL CHECK(kind BETWEEN 3 AND 6),
            day TEXT NOT NULL,status TEXT NOT NULL,detail TEXT NOT NULL DEFAULT '',amount_minor INTEGER,currency TEXT);
        CREATE TABLE task(id INTEGER PRIMARY KEY,customer_id INTEGER NOT NULL REFERENCES customer,title TEXT NOT NULL,due TEXT NOT NULL,done INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE member_event(account TEXT NOT NULL,group_id TEXT NOT NULL,event_id TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer,kind TEXT NOT NULL,at TEXT NOT NULL,
            PRIMARY KEY(account,group_id,event_id));
        CREATE TABLE member(account TEXT NOT NULL,group_id TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer,present INTEGER NOT NULL,
            at TEXT NOT NULL,PRIMARY KEY(account,group_id,customer_id));
        CREATE TABLE receipt(account TEXT NOT NULL,group_id TEXT NOT NULL,message_id TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer,status TEXT NOT NULL,at TEXT NOT NULL,
            PRIMARY KEY(account,group_id,message_id,customer_id));
        CREATE TABLE message(id INTEGER PRIMARY KEY,account TEXT NOT NULL,source_id TEXT NOT NULL,phone TEXT NOT NULL,body TEXT NOT NULL,at TEXT NOT NULL,
            direction TEXT NOT NULL,UNIQUE(account,phone,source_id));
        CREATE TABLE suggestion(id INTEGER PRIMARY KEY,message_id INTEGER NOT NULL REFERENCES message,field TEXT NOT NULL,value TEXT NOT NULL,status TEXT NOT NULL DEFAULT '待审核',
            UNIQUE(message_id,field,value));
        CREATE TABLE audit(id INTEGER PRIMARY KEY,at TEXT NOT NULL,action TEXT NOT NULL,detail TEXT NOT NULL);
        CREATE TABLE preference(name TEXT PRIMARY KEY,value TEXT NOT NULL);
        CREATE INDEX entry_kind ON entry(kind,customer_id);
        CREATE INDEX msg_phone ON message(phone,at);
        CREATE INDEX task_due ON task(done,due);
        """;
    private static void Seed(SqliteConnection db)
    {
        foreach(var c in CustomerDirectory.SeedCustomers)
            Run(db,"INSERT INTO customer VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10,$p11)",
                c.Id,c.Name,c.RawNumber,c.Number,c.Profession,c.City,c.Age,c.Investor,c.Years,c.Notes,c.Active,c.Vip);
        foreach(var e in CustomerDirectory.SeedEntries)
            Run(db,"INSERT INTO entry(ref,customer_id,kind,day,status) VALUES($p0,$p1,$p2,$p3,$p4)",e.Reference,e.CustomerId,(int)e.Section,e.Date,e.Status);
        Audit(db,"初始化","已载入 9 份合成主档");
    }
    internal Customer[] Customers()
    {
        using var db=Open();
        using var cmd=Command(db,"""
            WITH memberships AS (
                SELECT customer_id,group_concat(state,'；') AS states,
                    group_concat(account || ' / ' || group_id,'；') AS groups_
                FROM (SELECT customer_id,account,group_id,state FROM customer_group_state ORDER BY customer_id,account,group_id)
                GROUP BY customer_id
            )
            SELECT c.id,c.name,c.raw,c.phone,c.profession,c.city,c.age,c.investor,c.years,c.notes,c.active,c.vip,
                o.channel,o.source_page,o.assistant,o.stage,coalesce(m.states,'未知'),coalesce(m.groups_,'')
            FROM current_customer c JOIN customer_ops o ON o.customer_id=c.id
            LEFT JOIN memberships m ON m.customer_id=c.id ORDER BY c.id
            """);
        using var r=cmd.ExecuteReader();
        var list=new List<Customer>();
        while(r.Read()) list.Add(ReadCustomer(r));
        return list.ToArray();
    }
    private static Customer ReadCustomer(SqliteDataReader r)=> new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),
            r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetInt32(6),r.IsDBNull(7)?null:r.GetBoolean(7),
            r.IsDBNull(8)?null:r.GetInt32(8),r.GetString(9),r.GetBoolean(10),r.GetBoolean(11))
            {Attribution=new(r.GetString(12),r.GetString(13),r.GetString(14)),Stage=r.GetString(15),
             GroupStatus=r.GetString(16),GroupNumbers=r.GetString(17)};
    internal Entry? FindEntry(string reference)=>Entries(reference).SingleOrDefault();
    internal Entry[] Entries(string? reference=null)
    {
        using var db=Open();
        using var cmd=Command(db,"SELECT e.customer_id,e.kind,e.ref,e.day,e.status,e.detail,e.amount_minor,e.currency,d.confirmed_minor,coalesce(d.version,0) FROM entry e LEFT JOIN deposit_review d ON d.ref=e.ref "+(reference!=null?" WHERE e.ref=$p0":"")+" ORDER BY e.day DESC,e.ref",reference==null?[]:[reference]);
        using var r=cmd.ExecuteReader(); var rows=new List<Entry>();
        while(r.Read()) rows.Add(new(r.GetInt32(0),(Section)r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt64(6),r.IsDBNull(7)?"":r.GetString(7),r.IsDBNull(8)?null:r.GetInt64(8),r.GetInt64(9)));
        return rows.ToArray();
    }
    public static string Normalize(string raw)
    {
        var candidate=Regex.Replace(raw.Trim(),@"[\s().\-]","");
        if(!Regex.IsMatch(candidate,@"^\+[1-9][0-9]{6,14}$")) throw new ArgumentException("请输入含 + 和国际区号的可靠号码。");
        return candidate;
    }
    internal sealed class ExistingCustomerException(int id) : ArgumentException("该标准号码已有主档。")
    {
        internal int CustomerId { get; } = id;
    }
    // Used by the intake form to warn before the user submits a number that already has a profile.
    internal Customer? CustomerByPhone(string phone)
    {
        var rows=Query("SELECT id FROM current_customer WHERE phone=$p0",phone);
        return rows.Length==0?null:FindCustomer(Convert.ToInt32(rows[0][0]));
    }

    public int AddCustomer(string raw, string name)
    {
        string phone = Normalize(raw);
        int customerId = 0;
        Write(db => {
            object? inserted = Scalar(db, """
                INSERT INTO customer(raw,phone,name) VALUES($p0,$p1,$p2)
                ON CONFLICT(phone) DO NOTHING RETURNING id
                """,raw.Trim(),phone,name.Trim());
            if (inserted is null)
            {
                if (Scalar(db,"SELECT id FROM current_customer WHERE phone=$p0",phone) is long existing)
                    throw new ExistingCustomerException(checked((int)existing));
                throw new ArgumentException("该标准号码已有主档。");
            }
            customerId = Convert.ToInt32(inserted);
            FirstSource(db,phone,"人工建档");
            Audit(db,"快速建档",phone);
        });
        return customerId;
    }
    internal void SetCustomerFlag(int customerId, Section category, bool enabled) => Write(db=>SetCustomerFlag(db,customerId,category,enabled));
    private static void SetCustomerFlag(SqliteConnection db,int customerId,Section category,bool enabled){
        var (column, label) = category switch
        {
            Section.Vip => ("vip", "VIP"),
            Section.Active => ("active", "热聊"),
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
        RequireActive(db,customerId);
        if (Run(db,$"UPDATE customer SET {column}=$p1 WHERE id=$p0 AND {column}<>$p1",customerId,enabled)==0) return;
        string action = (enabled ? "添加" : "取消") + label;
        RecordHistory(db,customerId,"人工更新 · " + label,action);
        Audit(db,action,customerId.ToString());
    }

    public void SaveCustomer(Customer original,Customer updated) => Write(db=>{
        RequireActive(db,original.Id);
        int changed=Run(db,"""
            UPDATE customer SET name=$p1,profession=$p2,city=$p3,age=$p4,investor=$p5,years=$p6,notes=$p7,active=$p8,vip=CASE WHEN $p9<>$p18 THEN $p9 ELSE vip END
            WHERE id=$p0 AND name IS $p10 AND profession IS $p11 AND city IS $p12 AND age IS $p13 AND investor IS $p14
            AND years IS $p15 AND notes IS $p16 AND active IS $p17 AND (SELECT v.vip FROM current_customer v WHERE v.id=$p0) IS $p18
            """,original.Id,updated.Name,updated.Profession,updated.City,updated.Age,updated.Investor,updated.Years,updated.Notes,updated.Active,updated.Vip,
            original.Name,original.Profession,original.City,original.Age,original.Investor,original.Years,original.Notes,original.Active,original.Vip);
        if(changed!=1) throw new InvalidOperationException("档案已更新，请重新打开后编辑。");
        foreach(var (label,before,after) in new (string,object?,object?)[]{
            ("姓名",original.Name,updated.Name),("职业",original.Profession,updated.Profession),("城市",original.City,updated.City),
            ("年龄",original.Age,updated.Age),("是否股民",original.Investor,updated.Investor),("投资年限",original.Years,updated.Years),
            ("备注",original.Notes,updated.Notes),("热聊",original.Active,updated.Active),("VIP",original.Vip,updated.Vip)})
            if(!Equals(before,after))RecordHistory(db,original.Id,"人工更新 · "+label,$"{before??"未知"} → {after??"未知"}");
        Audit(db,"编辑主档",original.Number);
    });
    public void AddTask(int customer,string title,DateTime due,string? reference=null)
    {
        if(string.IsNullOrWhiteSpace(title)) throw new ArgumentException("请填写跟进事项。");
        Write(db=>{
            RequireActive(db,customer);
            RequireEntryOwner(db,customer,reference);
            InsertFollowUpTask(db,customer,title.Trim(),due,reference);
            Audit(db,"新增跟进",title.Trim());
        });
    }
    internal void RecordFollowUp(int customer,long? task,string outcome,string note,string nextTitle,DateTime? nextDate,string? reference=null,ChatVisitSource? conversation=null)
    {
        note=note.Trim();nextTitle=nextTitle.Trim();
        if(!FollowUpOutcomes.Contains(outcome) || note.Length is 0 or >2000)
            throw new ArgumentException("请选择回访结果并填写 1 至 2000 字的记录。");
        if((nextDate!=null)!=(nextTitle.Length>0) || nextTitle.Length>120)
            throw new ArgumentException("下次跟进需要日期和 1 至 120 字的事项。");
        Write(db=>{
            RequireActive(db,customer);
            RequireEntryOwner(db,customer,reference);
            if(conversation!=null && Scalar(db,LinkedAccountQuery+" AND m.account=$p1 AND EXISTS(SELECT 1 FROM current_customer c WHERE c.id=$p2 AND c.phone=m.phone) LIMIT 1",conversation.Phone,conversation.Account,customer)==null)
                throw new InvalidOperationException("来源私聊已不可用，请重新打开客户名单。");
            string detail=outcome+" · "+note;
            if(conversation!=null)detail+="\n来源私聊 · "+conversation.Account+" · "+conversation.Phone;
            if(task is long id)
            {
                var title=Scalar(db,"SELECT title FROM task WHERE id=$p0 AND customer_id=$p1 AND done=0",id,customer) as string;
                if(title==null)throw new InvalidOperationException("这项任务已处理或不属于当前客户，请刷新。");
                var source=Scalar(db,"SELECT ref FROM task_entry WHERE task_id=$p0",id) as string;
                if(reference!=null && reference!=source)throw new InvalidOperationException("此待办不属于当前原单。");
                reference=source;
                RequireEntryOwner(db,customer,reference);
                Run(db,"UPDATE task SET done=1 WHERE id=$p0",id);
                detail+=$"\n完成任务 #{id} · {title}";
            }
            if(nextDate is DateTime due)
            {
                var day=due.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
                InsertFollowUpTask(db,customer,nextTitle,due,reference);
                detail+="\n下次跟进 "+day+" · "+nextTitle;
            }
            RecordHistory(db,customer,"回访记录",detail,reference);
            Audit(db,"登记回访",customer+" / "+outcome);
        });
    }
    internal static readonly string[] FollowUpOutcomes=["已沟通","待回复","未联系上","暂无意向"];
    internal string[][] LatestFollowUp(int customer,System.Threading.CancellationToken token=default)=>Query(token,"SELECT at,detail FROM history WHERE customer_id=$p0 AND action='回访记录' ORDER BY id DESC LIMIT 1",customer);
    public void FinishTask(long id) => Write(db=>{if(Run(db,"UPDATE task SET done=1 WHERE id=$p0 AND done=0",id)>0)Audit(db,"完成跟进",id.ToString());});
    internal void ReopenTask(long id) => Write(db=>{
        if(Run(db,"UPDATE task SET done=0 WHERE id=$p0 AND done=1 AND customer_id IN (SELECT id FROM current_customer)",id)!=1)
            throw new InvalidOperationException("任务状态已变化，请刷新。");
        Audit(db,"重新打开跟进",id.ToString());
    });
    internal void RescheduleTask(long id,string previousDue,DateTime due) => RescheduleTasks([new(id,previousDue)],due);
    public string Backup()
    {
        Directory.CreateDirectory(BackupFolder);
        var path=Path.Combine(BackupFolder,"WSNexus-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]+".db");
        using var gate=LockWorkspace();
        SaveSnapshot(path,password,false);
        return path;
    }
    public void Restore(string path,BackupInfo? confirmed=null)
    {
        RestoreSnapshot(path,password,false,confirmed:confirmed);
    }
    public string Preference(string key,string fallback)
    { using var db=Open();return Scalar(db,"SELECT value FROM preference WHERE name=$p0",key) as string ?? fallback; }
    public void SavePreference(string key,string value) => Write(db=>Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,value));
    internal string[][] Query(string sql,params object?[] values) => Query(System.Threading.CancellationToken.None,sql,values);
    internal string[][] Query(System.Threading.CancellationToken token,string sql,params object?[] values)
    {
        token.ThrowIfCancellationRequested();
        using var db=Open(readOnly:true);
        SQLitePCL.strdelegate_authorizer policy=(_,operation,first,second,_,_)=>operation switch {
            20 or 21 or 33 => 0, // SQLITE_READ, SELECT, RECURSIVE
            31 when second!="load_extension" => 0,
            19 when first=="user_version" && second==null => 0,
            _ => 1 // SQLITE_DENY
        };
        if(SQLitePCL.raw.sqlite3_set_authorizer(db.Handle,policy,null)!=0)throw new InvalidOperationException("无法启用只读授权。");
        try{
            using var interrupt=token.Register(()=>SQLitePCL.raw.sqlite3_interrupt(db.Handle));
            token.ThrowIfCancellationRequested();
            using var cmd=Command(db,sql,values);
            return ReadRows(cmd);
        }finally{SQLitePCL.raw.sqlite3_set_authorizer(db.Handle,(SQLitePCL.strdelegate_authorizer)null!,null);}
    }
    private static string[][] ReadRows(SqliteCommand command)
    {
        using var reader=command.ExecuteReader();
        var rows=new List<string[]>();
        while(reader.Read())rows.Add(Enumerable.Range(0,reader.FieldCount).Select(i=>reader.IsDBNull(i)?"":Convert.ToString(reader[i],CultureInfo.InvariantCulture)!).ToArray());
        return rows.ToArray();
    }

}

