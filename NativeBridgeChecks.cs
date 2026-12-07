using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WSNexus;

public sealed partial class AppShell
{
    // Phase 1 of the bridge seam: the desk talks to one transport contract, the device bridge is its
    // first implementation, and a provider choice without an adapter still falls back honestly.
    private async Task CheckBridgeContract(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        const string account="普通 A",peer="+12025550161";
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}

        store.AllowPrivatePeer(account,peer);
        Check(BridgeGateway.KindFor(account)==BridgeKind.Device,"未设置接入方式时默认使用设备登录桥");
        var first=BridgeGateway.Private(account);
        var second=BridgeGateway.Private(account);
        Check(ReferenceEquals(first,second),"同一账号复用同一个接入实例");
        Check(first.Account==account && first.Kind==BridgeKind.Device,"适配器报告账号与设备桥类型");
        Check(first.State==WsDeviceSession.ForPrivate(account).State,"连接状态与设备会话一致");
        Check(first.HasSavedSession()==WsDeviceSession.ForPrivate(account).HasSavedSession(),"已有登录的判定与设备会话一致");
        Check(first.History(peer)==WsDeviceSession.ForPrivate(account).History(peer),"历史状态与设备会话一致");
        Check(first.Image is null == (WsDeviceSession.ForPrivate(account).Image is null),"二维码与设备会话同步");

        store.SavePreference("bridge.kind/"+account,"waha");
        Check(BridgeGateway.KindFor(account)==BridgeKind.Waha,"保存的接入方式可被读取");
        BridgeGateway.Forget(account);
        var waha=BridgeGateway.Private(account);
        Check(waha.Kind==BridgeKind.Waha && waha is WahaTransport,"WAHA 接入方式使用 WAHA 适配器");
        Check(waha.State=="unconfigured" && !waha.Busy,"没有地址时明确未配置而不是假装已连接");
        Check(BridgeGateway.Private(account)==waha,"WAHA 适配器同样按账号复用");
        Check(BridgeGateway.KindKey(BridgeKind.Waha)=="waha" && BridgeGateway.KindKey(BridgeKind.Device)=="device","接入方式键名可往返");
        store.SavePreference("bridge.kind/"+account,"device");
        BridgeGateway.Forget(account);
        Check(BridgeGateway.KindFor(account)==BridgeKind.Device,"接入方式恢复为设备桥");
        Check(BridgeGateway.Private(account).Kind==BridgeKind.Device,"恢复后重新使用设备登录桥");

        await File.WriteAllLinesAsync(Path.Combine(docs,"bridge-contract.txt"),checks);
    }
}
