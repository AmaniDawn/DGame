using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Item = System.ValueTuple<bool, string, string?>;

namespace DGameEntityGenerator.Generator;

/// <summary>
/// 为引用或定义 GameBattle.Entity 的程序集生成 XXX_EntitySystemRegistrar：
/// 包含该程序集的全部实体系统（标注 [Entity]）与实体工厂，并登记到 GameBattle.EntitySystemRegistry。
/// </summary>
[Generator]
public sealed class DGameEntityGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assembly = context.CompilationProvider.Select(static (compilation, _) =>
        {
            var entity = compilation.GetTypeByMetadataName(Definition.EntityMetadataName);
            var enabled = entity != null;
            var isEntityAssembly = entity != null &&
                                   SymbolEqualityComparer.Default.Equals(entity.ContainingAssembly, compilation.Assembly);
            var autoRegister = compilation.GetTypeByMetadataName(Definition.RuntimeInitializeAttributeMetadataName) != null;

            return (
                Enabled: enabled,
                IsEntityAssembly: isEntityAssembly,
                Name: compilation.AssemblyName ?? "Unknown",
                AutoRegister: autoRegister);
        });

        var items = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
                transform: static (ctx, _) => ctx.SemanticModel.GetDeclaredSymbol(ctx.Node) is INamedTypeSymbol symbol
                    ? GetItem(symbol, ctx.Node)
                    : null)
            .Where(static item => item != null)
            .Select(static (item, _) => item!.Value)
            .Collect()
            .WithComparer(ArrayComparer.Instance);

        context.RegisterSourceOutput(assembly.Combine(items), static (spc, source) =>
        {
            var (info, all) = source;

            if (info.Enabled && (all.Length > 0 || info.IsEntityAssembly))
            {
                spc.AddSource("EntitySystemRegistrar.g.cs", Generate(info.Name, info.AutoRegister, all));
            }
        });
    }

    private static Item? GetItem(INamedTypeSymbol symbol, SyntaxNode node)
    {
        if (symbol.IsAbstract ||
            symbol.IsGenericType ||
            !IsAccessible(symbol) ||
            !symbol.InstanceConstructors.Any(static constructor =>
                constructor.Parameters.Length == 0 &&
                constructor.DeclaredAccessibility == Accessibility.Public))
        {
            return null;
        }

        if (symbol.DeclaringSyntaxReferences.Length == 0)
        {
            return null;
        }

        var first = symbol.DeclaringSyntaxReferences[0];

        if (first.SyntaxTree != node.SyntaxTree || first.Span != node.Span)
        {
            return null;
        }

        if (symbol.ToDisplayString() == Definition.ComponentRootMetadataName)
        {
            return null;
        }

        var hasEntityAttribute = symbol.GetAttributes().Any(static attribute =>
            attribute.AttributeClass?.ToDisplayString() == Definition.EntityAttributeMetadataName);

        for (var baseType = symbol.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            switch (baseType.OriginalDefinition.ToDisplayString())
            {
                case Definition.EntityMetadataName:
                {
                    return new Item(false, FullName(symbol), null);
                }
                case Definition.AwakeSystemMetadataName:
                case Definition.UpdateSystemMetadataName:
                case Definition.LateUpdateSystemMetadataName:
                case Definition.FixedUpdateSystemMetadataName:
                case Definition.DestroySystemMetadataName:
                {
                    if (!hasEntityAttribute)
                    {
                        return null;
                    }

                    return new Item(true, FullName(symbol), FullName(baseType.TypeArguments[0]));
                }
            }
        }

        return null;
    }

    private static bool IsAccessible(INamedTypeSymbol symbol)
    {
        for (var type = symbol; type != null; type = type.ContainingType)
        {
            if (type.IsGenericType ||
                type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        return true;
    }

    private static string FullName(ITypeSymbol symbol)
    {
        return symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    private static long ComputeHash64(string text)
    {
        unchecked
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            var hash = offsetBasis;

            for (var i = 0; i < text.Length; i++)
            {
                hash ^= text[i];
                hash *= prime;
            }

            return (long)hash;
        }
    }

    private static string Generate(string assemblyName, bool autoRegister, ImmutableArray<Item> items)
    {
        var systems = items
            .Where(static item => item.Item1)
            .OrderBy(static item => item.Item2, StringComparer.Ordinal)
            .ToArray();
        var entities = items
            .Where(static item => !item.Item1)
            .OrderBy(static item => item.Item2, StringComparer.Ordinal)
            .ToArray();
        var className = assemblyName.Replace("-", "_").Replace(".", "_") + "_EntitySystemRegistrar";
        var assemblyId = ComputeHash64(assemblyName);

        var code = new StringBuilder();
        code.AppendLine("// <auto-generated>This code was generated by DGameEntityGenerator.</auto-generated>");
        code.AppendLine("#pragma warning disable CS1591");
        code.AppendLine();
        code.AppendLine($"namespace {Definition.TargetNamespace}");
        code.AppendLine("{");
        code.AppendLine($"    /// <summary>Auto-generated entity system registration class for {assemblyName}</summary>");
        code.AppendLine($"    public sealed class {className} : global::{Definition.TargetNamespace}.IEntitySystemRegistrar");
        code.AppendLine("    {");
        code.AppendLine($"        public long AssemblyId {{ get; }} = {assemblyId}L;");
        code.AppendLine();
        code.AppendLine("        private readonly global::System.RuntimeTypeHandle[] m_entityTypeHandles = new global::System.RuntimeTypeHandle[]");
        code.AppendLine("        {");

        foreach (var system in systems)
        {
            code.AppendLine($"            typeof({system.Item3}).TypeHandle,");
        }

        code.AppendLine("        };");
        code.AppendLine();
        code.AppendLine($"        private readonly global::{Definition.TargetNamespace}.IEntitySystem[] m_systems = new global::{Definition.TargetNamespace}.IEntitySystem[]");
        code.AppendLine("        {");

        foreach (var system in systems)
        {
            code.AppendLine($"            new {system.Item2}(),");
        }

        code.AppendLine("        };");
        code.AppendLine();
        code.AppendLine($"        private readonly global::{Definition.TargetNamespace}.EntityFactory[] m_factories = new global::{Definition.TargetNamespace}.EntityFactory[]");
        code.AppendLine("        {");

        foreach (var entity in entities)
        {
            code.AppendLine($"            global::{Definition.TargetNamespace}.EntityFactory.Of<{entity.Item2}>(),");
        }

        code.AppendLine("        };");
        code.AppendLine();
        code.AppendLine("        public global::System.RuntimeTypeHandle[] EntityTypeHandles() => m_entityTypeHandles;");
        code.AppendLine($"        public global::{Definition.TargetNamespace}.IEntitySystem[] Systems() => m_systems;");
        code.AppendLine($"        public global::{Definition.TargetNamespace}.EntityFactory[] Factories() => m_factories;");
        code.AppendLine();
        code.AppendLine("        /// <summary>Registers this assembly's entity systems. For no-engine or hotfix assemblies (e.g. GameBattle / HybridCLR), call Register() during initialization.</summary>");

        if (autoRegister)
        {
            code.AppendLine("        [global::UnityEngine.RuntimeInitializeOnLoadMethod(global::UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]");
        }

        code.AppendLine($"        public static void Register() => global::{Definition.TargetNamespace}.EntitySystemRegistry.Register(new {className}());");
        code.AppendLine();
        code.AppendLine("        /// <summary>Call it before unloading the assembly.</summary>");
        code.AppendLine($"        public static void Unregister() => global::{Definition.TargetNamespace}.EntitySystemRegistry.Unregister({assemblyId}L);");
        code.AppendLine("    }");
        code.AppendLine("}");

        return code.ToString();
    }

    private sealed class ArrayComparer : IEqualityComparer<ImmutableArray<Item>>
    {
        public static readonly ArrayComparer Instance = new();

        public bool Equals(ImmutableArray<Item> x, ImmutableArray<Item> y)
        {
            return x.SequenceEqual(y);
        }

        public int GetHashCode(ImmutableArray<Item> array)
        {
            return array.Length;
        }
    }
}
