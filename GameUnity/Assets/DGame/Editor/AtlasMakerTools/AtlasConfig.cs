#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    [Serializable]
    public struct TightPackingOverride
    {
        public string folder;
        public bool tightPacking;
    }

    [FilePath("ProjectSettings/AtlasConfig.asset")]
    public class AtlasConfig : EditorScriptableSingleton<AtlasConfig>
    {
        [Header("目录设置")] [Tooltip("生成的图集输出目录")]
        public string outputAtlasDir = "Assets/AssetArt/Atlas";
        [Tooltip("需要生成图集的UI根目录")]
        public string[] sourceAtlasRootDir = new string[] { "Assets/BundleAssets/UIRaw/Atlas" };
        [Tooltip("以当前目录的子级生成子级图集")]
        public string[] rootChildAtlasDir = new string[] { "Assets/BundleAssets/Actor/FrameSprite" };
        [Tooltip("每张图都单独生成图集")]
        public string[] singleAtlasDir = new string[] { "Assets/BundleAssets/UIRaw/Atlas/Background" };
        [Tooltip("不需要生成图集的UI目录")]
        public string[] excludeFolder = new string[] { "Assets/BundleAssets/UIRaw/Raw" };

        [Header("平台格式设置")]
        public TextureImporterFormat androidFormat = TextureImporterFormat.ASTC_6x6;
        public TextureImporterFormat iosFormat = TextureImporterFormat.ASTC_5x5;
        public TextureImporterFormat webGLFormat = TextureImporterFormat.ASTC_6x6;
        public int maxTextureSize = 2048;

        [Header("PackingSetting")] public int padding = 2;
        public bool enableRotation = true;
        public int blockOffset = 1;
        public bool tightPacking = true;
        public TightPackingOverride[] tightPackingOverrides = Array.Empty<TightPackingOverride>();
        public bool alphaDilation = false;

        [Header("其他设置")]
        [Range(0, 100)]
        public int compressionQuality = 50;
        public bool autoGenerate = true;
        public bool autoDeleteInvalidSprite = false;
        public bool enableLogging = true;
        public bool enableV2 = true;
        [Tooltip("勾选后用可拖曳的项目内文件夹对象选择路径")]
        public bool usePathObjectPicker = true;

        [Header("Sprite导入设置")]
        public bool disableMipmaps = true;
        public bool disableReadWrite = true;
        public bool disableFallbackPhysicsShape = true;
        public TextureImporterCompression textureCompression = TextureImporterCompression.Compressed;

        [Header("排除关键词")] public string[] excludeKeywords = { "_Delete", "_Temp" };

        internal static string NormalizePath(string path) => path?.Replace('\\', '/').TrimEnd('/') ?? string.Empty;

        // 调用处传入已规范化的路径，目录边界区分 UI 和 UI_Old。
        internal static bool IsUnderFolder(string path, string folder) =>
            folder.Length > 0 && path.Length > folder.Length && path[folder.Length] == '/'
            && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

        internal string[] GetScanFolders()
        {
            var folders = sourceAtlasRootDir.Concat(rootChildAtlasDir).Concat(singleAtlasDir)
                .Select(NormalizePath)
                .Where(folder => (folder.Equals("Assets", StringComparison.OrdinalIgnoreCase)
                                  || IsUnderFolder(folder, "Assets")) && AssetDatabase.IsValidFolder(folder))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return folders.Where(folder => !folders.Any(parent => IsUnderFolder(folder, parent))).ToArray();
        }

        private static string FindRoot(string path, string[] folders)
        {
            foreach (string folder in folders)
            {
                string root = NormalizePath(folder);
                if (IsUnderFolder(path, root))
                    return root;
            }
            return null;
        }

        // 普通根目录直属图片也遵循导入和重名规则，但不产生图集名。
        internal bool TryGetSource(string assetPath, out string atlasName)
        {
            atlasName = null;
            string path = NormalizePath(assetPath);
            string extension = Path.GetExtension(path);
            if (!(extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                  || extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                  || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                || !IsUnderFolder(path, "Assets") || FindRoot(path, excludeFolder) != null
                || excludeKeywords.Any(key => !string.IsNullOrWhiteSpace(key)
                                              && path.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0))
                return false;

            string sourceRoot = FindRoot(path, sourceAtlasRootDir);
            string childRoot = FindRoot(path, rootChildAtlasDir);
            string singleRoot = FindRoot(path, singleAtlasDir);
            if (singleRoot != null)
            {
                atlasName = GetSingleAtlasName(path, sourceRoot ?? singleRoot);
                return true;
            }

            string root = childRoot ?? sourceRoot;
            if (root == null)
                return false;

            string relative = path.Substring(root.Length + 1);
            int separator = childRoot != null ? relative.IndexOf('/') : relative.LastIndexOf('/');
            if (separator > 0)
                atlasName = Path.GetFileName(root) + "_" + relative.Substring(0, separator).Replace('/', '_');
            return true;
        }

        // 最长目录前缀优先；同深度冲突时保守关闭。
        internal bool GetTightPacking(IEnumerable<string> paths)
        {
            int bestLength = -1;
            bool result = tightPacking;
            foreach (string rawPath in paths)
            {
                string path = NormalizePath(rawPath);
                foreach (var rule in tightPackingOverrides)
                {
                    string folder = NormalizePath(rule.folder);
                    if (!IsUnderFolder(path, folder))
                        continue;
                    if (folder.Length > bestLength || (folder.Length == bestLength && !rule.tightPacking))
                    {
                        bestLength = folder.Length;
                        result = rule.tightPacking;
                    }
                }
            }
            return result;
        }

        internal string[] GetConfiguredAtlasFolders() =>
            sourceAtlasRootDir.Concat(rootChildAtlasDir).Concat(singleAtlasDir)
                .Select(NormalizePath)
                .Where(folder => folder.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

        private bool GetInheritedTightPacking(string folder)
        {
            int bestLength = -1;
            bool result = tightPacking;
            foreach (var rule in tightPackingOverrides)
            {
                string ruleFolder = NormalizePath(rule.folder);
                if (!IsUnderFolder(folder, ruleFolder))
                    continue;
                if (ruleFolder.Length > bestLength || (ruleFolder.Length == bestLength && !rule.tightPacking))
                {
                    bestLength = ruleFolder.Length;
                    result = rule.tightPacking;
                }
            }
            return result;
        }

        internal bool GetFolderTightPacking(string folder)
        {
            string normalized = NormalizePath(folder);
            foreach (var rule in tightPackingOverrides)
            {
                if (NormalizePath(rule.folder).Equals(normalized, StringComparison.OrdinalIgnoreCase))
                    return rule.tightPacking;
            }
            return GetInheritedTightPacking(normalized);
        }

        internal bool SetFolderTightPacking(string folder, bool value)
        {
            string normalized = NormalizePath(folder);
            if (normalized.Length == 0 || GetFolderTightPacking(normalized) == value)
                return false;

            var list = tightPackingOverrides
                .Where(rule => !NormalizePath(rule.folder).Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (value != GetInheritedTightPacking(normalized))
            {
                list.Add(new TightPackingOverride { folder = normalized, tightPacking = value });
            }
            tightPackingOverrides = list.ToArray();
            return true;
        }

        internal bool PruneTightPackingOverrides()
        {
            if (tightPackingOverrides.Length == 0)
                return false;

            var configured = new HashSet<string>(GetConfiguredAtlasFolders(), StringComparer.OrdinalIgnoreCase);
            var kept = tightPackingOverrides
                .Where(rule => configured.Contains(NormalizePath(rule.folder)))
                .ToArray();
            if (kept.Length == tightPackingOverrides.Length)
                return false;

            tightPackingOverrides = kept;
            return true;
        }

        private static string GetSingleAtlasName(string path, string root)
        {
            string relative = path.Substring(root.Length + 1, path.LastIndexOf('.') - root.Length - 1);
            return Path.GetFileName(root) + "_" + relative.Replace('/', '_');
        }

        // 空选区仍可能属于一级子目录图集；仅对无来源的图集按命名前缀清理。
        internal bool OwnsAtlasInFolder(string folder, string atlasName, bool orphan)
        {
            bool Matches(string root, string namingRoot, bool firstChildOnly)
            {
                if (root.Length == 0)
                    return false;
                string scope = IsUnderFolder(folder, root) ? folder : root;
                if (scope == root && !root.Equals(folder, StringComparison.OrdinalIgnoreCase) && !IsUnderFolder(root, folder))
                    return false;

                string prefix = Path.GetFileName(namingRoot);
                if (IsUnderFolder(scope, namingRoot))
                {
                    string relative = scope.Substring(namingRoot.Length + 1);
                    int slash = relative.IndexOf('/');
                    prefix += "_" + (firstChildOnly && slash >= 0 ? relative.Substring(0, slash) : relative.Replace('/', '_'));
                    if ((firstChildOnly || orphan) && atlasName.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                        return true;
                    if (firstChildOnly)
                        return false;
                }
                return orphan && atlasName.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase);
            }

            return sourceAtlasRootDir.Select(NormalizePath).Any(root => Matches(root, root, false))
                   || rootChildAtlasDir.Select(NormalizePath).Any(root => Matches(root, root, true))
                   || singleAtlasDir.Select(NormalizePath).Any(root =>
                       Matches(root, FindRoot(root + "/", sourceAtlasRootDir) ?? root, false));
        }
    }
}

#endif
