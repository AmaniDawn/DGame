using System;

namespace GameLogic
{
    /// <summary>
    /// 标记红点树声明式 Schema 类，由 RedDotTreeGenerator 在编译期自动生成 RedDotPathDefine 及静态拓扑表。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class RedDotTreeAttribute : Attribute
    {
        public string Namespace { get; set; } = "GameLogic";
        public string ClassName { get; set; } = "RedDotPathDefine";
    }

    /// <summary>
    /// 标记红点树节点的元数据（描述、显示类型、聚合策略）。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Field, Inherited = false)]
    public sealed class RedDotNodeAttribute : Attribute
    {
        public string Description { get; }
        public RedDotType Type { get; }
        public RedDotAggregateStrategy Strategy { get; }

        public RedDotNodeAttribute(
            string description = "",
            RedDotType type = RedDotType.Dot,
            RedDotAggregateStrategy strategy = RedDotAggregateStrategy.Or)
        {
            Description = description;
            Type = type;
            Strategy = strategy;
        }
    }

    /// <summary>
    /// 编译期生成的静态红点节点只读拓扑描述符。
    /// </summary>
    public readonly struct RedDotStaticNodeDesc
    {
        public readonly int Id;
        public readonly int ParentId;
        public readonly int ChildStart;
        public readonly int ChildCount;
        public readonly int Depth;
        public readonly RedDotType Type;
        public readonly RedDotAggregateStrategy Strategy;
        public readonly string Name;
        public readonly string Path;
        public readonly string Description;

        public RedDotStaticNodeDesc(
            int id,
            int parentId,
            int childStart,
            int childCount,
            int depth,
            RedDotType type,
            RedDotAggregateStrategy strategy,
            string name,
            string path,
            string description)
        {
            Id = id;
            ParentId = parentId;
            ChildStart = childStart;
            ChildCount = childCount;
            Depth = depth;
            Type = type;
            Strategy = strategy;
            Name = name;
            Path = path;
            Description = description;
        }
    }
}
