// The built-in Terrain module (com.unity.modules.terrain) is not a package dependency; the
// PIPELINE_HAS_TERRAIN_MODULE symbol comes from the asmdef versionDefines and is only set when the
// module is enabled in the project. The commands use the Terrain module's editing API
// (UnityEditor.TerrainTools.TerrainEditUtility), so they also need an Editor that has it:
// PIPELINE_HAS_TERRAIN_EDIT_API, from the Unity version. Without either, the commands do not exist.
#if PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Pipeline.Commands;
using UnityEditor.TerrainTools;

namespace Unity.Pipeline.Editor.Commands.Terrains
{
    /// <summary>
    /// The shape arguments of a terrain command (region, circle, or path with width; in meters or normalized), validated
    /// and turned into the engine's <see cref="TerrainRegion"/> in meters. The engine decides which samples and texels a
    /// shape covers; this class keeps the agent-facing contract: the units, the hints about likely unit mistakes, and the
    /// wording of the results.
    /// </summary>
    internal sealed class TerrainShape
    {
        // A disc or corridor narrower than this many cells, or a rectangle narrower than one cell, is widened by the engine
        // to cover the cells it crosses (half a cell diagonal, rounded up, as TerrainEditUtility does).
        const float k_CoverCellFactor = 0.71f;

        /// <summary>"all" | "rect" | "circle" | "path".</summary>
        public string Name { get; private set; }

        /// <summary>The shape in meters, for the engine.</summary>
        public TerrainRegion Region { get; private set; }

        /// <summary>True when no shape argument was given (the whole terrain).</summary>
        public bool IsWhole => Name == "all";

        /// <summary>The shape's parameters in meters: the rectangle, the disc, or the polyline and its full width.</summary>
        public Rect Rect { get; private set; }
        public Vector2 Center { get; private set; }
        public float Radius { get; private set; }
        public Vector2[] Points { get; private set; }
        public float PathWidth { get; private set; }

        public float PathLength
        {
            get
            {
                float length = 0f;
                for (int i = 1; Points != null && i < Points.Length; i++)
                    length += Vector2.Distance(Points[i - 1], Points[i]);
                return length;
            }
        }

        /// <summary>Set when a shape in meters sits entirely within 1 m of the south-west corner of a terrain much larger than
        /// that, which is almost always 0..1 fractions passed without units=normalized. A note, not an error: such a shape
        /// is legal.</summary>
        public string UnitsNote { get; private set; }

        /// <summary>'units': meters (default: terrain-local x / z from the terrain's south-west corner, heights above its base)
        /// or normalized (0..1 of the terrain size). Agents mostly receive positions in meters, and converting them by hand was
        /// the most common argument error when normalized was the default, so meters is the default. "metres" is accepted too.</summary>
        public static bool IsMeters(string units)
        {
            var u = (units ?? "").Trim().ToLowerInvariant();
            if (u == "" || u == "meters" || u == "metres" || u == "m")
                return true;
            if (u == "normalized" || u == "normalised" || u == "n")
                return false;
            throw new InvalidUsageException($"'units' must be 'meters' (the default) or 'normalized'; got '{units}'.");
        }

        /// <summary>Parse the exclusive shape arguments; with none of them the whole terrain.</summary>
        public static TerrainShape Parse(float[] region, float[] circle, float[][] path, float width, Vector3 size, string units = null)
        {
            bool meters = IsMeters(units);
            var shape = new TerrainShape();
            if (meters && LooksNormalized(region, circle, path, size))
                shape.UnitsNote = "every coordinate is within 1 m of the terrain's south-west corner; if they were meant as fractions of the terrain, pass units=normalized.";
            int given = (region != null ? 1 : 0) + (circle != null ? 1 : 0) + (path != null ? 1 : 0);
            if (given > 1)
                throw new InvalidUsageException("'region', 'circle' and 'path' are exclusive; pass one of them.");
            if (width > 0f && path == null)
                throw new InvalidUsageException("'width' only applies together with 'path'.");

            if (path != null)
            {
                if (path.Length < 2)
                    throw new InvalidUsageException("'path' needs at least two points [[x, z], [x, z], ...].");
                if (!(width > 0f))
                    throw new InvalidUsageException("'width' (meters, the corridor's full width) must be > 0 when 'path' is given.");
                var points = new Vector2[path.Length];
                for (int i = 0; i < path.Length; i++)
                {
                    var p = path[i];
                    if (p == null || p.Length != 2)
                        throw new InvalidUsageException($"'path' point {i} must be [x, z].");
                    var m = meters ? new Vector2(p[0], p[1]) : new Vector2(p[0] * size.x, p[1] * size.z);
                    if (m.x < 0f || m.x > size.x || m.y < 0f || m.y > size.z)
                        throw new InvalidUsageException(meters
                            ? $"'path' point {i} lies outside the terrain ({size.x} x {size.z} m); got [{p[0]}, {p[1]}] m."
                            : $"'path' point {i} must be normalized 0..1; got [{p[0]}, {p[1]}]." + MetersHint(p));
                    points[i] = m;
                }
                shape.Region = TerrainRegion.Path(points, width);
                shape.Name = "path";
                shape.Points = points;
                shape.PathWidth = width;
            }
            else if (circle != null)
            {
                if (circle.Length != 3 || !(circle[2] > 0f))
                    throw new InvalidUsageException(meters ? "'circle' must be [x, z, radius] in meters with a positive radius." : "'circle' must be [u, v, radius] with a positive radius.");
                if (!meters && (circle[0] < 0f || circle[0] > 1f || circle[1] < 0f || circle[1] > 1f))
                    throw new InvalidUsageException($"'circle' centre must be normalized 0..1; got [{circle[0]}, {circle[1]}]." + MetersHint(circle));
                // A normalized radius is a fraction of the terrain width.
                shape.Center = meters ? new Vector2(circle[0], circle[1]) : new Vector2(circle[0] * size.x, circle[1] * size.z);
                shape.Radius = meters ? circle[2] : circle[2] * size.x;
                shape.Region = TerrainRegion.Circle(shape.Center, shape.Radius);
                shape.Name = "circle";
            }
            else if (region != null)
            {
                shape.Rect = ParseRegion(region, meters, size);
                shape.Region = TerrainRegion.Rectangle(shape.Rect);
                shape.Name = "rect";
            }
            else
            {
                shape.Region = TerrainRegion.whole;
                shape.Name = "all";
            }
            return shape;
        }

        static Rect ParseRegion(float[] region, bool meters, Vector3 size)
        {
            string corners = meters ? "[x0, z0, x1, z1] in meters (two corners, not x / z / width / height)" : "[u0, v0, u1, v1] (two corners, not u / v / width / height)";
            if (region.Length != 4)
                throw new InvalidUsageException($"'region' must be {corners}; got {region.Length} values.");
            float sx = meters ? 1f : size.x, sz = meters ? 1f : size.z;
            float x0 = region[0] * sx, z0 = region[1] * sz, x1 = region[2] * sx, z1 = region[3] * sz;
            const float k_Slack = 1e-4f;
            if (x0 < -k_Slack * size.x || x1 > size.x * (1f + k_Slack) || z0 < -k_Slack * size.z || z1 > size.z * (1f + k_Slack) ||
                x1 < -k_Slack * size.x || x0 > size.x * (1f + k_Slack) || z1 < -k_Slack * size.z || z0 > size.z * (1f + k_Slack))
                throw new InvalidUsageException(meters
                    ? $"'region' lies outside the terrain ({size.x} x {size.z} m); got [{string.Join(", ", region)}] m."
                    : $"'region' values must be normalized 0..1; got [{string.Join(", ", region)}]." + MetersHint(region));
            if (!(region[2] > region[0]) || !(region[3] > region[1]))
                throw new InvalidUsageException($"'region' must be {corners} with the second corner north-east of the first; got [{string.Join(", ", region)}].");
            return Rect.MinMaxRect(Mathf.Clamp(x0, 0f, size.x), Mathf.Clamp(z0, 0f, size.z), Mathf.Clamp(x1, 0f, size.x), Mathf.Clamp(z1, 0f, size.z));
        }

        static string MetersHint(float[] values) => Array.Exists(values, v => v > 1f) ? " These look like meters, which are the default: drop units=normalized." : "";

        static bool LooksNormalized(float[] region, float[] circle, float[][] path, Vector3 size)
        {
            if (Mathf.Min(size.x, size.z) < 20f)
                return false;
            var count = 0;
            if (!AllNormalized(region, ref count) || !AllNormalized(circle, ref count))
                return false;
            if (path != null)
            {
                foreach (var p in path)
                {
                    if (!AllNormalized(p, ref count))
                        return false;
                }
            }
            return count > 0;
        }

        static bool AllNormalized(float[] values, ref int count)
        {
            if (values == null)
                return true;
            foreach (var v in values)
            {
                if (!(v >= 0f && v <= 1f))
                    return false;
            }
            count += values.Length;
            return true;
        }

        /// <summary>The shape as the engine edits it on a grid of the given cell size: discs and corridors narrower than half a
        /// cell diagonal, and rectangles narrower than a cell, are widened, keeping their centers. Returns this shape when
        /// nothing changes.</summary>
        public TerrainShape CoveringCells(float cell)
        {
            float minimum = cell * k_CoverCellFactor;
            switch (Name)
            {
                case "circle" when Radius < minimum:
                    return new TerrainShape { Name = Name, Center = Center, Radius = minimum, Region = TerrainRegion.Circle(Center, minimum) };
                case "path" when PathWidth * 0.5f < minimum:
                    return new TerrainShape { Name = Name, Points = Points, PathWidth = minimum * 2f, Region = TerrainRegion.Path(Points, minimum * 2f) };
                case "rect" when Rect.width < cell || Rect.height < cell:
                    var c = Rect.center;
                    float w = Mathf.Max(Rect.width, cell), h = Mathf.Max(Rect.height, cell);
                    var r = new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h);
                    return new TerrainShape { Name = Name, Rect = r, Region = TerrainRegion.Rectangle(r) };
                default:
                    return this;
            }
        }

        /// <summary>The shape in meters, in words, for results.</summary>
        public string DescribeMeters(Vector3 size)
        {
            switch (Name)
            {
                case "path":
                    return $"path of {Points.Length} points, width {PathWidth:0.##} m, length {PathLength:0.#} m";
                case "circle":
                    return $"circle at ({Center.x:0.#}, {Center.y:0.#}) m, radius {Radius:0.##} m";
                case "rect":
                    return $"rectangle ({Rect.xMin:0.#}, {Rect.yMin:0.#}) to ({Rect.xMax:0.#}, {Rect.yMax:0.#}) m";
                default:
                    return $"whole terrain ({size.x:0.#} x {size.z:0.#} m)";
            }
        }

        /// <summary>The notes an edit of this shape on a grid of the given cell size reports: the shape widened to cover the
        /// grid's cells, and a likely unit mistake.</summary>
        public List<string> Notes(string gridName, float cellMeters)
        {
            var notes = new List<string>();
            var grow = GrowNote(CoveringCells(cellMeters), gridName, cellMeters);
            if (grow != null)
                notes.Add(grow);
            if (UnitsNote != null)
                notes.Add(UnitsNote);
            return notes;
        }

        /// <summary>The note to add when the shape was widened to cover the cells of the grid edited, or null.</summary>
        public string GrowNote(TerrainShape effective, string gridName, float cellMeters)
        {
            if (ReferenceEquals(this, effective))
                return null;
            switch (Name)
            {
                case "path":
                    return $"path width {PathWidth:0.#} m is narrower than the {gridName} cell ({cellMeters:0.#} m); covered every cell the path crosses (effective width {effective.PathWidth:0.#} m).";
                case "circle":
                    return $"circle radius {Radius:0.#} m is smaller than the {gridName} cell ({cellMeters:0.#} m); grown to {effective.Radius:0.#} m so it covers the cell it sits in.";
                default:
                    return $"region is narrower than the {gridName} cell ({cellMeters:0.#} m); widened to one cell.";
            }
        }
    }

    /// <summary>The descriptions of the arguments several terrain commands share, so they read the same everywhere.</summary>
    static class TerrainArgs
    {
        public const string Terrain =
            "Reference to the Terrain GameObject, the Terrain component, or the TerrainData asset.";
        public const string Region =
            "Rectangle, two corners [x0, z0, x1, z1] in meters from the terrain's south-west corner (or [u0, v0, u1, v1] with units=normalized). Exclusive with circle and path.";
        public const string Circle =
            "Disc [x, z, radius] in meters (or [u, v, radius] with units=normalized, the radius as a fraction of the terrain width). Exclusive with region and path.";
        public const string Width =
            "Full width of the path corridor in meters. Required with path.";
        public const string Units =
            "meters (default): positions in meters from the terrain's south-west corner, heights in meters above its base. normalized: 0..1 of the terrain size and height.";
        public const string Timeout =
            "Timeout in seconds (default 120).";
        public const string Path =
            "Polyline [[x, z], ...] in meters (or [[u, v], ...] with units=normalized), at least two points; the shape is the corridor of 'width' meters along it. Exclusive with region and circle.";
    }
}
#endif // PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
