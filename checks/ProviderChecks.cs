using System.Net;
using System.Text.Json;
using WSNexus;

internal static class ProviderChecks
{
    private sealed class Fixture(CloudModel config,bool translate):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            if(request.RequestUri?.AbsoluteUri!=config.Provider.Endpoint || request.Headers.Authorization?.Parameter!=config.Key)
                throw new Exception("Wrong provider or key");
            var response=config.Provider.Id=="openai";
            using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var body=doc.RootElement;
            string? prompt=response?body.GetProperty("instructions").GetString():body.GetProperty("messages")[0].GetProperty("content").GetString();
            string? text=response?body.GetProperty("input").GetString():body.GetProperty("messages")[1].GetProperty("content").GetString();
            if(body.GetProperty("model").GetString()!=config.Model || text!="合成文字" || (translate?!prompt!.Contains("英语"):prompt!=CloudModel.OperationsPrompt))throw new Exception("Incorrect task payload");
            return new(HttpStatusCode.OK){Content=new StringContent(response?
                """{"output":[{"type":"message","content":[{"type":"output_text","text":"answer"}]}]}""":
                """{"choices":[{"message":{"content":"answer"}}]}""")};
        }
    }
    internal static async Task<int> Run(){
        var store=new CrmStore(Path.Combine(CrmQaWorkspace.Data,"providers"),seedCustomers:false);
        foreach(var provider in CloudModel.Providers.Where(p=>p.Id!="local")){
            var config=new CloudModel(provider,provider.Models[0],"synthetic-"+provider.Id);
            foreach(bool translation in new[]{false,true}){
                using var client=new HttpClient(new Fixture(config,translation));
                var result=translation?await config.Translate("合成文字","英语",default,client):
                    await config.Complete(CloudModel.OperationsPrompt,"合成文字",default,client);
                if(result!="answer")throw new Exception("Unexpected response");
            }
            store.SaveModelProvider("assistant",provider.Id,config.Model);
            CloudModel.Remember(store,provider,config.Key);
            if(CloudModel.Configured(store,"assistant")!=config || CloudModel.Configured(store,"translation")!=null)throw new Exception("Settings crossed purposes");
            Console.WriteLine("PASS "+provider.Name+" 运营问答、翻译、设置隔离");
        }
        var other=new CrmStore(Path.Combine(CrmQaWorkspace.Data,"second"),seedCustomers:false);
        if(CloudModel.Providers.Any(p=>CloudModel.SessionKey(other,p)!=""))throw new Exception("Workspace key leak");
        Console.WriteLine("PASS workspace session key isolation");return 0;
    }
}
