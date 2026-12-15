using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace FrameScout
{
    internal static class ModelDownload
    {
        const string BaseUrl="https://huggingface.co/lmstudio-community/Qwen3.5-9B-GGUF/resolve/1379f25c6b505a3fc737bd7818cb09389cf807c1/";
        const long Weights=5627044256L, Projector=921704480L;
        public const long Total=Weights+Projector;
        static long Size(string path) { return File.Exists(path)?new FileInfo(path).Length:0; }

        public static void Install(CancellationToken token,Action<long,bool> progress)
        {
            // Use the OS TLS defaults even when compiled with the legacy framework csc.
            ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault;
            string dir=Vision.DownloadDir;
            Directory.CreateDirectory(dir);
            using(File.Open(Path.Combine(dir,"download.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None)) {
                string model=Path.Combine(dir,Vision.ModelName), projector=Path.Combine(dir,Vision.ProjectorName);
                long needed=Remaining(model,Weights)+Remaining(projector,Projector);
                if(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace<needed)
                    throw new IOException("Недостаточно места для Qwen. Нужно ещё "+(needed/1e9).ToString("F2")+" ГБ свободного места.");
                Fetch(model,Weights,"cd76ec205963b3b33350093e6904d9de16c4e666fd104e1f632d25c7f15f2a13",
                    token,(n,verify)=>progress(n,verify));
                Fetch(projector,Projector,"330d17547bfdbcd0e7a0cb3f4b06b4ceeac0aaa1e449122d9d66ef957aeb74b3",
                    token,(n,verify)=>progress(Weights+n,verify));
            }
        }

        static long Remaining(string path,long size)
        {
            long saved=Size(path+".part");
            return File.Exists(path)?0:size-(saved>size?0:saved);
        }

        static void Fetch(string path,long length,string hash,CancellationToken token,Action<long,bool> progress)
        {
            token.ThrowIfCancellationRequested();
            if(File.Exists(path)) {
                progress(length,true);
                if(Size(path)!=length || !Matches(path,hash,token))
                    throw new InvalidDataException("Проверьте файл и переместите его из папки модели перед повторной загрузкой. "+path);
                return;
            }
            string part=path+".part";
            long offset=Size(part);
            if(offset>length) throw new InvalidDataException("Неожиданный размер файла "+part);
            progress(offset,false);
            if(offset<length) {
                var request=(HttpWebRequest)WebRequest.Create(BaseUrl+Path.GetFileName(path));
                request.UserAgent="FrameScout/1.1";
                request.Timeout=request.ReadWriteTimeout=60000;
                if(offset>0) request.AddRange(offset);
                using(token.Register(request.Abort))
                using(var response=(HttpWebResponse)request.GetResponse()) {
                    if(response.ResponseUri.Scheme!="https") throw new IOException("Для загрузки требуется HTTPS.");
                    if(response.StatusCode==HttpStatusCode.OK) offset=0;
                    else if(response.StatusCode!=HttpStatusCode.PartialContent ||
                        response.Headers["Content-Range"]!="bytes "+offset+"-"+(length-1)+"/"+length)
                        throw new IOException("Сервер не подтвердил позицию для докачки.");
                    if(response.ContentLength>=0 && response.ContentLength!=length-offset)
                        throw new InvalidDataException("Размер ответа не совпал с размером модели.");
                    using(var input=response.GetResponseStream())
                        Save(input,part,offset,length,token,n=>progress(n,false));
                }
            }
            progress(length,true);
            Publish(part,path,hash,token);
        }

        internal static void Save(Stream input,string part,long offset,long length,CancellationToken token,Action<long> progress)
        {
            using(var file=new FileStream(part,offset==0?FileMode.Create:FileMode.Append,FileAccess.Write,FileShare.None)) {
                if(file.Length!=offset) throw new IOException("Размер частичной загрузки изменился.");
                byte[] buffer=new byte[256*1024];
                int count;
                while((count=input.Read(buffer,0,buffer.Length))>0) {
                    token.ThrowIfCancellationRequested();
                    if(count>length-offset) throw new InvalidDataException("Сервер прислал лишние данные.");
                    file.Write(buffer,0,count);
                    offset+=count;
                    progress(offset);
                }
                if(offset!=length) throw new EndOfStreamException("Соединение прервалось. Продолжите загрузку.");
            }
        }

        static bool Matches(string path,string expected,CancellationToken token)
        {
            using(var hash=SHA256.Create())
            using(var file=File.OpenRead(path)) {
                byte[] buffer=new byte[1024*1024];
                int count;
                while((count=file.Read(buffer,0,buffer.Length))>0) {
                    token.ThrowIfCancellationRequested();
                    hash.TransformBlock(buffer,0,count,null,0);
                }
                hash.TransformFinalBlock(buffer,0,0);
                return String.Equals(BitConverter.ToString(hash.Hash).Replace("-",""),expected,StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static void Publish(string part,string path,string expected,CancellationToken token)
        {
            if(!Matches(part,expected,token)) {
                File.Delete(part);
                throw new InvalidDataException("Контрольная сумма SHA-256 не совпала. Повторите загрузку.");
            }
            token.ThrowIfCancellationRequested();
            File.Move(part,path);
        }
    }
}
