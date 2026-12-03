using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RemoteWorkCheck {
public enum State { Pass, Fail, Unknown, Advice }
public class Result {
    public string Name { get; set; }
    public State State { get; set; }
    public string Value { get; set; }
    public string Rule { get; set; }
    public string Detail { get; set; }
    public bool Required { get; set; }
    public static Result Make(string name, State state, string value, string rule, string detail, bool required=true) {
        return new Result { Name=name, State=state, Value=value, Rule=rule, Detail=detail, Required=required };
    }
    public string Label { get { return State==State.Pass ? "Подходит" : State==State.Fail ? "Не подходит" : State==State.Advice ? "Рекомендация" : "Не проверено"; } }
}
public static class Engine {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    public struct VersionInfo {
        public int Size, Major, Minor, Build, Platform;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string ServicePack;
        public ushort ServicePackMajor, ServicePackMinor, SuiteMask;
        public byte ProductType, Reserved;
    }
    [StructLayout(LayoutKind.Sequential)] public struct MemoryInfo {
        public uint Size, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool GlobalMemoryStatusEx(ref MemoryInfo memory);
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);
    [DllImport("ntdll.dll", CharSet=CharSet.Unicode)] static extern int RtlGetVersion(ref VersionInfo version);
    [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint address, out uint index);
    public static string Overall(List<Result> results) {
        if (results.Any(r=>r.Required && r.State==State.Fail)) return "Не подходит по выбранным требованиям";
        if (results.Count==0 || results.Any(r=>r.Required && r.State==State.Unknown)) return "Проверка не завершена — нужны данные";
        return "Подходит по проверенным требованиям";
    }
    static Result Guard(string name, Func<Result> action) {
        try {
            var task=Task.Run(action);
            if(!task.Wait(TimeSpan.FromSeconds(9))) return Result.Make(name,State.Unknown,"Нет ответа","","Получение данных заняло больше 9 секунд. Повторите проверку.");
            return task.GetAwaiter().GetResult();
        } catch(Exception e) {
            var baseError=e.GetBaseException();
            return Result.Make(name,State.Unknown,"Нет данных","","Не удалось прочитать данные: "+baseError.Message);
        }
    }
    static int PhysicalCores() {
        uint length=0; GetLogicalProcessorInformationEx(0,IntPtr.Zero,ref length);
        if(length==0 || length>16777216)throw new Exception("Не удалось определить топологию процессора.");
        IntPtr buffer=Marshal.AllocHGlobal((int)length);
        try {if(!GetLogicalProcessorInformationEx(0,buffer,ref length))throw new Exception("Не удалось прочитать топологию процессора.");
            int offset=0,cores=0;
            while(offset+8<=length) {int relation=Marshal.ReadInt32(buffer,offset),size=Marshal.ReadInt32(buffer,offset+4);if(size<8 || offset+size>length)throw new Exception("Некорректная топология процессора.");if(relation==0)cores++;offset+=size;}
            if(cores==0)throw new Exception("Физические ядра не определены.");return cores;
        } finally {Marshal.FreeHGlobal(buffer);}
    }
    public static List<Result> Hardware(Requirements q, Size display, Action<Result> add) {
        var results=new List<Result>();
        Action<Result> emit=r=>{results.Add(r); if(add!=null) add(r);};
        emit(Guard("Процессор",()=> {
            int cores=PhysicalCores();string model="Модель не определена";
            try {using(var key=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))if(key!=null)model=Convert.ToString(key.GetValue("ProcessorNameString",model)).Trim();}catch { }
            return Result.Make("Процессор",cores>=q.MinCores?State.Pass:State.Fail,model+"; ядер: "+cores,"От "+q.MinCores+" физических ядер","Оценивается число активных физических ядер средствами Windows. Это не тест производительности и не проверка совместимости с конкретной рабочей программой.");
        }));
        emit(Guard("Оперативная память",()=> {
            var memory=new MemoryInfo();memory.Size=(uint)Marshal.SizeOf(memory);
            if(!GlobalMemoryStatusEx(ref memory))throw new Exception("Объём памяти не определён.");
            double gb=memory.TotalPhysical/1073741824.0;
            if(gb<=0) throw new Exception("Некорректный объём памяти.");
            return Result.Make("Оперативная память",gb+0.125>=q.MinRamGB?State.Pass:State.Fail,gb.ToString("0.0")+" ГБ","От "+q.MinRamGB+" ГБ","Объём, доступный Windows; допуск 128 МБ на резервирование оборудования. Свободная память под нагрузкой не проверяется.");
        }));
        emit(Guard("Системный диск",()=> {
            string root=Path.GetPathRoot(Environment.SystemDirectory);
            var drive=new DriveInfo(root);
            double gb=drive.AvailableFreeSpace/1073741824.0;
            return Result.Make("Системный диск",gb>=q.MinFreeGB?State.Pass:State.Fail,root+" — свободно "+gb.ToString("0.0")+" ГБ","От "+q.MinFreeGB+" ГБ свободно","Проверяется свободное место на разделе Windows. Скорость и исправность диска не тестируются.");
        }));
        emit(Guard("Windows",()=> {
            var v=new VersionInfo(); v.Size=Marshal.SizeOf(v);
            if(RtlGetVersion(ref v)!=0) throw new Exception("Не удалось определить сборку Windows.");
            bool desktop=v.ProductType==1 && v.Major==10;
            string name=desktop?(v.Build>=22000?"Windows 11":"Windows 10"):"Windows NT "+v.Major+"."+v.Minor+" (тип "+v.ProductType+")";
            return Result.Make("Windows",desktop && v.Build>=q.MinWindowsBuild?State.Pass:State.Fail,name+"; сборка "+v.Build+"; "+(Environment.Is64BitOperatingSystem?"64":"32")+" бит","Windows 10/11; сборка от "+q.MinWindowsBuild,"Техническое соответствие версии. Обновления безопасности, срок поддержки редакции и активация не проверяются.");
        }));
        emit(Result.Make("Основной экран",display.Width<=0 || display.Height<=0?State.Unknown:display.Width>=q.MinWidth && display.Height>=q.MinHeight?State.Pass:State.Fail,display.Width+" × "+display.Height,"От "+q.MinWidth+" × "+q.MinHeight+" пикселей","Текущее разрешение основного экрана. В сеансе RDP может отличаться от физического монитора."));
        Result network=Guard("Подключение",()=> {
            uint route;
            if(GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(),0),out route)!=0) throw new Exception("Нет маршрута IPv4; подключение не определено.");
            NetworkInterface selected=null;
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                try { var ip=nic.GetIPProperties().GetIPv4Properties(); if(ip!=null && ip.Index==route) {selected=nic;break;} } catch(NetworkInformationException) { }
            }
            if(selected==null || selected.OperationalStatus!=OperationalStatus.Up) throw new Exception("Активный адаптер не определён.");
            bool wired=selected.NetworkInterfaceType==NetworkInterfaceType.Ethernet || selected.NetworkInterfaceType==NetworkInterfaceType.GigabitEthernet || selected.NetworkInterfaceType==NetworkInterfaceType.FastEthernetFx || selected.NetworkInterfaceType==NetworkInterfaceType.FastEthernetT;
            bool wifi=selected.NetworkInterfaceType==NetworkInterfaceType.Wireless80211;
            string type=wired?"Ethernet":wifi?"Wi-Fi":selected.NetworkInterfaceType.ToString();
            bool virtualNic=selected.Description.IndexOf("virtual",StringComparison.OrdinalIgnoreCase)>=0 || selected.Description.IndexOf("VPN",StringComparison.OrdinalIgnoreCase)>=0 || selected.Description.IndexOf("TAP",StringComparison.OrdinalIgnoreCase)>=0 || selected.Description.IndexOf("TUN",StringComparison.OrdinalIgnoreCase)>=0;
            State status=virtualNic || (!wired && !wifi)?State.Unknown:wired?State.Pass:q.RequireWired?State.Fail:State.Advice;
            return Result.Make("Подключение",status,type+" — "+selected.Name,q.RequireWired?"Обязателен Ethernet":"Кабель рекомендуется",virtualNic?"Обнаружен виртуальный адаптер: физическое подключение за ним не определено.":"Адаптер выбран по маршруту IPv4 к 1.1.1.1; запросы на этот адрес не отправляются. VPN и виртуальные адаптеры могут скрывать физическое подключение.",q.RequireWired);
        });
        network.Required=q.RequireWired; emit(network);
        foreach(var result in Peripherals.CheckDevices(q))emit(result);
        return results;
    }
    public static List<Result> Internet(Requirements q, double? down, double? up, double? latency, bool automatic=false) {
        var rows=new List<Result> {
            Speed("Входящая скорость",down,q.MinDownload,false,"Мбит/с"),
            Speed("Исходящая скорость",up,q.MinUpload,false,"Мбит/с"),
            Speed("Задержка",latency,q.MaxLatency,true,"мс")
        };
        if(automatic)foreach(var row in rows)row.Detail="Результат считан автоматически прямым модулем измерения до Яндекс CDN, без браузера. Оценка скорости может отличаться от сайта Яндекса: используются ограниченные время и объём данных.";
        return rows;
    }
    public static List<Result> Internet(Requirements q,SpeedMeasurement measurement) {
        var rows=Internet(q,measurement.Download,measurement.Upload,measurement.Latency,true);
        var errors=new[]{measurement.DownloadError,measurement.UploadError,measurement.LatencyError};
        for(int i=0;i<rows.Count;i++){
            rows[i].Detail="Сервер: "+measurement.Server+". "+rows[i].Detail;
            if(rows[i].State==State.Unknown)rows[i].Detail="Не удалось измерить: "+(errors[i]??"недостаточно данных")+" Сервер: "+measurement.Server+". Это не означает, что интернет не подходит.";
        }
        rows[2].Detail+=" Задержка — медиана времени HTTP-ответов после прогрева соединения, не ICMP ping. Потери пакетов не измеряются.";
        return rows;
    }
    static Result Speed(string name,double? value,double threshold,bool maximum,string units) {
        bool valid=value.HasValue && !double.IsNaN(value.Value) && !double.IsInfinity(value.Value) && value.Value>=0;
        return Result.Make(name,!valid?State.Unknown:(maximum?value<=threshold:value>=threshold)?State.Pass:State.Fail,valid?value.Value.ToString("0.##")+" "+units:"Нет результата",(maximum?"Не более ":"От ")+threshold+" "+units,"Результат автоматического замера Яндекс Интернетометра отсутствует. Повторите проверку при доступном интернете.");
    }
}
public class MainForm : Form {
    Requirements requirements=Requirements.LoadEmbedded();
    readonly ResultsGrid table=new ResultsGrid();

    readonly Label progressLabel=new Label();
    readonly Label timingLabel=new Label();
    readonly Stopwatch checkWatch=new Stopwatch();
    readonly System.Windows.Forms.Timer clockTimer=new System.Windows.Forms.Timer {Interval=500};
    DateTime? snapshotAt;
    readonly UiButton start=new UiButton(), save=new UiButton();

    readonly ProgressBar progress=new ProgressBar();
    readonly UiButton cancelButton=new UiButton();

    List<Result> results=new List<Result>();
    DateTime? checkedAt;
    DateTime? internetEnteredAt;
    bool running;
    CancellationTokenSource networkCancel;
    readonly System.Windows.Forms.Timer rowLayoutTimer=new System.Windows.Forms.Timer {Interval=150};
    bool resizingWindow;
    public MainForm() {
        DoubleBuffered=true;
        Text="Диагностика ПК";Icon=Branding.AppIcon();Font=new Font("Segoe UI",10);BackColor=UiTheme.Canvas;ForeColor=UiTheme.Ink;
        var area=Screen.PrimaryScreen.WorkingArea;Size=new Size(Math.Min(1200,area.Width-40),Math.Min(960,area.Height-40));MinimumSize=new Size(900,680);StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(24),Margin=new Padding(0)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,80));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,76));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,112));Controls.Add(layout);
        var header=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,16)};
        header.RowStyles.Add(new RowStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,68));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.Controls.Add(new PictureBox {Image=Branding.LogoImage(),SizeMode=PictureBoxSizeMode.Zoom,Dock=DockStyle.Fill,Margin=new Padding(0,8,20,8)},0,0);
        var heading=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(0)};heading.RowStyles.Add(new RowStyle(SizeType.Absolute,38));heading.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        heading.Controls.Add(new Label {Text="Диагностика ПК",Font=new Font("Segoe UI",22,FontStyle.Bold),Dock=DockStyle.Fill,Margin=new Padding(0)},0,0);
        heading.Controls.Add(new Label {Text="Проверка готовности к удалённой работе",ForeColor=UiTheme.Muted,Dock=DockStyle.Fill,Margin=new Padding(0)},0,1);header.Controls.Add(heading,1,0);layout.Controls.Add(header,0,0);
        var info=new UiCard {Dock=DockStyle.Fill,Margin=new Padding(0,0,0,16),Padding=new Padding(16,10,16,10)};
        info.Controls.Add(new Label {Dock=DockStyle.Fill,Margin=new Padding(0),ForeColor=UiTheme.Muted,Text="Проверим компьютер, устройства и интернет. Сетевой замер — до 30 секунд.\nПеред запуском остановите загрузки и видеозвонки."});layout.Controls.Add(info,0,1);
        var tableCard=new UiCard {Dock=DockStyle.Fill,Margin=new Padding(0,0,0,12),Padding=new Padding(14)};
        var tableLayout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(0)};tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));tableLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var caption=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};caption.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,45));caption.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,55));
        caption.Controls.Add(new Label {Text="Результаты проверки",Font=new Font("Segoe UI",12,FontStyle.Bold),Dock=DockStyle.Fill,Margin=new Padding(0),TextAlign=ContentAlignment.TopLeft},0,0);
        caption.Controls.Add(new Label {Text="Нажмите на строку, чтобы открыть пояснение",Font=new Font("Segoe UI",9),ForeColor=UiTheme.Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.TopRight,Margin=new Padding(0)},1,0);tableLayout.Controls.Add(caption,0,0);
        table.Dock=DockStyle.Fill;table.Margin=new Padding(0);table.AllowUserToAddRows=false;table.AllowUserToDeleteRows=false;table.AllowUserToResizeRows=false;table.RowHeadersVisible=false;table.BackgroundColor=Color.White;table.BorderStyle=BorderStyle.None;
        table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;table.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;table.DefaultCellStyle.WrapMode=DataGridViewTriState.True;table.DefaultCellStyle.Padding=new Padding(12,6,12,6);table.DefaultCellStyle.ForeColor=UiTheme.Ink;table.DefaultCellStyle.BackColor=Color.White;
        table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(249,251,254);table.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;table.GridColor=Color.FromArgb(237,241,247);table.RowTemplate.MinimumHeight=34;
        table.Columns.Add("name","Проверка");table.Columns.Add("status","Результат");table.Columns.Add("value","Обнаружено");table.Columns.Add("rule","Требование");
        var weights=new[]{19,17,37,27};var widths=new[]{125,130,180,150};for(int i=0;i<4;i++){table.Columns[i].FillWeight=weights[i];table.Columns[i].MinimumWidth=widths[i];table.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;}
        table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        // Measuring wrapped text in every row on every resize pixel stalls dragging.
        // Keep row heights during the drag, then fit them once at the final width.
        rowLayoutTimer.Tick+=(s,e)=>FitResultRows();
        table.SizeChanged+=(s,e)=>{rowLayoutTimer.Stop();if(!resizingWindow)rowLayoutTimer.Start();};
        table.EnableHeadersVisualStyles=false;table.ColumnHeadersHeight=42;table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;table.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;table.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(237,242,249);table.ColumnHeadersDefaultCellStyle.ForeColor=UiTheme.Ink;table.ColumnHeadersDefaultCellStyle.Font=new Font("Segoe UI",9,FontStyle.Bold);table.ColumnHeadersDefaultCellStyle.Padding=new Padding(12,4,12,4);
        table.RowInvoked+=(s,e)=>ShowResultDetails(e.RowIndex);table.CellPainting+=PaintStatus;
        tableLayout.Controls.Add(table,0,1);tableCard.Controls.Add(tableLayout);layout.Controls.Add(tableCard,0,2);
        var bottom=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,388));bottom.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.Controls.Add(bottom,0,3);
        var footer=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(0),Padding=new Padding(0,4,0,8)};footer.RowStyles.Add(new RowStyle(SizeType.Absolute,58));footer.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        timingLabel.Dock=DockStyle.Fill;timingLabel.ForeColor=UiTheme.Muted;timingLabel.Margin=new Padding(0);timingLabel.Font=new Font("Segoe UI",9);timingLabel.Text="Профиль требований: "+Requirements.ProfileId+"\nВремя проверки появится после запуска.";footer.Controls.Add(timingLabel,0,0);
        progressLabel.Dock=DockStyle.Fill;progressLabel.ForeColor=UiTheme.Muted;progressLabel.Margin=new Padding(0);progressLabel.Font=new Font("Segoe UI",9);progressLabel.Text="Готово к проверке.";footer.Controls.Add(progressLabel,0,1);bottom.Controls.Add(footer,0,0);
        clockTimer.Tick+=(s,e)=>UpdateTiming();
        var actionArea=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(16,6,0,0)};actionArea.RowStyles.Add(new RowStyle(SizeType.Absolute,52));actionArea.RowStyles.Add(new RowStyle(SizeType.Percent,100));bottom.Controls.Add(actionArea,1,0);
        var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0)};
        var networkActions=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0)};
        foreach(var button in new[]{start,save,cancelButton}){button.AutoSize=false;button.Size=new Size(180,44);button.Font=new Font("Segoe UI",10,FontStyle.Bold);button.Margin=new Padding(0,0,12,0);}
        save.Margin=new Padding(0);
        start.Text="Проверить ПК";start.Click+=async(s,e)=>await RunCheck();save.Text="Сохранить отчёт";save.Enabled=false;save.Click+=(s,e)=>SaveReport();
        cancelButton.Text="Отменить замер";cancelButton.Enabled=false;cancelButton.Visible=false;cancelButton.Click+=(s,e)=>{if(networkCancel!=null)networkCancel.Cancel();};progress.Width=150;progress.Height=18;progress.Margin=new Padding(8,13,0,0);progress.Visible=false;
        actions.Controls.Add(start);actions.Controls.Add(save);networkActions.Controls.Add(cancelButton);networkActions.Controls.Add(progress);actionArea.Controls.Add(actions,0,0);actionArea.Controls.Add(networkActions,0,1);
        FormClosed+=(s,e)=>{clockTimer.Dispose();rowLayoutTimer.Dispose();};FormClosing+=(s,e)=>{if(running){e.Cancel=true;if(networkCancel!=null)networkCancel.Cancel();progressLabel.Text="Завершаем проверку. После остановки окно можно закрыть.";}};
    }
    protected override void OnResizeBegin(EventArgs e){resizingWindow=true;rowLayoutTimer.Stop();base.OnResizeBegin(e);}
    protected override void OnResizeEnd(EventArgs e){base.OnResizeEnd(e);resizingWindow=false;FitResultRows();}
    void FitResultRows(){rowLayoutTimer.Stop();if(!resizingWindow && table.Rows.Count>0)table.FitRows();}
    void ShowResultDetails(int index){if(index>=0 && index<results.Count)using(var dialog=new ResultDetailsForm(results[index]))dialog.ShowDialog(this);}
    void PaintStatus(object sender,DataGridViewCellPaintingEventArgs e){
        if(e.RowIndex==-1 && e.ColumnIndex>=0){e.Paint(e.ClipBounds,DataGridViewPaintParts.All);using(var pen=new Pen(UiTheme.Border))e.Graphics.DrawLine(pen,e.CellBounds.Left,e.CellBounds.Bottom-1,e.CellBounds.Right,e.CellBounds.Bottom-1);e.Handled=true;return;}
        if(e.RowIndex<0 || e.RowIndex>=results.Count || e.ColumnIndex!=1)return;
        e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.Border);var result=results[e.RowIndex];
        using(var font=new Font("Segoe UI",9,FontStyle.Bold)){
            int width=Math.Min(e.CellBounds.Width-16,TextRenderer.MeasureText(result.Label,font).Width+14);var rect=new Rectangle(e.CellBounds.X+8,e.CellBounds.Y+(e.CellBounds.Height-26)/2,width,26);
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var path=UiTheme.Rounded(rect,6))using(var brush=new SolidBrush(UiTheme.StateBackground(result.State)))e.Graphics.FillPath(brush,path);
            TextRenderer.DrawText(e.Graphics,result.Label,font,rect,UiTheme.StateColor(result.State),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }e.Handled=true;
    }
    void Add(Result result) {
        results.Add(result); int index=table.Rows.Add(result.Name,result.Label,result.Value,result.Rule);
        var row=table.Rows[index]; row.Cells[1].Style.ForeColor=result.State==State.Pass?Color.FromArgb(23,125,70):result.State==State.Fail?Color.FromArgb(185,40,40):Color.FromArgb(147,93,0);
        row.Cells[1].Style.Font=new Font(table.Font,FontStyle.Bold); row.Cells[0].ToolTipText=result.Detail; row.Cells[2].ToolTipText=result.Detail;
        if(!resizingWindow)table.FitRow(index);
    }
    void RefreshSummary() {save.Enabled=checkedAt.HasValue;}
    public async Task RunCheck() {
        try {requirements.Validate();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Диагностика ПК");return;}
        var net=Engine.Internet(requirements,null,null,null);
        running=true;start.Enabled=false;save.Enabled=false;results.Clear();table.Rows.Clear();checkedAt=null;internetEnteredAt=null;
        snapshotAt=null;checkWatch.Restart();clockTimer.Start();UpdateTiming();
        networkCancel=new CancellationTokenSource();cancelButton.Enabled=true;cancelButton.Visible=true;progress.Visible=true;
        progressLabel.Text="Проверяем компьютер и подключённые устройства…";progress.Style=ProgressBarStyle.Marquee;
        var primary=Screen.PrimaryScreen; Size size=primary==null?Size.Empty:primary.Bounds.Size;
        try {
            await Task.Run(()=>Engine.Hardware(requirements,size,r=>Invoke(new Action(()=>Add(r)))));
            string networkError=null;
            try {
                networkCancel.Token.ThrowIfCancellationRequested();
                var measured=await Task.Run(()=>NativeSpeed.Run(message=>BeginInvoke(new Action(()=>{progressLabel.Text=message;})),networkCancel.Token));
                internetEnteredAt=measured.At;net=Engine.Internet(requirements,measured);
                if(net.Any(row=>row.State==State.Unknown))networkError=string.Join(" ",new[]{measured.DownloadError,measured.UploadError,measured.LatencyError}.Where(error=>!string.IsNullOrEmpty(error)).Distinct());
            }catch(Exception ex) {networkError=ex is OperationCanceledException?"Замер отменён.":ex.GetBaseException().Message;foreach(var r in net)r.Detail="Автозамер не завершён: "+networkError;}
            foreach(var r in net)Add(r);checkedAt=DateTime.Now;RefreshSummary();progressLabel.Text=networkError==null?"Проверка завершена. Нажмите на строку таблицы, чтобы открыть пояснение.":"Автозамер: "+networkError;
        }
        catch(Exception ex) {progressLabel.Text="Проверка прервана: "+ex.GetBaseException().Message;}
        finally {checkWatch.Stop();clockTimer.Stop();UpdateTiming();running=false;start.Enabled=true;cancelButton.Enabled=false;cancelButton.Visible=false;progress.Visible=false;networkCancel.Dispose();networkCancel=null;progress.Style=ProgressBarStyle.Blocks;progress.Value=0;}
    }
    void UpdateTiming() {
        timingLabel.Text="Время проверки: "+((int)checkWatch.Elapsed.TotalMinutes).ToString("00")+":"+checkWatch.Elapsed.Seconds.ToString("00")+"   •   Профиль: "+Requirements.ProfileId+
            (checkedAt.HasValue?"\nЗавершено: "+checkedAt.Value.ToString("dd.MM.yyyy HH:mm:ss"):"\nПроверка выполняется")+
            (snapshotAt.HasValue?"\nСнимок сформирован: "+snapshotAt.Value.ToString("dd.MM.yyyy HH:mm:ss"):"");
    }
    Bitmap CaptureReport() {
        snapshotAt=DateTime.Now;UpdateTiming();Refresh();
        var snapshot=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try {DrawToBitmap(snapshot,new Rectangle(0,0,Width,Height));return snapshot;}catch{snapshot.Dispose();throw;}
    }
    static bool CopyReport(Bitmap snapshot) {
        try {Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap,snapshot),true,5,100);return true;}catch(System.Runtime.InteropServices.ExternalException){return false;}
    }
    void SaveReport() {
        if(!checkedAt.HasValue || running)return;
        try {using(var snapshot=CaptureReport()) {
            bool copied=CopyReport(snapshot);
            using(var dialog=new SaveFileDialog {Title="Сохранить снимок отчёта",Filter="Изображение PNG (*.png)|*.png",DefaultExt="png",AddExtension=true,FileName="Диагностика-ПК-"+snapshotAt.Value.ToString("yyyy-MM-dd-HHmmss")+".png"}) {
                if(dialog.ShowDialog(this)==DialogResult.OK) {
                    snapshot.Save(dialog.FileName,System.Drawing.Imaging.ImageFormat.Png);
                    progressLabel.Text=copied?"Изображение сохранено в PNG и скопировано в буфер обмена.":"PNG сохранён. Не удалось скопировать изображение: буфер обмена занят другой программой.";
                }else progressLabel.Text=copied?"Изображение скопировано в буфер обмена. Сохранение файла отменено.":"Сохранение отменено. Буфер обмена занят; изображение не скопировано.";
            }
        }}catch(Exception ex){MessageBox.Show(this,"Не удалось сохранить снимок: "+ex.Message,"Диагностика ПК");}
    }
    public bool TestImageExport(string path) {
        using(var snapshot=CaptureReport()) {
            snapshot.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            bool copied=CopyReport(snapshot);
            using(var image=Image.FromFile(path)) {
                if(image.Width!=Width || image.Height!=Height)return false;
            }
            using(var clipboard=Clipboard.GetImage())return copied && clipboard!=null && clipboard.Width==snapshot.Width && clipboard.Height==snapshot.Height && timingLabel.Text.Contains("Снимок сформирован:");
        }
    }
    public void Render(string path) {CreateControl();PerformLayout();foreach(Control c in Controls)c.CreateControl();using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save(path);}}
    public async Task<bool> SmokeUI(string path) {
        await RunCheck();Refresh();Application.DoEvents();
        bool detailSeen=false;
        using(var closeDetails=new System.Windows.Forms.Timer {Interval=150}){
            closeDetails.Tick+=(s,e)=>{var dialog=Application.OpenForms.OfType<ResultDetailsForm>().FirstOrDefault();if(dialog==null)return;closeDetails.Stop();detailSeen=true;dialog.Refresh();using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bitmap,new Rectangle(0,0,dialog.Width,dialog.Height));bitmap.Save(path+"-details.png");}dialog.Close();};
            closeDetails.Start();var cell=table.GetCellDisplayRectangle(0,Math.Min(6,results.Count-1),false);table.ExplainAt(new Point(cell.Left+cell.Width/2,cell.Top+cell.Height/2));closeDetails.Stop();
        }
        bool exported=TestImageExport(path+".png");
        return exported && detailSeen && checkedAt.HasValue && results.Count==13 && table.SelectedCells.Count==0 && table.SelectedRows.Count==0 && table.CurrentCell==null && !cancelButton.Visible && !progress.Visible && results.Where(r=>r.Name=="Входящая скорость" || r.Name=="Исходящая скорость" || r.Name=="Задержка").All(r=>r.State!=State.Unknown && r.Detail.Contains("считан автоматически"));
    }
}
public static class Program {
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    [STAThread] public static int Main(string[] args) {
        try {
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length>0 && args[0]=="--self-test")return SelfTest(args.Length>1?args[1]:"self-test.txt");
            if(args.Length>1 && args[0]=="--dump-requirements") {File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(new {profile_id=Requirements.ProfileId,requirements=Requirements.LoadEmbedded()}),new UTF8Encoding(true));return 0;}
            if(args.Length>1 && args[0]=="--test-network") {
                try {var watch=Stopwatch.StartNew();var m=Task.Run(()=>NativeSpeed.Run(s=>{},CancellationToken.None)).GetAwaiter().GetResult();File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(new {ok=m.Download.HasValue && m.Upload.HasValue && m.Latency.HasValue,download=m.Download,upload=m.Upload,latency=m.Latency,downloadError=m.DownloadError,uploadError=m.UploadError,latencyError=m.LatencyError,server=m.Server,seconds=watch.Elapsed.TotalSeconds}),Encoding.UTF8);return m.Download.HasValue && m.Upload.HasValue && m.Latency.HasValue?0:1;}
                catch(Exception e){File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(new {ok=false,error=e.GetBaseException().Message}),Encoding.UTF8);return 1;}
            }
            if(args.Length>1 && args[0]=="--diagnose-offline") {
                var q=Requirements.LoadEmbedded();var s=Screen.PrimaryScreen;var rows=Engine.Hardware(q,s==null?Size.Empty:s.Bounds.Size,null);rows.AddRange(Engine.Internet(q,null,null,null));
                File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(rows),new UTF8Encoding(true));return 0;
            }
            if(args.Length>1 && args[0]=="--render") {using(var form=new MainForm()) {form.Show();Application.DoEvents();form.Render(args[1]);}return 0;}
            if(args.Length>1 && args[0]=="--smoke-ui") {int code=1;using(var form=new MainForm())using(var timer=new System.Windows.Forms.Timer {Interval=100}){timer.Tick+=async(s,e)=>{timer.Stop();try {var handle=form.Handle;code=await form.SmokeUI(args[1])?0:1;}finally{form.Close();}};timer.Start();Application.Run(form);}return code;}
            Application.Run(new MainForm());return 0;
        }catch(Exception ex){if(args.Length>0){File.WriteAllText(Path.Combine(Path.GetTempPath(),"pc-check-error.txt"),ex.ToString());return 1;}MessageBox.Show(ex.Message,"Ошибка диагностики");return 1;}
    }
    static int SelfTest(string path) {
        var lines=new List<string>();int failures=0;
        Action<string,bool> check=(name,ok)=>{lines.Add((ok?"PASS ":"FAIL ")+name);if(!ok)failures++;};
        var q=Requirements.LoadEmbedded();
        check("Embedded requirements validate and expose a profile ID",Requirements.ProfileId.Length==12 && Requirements.FromJson(Requirements.EmbeddedJson()).MinRamGB==q.MinRamGB);
        var configValues=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Requirements.EmbeddedJson());
        configValues["MinRamGB"]="8";
        try{Requirements.FromJson(new JavaScriptSerializer().Serialize(configValues));check("Numeric strings in requirements are rejected",false);}catch{check("Numeric strings in requirements are rejected",true);}
        configValues=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Requirements.EmbeddedJson());configValues["TypoField"]=1;
        try{Requirements.FromJson(new JavaScriptSerializer().Serialize(configValues));check("Unknown config fields are rejected",false);}catch{check("Unknown config fields are rejected",true);}
        configValues=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Requirements.EmbeddedJson());configValues.Remove("MinCores");
        try{Requirements.FromJson(new JavaScriptSerializer().Serialize(configValues));check("Missing required config fields are rejected",false);}catch{check("Missing required config fields are rejected",true);}
        var pass=Result.Make("ОЗУ",State.Pass,"8","8","");var unknown=Result.Make("Диск",State.Unknown,"","","");var fail=Result.Make("CPU",State.Fail,"1","2","");
        check("Missing data cannot produce a positive overall result",Engine.Overall(new List<Result>{pass,unknown}).StartsWith("Проверка не завершена"));
        check("Known failure remains failure when another check is unknown",Engine.Overall(new List<Result>{fail,unknown}).StartsWith("Не подходит"));
        check("Optional unknown does not fail mandatory checks",Engine.Overall(new List<Result>{pass,Result.Make("Кабель",State.Unknown,"","","",false)}).StartsWith("Подходит"));
        var speeds=Engine.Internet(q,q.MinDownload,q.MinUpload,q.MaxLatency);check("Network thresholds include exact boundary",speeds.All(r=>r.State==State.Pass));
        check("Insufficient upload fails independently",Engine.Internet(q,q.MinDownload*2,q.MinUpload*0.99,q.MaxLatency*0.5)[1].State==State.Fail);
        check("Missing Yandex values stay unknown",Engine.Internet(q,null,null,null).All(r=>r.State==State.Unknown));
        check("Invalid measurements cannot pass",Engine.Internet(q,double.NaN,double.PositiveInfinity,-1).All(r=>r.State==State.Unknown));


        check("Median rejects a single latency spike",NativeSpeed.Median(new[]{10.0,12,1000,11})==11.5);
        check("Speed units use decimal megabits per second",NativeSpeed.Rate(10000000,2)==40);
        check("Probe addresses are limited to HTTPS Yandex CDN",NativeSpeed.SafeProbe("https://node.cdn.yandex.net/ping") && !NativeSpeed.SafeProbe("https://node.cdn.yandex.net.evil.example/ping") && !NativeSpeed.SafeProbe("https://127.0.0.1/ping") && !NativeSpeed.SafeProbe("http://node.cdn.yandex.net/ping"));
        var partial=Engine.Internet(q,new SpeedMeasurement {Download=q.MinDownload*2,Latency=q.MaxLatency*0.5,UploadError="timeout"});
        check("Upload timeout preserves valid download and latency",partial[0].State==State.Pass && partial[1].State==State.Unknown && partial[2].State==State.Pass);
        check("Network errors cannot become a failed speed criterion",partial[1].Detail.Contains("не означает"));
        using(var stop=new CancellationTokenSource()) {
            var never=new TaskCompletionSource<bool>();var watch=Stopwatch.StartNew();
            string reason=NativeSpeed.WaitBounded(never.Task,stop,CancellationToken.None,80).GetAwaiter().GetResult();
            check("Hard deadline returns even if the underlying operation never completes",watch.ElapsedMilliseconds<1500 && stop.IsCancellationRequested && reason.Contains("лимит"));
        }
        using(var userStop=new CancellationTokenSource())using(var transportStop=new CancellationTokenSource()) {
            userStop.Cancel();var never=new TaskCompletionSource<bool>();var watch=Stopwatch.StartNew();
            string reason=NativeSpeed.WaitBounded(never.Task,transportStop,userStop.Token,30000).GetAwaiter().GetResult();
            check("User cancellation does not wait for the full deadline",watch.ElapsedMilliseconds<1500 && reason.Contains("отменён") && transportStop.IsCancellationRequested);
        }
        string fixture="{\"latency\":{\"probes\":[{\"url\":\"https://node.cdn.yandex.net/ping\"}]},\"download\":{\"probes\":[{\"url\":\"https://node.cdn.yandex.net/probes/50mb\"}]},\"upload\":{\"probes\":[{\"url\":\"https://node.cdn.yandex.net/upload\"}]}}";
        check("Probe configuration links three tests on the same host",NativeSpeed.ParseConfig(fixture).Count==1);
        try{NativeSpeed.ParseConfig(fixture.Replace("/upload","/upload").Replace("https://node.cdn.yandex.net/upload","https://evil.example/upload"));check("Untrusted upload endpoints rejected",false);}catch{check("Untrusted upload endpoints rejected",true);}

        check("Missing camera is a failed presence check",Peripherals.CameraResult(new List<CameraDevice>(),true).State==State.Fail);
        check("Virtual camera cannot confirm a physical camera",Peripherals.CameraResult(new List<CameraDevice>{new CameraDevice {Name="Виртуальная камера Windows",Hardware=true}},true).State==State.Unknown);
        check("Physical camera enumeration can pass without activating it",Peripherals.CameraResult(new List<CameraDevice>{new CameraDevice {Name="USB Camera",Hardware=true}},true).State==State.Pass);
        var speakers=new AudioDevices {Outputs=new List<AudioDevice>{new AudioDevice {Name="Speakers",FormFactor=1}},Inputs=new List<AudioDevice>{new AudioDevice {Name="Microphone",FormFactor=4}}};
        check("Speakers plus separate microphone cannot confirm a headset",Peripherals.AudioResults(speakers,true)[2].State==State.Unknown);
        var headset=new AudioDevices {Outputs=new List<AudioDevice>{new AudioDevice {Name="Динамики (Logi USB Headset)",FormFactor=1}},Inputs=new List<AudioDevice>{new AudioDevice {Name="Микрофон (Logi USB Headset)",FormFactor=4}}};
        check("USB headset exposed as speakers is recognized by matching driver labels",Peripherals.AudioResults(headset,true)[2].State==State.Pass);
        headset.Inputs[0].Name="Microphone (Other USB Headset)";
        check("Mismatched headset labels cannot confirm one headset",Peripherals.AudioResults(headset,true)[2].State==State.Unknown);
        var virtualAudio=new AudioDevices {Outputs=new List<AudioDevice>{new AudioDevice {Name="Virtual Headset",FormFactor=5}},Inputs=new List<AudioDevice>{new AudioDevice {Name="Virtual Headset",FormFactor=5}}};
        check("Known virtual audio cannot confirm a headset",Peripherals.AudioResults(virtualAudio,true)[2].State!=State.Pass);
        check("No active audio endpoints fails microphone output and headset presence",Peripherals.AudioResults(new AudioDevices(),true).All(r=>r.State==State.Fail));
        check("Optional headset is excluded from mandatory requirements",!Peripherals.AudioResults(speakers,false)[2].Required);
        using(var icon=Branding.AppIcon())using(var bitmap=icon.ToBitmap()) {int red=0;for(int x=0;x<bitmap.Width;x++)for(int y=0;y<bitmap.Height;y++){var c=bitmap.GetPixel(x,y);if(c.R>220 && c.G<100 && c.B<100)red++;}check("Embedded application icon decodes correctly",red>400);}
        using(var grid=new ResultsGrid()) {
            grid.AllowUserToAddRows=false;grid.Columns.Add("test","Test");grid.Rows.Add("Value");grid.Rows[0].Selected=true;grid[0,0].Selected=true;grid.Columns[0].Selected=true;
            check("Result cells rows and headers cannot be selected",grid.SelectedCells.Count==0 && grid.SelectedRows.Count==0 && grid.SelectedColumns.Count==0 && grid.CurrentCell==null);
            grid.Size=new Size(400,160);grid.CreateControl();int clicks=0;grid.RowInvoked+=(s,e)=>{if(e.RowIndex==0)clicks++;};var cell=grid.GetCellDisplayRectangle(0,0,false);
            grid.ExplainAt(new Point(cell.Left+cell.Width/2,cell.Top+cell.Height/2));
            check("Row explanation click works with no current or selected cell",clicks==1 && grid.CurrentCell==null && grid.SelectedCells.Count==0);
            grid.ExplainAt(new Point(cell.Left+10,4));check("Column header does not open a row explanation",clicks==1);
        }
        try{q.MinUpload=-1;q.Validate();check("Invalid requirements rejected",false);}catch{check("Invalid requirements rejected",true);}
        File.WriteAllLines(path,lines,new UTF8Encoding(true));return failures==0?0:1;
    }
}
}
