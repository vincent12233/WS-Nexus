using WSNexus;

string[] modes;
try { modes=CrmQaWorkspace.Bind(args); } catch { return 64; }
if(modes is ["--verify-cold-chat",var expected])return BackgroundInboxChecks.ColdRead(expected);
if(modes is ["--device-upgrade-check"])return DeviceSwitchChecks.Upgrade();
if(modes is ["--verify-reset-ui",var expectedReset] && expectedReset is "full" or "empty")return WorkspaceResetChecks.VerifyUi(expectedReset);
if(modes is ["--prepare-reset-ui"])return WorkspaceResetChecks.PrepareUi();
if(modes is ["--workspace-reset-check"])return WorkspaceResetChecks.Run();
if(modes is ["--device-switch-check"])return DeviceSwitchChecks.Run();
if(modes is ["--provider-check"])return await ProviderChecks.Run();
if(modes is ["--table-transfer-check"])return TableTransferChecks.Run();
if(modes is ["--verify-background-chat"])return BackgroundInboxChecks.BackgroundReceive();
if(modes is ["--ws-media-check"])return PrivateMediaChecks.Run();
if(modes is ["--ws-private-check"])return PrivateDeskChecks.Run();
if(modes is ["--ws-members-check"])return WsMembersChecks.Run();
if(modes is ["--group-exclusion-check"])return GroupExclusionChecks.Run();
if(modes is ["--catalog-dialog-check"])return CatalogDialogueChecks.Run();
if(modes.Length==1 && modes[0]=="--group-tests")return GroupChecks.Run();
if(modes.Length==1 && modes[0]=="--group-scale")return GroupScale.Run();
if(modes is ["--inbox-scale"])return InboxScale.Run();
bool trendOnly=modes is ["--business-trend-check"];
if(modes.Length!=0 && !trendOnly)return 64;
var root=CrmQaWorkspace.Data;
CrmQaWorkspace.Evidence(CrmQaWorkspace.Root!);
CrmStore.TestReceiptDirectory=Path.Combine(root,"trust");
var store=new CrmStore(root);
int checks=0;
var trendStore=new CrmStore(Path.Combine(root,"weekly-chart"),seedCustomers:false);
var wed=new DateOnly(2026,12,9);
Check(trendStore.BusinessTrend(wed,4).All(w=>w.Total==0),"empty workspace weeks are zero-filled");
trendStore.AddCustomer("+12025550171","Chart fixture");
int chartId=trendStore.Customers().Single().Id;
void AddDay(int day,Section type,int count)
{
    for(int n=0;n<count;n++) trendStore.Register(chartId,type,"trend fixture",type==Section.Account?"办理中":"跟进中",new DateTime(2026,12,day),null,"");
}
AddDay(4,Section.Stock,2);AddDay(6,Section.Stock,1);
AddDay(7,Section.Stock,2);AddDay(7,Section.Account,1);AddDay(9,Section.Stock,4);AddDay(10,Section.Stock,6);
var weeks=trendStore.BusinessTrend(wed,2);
Check(weeks[0]==new BusinessWeek(new(2026,11,30),new(2026,12,6),0,2,0,1,3){HighDay=new(2026,12,4),LowDay=new(2026,11,30)},"completed week OHLC includes zero days and ends Sunday");
Check(weeks[1]==new BusinessWeek(new(2026,12,7),wed,3,4,0,4,7){HighDay=wed,LowDay=new(2026,12,8)},"partial week closes on today and ignores future registrations");
Check(trendStore.BusinessTrend(wed,1,Section.Stock)[0].Total==6,"weekly chart aggregates filtered registrations");
Check(trendStore.BusinessTrend(new(2026,12,7),1)[0].Low==3,"Monday-only week does not include future zeros");
trendStore.SetExcluded("+12025550171",true);
Check(trendStore.BusinessTrend(wed,2).All(w=>w.Total==0),"weekly chart honors reporting scope");
if(trendOnly){Console.WriteLine($"{checks} trend checks passed");return 0;}
var ruleStore=new CrmStore(Path.Combine(root,"rules-check"));
ruleStore.AddLocalRule("VIP 回访","VIP",2);
long ruleId=long.Parse(ruleStore.Query("SELECT id FROM local_rule").Single()[0]);
int matches=ruleStore.PreviewLocalRule(ruleId).Length;
Check(matches>0 && ruleStore.RunAutomaticRules()==0,"paused new rule can preview without creating tasks");
ruleStore.EnableLocalRule(ruleId,true);
ruleStore.SaveStartupSettings("分类视图",false);
Check(ruleStore.RunAutomaticRules()==0 && ruleStore.Preference("shell.start","")=="分类视图","background pause and startup page persist together");
Check(ruleStore.RunAutomaticRules(ruleId)==matches && ruleStore.PreviewLocalRule(ruleId).Length==0,"manual rule creates exactly its matching tasks while background is paused");
ruleStore.SaveStartupSettings("本地自动化",true);
Check(ruleStore.RunAutomaticRules()==0 && new CrmStore(Path.Combine(root,"rules-check")).RunAutomaticRules()==0,"rule receipts prevent duplicate tasks after restart");
using(var transport=new HttpClient(new MockAssistantTransport()))
    Check(await OpenAiAssistant.Ask("gpt-test","test-key","fixture only",CancellationToken.None,transport)=="模拟答复","OpenAI request and response verified using local mock transport");
var blankFolder = Path.Combine(root, "empty-workspace");
var blank = new CrmStore(blankFolder, seedCustomers: false);
Check(blank.Customers().Length == 0 && blank.Entries().Length == 0, "blank workspace starts without synthetic customers or ledgers");
Check(new CrmStore(blankFolder, seedCustomers: false).Customers().Length == 0, "blank workspace remains empty after restart");
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException(label);
    Console.WriteLine($"PASS {++checks} {label}");
}
void Refuses(Action action,string label)
{
    try {action();}catch(Exception){Check(true,label);return;}
    throw new InvalidOperationException(label);
}
string Value(string sql,params object[] args)=>store.Query(sql,args).Single().Single();
const string phone="+14155550180";
var now=DateTimeOffset.UtcNow;
store.AddAccount("A","专用 WS");store.AddAccount("B","专用 WS");store.AddAccount("Normal","普通 WS");
var join=new CrmStore.LocalEvent("A","G","join","+1 (415) 555-0180","进群",now);
var message=new CrmStore.PrivateMessage("Normal","m1",phone,"城市：成都；职业：教师","收件",now);
Check(store.Customers().Length==9,"baseline profiles");
Check(store.ReceiveMessages([message,message])==1,"history replay deduplicated");
Check(store.ReceiveMember(join)&&!store.ReceiveMember(join),"unique member event");
Check(store.Customers().Length==10,"one global profile");
Check(Value("SELECT count(*) FROM message JOIN customer ON customer.phone=message.phone")=="1","earlier message attached");
Refuses(()=>store.ReceiveMember(join with {Raw="unreliable",Key="junk"}),"unreliable identity rejected");
store.ReceiveMember(join with {Key="leave",Kind="退群",At=now.AddMinutes(3)});
store.ReceiveMember(join with {Key="old",At=now.AddMinutes(1)});
Check(Value("SELECT present FROM member")=="0","late observation preserves latest state");
store.ReceiveMember(join with {Key="rejoin",At=now.AddMinutes(4)});
store.ReceiveMember(join with {Account="B"});
Check(Value("SELECT SUM(present) FROM member")=="2","independent account and rejoin");
int id=store.Customers().Single(c=>c.Number==phone).Id;
store.ReceiveMember(join with{Account="B",Key="leave-B",Kind="退群",At=now.AddMinutes(6)});
var memberships=store.Customers().Single(c=>c.Id==id);
Check(memberships.GroupNumbers=="A / G；B / G" && memberships.GroupStatus=="在群；已退群",
    "one master row pairs same group ID across accounts with the correct states");
store.ReceiveMember(join with{Account="B",Key="return-B",At=now.AddMinutes(7)});
store.Track("A","G","tracked","等待回执",null);
store.RecordReceipt("A","G","tracked",id,"已读");
store.RecordReceipt("A","G","tracked",id,"已送达");
Check(Value("SELECT status FROM receipt")=="已读","receipt replay cannot undo read");
Refuses(()=>store.RecordReceipt("A","other","tracked",id,"已读"),"scope check");
var suggestion=long.Parse(Value("SELECT id FROM suggestion WHERE field='城市'"));
store.Review(suggestion,true);
Check(store.Customers().Single(c=>c.Id==id).City=="成都","review fills empty field");
var original=store.Customers().Single(c=>c.Id==id);
store.SaveCustomer(original,original with{Profession="医生",Vip=true});
Refuses(()=>store.SaveCustomer(original,original with{Notes="stale"}),"optimistic conflict");
var savedProfile=store.Customers().Single(c=>c.Id==id);
store.SetCustomerFlag(id,Section.Active,true);
store.SetCustomerFlag(id,Section.Vip,false);
int flagHistory=store.History(id).Length;
store.SetCustomerFlag(id,Section.Vip,false);
Check(store.History(id).Length==flagHistory,"repeated flag assignment adds no history");
Check(new CrmStore(root).Customers().Single(c=>c.Id==id)==(savedProfile with{Active=true,Vip=false}),
    "flags survive restart independently and preserve all other customer fields");
store.SetCustomerFlag(id,Section.Active,savedProfile.Active);
store.SetCustomerFlag(id,Section.Vip,savedProfile.Vip);
Refuses(()=>store.Review(long.Parse(Value("SELECT id FROM suggestion WHERE field='职业'")),true),"human value protected");
Check(store.AddModelSuggestions(1,"{\"年龄\":36,\"投资年限\":-1,\"备注\":\"x\"}")==1,"model field allowlist and validation");
store.Register(id,Section.Deposit,"测试业务","已核实",DateTime.Today,12.34m,"USD",10.12m,new(){["外部流水号"]="TEST-12",["差异原因"]="部分到账"});
var deposit=store.Entries().Single(e=>e.AmountMinor==1234 && e.CustomerId==id);
Check(deposit.ConfirmedMinor==1012,"declared and confirmed deposits retain distinct exact amounts");
store.ChangeStatus(deposit,"已核实",9m);
Refuses(()=>store.ChangeStatus(deposit,"已核实",7m),"stale confirmed amount cannot overwrite later review");
Refuses(()=>store.Register(id,Section.Deposit,"空核实","已核实",DateTime.Today,3m,"USD"),"declared amount never becomes confirmed without review");
store.AddTask(id,"跟进",DateTime.Today);
store.FinishTask(long.Parse(Value("SELECT id FROM task")));
Check(Value("SELECT done FROM task")=="1","follow-up completed");
var taskId=long.Parse(Value("SELECT id FROM task"));
string previousDue=Value("SELECT due FROM task");
var newDue=DateTime.Today.AddDays(2);
Refuses(()=>store.RescheduleTask(taskId,previousDue,newDue),"completed task reschedule rejected");
store.ReopenTask(taskId);
Refuses(()=>store.ReopenTask(taskId),"duplicate reopen rejected");
store.RescheduleTask(taskId,previousDue,newDue);
Refuses(()=>store.RescheduleTask(taskId,previousDue,DateTime.Today),"stale task date rejected");
Check(new CrmStore(root).Query("SELECT due,done FROM task WHERE id=$p0",taskId).Single()
    .SequenceEqual(new[]{newDue.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),"0"}),"reopened and rescheduled task survives restart");
store.FinishTask(taskId);
Refuses(()=>store.ReceiveMessages([message with{Key="tmp"},message with{Raw="bad"}]),"batch failure");
Check(Value("SELECT COUNT(*) FROM message WHERE source_id='tmp'")=="0","batch rollback");
var backup=store.Backup();
Check(!System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(backup)[..16]).StartsWith("SQLite format"),"encrypted backup header");
store.AddCustomer("+14155550181","备份之后");
store.Restore(backup);
Check(new CrmStore(root).Customers().Length==10,"restore and restart");
Check(Directory.GetFiles(store.BackupFolder,"*.db").Length>=2,"pre-restore safety snapshot");
var opaque=new CrmStore.LocalEvent("专用 B","same-name","opaque-1","","进群",now);
store.Observe(opaque,"platform-X");
Check(store.Customers().Length==10&&Value("SELECT count(*) FROM identity_event")=="1","opaque member retained without creating phone");
store.ConfirmIdentity("专用 B","platform-X","+14155550182");
Check(Value("SELECT count(*) FROM member WHERE account='专用 B'")=="1","verified number resolves earlier membership");
store.Observe(opaque with {Raw="+14155550183",Key="conflict"},"platform-X");
Check(Value("SELECT count(*) FROM identity_conflict")=="1"&&store.Customers().Length==11,"conflict queued without second master");
var concurrent=join with {Raw="+14155550184",Key="parallel"};
Parallel.Invoke(()=>store.ReceiveMember(concurrent with{Group="G1"}),()=>store.ReceiveMember(concurrent with{Group="G2"}));
Check(store.Customers().Count(c=>c.Number==concurrent.Raw)==1,"concurrent groups share one master");
store.SetGroup("A","G","改名群",false);
store.ReceiveMember(join with {Key="silent"});
Check(Value("SELECT count(*) FROM member_notice WHERE event_id='silent'")=="0","muted group writes event without notification");
store.SetExcluded("+14155550185",true);
Check(store.ReceiveMessages([message with{Raw="+14155550185",Key="excluded"}])==0,"excluded number ignored");
var batchDir=Directory.CreateDirectory(Path.Combine(root,"feed")).FullName;
var file=Path.Combine(batchDir,"history.json");
store.SetFeed("普通 A",batchDir);
Refuses(()=>store.SetFeed("专用 B",batchDir),"exclusive account input scope");
const string sample="[{\"id\":\"f1\",\"phone\":\"+14155550180\",\"body\":\"Hello 🗓️\\n你好 https://example.org +14155550180\",\"direction\":\"收件\",\"at\":\"2026-12-01T01:00:00Z\"}]";
File.WriteAllText(file,sample);
store.FeedState("普通 A","已暂停");
store.ProcessFeed("普通 A","普通 WS",batchDir,file);
Check(Value("SELECT count(*) FROM ingest_file")=="0","paused job holds cursor");
store.FeedState("普通 A","接收中");store.ProcessFeed("普通 A","普通 WS",batchDir,file);
new CrmStore(root).ProcessFeed("普通 A","普通 WS",batchDir,file);
Check(Value("SELECT count(*) FROM ingest_file")=="1"&&Value("SELECT received||'/'||added FROM ingest_file")=="1/1","committed batch cursor survives restart");
Check(Value("SELECT body FROM message WHERE source_id='f1'").Contains("🗓️\n你好"),"mixed language emoji newline URL and number preserved");
File.WriteAllText(file,sample.Replace("f1","f2")[..^1]+",{}]");
Refuses(()=>store.ProcessFeed("普通 A","普通 WS",batchDir,file),"malformed batch fails");
Check(Value("SELECT count(*) FROM message WHERE source_id='f2'")=="0"&&Value("SELECT count(*) FROM ingest_file")=="1","invalid batch leaves no partial rows or cursor");
store.SetFeed("普通 A","");store.SetFeed("专用 B",batchDir);
File.WriteAllText(file,sample);
Refuses(()=>store.ProcessFeed("专用 B","专用 WS",batchDir,file),"dedicated feed rejects private message body");
store.SaveDraft("普通 A",phone,"first");store.SaveDraft("普通 B",phone,"second");
Check(Value("SELECT count(DISTINCT body) FROM draft WHERE phone=$p0",phone)=="2","account-scoped drafts");
store.SaveOutput(1,"翻译","中文","model-a","译文 A");store.SaveOutput(1,"翻译","英语","model-a","Text B");
Check(Value("SELECT count(*) FROM model_output WHERE message_id=1")=="2","language-scoped translation results");
store.Track("A","G","another","等待回执",null);
store.RecordReceipt("A","G","another",id,"明确未读");
Check(Value("SELECT count(*) FROM receipt WHERE account='A' AND group_id='G'")=="2","two tracked messages stay separate");
var copy=Path.Combine(root,"wrong-key");var other=new CrmStore(copy);
Refuses(()=>other.Restore(backup),"another Windows-protected workspace cannot read this backup");
store.ReceiveMessages([message with{Body="新版原文",At=now.AddDays(2),IsEdit=true}]);
Check(Value("SELECT count(*) FROM model_output WHERE message_id=1")=="0","message edit invalidates old translations");
Refuses(()=>store.SaveOutput(1,"翻译","中文","","过期",message.Body),"late translated result rejected");
Refuses(()=>store.AddModelSuggestions(1,"{}",message.Body),"late profile suggestion rejected");
store.Track("A","G","zero","仅总数",0);
Check(Value("SELECT total FROM tracked WHERE message_id='zero'")=="0","explicit zero distinct from unknown read total");
var languageService=new WorkspaceLanguageService("");
Check((await languageService.Translate("Could you send me the schedule for Wednesday?","简体中文",default)).Contains("周三"),"offline demo translation");
Refuses(()=>languageService.Translate("other input","简体中文",default).GetAwaiter().GetResult(),"unconfigured model reports unsupported demo input");
using var cancelled=new CancellationTokenSource();cancelled.Cancel();
Refuses(()=>languageService.Assist("会话摘要","demo",cancelled.Token).GetAwaiter().GetResult(),"cancelled language request");
store.SaveAvatar(id,[1,2,3],"fixture",1,1);
Check(store.Avatar(id)!.SequenceEqual(new byte[]{1,2,3})&&Value("SELECT source FROM avatar WHERE customer_id=$p0",id)=="fixture","authorized original bytes and metadata persisted");
var full=CrmStore.ParseProfile(new Dictionary<string,string>{{"姓名","林示例"},{"号码","+1 (415) 555-0189"},{"标准号码","+14155550189"},
    {"城市","南京"},{"职业","记者"},{"年龄","31"},{"是否股民","否"},{"投资年限","0"},{"备注","本地回归"},{"热聊","1"},{"VIP","0"}});
var planned=store.ImportProfiles([full,full],true,true);
Check(planned==new CrmStore.ImportResult(1,0,1)&&store.Customers().All(c=>c.Number!="+14155550189"),"full-field import preview rolls back");
store.ImportProfiles([full,full],true,false,planned);
var imported=store.Customers().Single(c=>c.Number=="+14155550189");
Check(imported.Age==31&&imported.Investor==false&&imported.Years==0&&imported.Active&&!imported.Vip&&imported.Notes==full.Notes,"import retains zero false tags and text");
Refuses(()=>store.ImportProfiles([full,full with{Name="冲突"}],true,false),"conflicting import rows rejected atomically");
var op=store.OperationalProfile(imported.Id);
store.SaveOperationalFields(imported.Id,op,"本机负责人","回访中","人工核实");
Check(op.Origin=="表格导入"&&store.History(imported.Id).Any(r=>r[1]=="负责人"),"source attribution and independent manual stage audited");
Refuses(()=>store.SaveOperationalFields(imported.Id,op,"other","",""),"stale operational edit rejected");
var source=new MasterAttribution("客户转介绍","讲座页","林助理");
store.SaveAttribution(imported.Id,imported.Attribution,source);
Refuses(()=>store.SaveAttribution(imported.Id,imported.Attribution,new()),"stale master attribution edit rejected");
var master=new CrmStore(root).Customers().Single(c=>c.Id==imported.Id);
Check(master.Attribution==source && master.Stage=="回访中" && master.GroupStatus=="未知" && master.GroupNumbers=="",
    "dedicated business attribution survives restart and absent group evidence stays unknown");
var roundTrip=CrmStore.ParseProfile(Customer.MasterColumns.Select(c=>c.Title).Zip(master.MasterValues()).ToDictionary());
Check(roundTrip==full with{Channel=source.Channel,Page=source.Page,Assistant=source.Assistant,Stage=master.Stage},
    "16-column export parses losslessly for editable fields including false investor and zero years");
store.ArchiveCustomer(imported.Id,"临时封存",false);
Check(store.Customers().All(c=>c.Id!=imported.Id)&&!store.ReceiveMember(join with{Raw=imported.Number,Key="archived"}),"archive hides master and blocks reacquisition");
store.ArchiveCustomer(imported.Id,"恢复",true);
Check(store.Customers().Single(c=>c.Number==imported.Number).Id==imported.Id,"archive restore preserves identity");
var oldTime=now.AddDays(-100);
var oldMsg=new CrmStore.PrivateMessage("普通 B","old-1",phone,"旧正文","收件",oldTime);
store.ReceiveMessages([oldMsg,oldMsg with{Key="old-2",Body="年龄：37"},oldMsg with{Account="普通 A"}]);
var cut=now.AddDays(-30);var plan=store.PreviewRetention("普通 B",cut);
Check(plan.Eligible==1&&plan.Protected==1,"retention protects pending evidence");
store.ReceiveMessages([oldMsg with{Key="old-3"}]);
Refuses(()=>store.ClearExpired(plan),"stale cleanup preview rejected");
store.ClearExpired(store.PreviewRetention("普通 B",cut));
Check(store.ReceiveMessages([oldMsg,oldMsg with{IsEdit=true,At=now}])==0&&Value("SELECT body FROM message WHERE account='普通 A' AND source_id='old-1'")=="旧正文","clear isolated by account and replay cannot revive content");
string passphrase="local-test-passphrase-某";
var portable=Path.Combine(root,"workspace.wsbackup");store.ExportPortable(portable,passphrase);
var freshDb=new CrmStore(Path.Combine(root,"portable-target"));
Refuses(()=>freshDb.ImportPortable(portable,"wrong-password"),"wrong portable passphrase leaves destination unchanged");
freshDb.ImportPortable(portable,passphrase);
Check(freshDb.Customers().Any(c=>c.Id==imported.Id)&&freshDb.Query("SELECT name FROM account WHERE folder<>''").Length==0&&freshDb.Query("SELECT * FROM feed_state").Length==0,"cross-key portable restore and source folder bindings cleared");
Check(freshDb.Avatar(id)!.SequenceEqual(store.Avatar(id)!)&&freshDb.Query("SELECT * FROM cleared_message").Length==2,"portable restore preserves avatar and retention protections");
void FeedJson(string json){File.WriteAllText(file,json);store.ProcessFeed("专用 B","专用 WS",batchDir,file);}
FeedJson("""[{"type":"群目录","group":"empty","title":"空群","at":"2026-01-03T00:00:00Z"}]""");
FeedJson("""[{"type":"群目录","group":"empty","title":"旧名","at":"2026-01-02T00:00:00Z"}]""");
Check(store.Groups("专用 B").Any(r=>r[0]=="empty"&&r[1]=="0"&&r[3]=="空群"),"empty directory and stale rename");
void Snapshot(string key,string date,bool complete,params string[] phones)
{
    FeedJson(System.Text.Json.JsonSerializer.Serialize(new[]{new{type="成员快照",group="snapshot-group",id=key,at=date,complete,count=phones.Length,members=phones.Select(p=>new{phone=p})}}));
}
Snapshot("s1","2026-01-01T00:00:00Z",true,phone,imported.Number);
Snapshot("s2","2026-01-02T00:00:00Z",false,phone);
Check(store.Groups("专用 B").Single(r=>r[0]=="snapshot-group")[1]=="2","partial snapshot never infers absence");
Snapshot("s3","2026-01-03T00:00:00Z",true,phone);
Snapshot("s0","2025-12-01T00:00:00Z",true,imported.Number);
Check(store.Groups("专用 B").Single(r=>r[0]=="snapshot-group")[1]=="1","complete snapshot scoped exit and stale snapshot ignored");
Refuses(()=>FeedJson("""[{"type":"成员快照","group":"snapshot-group","id":"bad","complete":true,"count":1,"at":"2026-01-04T00:00:00Z","members":[]}]"""),"incomplete declared count refused");
Refuses(()=>store.ConfirmIdentity("专用 B","platform-X","+14155550999"),"unreported identity reassignment rejected");
store.ConfirmIdentity("专用 B","platform-X","+14155550183");
Check(Value("SELECT phone FROM identity_map WHERE account='专用 B' AND identity='platform-X'")=="+14155550183" &&
      Value("SELECT c.phone FROM member_event m JOIN customer c ON c.id=m.customer_id WHERE m.account='专用 B' AND m.event_id='opaque-1'")=="+14155550182",
      "human correction keeps the original posted event");
var legacyRoot=Path.Combine(root,"previous-version");
var legacy=new CrmStore(legacyRoot);
legacy.AddCustomer("+14155550179","升级验收");
var protectedKey=File.ReadAllBytes(Path.Combine(legacyRoot,"workspace.key"));
var legacyKey=Convert.ToHexString(System.Security.Cryptography.ProtectedData.Unprotect(protectedKey,null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
var oldOps=legacy.OperationalProfile(legacy.Customers().Single(c=>c.Name=="升级验收").Id);
legacy.SaveOperationalFields(legacy.Customers().Single(c=>c.Name=="升级验收").Id,oldOps,"历史负责人","历史阶段","");
var versionThree=Path.Combine(legacyRoot,"version-three.db");
File.Copy(legacy.DatabasePath,versionThree);
using(var fixture=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{
    DataSource=versionThree,Password=legacyKey,Pooling=false}.ToString()))
{
    fixture.Open();
    using(var find=fixture.CreateCommand()){
        find.CommandText="SELECT name FROM sqlite_schema WHERE type='trigger' AND name<>'initialize_customer_ops'";
        var names=new List<string>();using(var reader=find.ExecuteReader())while(reader.Read())names.Add(reader.GetString(0));
        foreach(var name in names){using var drop=fixture.CreateCommand();drop.CommandText="DROP TRIGGER "+name;drop.ExecuteNonQuery();}
    }
    using var command=fixture.CreateCommand();
    command.CommandText="""
        DROP TABLE task_entry; DROP TABLE suggestion_context; DROP INDEX msg_conversation_time; DROP TABLE history_entry; DROP TABLE ledger_sheet; DROP TABLE ledger_proof; DROP INDEX entry_owner_kind;
        DROP TABLE member_effect; DROP TABLE notice_delivery; DROP TABLE group_rule_run; DROP TABLE receipt_error; DROP TABLE tracking_target; DROP TABLE tracking_scope;
        DROP TABLE group_lifecycle; DROP TABLE group_inbox; DROP INDEX members_page; DROP INDEX events_page;
        DROP TABLE pending_departure; DROP TABLE legacy_receipt; DROP TABLE workspace_origin; DROP TABLE disabled_account; DROP INDEX customer_name; DROP INDEX customer_flags; DROP INDEX ledger_page;
        DROP TABLE rule_run; DROP TABLE local_rule;
        DROP TABLE deposit_review; DROP TABLE avatar_thumbnail; DROP TABLE avatar_job;
        DROP INDEX member_by_customer;
        ALTER TABLE customer_ops DROP COLUMN assistant;
        ALTER TABLE customer_ops DROP COLUMN source_page;
        ALTER TABLE customer_ops DROP COLUMN channel;
        PRAGMA user_version=3;
        """;
    DropDependentViews(fixture,command.CommandText);
    command.ExecuteNonQuery();
    MatchVersionViews(fixture,command.CommandText);
}
var dirtyLegacy=Directory.CreateDirectory(Path.Combine(root,"legacy-role-conflict")).FullName;
File.Copy(versionThree,Path.Combine(dirtyLegacy,"workspace.db"));
File.Copy(Path.Combine(legacyRoot,"workspace.key"),Path.Combine(dirtyLegacy,"workspace.key"));
using(var raw=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{
    DataSource=Path.Combine(dirtyLegacy,"workspace.db"),Password=legacyKey,Pooling=false}.ToString())){
    raw.Open();using var cmd=raw.CreateCommand();
    cmd.CommandText="INSERT INTO draft VALUES('专用 A','+12025550111','synthetic legacy fixture')";cmd.ExecuteNonQuery();
}
Refuses(()=>new CrmStore(dirtyLegacy),"historical role conflict prevents opening client with invalid private data");
using(var raw=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{
    DataSource=Path.Combine(dirtyLegacy,"workspace.db"),Password=legacyKey,Pooling=false}.ToString())){
    raw.Open();using var cmd=raw.CreateCommand();cmd.CommandText="PRAGMA user_version";
    Check(Convert.ToInt32(cmd.ExecuteScalar())==3,"failed v3 migration rolls back every intermediate schema upgrade");
}
legacy.Restore(versionThree);
var migrated=legacy.Customers().Single(c=>c.Name=="升级验收");
Check(migrated.Attribution==new MasterAttribution() && migrated.Stage=="历史阶段" && legacy.OperationalProfile(migrated.Id).Owner=="历史负责人",
    "v3 encrypted backup upgrades without guessing channel or assistant from historical metadata");
using(var fixture=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{
    DataSource=legacy.DatabasePath,Password=legacyKey,Pooling=false}.ToString()))
{
    fixture.Open();
    using(var find=fixture.CreateCommand()){
        find.CommandText="SELECT name FROM sqlite_schema WHERE type='trigger' AND name<>'initialize_customer_ops'";
        var names=new List<string>();using(var reader=find.ExecuteReader())while(reader.Read())names.Add(reader.GetString(0));
        foreach(var name in names){using var drop=fixture.CreateCommand();drop.CommandText="DROP TRIGGER "+name;drop.ExecuteNonQuery();}
    }
    using var command=fixture.CreateCommand();
    command.CommandText="""
        DROP TABLE task_entry; DROP TABLE suggestion_context; DROP INDEX msg_conversation_time; DROP TABLE history_entry; DROP TABLE ledger_sheet; DROP TABLE ledger_proof; DROP INDEX entry_owner_kind;
        DROP TABLE member_effect; DROP TABLE notice_delivery; DROP TABLE group_rule_run; DROP TABLE receipt_error; DROP TABLE tracking_target; DROP TABLE tracking_scope;
        DROP TABLE group_lifecycle; DROP TABLE group_inbox; DROP INDEX members_page; DROP INDEX events_page;
        DROP TABLE pending_departure; DROP TABLE legacy_receipt; DROP TABLE workspace_origin; DROP TABLE disabled_account; DROP INDEX customer_name; DROP INDEX customer_flags; DROP INDEX ledger_page;
        DROP TABLE rule_run; DROP TABLE local_rule;
        DROP TABLE deposit_review; DROP TABLE avatar_thumbnail; DROP TABLE avatar_job;
        DROP INDEX member_by_customer;
        DROP TRIGGER initialize_customer_ops; DROP VIEW reporting_customer; DROP VIEW current_customer;
        DROP INDEX identity_lookup; DROP INDEX events_by_customer; DROP INDEX message_retention;
        DROP TABLE snapshot_event; DROP TABLE group_observation; DROP TABLE archived; DROP TABLE cleared_message;
        DROP TABLE customer_ops; PRAGMA user_version=2;
        """;
    DropDependentViews(fixture,command.CommandText);
    command.ExecuteNonQuery();
    MatchVersionViews(fixture,command.CommandText);
}
var v2Backup=Path.Combine(legacyRoot,"version-two.db");File.Copy(legacy.DatabasePath,v2Backup);
var upgraded=new CrmStore(legacyRoot);
Check(upgraded.Query("PRAGMA user_version")[0][0]==CrmStore.CurrentVersion.ToString() && upgraded.Customers().Any(c=>c.Name=="升级验收"),"previous schema opens with preserved customers");
upgraded.AddCustomer("+14155550178","仅当前版本");
upgraded.Restore(v2Backup);
Check(upgraded.Query("PRAGMA user_version")[0][0]==CrmStore.CurrentVersion.ToString() && upgraded.Customers().Any(c=>c.Name=="升级验收") && upgraded.Customers().All(c=>c.Name!="仅当前版本"),"previous version backup validates, upgrades and restores");
var fixtureDb = new CrmStore(Path.Combine(root, "portrait"), seedCustomers: false, demoWorkspace:true);
fixtureDb.DemoMemberArrival();
fixtureDb.DemoMemberArrival();
int avatarCustomer = fixtureDb.Customers().Single().Id;
Check(fixtureDb.Query("SELECT status FROM avatar_job").Single()[0]=="待处理" && fixtureDb.Avatar(avatarCustomer)==null,"duplicate member arrival queues exactly one scoped avatar job");
var reopened = new CrmStore(Path.GetDirectoryName(fixtureDb.DatabasePath)!, seedCustomers: false, demoWorkspace:true);
Check(reopened.RunDemoAvatarJobs()==1 && reopened.RunDemoAvatarJobs()==0 &&
    reopened.Avatar(avatarCustomer)!.Length > reopened.Thumbnail(avatarCustomer)!.Length,"pending fixture job survives restart and stores separate original and thumbnail once");
reopened.SetExcluded("+14155550198",true);
Check(reopened.Avatar(avatarCustomer)==null && reopened.Thumbnail(avatarCustomer)==null,"excluded customer cannot read original or thumbnail");
var demoGuard=new CrmStore(Path.Combine(root,"guard-demo"));
var safeGuard=new CrmStore(Path.Combine(root,"guard-normal"),false);
var package=Path.Combine(root,"guard.wsbackup");const string pass="synthetic-check-only";
demoGuard.ExportPortable(package,pass);
Refuses(()=>safeGuard.ImportPortable(package,pass),"demo portable refused by ordinary service");
Check(safeGuard.Customers().Length==0 && !Directory.Exists(safeGuard.BackupFolder),"rejected origin leaves business data and backup folder untouched");
Refuses(()=>safeGuard.DemoMemberArrival(),"synthetic arrival forbidden in ordinary workspace");
Refuses(()=>new CrmStore(Path.Combine(root,"guard-demo"),false),"workspace cannot reopen under opposite type");
safeGuard.ExportPortable(package,pass);
Refuses(()=>demoGuard.ImportPortable(package,pass),"normal portable refused by demo workspace");
var importedInfo=safeGuard.InspectBackup(package,pass);
File.Delete(Path.Combine(CrmStore.TestReceiptDirectory!,importedInfo.Digest));
Refuses(()=>safeGuard.ImportPortable(package,pass),"unknown portable fingerprint refused");
safeGuard.ImportPortable(package,pass,importedInfo.Digest);
Check(safeGuard.InspectBackup(safeGuard.Backup()).Id==safeGuard.WorkspaceId,"verified external digest preserves target identity");
Refuses(()=>store.ReceiveMessages([message with{Account="专用 A"}]),"private writer rejects dedicated account");
Refuses(()=>store.ReceiveMessages([message with{Account="missing"}]),"private writer rejects missing account");
Refuses(()=>store.ReceiveMember(join with{Account="普通 A"}),"ordinary account cannot record member events");
Refuses(()=>store.SaveDraft("专用 A",phone,"fixture"),"dedicated draft write rejected");
store.SetAccountEnabled("A",false);
Refuses(()=>store.ReceiveMember(join with{Key="disabled"}),"disabled group account cannot record member events");
store.SetAccountEnabled("A",true);
Refuses(()=>store.RecordReceipt("A","G","absent",id,"已读"),"unregistered receipt rejected");
Refuses(()=>store.RecordReceipt("B","G","tracked",id,"已读"),"cross-account receipt rejected");
store.Track("A","G","another","已取消",null);
Refuses(()=>store.RecordReceipt("A","G","another",id,"已读"),"cancelled tracking rejects receipts");
Refuses(()=>store.Track("A","missing-group","bad","等待回执",null),"unowned group cannot register tracking");
Refuses(()=>store.ReceiveMessages([message with{Key="atomic-good"},message with{Account="专用 A"}]),"mixed-role batch fails");
Check(Value("SELECT COUNT(*) FROM message WHERE source_id='atomic-good'")=="0","mixed-role batch rolls back valid prefix");
Refuses(()=>store.Query("DELETE FROM draft"),"read-only reporting connection refuses mutations");
Refuses(()=>new CrmStore(Path.Combine(root,"bad-seed"),true,false),"normal store cannot accept synthetic seeds");
var late=join with{Raw="+12025550996",Key="left-first",Kind="退群",At=now.AddHours(1)};
Check(store.ReceiveMember(late) && !store.ReceiveMember(late),"first departure queues once without creating a customer");
store.ReceiveMember(late with{Kind="进群",Key="delayed-join",At=now});
Check(Value("SELECT present FROM member JOIN customer ON id=customer_id WHERE phone=$p0",late.Raw)=="0" && Value("SELECT COUNT(*) FROM pending_departure")=="0","delayed join reconciles pending departure atomically");
store.ReceiveMember(late with{Kind="进群",Key="later-join",At=now.AddHours(2)});
Check(Value("SELECT present FROM member JOIN customer ON id=customer_id WHERE phone=$p0",late.Raw)=="1","rejoin after reconciled departure");
var pages=new CrmStore(Path.Combine(root,"filter-and-sort"),false);
pages.ImportCustomers(Enumerable.Range(0,113).Select(i=>("+1202545"+i.ToString("D4"),"成员"+i)).ToArray());
var pg=pages.ReadDirectory(Section.Master,"",0,2,2,50);
Check(pg.Rows.Length==13 && pg.Index==2 && pg.Total==113 && pg.Rows[^1].Customer.Number=="+12025450000","SQL last page count, descending number order and limit");
Check(pages.ReadDirectory(Section.Master,"成员112",0,0,100,50).Rows.Single().Customer.Name=="成员112","SQL search and stale page clamp");
Check(pages.ReadDirectory(Section.Master,"成员112",0,0,0,50,selected:new[]{1,113}).RemovedSelections.SequenceEqual(new[]{1}),"filter preserves matching selections and removes only hidden ids");
var first=pages.ReadDirectory(Section.Master,"",0,0,0,1).Rows[0].Customer;
pages.SetCustomerFlag(first.Id,Section.Vip,true);
Check(pages.ReadDirectory(Section.Vip,"",3,0,0,50).Rows.Single().Customer.Id==first.Id,"SQL combined tag and unknown investor filter");
pages.Register(first.Id,Section.Stock,"one","跟进中",DateTime.Today,null,"");pages.Register(first.Id,Section.Stock,"two","跟进中",DateTime.Today,null,"");
var ledgerPage=pages.ReadDirectory(Section.Stock,"",0,0,1,1);
Check(ledgerPage.Total==2 && ledgerPage.People==1 && ledgerPage.Rows.Single().Entry?.Section==Section.Stock,"ledger pages distinguish customer count from registration count");
Refuses(()=>pages.ReadDirectory(Section.Master,"",0,0,0,50,new CancellationToken(true)),"cancelled directory request is not published");
var transferDir=Directory.CreateDirectory(Path.Combine(root,"receipts-order")).FullName;
store.SetFeed("A",transferDir);store.Track("A","G","ordered","等待回执",null);
void ReceiptFile(string status,DateTimeOffset time){
    var file=Path.Combine(transferDir,"receipt.json");
    File.WriteAllText(file,System.Text.Json.JsonSerializer.Serialize(new[]{new{type="回执",group="G",id="ordered",phone,at=time,status}}));
    store.ProcessFeed("A","专用 WS",transferDir,file);
}
Refuses(()=>store.ProcessFeed("A","专用 WS",transferDir,file),"direct feed service rejects files outside granted folder");
ReceiptFile("已送达",now);ReceiptFile("明确未读",now.AddMinutes(-2));
Check(Value("SELECT status FROM receipt WHERE message_id='ordered'")=="已送达","stale earlier receipt cannot replace newer observation");
ReceiptFile("已送达",now.AddMinutes(3));ReceiptFile("明确未读",now.AddMinutes(2));
Check(Value("SELECT status FROM receipt WHERE message_id='ordered'")=="已送达","newer repeated status advances observation watermark");
ReceiptFile("已读",now.AddMinutes(5));ReceiptFile("已读",now.AddMinutes(5));
Check(Value("SELECT count(*) FROM receipt WHERE message_id='ordered' AND status='已读'")=="1","duplicate receipt file leaves exactly one read");
Console.WriteLine($"{checks} checks passed");
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
return 0;


// A rebuilt older database never had views added by later releases; drop every view that reads a removed table or column.
static void DropDependentViews(Microsoft.Data.Sqlite.SqliteConnection db,string script)
{
    var gone=System.Text.RegularExpressions.Regex.Matches(script,@"DROP (?:TABLE|INDEX) (\w+)|DROP COLUMN (\w+)")
        .Select(m=>m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value).ToHashSet();
    for(bool again=true;again;){
        again=false;
        var views=new List<(string Name,string Sql)>();
        using(var find=db.CreateCommand()){
            find.CommandText="SELECT name,sql FROM sqlite_schema WHERE type='view'";
            using var reader=find.ExecuteReader();
            while(reader.Read())views.Add((reader.GetString(0),reader.GetString(1)));
        }
        var explicitViews=System.Text.RegularExpressions.Regex.Matches(script,"DROP VIEW ([A-Za-z0-9_]+)").Select(m=>m.Groups[1].Value).ToHashSet();
        foreach(var (name,_) in views.Where(v=>!explicitViews.Contains(v.Name) && gone.Any(g=>System.Text.RegularExpressions.Regex.IsMatch(v.Sql,"(?<![A-Za-z0-9_])"+g+"(?![A-Za-z0-9_])")))){
            using var drop=db.CreateCommand();drop.CommandText="DROP VIEW "+name;drop.ExecuteNonQuery();
            gone.Add(name);again=true;
        }
    }
}

// Recreate exactly the views the downgraded version defines, so the fixture passes the restore schema check.
static void MatchVersionViews(Microsoft.Data.Sqlite.SqliteConnection db,string script)
{
    int version=int.Parse(System.Text.RegularExpressions.Regex.Match(script,"PRAGMA user_version=([0-9]+)").Groups[1].Value);
    static Dictionary<string,string> Views(Microsoft.Data.Sqlite.SqliteConnection source)
    {
        using var find=source.CreateCommand();find.CommandText="SELECT name,sql FROM sqlite_schema WHERE type='view'";
        using var reader=find.ExecuteReader();var views=new Dictionary<string,string>();
        while(reader.Read())views[reader.GetString(0)]=reader.GetString(1);
        return views;
    }
    using var expected=CrmStore.ExpectedSchema(version);
    var want=Views(expected);
    foreach(var (name,sql) in Views(db))
        if(!want.TryGetValue(name,out var target) || target!=sql){using var drop=db.CreateCommand();drop.CommandText="DROP VIEW "+name;drop.ExecuteNonQuery();}
    var have=Views(db);
    foreach(var (name,sql) in want)
        if(!have.ContainsKey(name)){using var create=db.CreateCommand();create.CommandText=sql;create.ExecuteNonQuery();}
    // Later releases add tables and indexes the downgrade script does not know about; an older database has none of them.
    static List<(string Type,string Name)> Objects(Microsoft.Data.Sqlite.SqliteConnection source)
    {
        using var find=source.CreateCommand();find.CommandText="SELECT type,name FROM sqlite_schema WHERE type IN('index','table') AND name NOT LIKE 'sqlite_%'";
        using var reader=find.ExecuteReader();var rows=new List<(string,string)>();
        while(reader.Read())rows.Add((reader.GetString(0),reader.GetString(1)));
        return rows;
    }
    var keep=Objects(expected).ToHashSet();
    using(var off=db.CreateCommand()){off.CommandText="PRAGMA foreign_keys=OFF";off.ExecuteNonQuery();}
    foreach(var (type,name) in Objects(db).Where(o=>!keep.Contains(o)).OrderBy(o=>o.Type=="table"))
        if(Objects(db).Contains((type,name))){using var drop=db.CreateCommand();drop.CommandText="DROP "+type.ToUpperInvariant()+" "+name;drop.ExecuteNonQuery();}
}
