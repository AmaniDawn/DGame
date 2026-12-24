using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#if PIPELINE_GLTFAST_7
using Unity.Cloud.Gltfast.Export;
using Unity.Cloud.Gltfast.Logging;
#else
using GLTFast.Export;
using GLTFast.Logging;
#endif
using Unity.Pipeline.Editor.ArtifactImporters;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

[assembly: InternalsVisibleTo("Unity.Pipeline.Tests.Editor.Previews.Gltf")]

namespace Unity.Pipeline.Editor.Previews
{
    // On demand only: its one extension is override-only, so it never imports a file.
    // Exports a model or prefab, a material on its preview shape or a texture on a quad, as one glTF-Binary file.
    // Clients request it as T:{guid}+Unity.Pipeline.Editor.Previews.Preview3DArtifactImporter, artifact glb:
    // renaming the class or its namespace breaks them.
    [ScriptedImporter(Version, exts: new string[0], overrideExts: new[] { Extension }, AllowCaching = true)]
    sealed class Preview3DArtifactImporter : ScriptedImporter
    {
        internal const string Extension = "unitypipeline_glb";

        // Bump when the output changes: code changes alone don't regenerate existing artifacts.
        internal const int Version = 3;
        internal const string OutputExt = "glb";

        // The installed glTFast and URP versions: upgrading the exporter, or adding or removing the URP shaders a material
        // or texture preview is rebuilt on (Shader.Find), regenerates the artifacts.
        internal const string ExporterVersionDependency = "Unity.Pipeline.Editor.Previews/GlbExportPackages";

        [InitializeOnLoadMethod]
        static void RegisterDependencies()
        {
            try
            {
                var gltfast = PackageInfo.FindForAssembly(typeof(GameObjectExport).Assembly)?.version ?? "unknown";
                var urp = PackageInfo.FindForAssetPath("Packages/com.unity.render-pipelines.universal")?.version ?? "none";
                AssetDatabase.RegisterCustomDependency(ExporterVersionDependency, Hash128.Compute($"{gltfast} {urp}"));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Preview3DArtifactImporter] RegisterCustomDependency failed: {e.GetType().Name}: {e.Message}. GLB artifacts may not be regenerated when glTFast or URP changes.");
            }
        }

        public override void OnImportAsset(AssetImportContext ctx)
        {
            // glTFast picks its material converter from the active render pipeline.
            ctx.DependsOnCustomDependency(ArtifactImportUtility.RenderPipelineDependency);
            // Colors are encoded for the project's color space, as its shaders read them.
            ctx.DependsOnCustomDependency(ArtifactImportUtility.ColorSpaceDependency);
            ctx.DependsOnCustomDependency(ExporterVersionDependency);

            ctx.DependsOnArtifact(ctx.assetPath);

            // No 3D representation: an empty result, safe to cache.
            if (AssetDatabase.IsValidFolder(ctx.assetPath) || !IsExportable(AssetDatabase.GetMainAssetTypeAtPath(ctx.assetPath)))
                return;

            var asset = AssetDatabase.LoadMainAssetAtPath(ctx.assetPath);
            if (asset == null)
            {
                Fail(ctx, "the asset could not be loaded");
                return;
            }
            ArtifactImportUtility.DependOnReferencedAssets(ctx, asset);

            var logger = new CollectingLogger();
            byte[] glb;
            using (var scope = new GlbExportScope())
            {
                try
                {
                    glb = GlbExport.ExportToGlb(asset, logger, scope);
                }
                catch (NothingToExportException)
                {
                    return;
                }
                catch (Exception e)
                {
                    Fail(ctx, e.ToString());
                    return;
                }
                foreach (var warning in scope.Warnings)
                    ctx.LogImportWarning($"glTF export of {ctx.assetPath}: {warning}");
            }

            if (glb == null)
            {
                Fail(ctx, Describe(logger, LogType.Error, LogType.Exception, LogType.Assert) ?? "glTFast reported a failure without a message");
                return;
            }

            var warnings = Describe(logger, LogType.Warning);
            if (warnings != null)
                ctx.LogImportWarning($"glTF export of {ctx.assetPath}: {warnings}");

            ArtifactImportUtility.WriteOutput(ctx, OutputExt, glb);
        }

        static bool CanImportMainAssetType(Type mainAssetType) => IsExportable(mainAssetType);

        static bool IsExportable(Type type) =>
            type != null && (typeof(GameObject).IsAssignableFrom(type) || typeof(Material).IsAssignableFrom(type)
                || typeof(Texture2D).IsAssignableFrom(type) || typeof(Texture2DArray).IsAssignableFrom(type));

        // For tests and tools: an export outside an import. Null when glTFast reports a failure.
        internal static byte[] ExportToGlb(UnityEngine.Object asset, ICodeLogger logger)
        {
            using var scope = new GlbExportScope();
            return GlbExport.ExportToGlb(asset, logger, scope);
        }

        static string Describe(CollectingLogger logger, params LogType[] types)
        {
            var items = logger.Items;
            if (items == null)
                return null;

            var messages = new List<string>();
            foreach (var item in items)
            {
                if (Array.IndexOf(types, item.Type) >= 0)
                    messages.Add(item.ToString());
            }
            return messages.Count == 0 ? null : string.Join("; ", messages);
        }

        static void Fail(AssetImportContext ctx, string reason) => ArtifactImportUtility.Fail(ctx, $"No glTF for {ctx.assetPath}: {reason}");
    }
}
