using System;
using System.Text.RegularExpressions;
using Unity.Pipeline.Editor.ArtifactImporters;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity.Pipeline.Editor.Previews
{
    // Non-primary: its only extension is override-only, so it never imports a file and never conflicts with another importer's extension.
    // Produced on demand via AssetDatabaseExperimental.ProduceArtifact(new ArtifactKey(guid, typeof(Preview2DArtifactImporter))).
    [ScriptedImporter(Version, exts: new string[0], overrideExts: new[] { Extension }, AllowCaching = true)]
    sealed class Preview2DArtifactImporter : ScriptedImporter
    {
        internal const string Extension = "unitypipeline_preview2d";

        internal const int Version = 1;
        internal const string OutputExt = "png";

        public override void OnImportAsset(AssetImportContext ctx)
        {
            ctx.DependsOnCustomDependency(ArtifactImportUtility.RenderPipelineDependency);
            ctx.DependsOnCustomDependency(ArtifactImportUtility.ColorSpaceDependency);

            ctx.DependsOnArtifact(ctx.assetPath);

            if (IsSkipped(ctx.assetPath))
                return;

            if (!Preview2DRenderer.CanRender(out var reason))
            {
                Fail(ctx, reason);
                return;
            }

            Object asset = AssetDatabase.LoadMainAssetAtPath(ctx.assetPath);
            if (asset == null)
            {
                Fail(ctx, "the asset could not be loaded");
                return;
            }

            byte[] png;
            try
            {
                png = Preview2DRenderer.RenderAssetToPng(asset, ctx.assetPath);
            }
            catch (Exception e)
            {
                Fail(ctx, e.ToString());
                return;
            }

            // The Editor draws no preview for this asset type: a real result, safe to cache.
            if (png == null)
                return;

            ArtifactImportUtility.DependOnReferencedAssets(ctx, asset);
            ArtifactImportUtility.WriteOutput(ctx, OutputExt, png);
        }

        static bool CanImportMainAssetType(Type mainAssetType) =>
            !(typeof(TextAsset).IsAssignableFrom(mainAssetType) || typeof(DefaultAsset).IsAssignableFrom(mainAssetType)
                || typeof(SceneAsset).IsAssignableFrom(mainAssetType) || typeof(Shader).IsAssignableFrom(mainAssetType)
                || typeof(ComputeShader).IsAssignableFrom(mainAssetType));

        // Files that have no preview: scenes, scripts, assembly definitions and plugins.
        static readonly Regex s_SkippedPaths = new Regex(@"\.(cs|cpp|c|h|m|mm|asmref|asmdef|rsp|dll|unity|dylib|bundle|xcprivacy|androidlib|so(\.[0-9]+)*)$", RegexOptions.IgnoreCase);

        static bool IsSkipped(string assetPath) => s_SkippedPaths.IsMatch(assetPath) || AssetDatabase.IsValidFolder(assetPath);

        static void Fail(AssetImportContext ctx, string reason) => ArtifactImportUtility.Fail(ctx, $"No preview for {ctx.assetPath}: {reason}");
    }
}
