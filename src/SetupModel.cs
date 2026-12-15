using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace FrameScout
{
    sealed partial class App
    {
        CancellationTokenSource download;

        void SetupModel()
        {
            bool ready=Vision.Available;
            Get<CheckBox>("UseAI").IsEnabled=ready;
            Get<CheckBox>("UseAI").IsChecked=ready;
            Visible("SetupAI",!ready);
            if(ready) return;
            if(!Vision.HasEngine) {
                Visible("GetModel",false);
                Text("SetupHint").Text="Нет движка. Распакуйте весь архив FrameScout вместе с папкой engine. Базовая проверка доступна.";
                return;
            }
            string dir=Vision.DownloadDir;
            Btn("GetModel").ToolTip=dir;
            if(File.Exists(Path.Combine(dir,Vision.ModelName+".part")) ||
               File.Exists(Path.Combine(dir,Vision.ProjectorName+".part")) ||
               File.Exists(Path.Combine(dir,Vision.ModelName)))
                Btn("GetModel").Content="Продолжить загрузку";
            Btn("GetModel").Click+=async (s,e)=>await DownloadModel();
        }

        async Task DownloadModel()
        {
            var button=Btn("GetModel");
            if(download!=null) {
                button.IsEnabled=false;
                download.Cancel();
                return;
            }
            var source=download=new CancellationTokenSource();
            var token=source.Token;
            var hint=Text("SetupHint");
            var bar=Get<ProgressBar>("ModelProgress");
            hint.Text="Подключаемся к Hugging Face…";
            button.Content="Приостановить";
            Visible("ModelProgress",true);
            bar.IsIndeterminate=true;
            var timer=Stopwatch.StartNew();
            long last=-250;
            try {
                await Task.Run(()=>ModelDownload.Install(token,(n,verify)=>{
                    if(!verify && timer.ElapsedMilliseconds-last<200) return;
                    last=timer.ElapsedMilliseconds;
                    Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if(download!=source || token.IsCancellationRequested) return;
                        bar.IsIndeterminate=verify;
                        bar.Value=100.0*n/ModelDownload.Total;
                        hint.Text=verify?"Проверяем SHA-256…":String.Format("Qwen · {0:F2} из 6,55 ГБ · {1:F0} %",n/1e9,bar.Value);
                    }));
                }));
                if(!Vision.Available) throw new IOException("Проверьте папку engine и файлы Qwen.");
                Visible("SetupAI",false);
                var ai=Get<CheckBox>("UseAI");
                ai.IsEnabled=cancel==null;
                ai.IsChecked=true;
                if(cancel==null) Status("Qwen готова к работе. Для анализа больше не нужен интернет.");
            } catch(Exception error) {
                hint.Text=token.IsCancellationRequested?"Загрузка на паузе. Можно продолжить позже.":
                    "Не удалось загрузить Qwen. "+error.Message;
                button.Content="Продолжить загрузку";
            } finally {
                download=null;
                source.Dispose();
                button.IsEnabled=true;
                Visible("ModelProgress",false);
            }
        }
    }
}
