using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityPipeline.System.Reflection.Metadata;
using UnityPipeline.System.Reflection.PortableExecutable;

namespace Unity.Pipeline.Editor.BuildProcessors
{
    /// <summary>
    /// Leaves <c>Unity.Pipeline.Attributes</c> out of a player when no other assembly in it
    /// references it, such as a build whose command assemblies are compiled out by their defines.
    /// </summary>
    class AttributesAssemblyBuildFilter : IFilterBuildAssemblies
    {
        const string AttributesAssemblyName = "Unity.Pipeline.Attributes";

        public int callbackOrder => 0;

        public string[] OnFilterAssemblies(BuildOptions buildOptions, string[] assemblies) => Filter(assemblies);

        internal static string[] Filter(string[] assemblies)
        {
            var attributes = Array.FindIndex(assemblies, IsAttributesAssembly);
            if (attributes < 0)
                return assemblies;

            for (var i = 0; i < assemblies.Length; i++)
            {
                if (i != attributes && ReferencesAttributes(assemblies[i]))
                    return assemblies;
            }

            var filtered = new string[assemblies.Length - 1];
            Array.Copy(assemblies, 0, filtered, 0, attributes);
            Array.Copy(assemblies, attributes + 1, filtered, attributes, filtered.Length - attributes);
            return filtered;
        }

        static bool IsAttributesAssembly(string path) =>
            string.Equals(Path.GetFileNameWithoutExtension(path), AttributesAssemblyName, StringComparison.OrdinalIgnoreCase);

        // An assembly that can't be read counts as a reference: dropping the DLL wrongly breaks the player.
        static bool ReferencesAttributes(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                using var pe = new PEReader(stream);
                if (!pe.HasMetadata)
                    return false;

                var md = pe.GetMetadataReader();
                foreach (var handle in md.AssemblyReferences)
                {
                    if (md.StringComparer.Equals(md.GetAssemblyReference(handle).Name, AttributesAssemblyName))
                        return true;
                }
                return false;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is BadImageFormatException)
            {
                return true;
            }
        }
    }
}
