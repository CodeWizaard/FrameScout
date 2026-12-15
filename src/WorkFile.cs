using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.VisualBasic.FileIO;

namespace FrameScout
{
    sealed class WorkFile
    {
        public Result Data=new Result();
        public string Folder="", Context="", Selected="", Sort="";
        public bool Recursive=true, AI, Every, Detail, All, Compare, Descending;
        public const string Extension=".framescout";
        public static bool Supported(string path)
        {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            return ext==Extension || ext==".xlsx" || ext==".csv";
        }

        // Never follow a hyperlink in a spreadsheet or accept a shell/UNC path as an image.
        static void ValidatePhoto(string path)
        {
            if(String.IsNullOrEmpty(path) || path.Length<4 || !Char.IsLetter(path[0]) ||
               path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
               !String.Equals(path,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase) || !Scanner.IsImage(path))
                throw new InvalidDataException("В отчёте найден неподдерживаемый путь к фото. Нужен полный путь на диске Windows.");
        }

        public static void AtomicWrite(string path,Action<Stream> write)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write)) write(fs);
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }

        public void Save(string path)
        {
            if(!String.Equals(Path.GetExtension(path),Extension,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Выберите расширение .framescout.");
            AtomicWrite(path,stream=>{
                var root=new XElement("FrameScout",new XAttribute("version",2),
                    new XAttribute("source",Data.Source),new XAttribute("subfolders",Data.Subfolders),
                    new XAttribute("complete",Data.Complete),new XAttribute("pending",Data.PendingExport),
                    new XAttribute("xlsx",Data.ExcelHash),new XAttribute("csv",Data.CsvHash),
                    new XAttribute("folder",Folder),new XAttribute("selected",Selected),
                    new XAttribute("recursive",Recursive),new XAttribute("ai",AI),new XAttribute("detail",Detail),
                    new XAttribute("every",Every),new XAttribute("all",All),new XAttribute("compare",Compare),
                    new XAttribute("sort",Sort),new XAttribute("desc",Descending),
                    new XAttribute("rated",Data.AllFrames!=null),new XAttribute("files",Data.Files),
                    new XAttribute("cached",Data.Cached),new XAttribute("evaluated",Data.Evaluated),
                    new XAttribute("duplicates",Data.Duplicates),new XAttribute("errors",Data.Errors),
                    new XElement("Context",Context),new XElement("Warning",Data.Warning));
                var rows=new HashSet<Photo>(Data.Rows);
                foreach(var h in Data.History)
                    root.Add(new XElement("Event",new XAttribute("path",h.File),new XAttribute("bytes",h.Bytes),
                        new XAttribute("time",h.When),new XAttribute("recycled",h.Recycled)));
                foreach(var p in Data.Items) {
                    root.Add(new XElement("Photo",new XAttribute("path",p.File),new XAttribute("review",rows.Contains(p)),
                        new XAttribute("error",p.Error),new XAttribute("ref",p.Reference??""),new XAttribute("marked",p.Marked),
                        new XAttribute("hash",p.Hash??""),new XAttribute("imported",p.Imported),
                        new XAttribute("modified",p.Modified),new XAttribute("blocked",p.Blocked),
                        new XAttribute("bytes",p.Size),new XAttribute("width",p.Width),new XAttribute("height",p.Height),
                        new XAttribute("brightness",p.Brightness),new XAttribute("sharp",p.Sharp),new XAttribute("entropy",p.Entropy),
                        new XAttribute("ai",p.AI??""),new XAttribute("score",p.Score),
                        new XAttribute("priority",p.DeletionPriority??-1),p.Flags.Select(flag=>new XElement("Flag",flag))));
                }
                root.Save(stream,SaveOptions.DisableFormatting);
            });
        }

        static XDocument Xml(Stream stream)
        {
            using(var reader=XmlReader.Create(stream,new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=256L*1024*1024
            })) return XDocument.Load(reader);
        }
        public static WorkFile Load(string path)
        {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".csv" || ext==".xlsx") return ImportTable(path,ext);
            if(ext!=Extension) throw new InvalidDataException("Выберите отчёт FrameScout.");
            XElement x;
            using(var f=File.OpenRead(path)) x=Xml(f).Root;
            int version=(int?)x.Attribute("version")??0;
            if(x.Name!="FrameScout" || version<1 || version>2) throw new InvalidDataException("Неизвестный формат работы FrameScout.");
            var work=new WorkFile {
                Folder=(string)x.Attribute("folder")??"", Selected=(string)x.Attribute("selected")??"",
                Context=(string)x.Element("Context")??"", Sort=(string)x.Attribute("sort")??"",
                Recursive=(bool)x.Attribute("recursive"), AI=(bool)x.Attribute("ai"), Every=(bool)x.Attribute("every"),
                Detail=(bool)x.Attribute("detail"), All=(bool)x.Attribute("all"), Compare=(bool)x.Attribute("compare"),
                Descending=(bool)x.Attribute("desc")
            };
            var r=work.Data;
            r.Source=(string)x.Attribute("source")??work.Folder;
            r.Subfolders=(bool?)x.Attribute("subfolders")??work.Recursive;
            r.Complete=(bool?)x.Attribute("complete")??false;
            r.PendingExport=(bool?)x.Attribute("pending")??false;
            r.ExcelHash=(string)x.Attribute("xlsx")??"";
            r.CsvHash=(string)x.Attribute("csv")??"";
            foreach(var e in x.Elements("Event"))
                r.History.Add(new HistoryEntry{File=(string)e.Attribute("path"),Bytes=(long)e.Attribute("bytes"),
                    When=(DateTime)e.Attribute("time"),Recycled=(bool)e.Attribute("recycled")});
            if((bool)x.Attribute("rated")) r.AllFrames=new List<Photo>();
            r.Files=(int)x.Attribute("files"); r.Errors=(int)x.Attribute("errors");
            r.Duplicates=(int)x.Attribute("duplicates"); r.Evaluated=(int)x.Attribute("evaluated");
            r.Cached=(int)x.Attribute("cached"); r.Warning=(string)x.Element("Warning")??"";
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var e in x.Elements("Photo")) {
                var p=new Photo {
                    File=(string)e.Attribute("path"), Reference=(string)e.Attribute("ref"),Error=(bool)e.Attribute("error"),
                    Hash=(string)e.Attribute("hash"), Imported=(bool)e.Attribute("imported"),
                    Blocked=(string)e.Attribute("blocked")??"", Modified=(long?)e.Attribute("modified")??0,
                    Size=(long)e.Attribute("bytes"), Width=(int)e.Attribute("width"), Height=(int)e.Attribute("height"),
                    Brightness=(double)e.Attribute("brightness"), Sharp=(double)e.Attribute("sharp"), Entropy=(double)e.Attribute("entropy"),
                    AI=(string)e.Attribute("ai"), Score=(int)e.Attribute("score")
                };
                if(!p.Error) {
                    ValidatePhoto(p.File);
                    if(!seen.Add(p.File)) throw new InvalidDataException("В проекте повторяется путь к файлу.");
                    if(!String.IsNullOrEmpty(p.Reference)) ValidatePhoto(p.Reference);
                    else p.Reference=null;
                } else p.Reference=null;
                int priority=(int)e.Attribute("priority");
                if(priority>=0 && priority<=100) p.DeletionPriority=priority;
                p.Flags.AddRange(e.Elements("Flag").Select(f=>f.Value));
                p.Marked=(bool)e.Attribute("marked");
                if((bool)e.Attribute("review") || p.Error) r.Rows.Add(p);
                else if(r.AllFrames==null) r.Others.Add(p);
                if(!p.Error && r.AllFrames!=null) r.AllFrames.Add(p);
            }
            if(version==1 && r.Items.Any(p=>p.Imported)) r.Source="";
            if(version==1 && r.Source!="") r.Sort();
            if(version==1 && r.AllFrames!=null && r.Items.Count()==r.Files) r.Complete=true;
            return work;
        }

        static IEnumerable<string[]> CsvRows(string path)
        {
            using(var parser=new TextFieldParser(path,System.Text.Encoding.UTF8,true)) {
                parser.SetDelimiters(";");
                parser.TrimWhiteSpace=false;
                parser.HasFieldsEnclosedInQuotes=true;
                while(!parser.EndOfData) yield return parser.ReadFields();
            }
        }
        static IEnumerable<string[]> ExcelRows(string path)
        {
            XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            using(var file=File.OpenRead(path))
            using(var archive=new ZipArchive(file,ZipArchiveMode.Read)) {
                var sheet=archive.GetEntry("xl/worksheets/sheet1.xml");
                if(sheet==null) throw new InvalidDataException("В книге не найден лист с отчётом.");
                var shared=archive.GetEntry("xl/sharedStrings.xml");
                string[] strings=new string[0];
                if(shared!=null) using(var stream=shared.Open())
                    strings=Xml(stream).Descendants(ns+"si").Select(i=>i.Value).ToArray();
                XDocument doc;
                using(var stream=sheet.Open()) doc=Xml(stream);
                foreach(var row in doc.Descendants(ns+"row")) {
                    var cells=Enumerable.Repeat("",13).ToArray();
                    foreach(var c in row.Elements(ns+"c")) {
                        string addr=(string)c.Attribute("r");
                        if(String.IsNullOrEmpty(addr) || addr.Length<2 || !Char.IsDigit(addr[1]) || addr[0]<'A' || addr[0]>'M') continue;
                        if(c.Element(ns+"f")!=null) throw new InvalidDataException("Нужен исходный отчёт без формул.");
                        string type=(string)c.Attribute("t");
                        string value=(string)c.Element(ns+"v")??"";
                        if(type=="s") value=strings[Int32.Parse(value,CultureInfo.InvariantCulture)];
                        else if(type=="inlineStr") value=(string)c.Element(ns+"is")??"";
                        cells[addr[0]-'A']=value;
                    }
                    yield return cells;
                }
            }
        }

        static WorkFile ImportTable(string path,string ext)
        {
            var work=new WorkFile();
            var r=work.Data;
            bool header=false;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var c in ext==".csv"?CsvRows(path):ExcelRows(path)) {
                if(c.Length<11) throw new InvalidDataException("Нужен исходный отчёт FrameScout с разделителем «точка с запятой».");
                if(!header) {
                    if(c[0]!="Файл" || c[3]!="Путь к файлу" || c[10]!="Статус") throw new InvalidDataException("Таблица не похожа на отчёт FrameScout.");
                    if(c.Length>=13 && c[11]=="К удалению (0–100)") r.AllFrames=new List<Photo>();
                    header=true;
                    continue;
                }
                if(c.All(String.IsNullOrEmpty)) continue;
                var p=new Photo{File=c[3],Reference=c[4],AI=c[2],Imported=true,Error=c[10]=="Ошибка чтения"};
                if(c[10]!="Проверить" && !p.Error) p.Blocked=c[10];
                p.Flags.AddRange(c[1].Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries).Where(f=>f!=p.Blocked));
                if(p.Error) { p.Reference=null; r.Errors++; }
                else {
                    ValidatePhoto(p.File);
                    if(!seen.Add(p.File)) continue;
                    if(!String.IsNullOrEmpty(p.Reference)) ValidatePhoto(p.Reference);
                    if(work.Folder=="") work.Folder=Path.GetDirectoryName(p.File);
                    var sizes=c[5].Split('×');
                    if(sizes.Length!=2) throw new InvalidDataException("В отчёте отсутствуют размеры изображения.");
                    p.Width=Int32.Parse(sizes[0]); p.Height=Int32.Parse(sizes[1]);
                    p.Size=Int64.Parse(c[9]);
                    p.Brightness=Double.Parse(c[6],CultureInfo.InvariantCulture);
                    p.Sharp=Double.Parse(c[7],CultureInfo.InvariantCulture);
                    p.Entropy=Double.Parse(c[8],CultureInfo.InvariantCulture);
                    if(r.AllFrames!=null) {
                        int n;
                        if(Int32.TryParse(c[11],out n) && n>=0 && n<=100) {
                            p.DeletionPriority=n;
                            if(c[12]!="Оценка спорная") p.Score=0;
                            r.Evaluated++;
                        }
                        r.AllFrames.Add(p);
                    }
                    if(p.Flags.Contains("Точная копия")) r.Duplicates++;
                }
                r.Rows.Add(p);
            }
            if(!header) throw new InvalidDataException("Пустой отчёт.");
            r.Files=r.Rows.Count;
            work.Every=r.AllFrames!=null;
            return work;
        }
    }
}
