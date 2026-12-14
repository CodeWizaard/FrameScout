using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FrameScout
{
    static class Images
    {
        public static BitmapSource Read(string file,int edge,Photo p=null)
        {
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if (p!=null) {
                    p.Size=f.Length;
                    using (var sha=SHA256.Create()) p.Hash=Convert.ToBase64String(sha.ComputeHash(f));
                    f.Position=0;
                }
                var frame=BitmapFrame.Create(f,BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                int w=frame.PixelWidth,h=frame.PixelHeight,orientation=1;
                if (w<1 || h<1 || (long)w*h>160000000) throw new InvalidDataException("Проверьте размеры изображения (лимит 160 Мп).");
                try {
                    var md=frame.Metadata as BitmapMetadata;
                    if (md!=null) orientation=Convert.ToInt32(md.GetQuery("/app1/ifd/{ushort=274}") ?? md.GetQuery("/ifd/{ushort=274}") ?? 1);
                } catch (Exception) { orientation=1; }
                if (p!=null) { p.Width=orientation>=5?h:w; p.Height=orientation>=5?w:h; }
                f.Position=0;
                var img=new BitmapImage();
                img.BeginInit();
                img.CacheOption=BitmapCacheOption.OnLoad;
                img.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                img.StreamSource=f;
                if (Math.Max(w,h)>edge) {
                    if (w>=h) img.DecodePixelWidth=edge; else img.DecodePixelHeight=edge;
                }
                img.EndInit();
                BitmapSource result=img;
                if (orientation>=2 && orientation<=8) {
                    var t=new TransformGroup();
                    if (orientation==2 || orientation==4 || orientation==5 || orientation==7) t.Children.Add(new ScaleTransform(-1,1));
                    if (orientation==3 || orientation==4) t.Children.Add(new RotateTransform(180));
                    if (orientation==5 || orientation==8) t.Children.Add(new RotateTransform(270));
                    if (orientation==6 || orientation==7) t.Children.Add(new RotateTransform(90));
                    result=new TransformedBitmap(img,t);
                }
                result.Freeze();
                return result;
            }
        }
        public static string ForModel(Photo p,int edge)
        {
            var encoder=new JpegBitmapEncoder {QualityLevel=90};
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(Read(p.File,edge),PixelFormats.Bgr24,null,0)));
            using(var stream=new MemoryStream()) {
                encoder.Save(stream);
                return Convert.ToBase64String(stream.ToArray());
            }
        }
        public static void Analyze(Photo p)
        {
            var image=new FormatConvertedBitmap(Read(p.File,900,p),PixelFormats.Bgr24,null,0);
            int w=image.PixelWidth,h=image.PixelHeight,n=w*h;
            var rgb=new byte[3*n];
            image.CopyPixels(rgb,3*w,0);
            var y=new byte[n];
            var hist=new int[64];
            var blocks=new int[256];
            var count=new int[256];
            int dark=0,light=0,total=0;
            for (int i=0;i<n;++i) {
                int v=(29*rgb[i*3]+150*rgb[i*3+1]+77*rgb[i*3+2])>>8;
                p.Red+=rgb[i*3+2]; p.Blue+=rgb[i*3];
                y[i]=(byte)v;
                total+=v;
                hist[v>>2]++;
                if(v<24) dark++;
                if(v>236) light++;
                int b=(i/w*16/h)*16 + (i%w)*16/w;
                blocks[b]+=v; count[b]++;
            }
            p.Red/=n; p.Blue/=n;
            p.Brightness=(double)total/n;
            for(int i=0;i<256;i++) p.Grid[i]=(byte)(blocks[i]/Math.Max(1,count[i]));
            for(int i=0;i<64;i++) {
                int x=i%8*2, j=i/8*32+x;
                if(p.Grid[j]+p.Grid[j+16]>p.Grid[j+1]+p.Grid[j+17]) p.Fingerprint|=1UL<<i;
                if(hist[i]!=0) {
                    double prob=(double)hist[i]/n;
                    p.Entropy-=prob*Math.Log(prob,2);
                }
            }
            // Use the sharpest few tiles to avoid penalizing blurred portrait backgrounds.
            var energy=new double[64];
            var samples=new int[64];
            for(int row=1;row<h-1;++row) for(int col=1;col<w-1;++col) {
                int i=row*w+col;
                int lap=4*y[i]-y[i-1]-y[i+1]-y[i-w]-y[i+w];
                int block=(row*8/h)*8 + col*8/w;
                energy[block]+=lap*lap; samples[block]++;
            }
            p.Sharp=energy.Select((v,i)=>v/Math.Max(1,samples[i])).OrderByDescending(x=>x).Take(4).Average();
            if(p.Brightness<34 || dark>n*.78) p.Flags.Add("Слишком темно");
            if(p.Brightness>228 || light>n*.82) p.Flags.Add("Пересвет");
            if(p.Entropy<1.1 || (p.Entropy<1.8 && p.Sharp<90) || (p.Entropy<3.1 && p.Sharp<12)) p.Flags.Add("Мало деталей");
            if(Math.Min(w,h)>=96 && p.Sharp<24 && p.Entropy>=1.8) p.Flags.Add("Возможно, размыто");
            if(Math.Min(p.Width,p.Height)<240) p.Flags.Add("Низкое разрешение");
        }
        public static bool Similar(Photo a, Photo b)
        {
            if (Math.Abs((double)a.Width*b.Height/a.Height/b.Width-1)>.07 || Math.Abs(a.Brightness-b.Brightness)>24 ||
                Math.Abs(a.Red-b.Red)+Math.Abs(a.Blue-b.Blue)>52) return false;
            ulong x=a.Fingerprint^b.Fingerprint;
            int bits=0;
            while(x!=0) { x&=x-1; bits++; }
            int delta=0;
            for(int i=0;i<256;i++) delta+=Math.Abs(a.Grid[i]-b.Grid[i]);
            return delta<256*7 || (bits<=13 && delta<256*17);
        }
    }
}
