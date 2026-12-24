using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Compilation
{
    /// <summary>
    /// An assembly name that Unity's own modules grant <see cref="InternalsVisibleToAttribute"/>. Code
    /// compiled under it may call their internal APIs: Roslyn honors the grant at compile time and
    /// Mono at load time.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class InternalsAccessName
    {
        static readonly string[] k_RequiredGrantors = { "UnityEditor.CoreModule", "UnityEngine.CoreModule" };

        static string[] s_Candidates;

        /// <summary>
        /// A name both core modules grant that no loaded assembly uses yet, so each compile under it
        /// loads as a new assembly: the Editor hands back the already-loaded assembly for a name it
        /// has seen. Names of Unity's own test assemblies come first, since the Editor never loads a
        /// real assembly of that name, then names granted by the most Unity modules. Null once every
        /// such name is loaded, until the next domain reload.
        /// </summary>
        internal static string Get()
        {
            s_Candidates ??= Candidates();
            var loaded = LoadedNames();
            return Array.Find(s_Candidates, name => !loaded.Contains(name));
        }

        static HashSet<string> LoadedNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var assembly in PipelineUtils.GetLoadedAssemblies())
            {
                if (!assembly.IsDynamic)
                    names.Add(PipelineUtils.GetAssemblyName(assembly));
            }
            return names;
        }

        static string[] Candidates()
        {
            var assemblies = new List<System.Reflection.Assembly>();
            var loaded = new HashSet<string>(StringComparer.Ordinal);
            foreach (var assembly in PipelineUtils.GetLoadedAssemblies())
            {
                if (assembly.IsDynamic)
                    continue;
                assemblies.Add(assembly);
                loaded.Add(PipelineUtils.GetAssemblyName(assembly));
            }

            var grantCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var module in assemblies)
            {
                var moduleName = PipelineUtils.GetAssemblyName(module);
                if (!moduleName.StartsWith("UnityEngine.", StringComparison.Ordinal) && !moduleName.StartsWith("UnityEditor.", StringComparison.Ordinal))
                    continue;
                foreach (var name in GrantedNames(module))
                {
                    grantCounts.TryGetValue(name, out var count);
                    grantCounts[name] = count + 1;
                }
            }

            var requiredGrantors = assemblies.FindAll(a => Array.IndexOf(k_RequiredGrantors, PipelineUtils.GetAssemblyName(a)) >= 0);
            if (requiredGrantors.Count != k_RequiredGrantors.Length)
                return Array.Empty<string>();

            var candidates = new HashSet<string>(GrantedNames(requiredGrantors[0]), StringComparer.Ordinal);
            for (var i = 1; i < requiredGrantors.Count; i++)
                candidates.IntersectWith(GrantedNames(requiredGrantors[i]));
            candidates.ExceptWith(loaded);

            var sorted = new string[candidates.Count];
            candidates.CopyTo(sorted);
            Array.Sort(sorted, (a, b) =>
            {
                var byTest = (b.IndexOf("Test", StringComparison.Ordinal) >= 0).CompareTo(a.IndexOf("Test", StringComparison.Ordinal) >= 0);
                if (byTest != 0)
                    return byTest;
                var byGrants = grantCounts[b].CompareTo(grantCounts[a]);
                return byGrants != 0 ? byGrants : string.CompareOrdinal(a, b);
            });
            return sorted;
        }

        /// <summary>The names an assembly grants internal access to, without a public key.</summary>
        static IEnumerable<string> GrantedNames(System.Reflection.Assembly assembly)
        {
            object[] attributes;
            try
            {
                attributes = assembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), false);
            }
            catch
            {
                return Array.Empty<string>();
            }

            var seen = new HashSet<string>();
            var names = new List<string>();
            foreach (InternalsVisibleToAttribute attribute in attributes)
            {
                if (attribute.AssemblyName.IndexOf("PublicKey", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                var name = attribute.AssemblyName.Split(',')[0].Trim();
                if (seen.Add(name))
                    names.Add(name);
            }
            return names;
        }
    }
}
