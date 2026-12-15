using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Globalization;
using System.Collections.Generic;

namespace FrameScout
{
    static class Reports
    {
        const string Sheet="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string Package="http://schemas.openxmlformats.org/package/2006/relationships";
        static readonly string[] Titles = {"Файл","Почему проверить","Оценка ИИ","Путь к файлу","Сравнить с","Размеры","Яркость 0–255","Резкость","Энтропия 0–6","Байт","Статус"};
        static readonly int[] Widths={31,55,36,65,65,17,18,16,19,17,20,29,30};
        static string[] Headers(bool rated)
        {
            return rated?Titles.Concat(new[]{"К удалению (0–100)","Рекомендация Qwen"}).ToArray():Titles;
        }
        static string Number(double n) { return n.ToString("0.00",CultureInfo.InvariantCulture); }
        static string[] Values(Photo p,bool rated)
        {
            var cells=new [] { p.Name,p.Reason,p.AI??"",p.File,p.Reference??"",p.Resolution,
                p.Error?"":Number(p.Brightness),p.Error?"":Number(p.Sharp),p.Error?"":Number(p.Entropy),p.Error?"":p.Size.ToString(),
                p.Error?"Ошибка чтения":"Проверить" };
            return rated?cells.Concat(new[]{p.DeletionPriority.ToString(),p.PriorityLabel}).ToArray():cells;
        }
        static string CsvField(string s)
        {
            var trim=s.TrimStart();
            if(trim.Length!=0 && "=+-@".IndexOf(trim[0])>=0) s="'"+s;
            return "\""+s.Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ")+"\"";
        }
        public static string Save(string directory,Result result)
        {
            Directory.CreateDirectory(directory);
            bool rated=result.AllFrames!=null;
            string baseName=Path.Combine(directory,"Фото_"+DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss_fff"));
            using(var f=new FileStream(baseName+".xlsx",FileMode.CreateNew,FileAccess.Write))
            using(var zip=new ZipArchive(f,ZipArchiveMode.Create)) Workbook(zip,result.Rows,rated);
            using(var f=new FileStream(baseName+".csv",FileMode.CreateNew,FileAccess.Write))
            using(var w=new StreamWriter(f,new UTF8Encoding(true))) {
                w.WriteLine(String.Join(";",Headers(rated).Select(CsvField)));
                foreach(var p in result.Rows) w.WriteLine(String.Join(";",Values(p,rated).Select(CsvField)));
            }
            return baseName;
        }
        static void Part(ZipArchive z,string name,string xml)
        {
            using(var w=new StreamWriter(z.CreateEntry(name).Open(),new UTF8Encoding(false))) w.Write(xml);
        }
        static XmlWriter Writer(ZipArchive z,string name)
        {
            return XmlWriter.Create(z.CreateEntry(name).Open(),new XmlWriterSettings {CloseOutput=true,Encoding=new UTF8Encoding(false)});
        }
        static void Workbook(ZipArchive z,List<Photo> rows,bool rated)
        {
            var headers=Headers(rated);
            Part(z,"[Content_Types].xml",@"<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>
<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>
<Default Extension='xml' ContentType='application/xml'/>
<Override PartName='/xl/workbook.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml'/>
<Override PartName='/xl/styles.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml'/>
<Override PartName='/xl/worksheets/sheet1.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml'/></Types>");
            Part(z,"_rels/.rels","<Relationships xmlns='"+Package+"'><Relationship Id='rId1' Type='"+Rel+"/officeDocument' Target='xl/workbook.xml'/></Relationships>");
            Part(z,"xl/workbook.xml","<workbook xmlns='"+Sheet+"' xmlns:r='"+Rel+"'><sheets><sheet name='На проверку' sheetId='1' r:id='rId1'/></sheets></workbook>");
            Part(z,"xl/_rels/workbook.xml.rels","<Relationships xmlns='"+Package+"'><Relationship Id='rId1' Type='"+Rel+"/worksheet' Target='worksheets/sheet1.xml'/><Relationship Id='rId2' Type='"+Rel+"/styles' Target='styles.xml'/></Relationships>");
            Part(z,"xl/styles.xml",@"<styleSheet xmlns='"+Sheet+@"'>
<fonts count='3'><font><sz val='11'/><name val='Calibri'/></font>
<font><b/><sz val='11'/><color rgb='FFFFFFFF'/><name val='Calibri'/></font>
<font><u/><sz val='11'/><color rgb='FF2753BD'/><name val='Calibri'/></font></fonts>
<fills count='3'><fill><patternFill patternType='none'/></fill><fill><patternFill patternType='gray125'/></fill><fill><patternFill patternType='solid'><fgColor rgb='FF183559'/><bgColor indexed='64'/></patternFill></fill></fills>
<borders count='1'><border/></borders>
<cellStyleXfs count='1'><xf numFmtId='0' fontId='0' fillId='0' borderId='0'/></cellStyleXfs>
<cellXfs count='3'><xf xfId='0' fontId='0' fillId='0' borderId='0' numFmtId='0'><alignment vertical='center'/></xf>
<xf xfId='0' fontId='1' fillId='2' borderId='0' numFmtId='0' applyFill='1' applyFont='1'><alignment vertical='center'/></xf>
<xf xfId='0' fontId='2' fillId='0' borderId='0' numFmtId='0' applyFont='1'><alignment vertical='center'/></xf></cellXfs>
<cellStyles count='1'><cellStyle name='Normal' xfId='0' builtinId='0'/></cellStyles></styleSheet>");
            var links=new Dictionary<string,string>();
            using(var w=Writer(z,"xl/worksheets/sheet1.xml")) {
                w.WriteStartElement("worksheet",Sheet);
                w.WriteAttributeString("xmlns","r",null,Rel);
                w.WriteRaw("<sheetViews><sheetView workbookViewId='0'><pane ySplit='1' topLeftCell='A2' activePane='bottomLeft' state='frozen'/></sheetView></sheetViews><cols>");
                for(int c=0;c<headers.Length;c++) w.WriteRaw(String.Format("<col min='{0}' max='{0}' width='{1}' customWidth='1'/>",c+1,Widths[c]));
                w.WriteRaw("</cols><sheetData>");
                for(int i=0;i<=rows.Count;i++) {
                    var cells=i==0?headers:Values(rows[i-1],rated);
                    w.WriteRaw("<row r='"+(i+1)+"' ht='"+(i==0?"28":"22")+"' customHeight='1'>");
                    for(int j=0;j<cells.Length;j++) {
                        string addr=((char)('A'+j)).ToString()+(i+1);
                        bool numeric=i>0 && ((j>=6 && j<=9) || j==11) && cells[j]!="";
                        bool link=false;
                        if(i>0 && (j==0 || j==4) && cells[j]!="" && links.Count<65000 && !rows[i-1].Error) {
                            Uri uri;
                            if(Uri.TryCreate(j==0?cells[3]:cells[4],UriKind.Absolute,out uri) && uri.IsFile) {
                                links.Add(addr,uri.AbsoluteUri); link=true;
                            }
                        }
                        w.WriteRaw("<c r='"+addr+"' s='"+(i==0?"1":link?"2":"0")+"' t='"+(numeric?"n":"inlineStr")+"'>");
                        if(numeric) w.WriteElementString("v",Sheet,cells[j]);
                        else {
                            w.WriteRaw("<is><t xml:space='preserve'>");
                            w.WriteString(cells[j]);
                            w.WriteRaw("</t></is>");
                        }
                        w.WriteRaw("</c>");
                    }
                    w.WriteRaw("</row>");
                }
                w.WriteRaw("</sheetData><autoFilter ref='A1:"+(char)('A'+headers.Length-1)+(rows.Count+1)+"'/>");
                if(links.Count!=0) {
                    w.WriteRaw("<hyperlinks>");
                    foreach(var l in links) w.WriteRaw("<hyperlink ref='"+l.Key+"' r:id='r"+l.Key+"'/>");
                    w.WriteRaw("</hyperlinks>");
                }
                w.WriteEndElement();
            }
            if(links.Count==0) return;
            using(var w=Writer(z,"xl/worksheets/_rels/sheet1.xml.rels")) {
                w.WriteStartElement("Relationships",Package);
                foreach(var l in links) {
                    w.WriteStartElement("Relationship",Package);
                    w.WriteAttributeString("Id","r"+l.Key);
                    w.WriteAttributeString("Type",Rel+"/hyperlink");
                    w.WriteAttributeString("Target",l.Value);
                    w.WriteAttributeString("TargetMode","External");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
        }
    }
}
