using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
// Roslyn — the bundled UnityPipeline.Microsoft.CodeAnalysis* plugins — ships only to the Editor and
// Mono desktop players (Runtime/Plugins/CodeAnalysis/*.dll.meta), so mobile, console and IL2CPP players compile the
// source-reload path out. The dotnet harnesses (IlInterpreter/BundledRoslyn.props) define PIPELINE_HAS_ROSLYN.
#if UNITY_EDITOR || (UNITY_STANDALONE && !ENABLE_IL2CPP) || PIPELINE_HAS_ROSLYN
using UnityPipeline.Microsoft.CodeAnalysis;
using UnityPipeline.Microsoft.CodeAnalysis.CSharp;
using UnityPipeline.Microsoft.CodeAnalysis.CSharp.Syntax;
#endif
using Unity.Pipeline.Commands;
using Unity.Pipeline.Compilation;

namespace Unity.Pipeline.MethodReload
{
#if UNITY_EDITOR || (UNITY_STANDALONE && !ENABLE_IL2CPP) || PIPELINE_HAS_ROSLYN
    /// <summary>
    /// Main orchestrator for in-place method reload processing.
    /// Handles the complete pipeline: source parsing -> transformation -> compilation.
    /// </summary>
    static class InPlaceReloadProcessor
    {
        /// <summary>Compiles a file's [MethodReload] methods; on the main thread it runs synchronously to avoid a deadlock.</summary>
        public static Task<InPlaceReloadResult> ProcessSourceFileAsync(string sourceFilePath, string assemblyDir = null, bool pdb = false, bool useInterpreter = false)
        {
            // Runs synchronously on the calling (main) thread; returns a completed Task.
            return Task.FromResult(ProcessSourceFileOnMainThread(sourceFilePath, assemblyDir, pdb, useInterpreter));
        }

        /// <summary>
        /// Process source file on main thread synchronously to avoid deadlocks.
        /// </summary>
        /// <param name="sourceFilePath">Path to source file containing [MethodReload] methods.</param>
        /// <param name="assemblyDir">Optional directory to save compiled assembly.</param>
        /// <param name="pdb">Emit debug symbols mapped to the original source so breakpoints bind.</param>
        /// <param name="useInterpreter">Route the override through the interpreter backend instead of Assembly.Load.</param>
        /// <returns>Compilation result with success/failure and diagnostic information.</returns>
        public static InPlaceReloadResult ProcessSourceFileOnMainThread(string sourceFilePath, string assemblyDir = null, bool pdb = false, bool useInterpreter = false)
        {
            var result = new InPlaceReloadResult
            {
                SourceFilePath = sourceFilePath,
                Success = false
            };

            try
            {
                // The interpreter backend needs #line directives when source-line errors are
                // enabled: its runtime errors resolve locations from the embedded PDB, which are
                // only meaningful mapped to the user's file.
                var lineInfo = useInterpreter && MethodReloadCompiler.EmitSourceLineInfo;
                var prep = PrepareOverride(sourceFilePath, pdb || lineInfo, enforcePublicAccess: !useInterpreter);
                if (!prep.Success)
                {
                    result.ErrorMessage = prep.Error;
                    result.CompilationDiagnostics = prep.Diagnostics;
                    return result;
                }

                result.OriginalTypeName = prep.TypeName;
                result.ExtractedMethods = prep.MethodNames;
                result.UpToDateMethods = prep.UpToDateMethods;
                result.TransformedCode = prep.TransformedCode;

                // A method that matches the baseline again (the edit was undone) may still carry an
                // override from an earlier reload — drop it so the compiled body runs at full speed.
                foreach (var name in prep.UpToDateMethods)
                {
                    var id = $"{prep.TypeName}.{name}";
                    if (MethodReloadRegistry.UnregisterMethodOverride(id))
                        result.RevertedMethods.Add(id);
                }

                if (prep.MethodNames.Count == 0)
                {
                    result.Success = true;
                    result.CompilationDiagnostics = prep.Diagnostics;
                    return result;
                }

                var compilationResult = CompileTransformedCode(prep, assemblyDir, pdb, sourceFilePath, useInterpreter);

                result.Success = compilationResult.IsSuccess;
                result.AssemblyName = compilationResult.AssemblyName;
                result.RegisteredMethods = compilationResult.RegisteredMethods;
                result.CompilationDiagnostics = Concat(prep.Diagnostics, compilationResult.Diagnostics);

                if (!result.Success)
                    result.ErrorMessage = compilationResult.ErrorDetails ?? "Compilation failed";

                return result;
            }
            catch (Exception ex)
            {
                PipelineLog.Error($"MethodReload: Error processing source file {sourceFilePath}: {ex}");

                result.ErrorMessage = $"Processing error: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// What <see cref="PrepareOverride"/> hands back: the extracted type and surviving methods,
        /// the transformed source (null when everything was up to date), and the diagnostics
        /// gathered on the way. <see cref="Success"/> false means a hard failure with
        /// <see cref="Error"/> set.
        /// </summary>
        private sealed class OverridePreparation
        {
            public bool Success;
            public string Error;
            public string TypeName;
            public List<string> MethodNames;
            public List<string> UpToDateMethods = new List<string>();
            public string TransformedCode;
            public List<string> Diagnostics = new List<string>();
        }

        /// <summary>
        /// Shared prefix for in-place reload and push-to-player: read the file, extract [MethodReload]
        /// methods, drop the ones still matching the captured <see cref="MethodReloadBaseline"/> (they
        /// run correct AND faster compiled — <see cref="OverridePreparation.UpToDateMethods"/>
        /// reports them, and <paramref name="forceInclude"/> keeps named ones in anyway), reject
        /// non-public member access when the compiled backend will run the override
        /// (<paramref name="enforcePublicAccess"/>), and transform bodies into a static override
        /// class. When every method is up to date, succeeds with an empty
        /// <see cref="OverridePreparation.MethodNames"/> and a null
        /// <see cref="OverridePreparation.TransformedCode"/> — nothing to compile.
        /// </summary>
        private static OverridePreparation PrepareOverride(
            string sourceFilePath, bool pdb, bool enforcePublicAccess,
            string[] preprocessorSymbols = null, ICollection<string> forceInclude = null,
            bool useBaseline = true)
        {
            var prep = new OverridePreparation();

            var sourceCode = ReadSourceFile(sourceFilePath);
            if (string.IsNullOrEmpty(sourceCode))
            {
                prep.Error = $"Could not read source file: {sourceFilePath}";
                return prep;
            }

            var extraction = ExtractMethodReloadableMethods(sourceCode, preprocessorSymbols);
            // Each skip entry carries its own reason (return-type gate, nested type, …).
            foreach (var skipped in extraction.SkippedMethods)
                prep.Diagnostics.Add($"[MethodReload] {skipped} was skipped.");

            if (!extraction.HasMethods)
            {
                prep.Error = extraction.SkippedMethods.Count > 0
                    ? $"No reloadable [MethodReload] methods in {sourceFilePath}. Skipped: " +
                      $"{string.Join(", ", extraction.SkippedMethods)}."
                    : $"No [MethodReload] methods found in {sourceFilePath}";
                return prep;
            }

            // Skip methods whose declarations still match the captured baseline: their compiled
            // bodies are already what the source says, and the compiled body is strictly faster
            // than any override (the interpreter backend pays per call). No baseline captured
            // (returns null) = no filtering, the pre-baseline behavior.
            var unchanged = useBaseline
                ? MethodReloadBaseline.GetUnchangedMethods(sourceFilePath, sourceCode, preprocessorSymbols)
                : null;
            if (unchanged != null && unchanged.Count > 0)
            {
                foreach (var name in new List<string>(extraction.Methods.Keys))
                {
                    if (!unchanged.Contains(name)) continue;
                    if (forceInclude != null && forceInclude.Contains(name)) continue;
                    extraction.Methods.Remove(name);
                    extraction.MethodSignatures.Remove(name);
                    prep.UpToDateMethods.Add(name);
                }

                if (extraction.Methods.Count == 0)
                {
                    prep.TypeName = extraction.TypeName;
                    prep.MethodNames = new List<string>();
                    prep.Success = true;
                    return prep;
                }
            }

            // Build one compilation + semantic model for the transform, so Roslyn's metadata bind
            // is paid once per reload (shared with the string TransformMethodBodies overload).
            var model = SourceCodeTransformer.BuildSemanticModel(
                sourceCode, extraction.TypeName, out var classDecl, preprocessorSymbols, extraction.TypeArity);
            if (classDecl == null)
            {
                prep.Error = $"Could not find class '{extraction.TypeName}' in source.";
                return prep;
            }

            // The extraction gate reads return types as written; an alias such as
            // `using Items = IEnumerable<int>` resolves to its real type only here. The interpreter
            // has no async method builder, so an async override would never run there.
            var methods = new List<MethodDeclarationSyntax>();
            foreach (var part in SourceCodeTransformer.TypeParts(classDecl))
            {
                foreach (var member in part.Members)
                {
                    if (member is MethodDeclarationSyntax m)
                        methods.Add(m);
                }
            }
            foreach (var method in methods)
            {
                var name = method.Identifier.ValueText;
                if (!extraction.Methods.ContainsKey(name))
                    continue;
                string reason;
                if (IsExcludedIteratorReturn(model.GetTypeInfo(method.ReturnType).Type))
                    reason = ExcludedIteratorReason(method);
                else if (!enforcePublicAccess && method.Modifiers.Any(SyntaxKind.AsyncKeyword))
                    reason = "async methods cannot be reloaded through the interpreter";
                else
                    continue;
                extraction.Methods.Remove(name);
                extraction.MethodSignatures.Remove(name);
                var skipped = $"'{name}' ({reason})";
                extraction.SkippedMethods.Add(skipped);
                prep.Diagnostics.Add($"[MethodReload] {skipped} was skipped.");
            }
            if (extraction.Methods.Count == 0)
            {
                prep.Error = $"No reloadable [MethodReload] methods in {sourceFilePath}. Skipped: " +
                             $"{string.Join(", ", extraction.SkippedMethods)}.";
                return prep;
            }

            // Only the interpreter backend compiles with relaxed accessibility (see
            // RoslynCompilationService.AllowNonPublicMemberAccess) and reaches non-public members at
            // runtime, via reflection. The Assembly.Load backend keeps standard access checks — a
            // non-public access would only surface later as a raw CS0122 — so reject it up front
            // with an actionable message.
            if (enforcePublicAccess)
            {
                var validation = AccessibilityValidator.ValidatePublicAccess(
                    model, classDecl, extraction.Methods, extraction.TypeName);
                if (!validation.IsValid)
                {
                    prep.Error = validation.GetFormattedErrorMessage();
                    return prep;
                }
            }

            // enforcePublicAccess doubles as the backend discriminator (true == Assembly.Load, see
            // the callers): only the interpreter needs interpolation lowered to string.Format —
            // the compiled backend keeps interpolations native.
            prep.TransformedCode = SourceCodeTransformer.TransformMethodBodies(
                model, classDecl, extraction.Methods, extraction.TypeName, extraction.MethodSignatures,
                emitLineDirectives: pdb, originalFilePath: sourceFilePath,
                rewriteInterpolations: !enforcePublicAccess);

            prep.TypeName = extraction.TypeName;
            prep.MethodNames = new List<string>(extraction.Methods.Keys);
            prep.Success = true;
            return prep;
        }

        /// <summary>
        /// Compile a source file's [MethodReload] override(s) to raw assembly IL bytes without
        /// registering them locally — for pushing to a player that runs them through the
        /// interpreter. Editor-side only (needs Roslyn). <paramref name="useBaseline"/> false
        /// bypasses the <see cref="MethodReloadBaseline"/> filter — the caller can't vouch that the
        /// target player was built from the baselined sources.
        /// </summary>
        internal static PushCompileResult CompileOverrideForPush(string sourceFilePath, string[] preprocessorSymbols = null,
            ICollection<string> forceInclude = null, bool useBaseline = true)
        {
            var r = new PushCompileResult();
            try
            {
                // When source-line errors are enabled, #line directives map each body to the
                // original file so the embedded PDB's sequence points — used by the player-side
                // interpreter for runtime error messages — carry the user's real line numbers.
                // enforcePublicAccess: false — pushed overrides run through the on-device
                // interpreter, which reaches non-public members by reflection.
                var prep = PrepareOverride(sourceFilePath, pdb: MethodReloadCompiler.EmitSourceLineInfo,
                        enforcePublicAccess: false, preprocessorSymbols, forceInclude, useBaseline);
                if (!prep.Success)
                {
                    r.Error = prep.Error;
                    r.Diagnostics = prep.Diagnostics;
                    return r;
                }

                r.UpToDateMethods = prep.UpToDateMethods;
                if (prep.MethodNames.Count == 0)
                {
                    // Everything matches the baseline — a push would only replace compiled bodies
                    // with slower interpreted ones on the device.
                    r.Success = true;
                    r.TypeName = prep.TypeName;
                    r.Diagnostics = prep.Diagnostics;
                    return r;
                }

                var tempName = $"PushReload_{prep.TypeName}_{DateTime.Now:yyyyMMdd_HHmmss}";
                if (!MethodReloadCompiler.TryCompileOverrideBytes(prep.TransformedCode, tempName, out var il, out var compileDiagnostics, documentPath: sourceFilePath, preprocessorSymbols: preprocessorSymbols))
                {
                    r.Error = "Compilation failed";
                    r.Diagnostics = Concat(prep.Diagnostics, compileDiagnostics);
                    return r;
                }

                r.Success = true;
                r.TypeName = prep.TypeName;
                r.MethodNames = prep.MethodNames;
                r.IlBytes = il;
                r.Diagnostics = Concat(prep.Diagnostics, compileDiagnostics);
                return r;
            }
            catch (Exception ex)
            {
                r.Error = $"Push compile error: {ex.Message}";
                return r;
            }
        }

        /// <summary>
        /// Read source file content synchronously (for main thread).
        /// </summary>
        private static string ReadSourceFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    return null;
                }

                return File.ReadAllText(filePath);
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"Method reload could not read {filePath}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Extract [MethodReload] methods from source code.
        /// </summary>
        private static MethodReloadableExtractionResult ExtractMethodReloadableMethods(
            string sourceCode, string[] preprocessorSymbols = null)
        {
            var result = new MethodReloadableExtractionResult();

            try
            {
                var syntaxTree = CSharpSyntaxTree.ParseText(sourceCode,
                    RoslynCompilationService.ProjectParseOptions(preprocessorSymbols));
                var root = syntaxTree.GetRoot();

                ClassDeclarationSyntax classDeclaration = null;
                foreach (var node in root.DescendantNodes())
                {
                    if (node is ClassDeclarationSyntax candidate && HasTaggedMethod(candidate))
                    {
                        classDeclaration = candidate;
                        break;
                    }
                }

                if (classDeclaration == null)
                {
                    return result;
                }

                result.TypeName = classDeclaration.Identifier.ValueText;
                result.TypeArity = classDeclaration.Arity;
                // A partial type can carry tagged methods in any of its parts in this file.
                var parts = SourceCodeTransformer.TypeParts(classDeclaration);

                // The transform lifts bodies into ONE override class for the top-level type chosen
                // above. Tagged methods anywhere else in the file — in a NESTED type (which the
                // weaver still weaves: Cecil's GetTypes() is recursive) or in a sibling top-level
                // type — would otherwise be dropped without a word, leaving a woven prologue that
                // never finds an override. Surface each one loudly; when nothing else is
                // reloadable, these become the reload's error.
                foreach (var node in root.DescendantNodes())
                {
                    if (!(node is MethodDeclarationSyntax method) || !SourceCodeTransformer.HasMethodReloadAttribute(method))
                        continue;
                    TypeDeclarationSyntax owner = null;
                    var ownerNames = new List<string>();
                    foreach (var ancestor in method.Ancestors())
                    {
                        if (!(ancestor is TypeDeclarationSyntax type))
                            continue;
                        owner ??= type;
                        ownerNames.Add(type.Identifier.ValueText);
                    }
                    if (owner == null || (owner is ClassDeclarationSyntax ownerClass && parts.Contains(ownerClass)))
                        continue;
                    ownerNames.Reverse();
                    var ownerChain = string.Join(".", ownerNames);
                    result.SkippedMethods.Add(owner.Parent is TypeDeclarationSyntax
                        ? $"'{method.Identifier.ValueText}' (declared in nested type '{ownerChain}' — " +
                          "method reload only supports methods declared directly in a top-level class)"
                        : $"'{method.Identifier.ValueText}' (declared in '{ownerChain}' — only the first " +
                          $"type with [MethodReload] methods, '{result.TypeName}', is reloaded per file; split the file)");
                }

                var methodReloadableMethods = new List<MethodDeclarationSyntax>();
                foreach (var part in parts)
                {
                    foreach (var member in part.Members)
                    {
                        if (member is MethodDeclarationSyntax tagged && SourceCodeTransformer.HasMethodReloadAttribute(tagged))
                            methodReloadableMethods.Add(tagged);
                    }
                }

                foreach (var method in methodReloadableMethods)
                {
                    var methodName = method.Identifier.ValueText;

                    // Tagged methods must pass the same gate the weaver applies. The weaver never
                    // weaves a dispatch prologue into the others, so their override would register
                    // and then never run — reload would report success while silently no-opping.
                    if (!IsMethodLevelSupported(method, out var skipReason))
                    {
                        result.SkippedMethods.Add($"'{methodName}' ({skipReason})");
                        continue;
                    }
                    var methodBody = ExtractMethodBody(method);
                    var signature = ExtractMethodSignature(method);

                    if (methodBody != null)
                    {
                        result.Methods[methodName] = methodBody;
                        result.MethodSignatures[methodName] = signature;
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                PipelineLog.Error($"MethodReload: Error extracting [MethodReload] methods: {ex}");
                return result;
            }
        }

        private static bool HasTaggedMethod(ClassDeclarationSyntax classDeclaration)
        {
            foreach (var node in classDeclaration.DescendantNodes())
            {
                if (node is MethodDeclarationSyntax method && SourceCodeTransformer.HasMethodReloadAttribute(method))
                    return true;
            }
            return false;
        }

        private static List<string> Concat(List<string> first, List<string> second)
        {
            var combined = new List<string>(first.Count + second.Count);
            combined.AddRange(first);
            combined.AddRange(second);
            return combined;
        }

        /// <summary>
        /// Gate for explicitly-tagged [MethodReload] methods, mirroring the skips the weaver applies
        /// (MethodReloadInPlaceILPostProcessor.Process): it weaves every return type except
        /// IEnumerable, IEnumerable&lt;T&gt; and IEnumerator&lt;T&gt;, so extracting those would produce an
        /// override that never runs. Value returns go through the result dispatch, and so do
        /// coroutines (System.Collections.IEnumerator), whose override iterator is what
        /// StartCoroutine drives. Instance and static methods both weave (a static dispatches with
        /// a null instance). A byref result cannot pass through the boxed result dispatch.
        /// </summary>
        private static bool IsMethodLevelSupported(MethodDeclarationSyntax method, out string reason)
        {
            if (method.ReturnType is RefTypeSyntax)
            {
                reason = $"returns {method.ReturnType} — byref returns cannot be reloaded";
                return false;
            }
            var returnType = method.ReturnType.ToString();
            var name = returnType.Split('<')[0];
            name = name.Substring(name.LastIndexOf('.') + 1);
            if (name == "IEnumerable" || (name == "IEnumerator" && returnType.Contains("<")))
            {
                reason = ExcludedIteratorReason(method);
                return false;
            }

            reason = null;
            return true;
        }

        private static string ExcludedIteratorReason(MethodDeclarationSyntax method) =>
            $"returns {method.ReturnType} — coroutines must return System.Collections.IEnumerator";

        /// <summary>
        /// The resolved form of the <see cref="IsMethodLevelSupported"/> return-type check, which
        /// also sees through aliases.
        /// </summary>
        private static bool IsExcludedIteratorReturn(ITypeSymbol type)
        {
            switch (type?.OriginalDefinition.SpecialType)
            {
                case SpecialType.System_Collections_IEnumerable:
                case SpecialType.System_Collections_Generic_IEnumerable_T:
                case SpecialType.System_Collections_Generic_IEnumerator_T:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Extract method body content: the block without its braces, or the expression of an
        /// expression body. null when the method has neither (abstract, partial declaration).
        /// </summary>
        private static string ExtractMethodBody(MethodDeclarationSyntax method)
        {
            if (method.Body == null)
                return method.ExpressionBody?.Expression.ToString();

            var bodyText = method.Body.ToString().Trim();
            if (bodyText.StartsWith("{") && bodyText.EndsWith("}"))
            {
                bodyText = bodyText.Substring(1, bodyText.Length - 2).Trim();
            }
            return bodyText;
        }

        /// <summary>
        /// Extract method signature information.
        /// </summary>
        private static MethodSignatureInfo ExtractMethodSignature(MethodDeclarationSyntax method)
        {
            var signature = new MethodSignatureInfo
            {
                ReturnType = method.ReturnType.ToString()
            };

            foreach (var parameter in method.ParameterList.Parameters)
            {
                var paramInfo = new ParameterInfo
                {
                    Type = parameter.Type?.ToString() ?? "object",
                    Name = parameter.Identifier.ValueText,
                    HasDefaultValue = parameter.Default != null,
                    DefaultValue = parameter.Default?.Value?.ToString()
                };

                signature.Parameters.Add(paramInfo);
            }

            return signature;
        }

        /// <summary>
        /// Compile transformed code synchronously (for main thread).
        /// </summary>
        private static MethodReloadCompileResult CompileTransformedCode(
            OverridePreparation prep,
            string assemblyDir,
            bool emitPdb,
            string documentPath,
            bool useInterpreter)
        {
            try
            {
                var tempFileName = $"InPlace_{prep.TypeName}_{DateTime.Now:yyyyMMdd_HHmmss}";

                return MethodReloadCompiler.CompileSourceCodeOnMainThread(
                    prep.TransformedCode,
                    tempFileName,
                    assemblyDir,
                    emitPdb,
                    documentPath,
                    useInterpreter
                        ? new InterpreterOverrideSet
                        {
                            TypeName = prep.TypeName,
                            MethodNames = prep.MethodNames
                        }
                        : null);
            }
            catch (Exception ex)
            {
                return MethodReloadCompileResult.Failure(
                    "Compilation Error",
                    ex.Message,
                    0,
                    new List<string> { ex.ToString() });
            }
        }

        /// <summary>
        /// Result of extracting [MethodReload] methods from source code.
        /// </summary>
        private class MethodReloadableExtractionResult
        {
            /// <summary>
            /// Name of the class containing [MethodReload] methods.
            /// </summary>
            public string TypeName { get; set; }

            /// <summary>
            /// Type parameter count of that class, so a same-name generic type isn't mistaken for it.
            /// </summary>
            public int TypeArity { get; set; }

            /// <summary>
            /// Dictionary of method names to their extracted body code.
            /// </summary>
            public Dictionary<string, string> Methods { get; set; } = new Dictionary<string, string>();

            /// <summary>
            /// Dictionary of method names to their signature information.
            /// </summary>
            public Dictionary<string, MethodSignatureInfo> MethodSignatures { get; set; } = new Dictionary<string, MethodSignatureInfo>();

            /// <summary>
            /// Whether any [MethodReload] methods were found.
            /// </summary>
            public bool HasMethods => Methods.Count > 0;

            /// <summary>
            /// Explicitly-tagged methods that were rejected with the reason ("'Items' (returns
            /// IEnumerable&lt;int&gt; — coroutines must return System.Collections.IEnumerator)"), so
            /// the caller can report them instead of failing opaquely.
            /// </summary>
            public List<string> SkippedMethods { get; } = new List<string>();
        }
    }
#else
    /// <summary>
    /// Source-file method reload needs Roslyn, which ships only to the Editor and Mono desktop players.
    /// Players on other platforms (mobile, console, WebGL) still take pushed, pre-compiled overrides
    /// through the interpreter. <c>reload_file</c> answers <see cref="SourceReloadSupport"/>'s
    /// message before it gets here (a player has no source files to resolve anyway); these stubs
    /// only keep the assembly building.
    /// </summary>
    static class InPlaceReloadProcessor
    {
        const string NotSupportedMessage = SourceReloadSupport.NotSupportedMessage;

        /// <summary>Not supported on this build.</summary>
        /// <param name="sourceFilePath">Unused on this build.</param>
        /// <param name="assemblyDir">Unused on this build.</param>
        /// <param name="pdb">Unused on this build.</param>
        /// <param name="useInterpreter">Unused on this build.</param>
        /// <returns>A completed task carrying a "not supported" failure.</returns>
        public static Task<InPlaceReloadResult> ProcessSourceFileAsync(string sourceFilePath, string assemblyDir = null, bool pdb = false, bool useInterpreter = false)
            => Task.FromResult(ProcessSourceFileOnMainThread(sourceFilePath, assemblyDir, pdb, useInterpreter));

        /// <summary>Not supported on this build.</summary>
        /// <param name="sourceFilePath">Echoed into the result.</param>
        /// <param name="assemblyDir">Unused on this build.</param>
        /// <param name="pdb">Unused on this build.</param>
        /// <param name="useInterpreter">Unused on this build.</param>
        /// <returns>A "not supported" failure.</returns>
        public static InPlaceReloadResult ProcessSourceFileOnMainThread(string sourceFilePath, string assemblyDir = null, bool pdb = false, bool useInterpreter = false)
            => new InPlaceReloadResult
            {
                SourceFilePath = sourceFilePath,
                Success = false,
                ErrorMessage = NotSupportedMessage,
                CompilationDiagnostics = new List<string> { NotSupportedMessage },
            };
    }
#endif

    /// <summary>
    /// Whether this build can compile a source file for method reload. Roslyn — the bundled
    /// UnityPipeline.Microsoft.CodeAnalysis* plugins — ships only to the Editor and Mono desktop players
    /// (Runtime/Plugins/CodeAnalysis/*.dll.meta), and an IL2CPP player has no managed assemblies
    /// for it to compile against, so <c>reload_file</c> on any other player must answer with
    /// <see cref="NotSupportedMessage"/> up front: the source lookup and compile that follow would
    /// otherwise fail with a misleading "File Not Found" or a wall of missing-type errors.
    /// A readonly field rather than a const so the early return does not make the rest of the
    /// command unreachable code at compile time.
    /// </summary>
    static class SourceReloadSupport
    {
        public const string NotSupportedMessage =
            "Source-file method reload is only supported in the Editor and in Mono desktop players (Windows/Mac/Linux). " +
            "Push pre-compiled overrides from the Editor with " + CommandNames.ScriptMethodreloadReloadPlayer + " instead.";

        public static readonly bool Available =
#if UNITY_EDITOR || ((UNITY_STANDALONE || PIPELINE_HAS_ROSLYN) && !ENABLE_IL2CPP)
            true;
#else
            false;
#endif
    }

    /// <summary>
    /// Result of in-place method reload processing.
    /// </summary>
    class InPlaceReloadResult
    {
        /// <summary>
        /// Path to the source file that was processed.
        /// </summary>
        public string SourceFilePath { get; set; }

        /// <summary>
        /// Whether the processing was successful.
        /// </summary>
        public bool Success { get; set; }

        /// <summary>
        /// Name of the original type containing [MethodReload] methods.
        /// </summary>
        public string OriginalTypeName { get; set; }

        /// <summary>
        /// List of method names that were extracted and processed.
        /// </summary>
        public List<string> ExtractedMethods { get; set; } = new List<string>();

        /// <summary>
        /// Generated transformed code for method reload assembly.
        /// </summary>
        public string TransformedCode { get; set; }

        /// <summary>
        /// Name of the compiled assembly (if successful).
        /// </summary>
        public string AssemblyName { get; set; }

        /// <summary>
        /// List of registered method IDs (if successful).
        /// </summary>
        public List<string> RegisteredMethods { get; set; } = new List<string>();

        /// <summary>
        /// [MethodReload] method names skipped because they still match the compiled baseline —
        /// their compiled bodies keep running (no interpreter cost).
        /// </summary>
        internal List<string> UpToDateMethods { get; set; } = new List<string>();

        /// <summary>
        /// Method ids whose stale override was removed because the source matches the compiled
        /// baseline again (the edit was reverted).
        /// </summary>
        internal List<string> RevertedMethods { get; set; } = new List<string>();

        /// <summary>Every extracted method matched the baseline; nothing was compiled or registered.</summary>
        internal bool AllUpToDate => Success && ExtractedMethods.Count == 0 && UpToDateMethods.Count > 0;

        /// <summary>
        /// Error message if processing failed.
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// Compilation diagnostics (warnings, errors).
        /// </summary>
        public List<string> CompilationDiagnostics { get; set; } = new List<string>();

        /// <summary>
        /// Execution time in milliseconds.
        /// </summary>
        public long ExecutionTimeMs { get; set; }
    }

    /// <summary>
    /// Result of compiling an override for pushing to a player (no local registration).
    /// </summary>
    internal class PushCompileResult
    {
        public bool Success { get; set; }
        public string TypeName { get; set; }
        public List<string> MethodNames { get; set; } = new List<string>();
        public byte[] IlBytes { get; set; }
        public string Error { get; set; }
        public List<string> Diagnostics { get; set; } = new List<string>();

        /// <summary>[MethodReload] method names skipped because they still match the compiled baseline.</summary>
        public List<string> UpToDateMethods { get; set; } = new List<string>();

        /// <summary>Every extracted method matched the baseline; there is nothing to push.</summary>
        public bool AllUpToDate => Success && MethodNames.Count == 0 && UpToDateMethods.Count > 0;
    }
}