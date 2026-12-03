using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
namespace RemoteWorkCheck {
public static class Branding {
    public static byte[] IconBytes() {using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("RemoteWorkCheck.AppIcon.ico"))using(var memory=new MemoryStream()){stream.CopyTo(memory);return memory.ToArray();}}
    public static Icon AppIcon() {using(var stream=new MemoryStream(IconBytes()))using(var icon=new Icon(stream,48,48))return (Icon)icon.Clone();}
    static byte[] LogoBytes() {using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("RemoteWorkCheck.Logo.png"))using(var memory=new MemoryStream()){stream.CopyTo(memory);return memory.ToArray();}}
    public static Image LogoImage() {using(var stream=new MemoryStream(LogoBytes()))using(var image=Image.FromStream(stream))return new Bitmap(image);}
    public static string LogoData() {return "data:image/png;base64,"+Convert.ToBase64String(LogoBytes());}
}
}
