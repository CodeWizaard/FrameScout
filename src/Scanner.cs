using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Linq;

namespace FrameScout
{
    sealed class Photo : System.ComponentModel.INotifyPropertyChanged
    {
        bool marked;
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        public string Blocked="";
        public long Modified;
        public bool CanRecycle { get { return !Error && Blocked=="" && (!String.IsNullOrEmpty(Hash) || (Imported && Size>0)); } }
        public bool Imported;
        public bool Marked {
            get { return marked; }
            set {
                if(value==marked || (value && !CanRecycle)) return;
                marked=value;
                var handler=PropertyChanged;
                if(handler!=null) handler(this,new System.ComponentModel.PropertyChangedEventArgs("Marked"));
            }
        }
        public string File { get; set; }
        public string Name { get { return Path.GetFileName(File); } }
        public string Reason { get { return (Blocked==""?"":Blocked+" · ")+String.Join(" · ",Flags); } }
        public string Reference { get; set; }
        public string AI { get; set; }
        public int? DeletionPriority { get; set; }
        public string PriorityLabel {
            get {
                if(!DeletionPriority.HasValue) return "";
                if(Score<0) return "Оценка спорная";
                return DeletionPriority>=80?"Кандидат на удаление":DeletionPriority>=40?"Проверить вручную":"Скорее сохранить";
            }
        }
        public string PriorityText { get { return DeletionPriority.HasValue?DeletionPriority+" / 100 · "+PriorityLabel:""; } }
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
        public bool Recursive=true,UseAI=true,EveryFrame;
        public int Edge=448;
    }
    sealed partial class Result
    {
        public readonly List<Photo> Rows=new List<Photo>();
        public List<Photo> AllFrames;
        public int Files,Errors,Duplicates,Cached,Evaluated,Groups;
        public double LoadSeconds;
        public string Warning="";

        public void RemoveRecycled(HashSet<Photo> moved)
        {
            foreach(var p in moved) History.Add(new HistoryEntry(p,true));
            Drop(moved);
            InvalidateReferences(new HashSet<string>(moved.Select(p=>p.File),StringComparer.OrdinalIgnoreCase));
            Recount();
        }
        internal void Drop(HashSet<Photo> moved)
        {
            Rows.RemoveAll(moved.Contains);
            Others.RemoveAll(moved.Contains);
            if(AllFrames!=null) AllFrames.RemoveAll(moved.Contains);
            Files=Math.Max(0,Files-moved.Count);
        }
        internal void InvalidateReferences(HashSet<string> paths)
        {
            foreach(var p in Items) {
                if(p.Reference==null || !paths.Contains(p.Reference)) continue;
                p.Reference=null;
                if(p.Flags.Remove("Точная копия")) {
                    // The duplicate recommendation depended on a copy that no longer exists here.
                    p.DeletionPriority=null;
                    p.AI="Нужна повторная проверка";
                }
                p.Flags.Remove("Похожий кадр");
                p.Marked=false;
                p.Flags.Add("Кадр для сравнения отсутствует или изменён");
            }
        }
    }
    sealed class Scanner
    {
        readonly Options opt;
        readonly CancellationToken token;
        readonly Action<int,int,string> update;
        readonly Result result=new Result();
        static readonly HashSet<string> Ext=new HashSet<string>(".jpg .jpeg .jpe .jfif .png .bmp .tif .tiff .webp .heic .heif .avif .gif".Split(' '),StringComparer.OrdinalIgnoreCase);
        public static bool IsImage(string path) { return Ext.Contains(Path.GetExtension(path)); }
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

        void EvaluateEveryFrame(List<Photo> frames)
        {
            string firstError=null;
            bool available=true;
            // A separate request per file, including exact copies, without reading or writing ratings.
            using(var vision=new Vision(opt.Cache,opt.Context,704,token,false)) {
                for(int index=0;index<frames.Count;index++) {
                    token.ThrowIfCancellationRequested();
                    var frame=frames[index];
                    if(available) {
                        try {
                            var codes=vision.Rate(new List<Photo>{frame},message=>update(index,frames.Count,message));
                            frame.Apply(codes[0],!String.IsNullOrWhiteSpace(opt.Context));
                            if(frame.Score<0) frame.Flags.Add("Неоднозначная оценка Qwen");
                        } catch(Exception e) {
                            token.ThrowIfCancellationRequested();
                            if(firstError==null) firstError=frame.Name+" · "+e.Message;
                            // A bad image or malformed answer must not skip the next file.
                            available=vision.Ready;
                        }
                    }
                    if(frame.AI==null) {
                        frame.AI="Нет оценки Qwen";
                        frame.Flags.Add(frame.AI);
                    }
                    update(index+1,frames.Count,"Qwen · оценено "+vision.Evaluated+" из "+frames.Count);
                }
                result.Evaluated=vision.Evaluated;
                result.LoadSeconds=vision.LoadSeconds;
            }
            if(firstError!=null)
                result.Warning="Qwen оценил "+result.Evaluated+" из "+frames.Count+" читаемых снимков. Файлы без оценки отмечены в таблице. Первая ошибка · "+firstError;
        }

        public Result Run(List<string> selected=null,IEnumerable<Photo> previous=null)
        {
            update(0,0,"Поиск фотографий…");
            var files=selected??ListFiles();
            result.Source=Path.GetFullPath(opt.Folder);
            result.Subfolders=opt.Recursive;
            result.Complete=selected==null;
            result.Files=files.Count;
            bool every=opt.UseAI && opt.EveryFrame;
            var frames=new List<Photo>();
            int i=0;
            foreach(string path in files) {
                token.ThrowIfCancellationRequested();
                update(i++,files.Count,"Качество · "+Path.GetFileName(path));
                var p=new Photo { File=path };
                try {
                    if(FolderCheck.Offline(File.GetAttributes(path))) {
                        p.Error=true; p.Blocked=FolderCheck.Unavailable;
                        p.Flags.Add("Нужна локальная копия");
                        result.Rows.Add(p); result.Errors++;
                        continue;
                    }
                    p.Modified=File.GetLastWriteTimeUtc(path).Ticks;
                    Images.Analyze(p);
                }
                catch(Exception e) {
                    Error(path,"Не удалось прочитать. Проверьте файл и кодек. "+e.Message);
                    continue;
                }
                frames.Add(p);
            }
            var hashes=new Dictionary<string,Photo>();
            if(previous!=null)
                foreach(var old in previous)
                    if(!old.Error && old.Blocked=="" && !String.IsNullOrEmpty(old.Hash) && !hashes.ContainsKey(old.Hash))
                        hashes.Add(old.Hash,old);
            foreach(var p in frames) {
                Photo first;
                if(hashes.TryGetValue(p.Hash,out first)) p.Reference=first.File;
                else hashes.Add(p.Hash,p);
            }
            if(every) {
                EvaluateEveryFrame(frames);
                result.AllFrames=frames;
            }
            var unique=new List<Photo>();
            foreach(var p in frames) {
                token.ThrowIfCancellationRequested();
                if(p.Reference!=null) {
                    p.Flags.Add("Точная копия");
                    result.Rows.Add(p);
                    result.Duplicates++;
                } else {
                    if (p.Entropy<0.01 && p.Sharp<1) {
                        if(!every) p.AI="Однотонный фон · без ИИ";
                        else if(p.Flags.Count==0) p.Flags.Add("Однотонный фон");
                        result.Rows.Add(p);
                    } else unique.Add(p);
                }
            }
            update(0,0,"Сравнение похожих кадров…");
            var groups=Group(unique);
            int done=0;
            bool active=opt.UseAI && !every;
            using(var vision=active?new Vision(opt.Cache,opt.Context,opt.Edge,token,true):null) {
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
                        if(p.Flags.Count==0 && p.DeletionPriority>=40) p.Flags.Add("Проверить по рейтингу Qwen");
                        if(p.Flags.Count!=0) result.Rows.Add(p);
                    }
                }
                if(vision!=null) {
                    result.Cached=vision.Cached; result.Evaluated=vision.Evaluated; result.LoadSeconds=vision.LoadSeconds;
                    if(vision.CacheError) result.Warning+=" Кэш оценок недоступен.";
                }
            }
            token.ThrowIfCancellationRequested();
            if(!every) result.Others.AddRange(frames.Except(result.Rows));
            result.Sort();
            update(files.Count,files.Count,"Проверка завершена");
            return result;
        }
    }
}
