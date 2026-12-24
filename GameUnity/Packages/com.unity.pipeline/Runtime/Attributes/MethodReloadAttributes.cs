using System;

namespace Unity.Pipeline.MethodReload
{
    /// <summary>
    /// Marks a method as reloadable: edit its body directly in the original source file and
    /// apply the file with <c>script.methodreload reload</c>, <c>reload_editor</c> or
    /// <c>reload_player</c>. The running instance picks up the new body without a domain reload.
    /// Any return type works except IEnumerable, IEnumerable&lt;T&gt; and IEnumerator&lt;T&gt;. Bodies
    /// may touch non-public members of the target type on the interpreter backends
    /// (<c>reload_editor</c>, <c>reload_player</c>); <c>reload</c> allows public members only.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public class MethodReloadAttribute : Attribute
    {
        /// <summary>
        /// Whether this method requires main thread execution.
        /// Defaults to true for Unity API safety.
        /// </summary>
        public bool RequireMainThread { get; set; } = true;
    }

    /// <summary>
    /// Marks a parameterless instance method to be invoked after a method reload is applied to its
    /// declaring component. Fires once per reload that binds at least one override on
    /// the type, on every live instance — a place to re-initialize or refresh state when the code is
    /// swapped (analogous to a domain-reload-free OnEnable). The method runs on the main thread;
    /// exceptions are logged, not propagated. Only UnityEngine.Object-derived types are supported
    /// (instances are discovered via FindObjectsByType).
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    [JetBrains.Annotations.MeansImplicitUse]
    public class OnMethodReloadedAttribute : Attribute
    {
    }

    /// <summary>
    /// Marks a compiled static method as the method reload override for a specific <c>[MethodReload]</c>
    /// method. Emitted by the reload pipeline on the code it generates from an edited source file
    /// (see <c>SourceCodeTransformer</c>); user code does not write it by hand.
    ///
    /// Override signature: the original method's signature plus the target instance as the first
    /// parameter. Example: <c>void Update()</c> becomes <c>static void Update(TargetType instance)</c>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public class MethodReloadOverrideMethodAttribute : Attribute
    {
        /// <summary>
        /// Target method identifier in format "TypeName.MethodName"
        /// Must match a method marked with [MethodReload].
        /// </summary>
        public string TargetMethodId { get; }

        /// <summary>Mark a method as the method-reload override for the given target method.</summary>
        /// <param name="targetMethodId">Target method identifier, "TypeName.MethodName".</param>
        public MethodReloadOverrideMethodAttribute(string targetMethodId)
        {
            TargetMethodId = targetMethodId ?? throw new ArgumentNullException(nameof(targetMethodId));
        }
    }
}
