using AssetsTools.NET;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UABEANext4.Util;

namespace UABEANext4.Logic.CabMap;

// this lookup should be small enough that we can keep
// it entirely in memory. if for some reason we find
// that's not the case, we can change the format more
// friendly to on-disk lookup later down the road.
public class CabMapFile
{
    public string AbsoluteDataPath { get; set; } = string.Empty;
    public List<string> StringTable = [];
    public Dictionary<string, CabMapLookupEntry> FileToRelPath = [];

    private static int ReadVarInt(AssetsFileReader reader)
    {
        var firstByte = reader.ReadByte();
        var sizeField = firstByte & 3;
        return sizeField switch
        {
            0 => firstByte >> 2,
            1 => (reader.ReadByte() << 6) | (firstByte >> 2),
            2 => (reader.ReadUInt16() << 6) | (firstByte >> 2),
            // we couldn't get a full 32-bit number with 24 bits + 6 bits,
            // so just read an entire 32-bit number instead.
            // also, this is the only path that supports negative numbers.
            // we don't really need negative, but just in case, it's here.
            _ => reader.ReadInt32()
        };
    }

    private static void WriteVarInt(AssetsFileWriter writer, int value)
    {
        if (value < 0)
        {
            writer.Write((byte)3);
            writer.Write(value);
        }

        if (value <= 0x3f)
        {
            writer.Write((byte)(value << 2));
        }
        else if (value <= 0x3fff)
        {
            writer.Write((byte)(((value & 0x3f) << 2) | 1));
            writer.Write((byte)(value >> 6));
        }
        else if (value <= 0x3fffff)
        {
            writer.Write((byte)(((value & 0x3f) << 2) | 2));
            writer.Write((ushort)(value >> 6));
        }
        else
        {
            writer.Write((byte)3);
            writer.Write(value);
        }
    }

    private int GetOrAddString(string value)
    {
        var index = StringTable.IndexOf(value);
        if (index == -1)
        {
            index = StringTable.Count;
            StringTable.Add(value);
        }

        return index;
    }

    private static byte[] Sha1File(string filePath)
    {
        try
        {
            using var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hashBytes = SHA1.HashData(stream);
            return hashBytes;
        }
        catch
        {
            return [];
        }
    }

    private bool AddFileToLookup(
        string key, string dataPath, string filePath,
        byte[] fileHash, List<(string, string)> duplicateFiles)
    {
        if (FileToRelPath.ContainsKey(key))
        {
            duplicateFiles.Add((key, filePath));
            return false;
        }

        var relPath = Path.GetRelativePath(dataPath, filePath);
        var relPathSplit = relPath.Split(Path.DirectorySeparatorChar);
        var indexList = relPathSplit.Select(GetOrAddString).ToList();
        FileToRelPath[key] = new CabMapLookupEntry(indexList, fileHash);
        return true;
    }

    public void Scan(string directory, out List<(string, string)> duplicateFiles)
    {
        duplicateFiles = [];
        foreach (var filePath in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            using var reader = new AssetsFileReader(filePath);
            var detectedType = FileTypeDetector.DetectFileType(reader, 0);
            if (detectedType == DetectedFileType.AssetsFile)
            {
                // if file hashing goes wrong, we probably can't
                // read the file (permissions?). skip this one.
                var fileHash = Sha1File(filePath);
                if (fileHash.Length == 0)
                {
                    continue;
                }

                AddFileToLookup(Path.GetFileName(filePath), directory, filePath, fileHash, duplicateFiles);
            }
            else if (detectedType == DetectedFileType.BundleFile)
            {
                var fileHash = Sha1File(filePath);
                if (fileHash.Length == 0)
                {
                    continue;
                }

                var bundleFile = new AssetBundleFile();
                bundleFile.Read(reader);

                var dirInfos = bundleFile.BlockAndDirInfo.DirectoryInfos;

                // the "directory" of an archive is the first serialized file
                string? archiveDirName = null;
                foreach (var dirInfo in dirInfos)
                {
                    if (dirInfo.IsSerialized)
                    {
                        archiveDirName = dirInfo.Name;
                        // unsure if unity internally strips the first file's .sharedAssets
                        // extension or if unity looks for the first non-sharedAssets
                        // serialized file, but either way it should be the same behavior
                        // assuming the base and sharedAssets files are ordered together
                        if (archiveDirName.EndsWith(".sharedAssets"))
                        {
                            archiveDirName = archiveDirName[..^".sharedAssets".Length];
                        }

                        break;
                    }
                }

                if (archiveDirName is null)
                {
                    // shouldn't happen unless this is a typetree bundle,
                    // in which case skipping is totally okay
                    continue;
                }

                var archiveKeyPrefix = "archive:/" + archiveDirName + "/";
                foreach (var dirInfo in dirInfos)
                {
                    var key = archiveKeyPrefix + dirInfo.Name;
                    AddFileToLookup(key, directory, filePath, fileHash, duplicateFiles);
                }
            }
        }

        AbsoluteDataPath = directory;
    }

    public void Read(AssetsFileReader reader)
    {
        reader.BigEndian = false;
        reader.Position += sizeof(long); // absoluteDataPathOffset

        var stringTableEntryCount = ReadVarInt(reader);
        for (int i = 0; i < stringTableEntryCount; i++)
        {
            var entryLength = ReadVarInt(reader);
            StringTable.Add(reader.ReadStringLength(entryLength));
        }

        var fileCount = ReadVarInt(reader);
        for (int i = 0; i < fileCount; i++)
        {
            var entryStringSize = ReadVarInt(reader);

            var isArchiveEntry = (entryStringSize & 1) != 0;
            var entryString = isArchiveEntry
                ? "archive:/" + reader.ReadStringLength(entryStringSize >> 1)
                : reader.ReadStringLength(entryStringSize >> 1);

            var pathIndicesSize = ReadVarInt(reader);
            var indexList = new List<int>(pathIndicesSize);
            for (int j = 0; j < pathIndicesSize; j++)
            {
                indexList.Add(ReadVarInt(reader));
            }

            var fileHash = reader.ReadBytes(20);
            FileToRelPath[entryString] = new CabMapLookupEntry(indexList, fileHash);
        }

        AbsoluteDataPath = reader.ReadCountStringInt32();
        AbsoluteDataPath = AbsoluteDataPath.Replace('/', Path.DirectorySeparatorChar);
    }

    public void Write(AssetsFileWriter writer)
    {
        writer.BigEndian = false;

        var absoluteDataPathOffsetPos = writer.Position;
        writer.Write((long)0); // absoluteDataPathOffset

        WriteVarInt(writer, StringTable.Count);
        foreach (string entry in StringTable)
        {
            WriteVarInt(writer, entry.Length);
            writer.WriteRawString(entry);
        }

        WriteVarInt(writer, FileToRelPath.Count);
        foreach (var entry in FileToRelPath)
        {
            var startsWithArchive = entry.Key.StartsWith("archive:/");
            var archiveFlag = startsWithArchive ? 1 : 0;
            var archiveStrippedKey = startsWithArchive
                ? entry.Key["archive:/".Length..]
                : entry.Key;

            WriteVarInt(writer, (archiveStrippedKey.Length << 1) | archiveFlag);
            writer.WriteRawString(archiveStrippedKey);

            var pathIndices = entry.Value.PathIndices;
            WriteVarInt(writer, pathIndices.Count);
            foreach (var indexEntry in pathIndices)
            {
                WriteVarInt(writer, indexEntry);
            }

            var fileHash = entry.Value.FileHash;
            writer.Write(fileHash);
        }

        var absoluteDataPathOffset = writer.Position;
        var fixedAbsoluteDataPath = AbsoluteDataPath.Replace(Path.DirectorySeparatorChar, '/');
        writer.WriteCountStringInt32(fixedAbsoluteDataPath);

        writer.Position = absoluteDataPathOffsetPos;
        writer.Write(absoluteDataPathOffset);

        writer.Flush();
    }

    public bool TryGetRelPath(string fileName, [NotNullWhen(true)] out string? relPath)
    {
        if (!FileToRelPath.TryGetValue(fileName, out var pathIndices))
        {
            relPath = null;
            return false;
        }

        relPath = string.Join(',', pathIndices.PathIndices.Select(idx => StringTable[idx]));
        return true;
    }

    public bool TryGetFullPath(string fileName, [NotNullWhen(true)] out string? fullPath)
    {
        if (!TryGetRelPath(fileName, out var relPath))
        {
            fullPath = null;
            return false;
        }

        fullPath = Path.Combine(AbsoluteDataPath, relPath);
        return true;
    }
}

public record CabMapLookupEntry(List<int> PathIndices, byte[] FileHash);