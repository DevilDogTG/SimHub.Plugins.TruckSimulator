using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.GameFiles;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

/// <summary>
/// Writes a HashFS v2 archive the way the game's own are laid out (see <see cref="HashFsV2Archive"/>): files stored
/// (compression 0) or zlib (1), a folder listing for every folder, zlib entry and metadata tables.
/// </summary>
internal static class HashFsV2Writer
{
    /// <summary>
    /// Writes an archive.
    /// </summary>
    /// <param name="path">The <c>.scs</c> file to write.</param>
    /// <param name="files">Each file's path, bytes and whether to zlib it.</param>
    /// <param name="salt">The salt written in front of each hashed path, 0 for none.</param>
    /// <param name="textures">Textures (<c>.tobj</c> entries): an image item (size, format) and mip 0 as the mip tail,
    /// stored, rows packed (pitch alignment 1).</param>
    public static void Write(
        string path,
        IReadOnlyDictionary<string, (byte[] Data, bool Zlib)> files,
        ushort salt = 0,
        IReadOnlyDictionary<string, (int Width, int Height, DxgiFormat Format, byte[] Pixels)>? textures = null)
    {
        textures ??= new Dictionary<string, (int, int, DxgiFormat, byte[])>();
        // Folder listings: u32 count, a length byte per name, then the names; a sub-folder's name starts with '/'.
        var folders = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal) { [""] = new(StringComparer.Ordinal) };
        foreach (var file in files.Keys.Concat(textures.Keys))
        {
            var parts = file.Split('/');
            var parent = "";
            for (var i = 0; i < parts.Length; i++)
            {
                if (!folders.TryGetValue(parent, out var names))
                {
                    folders[parent] = names = new SortedSet<string>(StringComparer.Ordinal);
                }

                names.Add(i == parts.Length - 1 ? parts[i] : "/" + parts[i]);
                parent = parent.Length == 0 ? parts[i] : parent + "/" + parts[i];
            }
        }

        var entries = new List<(string Path, int Type, byte[] Data, bool Zlib)>();
        entries.AddRange(files.Select(f => (f.Key, HashFsV2Archive.TypePlain, f.Value.Data, f.Value.Zlib)));
        entries.AddRange(folders.Select(f => (f.Key, HashFsV2Archive.TypeDirectory, Listing(f.Value), true)));

        using var stream = new MemoryStream();
        stream.Write(new byte[48]);
        var entryTable = new MemoryStream();
        var metadata = new List<uint>();
        foreach (var (entryPath, type, data, zlib) in entries)
        {
            Align(stream);
            var stored = zlib ? Zlib(data) : data;
            var offset = stream.Position;
            stream.Write(stored);

            // One item word, then its four data words.
            var item = metadata.Count;
            metadata.Add(((uint)type << 24) | (uint)(item + 1));
            metadata.Add(((zlib ? 1u : 0u) << 28) | (uint)stored.Length);
            metadata.Add((uint)data.Length);
            metadata.Add(0);
            metadata.Add((uint)(offset / 16));

            entryTable.Write(BitConverter.GetBytes(CityHash.Hash64(salt == 0 ? entryPath : salt + entryPath)));
            entryTable.Write(BitConverter.GetBytes((uint)item));
            entryTable.Write(BitConverter.GetBytes((ushort)1));
            entryTable.Write(BitConverter.GetBytes((ushort)0));
        }

        foreach (var (texturePath, (width, height, format, pixels)) in textures)
        {
            Align(stream);
            var offset = stream.Position;
            stream.Write(pixels);

            // Two item words (image, mip tail), then the image's two data words and the chunk's four.
            var item = metadata.Count;
            metadata.Add(((uint)HashFsV2Archive.TypeImage << 24) | (uint)(item + 2));
            metadata.Add(((uint)HashFsV2Archive.TypeMipTail << 24) | (uint)(item + 4));
            metadata.Add((uint)(((height - 1) << 16) | (width - 1)));
            metadata.Add((uint)format << 4);
            metadata.Add((uint)pixels.Length);
            metadata.Add((uint)pixels.Length);
            metadata.Add(0);
            metadata.Add((uint)(offset / 16));

            entryTable.Write(BitConverter.GetBytes(CityHash.Hash64(salt == 0 ? texturePath : salt + texturePath)));
            entryTable.Write(BitConverter.GetBytes((uint)item));
            entryTable.Write(BitConverter.GetBytes((ushort)2));
            entryTable.Write(BitConverter.GetBytes((ushort)0));
        }

        var entryBytes = Zlib(entryTable.ToArray());
        var entryOffset = stream.Position;
        stream.Write(entryBytes);
        var metadataBytes = Zlib(metadata.SelectMany(BitConverter.GetBytes).ToArray());
        var metadataOffset = stream.Position;
        stream.Write(metadataBytes);

        var header = new MemoryStream();
        header.Write(Encoding.ASCII.GetBytes("SCS#"));
        header.Write(BitConverter.GetBytes((ushort)2));
        header.Write(BitConverter.GetBytes(salt));
        header.Write(Encoding.ASCII.GetBytes("CITY"));
        header.Write(BitConverter.GetBytes((uint)(entries.Count + textures.Count)));
        header.Write(BitConverter.GetBytes((uint)entryBytes.Length));
        header.Write(BitConverter.GetBytes((uint)metadata.Count));
        header.Write(BitConverter.GetBytes((uint)metadataBytes.Length));
        header.Write(BitConverter.GetBytes((ulong)entryOffset));
        header.Write(BitConverter.GetBytes((ulong)metadataOffset));
        var bytes = stream.ToArray();
        header.ToArray().CopyTo(bytes, 0);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Zlib data as the game stores it: a 2-byte header, deflate, Adler-32.</summary>
    public static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }

        return output.ToArray();
    }

    private static byte[] Listing(SortedSet<string> names)
    {
        var listing = new MemoryStream();
        listing.Write(BitConverter.GetBytes((uint)names.Count));
        foreach (var name in names)
        {
            listing.WriteByte((byte)Encoding.UTF8.GetByteCount(name));
        }

        foreach (var name in names)
        {
            listing.Write(Encoding.UTF8.GetBytes(name));
        }

        return listing.ToArray();
    }

    private static void Align(MemoryStream stream)
    {
        while (stream.Position % 16 != 0)
        {
            stream.WriteByte(0);
        }
    }
}
