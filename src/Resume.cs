using System;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace FrameScout
{
    sealed partial class App
    {
        string workPath, lastIndex, lastPath;
        bool dirty;
        readonly System.Windows.Threading.DispatcherTimer autosave=new System.Windows.Threading.DispatcherTimer();
        void SetupWork(string local)
        {
            lastIndex=Path.Combine(local,"LastWork.txt");
            try {
                string saved=File.Exists(lastIndex)?File.ReadAllText(lastIndex):null;
                string reports=Path.Combine(local,"Reports");
                if(!File.Exists(saved) && Directory.Exists(reports)) {
                    saved=Directory.EnumerateFiles(reports,"Фото_*.*").Where(WorkFile.Supported)
                        .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                }
                if(File.Exists(saved) && WorkFile.Supported(saved)) {
                    string project=Path.ChangeExtension(saved,WorkFile.Extension);
                    if(File.Exists(project)) saved=project;
                    lastPath=saved;
                    Btn("Resume").Content=(saved==project?"Продолжить · ":"Открыть последний · ")+File.GetLastWriteTime(saved).ToString("dd.MM.yyyy  HH:mm");
                    Btn("Resume").ToolTip=saved;
                    Visible("Resume",true);
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {}
            Btn("Resume").Click+=async (s,e)=>await OpenSaved(lastPath);
            Btn("WelcomeOpen").Click+=async (s,e)=>await ChooseSaved();
            Btn("WelcomeNew").Click+=(s,e)=>Pick(false);
            Btn("OpenWork").Click+=async (s,e)=>await ChooseSaved();
            Btn("SaveWork").Click+=(s,e)=>SaveWorkAs();
            Window.PreviewKeyDown+=async (s,e)=>{
                if(Keyboard.Modifiers!=ModifierKeys.Control || e.IsRepeat || cancel!=null || reviewBusy) return;
                if(e.Key==Key.O) { e.Handled=true; await ChooseSaved(); }
                else if(e.Key==Key.S && current!=null) { e.Handled=true; SaveWorkAs(); }
            };
            autosave.Interval=TimeSpan.FromSeconds(3);
            autosave.Tick+=(s,e)=>{
                autosave.Stop();
                if(cancel==null && !reviewBusy && !Checkpoint()) Status("Не удалось сохранить позицию. Нажмите «Сохранить работу…».");
            };
            Table.SelectionChanged+=(s,e)=>Changed();
            Table.Sorting+=(s,e)=>Changed();
            Input("Context").TextChanged+=(s,e)=>Changed();
            foreach(string name in new[]{"ShowAll","UseAI","Detail","EveryFrame","Recursive"}) {
                Get<CheckBox>(name).Checked+=(s,e)=>Changed();
                Get<CheckBox>(name).Unchecked+=(s,e)=>Changed();
            }
        }

        void Changed()
        {
            if(current==null || workPath==null) return;
            dirty=true;
            autosave.Stop();
            autosave.Start();
        }
        WorkFile Capture()
        {
            var selected=Table.SelectedItem as Photo;
            var sort=Table.Items.SortDescriptions.FirstOrDefault();
            return new WorkFile {
                Data=current, Folder=String.IsNullOrEmpty(current.Source)?Input("Source").Text:current.Source, Selected=selected==null?"":selected.File,
                Context=Input("Context").Text, AI=Option("UseAI"), Detail=Option("Detail"), Every=Option("EveryFrame"),
                Recursive=Option("Recursive"), All=Option("ShowAll"), Compare=comparing,
                Sort=sort.PropertyName??"", Descending=sort.Direction==ListSortDirection.Descending
            };
        }

        void Remember(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lastIndex));
            if(lastPath!=path || !File.Exists(lastIndex)) {
                WorkFile.AtomicWrite(lastIndex,stream=>{
                    var bytes=Encoding.UTF8.GetBytes(path);
                    stream.Write(bytes,0,bytes.Length);
                });
                lastPath=path;
            }
        }
        bool Checkpoint()
        {
            autosave.Stop();
            if(current==null || workPath==null || !dirty) return true;
            try {
                Capture().Save(workPath);
                Remember(workPath);
                dirty=false;
                return true;
            } catch(Exception e) {
                Status("Ошибка автосохранения · "+e.Message);
                return false;
            }
        }
        bool LeaveWork()
        {
            return Checkpoint() || MessageBox.Show(Window,"Не удалось сохранить прогресс. Продолжить без сохранения последних изменений?",
                "FrameScout",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void StartWork(string path)
        {
            workPath=path;
            dirty=true;
            if(Checkpoint()) return;
            // Keep the session resumable even if a report was opened from read-only media.
            workPath=Path.Combine(Path.GetDirectoryName(lastIndex),"Work",Guid.NewGuid().ToString("N")+WorkFile.Extension);
            try { Directory.CreateDirectory(Path.GetDirectoryName(workPath)); } catch(IOException) {} catch(UnauthorizedAccessException) {}
            if(!Checkpoint()) Status("Автосохранение недоступно. Нажмите «Сохранить работу…».");
            else Status("Работа сохранена локально · "+workPath);
        }
        void SaveWorkAs()
        {
            if(current==null || reviewBusy || cancel!=null) return;
            var d=new SaveFileDialog {Title="Сохранить работу FrameScout",AddExtension=true,OverwritePrompt=true,
                Filter="Работа FrameScout (*.framescout)|*.framescout",DefaultExt=WorkFile.Extension,
                FileName="Отбор_"+DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss")};
            if(Directory.Exists(destination)) d.InitialDirectory=destination;
            if(d.ShowDialog(Window)!=true) return;
            try {
                bool separate=!String.Equals(workPath,d.FileName,StringComparison.OrdinalIgnoreCase);
                if(separate && !LeaveWork()) return;
                string excel=current.ExcelHash,csv=current.CsvHash;
                bool pending=current.PendingExport;
                if(separate) {
                    current.ExcelHash=current.CsvHash="";
                    current.PendingExport=false;
                }
                try { Capture().Save(d.FileName); }
                catch {
                    current.ExcelHash=excel; current.CsvHash=csv; current.PendingExport=pending;
                    throw;
                }
                if(separate) {
                    report=null;
                    Get<StackPanel>("Exports").IsEnabled=false;
                }
                workPath=d.FileName;
                Remember(workPath);
                dirty=false;
                Status("Работа сохранена · "+workPath);
            } catch(Exception e) { MessageBox.Show(Window,e.Message,"Ошибка сохранения"); }
        }
        async Task ChooseSaved()
        {
            if(reviewBusy || cancel!=null) return;
            var d=new OpenFileDialog{Title="Открыть отчёт или работу FrameScout",CheckFileExists=true,
                Filter="Отчёты FrameScout|*.framescout;*.xlsx;*.csv|Работы FrameScout|*.framescout|Excel и CSV|*.xlsx;*.csv"};
            if(Directory.Exists(destination)) d.InitialDirectory=destination;
            if(d.ShowDialog(Window)==true) await OpenSaved(d.FileName);
        }

        void RestoreSort(string field,bool descending)
        {
            var column=Table.Columns.FirstOrDefault(c=>c.SortMemberPath==field && !String.IsNullOrEmpty(field));
            if(column==null) return;
            var direction=descending?ListSortDirection.Descending:ListSortDirection.Ascending;
            Table.Items.SortDescriptions.Clear();
            Table.Items.SortDescriptions.Add(new SortDescription(field,direction));
            column.SortDirection=direction;
        }

        internal async Task OpenSaved(string path)
        {
            if(reviewBusy || cancel!=null || !WorkFile.Supported(path) || !LeaveWork()) return;
            SetReviewBusy(true);
            try {
                string project=Path.ChangeExtension(path,WorkFile.Extension);
                bool hasProject=File.Exists(project);
                string baseName=Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path));
                bool pair=File.Exists(baseName+".xlsx") && File.Exists(baseName+".csv");
                Status("Сверяем список фотографий…");
                FolderCheck check=null;
                var state=await Task.Run(()=>{
                    var data=WorkFile.Load(hasProject?project:path);
                    if(hasProject && pair) Reports.Adopt(baseName,data.Data);
                    check=FolderCheck.Read(data.Data,System.Threading.CancellationToken.None);
                    check.Apply(data.Data);
                    return data;
                });
                workPath=null;
                current=null;
                clock.Reset();
                Input("Source").Text=state.Folder;
                Input("Context").Text=state.Context;
                Get<CheckBox>("Recursive").IsChecked=state.Recursive;
                Get<CheckBox>("UseAI").IsChecked=state.AI && Vision.Available;
                Get<CheckBox>("EveryFrame").IsChecked=state.Every;
                Get<CheckBox>("Detail").IsChecked=state.Detail;
                Present(state.Data,pair?baseName:null);
                ShowSync(check);
                if(state.All && state.Data.AllFrames!=null) Get<CheckBox>("ShowAll").IsChecked=true;
                RestoreSort(state.Sort,state.Descending);
                foreach(Photo p in Table.Items) if(p.Marked) marks.Add(p);
                var selected=Table.Items.Cast<Photo>().FirstOrDefault(p=>p.File==state.Selected);
                if(selected!=null) {
                    Table.SelectedItem=selected;
                    Table.ScrollIntoView(selected);
                    if(state.Compare) Preview(true);
                }
                RefreshReview();
                Status((hasProject?"Работа открыта · ":"Открыты строки отчёта · ")+CheckSummary(check)+"   ·   Отмечено "+marks.Count);
                if(hasProject) {
                    workPath=project;
                    dirty=false;
                    try { Remember(project); } catch(Exception) { Status("Работа открыта. Не удалось запомнить путь к ней."); }
                } else StartWork(project);
                if(check.Modified || current.PendingExport) Status(CheckSummary(check)+await PersistChanges());
            } catch(Exception e) {
                MessageBox.Show(Window,e.GetBaseException().Message,"Не удалось открыть отчёт",MessageBoxButton.OK,MessageBoxImage.Warning);
            } finally { SetReviewBusy(false); }
        }
    }
}
