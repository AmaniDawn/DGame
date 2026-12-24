using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: InternalsVisibleTo("Unity.Pipeline.Editor.Previews.Gltf")]

namespace Unity.Pipeline.Editor.ArtifactImporters
{
    // Shared by the on-demand preview importers, each produced with AssetDatabaseExperimental.ProduceArtifact.
    static class ArtifactImportUtility
    {
        // Failed results depend on this. Its value is random per Editor process, so no other Editor ever matches them.
        internal const string FailedDependency = "Unity.Pipeline.Editor/ArtifactImporter.Failed";

        // Kept across domain reloads: a changed custom dependency makes the next refresh discard the Editor's asset thumbnails.
        internal const string FailedValueSessionKey = "Unity.Pipeline.Editor.ArtifactImporter.FailedValue";

        // Registered by the AssetDatabase: the active render pipeline asset and the project's color space.
        internal const string RenderPipelineDependency = "srp/default-pipeline";
        internal const string ColorSpaceDependency = "graphics/active-color-space";

        [InitializeOnLoadMethod]
        static void RegisterFailedDependency()
        {
            try
            {
                var value = SessionState.GetString(FailedValueSessionKey, "");
                if (value.Length == 0)
                {
                    value = Guid.NewGuid().ToString("N");
                    SessionState.SetString(FailedValueSessionKey, value);
                }
                AssetDatabase.RegisterCustomDependency(FailedDependency, Hash128.Compute(value));
            }
            catch (Exception e)
            {
                PipelineLog.Warning($"[ArtifactImportUtility] RegisterCustomDependency failed: {e.GetType().Name}: {e.Message}. Failed artifacts may be reused by other Editors.");
            }
        }

        // Marks the result as failed, so it is never reused by another Editor nor served from the cache.
        internal static void Fail(AssetImportContext ctx, string message)
        {
            ctx.DependsOnCustomDependency(FailedDependency);
            ctx.LogImportError(message);
        }

        internal static void WriteOutput(AssetImportContext ctx, string extension, byte[] data)
        {
#if UNITY_6000_5_OR_NEWER
            ctx.SetOutputArtifactData(extension, data);
#else
            File.WriteAllBytes(ctx.GetOutputArtifactFilePath(extension), data);
#endif
        }

        // Walks the loaded object graph, which also finds references that only exist in another asset's import result.
        internal static void DependOnReferencedAssets(AssetImportContext ctx, Object asset)
        {
            var self = AssetDatabase.GUIDFromAssetPath(ctx.assetPath);
            var registered = new HashSet<GUID>();
            var collected = EditorUtility.CollectDependencies(new[] { asset });
            foreach (var dependency in collected)
            {
                if (dependency == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(dependency, out string guidString, out long _))
                    continue;

                var guid = new GUID(guidString);
                if (guid == self || !IsProjectAsset(guid) || !registered.Add(guid))
                    continue;

                // A native-format asset's artifact can stay byte-identical when its source changes, so also depend on the source.
                if (AssetDatabase.IsNativeAsset(dependency))
                    ctx.DependsOnSourceAsset(guid);
                ctx.DependsOnArtifact(guid);
            }

            // A missing asset has no path, so it bypasses the project-asset filter; depending on it regenerates the artifact when the asset is restored.
            foreach (var guid in MissingReferences(collected))
            {
                if (guid != self && registered.Add(guid))
                    ctx.DependsOnArtifact(guid);
            }
        }

        // CollectDependencies skips references it can't load; their instance ids still map to the missing asset's GUID.
        static IEnumerable<GUID> MissingReferences(Object[] objects)
        {
            foreach (var obj in objects)
            {
                if (obj == null)
                    continue;

                using var serialized = new SerializedObject(obj);
                var property = serialized.GetIterator();
                var enterChildren = true;
                while (property.Next(enterChildren))
                {
                    // Mesh buffers and shader code hold millions of plain values: walking them cost a prefab hundreds of milliseconds.
                    enterChildren = !IsArrayOfPlainValues(property);
                    if (property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue != null)
                        continue;
#if UNITY_6000_4_OR_NEWER
                    var id = property.objectReferenceEntityIdValue;
#elif UNITY_6000_3_OR_NEWER
                    EntityId id = property.objectReferenceInstanceIDValue;
#else
                    var id = property.objectReferenceInstanceIDValue;
#endif
                    if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(id, out string guid, out long _))
                        yield return new GUID(guid);
                }
            }
        }

        // Element types (as SerializedProperty.arrayElementType names them) that can never hold an object reference.
        // Any other array is walked, so a type missing here costs time, never a reference.
        static readonly HashSet<string> s_PlainElementTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "bool", "byte", "sbyte", "char", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "string",
            "Vector2", "Vector3", "Vector4", "Vector2Int", "Vector3Int", "Quaternion", "Matrix4x4", "Color", "Color32", "Rect", "Bounds",
            // An animation curve's keys: numbers only. Clips hold hundreds of thousands of them.
            "Keyframe",
        };

        // Decided by name: GetArrayElementAtIndex costs ~0.1 ms per call, more than the elements it would let us skip.
        internal static bool IsArrayOfPlainValues(SerializedProperty property) =>
            property.propertyType == SerializedPropertyType.Generic && property.isArray && s_PlainElementTypes.Contains(property.arrayElementType);

        // Excludes the built-in and editor resources, which are not project assets.
        static bool IsProjectAsset(GUID guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal);
        }
    }
}
