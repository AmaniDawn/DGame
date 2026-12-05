---
name: fantasy-unity
description: DGame Unity 客户端的 Fantasy-Next 接入、KCP 登录和重连、GameClient 收发与推送订阅、RPC 响应回收、热更程序集注册及收包排查。
---

# DGame Unity 客户端

UI 通过网络模块 `XxxNetMgr` 发起请求，从数据模块 `XxxDataMgr` 读取状态。`XxxNetMgr` 通过 `GameClient.Instance` 收发协议，把需要保留的数据写入 `XxxDataMgr`。独立 .NET 工具的 `Session` 示例见[独立客户端](../fantasy/references/startup-dotnet-client.md)。

## 启动与连接

- 框架源码在 `GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity`，已接入，无需安装 OpenUPM 包。当前没有接入 Fantasy 的可选 Unity 实体包。
- `GameProto` 和 `GameLogic` 的 `csc.rsp` 各含 `-define:FANTASY`。热更 DLL 加载后，`GameClient.InitAsync` 按生成器命名规则逐个查找并执行热更程序集中的 `*_AssemblyInitializer`，跳过 Fantasy 框架自身及无初始化器的程序集，最后启动客户端。Editor 列表为空时按 `UpdateSettings.HotUpdateAssemblies` 从当前域查找。新增需要注册的热更程序集只需纳入热更配置并启用生成器；本工程不依赖 `FantasySettings.asset`，无需再维护注册名称列表。
- `GameStart` 在显示登录界面前调用 `DataCenterSys.Instance.Active()`，各网络模块在自己的 `OnInit` 中订阅推送。
- 连接、断开和重连由 `GameClient` 在 Unity 主线程处理。登录先用 `ConnectAsync(address, port)` 连 Authentication，认证成功后再用选服地址、端口连 Gate；两者都是 KCP。业务不用自行创建 Session 或重挂心跳。WebGL 需要 WebSocket；当前 KCP 配置不会自动切换。

## 业务示例：创建房间、订阅变化、保留快照

示例中，房间推送和建房成功回包都由 `RoomRosterNetMgr` 接收，交给 `RoomRosterDataMgr` 保存房间 ID 和成员 ID。接入已有玩法时复用对应模块，避免重复订阅。

```csharp
using System.Collections.Generic;
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    public sealed class RoomRosterNetMgr : DataCenterModule<RoomRosterNetMgr>
    {
        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(
                notice => RoomRosterDataMgr.Instance.SaveSnapshot(notice.RoomInfo, notice.PlayerInfos));
        }

        public async FTask<bool> CreateRoomAsync(int capacity)
        {
            var request = C2G_CreateRoomRequest.Create();
            request.PlayerCount = capacity;
            using var response = await GameClient.Instance.Call(request);
            if (response is not G2C_CreateRoomResponse room || room.ErrorCode != 0)
                return false;

            RoomRosterDataMgr.Instance.SaveSnapshot(room.RoomInfo, room.PlayerInfos);
            return true;
        }
    }

    public sealed class RoomRosterDataMgr : DataCenterModule<RoomRosterDataMgr>
    {
        private readonly List<ulong> m_memberIds = new List<ulong>();
        public IReadOnlyList<ulong> MemberIds => m_memberIds;
        public int RoomId { get; private set; }

        public void SaveSnapshot(CSRoomInfo room, List<CSRoomPlayerInfo> players)
        {
            RoomId = room?.RoomId ?? 0;
            m_memberIds.Clear();
            if (room == null || players == null) return;
            foreach (var player in players)
                if (player != null) m_memberIds.Add(player.RoleId);
        }
    }
}
```

- **RPC**：`Call` 可能返回 null；类型匹配先排除空或非预期响应，再读错误码。`using` 覆盖成功和提前返回。示例复制房间 ID 和每个玩家 ID，不保存会随响应归池的列表或嵌套对象。
- **推送**：首次连接前注册一次；切服和重连不重复注册。推送在主线程回调，回调结束后分发器按 `AutoReturn` 回收。已知消息既无业务订阅也无原生 Handler 时会断线；暂不实现的战斗推送可显式注册空回调。
- **单向发送**：用协议的 `Create()` 建立并填写消息，再调用 `GameClient.Instance.Send(message)`；例如 `C2S_SyncFrameDataReq` 是单向消息，虽以 `Req` 命名也不用 `Call`。

## 验证

1. 确认 Outer 代码导出到 `GameProto`，两端使用同一批协议，程序集已初始化，推送在首次连接前已注册。
2. 在本工程编译，按改动运行 `DGame.Fantasy.PlayModeTests`；回环验证不能代替实际 KCP 服务端登录或 HybridCLR 真机验证。
3. 推送与原生 Handler 的收包日志应只触发一次；测试 RPC 时同时核对响应释放后快照仍然有效。
