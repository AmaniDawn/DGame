using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;
using UnityEngine.Rendering;

namespace Unity.Pipeline.Editor.Previews
{
    // The exporters read a fixed set of URP Lit and Standard properties, and take the alpha mode from the RenderType tag.
    // Materials that keep textures under other names, or clip alpha in a Shader Graph without the tag, are replaced for
    // the export by a copy with the standard slots and tag filled in. Project assets are never changed.
    // Ported from Cloud Build's ProjectPreview3D baker (cicd-buildpack-dll 1cd1fcf), by way of the request-io spike.
    static class GlbMaterialConversion
    {
        // Names glTFast does not read itself, tried before a substring scan of the shader's texture properties.
        static readonly string[] s_AlbedoCandidates = { "_BaseColor", "_Basecolor", "_Albedo" };
        static readonly string[] s_AlbedoSubstrings = { "basecolor", "albedo", "diffuse" };
        static readonly string[] s_NormalCandidates = { "_NormalMap", "_Normal", "_Normals" };
        static readonly string[] s_NormalSubstrings = { "normal", "bump" };
        static readonly string[] s_MetallicCandidates = { "_SOM_Smoothness_Occlusion_Metallic", "_SpecGlossMap" };
        static readonly string[] s_MetallicSubstrings = { "metallic", "smoothness", "sme", "rma", "mra" };
        static readonly string[] s_EmissionSubstrings = { "emission", "emissive" };
        static readonly string[] s_OcclusionCandidates = { "_AmbientOcclusion", "_AOMap" };
        static readonly string[] s_OcclusionSubstrings = { "occlusion", "ambientoc" };

        // The same lists for a material rebuilt on URP/Lit, which also tries the standard names.
        static readonly string[] s_FallbackAlbedoCandidates = { "_BaseMap", "_MainTex", "_BaseColor", "_Basecolor", "_Albedo" };
        static readonly string[] s_FallbackAlbedoSubstrings = { "basecolor", "basemap", "albedo", "diffuse", "maintex" };
        static readonly string[] s_FallbackNormalCandidates = { "_BumpMap", "_NormalMap", "_Normal", "_Normals" };
        static readonly string[] s_FallbackMetallicCandidates = { "_MetallicGlossMap", "_SOM_Smoothness_Occlusion_Metallic", "_SpecGlossMap" };
        static readonly string[] s_FallbackEmissionCandidates = { "_EmissionMap" };
        static readonly string[] s_FallbackOcclusionCandidates = { "_OcclusionMap", "_AmbientOcclusion", "_AOMap" };

        static readonly string[] s_CutoffCandidates = { "_AlphaClipThreshold", "_Alpha_Clip_Threshold", "_AlphaCutoff", "_Cutoff" };

        internal static Material[] Convert(Material[] materials, GlbExportScope scope)
        {
            var result = new Material[materials.Length];
            for (var i = 0; i < materials.Length; i++)
                result[i] = Convert(materials[i], scope);
            return result;
        }

        internal static Material Convert(Material source, GlbExportScope scope)
        {
            if (source == null)
                return null;
            if (scope.Materials.TryGetValue(source, out var converted))
                return converted;
            converted = ConvertUncached(source, scope);
            scope.Materials[source] = converted;
            return converted;
        }

        static Material ConvertUncached(Material source, GlbExportScope scope)
        {
            // glTFast's own Shader Graphs (Shader Graphs/glTF-*) already hold glTF properties in glTF's channel layout.
            if (source.shader != null && source.shader.name.StartsWith("Shader Graphs/glTF-", System.StringComparison.Ordinal))
                return source;

            // A copy only holds the properties its shader declares, so a shader with no albedo slot is rebuilt on URP Lit.
            if (!source.HasTexture("_BaseMap") && !source.HasTexture("_ColorTexture") && !source.HasTexture("_MainTex"))
                return BuildUrpLitFallback(source, scope);

            // glTFast decides the alpha mode from the RenderType tag alone. Shader Graphs that clip alpha in the graph get
            // the AlphaTest queue but no tag.
            var queue = source.renderQueue;
            var tag = source.GetTag("RenderType", false, "");
            string desiredTag = null;
            if (queue >= (int)RenderQueue.AlphaTest && queue < (int)RenderQueue.GeometryLast && tag != "TransparentCutout")
                desiredTag = "TransparentCutout";
            else if (queue >= (int)RenderQueue.Transparent && tag != "Transparent" && tag != "Fade")
                desiredTag = "Transparent";
            // URP decals sit in the opaque queue with no tag; exported flat, they blend with their base map's alpha.
            else if (IsDecal(source) && tag != "Transparent")
                desiredTag = "Transparent";

            var albedo = FlattenArray(AlternativeTexture(source, "_BaseMap", s_AlbedoCandidates, s_AlbedoSubstrings), scope);
            var normal = FlattenArray(AlternativeTexture(source, "_BumpMap", s_NormalCandidates, s_NormalSubstrings), scope);
            var metallic = FlattenArray(AlternativeTexture(source, "_MetallicGlossMap", s_MetallicCandidates, s_MetallicSubstrings), scope);
            var emission = FlattenArray(AlternativeTexture(source, "_EmissionMap", null, s_EmissionSubstrings), scope);
            var occlusion = FlattenArray(AlternativeTexture(source, "_OcclusionMap", s_OcclusionCandidates, s_OcclusionSubstrings), scope);

            if (desiredTag == null && albedo == null && normal == null && metallic == null && emission == null && occlusion == null)
                return source;

            var copy = scope.Track(new Material(source) { name = source.name });
            if (desiredTag != null)
                copy.SetOverrideTag("RenderType", desiredTag);
            if (albedo != null)
                copy.SetTexture("_BaseMap", albedo);
            if (normal != null)
            {
                copy.SetTexture("_BumpMap", normal);
                // glTFast exports a normal map only with this keyword.
                copy.EnableKeyword("_NORMALMAP");
            }
            if (metallic != null)
            {
                copy.SetTexture("_MetallicGlossMap", metallic);
                copy.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            if (emission != null)
            {
                copy.SetTexture("_EmissionMap", emission);
                copy.EnableKeyword("_EMISSION");
                // A black emission color would hide the texture; the real tint may be in a property we can't identify.
                if (copy.HasColor("_EmissionColor") && copy.GetColor("_EmissionColor").maxColorComponent < 0.01f)
                    copy.SetColor("_EmissionColor", Color.white);
            }
            // GlbMaterialExport reads an occlusion map whenever one is bound.
            if (occlusion != null)
                copy.SetTexture("_OcclusionMap", occlusion);
            return copy;
        }

        // URP Shader Graph decals all declare this property for their projector mesh bias.
        static bool IsDecal(Material material) => material.HasProperty("_DecalMeshBiasType");

        // For a shader with no albedo slot glTFast reads: a URP/Lit material with the source's textures found by name.
        static Material BuildUrpLitFallback(Material source, GlbExportScope scope)
        {
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
            {
                scope.Warn($"material '{source.name}' (shader '{source.shader?.name}') has no texture slot glTFast reads and URP/Lit is not available, so it exports untextured");
                return source;
            }

            var copy = scope.Track(new Material(urpLit) { name = source.name });
            var albedo = FlattenArray(FindTexture(source, s_FallbackAlbedoCandidates) ?? FindTextureBySubstring(source, s_FallbackAlbedoSubstrings), scope);
            if (albedo != null)
                copy.SetTexture("_BaseMap", albedo);

            if (source.HasColor("_Color"))
                copy.SetColor("_BaseColor", source.GetColor("_Color"));
            else if (source.HasColor("_Tint"))
                copy.SetColor("_BaseColor", source.GetColor("_Tint"));

            var normal = FlattenArray(FindTexture(source, s_FallbackNormalCandidates) ?? FindTextureBySubstring(source, s_NormalSubstrings), scope);
            if (normal != null)
            {
                copy.SetTexture("_BumpMap", normal);
                copy.EnableKeyword("_NORMALMAP");
            }

            // Without the keyword glTFast writes an empty metallicRoughnessTexture, which three.js cannot load.
            var metallic = FlattenArray(FindTexture(source, s_FallbackMetallicCandidates) ?? FindTextureBySubstring(source, s_MetallicSubstrings), scope);
            if (metallic != null)
            {
                copy.SetTexture("_MetallicGlossMap", metallic);
                copy.EnableKeyword("_METALLICSPECGLOSSMAP");
            }

            var emission = FlattenArray(FindTexture(source, s_FallbackEmissionCandidates) ?? FindTextureBySubstring(source, s_EmissionSubstrings), scope);
            if (emission != null)
            {
                copy.SetTexture("_EmissionMap", emission);
                copy.EnableKeyword("_EMISSION");
            }
            if (source.HasColor("_EmissionColor"))
                copy.SetColor("_EmissionColor", source.GetColor("_EmissionColor"));

            var occlusion = FlattenArray(FindTexture(source, s_FallbackOcclusionCandidates) ?? FindTextureBySubstring(source, s_OcclusionSubstrings), scope);
            if (occlusion != null)
                copy.SetTexture("_OcclusionMap", occlusion);

            if (IsDoubleSided(source))
                copy.SetFloat("_Cull", (float)CullMode.Off);

            ApplyAlphaMode(copy, source);
            return copy;
        }

        // Double-sided by the material (_Cull off, HDRP's keyword or _DoubleSidedEnable), or, when the material has no
        // _Cull to say, by a Shader Graph whose Render Face is Both: URP and Built-in compile that setting into the
        // shader, so only the graph file holds it. A graph that allows material override gives its materials _Cull.
        internal static bool IsDoubleSided(Material material)
        {
            int cull = material.HasFloat("_Cull") ? (int)material.GetFloat("_Cull")
                : material.HasInteger("_Cull") ? material.GetInteger("_Cull")
                : -1;
            return cull == (int)CullMode.Off
                || material.IsKeywordEnabled("_DOUBLESIDED_ON")
                || (material.HasFloat("_DoubleSidedEnable") && material.GetFloat("_DoubleSidedEnable") >= 0.5f)
                || (cull < 0 && IsDoubleSidedShaderGraph(material.shader));
        }

        static bool IsDoubleSidedShaderGraph(Shader shader)
        {
            var path = shader != null ? AssetDatabase.GetAssetPath(shader) : null;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                return IsDoubleSidedShaderGraphText(File.ReadAllText(Path.GetFullPath(path)));
            }
            catch (IOException)
            {
                return false;
            }
        }

        // Render Face Both is 0 (CullMode.Off) in the URP and Built-in targets; graphs saved before Render Face existed
        // hold "m_TwoSided": true instead, and an upgraded graph holds both, so m_RenderFace wins when present.
        internal static bool IsDoubleSidedShaderGraphText(string graph)
        {
            var renderFace = s_RenderFace.Match(graph);
            if (renderFace.Success)
                return renderFace.Groups[1].Value == "0";
            return s_TwoSided.IsMatch(graph);
        }

        static readonly Regex s_RenderFace = new Regex("\"m_RenderFace\"\\s*:\\s*(\\d+)");
        static readonly Regex s_TwoSided = new Regex("\"m_TwoSided\"\\s*:\\s*true");

        // A texture to put in an empty standard slot: known names, then a substring scan.
        // Null when the shader has no such slot (a copy could not hold it) or the slot already has a texture.
        static Texture AlternativeTexture(Material source, string standardSlot, string[] candidates, string[] substrings)
        {
            if (!source.HasTexture(standardSlot) || source.GetTexture(standardSlot) != null)
                return null;
            return FindTexture(source, candidates) ?? FindTextureBySubstring(source, substrings);
        }

        static Texture FindTexture(Material material, string[] properties)
        {
            if (properties == null)
                return null;
            foreach (var property in properties)
            {
                // HasTexture also checks the property's type: GetTexture on a color property logs an error.
                if (material.HasTexture(property) && material.GetTexture(property) is Texture texture)
                    return texture;
            }
            return null;
        }

        // Last resort: the first 2D texture whose property name contains a substring. Detail maps are skipped (they tile
        // on their own and only add to a main map), and normal maps fill only the normal slot ("rma" matches "_Normal").
        static Texture FindTextureBySubstring(Material material, string[] substrings)
        {
            var shader = material.shader;
            if (shader == null || substrings == null)
                return null;
            var normalSlot = substrings == s_NormalSubstrings;
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                if (shader.GetPropertyType(i) != ShaderPropertyType.Texture)
                    continue;
                var dimension = shader.GetPropertyTextureDimension(i);
                if (dimension != TextureDimension.Tex2D && dimension != TextureDimension.Tex2DArray)
                    continue;
                var name = shader.GetPropertyName(i);
                var lower = name.ToLowerInvariant();
                if (lower.Contains("detail") || (!normalSlot && (lower.Contains("normal") || lower.Contains("bump"))))
                    continue;
                foreach (var substring in substrings)
                {
                    if (lower.Contains(substring) && material.GetTexture(name) is Texture texture)
                        return texture;
                }
            }
            return null;
        }

        // Cutout or transparent, as the source is: glTFast reads the RenderType tag, and writes the cutoff only with _ALPHATEST_ON.
        static void ApplyAlphaMode(Material target, Material source)
        {
            if (IsTransparent(source))
            {
                target.SetFloat("_Surface", 1f);
                target.SetFloat("_Blend", 0f);
                target.SetFloat("_AlphaClip", 0f);
                target.SetFloat("_ZWrite", 0f);
                target.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                target.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                target.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                target.DisableKeyword("_ALPHATEST_ON");
                target.SetOverrideTag("RenderType", "Transparent");
                target.renderQueue = (int)RenderQueue.Transparent;
                return;
            }

            // The _AlphaClip toggle decides when the shader has one; otherwise the AlphaTest queue or the cutout tag, as
            // in the main path: Shader Graphs that clip in the graph get the queue but no toggle, tag or named threshold.
            var queue = source.renderQueue;
            var clips = source.HasFloat("_AlphaClip") ? source.GetFloat("_AlphaClip") >= 0.5f
                : (queue >= (int)RenderQueue.AlphaTest && queue < (int)RenderQueue.GeometryLast) || source.GetTag("RenderType", false, "") == "TransparentCutout";
            if (!clips)
                return;
            // glTF's default when no threshold is found.
            var cutoff = AlphaClipCutoff(source);
            if (cutoff < 0f)
                cutoff = 0.5f;
            target.SetFloat("_AlphaClip", 1f);
            target.SetFloat("_Cutoff", Mathf.Max(cutoff, 0.001f));
            target.EnableKeyword("_ALPHATEST_ON");
            target.renderQueue = (int)RenderQueue.AlphaTest;
            target.SetOverrideTag("RenderType", "TransparentCutout");
        }

        // -1 when the material has no recognizable alpha clip threshold. Shader Graph derives reference names from
        // display names ("Alpha Clip Threshold" becomes _Alpha_Clip_Threshold), hence the scan.
        internal static float AlphaClipCutoff(Material material)
        {
            foreach (var name in s_CutoffCandidates)
            {
                if (material.HasFloat(name))
                    return material.GetFloat(name);
            }
            var shader = material.shader;
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var type = shader.GetPropertyType(i);
                if (type != ShaderPropertyType.Float && type != ShaderPropertyType.Range)
                    continue;
                var name = shader.GetPropertyName(i);
                var lower = name.ToLowerInvariant();
                // A threshold, not a toggle such as _AlphaClip.
                if ((lower.Contains("threshold") || lower.Contains("cutoff")) && (lower.Contains("alpha") || lower.Contains("clip")))
                    return material.GetFloat(name);
            }
            return -1f;
        }

        static bool IsTransparent(Material material) =>
            (material.HasFloat("_Surface") && material.GetFloat("_Surface") > 0.5f)
            || material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")
            || material.renderQueue >= (int)RenderQueue.Transparent
            || IsDecal(material);

        // glTF has no texture arrays: a Texture2DArray exports its first slice, read on the CPU from a readable copy.
        // Other textures pass through.
        internal static Texture FlattenArray(Texture texture, GlbExportScope scope)
        {
            if (!(texture is Texture2DArray array))
                return texture;
            if (scope.Slices.TryGetValue(array, out var cached))
                return cached;
            var source = array;
            Texture2DArray copy = null;
            if (!array.isReadable)
                source = copy = GlbTextureBaker.ReadableCopy(array, new Texture2DArray(2, 2, 1, TextureFormat.RGBA32, false));
            try
            {
                var slice = scope.Track(new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, !GraphicsFormatUtility.IsSRGBFormat(array.graphicsFormat))
                {
                    name = array.name,
                    filterMode = array.filterMode,
                    wrapModeU = array.wrapModeU,
                    wrapModeV = array.wrapModeV,
                });
                slice.SetPixels32(source.GetPixels32(0, 0));
                slice.Apply(false);
                scope.Slices[array] = slice;
                return slice;
            }
            catch (System.Exception e)
            {
                // As GlbTextureBaker does for a texture it can't read: skipped, not a failed import.
                scope.Warn($"texture array '{array.name}' could not be read ({e.Message}), so it is not exported");
                scope.Slices[array] = null;
                return null;
            }
            finally
            {
                if (copy != null)
                    Object.DestroyImmediate(copy);
            }
        }
    }
}
