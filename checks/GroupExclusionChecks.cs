using WSNexus;

internal static class GroupExclusionChecks
{
    internal static int Run()
    {
        var db=new CrmStore(CrmQaWorkspace.Data,false);
        const string a="专用 A",b="专用 B",phone="+12025550123",group="synthetic";
        var now=DateTimeOffset.UtcNow;
        void Expect(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
        db.ReceiveGroupDirectory(a,now,[new(group,"A")]);
        db.ReceiveGroupDirectory(b,now,[new(group,"B")]);
        var preview=db.PreviewGroupExclusions(a,["+1 (202) 555-0123",phone,"缺少区号"]);
        Expect(preview.Add.SequenceEqual([phone]) && preview.Duplicate==1 && preview.Invalid==1,"预览标准化、重复和无效号码");
        Expect(db.ChangeGroupExclusions(a,preview.Add,true)==1 && db.ChangeGroupExclusions(a,[phone],true)==0,"重复导入幂等");
        try{db.ChangeGroupExclusions(a,["+12025550119","bad"],true);throw new Exception("partial import");}catch(ArgumentException){}
        Expect(db.GroupExclusions(a).SequenceEqual([phone]) && db.GroupExclusions(b).Length==0,"批量事务回滚与账号隔离");
        try{db.ChangeGroupExclusions("普通 A",[phone],true);throw new Exception("wrong role");}catch(InvalidOperationException){}
        var join=new CrmStore.LocalEvent(a,group,"join",phone,"进群",now);
        Expect(db.ReceiveMember(join) && !db.ReceiveMember(join),"同一成员事件幂等");
        Expect(db.Observe(join with{Key="leave",Kind="退群"},"test-member"),"带来源身份的退群");
        Expect(db.Query("SELECT 1 FROM customer WHERE phone=$p0",phone).Length==0 &&
               db.Query("SELECT 1 FROM excluded_join_event WHERE account=$p0",a).Length==2,"保留进退事件且未创建客户");
        var reopened=new CrmStore(CrmQaWorkspace.Data,false);
        Expect(reopened.GroupExclusions(a).SequenceEqual([phone]) && File.Exists(reopened.Backup()),"重开与新版本备份验证");
        Expect(db.ReceiveMember(join with{Account=b}) && db.Query("SELECT 1 FROM customer WHERE phone=$p0",phone).Length==1,"其他专用账号可正常建档");
        Expect(db.ReceiveMember(join with{Key="new"}) && db.Query("SELECT 1 FROM member WHERE account=$p0",a).Length==1,"已有档案继续记录群关系");
        Expect(db.ChangeGroupExclusions(a,[phone],false)==1 && !db.ReceiveMember(join),"解除白名单后旧事件不补建");
        return 0;
    }
}
