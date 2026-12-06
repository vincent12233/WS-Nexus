using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private sealed record ReviewFilter(string? Account=null,string? Field=null);
    private sealed record ReviewPlace(string Tab,ReviewFilter Filter,ChatLocation? Conversation,bool Overview,string? Selected);
    private ReviewFilter reviewFilter=new();
    private (ReviewPlace Place,ChatLocation Source)? sourceReturn;
    private ChatLocation? lastAcceptedSource;
    private bool IndependentReview=>reviewScope==null && overviewDetail!=OverviewQueue.Review;

    private void ClearReviewLinks()
    {
        sourceReturn=null;
        lastAcceptedSource=null;
    }

    private ReviewPlace ReviewPosition()=>new(tab,reviewFilter,reviewScope,overviewDetail==OverviewQueue.Review,(Items.SelectedItem as ActivityItem)?.Key);

    private void RestoreReview(ReviewPlace place)
    {
        reviewFilter=place.Filter;
        requestedOverview=place.Overview?OverviewQueue.Review:null;
        try{
            if(place.Conversation is {} chat)VisitChatReview(chat,place.Tab);
            else CenterPageRequested?.Invoke(CenterPage.Find("AI 智能中心",place.Tab));
        }
        finally{requestedOverview=null;}
        if(Items.Items.OfType<ActivityItem>().Any(r=>r.Key==place.Selected))SelectChatRecord(place.Selected);
    }

    private ChatLocation SelectedReviewSource()
    {
        var source=Selected().ReviewSource??throw new InvalidOperationException("来源消息当前不可用。");
        Store.CheckMessageUse(long.Parse(source.MessageId!));
        if(!Store.CanOpenChat(source.Account,source.Phone))throw new InvalidOperationException("来源会话当前不可用。");
        return source;
    }

    private void OpenReviewSource()
    {
        var source=SelectedReviewSource();
        var place=ReviewPosition();
        RestoreChat(source);
        if(CurrentChat()!=source)return;
        sourceReturn=(place,source);
        Render(false);
    }

    private void OpenReviewProfile(ChatLocation source)
    {
        if(!Store.CanOpenChat(source.Account,source.Phone) || CustomerFor(source) is not int owner)
            throw new InvalidOperationException("此来源当前没有可访问的客户主档。");
        var place=ReviewPosition();
        ProfileWithReturnRequested?.Invoke(owner,"返回补档审核",source.Account+" / "+source.Phone,()=>RestoreReview(place));
    }

    private async Task FilterReviews()
    {
        var accounts=Store.Query("SELECT name FROM account WHERE kind='普通 WS' AND name NOT IN(SELECT name FROM disabled_account) ORDER BY name").Select(r=>r[0]);
        var account=WorkspaceForms.Choice("来源账号",["全部普通账号",..accounts]);
        var field=WorkspaceForms.Choice("补档字段","全部字段","城市","职业","年龄","投资年限");
        if(reviewFilter.Account!=null && account.Items.Contains(reviewFilter.Account))account.SelectedItem=reviewFilter.Account;
        if(reviewFilter.Field!=null)field.SelectedItem=reviewFilter.Field;
        await WorkspaceForms.Form(this,"筛选补档建议","应用",()=>{
            reviewFilter=new(account.SelectedIndex>0?WorkspaceForms.Value(account):null,field.SelectedIndex>0?WorkspaceForms.Value(field):null);
            lastAcceptedSource=null;
        },account,field);
    }

    private void AcceptReview(long id,ChatLocation source,string? correction=null)
    {
        Store.Review(id,true,correction,source.Account,source.Phone);
        lastAcceptedSource=source;
        Notify("已补入 "+source.Phone+" 的客户档案。");
    }

    private void ReviewSuggestions(List<ActivityItem> rows)
    {
        var account=IndependentReview?reviewFilter.Account:reviewScope?.Account??overview.ReviewAccount;
        var field=IndependentReview?reviewFilter.Field:null;
        Summary.Text=string.Join("  ·  ",new[]{account??"全部普通账号",reviewScope?.Phone,field}.Where(s=>s!=null));
        if(lastAcceptedSource is {} accepted)
            ActionButton("查看刚补档的主档",Symbol.Contact,()=>Done(()=>OpenReviewProfile(accepted)));
        if(IndependentReview){
            ActionButton("筛选建议",Symbol.Filter,FilterReviews);
            if(reviewFilter!=new ReviewFilter())
                ActionButton("清除筛选",Symbol.Clear,()=>Done(()=>{reviewFilter=new();lastAcceptedSource=null;}));
        }
        if(reviewScope is {} scope){
            ActionButton("返回此会话",Symbol.Back,()=>Done(()=>RestoreChat(scope)));
            ActionButton("全部会话建议",Symbol.AllApps,()=>Done(()=>{reviewScope=null;lastAcceptedSource=null;reviewFilter=new();}));
            if(CustomerFor(scope) is int customer)
                ActionButton("打开客户主档",Symbol.Contact,()=>Done(()=>RequestChatProfile(customer,scope)));
            else ActionButton("为此号码建档",Symbol.Add,()=>CreateChatCustomer(scope));
        }
        foreach(var r in Store.ReviewEvidence(tab=="待审核",account,reviewScope?.Phone,field)){
            rows.Add(new(r[0],r[1]+" → "+r[2]+"  ·  "+r[3],r[4]+" / "+r[5]+"  ·  "+r[7] +(r[9].Length==0?"\n来源私聊："+r[6]:"\n本账号："+r[9]+"\n客户："+r[6])){
                ReviewSource=r[8].Length>0?new(r[4],r[5],r[8]):null,SourceBody=r[6]
            });
        }
        if(rows.Count==0)return;
        ActionButton("查看来源私聊",Symbol.Message,()=>Done(OpenReviewSource));
        ActionButton("翻译",Symbol.World,()=>ModelAction("翻译"));
        ActionButton("目标语言",Symbol.Setting,ChooseLanguage);
        if(reviewScope==null)ActionButton("打开客户主档",Symbol.Contact,()=>Done(()=>OpenReviewProfile(SelectedReviewSource())));
        ActionButton("安排人工跟进",Symbol.Calendar,async ()=>{
            var source=SelectedReviewSource();
            if(CustomerFor(source) is not int owner)throw new ArgumentException("这条建议尚未关联可跟进的客户。");
            await WorkspaceForms.NewTask(this,owner,fixedCustomer:reviewScope!=null);
        });
        if(tab!="待审核")return;
        ActionButton("采纳并补档",Symbol.Accept,()=>Done(()=>AcceptReview(long.Parse(Selected().Key),SelectedReviewSource())));
        ActionButton("修改后采纳",Symbol.Edit,async ()=>{
            long id=long.Parse(Selected().Key);
            var source=SelectedReviewSource();
            var current=Store.Query("SELECT field,value FROM suggestion WHERE id=$p0",id).Single();
            var value=WorkspaceForms.Text(current[0],current[1]);
            await WorkspaceForms.Form(this,"修订补档建议","采纳",()=>AcceptReview(id,source,value.Text),value);
        });
        ActionButton("拒绝建议",Symbol.Cancel,()=>Done(()=>Store.Review(long.Parse(Selected().Key),false,account:reviewScope?.Account,phone:reviewScope?.Phone)));
    }
}
