using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;

namespace WindowsIconPicker
{
    public class WindowsIconPicker
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "#62", SetLastError = true)]
        private static extern int PickIconDlg(
            IntPtr hwndOwner,
            StringBuilder pszIconPath,
            uint cchIconPath,
            ref int piIconIndex
        );

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern int PrivateExtractIcons(
            string szFileName,
            int nIconIndex,
            int cxIcon,
            int cyIcon,
            IntPtr[] phicon,
            int[] piconid,
            int nIcons,
            int flags
        );

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hReservedNull, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr FindResource(IntPtr hModule, IntPtr name, IntPtr type);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LoadResource(IntPtr hModule, IntPtr hResInfo);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LockResource(IntPtr hResData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int SizeofResource(IntPtr hModule, IntPtr hResInfo);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int LookupIconIdFromDirectoryEx(
            byte[] presbits,
            bool fIcon,
            int cxDesired,
            int cyDesired,
            uint Flags
        );

        private const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
        private const uint DONT_RESOLVE_DLL_REFERENCES = 0x00000001;

        private static readonly int[] SupportedSizes = new int[]
        {
            256, 128, 96, 64, 48, 32, 24, 16
        };

        public static bool ShowPickIconDlg(
            IntPtr owner,
            ref string iconPath,
            ref int iconIndex
        )
        {
            const int MAX_PATH = 260;
            var sb = new StringBuilder(iconPath ?? "", MAX_PATH);
            int ret = PickIconDlg(owner, sb, (uint)sb.Capacity, ref iconIndex);
            if (ret != 0)
            {
                iconPath = sb.ToString();
                return true;
            }
            return false;
        }

        public static int FindMaxIconSize(string path, int index)
        {
            foreach (int size in SupportedSizes)
            {
                IntPtr[] h = new IntPtr[1];
                int[] ids = new int[1];

                int ret = PrivateExtractIcons(
                    path, index,
                    size, size,
                    h, ids, 1, 0x0000
                );

                if (ret > 0 && h[0] != IntPtr.Zero)
                {
                    DestroyIcon(h[0]);
                    return size;
                }
            }
            return 0;
        }

        public static void SaveIcon(
            string path,
            int index,
            int size,
            string output
        )
        {
            IntPtr[] h = new IntPtr[1];
            int[] ids = new int[1];

            PrivateExtractIcons(
                path, index,
                size, size,
                h, ids, 1, 0x0000
            );

            if (h[0] == IntPtr.Zero)
                throw new Exception("Extract failed: " + size);

            IntPtr hIcon = h[0];
            try
            {
                using (Icon icon = Icon.FromHandle(hIcon))
                using (Bitmap bmp = icon.ToBitmap())
                {
                    bmp.Save(output, ImageFormat.Png);
                }
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        private static byte[] ExtractRaw256PngFromPe(string path, int groupIndex)
        {
            IntPtr hModule = LoadLibraryEx(path, IntPtr.Zero,
                LOAD_LIBRARY_AS_DATAFILE | DONT_RESOLVE_DLL_REFERENCES);
            if (hModule == IntPtr.Zero)
                return null;

            try
            {
                IntPtr hResInfo = FindResource(hModule,
                    (IntPtr)(groupIndex + 1), (IntPtr)14);
                if (hResInfo == IntPtr.Zero)
                    return null;

                IntPtr hResData = LoadResource(hModule, hResInfo);
                if (hResData == IntPtr.Zero)
                    return null;

                IntPtr pDir = LockResource(hResData);
                if (pDir == IntPtr.Zero)
                    return null;

                int dirSize = SizeofResource(hModule, hResInfo);
                byte[] dirBytes = new byte[dirSize];
                Marshal.Copy(pDir, dirBytes, 0, dirSize);

                int iconId = LookupIconIdFromDirectoryEx(dirBytes, true, 256, 256, 0);
                if (iconId == 0)
                    return null;

                IntPtr hIconRes = FindResource(hModule, (IntPtr)iconId, (IntPtr)3);
                if (hIconRes == IntPtr.Zero)
                    return null;

                IntPtr hIconData = LoadResource(hModule, hIconRes);
                if (hIconData == IntPtr.Zero)
                    return null;

                IntPtr pIconData = LockResource(hIconData);
                if (pIconData == IntPtr.Zero)
                    return null;

                int iconSize = SizeofResource(hModule, hIconRes);
                byte[] rawData = new byte[iconSize];
                Marshal.Copy(pIconData, rawData, 0, iconSize);

                if (rawData.Length >= 8
                    && rawData[0] == 0x89 && rawData[1] == 0x50
                    && rawData[2] == 0x4E && rawData[3] == 0x47)
                {
                    return rawData;
                }

                return null;
            }
            finally
            {
                FreeLibrary(hModule);
            }
        }

        public static void SaveMultiSizeIcon(
            string path,
            int index,
            string output
        )
        {
            int[] sizes = new int[] { 16, 32, 48, 64, 128, 256 };

            var validSizes = new List<int>();
            var validData = new List<byte[]>();

            for (int i = 0; i < sizes.Length; i++)
            {
                int size = sizes[i];
                byte[] data = null;

                if (size == 256)
                {
                    data = ExtractRaw256PngFromPe(path, index);
                }

                if (data == null)
                {
                    string tmp = Path.GetTempFileName();
                    try
                    {
                        SaveIcon(path, index, size, tmp);
                        data = File.ReadAllBytes(tmp);
                    }
                    catch
                    {
                        data = null;
                    }
                    finally
                    {
                        if (File.Exists(tmp))
                            File.Delete(tmp);
                    }
                }

                if (data != null && data.Length > 0)
                {
                    validSizes.Add(size);
                    validData.Add(data);
                }
            }

            if (validSizes.Count == 0)
                throw new Exception("Failed to extract any icon size.");

            int count = validSizes.Count;

            using (FileStream fs = new FileStream(output, FileMode.Create))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)count);

                int dataOffset = 6 + 16 * count;

                for (int i = 0; i < count; i++)
                {
                    bw.Write((byte)(validSizes[i] >= 256 ? 0 : validSizes[i]));
                    bw.Write((byte)(validSizes[i] >= 256 ? 0 : validSizes[i]));
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((int)validData[i].Length);
                    bw.Write((int)dataOffset);

                    dataOffset += validData[i].Length;
                }

                for (int i = 0; i < count; i++)
                {
                    bw.Write(validData[i]);
                }
            }
        }
    }
}