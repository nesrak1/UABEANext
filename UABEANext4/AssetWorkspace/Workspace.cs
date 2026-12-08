using AssetsTools.NET;
using AssetsTools.NET.Cpp2IL;
using AssetsTools.NET.Extra;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicData;
using DynamicData.Binding;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using UABEANext4.Logic.CabMap;
using UABEANext4.Logic.Configuration;
using UABEANext4.Logic.Dialogs;
using UABEANext4.Plugins;
using UABEANext4.Util;

namespace UABEANext4.AssetWorkspace;

public partial class Workspace : ObservableObject, IDisposable
{
    private const string StrippedVersion = "0.0.0";
    private const string DefaultClassdataName = "classdata.tpk";

    public AssetsManager Manager { get; } = new AssetsManager();
    public PluginLoader Plugins { get; } = new PluginLoader();
    public AssetNamer Namer { get; }
    public ConfigurationValues ConfigSettings { get; }

    public SemaphoreSlim ModifyMutex { get; } = new SemaphoreSlim(1, 1);

    public CabMapFile? CabMap { get; set; } = null;

    private readonly SourceCache<WorkspaceItem, string> _items = new(item => item.Name);
    private readonly ReadOnlyObservableCollection<WorkspaceItem> _rootItems;
    private readonly IDisposable _rootItemsSubscription;

    // binded to by the gui and updates every 100ms from _items
    public ReadOnlyObservableCollection<WorkspaceItem> RootItems => _rootItems;
    // available for logic to see RootItems without a delay
    public IReadOnlyList<WorkspaceItem> RootItemsSnapshot =>
        _items.Items.Where(i => i.Parent is null).OrderBy(i => i.LoadIndex).ToList();

    //public ObservableCollection<WorkspaceItem> RootItems { get; } = [];
    //public ConcurrentDictionary<string, WorkspaceItem> ItemLookup { get; } = [];

    // items modified and unsaved
    public HashSet<WorkspaceItem> UnsavedItems { get; } = [];
    // items modified and saved
    // we track this since the base AssetsFile is still reading from the old file
    public HashSet<WorkspaceItem> ModifiedItems { get; } = [];

    public int NextLoadIndex => RootItems.Count != 0 ? RootItems.Max(i => i.LoadIndex) + 1 : 0;

    public delegate void MonoTemplateFailureEvent(string path);
    public event MonoTemplateFailureEvent? MonoTemplateLoadFailed;

    // keys of files we're working on but haven't been added to AssetsManager's file list yet
    private HashSet<string> _workingKeys = [];

    private bool _setMonoTempGeneratorsYet;

    private readonly IDialogService _dialogSvc;

    public Workspace(IDialogService dialogSvc, ConfigurationValues config, IScheduler? bgScheduler = null)
    {
        _dialogSvc = dialogSvc;
        ConfigSettings = config;

        var fixedScheduler = bgScheduler is not null
            ? bgScheduler
            : ImmediateScheduler.Instance;

        string classDataPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DefaultClassdataName);
        if (File.Exists(classDataPath))
            Manager.LoadClassPackage(classDataPath);

        string pluginsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins");
        Plugins.LoadPluginsInDirectory(pluginsPath);

        Manager.UseRefTypeManagerCache = true;
        Manager.UseTemplateFieldCache = true;
        Manager.UseQuickLookup = true;

        Namer = new AssetNamer(this);

        _rootItemsSubscription = _items.Connect()
            .Filter(item => item.Parent is null)
            .Buffer(TimeSpan.FromMilliseconds(100))
            .FlattenBufferResult()
            .ObserveOn(fixedScheduler)
            .SortAndBind(
                out _rootItems,
                SortExpressionComparer<WorkspaceItem>.Ascending(item => item.LoadIndex),
                new SortAndBindOptions
                {
                    ResetThreshold = int.MaxValue,
                    UseBinarySearch = true
                })
            .Subscribe();
    }

    public WorkspaceItem? LoadAnyFile(Stream stream, int loadOrder = -1, string path = "")
    {
        if (path == "" && stream is FileStream fs)
        {
            path = fs.Name;
        }

        var detectedType = FileTypeDetector.DetectFileType(new AssetsFileReader(stream), 0);
        if (detectedType == DetectedFileType.BundleFile)
        {
            stream.Position = 0;
            return LoadBundle(stream, loadOrder);
        }
        else if (detectedType == DetectedFileType.AssetsFile)
        {
            stream.Position = 0;
            return LoadAssets(stream, loadOrder);
        }
        else if (path.EndsWith(".resS") || path.EndsWith(".resource"))
        {
            return LoadResource(stream, loadOrder);
        }

        return null;
    }

    public bool TryGetItem(string name, [NotNullWhen(true)] out WorkspaceItem? item)
    {
        var lookup = _items.Lookup(name);
        item = lookup.HasValue ? lookup.Value : null;
        return lookup.HasValue;
    }

    private void ThrowIfManagerDuplicateBadBundle(BundleFileInstance bunInst, string dirInfKey)
    {
        // the manager may have files that the workspace doesn't have loaded
        // if the file was loaded directly into the manager. let's make sure
        // we're talking about the same file, otherwise it's also bad.
        if (Manager.FileLookup.TryGetValue(dirInfKey, out var managerFile))
        {
            var managerFileBundle = managerFile.parentBundle;
            if (managerFileBundle is null)
            {
                // we're trying to load a file from a bundle but apparently
                // this file isn't attached to a bundle. bad.
                throw new DuplicateWorkspaceFileException(dirInfKey, bunInst.path);
            }
            else
            {
                // if we're to this point, both this bundle and the one we just
                // "loaded" should have the same path. ditto for the assets file.
                if (Path.GetFullPath(managerFileBundle.path) != Path.GetFullPath(bunInst.path))
                {
                    throw new DuplicateWorkspaceFileException(dirInfKey, bunInst.path);
                }

                // at this point we've confirmed they're from the same bundle.
                // LoadAssetsFromBundle should handle the duplicate gracefully.
            }
        }
    }

    private void ThrowIfManagerDuplicateBadAssetsFile(Stream stream, string fileKey)
    {
        // this is not as possible as the bundle variant so we'll do our best.
        // this whole process is easy if the assets file is loaded from disk
        // since we can compare their paths. otherwise, we have to go purely
        // based on vibes.
        if (Manager.FileLookup.TryGetValue(fileKey, out var managerFile))
        {
            if (managerFile.AssetsStream is FileStream managerStream && stream is FileStream refStream)
            {
                // good, we can compare paths
                if (Path.GetFullPath(managerStream.Name) != Path.GetFullPath(refStream.Name))
                {
                    throw new DuplicateWorkspaceFileException(fileKey);
                }
            }
            else
            {
                // oof, all we can do now is compare streams
                if (managerFile.AssetsStream != stream)
                {
                    throw new DuplicateWorkspaceFileException(fileKey);
                }
            }
        }
    }

    public WorkspaceItem LoadBundle(Stream stream, int loadOrder = -1, string name = "")
    {
        // todo: don't always unpack to memory lol
        BundleFileInstance bunInst;
        if (stream is FileStream fs)
        {
            bunInst = Manager.LoadBundleFile(fs);
        }
        else
        {
            bunInst = Manager.LoadBundleFile(stream, name);
        }

        // keys we'll add to workingKeys to "lock" them
        var ourWorkingKeys = new List<string>();

        // check for duplicate files
        // we stop at the first one since any duplicates are bad
        lock (_workingKeys)
        {
            var dirInfs = bunInst.file.BlockAndDirInfo.DirectoryInfos;
            foreach (var dirInf in dirInfs)
            {
                var dirInfKey = AssetsManager.GetFileLookupKey(dirInf.Name);
                if (TryGetItem(dirInfKey, out _) || _workingKeys.Contains(dirInfKey))
                {
                    throw new DuplicateWorkspaceFileException(dirInfKey, bunInst.path);
                }

                ThrowIfManagerDuplicateBadBundle(bunInst, dirInfKey);

                ourWorkingKeys.Add(dirInfKey);
            }

            // no exception, so we're free to lock in these files now
            foreach (var keyToAdd in ourWorkingKeys)
            {
                _workingKeys.Add(keyToAdd);
            }
        }

        WorkspaceItem item;
        try
        {
            TryLoadClassDatabase(bunInst.file);

            item = new WorkspaceItem(this, bunInst, loadOrder);
            AddRootItem(item);
        }
        finally
        {
            // done with files, they are now part of AssetsManager
            // so we should let it handle things from now on
            lock (_workingKeys)
            {
                foreach (var keyToRemove in ourWorkingKeys)
                {
                    _workingKeys.Remove(keyToRemove);
                }
            }
        }

        return item;
    }

    public WorkspaceItem LoadAssets(Stream stream, int loadOrder = -1, string name = "")
    {
        // check if file is duplicate
        var fileVirtualPath = (stream is FileStream fkfs) ? fkfs.Name : name;
        var fileKey = AssetsManager.GetFileLookupKey(fileVirtualPath);

        lock (_workingKeys)
        {
            if (TryGetItem(fileKey, out _) || _workingKeys.Contains(fileKey))
            {
                throw new DuplicateWorkspaceFileException(fileVirtualPath);
            }

            ThrowIfManagerDuplicateBadAssetsFile(stream, fileKey);

            // no exception, so we're free to lock in this file
            _workingKeys.Add(fileKey);
        }

        WorkspaceItem item;
        try
        {
            AssetsFileInstance fileInst;
            if (stream is FileStream fs)
            {
                fileInst = Manager.LoadAssetsFile(fs);
            }
            else
            {
                fileInst = Manager.LoadAssetsFile(stream, name);
            }

            TryLoadClassDatabase(fileInst.file);

            FixupAssetsFile(fileInst);

            item = new WorkspaceItem(fileInst, loadOrder);
            AddRootItem(item);
        }
        finally
        {
            lock (_workingKeys)
            {
                _workingKeys.Remove(fileKey);
            }
        }

        return item;
    }

    public WorkspaceItem LoadAssetsFromBundle(BundleFileInstance bunInst, int index)
    {
        var dirInf = BundleHelper.GetDirInfo(bunInst.file, index);
        var fileInst = Manager.LoadAssetsFileFromBundle(bunInst, index);

        TryLoadClassDatabase(fileInst.file);

        FixupAssetsFile(fileInst);

        var item = new WorkspaceItem(dirInf.Name, fileInst, -1, WorkspaceItemType.AssetsFile);
        return item;
    }

    private void FixupAssetsFile(AssetsFileInstance fileInst)
    {
        if (fileInst.file.AssetInfos is not RangeObservableCollection<AssetFileInfo>)
        {
            var assetInsts = new RangeObservableCollection<AssetFileInfo>();
            var tmp = new List<AssetFileInfo>();
            var maxNameLen = ConfigSettings.ListingNameLength;
            foreach (var info in fileInst.file.AssetInfos)
            {
                var asset = new AssetInst(fileInst, info);
                asset.AssetName = Namer.GetAssetName(asset, true, maxNameLen);

                tmp.Add(asset);
            }
            assetInsts.AddRange(tmp);
            fileInst.file.Metadata.AssetInfos = assetInsts;
            fileInst.file.GenerateQuickLookup();
        }
    }

    public void TryLoadClassDatabase(AssetBundleFile file)
    {
        if (Manager.ClassDatabase == null)
        {
            var fileVersion = file.Header.EngineVersion;
            if (fileVersion != StrippedVersion)
            {
                Manager.LoadClassDatabaseFromPackage(fileVersion);
            }
        }
    }

    public void TryLoadClassDatabase(AssetsFile file)
    {
        if (Manager.ClassDatabase == null)
        {
            var metadata = file.Metadata;
            var fileVersion = metadata.UnityVersion;
            if (fileVersion != StrippedVersion)
            {
                Manager.LoadClassDatabaseFromPackage(fileVersion);
            }
        }
    }

    public WorkspaceItem LoadResource(Stream stream, int loadOrder = -1, string name = "")
    {
        if (name == "" && stream is FileStream fs)
        {
            name = Path.GetFileName(fs.Name);
        }

        WorkspaceItem item = new WorkspaceItem(name, stream, loadOrder, WorkspaceItemType.ResourceFile);
        AddRootItem(item);

        return item;
    }

    internal void AddRootItem(WorkspaceItem item)
    {
        _items.AddOrUpdate(item);
    }

    internal void AddChildItem(WorkspaceItem item, WorkspaceItem parent)
    {
        // loadorder ignored here
        parent.Children.Add(item);
        item.Parent = parent;
        _items.AddOrUpdate(item);
    }

    // should be nullable
    public AssetTypeTemplateField GetTemplateField(AssetInst asset, bool skipMonoBehaviourFields = false)
    {
        AssetReadFlags readFlags = AssetReadFlags.None;
        if (skipMonoBehaviourFields && asset.Type == AssetClassID.MonoBehaviour)
        {
            readFlags |= AssetReadFlags.SkipMonoBehaviourFields | AssetReadFlags.ForceFromCldb;
        }

        return Manager.GetTemplateBaseField(asset.FileInstance, asset, readFlags);
    }

    public AssetTypeTemplateField GetTemplateField(AssetsFileInstance fileInst, AssetFileInfo info, bool skipMonoBehaviourFields = false)
    {
        AssetReadFlags readFlags = AssetReadFlags.None;
        if (skipMonoBehaviourFields && info.TypeId == (int)AssetClassID.MonoBehaviour)
        {
            readFlags |= AssetReadFlags.SkipMonoBehaviourFields | AssetReadFlags.ForceFromCldb;
        }

        return Manager.GetTemplateBaseField(fileInst, info, readFlags);
    }

    public void CheckAndSetMonoTempGenerators(AssetsFileInstance fileInst, AssetFileInfo? info)
    {
        bool isValidMono = info == null || info.TypeId == (int)AssetClassID.MonoBehaviour || info.TypeId < 0;
        if (isValidMono && !_setMonoTempGeneratorsYet && !fileInst.file.Metadata.TypeTreeEnabled)
        {
            string dataDir = PathUtils.GetAssetsFileDirectory(fileInst);
            bool success = SetMonoTempGenerators(dataDir);
            if (!success)
            {
                MonoTemplateLoadFailed?.Invoke(dataDir);
            }
        }
    }

    private bool SetMonoTempGenerators(string fileDir)
    {
        if (!_setMonoTempGeneratorsYet)
        {
            _setMonoTempGeneratorsYet = true;

            string managedDir = Path.Combine(fileDir, "Managed");
            FindCpp2IlFilesResult il2cppFiles = FindCpp2IlFiles.Find(fileDir);

            bool managedExists = Directory.Exists(managedDir);
            bool il2cppExists = il2cppFiles.success;

            if (managedExists && (!il2cppExists || ConfigSettings.UseManagedOverIl2cpp))
            {
                bool hasDll = Directory.GetFiles(managedDir, "*.dll").Length > 0;
                if (hasDll)
                {
                    Manager.MonoTempGenerator = new MonoCecilTempGenerator(managedDir);
                    return true;
                }
            }

            if (il2cppExists)
            {
                Manager.MonoTempGenerator = new Cpp2IlTempGenerator(il2cppFiles.metaPath, il2cppFiles.asmPath);
                return true;
            }
        }
        return false;
    }

    public AssetFileInfo? GetAssetFileInfo(AssetsFileInstance fileInst, AssetTypeValueField pptrField)
    {
        return GetAssetFileInfo(fileInst, pptrField["m_FileID"].AsInt, pptrField["m_PathID"].AsLong);
    }

    public AssetFileInfo? GetAssetFileInfo(AssetsFileInstance fileInst, int fileId, long pathId)
    {
        if (fileId != 0)
        {
            fileInst = fileInst.GetDependency(Manager, fileId - 1);
        }
        if (fileInst == null)
        {
            return null;
        }

        return fileInst.file.GetAssetInfo(pathId);
    }

    public AssetInst? GetAssetInst(AssetsFileInstance fileInst, AssetTypeValueField pptrField)
    {
        return GetAssetInst(fileInst, pptrField["m_FileID"].AsInt, pptrField["m_PathID"].AsLong);
    }

    public AssetInst? GetAssetInst(AssetsFileInstance fileInst, int fileId, long pathId)
    {
        if (fileId != 0)
        {
            fileInst = fileInst.GetDependency(Manager, fileId - 1);
            fileId = 0;
        }
        AssetFileInfo? info = GetAssetFileInfo(fileInst, fileId, pathId);

        if (info == null)
        {
            return null;
        }
        else if (info is AssetInst inst)
        {
            return inst;
        }
        else
        {
            return new AssetInst(fileInst, info);
        }
    }

    public AssetTypeValueField? GetBaseField(AssetInst asset)
    {
        return GetBaseField(asset.FileInstance, asset.PathId);
    }

    public AssetTypeValueField? GetBaseField(AssetsFileInstance fileInst, long pathId)
    {
        return GetBaseField(fileInst, 0, pathId);
    }

    public AssetTypeValueField? GetBaseField(AssetsFileInstance fileInst, AssetTypeValueField pptrField)
    {
        return GetBaseField(fileInst, pptrField["m_FileID"].AsInt, pptrField["m_PathID"].AsLong);
    }

    public AssetTypeValueField? GetBaseField(AssetsFileInstance fileInst, int fileId, long pathId)
    {
        if (fileId != 0)
        {
            fileInst = fileInst.GetDependency(Manager, fileId - 1);
        }
        if (fileInst == null)
        {
            return null;
        }

        AssetFileInfo? info = fileInst.file.GetAssetInfo(pathId);
        if (info == null)
        {
            return null;
        }

        CheckAndSetMonoTempGenerators(fileInst, info);

        // negative target platform seems to indicate an editor version
        AssetReadFlags readFlags = AssetReadFlags.None;
        if ((int)fileInst.file.Metadata.TargetPlatform < 0)
        {
            readFlags |= AssetReadFlags.PreferEditor;
        }

        try
        {
            return Manager.GetBaseField(fileInst, info, readFlags);
        }
        catch (ObjectDisposedException)
        {
            // rethrow exceptions caused by file being closed. we want to know about
            // these since they are different than just "asset failed to read".
            throw;
        }
        catch
        {
            return null;
        }
    }

    public void Dirty(WorkspaceItem item)
    {
        UnsavedItems.Add(item);
        ModifiedItems.Add(item);
        if (item.Parent != null)
        {
            Dirty(item.Parent);
        }
    }

    public void Close(WorkspaceItem item)
    {
        if (!item.Loaded || !RootItems.Contains(item))
            return;

        var itemObj = item.Object;
        if (item.ObjectType == WorkspaceItemType.ResourceFile)
        {
            var stream = (Stream)itemObj;
            stream.Close();
        }
        else if (item.ObjectType == WorkspaceItemType.BundleFile)
        {
            var bunInst = (BundleFileInstance)itemObj;
            Manager.UnloadBundleFile(bunInst);
        }
        else if (item.ObjectType == WorkspaceItemType.AssetsFile && item.Parent is null)
        {
            var fileInst = (AssetsFileInstance)itemObj;
            Manager.UnloadAssetsFile(fileInst);
        }

        _items.Edit(ua =>
        {
            ua.Remove(item);
            ua.Remove(item.Children);
        });
        UnsavedItems.Remove(item);
        ModifiedItems.Remove(item);

        // we currently don't support more than one level of children
        foreach (var childItem in item.Children)
        {
            UnsavedItems.Remove(childItem);
            ModifiedItems.Remove(childItem);
        }
    }

    public void CloseAll()
    {
        foreach (var item in RootItems)
        {
            if (item.ObjectType == WorkspaceItemType.ResourceFile && item.Loaded)
            {
                var stream = (Stream)item.Object;
                stream.Close();
            }
        }
        Manager.UnloadAll();
        Manager.UnloadClassDatabase();
        Manager.MonoTempGenerator = null;
        _setMonoTempGeneratorsYet = false;
        _items.Clear();
        UnsavedItems.Clear();
        ModifiedItems.Clear();
        CabMap = null;
    }

    public void RenameFile(WorkspaceItem wsItem, string newName)
    {
        var oldName = wsItem.Name;
        if (oldName != newName)
        {
            if (wsItem.Object is AssetsFileInstance fileInst)
            {
                fileInst.name = newName;
            }
            else if (wsItem.Object is BundleFileInstance bunInst)
            {
                bunInst.name = newName;
            }

            wsItem.Name = newName;
            wsItem.Update(nameof(wsItem.Name));
            Dirty(wsItem);

            _items.RemoveKey(oldName);
            _items.AddOrUpdate(wsItem);
        }
    }

    public WorkspaceItem? FindWorkspaceItemByInstance(AssetsFileInstance fileInst)
    {
        // todo: keying needs to be a generic method
        var key = fileInst.name;

        if (TryGetItem(key, out var wsItem))
            return wsItem;

        // no match? try bfs searching starting at the root
        // we pass the null since this is the last resort option
        return FindWorkspaceItemBfs(i =>
            i.Object is AssetsFileInstance thisFileInst && thisFileInst == fileInst
        );
    }

    public WorkspaceItem? FindWorkspaceItemByInstance(BundleFileInstance bunInst)
    {
        // todo: keying needs to be a generic method
        var key = bunInst.name;

        if (TryGetItem(key, out var wsItem))
            return wsItem;

        return FindWorkspaceItemBfs(i =>
            i.Object is BundleFileInstance thisBunInst && thisBunInst == bunInst
        );
    }

    private WorkspaceItem? FindWorkspaceItemBfs(Func<WorkspaceItem, bool> predicate)
    {
        var searchQueue = new Queue<WorkspaceItem>(RootItems);
        while (searchQueue.Count > 0)
        {
            var current = searchQueue.Dequeue();

            if (predicate(current))
                return current;

            if (current.Children != null)
            {
                foreach (var child in current.Children)
                {
                    searchQueue.Enqueue(child);
                }
            }
        }

        return null;
    }

    public void Dispose()
    {
        _rootItemsSubscription.Dispose();
        _items.Dispose();
    }
}
