using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Diagnostics;
using System.Linq;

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
        [STAThread]
        public static void Main()
        {
            Vision.Root=Environment.CurrentDirectory;
            string root=Path.GetFullPath(".test"), folder=Path.Combine(root,"кадры");
            Fixtures(folder);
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
            }
            var file=Reports.Save(root,r);
            Console.WriteLine(file);
            var app=new App();
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var window=app.Window;
            window.ShowInTaskbar=false;
            window.Opacity=0;
            window.ShowActivated=false;
            window.Show();
            window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Render(app,Path.Combine(root,"ui.png"),1130,730);
            // Keep the sample screenshot independent of the local checkout path.
            ((System.Windows.Controls.TextBox)window.FindName("Source")).Text=@"D:\Фото\Иллюстрации";
            app.Present(r,file);
            var table=(System.Windows.Controls.DataGrid)window.FindName("Rows");
            table.SelectedItem=r.Rows.First(p=>p.Flags.Contains("Похожий кадр"));
            table.ScrollIntoView(table.SelectedItem);
            for(int i=0;i<20;i++) Pump(window);
            Render(app,Path.Combine(root,"results.png"),1150,770);
            Check(((System.Windows.Controls.Image)window.FindName("PhotoPreview")).Source!=null,"Preview");
            ((System.Windows.Controls.Button)window.FindName("Compare")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for(int i=0;i<10;i++) Pump(window);
            Check(((System.Windows.Controls.TextBlock)window.FindName("FileName")).Text=="дом #1.png","Comparison");
            var dest=Path.Combine(root,"export",Guid.NewGuid().ToString("N"));
            app.SetDestination(dest);
            ((System.Windows.Controls.TextBox)window.FindName("Source")).Text=folder;
            ((System.Windows.Controls.CheckBox)window.FindName("UseAI")).IsChecked=false;
            var operation=app.Scan();
            while(!operation.IsCompleted) Pump(window);
            operation.GetAwaiter().GetResult();
            Check(table.Items.Count==7 && Directory.GetFiles(dest,"*.csv").Length==1 && Directory.GetFiles(dest,"*.xlsx").Length==1,"GUI scan and reports");
            window.Close();
            Console.WriteLine("PASS");
        }
    }
}
