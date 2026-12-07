using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private static void RecordHistory(SqliteConnection db,long id,string action,string detail,string? reference=null)
    {
        Run(db,"INSERT INTO history(customer_id,at,action,detail) VALUES($p0,$p1,$p2,$p3)",id,Now,action,detail);
        if(reference!=null)Run(db,"INSERT INTO history_entry(history_id,ref) VALUES(last_insert_rowid(),$p0)",reference);
    }
    private static void ValidateBackup(SqliteConnection db)
    {
        var version=Convert.ToInt32(Scalar(db,"PRAGMA user_version"));
        if(version is <2 or >CurrentVersion || !Equals(Scalar(db,"PRAGMA integrity_check"),"ok") || Scalar(db,"PRAGMA foreign_key_check")!=null)
            throw new InvalidDataException("备份不完整或版本不兼容。");
        VerifySchema(db,version);
    }
    private void SeedDemo()=>Write(db=>{
        if(Scalar(db,"SELECT value FROM preference WHERE name='demo-seeded'")!=null)return;
        var at=new DateTimeOffset(2026,12,1,9,0,0,TimeSpan.Zero);
        var events=new[]{
            new LocalEvent("专用 A","SG-01","D1","+14155550101","进群",at),
            new LocalEvent("专用 A","SG-01","D2","+12065550102","进群",at.AddMinutes(5)),
            new LocalEvent("专用 A","SG-02","D3","+12125550103","进群",at.AddMinutes(9)),
            new LocalEvent("专用 A","SG-01","D4","+12065550102","退群",at.AddDays(1))};
        foreach(var e in events)ReceiveMember(db,e);
        AttachFixture(db,events[0],"harbor");
        AttachFixture(db,events[1],"dune");
        AttachFixture(db,events[2],"ridge");
        Run(db,"""
            UPDATE customer_ops SET channel='客户转介绍',source_page='活动报名页',assistant='小禾',stage='跟进中'
            WHERE customer_id=(SELECT id FROM customer WHERE phone='+14155550101');
            UPDATE customer_ops SET channel='活动报名',source_page='线上讲座页',assistant='小宁',stage='待回访'
            WHERE customer_id=(SELECT id FROM customer WHERE phone='+12065550102');
            """);
        Run(db,"INSERT INTO group_title VALUES('专用 A','SG-01','周三交流小组'),('专用 A','SG-02','新成员答疑')");
        ReceiveMessages(db,[
            new("普通 A","demo-1","+14155550101","Could you send me the schedule for Wednesday?","收件",at.AddHours(1)),
            new("普通 A","demo-2","+14155550101","Certainly. I will confirm the time this afternoon.","发件",at.AddHours(2)),
            new("普通 A","demo-3","+14155550106","城市：旧金山；职业：摄影师","收件",at.AddHours(3))]);
        RegisterTrack(db,"专用 A","SG-01","公告-01","等待回执",null,"公告-01");
        RecordReceipt(db,"专用 A","SG-01","公告-01",1,"已读");
        Run(db,"INSERT INTO preference VALUES('demo-seeded','1')");
    });
    // The demo workspace opens with a few ordinary conversations, so the message workbench has something
    // to read and answer the first time it is opened instead of an empty rail.
    private void SeedDemoChat()
    {
        if(Preference("demo-chat-seeded","")=="1")return;
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var seeds=new (string Account,string Phone,(string Key,string Body,bool Out,int Ago)[] Lines)[]{
            ("普通 A","+14155550101",[
                ("c1","你好，上次说的方案我看过了。",false,5400),
                ("c2","好的，我整理一份更详细的说明发你。",true,5340),
                ("c3","主要想确认一下时间安排。",false,420)]),
            ("普通 A","+14155550106",[
                ("c4","资料我先看一下，晚点回复你。",false,7200)]),
            ("普通 B","+12065550102",[
                ("c5","周五的沟通还能按原时间吗？",false,1900),
                ("c6","可以，周五下午三点。",true,1840)]),
            ("普通 B","+12025550155",[
                ("c7","清单已经发你了，请查收。",false,640)])
        };
        foreach(var seed in seeds){
            AllowPrivatePeer(seed.Account,seed.Phone);
            foreach(var line in seed.Lines)
                AcceptPrivateText(seed.Account,seed.Phone,line.Key,line.Body,line.Out,now-line.Ago,notify:!line.Out && line.Ago<1000);
        }
        SavePreference("demo-chat-seeded","1");
    }
    internal void LogService(string account,string key,string action,string result)=>Write(db=>Audit(db,action,account+" / "+key+" / "+result));
    internal void SaveDraft(string account,string phone,string draft)=>Write(db=>
        Run(db,"INSERT OR REPLACE INTO draft VALUES($p0,$p1,$p2)",account,phone,draft));
    internal void SetGroup(string account,string group,string title,bool notify)=>Write(db=>{
        ActiveGroup(db,account,group);
        if(title.Trim().Length==0)throw new ArgumentException("请输入群组名称。");
        Run(db,"INSERT OR REPLACE INTO group_title VALUES($p0,$p1,$p2)",account,group,title.Trim());
        Run(db,"INSERT OR REPLACE INTO group_setting VALUES($p0,$p1,$p2)",account,group,notify);
        RecordHandled(db,new(account,group,Guid.NewGuid().ToString("N"),"群组登记",DateTimeOffset.UtcNow,Value:title),"本地登记",notify?"开启提醒":"暂停提醒");
    });
    internal void Track(string account,string group,string message,string state,int? total,string label="")=>Write(db=>{
        RegisterTrack(db,account,group,message,state,total,label);
        RecordHandled(db,new(account,group,"追踪/"+message+"/"+state,state=="已取消"?"取消追踪":"登记追踪",DateTimeOffset.UtcNow,Message:message,Value:label),"本地登记",state);
    });
    private static void RegisterTrack(SqliteConnection db,string account,string group,string message,string state,int? total,string label)
    {
        RequireRole(db,account,"专用 WS");
        if(Scalar(db,"SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1 UNION ALL SELECT 1 FROM member WHERE account=$p0 AND group_id=$p1 LIMIT 1",account,group)==null)
            throw new ArgumentException("群组不属于此账号。");
        if(state is not ("等待回执" or "仅总数" or "同步失败" or "权限不足" or "已取消") || string.IsNullOrWhiteSpace(group)||string.IsNullOrWhiteSpace(message)||state=="仅总数"&&(total==null||total<0))throw new ArgumentException("请填写群号、消息编号及来源提供的非负人数。");
        ActiveGroup(db,account,group);
        var old=Scalar(db,"SELECT state FROM tracked WHERE account=$p0 AND group_id=$p1 AND message_id=$p2",account,group,message);
        if(state=="已取消"&&old==null)throw new ArgumentException("没有可取消的追踪。");
        if(Equals(old,"已取消")&&state!="已取消")throw new ArgumentException("请为新追踪使用独立消息标识。");
        Run(db,"INSERT INTO tracked VALUES($p0,$p1,$p2,$p3,$p4,$p5) ON CONFLICT(account,group_id,message_id) DO UPDATE SET state=excluded.state,total=excluded.total",account,group,message,state,state=="仅总数"?total:null,Now);
        var latest=Scalar(db,"SELECT complete FROM snapshot_event WHERE account=$p0 AND group_id=$p1 ORDER BY at DESC,source_id DESC LIMIT 1",account,group);
        if(Run(db,"INSERT OR IGNORE INTO tracking_scope VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,1)",account,group,message,string.IsNullOrWhiteSpace(label)?message:label,Now,latest==null?"本地关系名册":"成员快照及后续事件",Equals(latest,1L))>0)
            Run(db,"INSERT INTO tracking_target SELECT account,group_id,$p2,customer_id,1 FROM member WHERE account=$p0 AND group_id=$p1 AND present=1",account,group,message);
    }
    internal void HandleNotice(string account,string group,string key)=>Write(db=>
        Run(db,"UPDATE member_notice SET handled=1 WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",account,group,key));
}

