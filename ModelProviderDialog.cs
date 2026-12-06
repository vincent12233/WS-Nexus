using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal static class ModelProviderDialog
{
    internal static async Task<bool> Show(FrameworkElement host,CrmStore store,string purpose){
        bool translation=purpose=="translation";
        var provider=new ComboBox{Header="模型服务",ItemsSource=CloudModel.Providers,HorizontalAlignment=HorizontalAlignment.Stretch};
        var presets=new ComboBox{Header="常用模型",HorizontalAlignment=HorizontalAlignment.Stretch};
        var model=WorkspaceForms.Text("模型 ID");model.MaxLength=160;
        var key=new PasswordBox{Header="API 密钥（仅本次会话）",PasswordRevealMode=PasswordRevealMode.Hidden};
        var notice=new TextBlock{TextWrapping=TextWrapping.Wrap};
        presets.SelectionChanged+=(_,_)=>{if(presets.SelectedItem is string id)model.Text=id;};
        provider.SelectionChanged+=(_,_)=>{
            if(provider.SelectedItem is not ModelProvider selected)return;
            bool cloud=selected.Id!="local";
            presets.Visibility=model.Visibility=key.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;
            presets.ItemsSource=cloud?selected.Models:null;
            model.Text=cloud?CloudModel.ModelId(store,purpose,selected):"";
            presets.SelectedItem=selected.Models.FirstOrDefault(id=>id==model.Text);
            key.Password=cloud?CloudModel.SessionKey(store,selected):"";
            notice.Text=!cloud?"使用本机已配置的模型。":translation?
                $"点击翻译时，所选消息或草稿的原文将发送给 {selected.Name}。":
                $"运营问答将请求 {selected.Name}，发送前可核对问题和汇总数据。";
        };
        provider.SelectedItem=CloudModel.Selected(store,purpose);
        return await WorkspaceForms.Form(host,translation?"翻译模型服务":"GPT 运营助手 · 模型服务","保存",()=>{
            var selected=(ModelProvider)provider.SelectedItem;
            string id=model.Text.Trim(),secret=key.Password.Trim();
            if(selected.Id!="local" && (id.Length==0 || secret.Length==0))throw new System.ArgumentException("请填写模型 ID 和此服务的密钥。");
            store.SaveModelProvider(purpose,selected.Id,id);
            if(selected.Id!="local")CloudModel.Remember(store,selected,secret);
        },provider,presets,model,key,notice);
    }
}
