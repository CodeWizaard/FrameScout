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
[assembly: AssemblyProduct("FrameScout")]
[assembly: AssemblyDescription("Локальный отбор фотографий для Windows")]

namespace FrameScout
{
    sealed class App
    {
        public readonly Window Window;
        static readonly string Local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PhotoCheck");
        string destination=Path.Combine(Local,"Reports"), report, previewPath;
        CancellationTokenSource cancel;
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
                app.Run(view.Window);
            } catch(Exception e) { MessageBox.Show(e.GetBaseException().Message,"FrameScout",MessageBoxButton.OK,MessageBoxImage.Error); }
        }

        public App()
        {
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window=(Window)XamlReader.Load(file);
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height);
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width);
            SetDestination(destination);
            if(!Vision.Available) {
                Get<CheckBox>("UseAI").IsChecked=false;
                Text("AIInfo").Text="Не найдены файлы Qwen или движок. Доступна базовая проверка.";
                Text("AIInfo").ToolTip=Vision.ModelDir;
            }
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
            Table.SelectionChanged+=(s,e)=>Preview(false);
            Table.MouseDoubleClick+=(s,e)=>{ if(previewPath!=null) Open(previewPath,true); };
            Window.PreviewDragOver+=(s,e)=>{
                e.Effects=cancel==null && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            Window.PreviewDrop+=(s,e)=>{
                var items=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(cancel==null && items!=null && items.Length==1 && Directory.Exists(items[0])) Input("Source").Text=items[0];
                else Status("Перетащите одну папку с фотографиями.");
                e.Handled=true;
            };
            Window.Closing+=(s,e)=>{
                if(cancel!=null) { e.Cancel=true; closing=true; Stop(); }
            };
        }
        internal void SetDestination(string path)
        {
            destination=path;
            Text("Destination").Text=path==Path.Combine(Local,"Reports")?@"%LOCALAPPDATA%\PhotoCheck\Reports":path;
            Text("Destination").ToolTip=path;
        }
        void Pick(bool output)
        {
            using(var d=new Forms.FolderBrowserDialog {
                Description=output?"Где сохранить таблицы Excel и CSV?":"Папка с фотографиями",
                ShowNewFolderButton=output
            }) {
                string start=output?destination:Input("Source").Text;
                if(Directory.Exists(start)) d.SelectedPath=start;
                if(d.ShowDialog()!=Forms.DialogResult.OK) return;
                if(output) SetDestination(d.SelectedPath);
                else Input("Source").Text=d.SelectedPath;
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
            if(p==null) return;
            comparing=other && !String.IsNullOrEmpty(p.Reference);
            previewPath=comparing?p.Reference:p.File;
            string file=previewPath;
            Text("FileName").Text=Path.GetFileName(file);
            Text("FileName").ToolTip=file;
            Text("Explanation").Text=comparing?"Кадр для сравнения с «"+p.Name+"»":p.Reason;
            Text("Meta").Text=comparing?file:String.Join("   ",p.Resolution,p.AI??"");
            Btn("Compare").Content=comparing?"Назад":"Сравнить";
            Visible("Compare",!String.IsNullOrEmpty(p.Reference));
            Visible("PreviewHint",true);
            if(p.Error) return;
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
            Get<Border>("Settings").IsEnabled=Btn("Browse").IsEnabled=Input("Source").IsEnabled=!busy;
            Visible("Progress",busy);
            Btn("Run").IsEnabled=true;
            Btn("Run").Content=busy?"Остановить":"Начать проверку";
            Btn("Run").Background=Btn("Run").BorderBrush=new SolidColorBrush(busy?Color.FromRgb(178,59,68):Color.FromRgb(39,91,219));
        }
        void Notice(string title,string body)
        {
            Visible("Empty",true);
            Visible("Results",false);
            Text("EmptyTitle").Text=title;
            Text("EmptyText").Text=body;
        }
        public void Present(Result r,string path)
        {
            report=path;
            Get<StackPanel>("Exports").IsEnabled=report!=null;
            Text("Heading").Text="На проверку · "+r.Rows.Count;
            Table.ItemsSource=r.Rows;
            if(r.Rows.Count==0)
                Notice(r.Files==0?"Фотографии не найдены":"Нет замечаний",r.Files==0?"Проверьте выбранную папку, форматы и настройку подпапок.":"По выбранным критериям подозрительных снимков нет.");
            else {
                Visible("Empty",false);
                Visible("Results",true);
                Table.SelectedIndex=0;
            }
            Status("Файлов "+r.Files+"   ·   Дублей "+r.Duplicates+"   ·   Ошибок "+r.Errors+"   ·   ИИ "+r.Evaluated+"   ·   Из кэша "+r.Cached+"   ·   "+clock.Elapsed.ToString(@"hh\:mm\:ss"));
        }
        public async Task Scan()
        {
            if(cancel!=null) { Stop(); return; }
            string folder=Input("Source").Text.Trim().Trim('"');
            if(!Directory.Exists(folder)) { Status("Укажите доступную папку с фотографиями."); Input("Source").Focus(); return; }
            var options=new Options { Folder=folder,Recursive=Option("Recursive"),UseAI=Option("UseAI"),
                Cache=Path.Combine(Local,"Cache"),Context=Input("Context").Text.Trim(),Edge=Option("Detail")?704:448 };
            var source=cancel=new CancellationTokenSource();
            Busy(true);
            clock.Restart();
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
                        saved=await Task.Run(()=>Reports.Save(dir,r));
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
                if(!closing && r.Warning!="") {
                    Status("Внимание · "+r.Warning);
                    MessageBox.Show(Window,r.Warning,"Проверка завершена с предупреждением",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            } catch(OperationCanceledException) {
                Notice("Проверка остановлена","Завершённые оценки ИИ сохранятся в кэше.");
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
