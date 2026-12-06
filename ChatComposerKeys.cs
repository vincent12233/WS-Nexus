using System;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace WSNexus;

internal sealed class ChatComposerKeys
{
    internal bool Composing {get;private set;}
    private readonly Func<Task> send;
    internal ChatComposerKeys(TextBox input,Func<Task> send){
        this.send=send;
        input.TextCompositionStarted+=(_,_)=>Composing=true;
        input.TextCompositionEnded+=(_,_)=>input.DispatcherQueue.TryEnqueue(()=>Composing=false);
        input.LostFocus+=(_,_)=>Composing=false;
        input.PreviewKeyDown+=KeyDown;
    }
    private static bool Down(VirtualKey key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(key)&CoreVirtualKeyStates.Down)!=0;
    private async void KeyDown(object sender,KeyRoutedEventArgs e){
        if(e.Handled || e.Key!=VirtualKey.Enter || Composing || Down(VirtualKey.Shift) || Down(VirtualKey.Menu))return;
        e.Handled=true;
        if(!e.KeyStatus.WasKeyDown)await send();
    }
}
