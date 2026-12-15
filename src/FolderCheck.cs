using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace FrameScout
{
    sealed class HistoryEntry
    {
        public string File {get;set;}
        public long Bytes {get;set;}
        public DateTime When {get;set;}
        public bool Recycled {get;set;}
        public string Action {get{return Recycled?"В Корзину":"Не найден";}}
        public string Volume {get{return Result.Volume(Bytes);}}
        public HistoryEntry() {}
        public HistoryEntry(Photo p,bool recycled)
        {
            File=p.File; Bytes=p.Size; When=DateTime.UtcNow; Recycled=recycled;
        }
        public string Time {get{return When.ToLocalTime().ToString("dd.MM.yyyy  HH:mm");}}
    }

    sealed partial class Result
    {
        public string Source="";
        public bool Subfolders=true,Complete,PendingExport;
        public string ExcelHash="",CsvHash="";
        public readonly List<HistoryEntry> History=new List<HistoryEntry>();
        // The quick report omits good shots. Retain their identities for the next comparison.
        public readonly List<Photo> Others=new List<Photo>();
        public IEnumerable<Photo> Items {
            get { return AllFrames==null?Rows.Concat(Others):AllFrames.Concat(Rows.Where(p=>p.Error)); }
        }
        public static string Volume(long bytes)
        {
            return bytes>=1000000000?(bytes/1e9).ToString("0.##")+" ГБ":
                bytes>=1000000?(bytes/1e6).ToString("0.##")+" МБ":bytes>=1000?(bytes/1e3).ToString("0.#")+" КБ":bytes+" Б";
        }
        public void Sort()
        {
            Comparison<Photo> order=(a,b)=>{
                int diff=Nullable.Compare(b.DeletionPriority,a.DeletionPriority);
                return diff!=0?diff:StringComparer.OrdinalIgnoreCase.Compare(a.File,b.File);
            };
            Rows.Sort(order);
            if(AllFrames!=null) AllFrames.Sort(order);
        }
        public void Recount()
        {
            Errors=Rows.Count(p=>p.Error);
            Duplicates=Rows.Count(p=>p.Flags.Contains("Точная копия"));
            if(Complete) Files=Items.Count(p=>Scanner.IsImage(p.File));
            if(AllFrames!=null) Evaluated=AllFrames.Count(p=>p.DeletionPriority.HasValue);
        }
        public void Merge(Result extra)
        {
            var paths=new HashSet<string>(extra.Items.Select(p=>p.File),StringComparer.OrdinalIgnoreCase);
            Drop(new HashSet<Photo>(Items.Where(p=>paths.Contains(p.File))));
            Rows.AddRange(extra.Rows);
            if(AllFrames!=null) AllFrames.AddRange(extra.Items.Where(p=>!p.Error));
            else Others.AddRange(extra.Others);
            Files+=extra.Files; Evaluated+=extra.Evaluated; Cached+=extra.Cached;
            Warning=extra.Warning;
            Sort(); Recount();
        }
    }

    // Enumerate only metadata. A missing path is conclusive only after its parent
    // has been listed successfully. Never interpret a failed cloud lookup as a deletion.
    sealed class FolderCheck
    {
        public const string Unavailable="Временно недоступен";
        const string Changed="Файл изменился";
        static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        readonly Dictionary<string,FileInfo> files=new Dictionary<string,FileInfo>(Paths);
        readonly HashSet<string> listed=new HashSet<string>(Paths);
        public readonly List<string> Pending=new List<string>();
        public int Missing,Blocked,Skipped;
        public bool Modified;
        public static bool Offline(FileAttributes attributes)
        {
            // OFFLINE, RECALL_ON_OPEN, RECALL_ON_DATA_ACCESS.
            return ((int)attributes & (0x1000|0x40000|0x400000))!=0;
        }
        public static bool Local(string path)
        {
            return !String.IsNullOrEmpty(path) && path.Length>=3 && Char.IsLetter(path[0]) &&
                path[1]==':' && path[2]=='\\' && path.IndexOf(':',2)<0;
        }
        static string Normal(string dir) { return Path.GetFullPath(dir).TrimEnd('\\'); }
        void List(string root,bool recursive,CancellationToken token)
        {
            var stack=new Stack<string>();
            stack.Push(root);
            while(stack.Count>0) {
                token.ThrowIfCancellationRequested();
                string path=stack.Pop();
                try {
                    var directory=new DirectoryInfo(path);
                    if(!directory.Exists || Offline(directory.Attributes)) { Skipped++; continue; }
                    foreach(var item in directory.EnumerateFileSystemInfos()) {
                        token.ThrowIfCancellationRequested();
                        var file=item as FileInfo;
                        if(file!=null) {
                            if(Scanner.IsImage(file.Name)) files[file.FullName]=file;
                        } else if(recursive && (item.Attributes&FileAttributes.ReparsePoint)==0) stack.Push(item.FullName);
                    }
                    listed.Add(Normal(path));
                } catch(IOException) { Skipped++; }
                  catch(UnauthorizedAccessException) { Skipped++; }
                  catch(System.Security.SecurityException) { Skipped++; }
            }
        }
        public static FolderCheck Read(Result r,CancellationToken token)
        {
            var check=new FolderCheck();
            if(Local(r.Source)) check.List(r.Source,r.Subfolders,token);
            else {
                // Standalone spreadsheets have no reliable album root. Limit checks to known paths.
                foreach(string dir in r.Items.Where(p=>!p.Error && Local(p.File)).Select(p=>Path.GetDirectoryName(p.File)).Distinct(Paths))
                    check.List(dir,false,token);
                var known=new HashSet<string>(r.Items.Select(p=>p.File),Paths);
                foreach(string file in check.files.Keys.Where(f=>!known.Contains(f)).ToList()) check.files.Remove(file);
            }
            return check;
        }
        public void Apply(Result r)
        {
            var lost=new HashSet<Photo>();
            var invalid=new HashSet<string>(Paths);
            var known=new HashSet<string>(Paths);
            var unavailable=new HashSet<string>(Paths);
            foreach(var p in r.Items) {
                if(!Local(p.File) || !Scanner.IsImage(p.File)) continue;
                known.Add(p.File);
                string status="";
                FileInfo info;
                if(!files.TryGetValue(p.File,out info)) {
                    if(listed.Contains(Normal(Path.GetDirectoryName(p.File)))) {
                        lost.Add(p); invalid.Add(p.File);
                        r.History.Add(new HistoryEntry(p,false));
                        continue;
                    }
                    status=Unavailable;
                } else {
                    try {
                        if(Offline(info.Attributes)) status=Unavailable;
                        else if((p.Error && p.Flags.Contains("Нужна локальная копия")) ||
                            (!p.Error && (info.Length!=p.Size || p.Modified!=0 && info.LastWriteTimeUtc.Ticks!=p.Modified))) {
                            status=Changed; invalid.Add(p.File);
                            if(Local(r.Source)) Pending.Add(p.File);
                        }
                    } catch(IOException) { status=Unavailable; }
                      catch(UnauthorizedAccessException) { status=Unavailable; }
                }
                if(status==Unavailable) unavailable.Add(p.File);
                if(status=="" && p.Blocked=="Сравнение недоступно" && !String.IsNullOrEmpty(p.Reference)) continue;
                SetStatus(p,status);
            }
            if(Local(r.Source)) foreach(var pair in files) {
                if(known.Contains(pair.Key)) continue;
                if(Offline(pair.Value.Attributes)) unavailable.Add(pair.Key);
                else Pending.Add(pair.Key);
            }
            Pending.Sort(Paths);
            Missing=lost.Count;
            Blocked=unavailable.Count;
            if(Missing>0) { r.Drop(lost); Modified=true; }
            foreach(var p in r.Items) {
                if(String.IsNullOrEmpty(p.Reference)) continue;
                if(!known.Contains(p.Reference) && !files.ContainsKey(p.Reference) &&
                   listed.Contains(Normal(Path.GetDirectoryName(p.Reference))) && Local(r.Source))
                    invalid.Add(p.Reference);
                if(invalid.Contains(p.Reference)) Modified=true;
                if(p.Blocked=="" || p.Blocked=="Сравнение недоступно")
                    SetStatus(p,unavailable.Contains(p.Reference)?"Сравнение недоступно":"");
            }
            r.InvalidateReferences(invalid);
            r.Recount();
        }
        void SetStatus(Photo p,string status)
        {
            if(p.Blocked!=status) Modified=true;
            p.Blocked=status;
            if(status!="") p.Marked=false;
        }
    }
}
