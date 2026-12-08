using AssetsTools.NET;
using AssetsTools.NET.Extra;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UABEANext4.Logic.Progress;
using UABEANext4.Util;

namespace UABEANext4.Logic.CabMap;

// this lookup should be small enough that we can keep
// it entirely in memory. if for some reason we find
// that's not the case, we can change the format more
// friendly to on-disk lookup later down the road.
public class CabMapFile
{
    public string AbsoluteDataPath { get; set; } = string.Empty;
    public CabMapFileStringTable StringTable = new();
    public Dictionary<string, CabMapLookupEntry> FileToRelPath = [];
    public Dictionary<string, HashSet<int>> FileReferenceLookup = [];

    private const uint Magic = 0x6d626355;
    private const uint LatestVersion = 0;

    private static int ReadVarInt(AssetsFileReader reader)
    {
        var firstByte = reader.ReadByte();
        var sizeField = firstByte & 3;
        var value = sizeField switch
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

        return value;
    }

    private static void WriteVarInt(AssetsFileWriter writer, int value)
    {
        if (value < 0)
        {
            writer.Write((byte)3);
            writer.Write(value);
        }
        else if (value <= 0x3f)
        {
            writer.Write((byte)(value << 2));
        }
        else if (value <= 0x3fff)
        {
            writer.Write((byte)((value << 2) | 1));
            writer.Write((byte)(value >> 6));
        }
        else if (value <= 0x3fffff)
        {
            writer.Write((byte)((value << 2) | 2));
            writer.Write((ushort)(value >> 6));
        }
        else
        {
            writer.Write((byte)3);
            writer.Write(value);
        }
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
        byte[] fileHash, List<CabMapFilePair> duplicateFiles)
    {
        if (FileToRelPath.ContainsKey(key))
        {
            duplicateFiles.Add(new CabMapFilePair(key, filePath));
            return false;
        }

        var relPath = Path.GetRelativePath(dataPath, filePath);
        var relPathSplit = relPath.Split(Path.DirectorySeparatorChar);
        var indexList = relPathSplit.Select(StringTable.GetOrAddString).ToList();
        FileToRelPath[key] = new CabMapLookupEntry(indexList, fileHash);
        return true;
    }

    private HashSet<int> GetFileReferenceList(string key)
    {
        if (FileReferenceLookup.TryGetValue(key, out var indexList))
        {
            return indexList;
        }

        var newList = new HashSet<int>();
        FileReferenceLookup[key] = newList;
        return newList;
    }

    public static string GetBundleFileKeyPrefix(AssetBundleFile bundleFile, string bundleFilePath)
    {
        // special case when the file is specifically data.unity3d:
        // files inside are treated as if they were unpacked. in
        // other words, they have no prefix.
        var isDataUnity3d = Path.GetFileName(bundleFilePath) == "data.unity3d";
        if (isDataUnity3d)
        {
            return string.Empty;
        }

        // the prefix of any file in an archive is the first name of the serialized file
        // for example, if the first file is CAB-laurel.sharedassets, the prefix for
        // all files in the bundle - even for CAB-yanny - is archive:/CAB-laurel/...
        string? archiveDirName = null;
        foreach (var dirInfo in bundleFile.BlockAndDirInfo.DirectoryInfos)
        {
            if (dirInfo.IsSerialized)
            {
                archiveDirName = dirInfo.Name;
                // unsure if unity internally strips the first file's .sharedAssets
                // extension or if unity looks for the first non-sharedAssets
                // serialized file, but either way it should be the same behavior
                // assuming the base and sharedAssets files are ordered together.
                if (archiveDirName.EndsWith(".sharedAssets"))
                {
                    archiveDirName = archiveDirName[..^".sharedAssets".Length];
                }

                break;
            }
        }

        if (archiveDirName is null)
        {
            // we didn't find a serialized file. the caller should
            // probably have checked if there were serialized files.
            // we'll just return empty and let them deal with it.
            return string.Empty;
        }

        return "archive:/" + archiveDirName + "/";
    }

    public static string GetFileKey(AssetsFileInstance fileInst)
    {
        if (fileInst.parentBundle is null)
        {
            return fileInst.name;
        }

        var bundleFile = fileInst.parentBundle.file;
        return GetBundleFileKeyPrefix(bundleFile, fileInst.parentBundle.path) + fileInst.name;
    }

    public async Task<CabMapScanResult> Scan(string directory, ProgressService? progressSvc)
    {
        var duplicateFiles = new List<CabMapFilePair>();
        var failedFiles = new List<string>();

        var allFiles = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);

        ProgressScope? progress = null;
        try
        {
            if (progressSvc is not null)
                progress = await progressSvc.BeginAsync(allFiles.Length);

            for (int i = 0; i < allFiles.Length; i++)
            {
                var filePath = allFiles[i];
                progress?.Increment($"Scanning {Path.GetFileName(filePath)}...");

                try
                {
                    ScanFile(directory, filePath, duplicateFiles);
                }
                catch
                {
                    failedFiles.Add(filePath);
                }
            }

            AbsoluteDataPath = directory;
        }
        finally
        {
            if (progress is not null)
            {
                progress.Complete("Done.");
                progress.Dispose();
            }
        }


        return new CabMapScanResult(duplicateFiles, failedFiles);
    }

    private void ScanFile(string directory, string filePath, List<CabMapFilePair> duplicateFiles)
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
                return;
            }

            reader.Position = 0;

            var assetsFile = new AssetsFile();
            assetsFile.Read(reader);

            // todo: handle Resources/ folder
            var fileKey = Path.GetFileName(filePath);
            AddFileToLookup(fileKey, directory, filePath, fileHash, duplicateFiles);

            var fileKeyStrIndex = StringTable.GetOrAddString(fileKey);
            var externals = assetsFile.Metadata.Externals;
            foreach (var external in externals)
            {
                var refList = GetFileReferenceList(external.PathName);
                refList.Add(fileKeyStrIndex);
            }
        }
        else if (detectedType == DetectedFileType.BundleFile)
        {
            var fileHash = Sha1File(filePath);
            if (fileHash.Length == 0)
            {
                return;
            }

            reader.Position = 0;

            var bundleFile = new AssetBundleFile();
            bundleFile.Read(reader);

            // unpack pesky lzma bundles
            // todo: unpack large lzma bundles to temp directory?
            if (bundleFile.DataIsCompressed)
            {
                bundleFile = BundleHelper.UnpackBundle(bundleFile, false);
            }

            var dirInfos = bundleFile.BlockAndDirInfo.DirectoryInfos;
            if (!dirInfos.Any(info => info.IsSerialized))
            {
                return;
            }

            var archiveKeyPrefix = GetBundleFileKeyPrefix(bundleFile, filePath);
            foreach (var dirInfo in dirInfos)
            {
                var key = archiveKeyPrefix + dirInfo.Name;
                AddFileToLookup(key, directory, filePath, fileHash, duplicateFiles);

                if (dirInfo.IsSerialized)
                {
                    var assetsFileStream = new SegmentStream(
                        bundleFile.DataReader.BaseStream, dirInfo.Offset, dirInfo.DecompressedSize
                    );

                    var assetsFile = new AssetsFile();
                    assetsFile.Read(assetsFileStream);

                    var fileKeyStrIndex = StringTable.GetOrAddString(key);
                    var externals = assetsFile.Metadata.Externals;
                    foreach (var external in externals)
                    {
                        var refList = GetFileReferenceList(external.PathName);
                        refList.Add(fileKeyStrIndex);
                    }
                }
            }
        }
    }

    public void Read(AssetsFileReader reader)
    {
        reader.BigEndian = false;

        var magic = reader.ReadUInt32();
        if (magic != Magic)
        {
            return;
        }

        var version = reader.ReadInt32();
        if (version > LatestVersion)
        {
            return;
        }

        reader.Position += sizeof(long); // absoluteDataPathOffset

        StringTable.Clear();

        var stringTableEntryCount = ReadVarInt(reader);
        for (int i = 0; i < stringTableEntryCount; i++)
        {
            var entryLength = ReadVarInt(reader);
            StringTable.GetOrAddString(reader.ReadStringLength(entryLength));
        }

        var fileCount = ReadVarInt(reader);
        for (int i = 0; i < fileCount; i++)
        {
            var entryString = StringTable[ReadVarInt(reader)];

            var pathIndicesSize = ReadVarInt(reader);
            var indexList = new List<int>(pathIndicesSize);
            for (int j = 0; j < pathIndicesSize; j++)
            {
                indexList.Add(ReadVarInt(reader));
            }

            var fileHash = reader.ReadBytes(20);
            FileToRelPath[entryString] = new CabMapLookupEntry(indexList, fileHash);
        }

        var refCount = ReadVarInt(reader);
        for (int i = 0; i < refCount; i++)
        {
            var usedFile = StringTable[ReadVarInt(reader)];

            var fileUsersCount = ReadVarInt(reader);
            var referenceList = new HashSet<int>();
            for (int j = 0; j < fileUsersCount; j++)
            {
                // leaving this as an index to reduce duplicate strings
                referenceList.Add(ReadVarInt(reader));
            }

            FileReferenceLookup[usedFile] = referenceList;
        }

        AbsoluteDataPath = reader.ReadCountStringInt32();
        AbsoluteDataPath = AbsoluteDataPath.Replace('/', Path.DirectorySeparatorChar);
    }

    public void Write(AssetsFileWriter writer)
    {
        writer.BigEndian = false;

        writer.Write(Magic);
        writer.Write(LatestVersion);

        var absoluteDataPathOffsetPos = writer.Position;
        writer.Write((long)0); // absoluteDataPathOffset

        // add keys to string table if they haven't already been added
        foreach (var entry in FileToRelPath)
        {
            _ = StringTable.GetOrAddString(entry.Key);
        }
        foreach (var entry in FileReferenceLookup)
        {
            _ = StringTable.GetOrAddString(entry.Key);
        }

        WriteVarInt(writer, StringTable.Count);
        foreach (string entry in StringTable)
        {
            WriteVarInt(writer, entry.Length);
            writer.WriteRawString(entry);
        }

        WriteVarInt(writer, FileToRelPath.Count);
        foreach (var entry in FileToRelPath)
        {
            WriteVarInt(writer, StringTable.GetOrAddString(entry.Key));

            var pathIndices = entry.Value.PathIndices;
            WriteVarInt(writer, pathIndices.Count);
            foreach (var indexEntry in pathIndices)
            {
                WriteVarInt(writer, indexEntry);
            }

            // must be sure the hash is 20 bytes!
            var fileHash = entry.Value.FileHash;
            writer.Write(fileHash);
        }

        WriteVarInt(writer, FileReferenceLookup.Count);
        foreach (var entry in FileReferenceLookup)
        {
            WriteVarInt(writer, StringTable.GetOrAddString(entry.Key));

            WriteVarInt(writer, entry.Value.Count);
            foreach (var indexEntry in entry.Value)
            {
                WriteVarInt(writer, indexEntry);
            }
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

        relPath = Path.Combine(pathIndices.PathIndices.Select(idx => StringTable[idx]).ToArray());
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

    public List<string> GetReferencingFileKeys(string fileKey)
    {
        if (!FileReferenceLookup.TryGetValue(fileKey, out var indexList))
        {
            return [];
        }

        return indexList.Select(idx => StringTable[idx]).ToList();
    }
}

public readonly record struct CabMapFilePair(string Key, string SourceFile);

public readonly record struct CabMapProgress(float ProgressValue, string SourceFile);

public record CabMapScanResult(List<CabMapFilePair> DuplicateFiles, List<string> FailedFiles);

public record CabMapLookupEntry(List<int> PathIndices, byte[] FileHash);