using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FrameScout
{
    sealed partial class App
    {
        bool reviewBusy;
        readonly HashSet<Photo> marks=new HashSet<Photo>();

        void SetupReview()
        {
            Table.SelectionChanged+=(s,e)=>Preview(false);
            Table.MouseDoubleClick+=(s,e)=>{
                if(previewPath!=null && !(e.OriginalSource is CheckBox) && !(Keyboard.FocusedElement is CheckBox))
                    Open(previewPath,true);
            };
            Table.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
                var box=e.OriginalSource as CheckBox;
                var p=box==null?null:box.DataContext as Photo;
                if(p==null || !p.CanRecycle) return;
                Table.SelectedItem=p;
                if(comparing) Preview(false);
                Mark(p,box.IsChecked==true);
            }));
            Get<Border>("PreviewArea").MouseLeftButtonDown+=(s,e)=>{
                var p=Table.SelectedItem as Photo;
                if(p==null || comparing || !p.CanRecycle || e.ClickCount!=1) return;
                Get<Border>("PreviewArea").Focus();
                Mark(p,!p.Marked);
                e.Handled=true;
            };
            Btn("ClearMarks").Click+=(s,e)=>ClearMarks();
            Btn("SaveReport").Click+=async (s,e)=>{
                if(current!=null && !reviewBusy && Pick(true)) await SaveCurrentReport();
            };
            Btn("Recycle").Click+=async (s,e)=>await RequestRemoval();
            Get<Grid>("Results").PreviewKeyDown+=ReviewKeyDown;
            Get<DockPanel>("ReviewActions").PreviewKeyDown+=ReviewKeyDown;
        }

        async void ReviewKeyDown(object sender,KeyEventArgs e)
        {
            if(e.Key!=Key.Delete && e.Key!=Key.Back) return;
            e.Handled=true;
            if(!e.IsRepeat && Keyboard.Modifiers==ModifierKeys.None) await RequestRemoval();
        }

        void Mark(Photo p,bool value)
        {
            p.Marked=value;
            if(p.Marked) marks.Add(p); else marks.Remove(p);
            Changed();
            RefreshReview();
        }

        void ClearMarks()
        {
            if(marks.Count!=0) Changed();
            foreach(var p in marks) p.Marked=false;
            marks.Clear();
            RefreshReview();
        }

        void RefreshReview()
        {
            var p=Table.SelectedItem as Photo;
            bool selectable=p!=null && p.CanRecycle && !comparing;
            Visible("PreviewMark",selectable);
            Get<Border>("PreviewArea").Cursor=selectable?Cursors.Hand:Cursors.Arrow;
            Get<Border>("PreviewArea").ToolTip=selectable?"Нажмите, чтобы отметить снимок или снять отметку":null;
            Btn("Recycle").IsEnabled=!comparing && (marks.Count>0 || selectable);
            Btn("Recycle").Content=marks.Count>0?"Удалить ("+marks.Count+")":"Удалить снимок";
            Visible("ClearMarks",marks.Count>0);
            Text("SelectionNote").Text=comparing?"Режим сравнения":marks.Count>0?"Выбрано · "+marks.Count:
                selectable?"Delete / Backspace":"";
        }

        void SetReviewBusy(bool value)
        {
            reviewBusy=value;
            ((UIElement)Window.Content).IsEnabled=!value;
            Window.Cursor=value?Cursors.Wait:null;
        }

        internal async Task SaveCurrentReport()
        {
            if(current==null || reviewBusy || cancel!=null) return;
            SetReviewBusy(true);
            try {
                string dir=destination;
                var snapshot=current;
                report=await Task.Run(()=>Reports.Save(dir,snapshot));
                Get<StackPanel>("Exports").IsEnabled=true;
                Status("Excel и CSV сохранены · "+report);
                Checkpoint();
                StartWork(report+WorkFile.Extension);
            } catch(Exception e) {
                MessageBox.Show(Window,e.Message,"Не удалось сохранить отчёт",MessageBoxButton.OK,MessageBoxImage.Warning);
            } finally { SetReviewBusy(false); }
        }

        internal Photo[] RemovalTargets()
        {
            if(current==null || comparing || reviewBusy || cancel!=null) return new Photo[0];
            var p=Table.SelectedItem as Photo;
            if(marks.Count==0) return p!=null && p.CanRecycle?new[]{p}:new Photo[0];
            return Table.Items.Cast<Photo>().Where(x=>x.CanRecycle && marks.Contains(x)).ToArray();
        }

        bool ConfirmRemoval(Photo[] targets)
        {
            var dialog=new Window {
                Owner=Window, Title="Подтверждение удаления", Width=650, Height=370, Opacity=Window.Opacity,
                MinWidth=460, MinHeight=320, ShowInTaskbar=false, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                FontFamily=Window.FontFamily, FontSize=14, Foreground=Window.Foreground
            };
            var layout=new DockPanel{Margin=new Thickness(20)};
            dialog.Content=layout;
            var header=new TextBlock {Text="Переместить в Корзину Windows? Файлов · "+targets.Length,
                FontSize=18, FontWeight=FontWeights.SemiBold, TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(header,Dock.Top);
            layout.Children.Add(header);
            var warning=new TextBlock {
                Text="Внимание! Если папка синхронизируется с iCloud или другим облаком, удаление может распространиться на все ваши устройства. Проверьте список файлов."+
                    (targets.Any(p=>p.Imported)?" В старом отчёте нет исходных контрольных сумм. Убедитесь, что снимки по этим путям не заменены.":""),
                TextWrapping=TextWrapping.Wrap, Foreground=Brushes.Maroon, Margin=new Thickness(0,10,0,12)
            };
            DockPanel.SetDock(warning,Dock.Top);
            layout.Children.Add(warning);
            var buttons=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0) };
            DockPanel.SetDock(buttons,Dock.Bottom);
            layout.Children.Add(buttons);
            var cancelButton=new Button { IsCancel=true,IsDefault=true,Content="Отмена",MinWidth=100,Padding=new Thickness(12,7,12,7) };
            var accept=new Button { Content="Переместить в Корзину",Foreground=Brushes.Maroon,Padding=new Thickness(12,7,12,7),Margin=new Thickness(10,0,0,0) };
            cancelButton.Click+=(s,e)=>dialog.DialogResult=false;
            accept.Click+=(s,e)=>dialog.DialogResult=true;
            buttons.Children.Add(cancelButton);
            buttons.Children.Add(accept);
            var list=new ListBox { ItemsSource=targets.Select(p=>p.File).ToArray(),Padding=new Thickness(5) };
            layout.Children.Add(list);
            dialog.ContentRendered+=(s,e)=>cancelButton.Focus();
            return dialog.ShowDialog()==true;
        }

        sealed class RemovalResult
        {
            public readonly HashSet<Photo> Moved=new HashSet<Photo>();
            public readonly List<string> Errors=new List<string>();
        }

        static Task<RemovalResult> RecycleOnShellThread(Photo[] targets)
        {
            var completion=new TaskCompletionSource<RemovalResult>();
            var thread=new Thread(()=>{
                var outcome=new RemovalResult();
                foreach(var p in targets) {
                    try {
                        RecycleBin.Move(p);
                        outcome.Moved.Add(p);
                    } catch(Exception e) { outcome.Errors.Add(p.File+" — "+e.Message); }
                }
                completion.SetResult(outcome);
            }) {IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return completion.Task;
        }

        internal async Task RequestRemoval()
        {
            var targets=RemovalTargets();
            if(targets.Length==0 || !ConfirmRemoval(targets)) return;
            int index=Table.SelectedIndex;
            var order=Table.Items.SortDescriptions.FirstOrDefault();
            SetReviewBusy(true);
            try {
                Status("Перемещение в Корзину · "+targets.Length);
                var outcome=await RecycleOnShellThread(targets);
                bool saved=true;
                if(outcome.Moved.Count>0) {
                    int next=Table.Items.Cast<Photo>().Take(index).Count(p=>!outcome.Moved.Contains(p));
                    Table.ItemsSource=null;
                    current.RemoveRecycled(outcome.Moved);
                    DisplayRows();
                    RestoreSort(order.PropertyName,order.Direction==System.ComponentModel.ListSortDirection.Descending);
                    if(Table.Items.Count!=0) {
                        Table.SelectedIndex=Math.Min(next,Table.Items.Count-1);
                        Table.ScrollIntoView(Table.SelectedItem);
                    }
                    foreach(var p in targets) if(!outcome.Moved.Contains(p)) Mark(p,true);
                    Changed();
                    saved=Checkpoint();
                }
                Status("В Корзине · "+outcome.Moved.Count+"   ·   Ошибок · "+outcome.Errors.Count+
                    (saved?"   ·   «Сохранить отчёт…» создаст обновлённые таблицы.":"   ·   Не удалось сохранить работу. Нажмите Ctrl+S."));
                if(outcome.Errors.Count>0)
                    MessageBox.Show(Window,String.Join("\n\n",outcome.Errors.Take(5))+
                        (outcome.Errors.Count>5?"\n\nПоказаны первые 5 ошибок.":""),
                        "Не удалось переместить в Корзину",MessageBoxButton.OK,MessageBoxImage.Warning);
            } finally { SetReviewBusy(false); }
            if(Table.SelectedItem!=null) Table.Focus();
        }
    }
}
