using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

internal interface ITranslationService
{
    Task<string> Translate(string input,string language,CancellationToken cancellation);
}

internal interface IAssistantService
{
    Task<string> Assist(string action,string input,CancellationToken cancellation);
}

internal sealed class WorkspaceLanguageService(string model) : ITranslationService, IAssistantService
{
    public Task<string> Translate(string input,string language,CancellationToken cancellation)=>Process("翻译",input,language,cancellation);
    public Task<string> Assist(string action,string input,CancellationToken cancellation)=>Process(action,input,"",cancellation);
    internal static async Task<(string Model,string Text)> TranslateChatText(CrmStore store,string source,string language,CancellationToken token)
    {
        if(CloudModel.Configured(store,"translation") is {} cloud)return (cloud.Caption,await cloud.Translate(source,language,token));
        var models=await LocalModel.InstalledTranslationModels(token);
        string model=store.Preference("translator",store.Preference("model",""));
        if(model.Length==0 && models.Length==1)model=models[0];
        if(!models.Contains(model,StringComparer.Ordinal) && models.Contains(model+":latest",StringComparer.Ordinal))model+=":latest";
        if(!models.Contains(model,StringComparer.Ordinal))
            throw new InvalidOperationException("请在工作台的「聊天翻译设置」中选择已安装的本机模型。");
        ITranslationService translator=new WorkspaceLanguageService(model);
        var answer=await translator.Translate(source,language,token);
        return (model,answer);
    }

    private Task<string> Process(string action,string input,string language,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return model==""?Task.FromResult(DemoAnswer(action,input,language)):LocalModel.Run(model,action,input,language,cancellation);
    }
    internal static string DemoAnswer(string action,string input,string language)
    {
        const string question="Could you send me the schedule for Wednesday?";
        const string reply="Certainly. I will confirm the time this afternoon.";
        if(action=="翻译" && language=="简体中文")
        {
            if(input==question)return "可以把周三的安排发给我吗？";
            if(input==reply)return "当然可以。我今天下午会确认时间。";
            if(input=="城市：旧金山；职业：摄影师")return input;
        }
        if(action=="回复建议" && input==question)return "I’ll confirm Wednesday’s schedule and send it to you this afternoon.";
        if(action=="会话摘要" && input=="收件 / "+question+"\n发件 / "+reply)return "演示摘要 · 客户询问周三的安排，客服表示下午确认时间。待办为确认时间后回复。";
        if(action=="资料提取" && input=="城市：旧金山；职业：摄影师")return "{\"城市\":\"旧金山\",\"职业\":\"摄影师\"}";
        throw new InvalidOperationException("离线示例仅内置三条合成消息的指定结果。处理其他内容或语言，请在系统管理配置本机模型。");
    }
}

