using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FrameScout
{
    sealed partial class App
    {
        FolderCheck lastCheck=new FolderCheck();

        void SetupSync()
        {
            Btn("RefreshFolder").Click+=async (s,e)=>await SyncFolder(false);
            Btn("ScanNew").Click+=async (s,e)=>await SyncFolder(true);
            Btn("History").Click+=(s,e)=>ShowHistory();
        }

        string Totals()
        {
            var moved=current.History.Where(h=>h.Recycled).ToList();
            decimal bytes=moved.Sum(h=>(decimal)h.Bytes);
            return "В Корзину · "+moved.Count+"  ("+Result.Volume((long)Math.Min(bytes,Int64.MaxValue))+")";
        }
        string CheckSummary(FolderCheck check)
        {
            string text=check.Pending.Count>0?"К проверке · "+check.Pending.Count:"Новых файлов нет";
            if(check.Missing>0) text+="   ·   Не найдено "+check.Missing;
            if(check.Blocked>0) text+="   ·   Недоступно "+check.Blocked;
            if(check.Skipped>0) text+="   ·   Папок без доступа "+check.Skipped;
            if(current!=null && !FolderCheck.Local(current.Source)) text="Сверены только пути отчёта   ·   Не найдено "+check.Missing+"   ·   Недоступно "+check.Blocked;
            return text;
        }
        void ShowSync(FolderCheck check)
        {
            lastCheck=check;
            Visible("SyncPanel",true);
            Visible("ScanNew",check.Pending.Count>0);
            Btn("ScanNew").Content=(current.Complete?"Проверить новые":"Вне отчёта")+" · "+check.Pending.Count;
            Btn("ScanNew").ToolTip=(current.Complete?"Новые и изменённые фотографии.":"В старом отчёте нет полного списка. В выборку могут попасть ранее проверенные фотографии.")+
                "\n"+String.Join("\n",check.Pending.Take(5));
            Btn("RefreshFolder").ToolTip="Сверить без анализа · "+current.Source;
            Btn("History").Content="История · "+current.History.Count;
            var summary=Text("SyncSummary");
            summary.Text=check.Skipped>0?"Недоступно папок · "+check.Skipped:
                check.Blocked>0?"Недоступно · "+check.Blocked:current.History.Count==0?"Файлов в работе · "+current.Files:Totals();
            summary.ToolTip=CheckSummary(check)+"\n"+Totals()+"\nМесто на диске может оставаться занятым до очистки Корзины.";
        }
        void ShowHistory()
        {
            var dialog=new Window {Owner=Window,Title="История работы · FrameScout",Width=830,Height=480,
                MinWidth=560,MinHeight=300,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                FontFamily=Window.FontFamily,FontSize=14,Foreground=Window.Foreground,ShowInTaskbar=false,Opacity=Window.Opacity};
            var panel=new DockPanel{Margin=new Thickness(20)};
            dialog.Content=panel;
            var title=new TextBlock{Text=Totals()+"     ·     Не найдено · "+current.History.Count(h=>!h.Recycled),
                FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(title,Dock.Top);
            panel.Children.Add(title);
            var note=new TextBlock{Text="Объём файлов в Корзине может оставаться занят до её очистки. Отсутствие по старому пути также может означать перенос или переименование.",
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,14)};
            DockPanel.SetDock(note,Dock.Top); panel.Children.Add(note);
            var close=new Button {Content="Закрыть",IsCancel=true,Padding=new Thickness(16,6,16,6),
                HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
            DockPanel.SetDock(close,Dock.Bottom); panel.Children.Add(close);
            var table=new DataGrid {AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,
                HeadersVisibility=DataGridHeadersVisibility.Column,RowHeight=32,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,
                ItemsSource=current.History.AsEnumerable().Reverse().ToArray()};
            string[] fields={"Time","Action","Volume","File"}, labels={"Дата","Событие","Размер","Исходный путь"};
            for(int i=0;i<fields.Length;i++)
                table.Columns.Add(new DataGridTextColumn{Header=labels[i],Binding=new Binding(fields[i]),Width=DataGridLength.SizeToCells,MinWidth=95});
            panel.Children.Add(table);
            dialog.ShowDialog();
        }

        // Save the work first, including the pending flag. Retry locked tables on reopen.
        async Task<string> PersistChanges()
        {
            if(workPath==null) return "   ·   Сохраните работу";
            bool linked=current.ExcelHash!="" || current.CsvHash!="" || (current.Complete && report==null);
            current.PendingExport=linked;
            dirty=true;
            if(!Checkpoint()) return "   ·   Ошибка сохранения работы. Нажмите Ctrl+S.";
            if(!linked) return "   ·   Работа сохранена. Для новых таблиц нажмите «Сохранить отчёт…».";
            string name=Path.Combine(Path.GetDirectoryName(workPath),Path.GetFileNameWithoutExtension(workPath));
            try {
                var data=current;
                await Task.Run(()=>Reports.Update(name,data));
                report=name;
                Get<StackPanel>("Exports").IsEnabled=true;
                dirty=true;
                return Checkpoint()?"   ·   Excel и CSV обновлены":"   ·   Сохраните работу через Ctrl+S.";
            } catch(Exception error) {
                dirty=true;
                Checkpoint();
                return "   ·   "+(error is InvalidDataException?error.Message:
                    "Закройте таблицы и повторите сверку. "+error.Message);
            }
        }

        void RefreshTable(WorkFile state)
        {
            marks.Clear();
            Table.ItemsSource=null;
            Visible("ShowAll",current.AllFrames!=null && current.AllFrames.Count>0);
            DisplayRows();
            RestoreSort(state.Sort,state.Descending);
            foreach(Photo p in Table.Items) if(p.Marked) marks.Add(p);
            var selected=Table.Items.Cast<Photo>().FirstOrDefault(p=>p.File==state.Selected);
            if(selected!=null) {
                Table.SelectedItem=selected;
                Table.ScrollIntoView(selected);
                if(state.Compare) Preview(true);
            }
            RefreshReview();
        }

        internal async Task SyncFolder(bool analyze)
        {
            if(current==null || reviewBusy || cancel!=null) return;
            if(FolderCheck.Local(current.Source) && !String.Equals(Input("Source").Text.Trim().Trim('"').TrimEnd('\\'),
               current.Source.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) {
                Status("Выбрана другая папка. Для сверки верните путь из работы · "+current.Source);
                return;
            }
            var state=Capture();
            var source=cancel=new CancellationTokenSource();
            Busy(true);
            Visible("Progress",true);
            var bar=Get<ProgressBar>("Progress");
            bar.IsIndeterminate=true;
            Get<Grid>("Results").IsEnabled=Get<Border>("SyncPanel").IsEnabled=false;
            Get<DockPanel>("ReviewActions").IsEnabled=Get<CheckBox>("ShowAll").IsEnabled=false;
            Status("Сверяем список фотографий…");
            try {
                var check=await Task.Run(()=>FolderCheck.Read(current,source.Token));
                source.Token.ThrowIfCancellationRequested();
                check.Apply(current);
                ShowSync(check);
                if(check.Modified || current.PendingExport) {
                    RefreshTable(state);
                    Status(CheckSummary(check)+await PersistChanges());
                } else Status(CheckSummary(check));
                if(!analyze || check.Pending.Count==0) return;
                bool every=current.AllFrames!=null;
                if(every && (!Vision.Available || !Option("UseAI"))) {
                    Status("Для продолжения полного отчёта включите Qwen. Прежние оценки сохранены.");
                    return;
                }
                var options=new Options{Folder=current.Source,Recursive=current.Subfolders,Cache=Path.Combine(Local,"Cache"),
                    EveryFrame=every,UseAI=Option("UseAI"),Edge=Option("Detail")?704:448,Context=Input("Context").Text.Trim()};
                var prior=current.Items.ToList();
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                long last=-150;
                var scan=new Scanner(options,source.Token,(done,total,message)=>{
                    if(done!=total && elapsed.ElapsedMilliseconds-last<150) return;
                    last=elapsed.ElapsedMilliseconds;
                    Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if(source!=cancel || source.IsCancellationRequested) return;
                        bar.IsIndeterminate=total==0;
                        if(total>0) bar.Value=done*100.0/total;
                        Status("Добавляем файлы · "+done+" из "+total+" · "+message);
                    }));
                });
                var extra=await Task.Run(()=>scan.Run(check.Pending,prior));
                source.Token.ThrowIfCancellationRequested();
                current.Merge(extra);
                check.Pending.Clear();
                RefreshTable(state);
                ShowSync(check);
                string saved=await PersistChanges();
                Status("Проверено · "+extra.Files+"   ·   Ошибок "+extra.Errors+saved+" "+extra.Warning);
            } catch(OperationCanceledException) { Status("Проверка остановлена. Прежние результаты сохранены."); }
              catch(Exception e) { Status("Не удалось обновить работу · "+e.Message); }
            finally {
                cancel=null;
                source.Dispose();
                Busy(false);
                Get<Grid>("Results").IsEnabled=Get<Border>("SyncPanel").IsEnabled=true;
                Get<DockPanel>("ReviewActions").IsEnabled=Get<CheckBox>("ShowAll").IsEnabled=true;
                if(dirty) Changed();
                if(closing) Window.Close();
            }
        }
    }
}
