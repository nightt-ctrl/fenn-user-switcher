using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace FennUserSwitcher
{
    internal sealed class AccountPictures
    {
        private const string PictureKeys = @"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\";
        private static readonly string[] Sizes = { "Image96", "Image64", "Image48", "Image32", "Image192" };
        private readonly string publicTiles = PublicTileFolder();

        public string Read(string sid)
        {
            if (String.IsNullOrEmpty(publicTiles)) return null;
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(PictureKeys + sid))
                {
                    if (key == null) return null;
                    string folder = Path.GetFullPath(Path.Combine(publicTiles, sid));
                    foreach (string size in Sizes)
                    {
                        string value = key.GetValue(size, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                        if (String.IsNullOrEmpty(value) || !Path.IsPathRooted(value)) continue;
                        string path = Path.GetFullPath(value);
                        string extension = Path.GetExtension(path).ToLowerInvariant();
                        if (!String.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase) ||
                            Path.GetFileName(path).Contains(":") ||
                            (extension != ".jpg" && extension != ".jpeg" && extension != ".png" && extension != ".bmp") ||
                            !File.Exists(path) || !IsLocalFile(path)) continue;
                        string thumbnail = Thumbnail(path);
                        if (thumbnail != null) return thumbnail;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (ArgumentException) { }
            catch (ExternalException) { }
            // GDI+ can report malformed images as out of memory.
            catch (OutOfMemoryException) { }
            return null;
        }

        private static bool IsLocalFile(string path)
        {
            string root = Path.GetPathRoot(path);
            if (root.Length != 3 || new DriveInfo(root).DriveType != DriveType.Fixed) return false;
            for (string part = path; part != null && part.Length > root.Length; part = Path.GetDirectoryName(part))
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }

        private static string Thumbnail(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length == 0 || file.Length > 1024 * 1024) return null;
                using (var image = Image.FromStream(file, false, false))
                {
                    if (image.Width > 1024 || image.Height > 1024) return null;
                    int crop = Math.Min(image.Width, image.Height);
                    using (var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppArgb))
                    using (var graphics = Graphics.FromImage(bitmap))
                    using (var encoded = new MemoryStream())
                    {
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(image, new Rectangle(0, 0, 64, 64),
                            (image.Width - crop) / 2, (image.Height - crop) / 2, crop, crop, GraphicsUnit.Pixel);
                        bitmap.Save(encoded, ImageFormat.Png);
                        return Convert.ToBase64String(encoded.ToArray());
                    }
                }
            }
        }

        private static string PublicTileFolder()
        {
            var id = new Guid("0482af6c-08f1-4c34-8c90-e17ec98b1e17");
            IntPtr path;
            int result = Native.SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out path); // DONT_VERIFY
            try { return result == 0 ? Marshal.PtrToStringUni(path) : null; }
            finally { Marshal.FreeCoTaskMem(path); }
        }
    }
}
