using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace WSNexus;

internal static class SketchDocument
{
    private static string Id()=>Guid.NewGuid().ToString().ToUpperInvariant();
    private static object Frame(double x,double y,double w,double h)=>new { _class="rect",constrainProportions=false,x,y,width=w,height=h };
    private static double Num(XElement e,string name,double fallback=0)=>
        double.TryParse((string?)e.Attribute(name),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)?n:fallback;
    private static object Color(string hex,double opacity)
    {
        var rgb=Convert.ToUInt32(hex.TrimStart('#'),16);
        return new {_class="color",alpha=opacity,red=(rgb>>16)/255.0,green=(rgb>>8&255)/255.0,blue=(rgb&255)/255.0};
    }
    private static Dictionary<string,object> Layer(string type,string name,object frame)=>new(){
        ["_class"]=type,["do_objectID"]=Id(),["name"]=name,["frame"]=frame,["isVisible"]=true,["isLocked"]=false,["rotation"]=0,
        ["resizingConstraint"]=63,["resizingType"]=0,["isFixedToViewport"]=false,["layerListExpandedType"]=0,
        ["booleanOperation"]=-1,["clippingMaskMode"]=0,["hasClippingMask"]=false,["shouldBreakMaskChain"]=false,["exportOptions"]=new{_class="exportOptions",exportFormats=Array.Empty<object>(),includedLayerIds=Array.Empty<string>(),layerOptions=0,sizeDrawingTrimmed=false}};
    private static object Point(string point)=>new {_class="curvePoint",cornerRadius=0,curveFrom=point,curveTo=point,curveMode=1,hasCurveFrom=false,hasCurveTo=false,point};
    private static object Artboard(string source,string name,int offset)
    {
        var svg=XDocument.Load(source).Root!;double w=Num(svg,"width"),h=Num(svg,"height");
        var layers=new List<object>();
        foreach(var el in svg.Descendants().Where(e=>e.Name.LocalName is "rect" or "text" && !e.Ancestors().Any(a=>a.Name.LocalName=="defs")))
        {
            var x=Num(el,"x");var y=Num(el,"y");
            var color=Color((string?)el.Attribute("fill")??"#222222",Num(el,"fill-opacity",1));
            string parent=(string?)el.Ancestors().FirstOrDefault(a=>a.Attribute("id")!=null)?.Attribute("id")??"画布";
            if(el.Name.LocalName=="rect")
            {
                var layer=Layer("rectangle",parent,Frame(x,y,Num(el,"width",w),Num(el,"height",h)));
                layer["isClosed"]=true;layer["fixedRadius"]=Num(el,"rx");layer["pointRadiusBehaviour"]=1;
                layer["points"]=new[]{Point("{0, 0}"),Point("{1, 0}"),Point("{1, 1}"),Point("{0, 1}")};
                layer["style"]=new{_class="style",do_objectID=Id(),fills=new[]{new{_class="fill",isEnabled=true,fillType=0,color}}};
                layers.Add(layer);
            }
            else
            {
                var text=string.Join("\n",el.Elements().Select(e=>e.Value));if(text=="")continue;
                double size=Num(el,"font-size",14);
                string family=(string?)el.Attribute("font-family")??"Segoe UI";
                var font=family.Contains("Icon",StringComparison.OrdinalIgnoreCase)?"SegoeFluentIcons":family.Contains("Symbol")?"SegoeUISymbol":Num(el,"font-weight")>=600?"SegoeUI-Semibold":"SegoeUI";
                var layer=Layer("text",text.Split('\n')[0],Frame(x,y-size,Math.Max(12,Math.Min(w-x,text.Length*size)),size*1.35*(1+text.Count(c=>c=='\n'))));
                var attrs=new { MSAttributedStringFontAttribute=new{_class="fontDescriptor",attributes=new{name=font,size}},MSAttributedStringColorAttribute=color };
                layer["attributedString"]=new{_class="attributedString",@string=text,attributes=new[]{new{_class="stringAttribute",location=0,length=text.Length,attributes=attrs}}};
                layer["textBehaviour"]=0;layer["style"]=new{_class="style",do_objectID=Id(),textStyle=new{_class="textStyle",encodedAttributes=attrs,verticalAlignment=0}};
                layers.Add(layer);
            }
        }
        var board=Layer("artboard",name,Frame(offset,0,w,h));board["layers"]=layers;board["hasBackgroundColor"]=false;
        return board;
    }
    internal static void Write(string folder,string[] styles,string[] screens)
    {
        string path=Path.Combine(folder,"WS-Nexus.sketch");
        using var file=File.Create(path);
        using var zip=new ZipArchive(file,ZipArchiveMode.Create);
        void WriteJson(string entry,object value)
        {using var stream=zip.CreateEntry(entry).Open();JsonSerializer.Serialize(stream,value);}
        var references=new List<object>();var index=new Dictionary<string,object>();
        foreach(string style in styles)
        {
            var page=Layer("page",style,Frame(0,0,0,0));
            var boards=screens.Select((screen,i)=>Artboard(Path.Combine(folder,style+"-"+screen+".svg"),screen,1450*i)).ToArray();
            page["layers"]=boards;var id=(string)page["do_objectID"];WriteJson("pages/"+id+".json",page);
            references.Add(new{_class="MSJSONFileReference",_ref_class="MSImmutablePage",_ref="pages/"+id});
            index[id]=new{name=style,artboards=boards.Cast<Dictionary<string,object>>().ToDictionary(b=>(string)b["do_objectID"],b=>new{name=b["name"]})};
        }
        WriteJson("document.json",new{_class="document",do_objectID=Id(),pages=references,currentPageIndex=0,
            assets=new{_class="assetCollection",colors=Array.Empty<object>(),gradients=Array.Empty<object>(),images=new Dictionary<string,object>()},
            layerStyles=new{_class="sharedStyleContainer",objects=Array.Empty<object>()},layerTextStyles=new{_class="sharedTextStyleContainer",objects=Array.Empty<object>()}});
        WriteJson("meta.json",new{version=136,compatibilityVersion=99,app="com.bohemiancoding.sketch3",appVersion="99",pagesAndArtboards=index,
            created=new{app="WS Nexus",appVersion="1",version=136},saveHistory=Array.Empty<string>()});
        WriteJson("user.json",new Dictionary<string,object>());
        using var preview=zip.CreateEntry("previews/preview.png").Open();using var png=File.OpenRead(Path.Combine(folder,styles[0]+"-chat.png"));png.CopyTo(preview);
    }
}

