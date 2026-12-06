using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed class ModuleIcon : DependencyObject
{
    // Designs requested without a matching resource; checks assert this stays empty on the pages they open.
    internal static readonly HashSet<string> Missing=new(StringComparer.Ordinal);
    public static readonly DependencyProperty DesignProperty=DependencyProperty.RegisterAttached(
        "Design",typeof(string),typeof(ModuleIcon),new PropertyMetadata(null,DesignChanged));
    public static string GetDesign(DependencyObject element)=>(string)element.GetValue(DesignProperty);
    public static void SetDesign(DependencyObject element,string value)=>element.SetValue(DesignProperty,value);

    internal static PathIcon Command(Symbol symbol,double size=18)
    {
        var icon=new PathIcon { Width=size,Height=size };
        SetDesign(icon,"Tool"+symbol);
        return icon;
    }

    private static void DesignChanged(DependencyObject element,DependencyPropertyChangedEventArgs args)
    {
        string design=(string)args.NewValue;
        if(Application.Current.Resources["ModuleIcon"+design] is not string path)
        {
            // A missing design must not take the page down; record it so the native checks can report it.
            Missing.Add(design);
            return;
        }
        var geometry=(Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry),path);
        if(element is Microsoft.UI.Xaml.Shapes.Path shape)
        {
            shape.Data=geometry;
            return;
        }
        var icon=(PathIcon)element;
        double size=double.IsNaN(icon.Width)?16:icon.Width;
        double scale=size/20;
        geometry.Transform=new ScaleTransform { ScaleX=scale,ScaleY=scale };
        icon.Data=geometry;
    }
}
