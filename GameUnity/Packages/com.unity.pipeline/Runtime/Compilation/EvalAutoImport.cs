using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Unity.Pipeline.Models;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Compilation
{
    /// <summary>
    /// Finds the namespace that declares a name a script could not resolve (CS0246, CS0103) or an
    /// extension method its receiver has no member for (CS1061), so the script can be compiled again
    /// with that namespace imported, or its error can name it. Partially written namespaces are not
    /// resolved.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class EvalAutoImport
    {
        const string k_TypeNotFound = "CS0246";
        const string k_NameNotFound = "CS0103";
        const string k_MemberNotFound = "CS1061";

        // Type name (with its `N arity suffix) to the namespaces declaring it, and extension method
        // name to the classes declaring it, built on first use from the loaded assemblies. A domain
        // reload, which is when that set changes, clears them.
        static Dictionary<string, SortedSet<string>> s_PublicIndex;
        static Dictionary<string, SortedSet<string>> s_AllIndex;
        static Dictionary<string, List<Type>> s_PublicExtensions;
        static Dictionary<string, List<Type>> s_AllExtensions;

        /// <summary>What one pass over a compilation's errors found.</summary>
        internal sealed class Resolution
        {
            /// <summary>The namespaces to import: one per unresolved name declared in exactly one.</summary>
            public readonly List<string> Namespaces = new List<string>();

            /// <summary>Whether some name is declared in several namespaces.</summary>
            public bool Ambiguous;
        }

        /// <summary>
        /// Looks up each unresolved name in <paramref name="diagnostics"/>. A name declared in
        /// several namespaces gets the candidates appended to its diagnostic's message.
        /// </summary>
        /// <param name="diagnostics">The failed compilation's diagnostics.</param>
        /// <param name="includeNonPublic">Whether non-public types are candidates too.</param>
        internal static Resolution Resolve(List<DiagnosticInfo> diagnostics, bool includeNonPublic)
        {
            var resolution = new Resolution();

            foreach (var diagnostic in diagnostics)
            {
                var candidates = Candidates(diagnostic, includeNonPublic, out var name);
                if (candidates.Count == 1)
                {
                    var ns = candidates.Min;
                    if (!resolution.Namespaces.Contains(ns))
                        resolution.Namespaces.Add(ns);
                }
                else if (candidates.Count > 1)
                {
                    resolution.Ambiguous = true;
                    ListCandidates(diagnostic, name, candidates);
                }
            }

            return resolution;
        }

        /// <summary>
        /// Appends to the message of each unresolved name in <paramref name="diagnostics"/> the
        /// namespaces that declare it, for a script compiled without auto-import.
        /// </summary>
        /// <param name="diagnostics">The failed compilation's diagnostics.</param>
        /// <param name="includeNonPublic">Whether non-public types are candidates too.</param>
        internal static void Suggest(List<DiagnosticInfo> diagnostics, bool includeNonPublic)
        {
            foreach (var diagnostic in diagnostics)
            {
                var candidates = Candidates(diagnostic, includeNonPublic, out var name);
                if (candidates.Count == 1)
                    diagnostic.Message += $" Add `using {candidates.Min};` to the code, or pass --auto-import.";
                else if (candidates.Count > 1)
                    ListCandidates(diagnostic, name, candidates);
            }
        }

        static void ListCandidates(DiagnosticInfo diagnostic, string name, SortedSet<string> candidates)
        {
            var qualified = new List<string>(candidates.Count);
            foreach (var ns in candidates)
                qualified.Add(ns + "." + name);
            diagnostic.Message += $" It is declared in several namespaces: " +
                $"{string.Join(", ", qualified)}. Add a using directive for the one you mean.";
        }

        static SortedSet<string> Candidates(DiagnosticInfo diagnostic, bool includeNonPublic, out string name)
        {
            name = null;
            var isName = diagnostic.Id == k_TypeNotFound || diagnostic.Id == k_NameNotFound;
            var isExtension = diagnostic.Id == k_MemberNotFound && diagnostic.ExtensionApplies != null;
            if (diagnostic.Severity != "error" || !(isName || isExtension) || !TryParseName(diagnostic.SpanText, out name, out var arity))
                return new SortedSet<string>();

            return isName
                ? Lookup(Index(includeNonPublic), name, arity, diagnostic.Id == k_TypeNotFound)
                : LookupExtension(Extensions(includeNonPublic), name, diagnostic.ExtensionApplies);
        }

        /// <summary>
        /// Splits a name as written, such as <c>Foo</c>, <c>Dictionary&lt;string, int&gt;</c> or the
        /// <c>.Foo</c> of a <c>?.</c> access, into its identifier and generic arity.
        /// </summary>
        static bool TryParseName(string text, out string name, out int arity)
        {
            name = null;
            arity = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            text = text.Trim().TrimStart('.');
            var open = text.IndexOf('<');
            name = open < 0 ? text : text.Substring(0, open).Trim();
            if (name.Length == 0)
                return false;
            foreach (var c in name)
            {
                if (!char.IsLetterOrDigit(c) && c != '_')
                    return false;
            }

            if (open >= 0)
            {
                arity = 1;
                var depth = 0;
                for (var i = open; i < text.Length; i++)
                {
                    if (text[i] == '<') depth++;
                    else if (text[i] == '>') depth--;
                    else if (text[i] == ',' && depth == 1) arity++;
                }
            }

            return true;
        }

        static SortedSet<string> Lookup(Dictionary<string, SortedSet<string>> index, string name, int arity, bool mayBeAttribute)
        {
            var candidates = new SortedSet<string>(StringComparer.Ordinal);
            if (index.TryGetValue(arity > 0 ? $"{name}`{arity}" : name, out var namespaces))
                candidates.UnionWith(namespaces);
            if (mayBeAttribute && arity == 0 && index.TryGetValue(name + "Attribute", out var attributeNamespaces))
                candidates.UnionWith(attributeNamespaces);
            return candidates;
        }

        static Dictionary<string, SortedSet<string>> Index(bool includeNonPublic)
        {
            if (includeNonPublic)
                return s_AllIndex ??= BuildIndex(includeNonPublic: true);
            return s_PublicIndex ??= BuildIndex(includeNonPublic: false);
        }

        static Dictionary<string, SortedSet<string>> BuildIndex(bool includeNonPublic)
        {
            var index = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (var type in ImportableTypes(includeNonPublic))
            {
                if (!index.TryGetValue(type.Name, out var namespaces))
                    index[type.Name] = namespaces = new SortedSet<string>(StringComparer.Ordinal);
                namespaces.Add(type.Namespace);
            }

            return index;
        }

        static SortedSet<string> LookupExtension(Dictionary<string, List<Type>> extensions, string name, Func<string, bool> applies)
        {
            var candidates = new SortedSet<string>(StringComparer.Ordinal);
            if (!extensions.TryGetValue(name, out var classes))
                return candidates;

            foreach (var type in classes)
            {
                if (applies(type.FullName))
                    candidates.Add(type.Namespace);
            }
            return candidates;
        }

        static Dictionary<string, List<Type>> Extensions(bool includeNonPublic)
        {
            if (includeNonPublic)
                return s_AllExtensions ??= BuildExtensions(includeNonPublic: true);
            return s_PublicExtensions ??= BuildExtensions(includeNonPublic: false);
        }

        static Dictionary<string, List<Type>> BuildExtensions(bool includeNonPublic)
        {
            var extensions = new Dictionary<string, List<Type>>(StringComparer.Ordinal);
            var flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly
                | (includeNonPublic ? BindingFlags.NonPublic : 0);
            foreach (var type in ImportableTypes(includeNonPublic))
            {
                if (!type.IsAbstract || !type.IsSealed)
                    continue;

                try
                {
                    if (!type.IsDefined(typeof(ExtensionAttribute), false))
                        continue;

                    foreach (var method in type.GetMethods(flags))
                    {
                        if (!method.IsDefined(typeof(ExtensionAttribute), false))
                            continue;
                        if (!extensions.TryGetValue(method.Name, out var classes))
                            extensions[method.Name] = classes = new List<Type>();
                        if (!classes.Contains(type))
                            classes.Add(type);
                    }
                }
                catch
                {
                    // A class whose attributes or signatures name an assembly that isn't loaded offers no candidates.
                }
            }

            return extensions;
        }

        static IEnumerable<Type> ImportableTypes(bool includeNonPublic)
        {
            foreach (var assembly in PipelineUtils.GetLoadedAssemblies())
            {
                if (assembly.IsDynamic)
                    continue;

                foreach (var type in LoadableTypes(assembly))
                {
                    if (type == null || type.IsNested || string.IsNullOrEmpty(type.Namespace) || type.Name.IndexOf('<') >= 0)
                        continue;
                    if (!type.IsPublic && !includeNonPublic)
                        continue;

                    yield return type;
                }
            }
        }

        static Type[] LoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types;
            }
            catch
            {
                return Array.Empty<Type>();
            }
        }
    }
}
