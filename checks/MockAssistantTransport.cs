using System.Net;
using System.Text.Json;

internal sealed class MockAssistantTransport : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
    {
        using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellation));
        if(request.RequestUri!.ToString()!="https://api.openai.com/v1/responses" || request.Headers.Authorization?.Parameter!="test-key" ||
            body.RootElement.GetProperty("input").GetString()!="fixture only" || body.RootElement.GetProperty("store").GetBoolean())
            throw new InvalidOperationException("Unexpected assistant request");
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""
            {"output":[{"type":"message","content":[{"type":"output_text","text":"模拟答复"}]}]}
            """)};
    }
}
