using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

internal static class OpenAiAssistant
{
    private static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(2)};

    internal static async Task<string> Ask(string model,string key,string prompt,CancellationToken cancellation,HttpClient? transport=null,string instruction=CloudModel.OperationsPrompt)
    {
        if(string.IsNullOrWhiteSpace(model)||string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("请在系统设置的 AI 模型中填写 OpenAI 模型名和本次会话密钥。");
        using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/responses");
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        request.Content=JsonContent.Create(new{model,store=false,instructions=instruction,
            input=prompt,max_output_tokens=1600});
        using var response=await (transport??Client).SendAsync(request,cancellation);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"OpenAI 返回 HTTP {(int)response.StatusCode}，请检查模型、密钥和额度。");
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
        var parts=json.RootElement.GetProperty("output").EnumerateArray().Where(v=>v.GetProperty("type").GetString()=="message")
            .SelectMany(v=>v.GetProperty("content").EnumerateArray()).Where(v=>v.GetProperty("type").GetString()=="output_text")
            .Select(v=>v.GetProperty("text").GetString());
        var answer=string.Join("\n",parts).Trim();
        return answer.Length>0?answer:throw new InvalidOperationException("模型未返回可显示的文字。");
    }
}
