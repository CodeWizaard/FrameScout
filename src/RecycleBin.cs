using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace FrameScout
{
    // Use the shell's recycling operation only. No fallback to RemoveItem or File.Delete.
    static class RecycleBin
    {
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out ITransferSource source);
            void GetParent(out IShellItem parent);
        }

        [ComImport, Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITransferSource
        {
            // Unused COM slots preceding RecycleItem in shobjidl_core.h.
            void Advise();
            void Unadvise();
            void SetProperties();
            void OpenItem();
            void MoveItem();
            [PreserveSig] int RecycleItem(IShellItem item, IShellItem bin, uint flags, out IShellItem recycled);
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

        [DllImport("shell32.dll",ExactSpelling=true,PreserveSig=false)]
        static extern void SHGetKnownFolderItem(ref Guid folder, uint flags, IntPtr token, ref Guid iid, out IShellItem item);

        static void Release(object obj)
        {
            if(obj!=null) Marshal.ReleaseComObject(obj);
        }

        public static void Move(Photo photo)
        {
            if(!photo.CanRecycle) throw new IOException("Нет данных для безопасной проверки файла.");
            string path=photo.File;
            if(!File.Exists(path)) throw new IOException("Файл перемещён или недоступен.");
            if(FolderCheck.Offline(File.GetAttributes(path))) throw new IOException("Файл доступен только в облаке. Сначала загрузите его на компьютер.");
            if(!Scanner.IsImage(path)) throw new IOException("Допускаются только файлы фотографий.");
            if(photo.Imported && String.IsNullOrEmpty(photo.Hash)) {
                var now=new Photo {File=path};
                Images.Read(path,128,now);
                if(now.Width!=photo.Width || now.Height!=photo.Height || now.Size!=photo.Size)
                    throw new IOException("Размеры не совпадают с отчётом. Нужна повторная проверка.");
                photo.Hash=now.Hash;
            }
            var iid=typeof(IShellItem).GUID;
            var transferId=typeof(ITransferSource).GUID;
            var handler=new Guid("D5E346A1-F753-4932-B403-4574800E2498");
            var binId=new Guid("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
            IShellItem item=null, parent=null, bin=null, recycled=null;
            ITransferSource source=null;
            try {
                SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
                item.GetParent(out parent);
                parent.BindToHandler(IntPtr.Zero,ref handler,ref transferId,out source);
                SHGetKnownFolderItem(ref binId,0,IntPtr.Zero,ref iid,out bin);
                using(var stream=File.OpenRead(path))
                using(var sha=SHA256.Create()) {
                    if(stream.Length!=photo.Size || Convert.ToBase64String(sha.ComputeHash(stream))!=photo.Hash)
                        throw new IOException("После проверки файл изменился. Просканируйте папку заново.");
                }
                int hr=source.RecycleItem(item,bin,0x80,out recycled);
                if(hr<0) Marshal.ThrowExceptionForHR(hr);
                if(recycled==null || File.Exists(path))
                    throw new IOException("Windows не подтвердила перемещение в Корзину.");
            } finally {
                Release(recycled);
                Release(bin);
                Release(source);
                Release(parent);
                Release(item);
            }
        }
    }
}
