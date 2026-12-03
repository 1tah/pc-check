using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace RemoteWorkCheck {
public class Requirements {
    public int MinCores {get;set;}
    public double MinRamGB {get;set;}
    public double MinFreeGB {get;set;}
    public int MinWindowsBuild {get;set;}
    public int MinWidth {get;set;}
    public int MinHeight {get;set;}
    public double MinDownload {get;set;}
    public double MinUpload {get;set;}
    public double MaxLatency {get;set;}
    public bool RequireWired {get;set;}
    public bool RequireCamera {get;set;}
    public bool RequireHeadset {get;set;}
    static readonly string[] IntegerKeys={"MinCores","MinWindowsBuild","MinWidth","MinHeight"};
    static readonly string[] NumberKeys={"MinRamGB","MinFreeGB","MinDownload","MinUpload","MaxLatency"};
    static readonly string[] BooleanKeys={"RequireWired","RequireCamera","RequireHeadset"};
    public static Requirements FromJson(string json) {
        var serializer=new JavaScriptSerializer();
        var values=serializer.DeserializeObject(json) as Dictionary<string,object>;
        if(values==null)throw new FormatException("Требования должны быть JSON-объектом.");
        var names=IntegerKeys.Concat(NumberKeys).Concat(BooleanKeys).ToArray();
        foreach(string name in names)if(!values.ContainsKey(name))throw new FormatException("В требованиях отсутствует поле "+name+".");
        foreach(string name in values.Keys)if(!names.Contains(name))throw new FormatException("Неизвестное поле требований: "+name+".");
        foreach(string name in IntegerKeys)if(!(values[name] is int))throw new FormatException(name+" должно быть целым числом.");
        foreach(string name in BooleanKeys)if(!(values[name] is bool))throw new FormatException(name+" должно быть true или false.");
        foreach(string name in NumberKeys)if(!(values[name] is int || values[name] is long || values[name] is double || values[name] is decimal))throw new FormatException(name+" должно быть числом.");
        var result=serializer.Deserialize<Requirements>(json);result.Validate();return result;
    }
    public static string EmbeddedJson() {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("RemoteWorkCheck.Requirements.json")) {
            if(stream==null)throw new InvalidOperationException("В EXE отсутствует профиль требований. Необходима пересборка.");
            using(var reader=new StreamReader(stream,Encoding.UTF8,true))return reader.ReadToEnd();
        }
    }
    public static Requirements LoadEmbedded() {return FromJson(EmbeddedJson());}
    public static string ProfileId {
        get {using(var sha=SHA256.Create()){byte[] hash=sha.ComputeHash(Encoding.UTF8.GetBytes(EmbeddedJson()));return BitConverter.ToString(hash).Replace("-","").Substring(0,12).ToLowerInvariant();}}
    }
    public void Validate() {
        if(MinCores<1 || MinCores>1024 || MinRamGB<=0 || MinFreeGB<0 || MinWindowsBuild<10240 || MinWidth<1 || MinHeight<1 || MinDownload<=0 || MinUpload<=0 || MaxLatency<=0 ||
           double.IsNaN(MinRamGB+MinFreeGB+MinDownload+MinUpload+MaxLatency) || double.IsInfinity(MinRamGB+MinFreeGB+MinDownload+MinUpload+MaxLatency))
            throw new FormatException("Некорректные требования: положительные значения, сборка Windows от 10240; свободное место может быть нулём.");
    }
}
}
