using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class ModuleMark : UserControl
{
    public ModuleMark()=>InitializeComponent();

    public string Design
    {
        get=>design;
        set
        {
            design=value;
            Outline.Data=GeometryFor("Mark"+value);
            Detail.Data=GeometryFor("Detail"+value);
            Wash.Data=GeometryFor("Mark"+value);
            Style=ToneStyle(value,"Mark");
        }
    }
    internal static Style ToneStyle(string design,string component)
    {
        var resources=Application.Current.Resources;
        return (Style)resources["Glyph"+(string)resources["Tone"+design]+component];
    }
    internal Border InTile(double size)=>new()
    {
        Width=size,Height=size,CornerRadius=new CornerRadius(size/4),
        Style=ToneStyle(Design,"Tile"),Child=this
    };
    private string design="";
    private static Geometry GeometryFor(string key)=>(Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry),Application.Current.Resources[key]);
}
