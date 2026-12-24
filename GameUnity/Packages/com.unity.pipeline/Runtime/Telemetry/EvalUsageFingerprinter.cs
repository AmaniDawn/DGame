using System.Collections.Generic;
using System.Text;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

#if UNITY_EDITOR || (UNITY_STANDALONE && (DEBUG || UNITY_INCLUDE_INSTRUMENTATION || ENABLE_PROFILER) && !ENABLE_IL2CPP)
using UnityPipeline.Microsoft.CodeAnalysis;
using UnityPipeline.Microsoft.CodeAnalysis.CSharp;
using UnityPipeline.Microsoft.CodeAnalysis.CSharp.Syntax;
#endif

namespace Unity.Pipeline.Telemetry
{
    /// <summary>
    /// Structural classification of an eval body. Matches the epic's usage buckets: the majority of
    /// eval calls are one-liners (a single method invoke / value read / flag set), which we tag as
    /// <see cref="SingleExpression"/>; anything with more than one statement (polling loops, bulk
    /// setup) is <see cref="Statements"/>.
    /// </summary>
    static class EvalClassification
    {
        public const string SingleExpression = "single-expression";
        public const string Statements = "statements";
    }

    /// <summary>
    /// Result of analysing one eval body: its structural <see cref="Classification"/> and the ranked
    /// API <see cref="Fingerprints"/> (top-level member-access paths) extracted from the syntax tree.
    /// </summary>
    struct EvalUsageAnalysis
    {
        public string Classification;
        public IReadOnlyList<string> Fingerprints;
    }

    /// <summary>
    /// Fingerprints an eval body as the member-access paths it uses; literals and other source text are never
    /// recorded. Safe off the main thread.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class EvalUsageFingerprinter
    {
        /// <summary>
        /// Upper bound on fingerprints kept per record, so a pathological body can't bloat the log.
        /// Truncation keeps the FIRST N access sites in tree (source) order, not the most frequent —
        /// acceptable because bodies with more than 32 access sites are rare outliers.
        /// </summary>
        public const int MaxFingerprints = 32;

        /// <summary>
        /// Neutral stand-in for any expression not on the rendering whitelist (literals, interpolated
        /// strings, arithmetic, lambdas, …). Guarantees no raw source text leaks into a fingerprint.
        /// </summary>
        public const string Placeholder = "<expr>";

#if UNITY_EDITOR || (UNITY_STANDALONE && (DEBUG || UNITY_INCLUDE_INSTRUMENTATION || ENABLE_PROFILER) && !ENABLE_IL2CPP)

        private static readonly CSharpParseOptions m_ScriptOptions =
            new CSharpParseOptions(kind: SourceCodeKind.Script);

        /// <summary>
        /// Analyse an eval body: classify it and extract its API fingerprints. Never throws — a body
        /// that fails to parse yields an empty fingerprint list and a best-effort classification.
        /// </summary>
        public static EvalUsageAnalysis Analyze(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return new EvalUsageAnalysis { Classification = EvalClassification.Statements, Fingerprints = new List<string>() };

            CompilationUnitSyntax root;
            try
            {
                root = CSharpSyntaxTree.ParseText(code, m_ScriptOptions).GetCompilationUnitRoot();
            }
            catch
            {
                return new EvalUsageAnalysis { Classification = EvalClassification.Statements, Fingerprints = new List<string>() };
            }

            return new EvalUsageAnalysis
            {
                Classification = Classify(root),
                Fingerprints = ExtractFingerprints(root)
            };
        }

        /// <summary>Convenience overload used by tests: fingerprints only.</summary>
        public static IReadOnlyList<string> ExtractFingerprints(string code) => Analyze(code).Fingerprints;

        /// <summary>Convenience overload used by tests: classification only.</summary>
        public static string Classify(string code) => Analyze(code).Classification;

        /// <summary>
        /// One-liner iff the body is exactly one statement that is an expression or a value-returning
        /// return. A lone loop/if/block (e.g. a polling loop) is a statement body, not a one-liner.
        /// </summary>
        private static string Classify(CompilationUnitSyntax root)
        {
            var statements = new List<StatementSyntax>();
            foreach (var member in root.Members)
            {
                if (member is GlobalStatementSyntax globalStatement)
                    statements.Add(globalStatement.Statement);
            }

            if (statements.Count == 1)
            {
                var only = statements[0];
                if (only is ExpressionStatementSyntax ||
                    (only is ReturnStatementSyntax ret && ret.Expression != null))
                {
                    return EvalClassification.SingleExpression;
                }
            }

            return EvalClassification.Statements;
        }

        private static IReadOnlyList<string> ExtractFingerprints(CompilationUnitSyntax root)
        {
            var walker = new FingerprintWalker();
            walker.Visit(root);
            // GetRange keeps the first MaxFingerprints access sites in tree (source) order — see the
            // MaxFingerprints doc for why that truncation policy is acceptable.
            return walker.Fingerprints.Count > MaxFingerprints
                ? walker.Fingerprints.GetRange(0, MaxFingerprints)
                : walker.Fingerprints;
        }

        /// <summary>
        /// Walks the syntax tree collecting one fingerprint per top-level access site: an invocation's
        /// callee (<c>A.B.C(...)</c> → <c>A.B.C</c>) or a member-access chain that is not itself the
        /// head of an enclosing call/access (<c>A.Instance.State</c>). Nested access sites inside call
        /// arguments are still collected (they are their own sites); the callee chain is not re-counted.
        /// A depth counter abandons subtrees nested past <see cref="MaxDepth"/> so a pathological body
        /// (machine-generated nesting) can't blow the stack — fingerprinting is best-effort.
        /// </summary>
        private sealed class FingerprintWalker : CSharpSyntaxWalker
        {
            /// <summary>Maximum syntax depth walked; deeper subtrees are abandoned.</summary>
            private const int MaxDepth = 64;

            public readonly List<string> Fingerprints = new List<string>();
            private int m_Depth;

            public override void Visit(SyntaxNode node)
            {
                if (m_Depth >= MaxDepth)
                    return; // Abandon this subtree — best-effort telemetry, never a liability.

                m_Depth++;
                try
                {
                    base.Visit(node);
                }
                finally
                {
                    m_Depth--;
                }
            }

            public override void VisitInvocationExpression(InvocationExpressionSyntax node)
            {
                AddChainHeadFingerprint(node, node.Expression, () => RenderPath(node.Expression));

                // Deliberately do NOT recurse into the callee chain (already captured above), but do
                // walk the arguments so nested calls/reads passed as arguments are captured too.
                VisitArgumentsIfPresent(node.ArgumentList);
            }

            public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
            {
                if (IsChainHead(node))
                    Add(RenderPath(node));

                // Continue into the expression side so nested access sites are still discovered;
                // inner chain members are guarded by IsChainHead and won't be double-counted.
                base.VisitMemberAccessExpression(node);
            }

            public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
            {
                // Fingerprint bare element access like its conditional form (cache?[key]) so the two rank together.
                AddChainHeadFingerprint(node, node.Expression, () => RenderPath(node));

                // Walk the bracket arguments so nested reads/calls inside the indexer are captured.
                VisitArgumentsIfPresent(node.ArgumentList);
            }

            public override void VisitConditionalAccessExpression(ConditionalAccessExpressionSyntax node)
            {
                // The whole ?. chain is ONE fingerprint (RenderPath normalizes '?.' to '.'):
                // descending into its parts would record the receiver and the bound members as
                // separate (and misleading) entries.
                if (IsChainHead(node))
                    Add(RenderPath(node));

                // Walk only the head access's own argument lists, matching the unconditional forms' blind spot.
                if (node.WhenNotNull != null)
                {
                    foreach (var argumentList in node.WhenNotNull
                                 .DescendantNodes(n => !(n is ArgumentListSyntax) && !(n is BracketedArgumentListSyntax)))
                    {
                        if (argumentList is ArgumentListSyntax || argumentList is BracketedArgumentListSyntax)
                            Visit(argumentList);
                    }
                }
            }

            // Shared shape between VisitInvocationExpression and VisitElementAccessExpression: add
            // the rendered path only for a chain head whose receiver is renderable, computing the
            // path lazily so non-chain-head nodes (the overwhelming majority visited) skip RenderPath
            // entirely instead of just discarding its result.
            private void AddChainHeadFingerprint(SyntaxNode node, ExpressionSyntax receiver, System.Func<string> render)
            {
                if (IsChainHead(node) && IsMemberOrName(receiver))
                    Add(render());
            }

            private void VisitArgumentsIfPresent(BaseArgumentListSyntax argumentList)
            {
                if (argumentList != null)
                    Visit(argumentList);
            }

            private void Add(string path)
            {
                // A path that is nothing but the neutral placeholder carries no API information —
                // drop the fingerprint rather than pollute the ranking with "<expr>" noise.
                if (string.IsNullOrEmpty(path) || path == Placeholder)
                    return;
                Fingerprints.Add(path);
            }

            // A node is the head of its access/call chain when its parent is not another link of the
            // same chain (member access, invocation, or element access).
            private static bool IsChainHead(SyntaxNode node)
            {
                var parent = node.Parent;
                // See through parentheses: in (a?.b).c the conditional is part of the enclosing
                // chain, not a head of its own.
                while (parent is ParenthesizedExpressionSyntax paren)
                    parent = paren.Parent;
                return !(parent is MemberAccessExpressionSyntax)
                    && !(parent is InvocationExpressionSyntax)
                    && !(parent is ElementAccessExpressionSyntax);
            }

            // A call or parenthesized receiver is accepted: RenderPath renders both, and rejecting one drops the site.
            private static bool IsMemberOrName(ExpressionSyntax expr) =>
                expr is MemberAccessExpressionSyntax || expr is IdentifierNameSyntax || expr is GenericNameSyntax
                || expr is InvocationExpressionSyntax || expr is ParenthesizedExpressionSyntax;
        }

        /// <summary>
        /// Render an expression to its fingerprint path: dotted identifiers, with generic method type
        /// arguments normalised to arity placeholders (<c>&lt;T&gt;</c>, <c>&lt;T1, T2&gt;</c>) so
        /// <c>FindFirstObjectByType&lt;Foo&gt;</c> and <c>&lt;Bar&gt;</c> rank as one API.
        ///
        /// STRICT WHITELIST (the privacy contract of the class doc): only the expression forms listed
        /// below render source text, and each renders identifiers/type/member names exclusively.
        /// Everything else — literals, interpolated strings, arithmetic, lambdas, conditionals, … —
        /// falls through to the neutral <see cref="Placeholder"/> so no raw source can ever leak into
        /// a fingerprint. Casts unwrap to the inner expression; object creations render as
        /// <c>new TypeName</c>. Rendering recursion is bounded by <paramref name="depth"/> as a second
        /// layer of defence against pathological nesting (chains hang below their head, so they are
        /// not covered by the walker's descent guard).
        /// </summary>
        private static string RenderPath(ExpressionSyntax expr) => RenderPath(expr, 0);

        private const int MaxRenderDepth = 64;

        private static string RenderPath(ExpressionSyntax expr, int depth)
        {
            if (depth >= MaxRenderDepth)
                return Placeholder;
            depth++;

            switch (expr)
            {
                case IdentifierNameSyntax id:
                    return id.Identifier.Text;
                case GenericNameSyntax gn:
                    return gn.Identifier.Text + RenderArity(gn.TypeArgumentList.Arguments.Count);
                case QualifiedNameSyntax qn: // Namespace-qualified type in type position, e.g. new UnityEngine.GameObject
                    return RenderPath(qn.Left, depth) + "." + RenderSimpleName(qn.Right);
                case AliasQualifiedNameSyntax aq: // global::UnityEngine → keep the name, drop the alias
                    return RenderSimpleName(aq.Name);
                case MemberAccessExpressionSyntax ma:
                    return RenderPath(ma.Expression, depth) + "." + RenderSimpleName(ma.Name);
                case InvocationExpressionSyntax inv:
                    return RenderPath(inv.Expression, depth) + "()";
                case ElementAccessExpressionSyntax ea:
                    return RenderPath(ea.Expression, depth) + "[]";
                case ParenthesizedExpressionSyntax pe:
                    return RenderPath(pe.Expression, depth);
                case CastExpressionSyntax ce: // ((Foo)o).Bar → o.Bar: unwrap to the casted expression
                    return RenderPath(ce.Expression, depth);
                case ObjectCreationExpressionSyntax oc: // new GameObject("x").AddComponent<T> → new GameObject.AddComponent<T>
                    return "new " + RenderPath(oc.Type, depth);
                case PredefinedTypeSyntax pt:
                    return pt.Keyword.Text;
                case ThisExpressionSyntax _:
                    return "this";
                case BaseExpressionSyntax _:
                    return "base";
                case ConditionalAccessExpressionSyntax cond:
                    // a?.B.C renders as a.B.C, and a?.B() as a.B, so each ranks with its unconditional form.
                    var conditionalTail = cond.WhenNotNull is InvocationExpressionSyntax topCall
                        ? topCall.Expression
                        : cond.WhenNotNull;
                    var tailRendered = RenderPath(conditionalTail, depth);
                    // An element-binding tail (cache?[key] -> "[]") concatenates WITHOUT a dot so
                    // the fingerprint matches the unconditional cache[key] form ("cache[]").
                    return tailRendered.Length > 0 && tailRendered[0] == '['
                        ? RenderPath(cond.Expression, depth) + tailRendered
                        : RenderPath(cond.Expression, depth) + "." + tailRendered;
                case MemberBindingExpressionSyntax mb:
                    return RenderSimpleName(mb.Name);
                case ElementBindingExpressionSyntax _: // the ?[...] binding of a conditional chain
                    return "[]";
                default:
                    // NOT a raw ToString(): anything off the whitelist (string/char/numeric literals,
                    // interpolated strings, lambdas, arithmetic, …) is reduced to the neutral
                    // placeholder so source text can never leak into a fingerprint.
                    return Placeholder;
            }
        }

        private static string RenderSimpleName(SimpleNameSyntax name)
        {
            if (name is GenericNameSyntax gn)
                return gn.Identifier.Text + RenderArity(gn.TypeArgumentList.Arguments.Count);
            return name.Identifier.Text;
        }

        private static string RenderArity(int count)
        {
            if (count <= 0)
                return string.Empty;
            if (count == 1)
                return "<T>";

            var sb = new StringBuilder("<");
            for (var i = 1; i <= count; i++)
            {
                if (i > 1)
                    sb.Append(", ");
                sb.Append("T").Append(i);
            }
            sb.Append(">");
            return sb.ToString();
        }

#else
        /// <summary>Runtime compilation (and therefore eval) is unavailable on this platform.</summary>
        public static EvalUsageAnalysis Analyze(string code) =>
            new EvalUsageAnalysis { Classification = EvalClassification.Statements, Fingerprints = new List<string>() };

        public static IReadOnlyList<string> ExtractFingerprints(string code) => new List<string>();

        public static string Classify(string code) => EvalClassification.Statements;
#endif
    }
}
