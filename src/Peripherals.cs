using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace RemoteWorkCheck {
public class AudioDevice {
    public string Name;
    public int? FormFactor;
    public Guid? Container;
    public bool Virtual { get {string n=(Name??"").ToLowerInvariant();return new[]{"virtual","voicemeeter","cable","stereo mix","стерео микшер","stereomix","what u hear"}.Any(n.Contains);} }
    public string HeadsetIdentity {get {string name=Name??"";int start=name.LastIndexOf('('),end=name.LastIndexOf(')');string identity=start>=0 && end>start?name.Substring(start+1,end-start-1):name;string normalized=identity.Trim().ToLowerInvariant();return normalized.Contains("headset") || normalized.Contains("гарнитур")?normalized:null;}}
}
public class AudioDevices {public List<AudioDevice> Inputs=new List<AudioDevice>(), Outputs=new List<AudioDevice>();}
public class CameraDevice {public string Name;public bool? Hardware;}
public static class Peripherals {
    [StructLayout(LayoutKind.Sequential)] struct Key {public Guid Format;public uint Id;public Key(string guid,uint id){Format=new Guid(guid);Id=id;} }
    // PROPVARIANT reserves 24 bytes on x64, 16 on x86; only a pointer to it is passed.
    [StructLayout(LayoutKind.Explicit,Size=24)] struct Value {
        [FieldOffset(0)]public ushort Type;
        [FieldOffset(8)]public IntPtr Pointer;
        [FieldOffset(8)]public uint Number;
    }
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevices {
        [PreserveSig]int EnumAudioEndpoints(int flow,uint state,out ICollection devices);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICollection {
        [PreserveSig]int GetCount(out uint count);
        [PreserveSig]int Item(uint index,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice {
        [PreserveSig]int Activate(ref Guid iid,uint context,IntPtr activation,out IntPtr result);
        [PreserveSig]int OpenPropertyStore(uint mode,out IProperties properties);
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IProperties {
        [PreserveSig]int GetCount(out uint count);
        [PreserveSig]int GetAt(uint index,out Key key);
        [PreserveSig]int GetValue(ref Key key,out Value value);
    }
    [DllImport("ole32.dll")]static extern int PropVariantClear(ref Value value);
    [DllImport("ole32.dll")]static extern int CoInitializeEx(IntPtr reserved,uint mode);
    [DllImport("ole32.dll")]static extern void CoUninitialize();
    static void Check(int hr) {Marshal.ThrowExceptionForHR(hr);}
    static void Release(object obj) {if(obj!=null && Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);}
    static object Property(IProperties properties,Key key) {
        Value value;int hr=properties.GetValue(ref key,out value);
        try {if(hr<0)return null;if(value.Type==31 && value.Pointer!=IntPtr.Zero)return Marshal.PtrToStringUni(value.Pointer);if(value.Type==19)return value.Number;if(value.Type==72 && value.Pointer!=IntPtr.Zero)return (Guid)Marshal.PtrToStructure(value.Pointer,typeof(Guid));return null;}
        finally {PropVariantClear(ref value);}
    }
    static List<AudioDevice> Endpoints(IDevices enumerator,int flow) {
        ICollection devices=null;var list=new List<AudioDevice>();
        try {Check(enumerator.EnumAudioEndpoints(flow,1,out devices));uint count;Check(devices.GetCount(out count));if(count>1024)throw new Exception("Некорректное количество аудиоустройств.");
            for(uint i=0;i<count;i++) {IDevice device=null;IProperties properties=null;
                try {Check(devices.Item(i,out device));Check(device.OpenPropertyStore(0,out properties));
                    object name=Property(properties,new Key("A45C254E-DF1C-4EFD-8020-67D146A850E0",14));
                    object factor=Property(properties,new Key("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E",0));
                    object container=Property(properties,new Key("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C",2));
                    list.Add(new AudioDevice {Name=name as string??"Аудиоустройство "+(i+1),FormFactor=factor is uint?(int?)(uint)factor:null,Container=container is Guid?(Guid?)container:null});
                }finally {Release(properties);Release(device);}
            }
        }finally {Release(devices);}return list;
    }
    public static AudioDevices ReadAudio() {
        object instance=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        try {var devices=(IDevices)instance;return new AudioDevices {Outputs=Endpoints(devices,0),Inputs=Endpoints(devices,1)};}finally {Release(instance);}
    }
    [DllImport("mfplat.dll",ExactSpelling=true)]static extern int MFStartup(int version,uint flags);
    [DllImport("mfplat.dll",ExactSpelling=true)]static extern int MFShutdown();
    [DllImport("mfplat.dll",ExactSpelling=true)]static extern int MFCreateAttributes(out IntPtr attributes,uint count);
    [DllImport("mf.dll",ExactSpelling=true)]static extern int MFEnumDeviceSources(IntPtr attributes,out IntPtr devices,out uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int SetGuid(IntPtr self,ref Guid key,ref Guid value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int GetText(IntPtr self,ref Guid key,out IntPtr value,out uint length);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int GetNumber(IntPtr self,ref Guid key,out uint value);
    // IMFActivate inherits IMFAttributes. Slots come from the Windows SDK IMFAttributes vtable.
    static T Method<T>(IntPtr obj,int slot) where T:class {return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size),typeof(T));}
    public static List<CameraDevice> ReadCameras() {
        int com=CoInitializeEx(IntPtr.Zero,0);Check(com);bool started=false;IntPtr attributes=IntPtr.Zero,devices=IntPtr.Zero;uint count=0;
        try {
            Check(MFStartup(0x20070,0));started=true;
            Check(MFCreateAttributes(out attributes,1));var sourceKey=new Guid("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3");var videoType=new Guid("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F");
            Check(Method<SetGuid>(attributes,24)(attributes,ref sourceKey,ref videoType));Check(MFEnumDeviceSources(attributes,out devices,out count));
            if(count>1024)throw new Exception("Некорректное количество камер.");
            var list=new List<CameraDevice>();var friendly=new Guid("60D0E559-52F8-4FA2-BBCE-ACDB34A8EC01");var hardware=new Guid("DE7046BA-54D6-4487-A2A4-EC7C0D1BD163");
            for(int i=0;i<count;i++) {IntPtr device=Marshal.ReadIntPtr(devices,i*IntPtr.Size),text=IntPtr.Zero;uint length,hw;
                try {int result=Method<GetText>(device,13)(device,ref friendly,out text,out length);Check(result);string name=Marshal.PtrToStringUni(text)??"Камера";
                    bool? physical=Method<GetNumber>(device,7)(device,ref hardware,out hw)>=0?(bool?)(hw!=0):null;list.Add(new CameraDevice {Name=name,Hardware=physical});
                }finally {if(text!=IntPtr.Zero)Marshal.FreeCoTaskMem(text);}
            }return list;
        }finally {if(devices!=IntPtr.Zero){for(int i=0;i<count && i<1024;i++){IntPtr p=Marshal.ReadIntPtr(devices,i*IntPtr.Size);if(p!=IntPtr.Zero)Marshal.Release(p);}Marshal.FreeCoTaskMem(devices);}if(attributes!=IntPtr.Zero)Marshal.Release(attributes);if(started)MFShutdown();CoUninitialize();}
    }
    static T Timed<T>(Func<T> action) {var task=Task.Run(action);if(!task.Wait(TimeSpan.FromSeconds(9)))throw new TimeoutException("Windows не вернула список устройств за 9 секунд.");return task.GetAwaiter().GetResult();}
    public static Result CameraResult(List<CameraDevice> cameras,bool required) {
        bool physical=cameras.Any(d=>d.Hardware==true && !(d.Name??"").ToLowerInvariant().Contains("виртуаль") && !(d.Name??"").ToLowerInvariant().Contains("virtual"));
        return Result.Make("Камера",cameras.Count==0?State.Fail:physical?State.Pass:State.Unknown,cameras.Count==0?"Не обнаружена":string.Join("; ",cameras.Select(d=>d.Name+(d.Hardware==false?" (программный источник)":""))),"Наличие камеры",cameras.Count==0?"Windows не обнаружила камеру. Подключите устройство и повторите проверку. Состояние драйвера и настройки доступа могут влиять на обнаружение.":physical?"Windows обнаружила аппаратный источник видео. Камера не включалась: изображение, доступ приложений и качество не проверялись.":"Обнаружены источники видео, но физическая камера не подтверждена. Виртуальная камера может не иметь изображения. Камера не включалась.",required);
    }
    public static List<Result> AudioResults(AudioDevices devices,bool requireHeadset) {
        var microphones=devices.Inputs.Where(d=>!d.Virtual && (d.FormFactor==4 || d.FormFactor==5)).ToList();
        var outputs=devices.Outputs.Where(d=>!d.Virtual).ToList();
        var headphones=outputs.Where(d=>d.FormFactor==3 || d.FormFactor==5).ToList();
        string disclaimer="Проверяется наличие активных устройств Windows; отключённые и отсоединённые не учитываются. Запись и воспроизведение не запускались. Доступ приложений, громкость и качество не проверялись.";
        var result=new List<Result> {
            Result.Make("Микрофон",microphones.Count>0?State.Pass:devices.Inputs.Count==0?State.Fail:State.Unknown,devices.Inputs.Count==0?"Не обнаружен":string.Join("; ",devices.Inputs.Select(d=>d.Name)),"Активный микрофон",disclaimer+(microphones.Count==0 && devices.Inputs.Count>0?" Обнаружены входы, но физический микрофон не подтверждён.":"")),
            Result.Make("Вывод звука",outputs.Count>0?State.Pass:devices.Outputs.Count==0?State.Fail:State.Unknown,devices.Outputs.Count==0?"Не обнаружен":string.Join("; ",devices.Outputs.Select(d=>d.Name)),"Активное устройство вывода",disclaimer+" Колонки и HDMI-выход не подтверждают наличие наушников.")
        };
        AudioDevice paired=headphones.FirstOrDefault(o=>o.Container.HasValue && o.Container.Value!=Guid.Empty && microphones.Any(m=>m.Container==o.Container && (o.FormFactor==5 || m.FormFactor==5)));
        bool pairedByName=false;
        if(paired==null){paired=outputs.FirstOrDefault(o=>o.HeadsetIdentity!=null && microphones.Any(m=>m.HeadsetIdentity==o.HeadsetIdentity));pairedByName=paired!=null;}
        State state=paired!=null?State.Pass:devices.Outputs.Count==0 || devices.Inputs.Count==0?State.Fail:State.Unknown;
        string value=paired!=null?paired.Name:headphones.Count>0 && microphones.Count>0?"Наушники и микрофон есть; гарнитура не подтверждена":"Гарнитура не подтверждена";
        string detail=paired!=null?(pairedByName?"Windows показывает вход и выход под одним названием гарнитуры (Headset / Гарнитура). Определение по названию устройства, без физической проверки звука.":"Драйвер сообщает о гарнитуре; вход и выход относятся к одному контейнеру устройства. Это проверка обнаружения, не качества звука."):"Windows не позволила подтвердить гарнитуру как одно устройство. Колонки и отдельный микрофон не считаются гарнитурой. Некоторые USB, Bluetooth и аналоговые гарнитуры драйвер обозначает иначе — неизвестный результат не означает, что гарнитуры нет.";
        result.Add(Result.Make("Гарнитура",state,value,"Наушники с микрофоном",detail+" "+disclaimer,requireHeadset));return result;
    }
    public static List<Result> CheckDevices(Requirements q) {
        var results=new List<Result>();
        try {results.Add(CameraResult(Timed(ReadCameras),q.RequireCamera));}catch(Exception e){results.Add(Result.Make("Камера",State.Unknown,"Нет данных","Наличие камеры","Не удалось получить список камер: "+e.GetBaseException().Message,q.RequireCamera));}
        try {results.AddRange(AudioResults(Timed(ReadAudio),q.RequireHeadset));}catch(Exception e){foreach(string name in new[]{"Микрофон","Вывод звука","Гарнитура"})results.Add(Result.Make(name,State.Unknown,"Нет данных","Наличие устройства","Не удалось получить список аудиоустройств: "+e.GetBaseException().Message,name!="Гарнитура" || q.RequireHeadset));}
        return results;
    }
}
}
