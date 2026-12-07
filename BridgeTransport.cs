using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace WSNexus;

// One account can be served by different WhatsApp bridges. Everything above this contract — the desk,
// the local store, unread and delivery state — stays the same; each provider only maps its wire format
// into the same events and the same stored messages.
internal enum BridgeKind
{
    Device,
    Waha,
    WppConnect,
    Webhook,
    CloudApi
}

internal interface IBridgeTransport
{
    string Account {get;}
    BridgeKind Kind {get;}
    string State {get;}
    bool Busy {get;}
    byte[]? Image {get;}
    string DirectoryCounts {get;}
    string ArchiveStatus {get;}
    string ChatSyncStatus {get;}
    bool HasSavedSession();
    void Start();
    void Pause();
    void Stop();
    Task AddPeer(string phone);
    Task SetDiscovery(bool enabled);
    Task SyncDirectory();
    Task RequestHistory(string phone);
    Task SendText(string phone,string body,string? id=null);
    Task MarkRead(string phone,string[] ids);
    Task RetryReads(string phone);
    Task SetMediaEnabled(bool enabled);
    Task SendMedia(string phone,string kind,string name,string mime,byte[] bytes);
    string History(string phone);
}

// The existing device-login bridge behind the common contract. Behaviour is unchanged: this type only
// forwards to the session the rest of the app already uses.
internal sealed class WsDeviceTransport(string account) : IBridgeTransport
{
    private WsDeviceSession Session=>WsDeviceSession.ForPrivate(account);
    public string Account=>account;
    public BridgeKind Kind=>BridgeKind.Device;
    public string State=>Session.State;
    public bool Busy=>Session.Busy;
    public byte[]? Image=>Session.Image;
    public string DirectoryCounts=>Session.DirectoryCounts;
    public string ArchiveStatus=>Session.ArchiveStatus;
    public string ChatSyncStatus=>Session.ChatSyncStatus;
    public bool HasSavedSession()=>Session.HasSavedSession();
    public void Start()=>Session.ConnectInbox();
    public void Pause()=>Session.PauseInbox();
    public void Stop()=>Session.Stop();
    public Task AddPeer(string phone)=>Session.AddPeer(phone);
    public Task SetDiscovery(bool enabled)=>Session.SetDiscovery(enabled);
    public Task SyncDirectory()=>Session.SyncDirectory();
    public Task RequestHistory(string phone)=>Session.RequestHistory(phone);
    public Task SendText(string phone,string body,string? id=null)=>Session.SendText(phone,body,id);
    public Task MarkRead(string phone,string[] ids)=>Session.MarkRead(phone,ids);
    public Task RetryReads(string phone)=>Session.RetryReads(phone);
    public Task SetMediaEnabled(bool enabled)=>Session.SetMediaEnabled(enabled);
    public Task SendMedia(string phone,string kind,string name,string mime,byte[] bytes)=>Session.SendMedia(phone,kind,name,mime,bytes);
    public string History(string phone)=>Session.History(phone);
}

// Chooses the transport for an account. The kind is read once per account and kept until the settings
// UI calls Forget after a change, so per-keystroke calls do not open the database.
internal static class BridgeGateway
{
    private const string KindPrefix="bridge.kind/";
    private static readonly Dictionary<string,IBridgeTransport> cache=new(StringComparer.Ordinal);
    internal static BridgeKind KindFor(string account)
    {
        string value;
        try{value=CrmStore.Current.Preference(KindPrefix+account,"device");}
        catch(Exception){return BridgeKind.Device;}
        return value switch{
            "waha"=>BridgeKind.Waha,"wppconnect"=>BridgeKind.WppConnect,
            "webhook"=>BridgeKind.Webhook,"cloud"=>BridgeKind.CloudApi,_=>BridgeKind.Device};
    }
    internal static string KindKey(BridgeKind kind)=>kind switch{
        BridgeKind.Waha=>"waha",BridgeKind.WppConnect=>"wppconnect",
        BridgeKind.Webhook=>"webhook",BridgeKind.CloudApi=>"cloud",_=>"device"};
    internal static IBridgeTransport Private(string account)
    {
        lock(cache){
            if(cache.TryGetValue(account,out var existing))return existing;
            IBridgeTransport transport=KindFor(account)==BridgeKind.Waha?
                new WahaTransport(account):new WsDeviceTransport(account);
            cache[account]=transport;
            return transport;
        }
    }
    // Called by the settings UI and the checks after the provider choice or its endpoint changes.
    internal static void Forget(string account)
    {
        lock(cache){
            if(cache.Remove(account,out var transport))transport.Stop();
        }
    }
}
