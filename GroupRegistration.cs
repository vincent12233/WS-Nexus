using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal static class GroupRegistration
{
    // The catalog supplies a fixed group. The legacy manual intake also supports a first observation.
    private static TextBox GroupField(string? group)
    {
        var field=WorkspaceForms.Text("群组标识",group??"");
        field.IsReadOnly=group!=null;
        return field;
    }

    internal static async Task<bool> Member(FrameworkElement host,string account,string? group=null,Action? check=null,Action<bool>? result=null)
    {
        var scope=GroupField(group);
        var phone=WorkspaceForms.Text("可靠原始号码（国际格式）");
        var key=WorkspaceForms.Text("来源事件编号",Guid.NewGuid().ToString("N"));
        var kind=WorkspaceForms.Choice("明确成员事件","进群","退群");
        var identity=WorkspaceForms.Text("来源成员标识（可选）");
        bool changed=false;
        bool saved=await WorkspaceForms.Form(host,"本地成员事件 · "+account,"处理事件",()=>{
            check?.Invoke();
            changed=CrmStore.Current.Observe(new(account,scope.Text.Trim(),key.Text.Trim(),phone.Text,
                WorkspaceForms.Value(kind),DateTimeOffset.UtcNow),identity.Text.Trim());
        },scope,identity,phone,key,kind);
        if(saved)result?.Invoke(changed);
        return saved;
    }

    internal static Task<bool> Track(FrameworkElement host,string account,string? group=null,Action? check=null)
    {
        var scope=GroupField(group);
        var message=WorkspaceForms.Text("消息编号");
        var label=WorkspaceForms.Text("追踪名称");
        var state=WorkspaceForms.Choice("本地来源状态","等待回执","仅总数","同步失败","权限不足","已取消");
        var total=WorkspaceForms.Text("来源提供的已读人数");
        return WorkspaceForms.Form(host,"指定群消息 · "+account,"登记",()=>{
            check?.Invoke();
            CrmStore.Current.Track(account,scope.Text.Trim(),message.Text.Trim(),WorkspaceForms.Value(state),
                int.TryParse(total.Text,out var n)?n:null,label.Text.Trim());
        },scope,message,label,state,total);
    }

    internal static Task<bool> Receipt(FrameworkElement host,string account,string? group=null,string? tracked=null,GroupDetail? target=null,Action? check=null)
    {
        var scope=GroupField(group);
        var message=WorkspaceForms.Text("指定消息标识",tracked??"");
        message.IsReadOnly=tracked!=null;
        var person=target==null?WorkspaceForms.People():null;
        FrameworkElement member=person is null?new TextBlock{Text=target!.Title+"  "+target.Detail,TextWrapping=TextWrapping.Wrap}:person;
        var status=WorkspaceForms.Choice("明确回执","已读","已送达","明确未读");
        return WorkspaceForms.Form(host,"本地阅读回执 · "+account,"保存回执",()=>{
            check?.Invoke();
            CrmStore.Current.RecordReceipt(account,scope.Text.Trim(),message.Text.Trim(),
                target?.CustomerId??WorkspaceForms.Person(person!),WorkspaceForms.Value(status));
        },scope,message,member,status);
    }

    internal static Task<bool> VerifyIdentity(FrameworkElement host,string account,string identity,Action check)
    {
        var phone=WorkspaceForms.Text("已核实的国际格式号码");
        return WorkspaceForms.Form(host,"核对来源身份 · "+account+" / "+identity,"确认关联",()=>{
            check();
            CrmStore.Current.ConfirmIdentity(account,identity,phone.Text);
        },phone,new TextBlock{Text="核对结果用于该账号下此来源身份的待处理事件。已入账的历史事件保留原归属。",TextWrapping=TextWrapping.Wrap});
    }
    internal static Task<bool> Settings(FrameworkElement host,string account,string group,string title,Action? check=null)
    {
        var name=WorkspaceForms.Text("群组名称",title);
        var enabled=new CheckBox{Content="生成进退群提醒（含历史补采）",IsChecked=CrmStore.Current.Query(
            "SELECT notify FROM group_setting WHERE account=$p0 AND group_id=$p1",account,group).FirstOrDefault()?[0]!="0"};
        return WorkspaceForms.Form(host,"群组设置 · "+account+" / "+group,"保存",()=>{
            check?.Invoke();
            CrmStore.Current.SetGroup(account,group,name.Text,enabled.IsChecked==true);
        },name,enabled);
    }
}
