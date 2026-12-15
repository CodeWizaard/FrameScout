using System;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

[assembly: AssemblyTitle("FrameScout")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyProduct("FrameScout")]
[assembly: AssemblyDescription("Локальный отбор фотографий для Windows")]

namespace FrameScout
{
    sealed partial class App
    {
        public readonly Window Window;
        static readonly string Local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PhotoCheck");
        string destination=Path.Combine(Local,"Reports"), report, previewPath;
        CancellationTokenSource cancel;
        Result current;
        bool closing, comparing;
        int previewVersion;
        readonly Stopwatch clock=new Stopwatch();
        T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Text(string name) { return Get<TextBlock>(name); }
        TextBox Input(string name) { return Get<TextBox>(name); }
        bool Option(string name) { return Get<CheckBox>(name).IsChecked==true; }
        void Visible(string name,bool value) { Get<FrameworkElement>(name).Visibility=value?Visibility.Visible:Visibility.Collapsed; }
        DataGrid Table { get { return Get<DataGrid>("Rows"); } }

        [STAThread]
        static void Main(string[] args)
        {
            try {
                var app=new Application();
                var view=new App();
                if(args.Length==1 && Directory.Exists(args[0])) view.Input("Source").Text=Path.GetFullPath(args[0]);
                else if(args.Length==1 && File.Exists(args[0]))
                    view.Window.Loaded+=async (s,e)=>await view.OpenSaved(Path.GetFullPath(args[0]));
                app.Run(view.Window);
            } catch(Exception e) { MessageBox.Show(e.GetBaseException().Message,"FrameScout",MessageBoxButton.OK,MessageBoxImage.Error); }
        }

        public App(string stateDirectory=null)
        {
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window=(Window)XamlReader.Load(file);
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height);
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width);
            SetDestination(destination);
            string quickInfo=Text("AIInfo").Text;
            Get<CheckBox>("EveryFrame").Checked+=(s,e)=>{
                Visible("Detail",false);
                Text("AIInfo").Text="Рейтинг на удаление от 0 до 100. Каждый файл отдельно, включая дубли. До 704 пикселей, без кэша.";
            };
            Get<CheckBox>("EveryFrame").Unchecked+=(s,e)=>{
                Visible("Detail",true);
                Text("AIInfo").Text=quickInfo;
            };
            Get<CheckBox>("ShowAll").Checked+=(s,e)=>DisplayRows();
            Get<CheckBox>("ShowAll").Unchecked+=(s,e)=>DisplayRows();
            SetupModel();
            Input("Source").TextChanged+=(s,e)=>Visible("SourceHint",Input("Source").Text.Length==0);
            Input("Context").TextChanged+=(s,e)=>Visible("Hint",Input("Context").Text.Length==0);
            Btn("Browse").Click+=(s,e)=>Pick(false);
            Btn("Change").Click+=(s,e)=>Pick(true);
            Btn("Run").Click+=async (s,e)=>await Scan();
            Btn("Excel").Click+=(s,e)=>Open(report+".xlsx",false);
            Btn("Csv").Click+=(s,e)=>Open(report+".csv",false);
            Btn("Show").Click+=(s,e)=>Open(report+".xlsx",true);
            Btn("Locate").Click+=(s,e)=>Open(previewPath,true);
            Btn("Compare").Click+=(s,e)=>Preview(!comparing);
            SetupReview();
            SetupSync();
            SetupWork(stateDirectory??Local);
            Window.PreviewDragOver+=(s,e)=>{
                e.Effects=cancel==null && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            Window.PreviewDrop+=async (s,e)=>{
                var items=e.Data.GetData(DataFormats.FileDrop) as string[];
                e.Handled=true;
                if(cancel!=null || reviewBusy) return;
                if(items!=null && items.Length==1 && Directory.Exists(items[0])) Input("Source").Text=items[0];
                else if(items!=null && items.Length==1 && WorkFile.Supported(items[0])) await OpenSaved(items[0]);
                else Status("Перетащите одну папку с фотографиями, работу или отчёт FrameScout.");
            };
            Window.Closing+=(s,e)=>{
                if(reviewBusy) { e.Cancel=true; return; }
                if(cancel!=null) { e.Cancel=true; closing=true; Stop(); }
                else if(!LeaveWork()) e.Cancel=true;
                if(!e.Cancel && download!=null) download.Cancel();
            };
        }
        internal void SetDestination(string path)
        {
            destination=path;
            Text("Destination").Text=path==Path.Combine(Local,"Reports")?@"%LOCALAPPDATA%\PhotoCheck\Reports":path;
            Text("Destination").ToolTip=path;
        }
        bool Pick(bool output)
        {
            using(var d=new Forms.FolderBrowserDialog {
                Description=output?"Где сохранить таблицы Excel и CSV?":"Папка с фотографиями",
                ShowNewFolderButton=output
            }) {
                string start=output?destination:Input("Source").Text;
                if(Directory.Exists(start)) d.SelectedPath=start;
                if(d.ShowDialog()!=Forms.DialogResult.OK) return false;
                if(output) SetDestination(d.SelectedPath);
                else Input("Source").Text=d.SelectedPath;
                return true;
            }
        }
        void Open(string path,bool locate)
        {
            try {
                if(!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Файл перемещён или недоступен.");
                if(locate) Process.Start("explorer.exe","/select,\""+path+"\"");
                else Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            } catch(Exception e) { MessageBox.Show(Window,e.Message,"Не удалось открыть файл"); }
        }
        void Status(string value)
        {
            Text("Status").Text=value;
            Text("Status").ToolTip=value;
        }
        async void Preview(bool other)
        {
            int version=++previewVersion;
            var p=Table.SelectedItem as Photo;
            Get<Image>("PhotoPreview").Source=null;
            previewPath=null;
            comparing=p!=null && other && !String.IsNullOrEmpty(p.Reference);
            Changed();
            RefreshReview();
            if(p==null) return;
            previewPath=comparing?p.Reference:p.File;
            string file=previewPath;
            Text("FileName").Text=Path.GetFileName(file);
            Text("FileName").ToolTip=file;
            Visible("Priority",!comparing && p.DeletionPriority.HasValue);
            Text("Priority").Text=p.PriorityText;
            Text("Explanation").Text=comparing?"Кадр для сравнения с «"+p.Name+"»":p.Reason;
            Text("Meta").Text=comparing?file:String.Join("   ",p.Resolution,p.AI??"");
            Btn("Compare").Content=comparing?"Назад":"Сравнить";
            Visible("Compare",!String.IsNullOrEmpty(p.Reference));
            Visible("PreviewHint",true);
            if(p.Error || p.Blocked!="") return;
            try {
                var source=await Task.Run(()=>Images.Read(file,1000));
                if(previewVersion==version) {
                    Get<Image>("PhotoPreview").Source=source;
                    Visible("PreviewHint",false);
                }
            } catch(Exception e) {
                if(previewVersion==version) Text("PreviewHint").ToolTip=e.Message;
            }
        }
        void Stop()
        {
            cancel.Cancel();
            Btn("Run").IsEnabled=false;
            Status("Останавливаем проверку…");
        }
        void Busy(bool busy)
        {
            Get<StackPanel>("WorkActions").IsEnabled=!busy;
            Get<CheckBox>("Recursive").IsEnabled=Btn("Change").IsEnabled=Btn("Browse").IsEnabled=Input("Source").IsEnabled=!busy;
            Get<StackPanel>("ModelOptions").IsEnabled=!busy;
            Get<CheckBox>("UseAI").IsEnabled=!busy && Vision.Available;
            Visible("Progress",busy);
            Btn("Run").IsEnabled=true;
            Btn("Run").Content=busy?"Остановить":"Начать проверку";
            Btn("Run").Background=Btn("Run").BorderBrush=new SolidColorBrush(busy?Color.FromRgb(178,59,68):Color.FromRgb(39,91,219));
        }
        void Notice(string title,string body)
        {
            Visible("Welcome",false);
            Visible("Empty",true);
            Visible("Results",false);
            Text("EmptyTitle").Text=title;
            Text("EmptyText").Text=body;
        }
        public void Present(Result r,string path)
        {
            Btn("SaveWork").IsEnabled=true;
            Visible("Welcome",false);
            report=path;
            Get<StackPanel>("Exports").IsEnabled=report!=null;
            current=null;
            Get<DataGridColumn>("PriorityColumn").Visibility=r.AllFrames==null?Visibility.Collapsed:Visibility.Visible;
            Get<CheckBox>("ShowAll").IsChecked=false;
            Visible("ShowAll",r.AllFrames!=null && r.AllFrames.Count>0);
            current=r;
            ShowSync(new FolderCheck());
            Visible("ReviewActions",true);
            DisplayRows();
            string coverage=r.AllFrames==null?"ИИ "+r.Evaluated+"   ·   Из кэша "+r.Cached:"Qwen "+r.Evaluated+" из "+r.AllFrames.Count;
            Status(coverage+"   ·   Файлов "+r.Files+"   ·   Дублей "+r.Duplicates+"   ·   Ошибок "+r.Errors+"   ·   "+clock.Elapsed.ToString(@"hh\:mm\:ss"));
        }
        void DisplayRows()
        {
            var r=current;
            if(r==null) return;
            ClearMarks();
            bool all=Option("ShowAll") && r.AllFrames!=null;
            var rows=all?r.AllFrames:r.Rows;
            Text("Heading").Text=(all?"Все кадры · ":"На проверку · ")+rows.Count;
            Table.ItemsSource=rows;
            RefreshReview();
            if(rows.Count==0)
                Notice(r.Files==0?"Фотографии не найдены":"Нет замечаний",r.Files==0?"Проверьте выбранную папку, форматы и настройку подпапок.":"По выбранным критериям подозрительных снимков нет.");
            else {
                Visible("Empty",false);
                Visible("Results",true);
                Table.SelectedIndex=0;
            }
        }
        public async Task Scan()
        {
            if(reviewBusy) return;
            if(cancel!=null) { Stop(); return; }
            string folder=Input("Source").Text.Trim().Trim('"');
            if(!Directory.Exists(folder)) { Status("Укажите доступную папку с фотографиями."); Input("Source").Focus(); return; }
            if(!LeaveWork()) return;
            workPath=null;
            Btn("SaveWork").IsEnabled=false;
            var options=new Options { Folder=folder,Recursive=Option("Recursive"),UseAI=Option("UseAI"),EveryFrame=Option("UseAI") && Option("EveryFrame"),
                Cache=Path.Combine(Local,"Cache"),Context=Input("Context").Text.Trim(),Edge=Option("Detail")?704:448 };
            var source=cancel=new CancellationTokenSource();
            Busy(true);
            clock.Restart();
            ClearMarks();
            current=null;
            Visible("ReviewActions",false);
            Visible("SyncPanel",false);
            Visible("ShowAll",false);
            Table.ItemsSource=null;
            Get<StackPanel>("Exports").IsEnabled=false;
            Text("Heading").Text="Проверка";
            Notice("Ищем фотографии…","Оригиналы останутся без изменений.");
            var bar=Get<ProgressBar>("Progress");
            bar.IsIndeterminate=true;
            long last=-150;
            Action<int,int,string> progress=(done,total,message)=>{
                long now=clock.ElapsedMilliseconds;
                if(done>0 && done!=total && now-last<100) return;
                last=now;
                Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(cancel!=source || source.IsCancellationRequested) return;
                    bar.IsIndeterminate=total==0;
                    if(total>0) bar.Value=done*100.0/total;
                    Text("EmptyTitle").Text=total==0?message:done+" из "+total;
                    Text("EmptyText").Text=total==0?"Оригиналы останутся без изменений.":message;
                    Status("Прошло "+clock.Elapsed.ToString(@"hh\:mm\:ss")+"   ·   "+message);
                }));
            };
            try {
                var r=await Task.Run(()=>new Scanner(options,source.Token,progress).Run());
                source.Token.ThrowIfCancellationRequested();
                Btn("Run").IsEnabled=false;
                Text("EmptyTitle").Text="Сохраняем таблицы…";
                string saved=null;
                while(saved==null) {
                    try {
                        var dir=destination;
                        saved=await Task.Run(()=>{
                            string name=Reports.Save(dir,r);
                            Reports.Bind(name,r);
                            return name;
                        });
                    } catch(Exception e) {
                        if(closing || MessageBox.Show(Window,e.Message+"\nВыбрать другую папку?","Не удалось сохранить отчёты",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) break;
                        string old=destination;
                        Pick(true);
                        if(old==destination) break;
                    }
                }
                clock.Stop();
                Present(r,saved);
                if(saved==null) Status("Проверка завершена. Отчёты не сохранены.");
                if(saved!=null) Text("Status").ToolTip=Text("Status").Text+"\n"+saved+".xlsx\n"+saved+".csv";
                StartWork(saved==null?Path.Combine(Path.GetDirectoryName(lastIndex),Guid.NewGuid().ToString("N")+WorkFile.Extension):saved+WorkFile.Extension);
                if(!closing && r.Warning!="") {
                    Status("Внимание · "+r.Warning);
                    MessageBox.Show(Window,r.Warning,"Проверка завершена с предупреждением",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            } catch(OperationCanceledException) {
                Notice("Проверка остановлена",options.EveryFrame?"В этом режиме Qwen при следующем запуске проверит все кадры заново.":
                    options.UseAI?"Завершённые оценки ИИ сохранятся в кэше.":"Оригиналы остались без изменений.");
                Status("Новые отчёты не создавались.");
            } catch(Exception e) {
                Notice("Проверка прервана",e.GetBaseException().Message);
                Status("Не удалось завершить проверку.");
            } finally {
                clock.Stop();
                cancel=null;
                source.Dispose();
                Busy(false);
                if(closing) Window.Close();
            }
        }
    }
}
