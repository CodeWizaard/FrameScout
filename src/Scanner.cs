using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Linq;

namespace FrameScout
{
    sealed class Photo
    {
        public string File { get; set; }
        public string Name { get { return Path.GetFileName(File); } }
        public string Reason { get { return String.Join(" · ",Flags); } }
        public string Reference { get; set; }
        public string AI { get; set; }
        public string Resolution { get { return Width==0?"":Width+" × "+Height; } }
        public string Hash;
        public long Size;
        public int Width,Height,Red,Blue,Score=-1;
        public bool Error;
        public double Sharp,Entropy,Brightness;
        public ulong Fingerprint;
        public readonly byte[] Grid=new byte[256];
        public readonly List<string> Flags=new List<string>();
        public double Rank {
            get {
                return Score*10 - Flags.Count*17 + Math.Min(6,Math.Log(1+Sharp)) +
                    Math.Min(4,Width*(double)Height/3000000) - Math.Abs(128-Brightness)/40;
            }
        }
        public void Apply(string code, bool hasContext)
        {
            if((code[0]=='D' && Brightness>165) || (code[0]=='L' && Brightness<90) || (code[0]=='X' && !hasContext)) {
                AI="Оценка неоднозначна";
                return;
            }
            Score=code[1]-'0';
            string label;
            switch(code[0]) {
                case 'E': label="Возможно, закрыты глаза"; break;
                case 'P': label="Неудачная поза или мимика"; break;
                case 'M': label="Нет явного сюжета"; break;
                case 'C': label="Объект перекрыт или обрезан"; break;
                case 'B': label="Размыт главный объект"; break;
                case 'D': label="Слишком темно"; break;
                case 'L': label="Пересвет"; break;
                case 'X': label="Не соответствует задаче"; break;
                case 'A':
                    Flags.RemoveAll(f=>f!="Низкое разрешение");
                    AI="Ценный кадр · "+Score+"/9";
                    return;
                default: AI="Без замечаний · "+Score+"/9"; return;
            }
            AI=label+" · "+Score+"/9";
            if(!Flags.Contains(label)) Flags.Insert(0,label);
        }
    }

    sealed class Options
    {
        public string Folder,Cache,Context="";
        public bool Recursive=true,UseAI=true;
        public int Edge=448;
    }
    sealed class Result
    {
        public readonly List<Photo> Rows=new List<Photo>();
        public int Files,Errors,Duplicates,Cached,Evaluated,Groups;
        public double LoadSeconds;
        public string Warning="";
    }
    sealed class Scanner
    {
        readonly Options opt;
        readonly CancellationToken token;
        readonly Action<int,int,string> update;
        readonly Result result=new Result();
        static readonly HashSet<string> Ext=new HashSet<string>(".jpg .jpeg .jpe .jfif .png .bmp .tif .tiff .webp .heic .heif .avif .gif".Split(' '),StringComparer.OrdinalIgnoreCase);
        public Scanner(Options opt,CancellationToken token,Action<int,int,string> update)
        {
            this.opt=opt; this.token=token; this.update=update;
        }
        void Error(string file,string message)
        {
            var p=new Photo {File=file,Error=true};
            p.Flags.Add(message);
            result.Rows.Add(p);
            result.Errors++;
        }
        List<string> ListFiles()
        {
            var paths=new List<string>();
            var stack=new Stack<string>();
            stack.Push(opt.Folder);
            while(stack.Count>0) {
                token.ThrowIfCancellationRequested();
                string folder=stack.Pop();
                try {
                    foreach(var f in new DirectoryInfo(folder).EnumerateFileSystemInfos()) {
                        token.ThrowIfCancellationRequested();
                        if((f.Attributes&FileAttributes.Directory)!=0) {
                            if(opt.Recursive && (f.Attributes&FileAttributes.ReparsePoint)==0) stack.Push(f.FullName);
                        } else if(Ext.Contains(f.Extension)) paths.Add(f.FullName);
                    }
                } catch(IOException e) { Error(folder,"Ошибка обхода папки. "+e.Message); }
                  catch(UnauthorizedAccessException e) { Error(folder,"Нет доступа. "+e.Message); }
            }
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        // Match nearby shots and search the whole collection by eight bands of a difference hash.
        List<List<Photo>> Group(List<Photo> photos)
        {
            var groups=new List<List<Photo>>();
            var index=new Dictionary<int,List<Photo>>();
            var owners=new Dictionary<Photo,List<Photo>>();
            for(int i=0;i<photos.Count;i++) {
                token.ThrowIfCancellationRequested();
                var p=photos[i];
                List<Photo> group=null;
                for(int j=i-1;j>=0 && j>=i-16 && group==null;j--)
                    if(Images.Similar(p,owners[photos[j]][0])) group=owners[photos[j]];
                for(int b=0;b<8 && group==null;b++) {
                    int key=b*256+(int)((p.Fingerprint>>(b*8))&255);
                    List<Photo> bucket;
                    if(index.TryGetValue(key,out bucket))
                        for(int j=bucket.Count-1;j>=0 && j>=bucket.Count-40;j--)
                            if(Images.Similar(p,bucket[j])) {group=owners[bucket[j]];break;}
                }
                if(group==null) {
                    group=new List<Photo>();
                    groups.Add(group);
                    for(int b=0;b<8;b++) {
                        int key=b*256+(int)((p.Fingerprint>>(b*8))&255);
                        if(!index.ContainsKey(key)) index[key]=new List<Photo>();
                        index[key].Add(p);
                    }
                }
                group.Add(p);
                owners[p]=group;
            }
            return groups;
        }

        public Result Run()
        {
            update(0,0,"Поиск фотографий…");
            var files=ListFiles();
            result.Files=files.Count;
            var unique=new List<Photo>();
            var hashes=new Dictionary<string,Photo>();
            int i=0;
            foreach(string path in files) {
                token.ThrowIfCancellationRequested();
                update(i++,files.Count,"Качество · "+Path.GetFileName(path));
                var p=new Photo { File=path };
                try { Images.Analyze(p); }
                catch(Exception e) {
                    Error(path,"Не удалось прочитать. Проверьте файл и кодек. "+e.Message);
                    continue;
                }
                Photo first;
                if(hashes.TryGetValue(p.Hash,out first)) {
                    p.Reference=first.File;
                    p.Flags.Add("Точная копия");
                    result.Rows.Add(p);
                    result.Duplicates++;
                } else {
                    hashes.Add(p.Hash,p);
                    if (p.Entropy<0.01 && p.Sharp<1) {
                        p.AI="Однотонный фон · без ИИ";
                        result.Rows.Add(p);
                    } else unique.Add(p);
                }
            }
            update(0,0,"Сравнение похожих кадров…");
            var groups=Group(unique);
            int done=0;
            bool active=opt.UseAI;
            using(var vision=new Vision(opt.Cache,opt.Context,opt.Edge,token,opt.UseAI)) {
                foreach(var group in groups) {
                    token.ThrowIfCancellationRequested();
                    if(group.Count>1) result.Groups++;
                    for(int pos=0;pos<group.Count && active;pos+=4) {
                        var batch=group.GetRange(pos,Math.Min(4,group.Count-pos));
                        try {
                            var codes=vision.Rate(batch,s=>update(done,unique.Count,s));
                            for(int k=0;k<codes.Length;k++) batch[k].Apply(codes[k],!String.IsNullOrWhiteSpace(opt.Context));
                            done+=batch.Count;
                            update(done,unique.Count,"Оценено с ИИ · "+done+" из "+unique.Count);
                        } catch(Exception e) {
                            token.ThrowIfCancellationRequested();
                            result.Warning="ИИ оценил "+done+" из "+unique.Count+". Для остальных выполнена только базовая проверка. "+e.Message;
                            active=false;
                        }
                    }
                    var best=group.OrderByDescending(p=>p.Rank).First();
                    foreach(var p in group) {
                        if(p!=best) {
                            p.Flags.Add("Похожий кадр");
                            p.Reference=best.File;
                        }
                        if(p.Flags.Count!=0) result.Rows.Add(p);
                    }
                }
                result.Cached=vision.Cached; result.Evaluated=vision.Evaluated; result.LoadSeconds=vision.LoadSeconds;
                if(vision.CacheError) result.Warning+=" Кэш оценок недоступен.";
            }
            token.ThrowIfCancellationRequested();
            result.Rows.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.File,b.File));
            update(files.Count,files.Count,"Проверка завершена");
            return result;
        }
    }
}
