using System;
using System.Collections.Generic;
using System.IO;

namespace PatchVice
{
    // Reads the images of an .ico file, for the icon of an Intune app.
    public static class IcoFile
    {
        public class IconImage
        {
            public byte Width, Height, Colors;
            public ushort Planes, BitCount;
            public byte[] Data;
        }

        public static List<IconImage> ReadIco(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 6 || BitConverter.ToUInt16(b, 0) != 0 || BitConverter.ToUInt16(b, 2) != 1)
                throw new InvalidDataException("This is not an .ico file.");
            int count = BitConverter.ToUInt16(b, 4);
            List<IconImage> list = new List<IconImage>();
            for (int i = 0; i < count; i++)
            {
                int e = 6 + i * 16;
                if (e + 16 > b.Length) throw new InvalidDataException("The .ico file is damaged.");
                IconImage img = new IconImage();
                img.Width = b[e];
                img.Height = b[e + 1];
                img.Colors = b[e + 2];
                img.Planes = BitConverter.ToUInt16(b, e + 4);
                img.BitCount = BitConverter.ToUInt16(b, e + 6);
                int size = BitConverter.ToInt32(b, e + 8);
                int off = BitConverter.ToInt32(b, e + 12);
                if (off < 0 || size <= 0 || off + size > b.Length) throw new InvalidDataException("The .ico file is damaged.");
                img.Data = new byte[size];
                Buffer.BlockCopy(b, off, img.Data, 0, size);
                list.Add(img);
            }
            if (list.Count == 0) throw new InvalidDataException("The .ico file has no images.");
            return list;
        }
    }
}
