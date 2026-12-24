using System;
using System.Collections.Generic;
using System.IO;
#if PIPELINE_GLTFAST_7
using Unity.Cloud.Gltfast.Export;
using Unity.Cloud.Gltfast.Logging;
#else
using GLTFast.Export;
using GLTFast.Logging;
#endif
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Unity.Pipeline.Editor.Previews
{
    // The asset has nothing to show in 3D: not a model, prefab, material or texture, or no renderer survives the filters.
    sealed class NothingToExportException : Exception
    {
        internal NothingToExportException(string message) : base(message) { }
    }

    // Everything one export creates, destroyed with it, and the warnings it reports.
    sealed class GlbExportScope : IDisposable
    {
        readonly List<Object> m_Created = new List<Object>();

        internal readonly Dictionary<Material, Material> Materials = new Dictionary<Material, Material>();
        internal readonly GlbTextureBaker Textures;

        internal GlbExportScope()
        {
            Textures = new GlbTextureBaker(Warn);
        }
        internal readonly Dictionary<Mesh, Mesh> ReadableMeshes = new Dictionary<Mesh, Mesh>();
        internal readonly Dictionary<Texture2DArray, Texture> Slices = new Dictionary<Texture2DArray, Texture>();
        internal readonly List<string> Warnings = new List<string>();

        internal T Track<T>(T created) where T : Object
        {
            created.hideFlags = HideFlags.HideAndDontSave;
            m_Created.Add(created);
            return created;
        }

        internal void Warn(string message) => Warnings.Add(message);

        public void Dispose()
        {
            for (var i = m_Created.Count - 1; i >= 0; i--)
            {
                if (m_Created[i] != null)
                    Object.DestroyImmediate(m_Created[i]);
            }
            m_Created.Clear();
        }
    }

    static class GlbExport
    {
        static readonly TimeSpan s_ExportTimeout = TimeSpan.FromMinutes(5);

        // Null when glTFast reports a failure; its messages are in the logger.
        internal static byte[] ExportToGlb(Object asset, ICodeLogger logger, GlbExportScope scope)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                // An inactive stage: the instance's scripts get no Awake or OnEnable.
                var stage = new GameObject("Stage");
                SceneManager.MoveGameObjectToScene(stage, scene);
                stage.SetActive(false);

                var source = Instantiate(asset, stage.transform, scope);
                var include = RenderersToExport(source);
                if (include.Count == 0)
                    throw new NothingToExportException("it has no mesh renderer to export (outside LOD0, shadows only, disabled or inactive)");

                // The export gets a copy holding only transforms and readable meshes: no lights, cameras or scripts.
                var root = new GameObject(asset.name);
                SceneManager.MoveGameObjectToScene(root, scene);
                var meshes = 0;
                CopyNode(source.transform, root.transform, include, scope, ref meshes, isRoot: true);
                if (meshes == 0)
                    throw new NothingToExportException("none of its renderers has a mesh");

                var settings = new ExportSettings
                {
                    Format = GltfFormat.Binary,
                    ImageDestination = ImageDestination.MainBuffer,
                    // Identical input gives identical bytes, so the artifact can be cached and shared.
                    Deterministic = true,
                };
                // Materials are converted and their textures read while the scene is added; textures are encoded after.
                var export = new GameObjectExport(settings, new GameObjectExportSettings(), new GlbMaterialExport(scope), logger: logger);
                // Saving is the only way to free the exporter's native buffers, so a failed export is saved to nowhere.
                // After a timeout nothing is freed: the abandoned save may still be using them.
                var saving = false;
                try
                {
                    var added = export.AddScene(new[] { root }, asset.name);
                    scope.Textures.Complete();

                    using var stream = new MemoryStream();
                    saving = true;
#if PIPELINE_GLTFAST_7
                    var saved = SynchronousTaskRunner.Run(() => export.SaveToStreamAndDisposeAsync(stream, forceSync: true), s_ExportTimeout);
#else
                    var saved = SynchronousTaskRunner.Run(() => export.SaveToStreamAndDispose(stream), s_ExportTimeout);
#endif
                    return added && saved ? stream.ToArray() : null;
                }
                finally
                {
                    if (!saving)
                        FreeAfterFailure(export);
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        static void FreeAfterFailure(GameObjectExport export)
        {
            try
            {
#if PIPELINE_GLTFAST_7
                SynchronousTaskRunner.Run(() => export.SaveToStreamAndDisposeAsync(Stream.Null, forceSync: true), s_ExportTimeout);
#else
                SynchronousTaskRunner.Run(() => export.SaveToStreamAndDispose(Stream.Null), s_ExportTimeout);
#endif
            }
            catch (Exception)
            {
                // The export already failed; that is the error to report.
            }
        }

        static GameObject Instantiate(Object asset, Transform stage, GlbExportScope scope)
        {
            switch (asset)
            {
                case GameObject prefab:
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stage);
                    if (instance == null)
                        throw new InvalidOperationException("the prefab could not be instantiated");
                    // CopyNode keeps only the root's scale, so it ends up at the origin and unrotated, as in the
                    // Editor's prefab preview (EditorUtility.InstantiateForAnimatorPreview).
                    return instance;
                case Material material:
                    return Primitive(asset.name, PreviewMesh(material), material, stage);
                case Texture texture when texture is Texture2D || texture is Texture2DArray:
                    var quad = Primitive(asset.name, Resources.GetBuiltinResource<Mesh>("Quad.fbx"), UnlitMaterial(texture, scope), stage);
                    // Keeps the texture's proportions.
                    quad.transform.localScale = new Vector3((float)texture.width / texture.height, 1f, 1f);
                    return quad;
                default:
                    throw new NothingToExportException($"a {asset.GetType().Name} has no 3D representation");
            }
        }

        // The shape the Editor's material preview (and so the 2D preview) uses: the shader's PreviewType tag picks a quad
        // or the sky, otherwise a sphere.
        static Mesh PreviewMesh(Material material)
        {
            var previewType = material.GetTag("PreviewType", false, string.Empty).ToLowerInvariant();
            if (previewType == "skybox" || (material.shader != null && material.shader.name.Contains("Skybox")))
                throw new NothingToExportException("a skybox material has no 3D representation");
            return previewType == "plane" ? Resources.GetBuiltinResource<Mesh>("Quad.fbx") : PreviewSphere();
        }

        // The material preview's sphere; its UVs differ from Sphere.fbx's.
        static Mesh PreviewSphere()
        {
            var previews = (GameObject)EditorGUIUtility.LoadRequired("Previews/PreviewMaterials.fbx");
            var sphere = previews != null ? previews.transform.Find("sphere") : null;
            return sphere != null && sphere.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null
                ? filter.sharedMesh
                : Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        }

        static GameObject Primitive(string name, Mesh mesh, Material material, Transform stage)
        {
            var primitive = new GameObject(name);
            primitive.transform.SetParent(stage, false);
            primitive.AddComponent<MeshFilter>().sharedMesh = mesh;
            primitive.AddComponent<MeshRenderer>().sharedMaterial = material;
            return primitive;
        }

        // Transparent when the texture has alpha, as the 2D preview shows it, so its alpha is exported (as a PNG).
        static Material UnlitMaterial(Texture texture, GlbExportScope scope)
        {
            var alpha = HasAlpha(texture);
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find(alpha ? "Unlit/Transparent" : "Unlit/Texture");
            var material = scope.Track(new Material(shader) { name = texture.name });
            var flat = GlbMaterialConversion.FlattenArray(texture, scope);
            material.mainTexture = flat;
            if (material.HasTexture("_BaseMap"))
                material.SetTexture("_BaseMap", flat);
            if (alpha)
            {
                if (material.HasFloat("_Surface"))
                    material.SetFloat("_Surface", 1f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            return material;
        }

        // From the import settings when there are some: an opaque source often imports to a format with an alpha channel.
        static bool HasAlpha(Texture texture)
        {
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) is TextureImporter importer)
            {
                switch (importer.swizzleA)
                {
                    case TextureImporterSwizzle.One:
                        return false;
                    case TextureImporterSwizzle.A:
                        return importer.alphaSource == TextureImporterAlphaSource.FromGrayScale
                            || (importer.alphaSource == TextureImporterAlphaSource.FromInput && importer.DoesSourceTextureHaveAlpha());
                    default: // Zero, or a color channel.
                        return true;
                }
            }
            return GraphicsFormatUtility.HasAlphaChannel(texture.graphicsFormat);
        }

        // Mesh renderers that show at runtime: enabled, not shadow-only, and LOD0 of a LODGroup.
        // Activity is checked while copying, since the stage itself is inactive.
        static HashSet<Renderer> RenderersToExport(GameObject root)
        {
            var lodControlled = new HashSet<Renderer>();
            var lod0 = new HashSet<Renderer>();
            foreach (var group in root.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = group.GetLODs();
                for (var i = 0; i < lods.Length; i++)
                {
                    foreach (var renderer in lods[i].renderers)
                    {
                        if (renderer == null)
                            continue;
                        lodControlled.Add(renderer);
                        if (i == 0)
                            lod0.Add(renderer);
                    }
                }
            }

            var result = new HashSet<Renderer>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                    continue;
                if (lodControlled.Contains(renderer) && !lod0.Contains(renderer))
                    continue;
                if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                    result.Add(renderer);
            }
            return result;
        }

        // The root maps to the export root, taking only its scale, and is copied even when inactive. Below it, inactive
        // objects are left out and transforms are kept.
        static void CopyNode(Transform source, Transform target, HashSet<Renderer> include, GlbExportScope scope, ref int meshes, bool isRoot)
        {
            if (isRoot)
                target.localScale = source.localScale;
            else
            {
                if (!source.gameObject.activeSelf)
                    return;
                var node = new GameObject(source.name).transform;
                node.SetParent(target, false);
                node.localPosition = source.localPosition;
                node.localRotation = source.localRotation;
                node.localScale = source.localScale;
                target = node;
            }

            if (TryGetMesh(source, include, scope, out var mesh, out var materials))
            {
                target.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                target.gameObject.AddComponent<MeshRenderer>().sharedMaterials = GlbMaterialConversion.Convert(materials, scope);
                meshes++;
            }

            for (var i = 0; i < source.childCount; i++)
                CopyNode(source.GetChild(i), target, include, scope, ref meshes, isRoot: false);
        }

        static bool TryGetMesh(Transform source, HashSet<Renderer> include, GlbExportScope scope, out Mesh mesh, out Material[] materials)
        {
            mesh = null;
            materials = null;

            if (source.TryGetComponent<MeshRenderer>(out var meshRenderer) && include.Contains(meshRenderer)
                && source.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
            {
                mesh = ReadableMesh(filter.sharedMesh, scope);
                materials = meshRenderer.sharedMaterials;
                return true;
            }

            if (source.TryGetComponent<SkinnedMeshRenderer>(out var skinned) && include.Contains(skinned) && skinned.sharedMesh != null)
            {
                // Exported as a static mesh in the pose its bones have in the prefab (no Animator runs).
                // BakeMesh needs a readable mesh; the instance, not the asset, points at the copy for the call.
                var original = skinned.sharedMesh;
                var posed = scope.Track(new Mesh { name = original.name });
                skinned.sharedMesh = ReadableMesh(original, scope);
                try
                {
                    // With its scale, the pose is in the renderer's local space; the copied transforms then apply the
                    // scale once.
                    skinned.BakeMesh(posed, useScale: true);
                }
                finally
                {
                    skinned.sharedMesh = original;
                }
                // BakeMesh leaves the bounds empty, and glTF viewers frame the model from its accessors' min and max.
                posed.RecalculateBounds();
                mesh = posed;
                materials = skinned.sharedMaterials;
                return true;
            }

            return false;
        }

        // glTFast reads a non-readable mesh back from the GPU, which completes on a later frame. The Editor can still read
        // its data on the CPU, so the export gets a readable copy.
        static Mesh ReadableMesh(Mesh source, GlbExportScope scope)
        {
            if (source.isReadable)
                return source;
            if (scope.ReadableMeshes.TryGetValue(source, out var copy))
                return copy;

            copy = scope.Track(new Mesh { name = source.name });
            scope.ReadableMeshes.Add(source, copy);

            // Everything glTFast exports, and what BakeMesh reads: vertex streams, indices, submeshes, bounds and bind poses.
            const MeshUpdateFlags keepAsIs = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
            using (var sourceArray = Mesh.AcquireReadOnlyMeshData(source))
            {
                var sourceData = sourceArray[0];
                var targetArray = Mesh.AllocateWritableMeshData(1);
                try
                {
                    var targetData = targetArray[0];
                    var attributes = source.GetVertexAttributes();
                    targetData.SetVertexBufferParams(sourceData.vertexCount, attributes);
                    var streams = new List<int>();
                    foreach (var attribute in attributes)
                    {
                        if (!streams.Contains(attribute.stream))
                            streams.Add(attribute.stream);
                    }
                    foreach (var stream in streams)
                        CopyBytes(sourceData.GetVertexData<byte>(stream), targetData.GetVertexData<byte>(stream), source, $"vertex stream {stream}");

                    var sourceIndices = sourceData.GetIndexData<byte>();
                    var indexSize = sourceData.indexFormat == IndexFormat.UInt16 ? 2 : 4;
                    targetData.SetIndexBufferParams(sourceIndices.Length / indexSize, sourceData.indexFormat);
                    CopyBytes(sourceIndices, targetData.GetIndexData<byte>(), source, "index buffer");

                    targetData.subMeshCount = sourceData.subMeshCount;
                    for (var i = 0; i < sourceData.subMeshCount; i++)
                        targetData.SetSubMesh(i, sourceData.GetSubMesh(i), keepAsIs);
                }
                catch
                {
                    targetArray.Dispose();
                    throw;
                }
                Mesh.ApplyAndDisposeWritableMeshData(targetArray, copy, keepAsIs);
            }
            copy.bounds = source.bounds;
            copy.bindposes = source.bindposes;

            // Not in the vertex streams: bone weights beyond four per vertex, and blend shapes.
            // Copied only when needed: SetBoneWeights logs an error for a vertex with no weight, which fails the
            // import, and its round trip renormalises weights that the streams carry as they are.
            var bonesPerVertex = source.GetBonesPerVertex();
            var moreThanFourBones = false;
            for (var i = 0; i < bonesPerVertex.Length; i++)
            {
                if (bonesPerVertex[i] > 4)
                {
                    moreThanFourBones = true;
                    break;
                }
            }
            if (moreThanFourBones)
                copy.SetBoneWeights(bonesPerVertex, source.GetAllBoneWeights());
            if (source.blendShapeCount > 0)
            {
                var vertices = new Vector3[source.vertexCount];
                var normals = new Vector3[source.vertexCount];
                var tangents = new Vector3[source.vertexCount];
                for (var shape = 0; shape < source.blendShapeCount; shape++)
                {
                    for (var frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
                    {
                        source.GetBlendShapeFrameVertices(shape, frame, vertices, normals, tangents);
                        copy.AddBlendShapeFrame(source.GetBlendShapeName(shape), source.GetBlendShapeFrameWeight(shape, frame), vertices, normals, tangents);
                    }
                }
            }
            return copy;
        }

        static void CopyBytes(NativeArray<byte> from, NativeArray<byte> to, Mesh mesh, string what)
        {
            if (from.Length != to.Length)
                throw new InvalidOperationException($"the {what} of mesh '{mesh.name}' could not be copied: {from.Length} bytes into {to.Length}");
            to.CopyFrom(from);
        }
    }
}
