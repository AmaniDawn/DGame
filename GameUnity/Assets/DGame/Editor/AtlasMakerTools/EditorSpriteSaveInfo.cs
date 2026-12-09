#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;
using Object = UnityEngine.Object;

namespace DGame
{
    [InitializeOnLoad]
    public static class EditorSpriteSaveInfo
    {
        private const string REFRESH_SELECTED_MENU = "Assets/DGame Tools/图集工具/刷新选中图集";
        private const ImportAssetOptions IMPORT_OPTIONS =
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport;
        private static readonly HashSet<string> m_dirtyAtlasNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, HashSet<string>> m_atlasMap =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        private static bool m_initialized;
        private static bool s_refreshRequested;
        private static AtlasConfig Config => AtlasConfig.Instance;
        private static string OutputDirectory
        {
            get
            {
                string path = AtlasConfig.NormalizePath(Config.outputAtlasDir);
                return (path.Equals("Assets", StringComparison.OrdinalIgnoreCase) || AtlasConfig.IsUnderFolder(path, "Assets"))
                       && !path.Split('/').Any(part => part == ".." || part == ".") ? path : string.Empty;
            }
        }

        static EditorSpriteSaveInfo()
        {
            EditorApplication.update += OnUpdate;
        }

        public static string ResolveAtlasName(string spritePath)
        {
            Config.TryGetSource(spritePath, out string name);
            return name;
        }

        public static void ClearCache()
        {
            m_dirtyAtlasNames.Clear();
            m_atlasMap.Clear();
            m_initialized = false;
            s_refreshRequested = false;
            SpritePostprocessor.ResetCache();
        }

        private static void Initialize(string[] folders = null)
        {
            if (!m_initialized)
                ScanExistingSprites(folders ?? Config.GetScanFolders());
        }

        private static void ScanExistingSprites(string[] folders)
        {
            m_initialized = false;
            m_atlasMap.Clear();
            if (folders.Length > 0)
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Sprite", folders))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string name = ResolveAtlasName(path);
                    if (name != null && SpritePostprocessor.IsValidSpriteName(path))
                        AddSprite(name, path);
                }
            }
            m_initialized = true;
        }

        private static void AddSprite(string name, string path)
        {
            if (!m_atlasMap.TryGetValue(name, out var paths))
                m_atlasMap.Add(name, paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            paths.Add(path);
        }

        public static void OnImportSprite(string spritePath)
        {
            Initialize();
            string path = AtlasConfig.NormalizePath(spritePath);
            string name = ResolveAtlasName(path);
            if (name == null)
                return;

            if (!SpritePostprocessor.IsValidSpriteName(path))
            {
                OnDeleteSprite(path);
                return;
            }
            AddSprite(name, path);
            MarkDirty(name);
        }

        public static void OnDeleteSprite(string spritePath)
        {
            Initialize();
            string path = AtlasConfig.NormalizePath(spritePath);
            string name = ResolveAtlasName(path);
            if (name == null)
                return;

            if (m_atlasMap.TryGetValue(name, out var paths) && paths.Remove(path) && paths.Count == 0)
                m_atlasMap.Remove(name);
            MarkDirty(name);
        }

        private static void MarkDirty(string name)
        {
            m_dirtyAtlasNames.Add(name);
            s_refreshRequested = true;
        }

        private static void OnUpdate()
        {
            if (!s_refreshRequested || !Config.autoGenerate)
                return;
            s_refreshRequested = false;
            ProcessDirtyAtlases(m_dirtyAtlasNames);
        }

        [MenuItem("DGame Tools/图集工具/立即重新生成变动的图集数据")]
        public static void ForceGenerateAll() => ForceGenerateAll(false);

        public static void RefreshAllForBuild() => ForceGenerateAll(true);

        public static void ForceGenerateAll(bool forceAll)
        {
            try
            {
                EditorUtility.DisplayProgressBar("生成图集", "扫描源图", 0f);
                ClearCache();
                var folders = Config.GetScanFolders();
                if (folders.Length == 0)
                {
                    Debug.LogWarning("没有有效的图集源目录，已跳过全量扫描与清理。");
                    return;
                }

                ScanExistingSprites(folders);
                var expected = ProcessDirtyAtlases(m_atlasMap.Keys, !forceAll, true);
                foreach (string path in EnumerateOutputAtlases())
                {
                    if (!expected.Contains(path))
                        DeleteAtlas(path);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static Sprite[] LoadValidSprites(IEnumerable<string> paths)
        {
            return paths.Where(File.Exists).OrderBy(path => path, StringComparer.Ordinal)
                .SelectMany(path => AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>()
                    .OrderBy(sprite => sprite.name, StringComparer.Ordinal)
                    .ThenBy(sprite =>
                    {
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite, out _, out long id);
                        return id;
                    }))
                .ToArray();
        }

        private static HashSet<string> ProcessDirtyAtlases(IEnumerable<string> atlasNames,
            bool onlyChanged = false, bool showProgress = false)
        {
            Initialize();
            var names = atlasNames.OrderBy(name => name, StringComparer.Ordinal).ToArray();
            m_dirtyAtlasNames.ExceptWith(names);
            try
            {
                return GenerateAtlases(names, onlyChanged, showProgress);
            }
            catch
            {
                // 保留失败批次，下一次导入或手动刷新可重试。
                m_dirtyAtlasNames.UnionWith(names);
                throw;
            }
        }

        private static HashSet<string> GenerateAtlases(string[] names, bool onlyChanged, bool showProgress)
        {
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var obsolete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var writes = new List<Action>();
            var generated = new List<string>();
#if UNITY_2022_1_OR_NEWER
            var newImporters = new List<(string path, bool tight)>();
#endif
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i];
                if (showProgress)
                    EditorUtility.DisplayProgressBar("生成图集", name, (float)i / names.Length);

                string path = GetAtlasPath(name) ?? throw new InvalidOperationException(
                    $"图集输出目录必须位于 Assets 内。当前路径为「{Config.outputAtlasDir}」。");
                obsolete.Add(Path.ChangeExtension(path, Config.enableV2 ? ".spriteatlas" : ".spriteatlasv2"));
                if (!m_atlasMap.TryGetValue(name, out var paths))
                {
                    obsolete.Add(path);
                    continue;
                }
                var sprites = LoadValidSprites(paths);
                if (sprites.Length == 0)
                {
                    obsolete.Add(path);
                    continue;
                }

                expected.Add(path);
                bool tight = Config.GetTightPacking(paths);
                if (onlyChanged && !NeedsAtlasUpdate(path, paths, sprites, tight))
                    continue;

                if (Config.enableV2)
                {
#if UNITY_2022_1_OR_NEWER
                    // 已有图集的设置与成员一起导入。新图集的 importer 在第一批导入结束后才可用。
                    if (File.Exists(path) && AssetImporter.GetAtPath(path) is SpriteAtlasImporter importer)
                        WriteImporterSettings(importer, tight);
                    else
                        newImporters.Add((path, tight));
#endif
                    writes.Add(() => WriteAtlasV2(path, sprites, tight));
                }
                else
                {
                    var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
                    writes.Add(() => WriteAtlasV1(path, atlas, sprites, tight));
                }
                generated.Add(path);
            }

            if (writes.Count > 0)
            {
                EnsureOutputDirectory();
                RunAssetWrites(writes);
            }
#if UNITY_2022_1_OR_NEWER
            writes.Clear();
            foreach (var (path, tight) in newImporters)
            {
                var importer = AssetImporter.GetAtPath(path) as SpriteAtlasImporter;
                if (importer == null)
                    throw new InvalidOperationException($"无法获取图集导入器 {path}");
                if (WriteImporterSettings(importer, tight))
                    writes.Add(() => AssetDatabase.ImportAsset(path, IMPORT_OPTIONS));
            }
            RunAssetWrites(writes);
#endif
            foreach (string path in generated)
            {
                if (AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path) == null)
                    throw new InvalidOperationException($"无法加载生成的图集 {path}");
                if (Config.enableLogging)
                    Debug.Log($"[生成图集] {path}");
            }
            foreach (string path in obsolete)
                DeleteAtlas(path);
            return expected;
        }

        private static void RunAssetWrites(List<Action> writes)
        {
            bool batch = writes.Count > 1;
            if (batch)
                AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var write in writes)
                    write();
            }
            finally
            {
                if (batch)
                    AssetDatabase.StopAssetEditing();
            }
        }

        private static void WriteAtlasV2(string path, Sprite[] sprites, bool tight)
        {
            // 重写成员文件以清除失效引用，保留 .meta 和 GUID。
            var source = new SpriteAtlasAsset();
            try
            {
                source.Add(sprites);
#if !UNITY_2022_1_OR_NEWER
                SyncSettings(tight, source.GetPackingSettings(), source.GetTextureSettings(), source.GetPlatformSettings,
                    source.SetPackingSettings, source.SetTextureSettings, source.SetPlatformSettings);
#endif
                SpriteAtlasAsset.Save(source, path);
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
            AssetDatabase.ImportAsset(path, IMPORT_OPTIONS);
        }

        private static void WriteAtlasV1(string path, SpriteAtlas atlas, Sprite[] sprites, bool tight)
        {
            bool create = atlas == null;
            if (create)
                atlas = new SpriteAtlas();
            else
            {
                // 清空 Inspector 成员数组也能移除 GUID 已丢失的条目。
                using var serialized = new SerializedObject(atlas);
                serialized.FindProperty("m_EditorData.packables").ClearArray();
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            atlas.SetIsVariant(false);
            atlas.Add(sprites);
            SyncSettings(tight, atlas.GetPackingSettings(), atlas.GetTextureSettings(), atlas.GetPlatformSettings,
                atlas.SetPackingSettings, atlas.SetTextureSettings, atlas.SetPlatformSettings);
            if (create)
                AssetDatabase.CreateAsset(atlas, path);
            else
            {
                EditorUtility.SetDirty(atlas);
                AssetDatabase.SaveAssetIfDirty(atlas);
            }
        }

        // 省略 setter 时只比对，以便预览、增量检测和写入共享全部受管字段。
        private static bool SyncSettings(bool tight, SpriteAtlasPackingSettings packing, SpriteAtlasTextureSettings texture,
            Func<string, TextureImporterPlatformSettings> getPlatform, Action<SpriteAtlasPackingSettings> setPacking = null,
            Action<SpriteAtlasTextureSettings> setTexture = null, Action<TextureImporterPlatformSettings> setPlatform = null)
        {
            var config = Config;
            bool changed = false;
            if (packing.padding != config.padding || packing.enableRotation != config.enableRotation
                || packing.blockOffset != config.blockOffset || packing.enableTightPacking != tight
                || packing.enableAlphaDilation != config.alphaDilation)
            {
                changed = true;
                packing.padding = config.padding;
                packing.enableRotation = config.enableRotation;
                packing.blockOffset = config.blockOffset;
                packing.enableTightPacking = tight;
                packing.enableAlphaDilation = config.alphaDilation;
                setPacking?.Invoke(packing);
            }
            if (texture.generateMipMaps || texture.readable)
            {
                changed = true;
                texture.generateMipMaps = false;
                texture.readable = false;
                setTexture?.Invoke(texture);
            }

            void CheckPlatform(string name, TextureImporterFormat? format = null)
            {
                var settings = getPlatform(name);
                if (settings.maxTextureSize == config.maxTextureSize
                    && (!format.HasValue || (settings.overridden && settings.format == format.Value
                                             && settings.compressionQuality == config.compressionQuality)))
                    return;
                changed = true;
                if (setPlatform == null)
                    return;
                settings.maxTextureSize = config.maxTextureSize;
                if (format.HasValue)
                {
                    settings.overridden = true;
                    settings.format = format.Value;
                    settings.compressionQuality = config.compressionQuality;
                }
                setPlatform(settings);
            }
            CheckPlatform("DefaultTexturePlatform");
            CheckPlatform("Android", config.androidFormat);
            CheckPlatform("iPhone", config.iosFormat);
            CheckPlatform("WebGL", config.webGLFormat);
            return changed;
        }

#if UNITY_2022_1_OR_NEWER
        private static bool WriteImporterSettings(SpriteAtlasImporter importer, bool tight)
        {
            bool changed = SyncSettings(tight, importer.packingSettings, importer.textureSettings, importer.GetPlatformSettings,
                value => importer.packingSettings = value, value => importer.textureSettings = value, importer.SetPlatformSettings);
            if (changed)
                EditorUtility.SetDirty(importer);
            return changed && AssetDatabase.WriteImportSettingsIfDirty(importer.assetPath);
        }
#endif

        private static Object[] GetPackables(string path, SpriteAtlas atlas)
        {
#if UNITY_2022_1_OR_NEWER
            if (Config.enableV2)
            {
                // Inspector 从 V2 源文件读取有序成员，其中包含各个切片的子资源引用。
                var source = SpriteAtlasAsset.Load(path);
                if (source == null)
                    return null;
                try
                {
                    using var serialized = new SerializedObject(source);
                    var members = serialized.FindProperty("m_ImporterData.packables");
                    var packables = new Object[members.arraySize];
                    for (int i = 0; i < packables.Length; i++)
                        packables[i] = members.GetArrayElementAtIndex(i).objectReferenceValue;
                    return packables;
                }
                finally
                {
                    Object.DestroyImmediate(source);
                }
            }
#endif
            return atlas.GetPackables();
        }

        internal static bool IsPackedSource(string spritePath)
        {
            string name = ResolveAtlasName(spritePath);
            if (name == null)
                return false;

            string path = GetAtlasPath(name);
            if (!File.Exists(path))
                return false;
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            return atlas != null && GetPackables(path, atlas)?.Any(member => member != null
                && AssetDatabase.GetAssetPath(member).Equals(spritePath, StringComparison.OrdinalIgnoreCase)) == true;
        }

        private static bool NeedsAtlasUpdate(string path, IEnumerable<string> paths, Sprite[] sprites, bool tight)
        {
            if (!File.Exists(path))
                return true;
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            if (atlas == null)
                return true;
            var packables = GetPackables(path, atlas);
            if (packables == null || !packables.SequenceEqual<Object>(sprites))
                return true;

            var atlasTime = File.GetLastWriteTimeUtc(path);
            if (paths.Any(source => File.GetLastWriteTimeUtc(source) > atlasTime
                                    || File.GetLastWriteTimeUtc(source + ".meta") > atlasTime))
                return true;
#if UNITY_2022_1_OR_NEWER
            if (Config.enableV2)
            {
                var importer = AssetImporter.GetAtPath(path) as SpriteAtlasImporter;
                return importer == null || SyncSettings(tight, importer.packingSettings, importer.textureSettings,
                    importer.GetPlatformSettings);
            }
#endif
            return SyncSettings(tight, atlas.GetPackingSettings(), atlas.GetTextureSettings(), atlas.GetPlatformSettings);
        }

        private static string GetAtlasPath(string name)
        {
            string output = OutputDirectory;
            return output.Length == 0 ? null : $"{output}/{name}{(Config.enableV2 ? ".spriteatlasv2" : ".spriteatlas")}";
        }

        private static bool IsAtlasPath(string path)
        {
            string ext = Path.GetExtension(path);
            return ext.Equals(".spriteatlas", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".spriteatlasv2", StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> EnumerateOutputAtlases()
        {
            string output = OutputDirectory;
            if (output.Length == 0 || !AssetDatabase.IsValidFolder(output))
                return Enumerable.Empty<string>();
            var depth = output.Equals("Assets", StringComparison.OrdinalIgnoreCase)
                ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories;
            return Directory.GetFiles(output, "*", depth).Where(IsAtlasPath).Select(AtlasConfig.NormalizePath);
        }

        private static void EnsureOutputDirectory()
        {
            string output = OutputDirectory;
            if (!AssetDatabase.IsValidFolder(output))
            {
                Directory.CreateDirectory(output);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
        }

        private static void DeleteAtlas(string path)
        {
            if (!File.Exists(path))
                return;
            if (!AssetDatabase.DeleteAsset(path))
                throw new IOException($"无法删除失效图集 {path}");
            if (Config.enableLogging)
                Debug.Log($"[清理图集] {path}");
        }

        [MenuItem(REFRESH_SELECTED_MENU, true)]
        private static bool CanRefreshSelected() => Selection.assetGUIDs.Length > 0;

        [MenuItem(REFRESH_SELECTED_MENU)]
        private static void RefreshSelected()
        {
            var folders = Config.GetScanFolders();
            Initialize(folders);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var selectedOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string guid in Selection.assetGUIDs)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.IsValidFolder(path))
                {
                    if (folders.Length == 0)
                        continue;
                    foreach (var pair in m_atlasMap)
                    {
                        if (pair.Value.Any(source => AtlasConfig.IsUnderFolder(source, path)))
                            names.Add(pair.Key);
                    }
                    foreach (string output in EnumerateOutputAtlases())
                    {
                        string name = Path.GetFileNameWithoutExtension(output);
                        if (AtlasConfig.IsUnderFolder(output, path)
                            || Config.OwnsAtlasInFolder(path, name, !m_atlasMap.ContainsKey(name)))
                        {
                            names.Add(name);
                            selectedOutputs.Add(output);
                        }
                    }
                }
                else if (IsAtlasPath(path) && AtlasConfig.IsUnderFolder(path, OutputDirectory))
                {
                    names.Add(Path.GetFileNameWithoutExtension(path));
                    selectedOutputs.Add(path);
                }
                else
                {
                    string name = ResolveAtlasName(path);
                    if (name != null)
                        names.Add(name);
                }
            }

            var expected = ProcessDirtyAtlases(names);
            foreach (string path in selectedOutputs)
            {
                if (!expected.Contains(path))
                    DeleteAtlas(path);
            }
        }

        internal static List<(string name, int count, string status, string assetPath)> ScanPreview()
        {
            ScanExistingSprites(Config.GetScanFolders());
            return m_atlasMap.Keys.OrderBy(name => name, StringComparer.Ordinal).Select(GetPreview).ToList();
        }

        internal static (string name, int count, string status, string assetPath) GetPreview(string name)
        {
            Initialize();
            IEnumerable<string> paths = m_atlasMap.TryGetValue(name, out var sources) ? sources : Enumerable.Empty<string>();
            var sprites = LoadValidSprites(paths);
            string path = GetAtlasPath(name);
            bool exists = File.Exists(path);
            string status = !exists ? "缺失" : NeedsAtlasUpdate(path, paths, sprites, Config.GetTightPacking(paths))
                ? "待更新" : "最新";
            return (name, sprites.Length, status, exists ? path : null);
        }

        internal static void RefreshAtlas(string name) => ProcessDirtyAtlases(new[] { name });
    }
}

#endif
