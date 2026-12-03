using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Web.Script.Serialization;

namespace RemoteWorkCheck {
public class SpeedMeasurement {
    public double? Download,Upload,Latency;
    public string DownloadError,UploadError,LatencyError;
    public string Server="Яндекс CDN";
    public DateTime At;
}
// Original C# transport using the probe configuration identified by the user-supplied CLI.
// Does not redistribute the Python source. Yandex probe API is not a guaranteed public API.
public static class NativeSpeed {
    public const int LimitSeconds=30;
    public const long DirectionByteLimit=64L*1024*1024;
    public const string ConfigUrl="https://yandex.ru/internet/api/v0/get-probes";
    public class Endpoint {public string Host;public string Ping,Download,Upload;}
    static HttpWebRequest Request(string url,string method) {
        ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault;
        var uri=new Uri(url+(url.Contains("?")?"&":"?")+"rid="+Guid.NewGuid().ToString("N"));
        var request=(HttpWebRequest)WebRequest.Create(uri);
        request.Method=method;request.AllowAutoRedirect=false;request.AutomaticDecompression=DecompressionMethods.None;
        request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        request.Headers[HttpRequestHeader.AcceptEncoding]="identity";
        request.Referer="https://yandex.ru/internet/";request.Headers["Origin"]="https://yandex.ru";
        request.UserAgent="PC-Check/1.2";request.KeepAlive=true;request.Timeout=4000;request.ReadWriteTimeout=4000;
        request.ServicePoint.ConnectionLimit=6;request.ServicePoint.Expect100Continue=false;request.AllowWriteStreamBuffering=false;
        return request;
    }
    static void CheckResponse(HttpWebResponse response,bool download) {
        if(response.StatusCode!=HttpStatusCode.OK)throw new IOException("Сервер ответил HTTP "+(int)response.StatusCode+".");
        if(download && (response.ContentType??"").IndexOf("application/octet-stream",StringComparison.OrdinalIgnoreCase)<0)throw new IOException("Сервер вернул страницу вместо тестовых данных.");
    }
    static async Task<double> Probe(string url,CancellationToken outer) {
        using(var cts=CancellationTokenSource.CreateLinkedTokenSource(outer)) {
            cts.CancelAfter(2000);var request=Request(url,"GET");var watch=Stopwatch.StartNew();
            using(cts.Token.Register(()=>request.Abort()))using(var response=(HttpWebResponse)await request.GetResponseAsync()) {
                CheckResponse(response,false);watch.Stop();return watch.Elapsed.TotalMilliseconds;
            }
        }
    }
    public static bool SafeProbe(string url) {
        Uri uri;return Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Host.EndsWith(".cdn.yandex.net",StringComparison.OrdinalIgnoreCase);
    }
    static List<Dictionary<string,object>> Entries(Dictionary<string,object> root,string name) {
        var list=new List<Dictionary<string,object>>();object section,probes;
        if(!root.TryGetValue(name,out section) || !(section is Dictionary<string,object>) || !((Dictionary<string,object>)section).TryGetValue("probes",out probes))return list;
        var array=probes as System.Collections.IEnumerable;if(array!=null)foreach(var entry in array)if(entry is Dictionary<string,object>)list.Add((Dictionary<string,object>)entry);return list;
    }
    static string Url(Dictionary<string,object> item) {object value;return item.TryGetValue("url",out value)?Convert.ToString(value):"";}
    public static List<Endpoint> ParseConfig(string json) {
        var root=new JavaScriptSerializer {MaxJsonLength=1048576}.Deserialize<Dictionary<string,object>>(json);
        var downloads=Entries(root,"download");var uploads=Entries(root,"upload");var output=new List<Endpoint>();
        foreach(var entry in Entries(root,"latency")) {
            string ping=Url(entry);if(!SafeProbe(ping))continue;string host=new Uri(ping).Host;
            string down=downloads.Select(Url).FirstOrDefault(u=>SafeProbe(u) && new Uri(u).Host==host && new Uri(u).AbsolutePath.EndsWith("/50mb",StringComparison.OrdinalIgnoreCase));
            string up=uploads.Where(u=>!u.ContainsKey("timeout")).Select(Url).FirstOrDefault(u=>SafeProbe(u) && new Uri(u).Host==host);
            if(down!=null && up!=null && !output.Any(e=>e.Host==host))output.Add(new Endpoint {Host=host,Ping=ping,Download=down,Upload=up});
            if(output.Count==3)break;
        }
        if(output.Count==0)throw new IOException("Яндекс не вернул подходящие HTTPS-узлы измерения. Возможно, изменился формат API.");return output;
    }
    static async Task<List<Endpoint>> LoadConfig(CancellationToken outer) {
        using(var cts=CancellationTokenSource.CreateLinkedTokenSource(outer)) {
            cts.CancelAfter(4000);var request=Request(ConfigUrl,"GET");
            using(cts.Token.Register(()=>request.Abort()))using(var response=(HttpWebResponse)await request.GetResponseAsync()) {
                CheckResponse(response,false);using(var stream=response.GetResponseStream())using(var memory=new MemoryStream()) {
                    byte[] buffer=new byte[8192];int count;while((count=await stream.ReadAsync(buffer,0,buffer.Length,cts.Token))>0){memory.Write(buffer,0,count);if(memory.Length>1048576)throw new IOException("Слишком большой ответ конфигурации Яндекса.");}
                    return ParseConfig(Encoding.UTF8.GetString(memory.ToArray()));
                }
            }
        }
    }
    public static double Median(IEnumerable<double> values) {
        var sorted=values.OrderBy(v=>v).ToArray();if(sorted.Length==0)throw new ArgumentException("Нет измерений задержки.");
        return sorted.Length%2==1?sorted[sorted.Length/2]:(sorted[sorted.Length/2-1]+sorted[sorted.Length/2])/2;
    }
    public static double Rate(long bytes,double seconds) {
        if(bytes<0 || seconds<=0 || double.IsNaN(seconds) || double.IsInfinity(seconds))throw new ArgumentException("Некорректный объём или длительность замера.");
        return bytes*8.0/seconds/1000000.0;
    }
    sealed class Phase {
        public long Bytes,Reserved;public int Completed;
        public readonly Stopwatch Clock=Stopwatch.StartNew();
        public readonly object Lock=new object();public string Error;
        public long Reserve(int maximum) {
            lock(Lock){long size=Math.Min(maximum,DirectionByteLimit-Reserved);if(size<=0)return 0;Reserved+=size;return size;}
        }
        public void Failed(Exception ex) {lock(Lock){if(Error==null)Error=ex.GetBaseException().Message;}}
    }
    static async Task DownloadWorker(Phase phase,string url,CancellationToken token) {
        byte[] buffer=new byte[65536];
        while(!token.IsCancellationRequested) {
            long reservation=phase.Reserve(4*1024*1024);if(reservation==0)return;
            var request=Request(url,"GET");bool quotaRead=false;
            try {using(token.Register(()=>request.Abort()))using(var response=(HttpWebResponse)await request.GetResponseAsync()) {
                CheckResponse(response,true);long received=0;
                var stream=response.GetResponseStream();try {
                    int count;
                    while((count=await stream.ReadAsync(buffer,0,(int)Math.Min(buffer.Length,reservation-received),token))>0) {
                        token.ThrowIfCancellationRequested();received+=count;Interlocked.Add(ref phase.Bytes,count);if(received>=reservation)break;
                    }
                    quotaRead=received==reservation;
                }finally {request.Abort();stream.Dispose();}
                if(!quotaRead)throw new IOException("Сервер вернул неполный тестовый блок.");
                Interlocked.Increment(ref phase.Completed);
            }}catch(Exception ex) {if(quotaRead)continue;if(!token.IsCancellationRequested)phase.Failed(ex);return;}
        }
    }
    static async Task UploadWorker(Phase phase,byte[] payload,string url,CancellationToken token) {
        int size=32768;
        const string boundary="PCCheckSyntheticPayload";
        byte[] prefix=Encoding.ASCII.GetBytes("--"+boundary+"\r\nContent-Disposition: form-data; name=\"data\"; filename=\"blob\"\r\nContent-Type: application/octet-stream\r\n\r\n");
        byte[] suffix=Encoding.ASCII.GetBytes("\r\n--"+boundary+"--\r\n");
        while(!token.IsCancellationRequested) {
            int amount=(int)phase.Reserve(size);if(amount==0)return;
            var request=Request(url,"POST");request.ContentType="multipart/form-data; boundary="+boundary;request.ContentLength=prefix.Length+amount+suffix.Length;
            var watch=Stopwatch.StartNew();
            try {using(token.Register(()=>request.Abort())) {
                using(var stream=await request.GetRequestStreamAsync()) {
                    await stream.WriteAsync(prefix,0,prefix.Length,token);
                    int offset=0;
                    while(offset<amount){token.ThrowIfCancellationRequested();int count=Math.Min(65536,amount-offset);await stream.WriteAsync(payload,offset,count,token);offset+=count;}
                    await stream.WriteAsync(suffix,0,suffix.Length,token);
                }
                using(var response=(HttpWebResponse)await request.GetResponseAsync()) {CheckResponse(response,false);}
                // Count only bodies for which the receiver completed a successful HTTP response.
                Interlocked.Add(ref phase.Bytes,amount);Interlocked.Increment(ref phase.Completed);
                if(watch.Elapsed.TotalSeconds<0.25)size=Math.Min(payload.Length,size*4);
                else if(watch.Elapsed.TotalSeconds<0.75)size=Math.Min(payload.Length,size*2);
            }}catch(Exception ex) {if(!token.IsCancellationRequested)phase.Failed(ex);return;}
        }
    }
    static async Task<double> Transfer(bool upload,Endpoint endpoint,CancellationToken outer) {
        using(var cts=CancellationTokenSource.CreateLinkedTokenSource(outer)) {
            cts.CancelAfter(6000);var phase=new Phase();byte[] payload=null;
            if(upload){payload=new byte[4*1024*1024];using(var random=RandomNumberGenerator.Create())random.GetBytes(payload);}
            var workers=new List<Task>();for(int i=0;i<3;i++)workers.Add(upload?UploadWorker(phase,payload,endpoint.Upload,cts.Token):DownloadWorker(phase,endpoint.Download,cts.Token));
            await Task.WhenAll(workers);phase.Clock.Stop();outer.ThrowIfCancellationRequested();
            if(phase.Error!=null)throw new IOException("Измерение прервано: "+phase.Error);
            if(phase.Bytes<16384 || phase.Clock.Elapsed.TotalSeconds<0.25)throw new IOException("Недостаточно данных для достоверной оценки скорости.");
            return Rate(phase.Bytes,phase.Clock.Elapsed.TotalSeconds);
        }
    }
    static async Task Core(SpeedMeasurement measurement,Action<string> progress,CancellationToken token) {
        token.ThrowIfCancellationRequested();progress("Получаем измерительные узлы Яндекс CDN…");Endpoint selected=null;
        try {
            var endpoints=await LoadConfig(token);
            var probes=endpoints.Select(async e=>{try {return new {Endpoint=e,Time=await Probe(e.Ping,token)};}catch{return new {Endpoint=e,Time=double.PositiveInfinity};}});
            var checks=await Task.WhenAll(probes);selected=checks.OrderBy(c=>c.Time).Where(c=>!double.IsInfinity(c.Time)).Select(c=>c.Endpoint).FirstOrDefault();
            if(selected==null)throw new IOException("Ни один измерительный узел Яндекса не ответил вовремя.");
            lock(measurement)measurement.Server="Яндекс CDN · "+selected.Host;
            var samples=new List<double>();for(int i=0;i<4;i++){token.ThrowIfCancellationRequested();samples.Add(await Probe(selected.Ping,token));}
            lock(measurement)measurement.Latency=Median(samples);
        }catch(Exception ex){token.ThrowIfCancellationRequested();lock(measurement){measurement.LatencyError=ex.GetBaseException().Message;measurement.DownloadError=measurement.UploadError="Тестовый сервер недоступен. "+measurement.LatencyError;}return;}
        token.ThrowIfCancellationRequested();progress("Измеряем входящую скорость · до 6 секунд…");
        try {double value=await Transfer(false,selected,token);lock(measurement)measurement.Download=value;}catch(Exception ex){token.ThrowIfCancellationRequested();lock(measurement)measurement.DownloadError=ex.GetBaseException().Message;}
        token.ThrowIfCancellationRequested();progress("Измеряем исходящую скорость · до 6 секунд…");
        try {double value=await Transfer(true,selected,token);lock(measurement)measurement.Upload=value;}catch(Exception ex){token.ThrowIfCancellationRequested();lock(measurement)measurement.UploadError=ex.GetBaseException().Message;}
    }
    static void ObserveFailure(Task task) {task.ContinueWith(finished=>{var observed=finished.Exception;},TaskContinuationOptions.OnlyOnFaulted);}
    public static async Task<string> WaitBounded(Task core,CancellationTokenSource cts,CancellationToken cancel,int limitMilliseconds) {
        if(limitMilliseconds<1)throw new ArgumentException("Лимит должен быть положительным.");
        var deadline=Task.Delay(limitMilliseconds);
        var cancelled=new TaskCompletionSource<bool>();using(cancel.Register(()=>cancelled.TrySetResult(true))) {
            var finished=await Task.WhenAny(core,deadline,cancelled.Task);
            if(finished!=core){cts.Cancel();ObserveFailure(core);return cancel.IsCancellationRequested?"Замер отменён.":"Достигнут лимит замера: "+(limitMilliseconds/1000.0).ToString("0.##")+" секунд. Повторите проверку позже.";}
            try {await core;return null;}catch(Exception ex){return cancel.IsCancellationRequested?"Замер отменён.":cts.IsCancellationRequested?"Достигнут лимит замера: "+(limitMilliseconds/1000.0).ToString("0.##")+" секунд.":ex.GetBaseException().Message;}
        }
    }
    public static async Task<SpeedMeasurement> Run(Action<string> progress,CancellationToken cancel,int limitMilliseconds=LimitSeconds*1000) {
        var result=new SpeedMeasurement();
        using(var cts=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
            cts.CancelAfter(limitMilliseconds);
            var core=Task.Run(()=>Core(result,message=>{if(!cts.IsCancellationRequested)progress(message);},cts.Token),cts.Token);
            string reason=await WaitBounded(core,cts,cancel,limitMilliseconds);
            lock(result) {
                if(reason!=null){if(!result.Download.HasValue)result.DownloadError=reason;if(!result.Upload.HasValue)result.UploadError=reason;if(!result.Latency.HasValue)result.LatencyError=reason;}
                // Return a detached snapshot: a late DNS/transport completion cannot change the displayed result.
                return new SpeedMeasurement {Download=result.Download,Upload=result.Upload,Latency=result.Latency,DownloadError=result.DownloadError,UploadError=result.UploadError,LatencyError=result.LatencyError,Server=result.Server,At=DateTime.Now};
            }
        }
    }
}
}
