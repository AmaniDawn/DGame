// =============================================================================
// 红点树声明式真源（单一真相源）
// 直接在此声明/调整红点树层级、类型与聚合策略，
// 保存后由 RedDotTreeGenerator 自动生成 RedDotPathDefine 及静态拓扑表。
// =============================================================================

namespace GameLogic
{
    [RedDotTree(Namespace = "GameLogic", ClassName = "RedDotPathDefine")]
    internal static class RedDotTreeSchema
    {
        [RedDotNode("主界面", RedDotType.Dot, RedDotAggregateStrategy.Or)]
        public static class Main
        {
            [RedDotNode("邮件系统", RedDotType.Dot, RedDotAggregateStrategy.Or)]
            public static class Mail
            {
                [RedDotNode("系统邮件", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public const int System = 0;

                [RedDotNode("玩家邮件", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public const int Player = 0;

                [RedDotNode("公会邮件", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public const int Guild = 0;
            }

            [RedDotNode("背包系统", RedDotType.Dot, RedDotAggregateStrategy.Or)]
            public static class Bag
            {
                [RedDotNode("装备", RedDotType.New, RedDotAggregateStrategy.Or)]
                public const int Equipment = 0;

                [RedDotNode("道具", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int Item = 0;

                [RedDotNode("材料", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public const int Material = 0;
            }

            [RedDotNode("任务系统", RedDotType.Dot, RedDotAggregateStrategy.Or)]
            public static class Quest
            {
                [RedDotNode("主线任务", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public const int Main = 0;

                [RedDotNode("日常任务", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int Daily = 0;

                [RedDotNode("周常任务", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int Weekly = 0;
            }

            [RedDotNode("活动系统", RedDotType.Dot, RedDotAggregateStrategy.Or)]
            public static class Activity
            {
                [RedDotNode("七日活动", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public static class SevenDay
                {
                    [RedDotNode("七日活动任务", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                    public const int Task = 0;

                    [RedDotNode("七日活动奖励", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                    public const int Reward = 0;
                }

                [RedDotNode("签到活动", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public static class SignIn
                {
                    [RedDotNode("每日签到", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                    public const int Daily = 0;

                    [RedDotNode("累计签到", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                    public const int Cumulative = 0;
                }
            }
        }

        [RedDotNode("社交系统", RedDotType.Dot, RedDotAggregateStrategy.Or)]
        public static class Social
        {
            [RedDotNode("好友", RedDotType.Dot, RedDotAggregateStrategy.Or)]
            public static class Friends
            {
                [RedDotNode("好友申请", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int Request = 0;

                [RedDotNode("推荐好友", RedDotType.Dot, RedDotAggregateStrategy.Or)]
                public const int Recommend = 0;
            }

            [RedDotNode("聊天", RedDotType.Dot, RedDotAggregateStrategy.Or)]
            public static class Chat
            {
                [RedDotNode("世界频道", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int World = 0;

                [RedDotNode("公会频道", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int Guild = 0;

                [RedDotNode("私聊", RedDotType.Number, RedDotAggregateStrategy.Or)]
                public const int Private = 0;
            }
        }
    }
}
