using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Diagnostics;
using System.Linq;
using Wpf=System.Windows;
using Controls=System.Windows.Controls;

namespace FrameScout
{
    class Tests
    {
        static void Render(App app,string file,int w,int h)
        {
            var root=(System.Windows.FrameworkElement)app.Window.Content;
            root.Measure(new System.Windows.Size(w,h));
            root.Arrange(new System.Windows.Rect(0,0,w,h));
            root.UpdateLayout();
            var image=new System.Windows.Media.Imaging.RenderTargetBitmap(w,h,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(root);
            var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using(var output=File.Create(file)) enc.Save(output);
        }
        static void Check(bool ok,string s) { if(!ok) throw new Exception(s); }
        static void Pump(System.Windows.Window window)
        {
            Thread.Sleep(20);
            window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        static void Series(string folder)
        {
            Directory.CreateDirectory(folder);
            using(var bmp=new Bitmap(4032,3024))
            using(var g=Graphics.FromImage(bmp)) {
                using(var brush=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0,0,4032,3024),Color.SteelBlue,Color.LightBlue,65))
                    g.FillRectangle(brush,0,0,4032,3024);
                g.FillEllipse(Brushes.Gold,2980,500,450,450);
                g.FillPolygon(Brushes.SlateGray,new[]{new Point(0,2800),new Point(1700,800),new Point(4000,2600)});
                g.FillRectangle(Brushes.ForestGreen,0,2260,4032,764);
                for(int i=0;i<4;i++) {
                    g.FillEllipse(Brushes.White,200+350*i,350,400,130);
                    bmp.Save(Path.Combine(folder,i+".jpg"),ImageFormat.Jpeg);
                }
            }
        }
        static void Fixtures(string path)
        {
            Directory.CreateDirectory(Path.Combine(path,"серия"));
            using(var bmp=new Bitmap(720,480))
            using(var g=Graphics.FromImage(bmp)) {
                g.Clear(Color.Black); bmp.Save(Path.Combine(path,"ночь.jpg"),ImageFormat.Jpeg);
                g.Clear(Color.White); bmp.Save(Path.Combine(path,"=белый.png"),ImageFormat.Png);
                g.Clear(Color.SlateGray); bmp.Save(Path.Combine(path,"пусто.png"),ImageFormat.Png);
                for(int x=0;x<720;x++) {
                    int c=40+x/5;
                    using(var pen=new Pen(Color.FromArgb(c,c,c))) g.DrawLine(pen,x,0,x,480);
                }
                bmp.Save(Path.Combine(path,"градиент.png"),ImageFormat.Png);
                g.Clear(Color.SkyBlue); g.FillEllipse(Brushes.Gold,525,40,120,120);
                g.FillRectangle(Brushes.ForestGreen,0,320,720,160);
                g.FillRectangle(Brushes.Brown,225,230,200,150);
                g.FillRectangle(Brushes.SkyBlue,260,260,50,50);
                g.FillPolygon(Brushes.DarkSlateGray,new[]{new Point(170,230),new Point(325,110),new Point(480,230)});
                bmp.Save(Path.Combine(path,"дом #1.png"),ImageFormat.Png);
                bmp.Save(Path.Combine(path,"серия","дубль.png"),ImageFormat.Png);
                g.FillRectangle(Brushes.White,330,270,40,110);
                bmp.Save(Path.Combine(path,"серия","дом 2.png"),ImageFormat.Png);
            }
            File.WriteAllText(Path.Combine(path,"ошибка.jpg"),"invalid");
            File.WriteAllText(Path.Combine(path,"skip.txt"),"skip");
        }
        static void TestRecycle(string root,string sample)
        {
            string path=Path.Combine(root,"FrameScout-test-"+Guid.NewGuid().ToString("N")+".png");
            File.Copy(sample,path,false);
            var p=new Photo{File=path};
            Images.Analyze(p);
            string hash=p.Hash;
            p.Hash="different";
            bool refused=false;
            try { RecycleBin.Move(p); } catch(IOException) { refused=true; }
            Check(refused && File.Exists(path),"Reject changed file");
            p.Hash=hash;
            Console.WriteLine("Recycling test file "+path);
            RecycleBin.Move(p);
            Check(!File.Exists(path) && File.Exists(sample),"Recycle only the test copy");
            Console.WriteLine("Recycle PASS");
        }
        static T Child<T>(Wpf.DependencyObject parent) where T:Wpf.DependencyObject
        {
            for(int i=0;i<Wpf.Media.VisualTreeHelper.GetChildrenCount(parent);i++) {
                var child=Wpf.Media.VisualTreeHelper.GetChild(parent,i);
                var match=child as T ?? Child<T>(child);
                if(match!=null) return match;
            }
            return null;
        }
        static void TestReview(App app,string root,string sample)
        {
            var window=app.Window;
            var table=(Controls.DataGrid)window.FindName("Rows");
            string dir=Path.Combine(root,"review-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var r=new Result{Files=3,AllFrames=new System.Collections.Generic.List<Photo>()};
            foreach(var name in new[]{"A.png","B.png","C.png"}) {
                var p=new Photo{File=Path.Combine(dir,name),DeletionPriority=95,Score=7};
                File.Copy(sample,p.File,false);
                Images.Analyze(p);
                p.Flags.Add("Тест");
                r.Rows.Add(p);
                r.AllFrames.Add(p);
            }
            var first=r.Rows[0];
            var second=r.Rows[1];
            var last=r.Rows[2];
            last.Reference=first.File;
            last.Flags.Add("Точная копия");
            app.Present(r,null);
            for(int i=0;i<8;i++) Pump(window);
            Check(app.RemovalTargets().SequenceEqual(new[]{first}),"Delete current");
            var row=table.ItemContainerGenerator.ContainerFromIndex(0) as Controls.DataGridRow;
            var box=Child<Controls.CheckBox>(row);
            Check(box!=null && box.IsEnabled,"Checkbox visible");
            typeof(Controls.CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(box,null);
            Check(first.Marked,"Row checkbox selected");
            table.SelectedItem=second;
            var preview=(Controls.Border)window.FindName("PreviewArea");
            preview.RaiseEvent(new Wpf.Input.MouseButtonEventArgs(Wpf.Input.Mouse.PrimaryDevice,0,Wpf.Input.MouseButton.Left){
                RoutedEvent=Wpf.UIElement.MouseLeftButtonDownEvent});
            Check(second.Marked,"Click preview");
            table.SelectedItem=last;
            Check(app.RemovalTargets().SequenceEqual(new[]{first,second}),"Marked files override focused row");
            foreach(var key in new[]{Wpf.Input.Key.Back,Wpf.Input.Key.Delete}) {
                var args=new Wpf.Input.KeyEventArgs(Wpf.Input.Keyboard.PrimaryDevice,Wpf.PresentationSource.FromVisual(table),0,key){
                    RoutedEvent=Wpf.Input.Keyboard.PreviewKeyDownEvent};
                ((Controls.TextBox)window.FindName("Context")).RaiseEvent(args);
                Check(!args.Handled,"Editing must not delete files");
                bool cancelled=false;
                window.Dispatcher.BeginInvoke(new Action(()=>{
                    var dialog=window.OwnedWindows.Cast<Wpf.Window>().Single();
                    cancelled=true;
                    dialog.DialogResult=false;
                }));
                table.RaiseEvent(new Wpf.Input.KeyEventArgs(Wpf.Input.Keyboard.PrimaryDevice,Wpf.PresentationSource.FromVisual(table),0,key){
                    RoutedEvent=Wpf.Input.Keyboard.PreviewKeyDownEvent});
                Check(cancelled && r.Rows.Count==3 && r.Rows.All(p=>File.Exists(p.File)),"Cancelled "+key);
            }
            if(Environment.GetEnvironmentVariable("TEST_RECYCLE")=="1") {
                app.SetDestination(dir);
                WaitFor(app.SaveCurrentReport(),window);
                window.Dispatcher.BeginInvoke(new Action(()=>{
                    var dialog=window.OwnedWindows.Cast<Wpf.Window>().Single();
                    var list=Child<Controls.ListBox>(dialog);
                    dialog.DialogResult=list!=null && list.Items.Cast<string>().SequenceEqual(new[]{first.File,second.File});
                }));
                var removal=app.RequestRemoval();
                while(!removal.IsCompleted) Pump(window);
                removal.GetAwaiter().GetResult();
                Check(!File.Exists(first.File) && !File.Exists(second.File) && File.Exists(last.File),"Only marked copies recycled");
                Check(r.Rows.Count==1 && r.AllFrames.Count==1 && table.Items.Count==1 && last.Reference==null && !last.DeletionPriority.HasValue,"No stale comparison");
                var stored=WorkFile.Load(Directory.GetFiles(dir,"*.framescout").Single()).Data;
                Check(stored.History.Count==2 && stored.History.All(h=>h.Recycled) &&
                    stored.History.Sum(h=>h.Bytes)==first.Size+second.Size,"Recycle history volume");
                foreach(string ext in new[]{"*.csv","*.xlsx"})
                    Check(WorkFile.Load(Directory.GetFiles(dir,ext).Single()).Data.Rows.Single().File==last.File,"Auto export after recycle");
                dir=Path.Combine(dir,"copy");
            }
            app.SetDestination(dir);
            var save=app.SaveCurrentReport();
            while(!save.IsCompleted) Pump(window);
            save.GetAwaiter().GetResult();
            var csv=Directory.GetFiles(dir,"*.csv").Single();
            Check(File.ReadAllLines(csv).Length==r.Rows.Count+1 && File.Exists(Path.ChangeExtension(csv,".xlsx")),"Updated reports");
            Console.WriteLine("Review PASS "+csv);
        }
        static void WaitFor(System.Threading.Tasks.Task task,Wpf.Window window)
        {
            while(!task.IsCompleted) Pump(window);
            task.GetAwaiter().GetResult();
        }
        static void TestResume(string root,Result sample,string original)
        {
            string dir=Path.Combine(root,"resume-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            foreach(var ext in new[]{".csv",".xlsx"}) {
                var previous=WorkFile.Load(original+ext);
                Check(previous.Data.Rows.Count==sample.Rows.Count && previous.Data.Rows.All(p=>p.Imported),"Old table "+ext);
                Check(previous.Data.Rows.Select(p=>p.File).SequenceEqual(sample.Rows.Select(p=>p.File)),"Imported file paths");
            }
            var group=new Result {Files=sample.Files,AllFrames=sample.Rows.Where(p=>!p.Error).ToList()};
            group.Rows.AddRange(sample.Rows.Take(2));
            var chosen=group.AllFrames.Last();
            var current=group.AllFrames[2];
            chosen.DeletionPriority=81;
            chosen.Score=4;
            chosen.Marked=true;
            group.AllFrames.First().Marked=true;
            string path=Path.Combine(dir,"session.framescout");
            new WorkFile { Data=group,All=true,Selected=current.File,Context="Семья & друзья",Every=true,
                 Sort="Name",Descending=true }.Save(path);
            var one=new App(dir);
            var win=one.Window;
            win.ShowInTaskbar=false;
            win.ShowActivated=false;
            win.Opacity=0;
            win.Show();
            WaitFor(one.OpenSaved(path),win);
            var table=(Controls.DataGrid)win.FindName("Rows");
            Check(table.Items.Count==group.AllFrames.Count && ((Photo)table.SelectedItem).File==current.File,"Selected and all frames");
            Check(one.RemovalTargets().Length==2,"Saved marks");
            table.SelectedItem=table.Items.Cast<Photo>().Single(p=>p.File==chosen.File);
            ((Controls.TextBox)win.FindName("Context")).Text="Новый текст & контекст";
            win.Close();
            var two=new App(dir);
            win=two.Window;
            win.ShowInTaskbar=false;
            win.ShowActivated=false;
            win.Opacity=0;
            win.Show();
            for(int i=0;i<5;i++) Pump(win);
            Render(two,Path.Combine(root,"welcome.png"),1150,770);
            var resume=(Controls.Button)win.FindName("Resume");
            Check(resume.IsVisible,"Resume available");
            resume.RaiseEvent(new Wpf.RoutedEventArgs(Controls.Button.ClickEvent));
            table=(Controls.DataGrid)win.FindName("Rows");
            for(int i=0;i<100 && table.SelectedItem==null;i++) Pump(win);
            for(int i=0;i<5;i++) Pump(win);
            var selected=table.SelectedItem as Photo;
            Check(selected!=null && selected.File==chosen.File && selected.DeletionPriority==81 && selected.Hash==chosen.Hash,"Resume selected frame");
            Check(two.RemovalTargets().Length==2 && selected.Marked,"Restored marks");
            Check(table.Items.SortDescriptions.First().Direction==System.ComponentModel.ListSortDirection.Descending,"Sort restored");
            Check(((Controls.TextBox)win.FindName("Context")).Text=="Новый текст & контекст","Auto-save on close");
            Render(two,Path.Combine(root,"resumed.png"),1150,770);
            win.Close();
            Console.WriteLine("Resume PASS");
        }
        static void TestSync(string root,string sample)
        {
            string dir=Directory.CreateDirectory(Path.Combine(root,"sync-"+Guid.NewGuid().ToString("N"))).FullName;
            string album=Directory.CreateDirectory(Path.Combine(dir,"album")).FullName;
            string a=Path.Combine(album,"a.png"), b=Path.Combine(album,"b.png"), c=Path.Combine(album,"c.png");
            File.Copy(sample,a);
            File.Copy(sample,b);
            var data=new Scanner(new Options{Folder=album,UseAI=false},CancellationToken.None,(i,n,m)=>{}).Run();
            Check(data.Items.Count()==2 && data.Duplicates==1 && data.Others.Count==1,"Quick catalog");
            var name=Reports.Save(dir,data);
            Reports.Adopt(name,data);
            Check(data.ExcelHash!="" && data.CsvHash!="","Adopt old generated report");
            string work=name+WorkFile.Extension;
            new WorkFile{Folder=album,Data=data,Selected=b}.Save(work);
            var ready=WorkFile.Load(work).Data;
            var initial=FolderCheck.Read(ready,CancellationToken.None);
            initial.Apply(ready);
            Check(initial.Pending.Count==0 && !initial.Modified && ready.Items.Count()==2,"Good shots already scanned");
            Check(FolderCheck.Offline(FileAttributes.Offline) && FolderCheck.Offline((FileAttributes)0x400000) &&
                  !FolderCheck.Offline(FileAttributes.Archive),"Cloud states");
            string absent=album+"-unplugged";
            Directory.Move(album,absent);
            var unavailable=FolderCheck.Read(ready,CancellationToken.None);
            unavailable.Apply(ready);
            Check(ready.History.Count==0 && unavailable.Blocked==2 && ready.Items.All(p=>!p.CanRecycle),"Unavailable album kept");
            Directory.Move(absent,album);
            var restored=FolderCheck.Read(ready,CancellationToken.None);
            restored.Apply(ready);
            Check(ready.Items.All(p=>p.CanRecycle),"Files available again");
            File.Move(a,Path.Combine(dir,"outside.png"));
            File.Copy(sample,c);
            var app=new App(dir);
            var win=app.Window;
            win.Opacity=0; win.ShowInTaskbar=false; win.ShowActivated=false; win.Show();
            WaitFor(app.OpenSaved(work),win);
            var r=WorkFile.Load(work).Data;
            Check(r.History.Count==1 && !r.History[0].Recycled && r.History[0].File==a &&
                  r.Files==1 && r.Rows.Single().Reference==null && !r.PendingExport,"External move and history");
            Check(((Controls.Button)win.FindName("ScanNew")).IsVisible,"Pending button");
            foreach(var ext in new[]{".csv",".xlsx"})
                Check(String.IsNullOrEmpty(WorkFile.Load(name+ext).Data.Rows.Single().Reference),"External move updates comparison");
            WaitFor(app.SyncFolder(true),win);
            r=WorkFile.Load(work).Data;
            Check(r.Files==2 && r.Items.Count()==2 && r.Rows.Single(p=>p.File==c).Reference==b &&
                  r.History.Count==1 && !r.PendingExport,"New file compared with previous set");
            Check(!((Controls.Button)win.FindName("ScanNew")).IsVisible,"Pending cleared");
            File.SetLastWriteTimeUtc(c,DateTime.UtcNow.AddMinutes(-4));
            WaitFor(app.SyncFolder(false),win);
            Check(!WorkFile.Load(work).Data.Rows.Single(p=>p.File==c).CanRecycle,"Changed file protected");
            WaitFor(app.SyncFolder(true),win);
            Check(WorkFile.Load(work).Data.Rows.Single(p=>p.File==c).CanRecycle,"Recheck changed file");
            File.Move(c,Path.Combine(dir,"moved.png"));
            using(File.Open(name+".xlsx",FileMode.Open,FileAccess.Read,FileShare.None))
                WaitFor(app.SyncFolder(false),win);
            Check(WorkFile.Load(work).Data.PendingExport,"Locked report waiting for retry");
            WaitFor(app.SyncFolder(false),win);
            Check(!WorkFile.Load(work).Data.PendingExport && WorkFile.Load(name+".xlsx").Data.Rows.Count==1,"Retry saved");
            File.AppendAllText(name+".csv","user edit");
            File.Move(b,Path.Combine(dir,"last.png"));
            WaitFor(app.SyncFolder(false),win);
            Check(File.ReadAllText(name+".csv").EndsWith("user edit") && WorkFile.Load(work).Data.PendingExport,"User edits protected");
            Check(WorkFile.Load(work).Data.History.Count==3,"No duplicate events");
            win.Close();
            Console.WriteLine("Folder sync PASS");
        }
        static void TestDownload(string root)
        {
            string dir=Directory.CreateDirectory(Path.Combine(root,"download-"+Guid.NewGuid().ToString("N"))).FullName;
            string target=Path.Combine(dir,"test.gguf"), part=target+".part";
            byte[] abc={97,98,99};
            const string digest="ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            bool stopped=false;
            try { ModelDownload.Save(new MemoryStream(abc),part,0,3,new CancellationToken(true),n=>{}); }
            catch(OperationCanceledException) { stopped=true; }
            Check(stopped && !File.Exists(target),"Cancel download");
            try { ModelDownload.Save(new MemoryStream(abc,0,2),part,0,3,CancellationToken.None,n=>{}); }
            catch(EndOfStreamException) {}
            Check(new FileInfo(part).Length==2 && !File.Exists(target),"Partial download");
            ModelDownload.Save(new MemoryStream(abc,2,1),part,2,3,CancellationToken.None,n=>{});
            ModelDownload.Publish(part,target,digest,CancellationToken.None);
            Check(File.ReadAllBytes(target).SequenceEqual(abc) && !File.Exists(part),"Resume and verify");
            File.WriteAllText(part,"bad");
            bool rejected=false;
            try { ModelDownload.Publish(part,target,digest,CancellationToken.None); }
            catch(InvalidDataException) { rejected=true; }
            Check(rejected && !File.Exists(part) && File.ReadAllBytes(target).SequenceEqual(abc),"Reject corrupt model");
            string original=Vision.DownloadDir, legacy=Vision.ExistingDir, engine=Vision.Root;
            string custom=Environment.GetEnvironmentVariable("PHOTOCHECK_MODEL");
            try {
                Environment.SetEnvironmentVariable("PHOTOCHECK_MODEL",null);
                Vision.DownloadDir=dir;
                Vision.Root=dir;
                Vision.ExistingDir=null;
                Directory.CreateDirectory(Path.Combine(dir,"engine"));
                File.WriteAllBytes(Path.Combine(dir,"engine","llama-server.exe"),new byte[0]);
                var app=new App(dir);
                var button=(Controls.Button)app.Window.FindName("GetModel");
                var ai=(Controls.CheckBox)app.Window.FindName("UseAI");
                Check(!Vision.Available && !ai.IsEnabled && ai.IsChecked==false && button.IsEnabled &&
                      ((Controls.StackPanel)app.Window.FindName("SetupAI")).Visibility==Wpf.Visibility.Visible,"First launch without Qwen");
                Render(app,Path.Combine(root,"download.png"),1150,770);
                app.Window.Close();
            } finally {
                Vision.Root=engine;
                Vision.ExistingDir=legacy;
                Vision.DownloadDir=original;
                Environment.SetEnvironmentVariable("PHOTOCHECK_MODEL",custom);
            }
            Console.WriteLine("Download PASS");
        }

        // Opt in with an existing verified pair. Use private temporary copies and
        // fetch the final MiB of each file, including a range past the 4 GiB mark.
        static void TestLiveDownload()
        {
            string existing=Vision.ModelDir, original=Vision.DownloadDir;
            Check(Vision.HasPair(existing),"Local Qwen required for TEST_DOWNLOAD");
            string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FrameScout-"+Guid.NewGuid().ToString("N"))).FullName;
            try {
                Vision.DownloadDir=dir;
                using(var pause=new CancellationTokenSource(TimeSpan.FromMinutes(1))) {
                    try { ModelDownload.Install(pause.Token,(n,verify)=>{if(n>0) pause.Cancel();}); }
                    catch(Exception) { if(!pause.IsCancellationRequested) throw; }
                    string start=Path.Combine(dir,Vision.ModelName+".part");
                    Check(File.Exists(start) && new FileInfo(start).Length>0 && !Vision.HasPair(dir),"Fresh download and pause");
                    File.Delete(start);
                }
                foreach(string name in new[]{Vision.ModelName,Vision.ProjectorName}) {
                    string partial=Path.Combine(dir,name+".part");
                    File.Copy(Path.Combine(existing,name),partial);
                    using(var file=File.OpenWrite(partial)) file.SetLength(file.Length-1048576);
                }
                using(var stop=new CancellationTokenSource(TimeSpan.FromMinutes(3)))
                    ModelDownload.Install(stop.Token,(n,verify)=>{
                        if(n<5627044256L-1048576) throw new IOException("Range ignored");
                        if(verify) Console.WriteLine("Verifying "+n);
                    });
                Check(Vision.HasPair(dir),"Live model download");
                Console.WriteLine("Hugging Face PASS");
            } finally {
                Vision.DownloadDir=original;
                foreach(string name in new[]{Vision.ModelName,Vision.ProjectorName,"download.lock"}) {
                    File.Delete(Path.Combine(dir,name));
                    File.Delete(Path.Combine(dir,name+".part"));
                }
                Directory.Delete(dir);
            }
        }
        [STAThread]
        public static void Main()
        {
            Vision.Root=Environment.CurrentDirectory;
            Check(Vision.ParsePriority("K9 0")==0 && Vision.ParsePriority("M0 100")==100,"Priority boundaries");
            foreach(var bad in new[]{"K8","K8 101","M0 -1","X0 x","Q9 99","A4 1.5"}) {
                bool refused=false;
                try { Vision.ParsePriority(bad); } catch(InvalidDataException) { refused=true; }
                Check(refused,"Invalid rating accepted: "+bad);
            }
            string root=Path.GetFullPath(".test"), folder=Path.Combine(root,"кадры");
            TestDownload(root);
            if(Environment.GetEnvironmentVariable("TEST_DOWNLOAD")=="1") TestLiveDownload();
            Fixtures(folder);
            if(Environment.GetEnvironmentVariable("TEST_RECYCLE")=="1")
                TestRecycle(root,Path.Combine(folder,"дом #1.png"));
            var opt=new Options {Folder=folder,Cache=Path.Combine(root,"cache"),UseAI=false};
            var sw=Stopwatch.StartNew();
            Action<int,int,string> log=(a,b,s)=>Console.WriteLine("{0:F2} {1}/{2} {3}",sw.Elapsed.TotalSeconds,a,b,s);
            var r=new Scanner(opt,CancellationToken.None,log).Run();
            foreach(var p in r.Rows) Console.WriteLine(p.Name+" "+p.Reason);
            Check(r.Files==8 && r.Duplicates==1 && r.Errors==1 && r.Groups==1,"File counts");
            Check(r.Rows.Any(p=>p.Flags.Contains("Возможно, размыто")) && r.Rows.Any(p=>p.Flags.Contains("Слишком темно")) && r.Rows.Any(p=>p.Flags.Contains("Пересвет")) && r.Rows.Any(p=>p.Flags.Contains("Мало деталей")),"Quality");
            opt.Recursive=false;
            Check(new Scanner(opt,CancellationToken.None,(a,b,c)=>{}).Run().Files==6,"Nonrecursive");
            opt.Recursive=true;
            bool stopped=false;
            try { new Scanner(opt,new CancellationToken(true),(a,b,c)=>{}).Run(); }
            catch(OperationCanceledException) { stopped=true; }
            Check(stopped,"Stop");
            var every=new Options { Folder=folder, Cache=opt.Cache, EveryFrame=true, Context="Иллюстрации для детской книги. Сохранять рисунки домов." };
            string engineRoot=Vision.Root;
            Result detailed;
            try {
                Vision.Root=Path.Combine(root,"missing-engine");
                detailed=new Scanner(every,CancellationToken.None,(a,b,c)=>{}).Run();
                Check(detailed.AllFrames.Count==7 && detailed.Evaluated==0 && detailed.Warning!="" && detailed.AllFrames.All(p=>!p.DeletionPriority.HasValue) &&
                      detailed.Rows.Count(p=>p.Flags.Contains("Нет оценки Qwen"))==7,"No silent fallback");
            } finally { Vision.Root=engineRoot; }
            if(Environment.GetEnvironmentVariable("TEST_AI")=="1") {
                opt.UseAI=true;
                opt.Context=Environment.GetEnvironmentVariable("TEST_CONTEXT")??"";
                sw.Restart();
                r=new Scanner(opt,CancellationToken.None,log).Run();
                foreach(var p in r.Rows) Console.WriteLine(p.Name+" "+p.Reason+" "+p.AI);
                Console.WriteLine("Elapsed {0:F2}, load {1:F2}, evaluated {2}, cache {3}",sw.Elapsed.TotalSeconds,r.LoadSeconds,r.Evaluated,r.Cached);
                Check(r.Warning=="" && r.Evaluated+r.Cached==3,"AI: "+r.Warning);
                sw.Restart();
                r=new Scanner(opt,CancellationToken.None,log).Run();
                Check(r.Cached==3 && r.LoadSeconds==0,"Cache");
                var large=Path.Combine(root,"series");
                Series(large);
                var detail=new Options{Folder=large,Cache=opt.Cache,Edge=704,UseAI=true,Context="Иллюстрации пейзажей"};
                sw.Restart();
                var full=new Scanner(detail,CancellationToken.None,log).Run();
                Console.WriteLine("12 MP: elapsed {0:F2}, load {1:F2}, evaluated {2}, cache {3}",sw.Elapsed.TotalSeconds,full.LoadSeconds,full.Evaluated,full.Cached);
                Check(full.Warning=="" && full.Groups==1 && full.Evaluated+full.Cached==4 && full.Rows.Count(p=>p.Reference!=null)==3,"4 frames: "+full.Warning);
                string cachePath=Path.Combine(opt.Cache,"ratings-v1.txt");
                var previous=File.ReadAllBytes(cachePath);
                for(int pass=1;pass<=2;pass++) {
                    int requests=0;
                    sw.Restart();
                    detailed=new Scanner(every,CancellationToken.None,(a,b,s)=>{
                        if(s.StartsWith("Оценка сюжета и лиц")) requests++;
                        log(a,b,s);
                    }).Run();
                    Console.WriteLine("Every frame, run {0}: {1:F2}s, load {2:F2}s, requests {3}, cache {4}",pass,sw.Elapsed.TotalSeconds,detailed.LoadSeconds,requests,detailed.Cached);
                    Check(detailed.Warning=="" && detailed.Files==8 && detailed.Errors==1 && detailed.Duplicates==1 && detailed.Groups==1,"Full scan: "+detailed.Warning);
                    Check(detailed.Evaluated==7 && detailed.Cached==0 && requests==7 && detailed.AllFrames.Count==7,"One inference per readable file");
                    Check(detailed.AllFrames.All(p=>!String.IsNullOrEmpty(p.AI) && !p.AI.Contains("без ИИ")),"No blank or duplicate skipped");
                    foreach(var p in detailed.AllFrames) Console.WriteLine(p.Name+" · "+p.AI+" · "+p.PriorityText);
                    Check(detailed.AllFrames.All(p=>p.DeletionPriority>=0 && p.DeletionPriority<=100),"Missing rating");
                    Check(detailed.Rows.SequenceEqual(detailed.Rows.OrderByDescending(p=>p.DeletionPriority)) &&
                          detailed.AllFrames.SequenceEqual(detailed.AllFrames.OrderByDescending(p=>p.DeletionPriority)),"Rating order");
                    Check(detailed.AllFrames.Where(p=>p.DeletionPriority>=40).All(p=>detailed.Rows.Contains(p)),"Review list");
                    Check(detailed.Rows.Any(p=>p.Flags.Contains("Точная копия") && p.Reference!=null && p.AI!=null),"Duplicate still linked");
                    Check(File.ReadAllBytes(cachePath).SequenceEqual(previous),"Quick cache unchanged");
                }
                Console.WriteLine(Reports.Save(root,detailed));
                string added=Path.Combine(root,"added.png");
                File.Copy(Path.Combine(folder,"дом #1.png"),added,true);
                var previousRatings=detailed.AllFrames.Select(p=>p.DeletionPriority).ToArray();
                var extra=new Scanner(every,CancellationToken.None,log).Run(
                    new System.Collections.Generic.List<string>{added},detailed.Items);
                Check(extra.Evaluated==1 && extra.Duplicates==1 && extra.Files==1 && extra.Warning=="","Incremental Qwen");
                Check(previousRatings.SequenceEqual(detailed.AllFrames.Select(p=>p.DeletionPriority)),"Old ratings preserved");
                Console.WriteLine("Incremental Qwen PASS");
            }
            var file=Reports.Save(root,r);
            Console.WriteLine(file);
            var app=new App(Path.Combine(root,"state",Guid.NewGuid().ToString("N")));
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var window=app.Window;
            window.ShowInTaskbar=false;
            window.Opacity=0;
            window.ShowActivated=false;
            window.Show();
            window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var everyBox=(System.Windows.Controls.CheckBox)window.FindName("EveryFrame");
            var showAll=(System.Windows.Controls.CheckBox)window.FindName("ShowAll");
            var table=(System.Windows.Controls.DataGrid)window.FindName("Rows");
            var detailBox=(System.Windows.Controls.CheckBox)window.FindName("Detail");
            Check(everyBox.IsChecked==false && detailBox.IsVisible,"Original mode by default");
            detailBox.IsChecked=true;
            everyBox.IsChecked=true;
            Check(!detailBox.IsVisible,"Full mode fixes detail level");
            app.Present(detailed,file);
            Check(table.Columns[2].Visibility==System.Windows.Visibility.Visible,"Priority column");
            showAll.IsChecked=true;
            for(int i=0;i<10;i++) Pump(window);
            Check(showAll.IsVisible && table.Items.Count==7 && table.ItemsSource==detailed.AllFrames,"All readable frames");
            ((Controls.TextBox)window.FindName("Source")).Text=@"D:\Фото\Иллюстрации";
            table.SelectedItem=detailed.AllFrames.First(p=>p.Name=="дубль.png");
            table.ScrollIntoView(table.SelectedItem);
            for(int i=0;i<10;i++) Pump(window);
            Render(app,Path.Combine(root,"every.png"),1150,770);
            showAll.IsChecked=false;
            Check(table.ItemsSource==detailed.Rows,"Return to flagged results");
            everyBox.IsChecked=false;
            Check(detailBox.IsVisible && detailBox.IsChecked==true,"Restore quick options");
            detailBox.IsChecked=false;
            app.Present(new Result(),null);
            Check(table.Columns[2].Visibility==System.Windows.Visibility.Collapsed,"No priority column for quick mode");
            Check(!showAll.IsVisible,"Quick results unchanged");
            Render(app,Path.Combine(root,"ui.png"),1130,730);
            // Keep the sample screenshot independent of the local checkout path.
            ((System.Windows.Controls.TextBox)window.FindName("Source")).Text=@"D:\Фото\Иллюстрации";
            app.Present(r,file);
            table.SelectedItem=r.Rows.First(p=>p.Flags.Contains("Похожий кадр"));
            table.ScrollIntoView(table.SelectedItem);
            for(int i=0;i<20;i++) Pump(window);
            Render(app,Path.Combine(root,"results.png"),1150,770);
            Check(((System.Windows.Controls.Image)window.FindName("PhotoPreview")).Source!=null,"Preview");
            ((System.Windows.Controls.Button)window.FindName("Compare")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for(int i=0;i<10;i++) Pump(window);
            Check(((System.Windows.Controls.TextBlock)window.FindName("FileName")).Text=="дом #1.png","Comparison");
            Check(app.RemovalTargets().Length==0,"No deletion while comparing");
            TestReview(app,root,Path.Combine(folder,"дом #1.png"));
            var dest=Path.Combine(root,"export",Guid.NewGuid().ToString("N"));
            app.SetDestination(dest);
            ((System.Windows.Controls.TextBox)window.FindName("Source")).Text=folder;
            ((System.Windows.Controls.CheckBox)window.FindName("UseAI")).IsChecked=false;
            var operation=app.Scan();
            while(!operation.IsCompleted) Pump(window);
            operation.GetAwaiter().GetResult();
            Check(table.Items.Count==7 && Directory.GetFiles(dest,"*.csv").Length==1 && Directory.GetFiles(dest,"*.xlsx").Length==1,"GUI scan and reports");
            Check(Directory.GetFiles(dest,"*.framescout").Length==1,"Session created with report");
            window.Close();
            TestResume(root,r,file);
            TestSync(root,Path.Combine(folder,"дом #1.png"));
            Console.WriteLine("PASS");
        }
    }
}
