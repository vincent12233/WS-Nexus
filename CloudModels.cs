using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

internal sealed record ModelProvider(string Id,string Name,string Endpoint,params string[] Models)
{
    public override string ToString()=>Name;
}

internal sealed record CloudModel(ModelProvider Provider,string Model,string Key)
{
    internal string Caption=>Provider.Name+" · "+Model;
    internal const string OperationsPrompt="根据给出的工作区汇总回答运营问题，区分事实和建议，使用中文。";
    internal static readonly ModelProvider[] Providers=[
        new("local","本机模型","",""),
        new("openai","OpenAI","https://api.openai.com/v1/responses","gpt-4.1-mini","gpt-4.1"),
        new("deepseek","DeepSeek","https://api.deepseek.com/chat/completions","deepseek-flash","deepseek-v4-pro"),
        new("groq","Groq","https://api.groq.com/openai/v1/chat/completions","openai/gpt-oss-20b","openai/gpt-oss-120b"),
        new("gemini","Google Gemini","https://generativelanguage.googleapis.com/v1beta/openai/chat/completions","gemini-4-hydrogen")
    ];
    private static readonly ConcurrentDictionary<(string Workspace,string Provider),string> Keys=new();
    private static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(2)};
    internal static string SessionKey(CrmStore store,ModelProvider provider)=>Keys.TryGetValue((store.WorkspaceId,provider.Id),out var key)?key:"";
    internal static void Remember(CrmStore store,ModelProvider provider,string key)=>Keys[(store.WorkspaceId,provider.Id)]=key;
    internal static string ModelId(CrmStore store,string purpose,ModelProvider provider)=>store.Preference(purpose+"."+provider.Id+".model",provider.Models[0]);
    internal static ModelProvider Selected(CrmStore store,string purpose){
        string id=store.Preference(purpose+".provider","local");
        return Providers.FirstOrDefault(p=>p.Id==id)??throw new InvalidOperationException("请选择有效的模型服务。");
    }
    internal static CloudModel? Configured(CrmStore store,string purpose){
        var provider=Selected(store,purpose);
        return provider.Id=="local"?null:new(provider,ModelId(store,purpose,provider),SessionKey(store,provider));
    }
    internal async Task<string> Complete(string instruction,string text,CancellationToken token,HttpClient? transport=null){
        if(string.IsNullOrWhiteSpace(Key)||string.IsNullOrWhiteSpace(Model))
            throw new InvalidOperationException($"请在系统设置中填写 {Provider.Name} 模型和本次会话的 API 密钥。");
        if(Provider.Id=="openai")return await OpenAiAssistant.Ask(Model,Key,text,token,transport,instruction);
        using var request=new HttpRequestMessage(HttpMethod.Post,Provider.Endpoint);
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",Key);
        request.Content=JsonContent.Create(new{model=Model,messages=new[]{new{role="system",content=instruction},new{role="user",content=text}}});
        using var response=await (transport??Client).SendAsync(request,token);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"{Provider.Name} 返回 HTTP {(int)response.StatusCode}，请核对模型、密钥及额度。");
        using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        if(json.RootElement.TryGetProperty("choices",out var choices) && choices.ValueKind==JsonValueKind.Array && choices.GetArrayLength()>0 &&
           choices[0].TryGetProperty("message",out var message) && message.TryGetProperty("content",out var body) && body.ValueKind==JsonValueKind.String && body.GetString()?.Trim() is {Length:>0} answer)return answer;
        throw new InvalidOperationException(Provider.Name+" 未返回可显示的文字。");
    }
    internal Task<string> Translate(string text,string language,CancellationToken token,HttpClient? transport=null)=>
        Complete("把用户提供的原文翻译为"+language+"。仅返回译文，保留换行、数字和专有名词。",text,token,transport);
}
