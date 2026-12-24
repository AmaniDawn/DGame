---
uid: asset-previews
---
# Asset previews

The package includes an importer that renders a PNG preview of an asset, up to 512×512, with the Editor's asset preview renderer.

The importer is not attached to any file type, so it never changes how your assets import. It runs only when a tool asks for the preview of a specific asset.

The Editor caches the preview like any other import result, including on a cache server when caching is enabled. A preview is regenerated when the asset, or anything it depends on such as its textures or materials, changes.

## What gets a preview

Any asset the Editor can draw a thumbnail for, such as materials, prefabs, models, textures, and SpeedTree assets. Textures keep their aspect ratio, and are rendered at their source size when that is smaller than 512×512. When the Editor cannot draw an asset, no preview is produced.

Scenes, scripts, assembly definitions, plugins, and folders never get a preview.

## Requirements

Rendering needs a graphics device. An Editor started with `-nographics` produces no PNG previews.

## 3D previews

When the project uses the [glTFast](https://docs.unity3d.com/Packages/com.unity.cloud.gltfast@latest) package, version 6.0 or later, the package also includes an importer that exports a 3D preview of an asset as a self-contained glTF-Binary (`.glb`) file. Like the PNG preview, it runs only when a tool asks for it, and the Editor caches and regenerates it the same way. It needs no graphics device, and the same asset always gives the same file, with or without one.

| Asset | Exported as |
|---|---|
| Prefab or model | Its meshes and materials, in its hierarchy, with its root at the origin and unrotated, as in the Editor's preview |
| Material | The shape the Editor's material preview uses: a sphere, or a quad for particle and decal shaders. A skybox material gets no 3D preview |
| Texture, or texture array | A quad showing the texture, or the array's first slice |

Other assets get no 3D preview.

The file is a preview, not a full export:

* Only what shows when the asset is instantiated is exported: inactive objects, disabled renderers, renderers that only cast shadows, and levels of detail other than LOD0 are left out. Lights, cameras, and colliders are not exported.
* A skinned mesh is exported as a static mesh, in the pose its bones have in the asset. No animation is exported.
* Textures are scaled down to 1024 pixels on their longer edge. The base color texture of a transparent or alpha-clipped material keeps up to 2048 pixels, so its edges stay sharp.
* Color, emission and occlusion textures are stored as JPEG unless the material uses their alpha channel. Normal maps, and textures whose alpha the material uses, are stored as PNG.
* URP Lit, Built-in Standard, Unlit, and glTFast's own shaders are converted to glTF materials. Every map uses the base map's tiling and offset, as those shaders sample them. URP decals are exported alpha-blended with their base map's alpha.
* For other shaders, textures are looked up by common property names, such as `_Albedo` or `_NormalMap`. When a shader has no base color slot that glTFast reads, the material is rebuilt on URP Lit, keeping its alpha clipping (from its alpha clip toggle, or else its render queue) and whether it is double-sided. Your project's assets are never changed.

## Requesting a preview

A tool asks for a preview by its import address and artifact name. Project Service, for example, serves both from its `imports/{importAddress}/{artifactName}` route.

| Preview | Import address | Artifact name |
|---|---|---|
| PNG | `T:{guid}+Unity.Pipeline.Editor.Previews.Preview2DArtifactImporter` | `png` |
| 3D | `T:{guid}+Unity.Pipeline.Editor.Previews.Preview3DArtifactImporter` | `glb` |

`{guid}` is the asset's GUID. An asset with no preview of that kind produces no artifact of that name.

## Additional resources

- [Capture commands](commands/capture.md)
- [Asset and file commands](commands/assets-and-files.md)
- [Command reference](command-reference.md)
