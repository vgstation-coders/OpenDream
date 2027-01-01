using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;
using OpenDreamShared.Network.Messages;
using OpenDreamShared.Resources;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamRuntime.Resources;

public sealed partial class DreamResourceManager {
    [Dependency] private IServerNetManager _netManager = default!;
    [Dependency] private IStatusHost _statusHost = default!;
    [Dependency] private IDependencyCollection _dependencyCollection = default!;
    [Dependency] private ISerializationManager _serializationManager = default!;

    public string RootPath { get; private set; } = default!;
    public DMFResource? InterfaceFile { get; private set; }

    /// <summary>
    /// The skins players can pick, by <see cref="SkinPath"/>: the game's own (<see cref="InterfaceFile"/>) and any others
    /// it included, which isn't BYOND behaviour
    /// </summary>
    public IReadOnlyDictionary<string, DMFResource> Skins => _skins;

    /// <summary>The <see cref="SkinPath"/> of <see cref="InterfaceFile"/>, or null if the game has no interface</summary>
    public string? DefaultSkin { get; private set; }

    private readonly Dictionary<string, DMFResource> _skins = new();

    /// <summary>
    /// The fonts compiled into the game, by file name without a path. Players get them without a browse_rsc().
    /// </summary>
    public IReadOnlyDictionary<string, DreamResource> Fonts => _fonts;

    private readonly Dictionary<string, DreamResource> _fonts = new();

    /// <summary>
    /// Icons generated from /icon objects, by how the /icon was made
    /// </summary>
    public readonly GeneratedIconCache GeneratedIcons = new(GeneratedIconCacheSize);

    private const int GeneratedIconCacheSize = 4096;

    private DreamAczProvider _aczProvider = default!;
    private readonly List<DreamResource> _resourceCache = new();
    private readonly Dictionary<string, int> _resourcePathToId = new();
    private readonly Dictionary<string, DreamResource> _fileCopies = new(); // The latest fcopy_rsc() copy of each file
    private readonly Dictionary<string, IconResource> _md5ToGeneratedIcon = new();
    private readonly Dictionary<(string Name, string Hash), DreamResource> _uploads = new();
    private readonly List<string> _queuedResourceLoads = new();

    private ISawmill _sawmill = default!;

    public void PreInitialize() {
        _sawmill = Logger.GetSawmill("opendream.res");
        _netManager.RegisterNetMessage<MsgRequestResource>(RxRequestResource);
        _netManager.RegisterNetMessage<MsgResource>();
        _netManager.RegisterNetMessage<MsgNotifyResourceUpdate>();
        _netManager.RegisterNetMessage<MsgLookupIcon3D>(RxLookupIcon3D);
        _netManager.RegisterNetMessage<MsgLookupIcon3DResponse>();
    }

    public void Initialize(string rootPath, string[] resources, string? interfaceFile, string[]? alternateInterfaces = null) {
        _resourceCache.Clear();
        _resourcePathToId.Clear();
        _fileCopies.Clear();
        _queuedResourceLoads.Clear();
        _fonts.Clear();

        // Resource IDs start over, so forget the icons generated with the old ones
        _md5ToGeneratedIcon.Clear();
        GeneratedIcons.Clear();

        // An empty resource path is the console
        _resourceCache.Add(new ConsoleOutputResource());
        _resourcePathToId.Add(string.Empty, 0);

        RootPath = rootPath;

        // Used to ensure external DLL calls see a consistent current directory.
        Directory.SetCurrentDirectory(RootPath);

        _sawmill.Debug($"Resource root path set to {RootPath}");

        // Immediately build list of resources from rsc.
        for (var i = 0; i < resources.Length; i++) {
            var resource = resources[i];
            var loaded = LoadOrGetResource(resource);
            // Resource IDs must be consistent with the ordering, or else packaged resources will mismatch.
            // First resource is the hardcoded console resource
            DebugTools.Assert(loaded.Id == i + 1, "Resource IDs not consistent!");

            if (loaded.IsFont)
                _fonts[Path.GetFileName(resource)] = loaded; // The last of those with the same name, as in BYOND
        }

        // Only now load what those resources queued, such as a skin's images, so it doesn't take their IDs
        ProcessQueuedResourceLoads();

        _aczProvider = new DreamAczProvider(_dependencyCollection, rootPath, resources);
        _statusHost.SetMagicAczProvider(_aczProvider);
        _statusHost.SetFullHybridAczProvider(_aczProvider);

        _skins.Clear();
        InterfaceFile = null;
        DefaultSkin = null;
        if (!string.IsNullOrWhiteSpace(interfaceFile)) {
            InterfaceFile = LoadSkin(rootPath, interfaceFile);
            DefaultSkin = SkinPath(interfaceFile);
        }

        foreach (var alternate in alternateInterfaces ?? []) {
            LoadSkin(rootPath, alternate);
        }
    }

    /// <summary>
    /// How a skin is named to clients: its path in the game's folder, with forward slashes wherever it was compiled
    /// </summary>
    public static string SkinPath(string interfaceFile) {
        return interfaceFile.Replace('\\', '/');
    }

    private DMFResource LoadSkin(string rootPath, string interfaceFile) {
        if (!DoesFileExist(interfaceFile))
            throw new FileNotFoundException("Interface DMF not found at " + Path.Join(rootPath, interfaceFile));

        var skin = (DMFResource)LoadResource(interfaceFile);
        _skins[SkinPath(interfaceFile)] = skin;
        return skin;
    }

    public bool DoesFileExist(string? resourcePath) {
        return File.Exists(resourcePath);
    }

    public bool DoesDirectoryExist(string? path) {
        return Directory.Exists(path);
    }

    public DreamResource LoadResource(string resourcePath) {
        var resource = LoadOrGetResource(resourcePath);

        ProcessQueuedResourceLoads();
        return resource;
    }

    /// <summary>
    /// Loads a resource, or gets it if it's already loaded, and leaves the ones it queued with
    /// <see cref="QueueResourceLoad"/> for <see cref="ProcessQueuedResourceLoads"/>
    /// </summary>
    private DreamResource LoadOrGetResource(string resourcePath) {
        DreamResource resource;
        int resourceId;

        DreamResource GetResource() {
            // Create a new type of resource based on its extension
            switch (Path.GetExtension(resourcePath)) {
                case ".dmf":
                    resource = new DMFResource(resourceId, resourcePath, resourcePath, _serializationManager);
                    break;
                case ".dmi":
                case ".png":
                case ".bmp":
                case ".gif":
                case ".jpg":
                case ".jpeg":
                    resource = new IconResource(resourceId, resourcePath, resourcePath);
                    break;
                case ".rsi": // RT-specific, not in BYOND
                    // TODO implement other icon file types
                    goto default;

                default:
                    resource = new DreamResource(resourceId, resourcePath, resourcePath);
                    break;
            }

            return resource;
        }

        if (_resourcePathToId.TryGetValue(resourcePath, out resourceId)) {
            resource = _resourceCache[resourceId];
        } else {
            resourceId = _resourceCache.Count;
            resource = GetResource();
            _resourceCache.Add(resource);
            _resourcePathToId.Add(resourcePath, resourceId);
        }

        return resource;
    }

    public void QueueResourceLoad(string resourcePath) {
        _queuedResourceLoads.Add(resourcePath);
    }

    public void ProcessQueuedResourceLoads() {
        while(_queuedResourceLoads.Any()) {
            LoadResource(_queuedResourceLoads.Pop());
        }
    }

    public bool TryLoadResource(int resourceId, [NotNullWhen(true)] out DreamResource? resource) {
        if (resourceId >= 0 && resourceId < _resourceCache.Count) {
            resource = _resourceCache[resourceId];
            return true;
        }

        resource = null;
        return false;
    }

    public bool TryLoadResource(string resourcePathOrRef, [NotNullWhen(true)] out DreamResource? resource) {
        resource = null;
        //TODO lookup by \ref[] string
        return _resourcePathToId.TryGetValue(resourcePathOrRef, out var resourceId) && TryLoadResource(resourceId, out resource);
    }

    public bool TryLoadIcon(DreamValue value, [NotNullWhen(true)] out IconResource? icon) {
        if (value.TryGetValueAsDreamObject<DreamObjectIcon>(out var iconObj)) {
            icon = iconObj.Icon.GenerateDMI();
            return true;
        }

        DreamResource? resource;

        if (value.TryGetValueAsString(out var resourcePath)) {
            resource = LoadResource(resourcePath);
        } else {
            value.TryGetValueAsDreamResource(out resource);
        }

        if (resource is IconResource iconResource) {
            icon = iconResource;
            return true;
        }

        icon = null;
        return false;
    }

    /// <summary>
    /// Dynamically create a new generic resource that clients can use
    /// </summary>
    /// <param name="data">The resource's data</param>
    public DreamResource CreateResource(byte[] data) {
        int resourceId = _resourceCache.Count;
        DreamResource resource = new DreamResource(resourceId, data);

        _resourceCache.Add(resource);
        _aczProvider.AddResource(resourceId, data);
        return resource;
    }

    /// <summary>
    /// Copy a file into the resource cache as it is now, as fcopy_rsc() does:
    /// changing or deleting the file afterwards leaves the copy as it was
    /// </summary>
    /// <param name="resourcePath">The file's path</param>
    /// <returns>The copy, or null if there's no such file</returns>
    public DreamResource? CopyFileResource(string resourcePath) {
        if (!File.Exists(resourcePath))
            return null;

        var data = File.ReadAllBytes(resourcePath);

        // Copying the same file again while it's unchanged gives the same resource
        if (_fileCopies.TryGetValue(resourcePath, out var copy) && copy.ResourceData is { } copyData && copyData.AsSpan().SequenceEqual(data))
            return copy;

        int resourceId = _resourceCache.Count;
        copy = DreamResource.CopyOf(resourceId, data, resourcePath);
        _resourceCache.Add(copy);
        _aczProvider.AddResource(resourceId, data);
        _fileCopies[resourcePath] = copy;
        return copy;
    }

    /// <summary>
    /// Create a resource from a file that a player uploaded
    /// </summary>
    /// <param name="name">The file's name, without a path</param>
    /// <param name="data">What's in the file</param>
    /// <param name="mustBeUsable">Whether an image that can't be read is refused, rather than being a file like any other</param>
    public DreamResource? CreateUploadedResource(string name, byte[] data, bool mustBeUsable) {
        var key = (name, Convert.ToHexString(SHA256.HashData(data)));
        if (_uploads.TryGetValue(key, out var resource)) // The same sound played again, for example
            return resource;

        int resourceId = _resourceCache.Count;
        if (FileUpload.IsOfType(name, DreamValueType.Icon)) {
            var icon = new IconResource(resourceId, data, name);

            if (IsUsableIcon(icon, data))
                resource = icon;
            else if (mustBeUsable)
                return null;
        }

        resource ??= DreamResource.CopyOf(resourceId, data, name);
        resource.IsUpload = true;
        _resourceCache.Add(resource);
        _uploads.Add(key, resource);
        _aczProvider.AddResource(resourceId, resource.ClientData!);
        return resource;
    }

    private bool IsUsableIcon(IconResource icon, byte[] data) {
        const long maxPixels = 8192 * 8192; // A small file can hold a huge image

        try {
            var info = Image.Identify(data);
            return (long)info.Width * info.Height * Math.Max(1, info.FrameMetadataCollection.Count) <= maxPixels && icon.DMI != null;
        } catch (Exception e) {
            _sawmill.Info($"\"{icon.ResourcePath}\" isn't a usable icon: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Dynamically create a new icon resource that clients can use
    /// </summary>
    /// <param name="data">The resource's data</param>
    /// <param name="texture">The image texture</param>
    /// <param name="dmi">The image's DMI information, assumed to be equal to what's in the data argument</param>
    public IconResource CreateIconResource(byte[] data, Image<Rgba32> texture, DMIParser.ParsedDMIDescription dmi) {
        var resourceId = _resourceCache.Count;
        var md5 = CalculateMd5(data);
        if (_md5ToGeneratedIcon.TryGetValue(md5, out var possibleDuplicate) && possibleDuplicate.ResourceData != null) {
            if (data.SequenceEqual(possibleDuplicate.ResourceData))
                return possibleDuplicate;
        }

        IconResource resource = new IconResource(resourceId, data, texture, dmi);
        _resourceCache.Add(resource);
        _md5ToGeneratedIcon[md5] = resource; // Would override in the case of collisions, but whatever
        _aczProvider.AddResource(resourceId, data);
        return resource;
    }

    /// <summary>
    /// Dynamically create a new icon resource that clients can use
    /// </summary>
    /// <param name="data">The resource's data</param>
    public IconResource CreateIconResource(byte[] data) {
        var resourceId = _resourceCache.Count;
        var md5 = CalculateMd5(data);
        if (_md5ToGeneratedIcon.TryGetValue(md5, out var possibleDuplicate) && possibleDuplicate.ResourceData != null) {
            if (data.SequenceEqual(possibleDuplicate.ResourceData))
                return possibleDuplicate;
        }

        IconResource resource = new IconResource(resourceId, data);
        _resourceCache.Add(resource);
        _md5ToGeneratedIcon[md5] = resource;  // Would override in the case of collisions, but whatever
        _aczProvider.AddResource(resourceId, resource.ClientData!); // A GIF or JPEG goes to clients as a DMI
        return resource;
    }

    public void RxRequestResource(MsgRequestResource pRequestResource) {
        if (TryLoadResource(pRequestResource.ResourceId, out var resource)) {
            if(resource.ClientData is null) {
                throw new Exception($"Attempted to send a bad resource {resource.ResourcePath} with ID {resource.Id}");
            }
            var msg = new MsgResource {
                ResourceId = resource.Id, ResourceData = resource.ClientData
            };

            pRequestResource.MsgChannel.SendMessage(msg);
        } else {
            _sawmill.Warning(
                $"User {pRequestResource.MsgChannel} requested resource with id '{pRequestResource.ResourceId}', which doesn't exist");
        }
    }

    /// <summary>
    /// Finds an icon's 3D textures for the client's 3D view (opendream.view3d, not BYOND behaviour): a file beside the
    /// icon with ".3d.dmi" in place of ".dmi". No code references it, so BYOND never loads it.
    /// </summary>
    private void RxLookupIcon3D(MsgLookupIcon3D message) {
        var response = new MsgLookupIcon3DResponse { ResourceId = message.ResourceId };

        if (TryLoadResource(message.ResourceId, out var resource) && resource is IconResource &&
            resource.ResourcePath is { } path && path.EndsWith(".dmi", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(Icon3DExtension, StringComparison.OrdinalIgnoreCase)) {
            var path3D = path[..^4] + Icon3DExtension;

            if (DoesFileExist(path3D)) {
                var icon3D = LoadResource(path3D);

                icon3D.ReloadFromDisk(); // It may have been edited since, see the client's ".view3d reload"
                response.Icon3DId = icon3D.Id;
            }
        }

        message.MsgChannel.SendMessage(response);
    }

    /// <summary>
    /// What a file of 3D textures ends in, see <see cref="RxLookupIcon3D"/>
    /// </summary>
    public const string Icon3DExtension = ".3d.dmi";

    public bool DeleteFile(string filePath) {
        try {
            File.Delete(filePath);
        } catch (Exception) {
            return false;
        }

        return true;
    }

    public bool DeleteDirectory(string directoryPath) {
        try {
            Directory.Delete(directoryPath, true);
        } catch (Exception) {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Adds text to the end of a file, creating the file and any missing directories first
    /// </summary>
    /// <returns>False if the file couldn't be written</returns>
    public bool AppendTextToFile(string filePath, string text) {
        // A path with no file name (empty, or ending in a slash) is not a file
        if (Path.GetFileName(filePath) == string.Empty)
            return false;

        try {
            Directory.GetParent(filePath)?.Create();
            File.AppendAllText(filePath, text);
        } catch (Exception) {
            return false;
        }

        // A resource already loaded from this file has to read it again to see the new text
        if (_resourcePathToId.TryGetValue(filePath, out var resourceId))
            _resourceCache[resourceId].ReloadFromDisk();

        return true;
    }

    public bool CopyFile(DreamResource sourceFile, string destinationFilePath) {
        try {
            var dir = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            if (sourceFile.ResourceData == null)
                File.WriteAllText(string.Empty, destinationFilePath);
            else
                File.WriteAllBytes(destinationFilePath, sourceFile.ResourceData);
        } catch (Exception) {
            return false;
        }

        return true;
    }

    public string[] EnumerateListing(string path) {
        string directory = Path.GetDirectoryName(path);
        string searchPattern = Path.GetFileName(path);

        var entries = Directory.GetFileSystemEntries(directory, searchPattern);
        for (var i = 0; i < entries.Length; i++) {
            var relPath = Path.GetRelativePath(directory, entries[i]);
            if (Directory.Exists(entries[i])) relPath += "/";
            entries[i] = relPath;
        }

        return entries;
    }

    private string CalculateMd5(byte[] date) {
        using MD5 md5 = MD5.Create();

        return Encoding.ASCII.GetString(md5.ComputeHash(date));
    }
}
