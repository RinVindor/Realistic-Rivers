using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Keeps map pages on disk, one file each. The small picture comes first, so that the zoomed-out map reads only the
    /// start of each file.
    /// </summary>
    public static class MapPageFile
    {
        private const int Magic = 0x50575752;
        private const int Version = 1;

        /// <summary>Writes a page whose pictures are both in memory. The file appears whole or not at all.</summary>
        public static void Write(string path, MapPage page)
        {
            string unfinished = path + ".tmp";
            using (FileStream file = File.Create(unfinished))
            using (BinaryWriter writer = new BinaryWriter(file))
            {
                writer.Write(Magic);
                writer.Write(Version);
                foreach (uint row in page.Drawn)
                {
                    writer.Write(row);
                }

                WritePicture(writer, page.Small);
                WritePicture(writer, page.Full);
            }

            File.Move(unfinished, path, overwrite: true);
        }

        /// <summary>Reads a page; null when there is no file or it cannot be read.</summary>
        public static MapPage Read(string path, bool full)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                using FileStream file = File.OpenRead(path);
                using BinaryReader reader = new BinaryReader(file);
                if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version)
                {
                    return null;
                }

                uint[] drawn = new uint[MapPage.Chunks];
                for (int i = 0; i < drawn.Length; i++)
                {
                    drawn[i] = reader.ReadUInt32();
                }

                int[] small = ReadPicture(reader, MapPage.SmallSize);
                return new MapPage(drawn, small, full ? ReadPicture(reader, MapPage.Size) : null);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static void WritePicture(BinaryWriter writer, int[] pixels)
        {
            using MemoryStream packed = new MemoryStream();
            using (DeflateStream deflate = new DeflateStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            {
                deflate.Write(MemoryMarshal.AsBytes(pixels.AsSpan()));
            }

            writer.Write((int)packed.Length);
            writer.Write(packed.GetBuffer(), 0, (int)packed.Length);
        }

        private static int[] ReadPicture(BinaryReader reader, int size)
        {
            byte[] packed = reader.ReadBytes(reader.ReadInt32());
            int[] pixels = MapPage.NewPicture(size);
            using DeflateStream deflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
            deflate.ReadExactly(MemoryMarshal.AsBytes(pixels.AsSpan()));
            return pixels;
        }
    }
}
