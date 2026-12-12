using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RedDotTreeGenerator.Generator;

[Generator]
public sealed class RedDotTreeGenerator : IIncrementalGenerator
{
    private const string RedDotTreeAttributeFullName = "GameLogic.RedDotTreeAttribute";
    private const string RedDotNodeAttributeFullName = "GameLogic.RedDotNodeAttribute";

    private static readonly DiagnosticDescriptor DuplicateNodeDiagnostic = new(
        id: "RDD001",
        title: "Duplicate RedDot node name",
        messageFormat: "Duplicate RedDot node name '{0}' under '{1}'",
        category: "RedDotTreeGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ReservedNameDiagnostic = new(
        id: "RDD002",
        title: "Reserved or invalid RedDot node name",
        messageFormat: "RedDot node name '{0}' conflicts with reserved member or enclosing type '{1}'",
        category: "RedDotTreeGenerator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor EmptyTreeDiagnostic = new(
        id: "RDD003",
        title: "Empty RedDot tree schema",
        messageFormat: "RedDot tree schema '{0}' does not declare any nodes",
        category: "RedDotTreeGenerator",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var trees = context.SyntaxProvider.ForAttributeWithMetadataName(
            fullyQualifiedMetadataName: RedDotTreeAttributeFullName,
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (ctx, _) => ExtractTreeModel(ctx))
            .Where(static model => model != null);

        context.RegisterSourceOutput(trees, static (spc, model) =>
        {
            if (model == null)
            {
                return;
            }

            foreach (var diagnostic in model.Diagnostics)
            {
                spc.ReportDiagnostic(diagnostic);
            }

            if (model.HasErrors)
            {
                return;
            }

            string source = GenerateSource(model);
            string hintName = $"{model.TargetClassName}_Gen.g.cs";
            spc.AddSource(hintName, source);
        });
    }

    private static TreeModel? ExtractTreeModel(GeneratorAttributeSyntaxContext context)
    {
        if (context.TargetNode is not ClassDeclarationSyntax rootClassSyntax ||
            context.TargetSymbol is not INamedTypeSymbol rootClassSymbol)
        {
            return null;
        }

        string targetNamespace = "GameLogic";
        string targetClassName = "RedDotPathDefine";

        var treeAttr = context.Attributes.FirstOrDefault();
        if (treeAttr != null)
        {
            foreach (var namedArg in treeAttr.NamedArguments)
            {
                if (namedArg.Key == "Namespace" && namedArg.Value.Value is string ns && !string.IsNullOrWhiteSpace(ns))
                {
                    targetNamespace = ns.Trim();
                }
                else if (namedArg.Key == "ClassName" && namedArg.Value.Value is string cn && !string.IsNullOrWhiteSpace(cn))
                {
                    targetClassName = cn.Trim();
                }
            }
        }

        var diagnostics = new List<Diagnostic>();
        var rootChildren = new List<NodeModel>();
        int nextId = 1;
        int maxDepth = 0;

        ParseContainerMembers(
            rootClassSyntax,
            context.SemanticModel,
            parentPath: string.Empty,
            parentName: targetClassName,
            depth: 1,
            ref nextId,
            ref maxDepth,
            rootChildren,
            diagnostics);

        if (rootChildren.Count == 0)
        {
            diagnostics.Add(Diagnostic.Create(EmptyTreeDiagnostic, rootClassSyntax.Identifier.GetLocation(), rootClassSymbol.Name));
        }

        bool hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new TreeModel(
            targetNamespace,
            targetClassName,
            rootClassSymbol.Name,
            rootChildren,
            nextId, // includes Root (0)
            maxDepth,
            diagnostics,
            hasErrors);
    }

    private static void ParseContainerMembers(
        ClassDeclarationSyntax containerSyntax,
        SemanticModel semanticModel,
        string parentPath,
        string parentName,
        int depth,
        ref int nextId,
        ref int maxDepth,
        List<NodeModel> output,
        List<Diagnostic> diagnostics)
    {
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var member in containerSyntax.Members)
        {
            if (member is ClassDeclarationSyntax nestedClass)
            {
                string rawName = nestedClass.Identifier.ValueText;
                if (!ValidateNodeName(rawName, parentName, parentPath, isContainer: true, nestedClass.Identifier.GetLocation(), seenNames, diagnostics))
                {
                    continue;
                }

                var classSymbol = semanticModel.GetDeclaredSymbol(nestedClass);
                ExtractNodeAttribute(classSymbol, out string description, out string typeExpr, out string strategyExpr);

                int id = nextId++;
                if (depth > maxDepth)
                {
                    maxDepth = depth;
                }

                string fullPath = string.IsNullOrEmpty(parentPath) ? rawName : $"{parentPath}/{rawName}";
                var children = new List<NodeModel>();
                ParseContainerMembers(
                    nestedClass,
                    semanticModel,
                    fullPath,
                    rawName,
                    depth + 1,
                    ref nextId,
                    ref maxDepth,
                    children,
                    diagnostics);

                output.Add(new NodeModel(
                    id,
                    rawName,
                    fullPath,
                    description,
                    typeExpr,
                    strategyExpr,
                    depth,
                    isClassNode: true,
                    children));
            }
            else if (member is FieldDeclarationSyntax fieldDecl)
            {
                foreach (var variable in fieldDecl.Declaration.Variables)
                {
                    string rawName = variable.Identifier.ValueText;
                    if (!ValidateNodeName(rawName, parentName, parentPath, isContainer: false, variable.Identifier.GetLocation(), seenNames, diagnostics))
                    {
                        continue;
                    }

                    var fieldSymbol = semanticModel.GetDeclaredSymbol(variable);
                    ExtractNodeAttribute(fieldSymbol, out string description, out string typeExpr, out string strategyExpr);

                    int id = nextId++;
                    if (depth > maxDepth)
                    {
                        maxDepth = depth;
                    }

                    string fullPath = string.IsNullOrEmpty(parentPath) ? rawName : $"{parentPath}/{rawName}";
                    output.Add(new NodeModel(
                        id,
                        rawName,
                        fullPath,
                        description,
                        typeExpr,
                        strategyExpr,
                        depth,
                        isClassNode: false,
                        new List<NodeModel>()));
                }
            }
        }
    }

    private static bool ValidateNodeName(
        string name,
        string parentName,
        string parentPath,
        bool isContainer,
        Location location,
        HashSet<string> seenNames,
        List<Diagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (name == "Id" || name == "Path" || name == parentName)
        {
            diagnostics.Add(Diagnostic.Create(ReservedNameDiagnostic, location, name, parentName));
            return false;
        }

        if (!seenNames.Add(name))
        {
            string scope = string.IsNullOrEmpty(parentPath) ? "Root" : parentPath;
            diagnostics.Add(Diagnostic.Create(DuplicateNodeDiagnostic, location, name, scope));
            return false;
        }

        return true;
    }

    private static void ExtractNodeAttribute(
        ISymbol? symbol,
        out string description,
        out string typeExpr,
        out string strategyExpr)
    {
        description = string.Empty;
        typeExpr = "RedDotType.Dot";
        strategyExpr = "RedDotAggregateStrategy.Or";

        if (symbol == null)
        {
            return;
        }

        var attr = symbol.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass != null &&
            a.AttributeClass.ToDisplayString() == RedDotNodeAttributeFullName);

        if (attr == null)
        {
            return;
        }

        if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string desc)
        {
            description = desc ?? string.Empty;
        }

        if (attr.ConstructorArguments.Length > 1)
        {
            typeExpr = FormatEnumValue(attr.ConstructorArguments[1], "RedDotType", "RedDotType.Dot");
        }

        if (attr.ConstructorArguments.Length > 2)
        {
            strategyExpr = FormatEnumValue(attr.ConstructorArguments[2], "RedDotAggregateStrategy", "RedDotAggregateStrategy.Or");
        }
    }

    private static string FormatEnumValue(TypedConstant constant, string enumName, string fallback)
    {
        if (constant.Type is INamedTypeSymbol enumType && constant.Value != null)
        {
            foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>())
            {
                if (member.HasConstantValue && Equals(member.ConstantValue, constant.Value))
                {
                    return $"{enumName}.{member.Name}";
                }
            }

            return $"({enumName}){constant.Value}";
        }

        return fallback;
    }

    private static string GenerateSource(TreeModel model)
    {
        var flatNodes = new List<FlatNodeDesc>(model.TotalNodeCount);
        var flatChildIds = new List<int>(model.TotalNodeCount);

        // Flatten tree in Id order (0 = Root, 1..N = DFS pre-order)
        // First collect all nodes into array indexed by Id
        var nodeById = new NodeModel?[model.TotalNodeCount];
        var parentIdById = new int[model.TotalNodeCount];
        parentIdById[0] = -1;

        void Collect(List<NodeModel> list, int parentId)
        {
            foreach (var n in list)
            {
                nodeById[n.Id] = n;
                parentIdById[n.Id] = parentId;
                if (n.Children.Count > 0)
                {
                    Collect(n.Children, n.Id);
                }
            }
        }

        Collect(model.RootNodes, 0);

        // Build Root (id = 0) child slice
        int rootChildStart = flatChildIds.Count;
        foreach (var r in model.RootNodes)
        {
            flatChildIds.Add(r.Id);
        }
        flatNodes.Add(new FlatNodeDesc(
            id: 0,
            parentId: -1,
            childStart: rootChildStart,
            childCount: model.RootNodes.Count,
            depth: 0,
            typeExpr: "RedDotType.Dot",
            strategyExpr: "RedDotAggregateStrategy.Or",
            name: "Root",
            path: "Root",
            description: "根节点"));

        for (int id = 1; id < model.TotalNodeCount; id++)
        {
            var n = nodeById[id]!;
            int childStart = flatChildIds.Count;
            for (int c = 0; c < n.Children.Count; c++)
            {
                flatChildIds.Add(n.Children[c].Id);
            }

            flatNodes.Add(new FlatNodeDesc(
                id: n.Id,
                parentId: parentIdById[id],
                childStart: childStart,
                childCount: n.Children.Count,
                depth: n.Depth,
                typeExpr: n.TypeExpr,
                strategyExpr: n.StrategyExpr,
                name: n.Name,
                path: n.Path,
                description: n.Description));
        }

        var sb = new StringBuilder(8192);
        sb.AppendLine("//------------------------------------------------------------------------------");
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//     This code was generated by RedDotTreeGenerator.");
        sb.AppendLine($"//     Source Schema: {model.SchemaClassName}");
        sb.AppendLine("//     Changes to this file will be lost when the code is regenerated.");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine("//------------------------------------------------------------------------------");
        sb.AppendLine();
        sb.AppendLine($"namespace {model.TargetNamespace}");
        sb.AppendLine("{");
        sb.AppendLine($"\tpublic static class {model.TargetClassName}");
        sb.AppendLine("\t{");
        sb.AppendLine($"\t\tpublic const int StaticNodeCount = {model.TotalNodeCount};");
        sb.AppendLine($"\t\tpublic const int MaxDepth = {model.MaxDepth};");

        foreach (var root in model.RootNodes)
        {
            AppendNodeConstants(sb, root, indentLevel: 2);
        }

        sb.AppendLine();
        sb.AppendLine("\t\tpublic static readonly RedDotStaticNodeDesc[] StaticNodes = new RedDotStaticNodeDesc[]");
        sb.AppendLine("\t\t{");
        foreach (var desc in flatNodes)
        {
            sb.Append("\t\t\tnew RedDotStaticNodeDesc(");
            sb.Append(desc.Id).Append(", ");
            sb.Append(desc.ParentId).Append(", ");
            sb.Append(desc.ChildStart).Append(", ");
            sb.Append(desc.ChildCount).Append(", ");
            sb.Append(desc.Depth).Append(", ");
            sb.Append(desc.TypeExpr).Append(", ");
            sb.Append(desc.StrategyExpr).Append(", ");
            sb.Append(EscapeStringLiteral(desc.Name)).Append(", ");
            sb.Append(EscapeStringLiteral(desc.Path)).Append(", ");
            sb.Append(EscapeStringLiteral(desc.Description));
            sb.AppendLine("),");
        }
        sb.AppendLine("\t\t};");

        sb.AppendLine();
        sb.Append("\t\tpublic static readonly int[] StaticChildIds = new int[] { ");
        for (int i = 0; i < flatChildIds.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            sb.Append(flatChildIds[i]);
        }
        sb.AppendLine(" };");

        sb.AppendLine();
        sb.AppendLine("\t\t/// <summary>");
        sb.AppendLine("\t\t/// 编译期静态路径查表（零字典内存开销）");
        sb.AppendLine("\t\t/// </summary>");
        sb.AppendLine("\t\tpublic static bool TryGetStaticId(string path, out int id)");
        sb.AppendLine("\t\t{");
        sb.AppendLine("\t\t\tswitch (path)");
        sb.AppendLine("\t\t\t{");
        foreach (var desc in flatNodes)
        {
            sb.AppendLine($"\t\t\t\tcase {EscapeStringLiteral(desc.Path)}: id = {desc.Id}; return true;");
        }
        sb.AppendLine("\t\t\t\tdefault: id = -1; return false;");
        sb.AppendLine("\t\t\t}");
        sb.AppendLine("\t\t}");

        sb.AppendLine();
        sb.AppendLine("\t\t/// <summary>");
        sb.AppendLine("\t\t/// 注册所有静态红点节点到 RedDotModule（扁平数组直建，零字符串拼接）");
        sb.AppendLine("\t\t/// </summary>");
        sb.AppendLine("\t\tpublic static void RegisterAll()");
        sb.AppendLine("\t\t{");
        sb.AppendLine("\t\t\tGameModule.RedDotModule.InitializeStaticTree(StaticNodes, StaticChildIds, MaxDepth);");
        sb.AppendLine("\t\t}");

        sb.AppendLine("\t}");

        if (model.TargetClassName == "RedDotPathDefine" && model.TargetNamespace == "GameLogic")
        {
            sb.AppendLine();
            sb.AppendLine("\tpublic sealed partial class RedDotModule");
            sb.AppendLine("\t{");
            sb.AppendLine("\t\tpartial void RegisterAllStaticNodes()");
            sb.AppendLine("\t\t{");
            sb.AppendLine("\t\t\tInitializeStaticTree(RedDotPathDefine.StaticNodes, RedDotPathDefine.StaticChildIds, RedDotPathDefine.MaxDepth);");
            sb.AppendLine("\t\t}");
            sb.AppendLine();
            sb.AppendLine("\t\tpartial void TryGetStaticIdByPath(string path, ref int id, ref bool found)");
            sb.AppendLine("\t\t{");
            sb.AppendLine("\t\t\tfound = RedDotPathDefine.TryGetStaticId(path, out id);");
            sb.AppendLine("\t\t}");
            sb.AppendLine("\t}");
        }

        sb.AppendLine("}");

        return sb.ToString();
    }

    private static void AppendNodeConstants(StringBuilder sb, NodeModel node, int indentLevel)
    {
        string indent = new string('\t', indentLevel);

        if (node.IsClassNode || node.Children.Count > 0)
        {
            sb.AppendLine();
            AppendXmlSummary(sb, indent, node.Description);
            sb.AppendLine($"{indent}public static class {node.Name}");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}\tpublic const int Id = {node.Id};");
            sb.AppendLine($"{indent}\tpublic const string Path = {EscapeStringLiteral(node.Path)};");

            foreach (var child in node.Children)
            {
                AppendNodeConstants(sb, child, indentLevel + 1);
            }

            sb.AppendLine($"{indent}}}");
        }
        else
        {
            sb.AppendLine();
            AppendXmlSummary(sb, indent, node.Description);
            sb.AppendLine($"{indent}public const int {node.Name} = {node.Id};");
            sb.AppendLine($"{indent}public const string {node.Name}Path = {EscapeStringLiteral(node.Path)};");
        }
    }

    private static void AppendXmlSummary(StringBuilder sb, string indent, string description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return;
        }

        string safe = description
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\r\n", " ")
            .Replace("\n", " ");

        sb.AppendLine($"{indent}/// <summary>");
        sb.AppendLine($"{indent}/// {safe}");
        sb.AppendLine($"{indent}/// </summary>");
    }

    private static string EscapeStringLiteral(string value)
    {
        return SymbolDisplay.FormatLiteral(value ?? string.Empty, quote: true);
    }

    private sealed class TreeModel
    {
        public string TargetNamespace { get; }
        public string TargetClassName { get; }
        public string SchemaClassName { get; }
        public List<NodeModel> RootNodes { get; }
        public int TotalNodeCount { get; }
        public int MaxDepth { get; }
        public List<Diagnostic> Diagnostics { get; }
        public bool HasErrors { get; }

        public TreeModel(
            string targetNamespace,
            string targetClassName,
            string schemaClassName,
            List<NodeModel> rootNodes,
            int totalNodeCount,
            int maxDepth,
            List<Diagnostic> diagnostics,
            bool hasErrors)
        {
            TargetNamespace = targetNamespace;
            TargetClassName = targetClassName;
            SchemaClassName = schemaClassName;
            RootNodes = rootNodes;
            TotalNodeCount = totalNodeCount;
            MaxDepth = maxDepth;
            Diagnostics = diagnostics;
            HasErrors = hasErrors;
        }
    }

    private sealed class NodeModel
    {
        public int Id { get; }
        public string Name { get; }
        public string Path { get; }
        public string Description { get; }
        public string TypeExpr { get; }
        public string StrategyExpr { get; }
        public int Depth { get; }
        public bool IsClassNode { get; }
        public List<NodeModel> Children { get; }

        public NodeModel(
            int id,
            string name,
            string path,
            string description,
            string typeExpr,
            string strategyExpr,
            int depth,
            bool isClassNode,
            List<NodeModel> children)
        {
            Id = id;
            Name = name;
            Path = path;
            Description = description;
            TypeExpr = typeExpr;
            StrategyExpr = strategyExpr;
            Depth = depth;
            IsClassNode = isClassNode;
            Children = children;
        }
    }

    private readonly struct FlatNodeDesc
    {
        public readonly int Id;
        public readonly int ParentId;
        public readonly int ChildStart;
        public readonly int ChildCount;
        public readonly int Depth;
        public readonly string TypeExpr;
        public readonly string StrategyExpr;
        public readonly string Name;
        public readonly string Path;
        public readonly string Description;

        public FlatNodeDesc(
            int id,
            int parentId,
            int childStart,
            int childCount,
            int depth,
            string typeExpr,
            string strategyExpr,
            string name,
            string path,
            string description)
        {
            Id = id;
            ParentId = parentId;
            ChildStart = childStart;
            ChildCount = childCount;
            Depth = depth;
            TypeExpr = typeExpr;
            StrategyExpr = strategyExpr;
            Name = name;
            Path = path;
            Description = description;
        }
    }
}
