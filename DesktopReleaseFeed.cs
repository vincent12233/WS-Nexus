using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

internal sealed record DesktopRelease(Version Version,long Size,string Digest,long AssetId,string? LocalFile);

internal static class DesktopReleaseFeed
{
    internal const string Installer="WS Nexus.exe";
    internal const string Mirror=@"C:\WS-Nexus-Releases";
    internal static readonly Version Current=Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
    private const string Api="https://api.github.com/repos/vincent12233/WS-Nexus/releases/";
    private static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromMinutes(15)};
    private static readonly string State=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WSNexus","Updates");
    private static string TokenFile=>Path.Combine(State,"github.dpapi");
    internal static bool Connected=>File.Exists(TokenFile);
    internal static bool HasMirror=>File.Exists(Path.Combine(Mirror,"stable.json"));
    internal static void SetToken(string value)
    {
        if(value.Length==0){File.Delete(TokenFile);return;}
        if(value.Length>512 || value.Any(char.IsWhiteSpace))throw new InvalidDataException("访问令牌格式无效。");
        Directory.CreateDirectory(State);
        var tmp=Path.Combine(State,Guid.NewGuid()+".tmp");
        try{
            File.WriteAllBytes(tmp,ProtectedData.Protect(Encoding.UTF8.GetBytes(value),null,DataProtectionScope.CurrentUser));
            File.Move(tmp,TokenFile,true);
        }finally{File.Delete(tmp);}
    }
    private static string Token()=>Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile),null,DataProtectionScope.CurrentUser));

    internal static DesktopRelease ReadManifest(byte[] data,long asset=0,string? mirror=null)
    {
        using var json=JsonDocument.Parse(data);
        var root=json.RootElement;
        string v=root.GetProperty("version").GetString()??"",digest=root.GetProperty("sha256").GetString()??"";
        long size=root.GetProperty("size").GetInt64();
        if(!Version.TryParse(v,out var version) || version.Build<0 || version.Revision>=0 || version.ToString()!=v ||
           size is <=0 or >1073741824 || digest.Length!=64 || !digest.All(c=>char.IsAsciiDigit(c)||c is >= 'a' and <= 'f'))
            throw new InvalidDataException("发行信息格式无效。");
        using var resource=typeof(DesktopReleaseFeed).Assembly.GetManifestResourceStream("WSNexus.ReleaseSigner")!;
        using var bytes=new MemoryStream();resource.CopyTo(bytes);
        using var cert=X509CertificateLoader.LoadCertificate(bytes.ToArray());
        using var key=cert.GetRSAPublicKey()!;
        var signed=Encoding.ASCII.GetBytes(FormattableString.Invariant($"WSNexus/update/v1\nwin-x64\n{v}\n{size}\n{digest}\n"));
        if(!key.VerifyData(signed,Convert.FromBase64String(root.GetProperty("signature").GetString()!),HashAlgorithmName.SHA256,RSASignaturePadding.Pss))
            throw new InvalidDataException("发布者签名无效。");
        return new(version,size,digest,asset,mirror==null?null:Path.Combine(mirror,v,Installer));
    }

    private static async Task<HttpResponseMessage> RequestAsync(string route,bool binary,string token,CancellationToken ct)
    {
        Uri uri=new(Api+route);
        for(int i=0;i<5;i++){
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("WS-Nexus-Updater/1");
            request.Headers.Accept.ParseAdd(binary?"application/octet-stream":"application/vnd.github+json");
            if(uri.Host=="api.github.com")request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)response.StatusCode is >=300 and <=399){
                var location=response.Headers.Location;response.Dispose();
                if(location==null)throw new InvalidDataException("更新下载地址无效。");
                uri=new Uri(uri,location);
                if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 ||
                   !(uri.Host=="api.github.com" || uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("更新下载地址不属于 GitHub。");
                continue;
            }
            if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized){
                response.Dispose();throw new InvalidOperationException("GitHub 未授权访问此发行版。请检查令牌是否有 WS-Nexus 仓库的 Contents 只读权限。");
            }
            if(!response.IsSuccessStatusCode){var code=(int)response.StatusCode;response.Dispose();throw new IOException($"GitHub 服务返回 {code}。");}
            return response;
        }
        throw new IOException("下载重定向过多。");
    }
    private static async Task<byte[]> ReadSmall(Stream input,int max,CancellationToken ct)
    {
        using var result=new MemoryStream();var buffer=new byte[8192];int n;
        while((n=await input.ReadAsync(buffer,ct))>0){
            if(result.Length+n>max)throw new InvalidDataException("更新元数据超过大小限制。");
            result.Write(buffer,0,n);
        }
        return result.ToArray();
    }
    internal static async Task<DesktopRelease> LatestAsync(CancellationToken ct)
    {
        if(!Connected){
            if(!HasMirror)throw new InvalidOperationException("首次检查私有发行版，请先连接 GitHub 更新源。");
            using var file=File.OpenRead(Path.Combine(Mirror,"stable.json"));
            return ReadManifest(await ReadSmall(file,16384,ct),mirror:Mirror);
        }
        string token=Token();
        using var meta=await RequestAsync("latest",false,token,ct);
        using var json=JsonDocument.Parse(await ReadSmall(await meta.Content.ReadAsStreamAsync(ct),1048576,ct));
        var root=json.RootElement;
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())throw new InvalidDataException("发行版尚未正式发布。");
        var assets=root.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("state").GetString()=="uploaded").ToArray();
        long assetId(string name)=>assets.Single(a=>name==a.GetProperty("name").GetString()).GetProperty("id").GetInt64();
        var exe=assets.Single(a=>a.GetProperty("name").GetString() is Installer or "WS.Nexus.exe" or "WS-Nexus.exe");
        using var manifest=await RequestAsync($"assets/{assetId("update.json")}",true,token,ct);
        var release=ReadManifest(await ReadSmall(await manifest.Content.ReadAsStreamAsync(ct),16384,ct),exe.GetProperty("id").GetInt64());
        if(root.GetProperty("tag_name").GetString()!="v"+release.Version || exe.GetProperty("size").GetInt64()!=release.Size)
            throw new InvalidDataException("发行标签、安装包与签名清单不匹配。");
        return release;
    }

    internal static async Task InstallAsync(DesktopRelease release,IProgress<int> progress,CancellationToken ct,Action installing)
    {
        if(release.Version<=Current)throw new InvalidOperationException("当前版本已经是最新版本。");
        string folder=Path.Combine(State,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,Installer);
        try{
            using(var response=release.LocalFile==null?await RequestAsync($"assets/{release.AssetId}",true,Token(),ct):null)
            using(var input=release.LocalFile!=null?File.OpenRead(release.LocalFile):await response!.Content.ReadAsStreamAsync(ct))
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true)){
                var buf=new byte[131072];long total=0;int n,previous=-1;
                while((n=await input.ReadAsync(buf,ct))>0){
                    total+=n;if(total>release.Size)throw new InvalidDataException("安装包大小校验失败。");
                    await output.WriteAsync(buf.AsMemory(0,n),ct);
                    int percent=(int)(100*total/release.Size);if(previous!=percent){progress.Report(percent);previous=percent;}
                }
                if(total!=release.Size)throw new EndOfStreamException("安装包下载不完整。");
            }
            using var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
            var digest=Convert.ToHexString(await SHA256.HashDataAsync(locked,ct));
            if(!digest.Equals(release.Digest,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("安装包与发布者签名的 SHA-256 不符。");
            ct.ThrowIfCancellationRequested();
            installing();
            using var setup=Process.Start(new ProcessStartInfo(path,"/S"){UseShellExecute=false,WorkingDirectory=folder})??throw new IOException("无法启动安装程序。");
            await setup.WaitForExitAsync();
            if(setup.ExitCode!=0)throw new IOException($"安装程序返回 {setup.ExitCode}。");
            string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","WSNexus",release.Version.ToString(),"WSNexus.dll");
            if(System.Reflection.AssemblyName.GetAssemblyName(installed).Version?.ToString(3)!=release.Version.ToString())
                throw new IOException("安装后未找到对应版本。");
        }finally{File.Delete(path);Directory.Delete(folder);}
    }
}
