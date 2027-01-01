#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    public class SpritePostprocessor : AssetPostprocessor
    {
        // 同名组的首项拥有文件名，其余源图保留在磁盘上，改名或移除首项后可恢复。
        private static Dictionary<string, List<string>> s_fileNameCache;
        private static AtlasConfig Config => AtlasConfig.Instance;

        private static void EnsureCacheInitialized(HashSet<string> incoming = null)
        {
            if (s_fileNameCache != null)
                return;

            s_fileNameCache = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in Config.GetScanFolders())
            {
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string path = AtlasConfig.NormalizePath(file);
                    if (Config.TryGetSource(path, out _))
                        AddToCache(path);
                }
            }

            foreach (var paths in s_fileNameCache.Values)
            {
                if (paths.Count < 2)
                    continue;

                // 冷启动时优先保留已入图集的原图，其次是本批导入前的文件。
                var ordered = paths.OrderByDescending(EditorSpriteSaveInfo.IsPackedSource)
                    .ThenBy(path => incoming?.Contains(path) == true)
                    .ThenBy(path => path, StringComparer.Ordinal).ToArray();
                paths.Clear();
                paths.AddRange(ordered);
            }
        }

        public static void ResetCache() => s_fileNameCache = null;

        private static void AddToCache(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (!s_fileNameCache.TryGetValue(name, out var paths))
                s_fileNameCache.Add(name, paths = new List<string>());
            if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase))
                paths.Add(path);
        }

        private static void RemoveFromCache(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (!s_fileNameCache.TryGetValue(name, out var paths))
                return;

            int index = paths.FindIndex(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return;

            paths.RemoveAt(index);
            while (paths.Count > 0 && !File.Exists(paths[0]))
                paths.RemoveAt(0);
            if (paths.Count == 0)
                s_fileNameCache.Remove(name);
            else if (index == 0)
                EditorSpriteSaveInfo.OnImportSprite(paths[0]);
        }

        internal static bool IsValidSpriteName(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.Contains(" "))
            {
                Debug.LogError($"文件名含空格，已排除图集源图 {path}");
                return false;
            }

            EnsureCacheInitialized();
            if (s_fileNameCache.TryGetValue(name, out var paths))
            {
                while (paths.Count > 0 && !paths[0].Equals(path, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(paths[0]))
                    {
                        Debug.LogError($"文件名冲突，已排除 {path}。同名源图为 {paths[0]}");
                        return false;
                    }
                    paths.RemoveAt(0);
                }
            }
            return true;
        }

        private void OnPreprocessTexture()
        {
            if (Config.autoGenerate && Config.TryGetSource(assetPath, out _))
                ApplySpriteTextureSettings((TextureImporter)assetImporter);
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths)
        {
            bool IsSource(string path) => Config.TryGetSource(path, out _);
            var removed = deletedAssets.Concat(movedFromAssetPaths).Select(AtlasConfig.NormalizePath).Where(IsSource).ToArray();
            var moved = new HashSet<string>(movedAssets.Select(AtlasConfig.NormalizePath).Where(IsSource), StringComparer.OrdinalIgnoreCase);
            var added = new HashSet<string>(importedAssets.Select(AtlasConfig.NormalizePath).Where(IsSource), StringComparer.OrdinalIgnoreCase);
            added.UnionWith(moved);
            if (removed.Length == 0 && added.Count == 0)
                return;
            if (!Config.autoGenerate)
            {
                EditorSpriteSaveInfo.ClearCache();
                return;
            }

            EnsureCacheInitialized(added);
            foreach (string path in removed)
            {
                RemoveFromCache(path);
                EditorSpriteSaveInfo.OnDeleteSprite(path);
                LogProcessed("移除", path);
            }

            var toDelete = new List<string>();
            foreach (string path in added.OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!Path.GetFileNameWithoutExtension(path).Contains(" "))
                    AddToCache(path);
                if (!IsValidSpriteName(path))
                {
                    EditorSpriteSaveInfo.OnDeleteSprite(path);
                    if (Config.autoDeleteInvalidSprite)
                        toDelete.Add(path);
                    continue;
                }

                // 移入监控目录不会总是触发 OnPreprocessTexture。
                if (moved.Contains(path)
                    && AssetImporter.GetAtPath(path) is TextureImporter importer
                    && ApplySpriteTextureSettings(importer))
                    importer.SaveAndReimport();

                EditorSpriteSaveInfo.OnImportSprite(path);
                LogProcessed("导入", path);
            }

            foreach (string path in toDelete)
            {
                if (!AssetDatabase.DeleteAsset(path))
                    Debug.LogError($"无法删除无效图集源图 {path}");
            }
        }

        private static void LogProcessed(string operation, string path)
        {
            if (Config.enableLogging)
                Debug.Log($"[图集{operation}] {path}");
        }

        private static bool ApplySpriteTextureSettings(TextureImporter importer)
        {
            var config = Config;
            bool isChange = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                isChange = true;
            }
            bool mipmapEnabled = !config.disableMipmaps;
            if (importer.mipmapEnabled != mipmapEnabled)
            {
                importer.mipmapEnabled = mipmapEnabled;
                isChange = true;
            }
            if (importer.textureCompression != config.textureCompression)
            {
                importer.textureCompression = config.textureCompression;
                isChange = true;
            }
            if (config.disableReadWrite && importer.isReadable)
            {
                importer.isReadable = false;
                isChange = true;
            }
            if (config.disableFallbackPhysicsShape)
            {
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
#if UNITY_6000_7_OR_NEWER
                if (settings.spriteGenerateFallbackPhysicsOutline)
                {
                    settings.spriteGenerateFallbackPhysicsOutline = false;
#else
                if (settings.spriteGenerateFallbackPhysicsShape)
                {
                    settings.spriteGenerateFallbackPhysicsShape = false;
#endif
                    importer.SetTextureSettings(settings);
                    isChange = true;
                }
            }
            return isChange;
        }
    }
}
#endif
