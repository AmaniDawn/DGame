using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
#if PIPELINE_GLTFAST_7
using Unity.Cloud.Gltfast.Export;
using Unity.Cloud.Gltfast.Objects;
using Texture = UnityEngine.Texture;
#else
using GLTFast.Export;
#endif
using Unity.Pipeline.Editor.ArtifactImporters;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace Unity.Pipeline.Editor.Previews
{
    // What a baked image holds, which decides its conversion and its file format.
    enum GlbImageKind
    {
        Color,             // sRGB color without alpha: JPG
        ColorWithAlpha,    // sRGB color whose alpha the material uses: PNG
        Normal,            // tangent-space normal map: PNG, lossless
        OcclusionRoughnessMetallic,   // glTF's packed linear channels: JPG
    }

    // Turns a material's textures into encoded glTF images on the CPU, with no GPU involved, so every Editor produces
    // the same bytes. Each texture's imported pixels are read on the main thread (the mip level that fits the size
    // cap); converting and encoding them runs on worker threads, all images in parallel.
    // Request images while glTFast converts materials (AddScene), then Complete() before it saves.
    sealed class GlbTextureBaker
    {
        // Longest edge of an exported texture, so source textures (often 2K to 4K) do not dominate the file.
        internal const int MaxTextureSize = 1024;

        // Base color textures of cutout and transparent materials keep more: their alpha edges (foliage, hair cards)
        // blur visibly more than opaque surfaces do.
        internal const int MaxAlphaTextureSize = 2048;

        // glTFast's own default.
        const int JpgQuality = 60;

        static readonly byte[] s_LinearToSrgb = BuildTable(toSrgb: true);
        static readonly byte[] s_SrgbToLinear = BuildTable(toSrgb: false);

        readonly Dictionary<(GlbImageKind, Texture, Texture, Texture, float), GlbImage> m_Images = new Dictionary<(GlbImageKind, Texture, Texture, Texture, float), GlbImage>();
        readonly Dictionary<(Texture, int), Pixels> m_Pixels = new Dictionary<(Texture, int), Pixels>();
        readonly List<(GlbImage image, Func<byte[]> work)> m_Pending = new List<(GlbImage, Func<byte[]>)>();
        readonly Action<string> m_Warn;

        internal GlbTextureBaker(Action<string> warn)
        {
            m_Warn = warn;
        }

        // A texture's pixels: RGBA, bottom row first, as Unity stores them. `Srgb`: stored sRGB-encoded.
        internal sealed class Pixels
        {
            public Color32[] Data;
            public int Width, Height;
            public bool Srgb;
        }

        internal GlbImage Color(Texture texture, bool withAlpha) =>
            Bake(withAlpha ? GlbImageKind.ColorWithAlpha : GlbImageKind.Color, texture, null, null, 0, withAlpha ? MaxAlphaTextureSize : MaxTextureSize);

        internal GlbImage Normal(Texture texture) => Bake(GlbImageKind.Normal, texture, null, null, 0, MaxTextureSize);

        // Any texture may be null; with no smoothness texture, roughness is left at 1 for the factor to set.
        // `smoothnessFromAlbedo` replaces the metallic map's alpha as the smoothness source.
        internal GlbImage OcclusionRoughnessMetallic(Texture metalGloss, Texture occlusion, Texture smoothnessFromAlbedo, float smoothnessScale) =>
            Bake(GlbImageKind.OcclusionRoughnessMetallic, metalGloss, occlusion, smoothnessFromAlbedo, smoothnessScale, MaxTextureSize);

        // Whether a texture's pixels can be read for a packed occlusion-roughness-metallic image.
        internal bool CanRead(Texture texture) => Read(texture, MaxTextureSize) != null;

        // Null when none of the textures could be read.
        GlbImage Bake(GlbImageKind kind, Texture main, Texture occlusion, Texture albedo, float smoothnessScale, int cap)
        {
            var key = (kind, main, occlusion, albedo, smoothnessScale);
            if (m_Images.TryGetValue(key, out var image))
                return image;

            if ((kind == GlbImageKind.Color || kind == GlbImageKind.ColorWithAlpha) && TryReadSourceFile(main, kind, cap, out var file))
            {
                image = new GlbImage(this, kind, main.name, main.filterMode, main.wrapModeU, main.wrapModeV);
                image.Start(Task.FromResult(file));
                m_Images.Add(key, image);
                return image;
            }

            var mainPixels = Read(main, cap);
            var occlusionPixels = Read(occlusion, cap);
            var albedoPixels = Read(albedo, cap);
            var reference = mainPixels != null ? main : occlusionPixels != null ? occlusion : albedoPixels != null ? albedo : null;
            if (reference == null || (kind != GlbImageKind.OcclusionRoughnessMetallic && mainPixels == null))
                return null;

            // glTF stores colors sRGB-encoded: a texture sampled as sRGB keeps its bytes. In a Gamma color space project
            // nothing is decoded or encoded, as the shaders see it.
            var linearSpace = QualitySettings.activeColorSpace == ColorSpace.Linear;
            image = new GlbImage(this, kind, reference.name, reference.filterMode, reference.wrapModeU, reference.wrapModeV);
            Func<byte[]> work;
            switch (kind)
            {
                case GlbImageKind.Color:
                case GlbImageKind.ColorWithAlpha:
                    work = () => EncodeColor(mainPixels, cap, kind == GlbImageKind.ColorWithAlpha, linearSpace);
                    break;
                case GlbImageKind.Normal:
                    work = () => EncodeNormal(mainPixels, cap, linearSpace);
                    break;
                default:
                    work = () => EncodeOcclusionRoughnessMetallic(mainPixels, occlusionPixels, albedoPixels, smoothnessScale, cap, linearSpace);
                    break;
            }
            m_Pending.Add((image, work));
            m_Images.Add(key, image);
            return image;
        }

        // Starts converting and encoding every requested image on worker threads.
        internal void Complete()
        {
            foreach (var (image, work) in m_Pending)
                image.Start(Task.Run(work));
            m_Pending.Clear();
        }

        // The texture's imported pixels at the largest mip level that fits `cap`, read on the CPU. A non-readable
        // texture's pixels are not kept in memory, but a copy of its serialized data marked readable has them.
        Pixels Read(Texture texture, int cap)
        {
            if (texture == null)
                return null;
            if (m_Pixels.TryGetValue((texture, cap), out var cached))
                return cached;
            foreach (var read in m_Pixels)
            {
                if (read.Key.Item1 == texture && read.Key.Item2 > cap)
                    return read.Value;
            }

            Pixels pixels = null;
            Object copy = null;
            try
            {
                switch (texture)
                {
                    case Texture2D texture2D:
                    {
                        var readable = texture2D.isReadable ? texture2D : (Texture2D)(copy = ReadableCopy(texture2D, new Texture2D(2, 2)));
                        var mip = MipFor(readable.width, readable.height, readable.mipmapCount, cap);
                        pixels = new Pixels { Data = readable.GetPixels32(mip), Width = Math.Max(1, readable.width >> mip), Height = Math.Max(1, readable.height >> mip) };
                        break;
                    }
                    // Texture arrays are flattened before they get here.
                    default:
                        m_Warn?.Invoke($"texture '{texture.name}' is a {texture.GetType().Name}, which is not exported");
                        break;
                }
                if (pixels != null)
                    pixels.Srgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
            }
            catch (Exception e)
            {
                m_Warn?.Invoke($"texture '{texture.name}' could not be read ({e.Message}), so it is not exported");
                pixels = null;
            }
            finally
            {
                if (copy != null)
                    Object.DestroyImmediate(copy);
            }
            m_Pixels[(texture, cap)] = pixels;
            return pixels;
        }

        internal static T ReadableCopy<T>(T source, T target) where T : Texture
        {
            target.hideFlags = HideFlags.HideAndDontSave;
            EditorUtility.CopySerialized(source, target);
            using (var serialized = new SerializedObject(target))
            {
                serialized.FindProperty("m_IsReadable").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            return target;
        }

        static int MipFor(int width, int height, int mipCount, int cap)
        {
            var mip = 0;
            while (mip < mipCount - 1 && Math.Max(width >> mip, height >> mip) > cap)
                mip++;
            return mip;
        }

        static byte[] EncodeColor(Pixels source, int cap, bool withAlpha, bool linearSpace)
        {
            var (width, height) = Fit(source.Width, source.Height, cap);
            var pixels = Resample(source, width, height);
            var encode = linearSpace && !source.Srgb;    // a linear texture read as color: encode as sRGB
            var channels = withAlpha ? 4 : 3;
            var bytes = new byte[width * height * channels];
            for (int i = 0, o = 0; i < pixels.Length; i++, o += channels)
            {
                var p = pixels[i];
                bytes[o] = encode ? s_LinearToSrgb[p.r] : p.r;
                bytes[o + 1] = encode ? s_LinearToSrgb[p.g] : p.g;
                bytes[o + 2] = encode ? s_LinearToSrgb[p.b] : p.b;
                if (withAlpha)
                    bytes[o + 3] = p.a;
            }
            return withAlpha ? EncodePng(bytes, width, height, 4) : EncodeJpg(bytes, width, height);
        }

        // Unity stores normals as RG, or AG (DXT5nm); glTF wants tangent-space XYZ in RGB. As UnpackNormalmapRGorAG.
        // A normal map imported as an sRGB color texture is decoded first, as the shader samples it.
        static byte[] EncodeNormal(Pixels source, int cap, bool linearSpace)
        {
            var (width, height) = Fit(source.Width, source.Height, cap);
            var pixels = Resample(source, width, height);
            var decode = linearSpace && source.Srgb;
            var bytes = new byte[width * height * 3];
            for (int i = 0, o = 0; i < pixels.Length; i++, o += 3)
            {
                var p = pixels[i];
                var r = decode ? s_SrgbToLinear[p.r] : p.r;
                var g = decode ? s_SrgbToLinear[p.g] : p.g;
                var x = (r / 255f) * (p.a / 255f) * 2 - 1;
                var y = g / 255f * 2 - 1;
                var z = (float)Math.Sqrt(Math.Max(0, 1 - Math.Min(1, x * x + y * y)));
                bytes[o] = ToByte(x * 0.5f + 0.5f);
                bytes[o + 1] = ToByte(y * 0.5f + 0.5f);
                bytes[o + 2] = ToByte(z * 0.5f + 0.5f);
            }
            return EncodePng(bytes, width, height, 3);
        }

        // glTF's occlusion (R), roughness (G) and metallic (B), linear, from Unity's metallic (R) and smoothness (A) map,
        // its occlusion map (G), and smoothness scaled as the shader scales it. Colors are read as the shader samples them:
        // an sRGB texture's channels decoded, alpha never.
        static byte[] EncodeOcclusionRoughnessMetallic(Pixels metalGloss, Pixels occlusion, Pixels albedo, float smoothnessScale, int cap, bool linearSpace)
        {
            var width = 1;
            var height = 1;
            foreach (var p in new[] { metalGloss, occlusion, albedo })
            {
                if (p == null)
                    continue;
                width = Math.Max(width, p.Width);
                height = Math.Max(height, p.Height);
            }
            (width, height) = Fit(width, height, cap);
            var metal = metalGloss != null ? Resample(metalGloss, width, height) : null;
            var occ = occlusion != null ? Resample(occlusion, width, height) : null;
            var alb = albedo != null ? Resample(albedo, width, height) : null;
            var decodeMetal = linearSpace && metalGloss != null && metalGloss.Srgb;
            var decodeOcclusion = linearSpace && occlusion != null && occlusion.Srgb;

            var bytes = new byte[width * height * 3];
            for (int i = 0, o = 0; i < width * height; i++, o += 3)
            {
                byte smoothness = 255;
                var hasSmoothness = false;
                if (alb != null)
                {
                    smoothness = alb[i].a;
                    hasSmoothness = true;
                }
                else if (metal != null)
                {
                    smoothness = metal[i].a;
                    hasSmoothness = true;
                }
                bytes[o] = occ != null ? (decodeOcclusion ? s_SrgbToLinear[occ[i].g] : occ[i].g) : (byte)255;
                bytes[o + 1] = hasSmoothness ? ToByte(1 - smoothness / 255f * smoothnessScale) : (byte)255;
                bytes[o + 2] = metal != null ? (decodeMetal ? s_SrgbToLinear[metal[i].r] : metal[i].r) : (byte)255;
            }
            return EncodeJpg(bytes, width, height);
        }

        static (int, int) Fit(int width, int height, int cap)
        {
            var scale = Math.Min(1f, (float)cap / Math.Max(width, height));
            return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        }

        // For a texture without a mip level at the right size, or inputs of different sizes. Same size: as is.
        // Separable: a box filter (area average) along an axis that shrinks, since bilinear would read 2 of every N
        // source pixels when shrinking by N and alias; bilinear along an axis that grows. One output row at a time,
        // so the only extra memory is one source row.
        internal static Color32[] Resample(Pixels source, int width, int height)
        {
            if (source.Width == width && source.Height == height)
                return source.Data;
            var columns = Taps(source.Width, width);
            var rows = Taps(source.Height, height);
            var result = new Color32[width * height];
            var row = new float[source.Width * 4];
            for (var y = 0; y < height; y++)
            {
                Array.Clear(row, 0, row.Length);
                foreach (var (sy, wy) in rows[y])
                {
                    var offset = sy * source.Width;
                    for (int x = 0, o = 0; x < source.Width; x++, o += 4)
                    {
                        var p = source.Data[offset + x];
                        row[o] += p.r * wy;
                        row[o + 1] += p.g * wy;
                        row[o + 2] += p.b * wy;
                        row[o + 3] += p.a * wy;
                    }
                }
                for (var x = 0; x < width; x++)
                {
                    float r = 0, g = 0, b = 0, a = 0;
                    foreach (var (sx, wx) in columns[x])
                    {
                        var o = sx * 4;
                        r += row[o] * wx;
                        g += row[o + 1] * wx;
                        b += row[o + 2] * wx;
                        a += row[o + 3] * wx;
                    }
                    result[y * width + x] = new Color32(Round(r), Round(g), Round(b), Round(a));
                }
            }
            return result;
        }

        // For each target index, the source indices it reads and their weights, which sum to one. Shrinking: every
        // source pixel the target pixel covers, weighted by how much of it is covered. Growing: the two nearest.
        static (int index, float weight)[][] Taps(int source, int target)
        {
            var taps = new (int, float)[target][];
            var scale = (double)source / target;
            for (var i = 0; i < target; i++)
            {
                if (target < source)
                {
                    double start = i * scale, end = (i + 1) * scale;
                    int first = (int)start, last = Math.Min(source - 1, (int)Math.Ceiling(end) - 1);
                    taps[i] = new (int, float)[last - first + 1];
                    for (var s = first; s <= last; s++)
                        taps[i][s - first] = (s, (float)((Math.Min(end, s + 1) - Math.Max(start, s)) / scale));
                }
                else
                {
                    var center = Math.Max(0.0, (i + 0.5) * scale - 0.5);
                    var s0 = Math.Min((int)center, source - 1);
                    var s1 = Math.Min(s0 + 1, source - 1);
                    var f = (float)(center - s0);
                    taps[i] = new[] { (s0, 1 - f), (s1, f) };
                }
            }
            return taps;
        }

        static byte Round(float value) => (byte)Math.Max(0, Math.Min(255, (int)(value + 0.5f)));

        static byte ToByte(float value) => (byte)Math.Max(0, Math.Min(255, (int)(value * 255 + 0.5f)));

        // The sRGB transfer functions, byte to byte.
        static byte[] BuildTable(bool toSrgb)
        {
            var table = new byte[256];
            for (var i = 0; i < 256; i++)
            {
                var v = i / 255.0;
                var converted = toSrgb
                    ? (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055)
                    : (v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
                table[i] = (byte)Math.Max(0, Math.Min(255, (int)(converted * 255 + 0.5)));
            }
            return table;
        }

        // Thread-safe: Unity's ImageConversion array encoders.
        static byte[] EncodePng(byte[] pixels, int width, int height, int channels) =>
            ImageConversion.EncodeArrayToPNG(pixels, channels == 4 ? GraphicsFormat.R8G8B8A8_UNorm : GraphicsFormat.R8G8B8_UNorm, (uint)width, (uint)height);

        static byte[] EncodeJpg(byte[] rgb, int width, int height) =>
            ImageConversion.EncodeArrayToJPG(rgb, GraphicsFormat.R8G8B8_UNorm, (uint)width, (uint)height, 0, JpgQuality);

        // A color texture whose source file is already what glTF wants: a PNG for a texture that keeps alpha, a JPG for
        // one that does not, imported as a plain sRGB texture and no larger than the cap. As glTFast does, its bytes
        // are copied: re-encoding a 2048 PNG costs more than the rest of an export.
        static bool TryReadSourceFile(Texture texture, GlbImageKind kind, int cap, out byte[] bytes)
        {
            bytes = null;
            var path = AssetDatabase.GetAssetPath(texture);
            if (string.IsNullOrEmpty(path) || !(texture is Texture2D))
                return false;
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (kind == GlbImageKind.ColorWithAlpha ? extension != ".png" : extension != ".jpg" && extension != ".jpeg")
                return false;
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer) || !importer.sRGBTexture || importer.textureType != TextureImporterType.Default)
                return false;
            // The file's pixels are the imported ones only with the channels as they are, and alpha taken from the file
            // (not from grayscale, nor dropped).
            if (importer.swizzleR != TextureImporterSwizzle.R || importer.swizzleG != TextureImporterSwizzle.G
                || importer.swizzleB != TextureImporterSwizzle.B || importer.swizzleA != TextureImporterSwizzle.A)
                return false;
            if (kind == GlbImageKind.ColorWithAlpha && importer.alphaSource != TextureImporterAlphaSource.FromInput)
                return false;
            importer.GetSourceTextureWidthAndHeight(out var width, out var height);
            if (width > cap || height > cap)
                return false;
            var file = FileUtil.GetPhysicalPath(path);
            if (!File.Exists(file))
                return false;
            bytes = File.ReadAllBytes(file);
            return true;
        }
    }

    // An image glTFast writes as it is: its bytes come from GlbTextureBaker.
    sealed class GlbImage : ImageExportBase
    {
        readonly GlbTextureBaker m_Baker;
        readonly string m_Name;
        Task<byte[]> m_Encoding;

        internal GlbImageKind Kind { get; }

        internal GlbImage(GlbTextureBaker baker, GlbImageKind kind, string name, FilterMode filterMode, TextureWrapMode wrapU, TextureWrapMode wrapV)
        {
            m_Baker = baker;
            Kind = kind;
            m_Name = string.IsNullOrEmpty(name) ? "texture" : name;
            FilterMode = filterMode;
            WrapModeU = wrapU;
            WrapModeV = wrapV;
        }

        bool IsJpg => Kind == GlbImageKind.Color || Kind == GlbImageKind.OcclusionRoughnessMetallic;

        public override string FileName => $"{m_Name}{(Kind == GlbImageKind.OcclusionRoughnessMetallic ? "_orm" : Kind == GlbImageKind.Normal ? "_normal" : "")}.{(IsJpg ? "jpg" : "png")}";
#if PIPELINE_GLTFAST_7
        public override ImageMimeType MimeType => IsJpg ? ImageMimeType.Jpeg : ImageMimeType.Png;
#else
        public override string MimeType => IsJpg ? "image/jpeg" : "image/png";
#endif
        public override FilterMode FilterMode { get; }
        public override TextureWrapMode WrapModeU { get; }
        public override TextureWrapMode WrapModeV { get; }

        internal void Start(Task<byte[]> encoding) => m_Encoding = encoding;

        public override byte[] GetData()
        {
            if (m_Encoding == null)
                m_Baker.Complete();
            return m_Encoding.GetAwaiter().GetResult();
        }

        public override bool Write(string filePath, bool overwrite)
        {
            if (!overwrite && File.Exists(filePath))
                return false;
            File.WriteAllBytes(filePath, GetData());
            return true;
        }
    }
}
