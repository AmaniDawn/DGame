<!-- 上游来源：Docs/03-Networking/01-Protocol.md；客户端段落已按 DGame 工程适配。 -->

# 网络协议定义

网络协议是**客户端和服务器之间、服务器和服务器之间沟通的语言**。它约定了双方能发哪些消息、每条消息带哪些字段、哪条是请求、哪条是对它的回复。双方按同一份约定收发，才能读懂对方发来的数据。

比如一次登录：

```text
客户端 ──C2G_LoginRequest { Account }──▶ Gate          客户端请求登录
客户端 ◀──G2C_LoginResponse { PlayerId }── Gate         Gate 回复结果
                                         Gate ──G2M_EnterMap { PlayerId }──▶ Map   Gate 通知 Map，服务器之间的消息
```

在 Fantasy 里，这份约定写在 `.proto` 文件里（语法类似 Protobuf），再用[导出工具](protocol-export.md)生成客户端和服务器两边的 C# 代码。两边用的是同一份定义生成的代码，消息格式一定对得上。本文讲怎么写协议，导出和使用生成的代码见[协议导出工具](protocol-export.md)。

## 1. 两种协议：Outer 和 Inner

| | Outer（外网协议） | Inner（内网协议） |
|---|---|---|
| 谁和谁通信 | 客户端 ↔ 服务器 | 服务器 ↔ 服务器 |
| 写在哪 | `Outer/` 目录 | `Inner/` 目录 |
| 导出到 | 客户端和服务器 | 只有服务器 |
| 序列化 | ProtoBuf，按字段编号，加字段向后兼容，适合客户端（含 Unity / IL2CPP） | MemoryPack，按字段声明顺序，速度快。所有服务器进程必须用同一次导出的代码 |

序列化方式由协议所在的目录决定，不用也不能单独配置。所有协议放在一个协议根目录里，结构是固定的：

```text
NetworkProtocol/
├── Outer/              # 外网协议，必须存在。会递归搜索子目录，文件名不影响结果，可以按功能随意拆分
│   └── Gate.proto
├── Inner/              # 内网协议，必须存在（没有内网协议也要建这个空目录）
│   └── Map.proto
└── RoamingType.conf    # 漫游类型，必须存在，不用漫游时写 []
```

服务器端会把 Outer 和 Inner 生成到同一个 `namespace Fantasy` 下，所以同一目录里、以及 Outer 和 Inner 之间**都不能有同名的消息或枚举**，分在不同文件里也不行。

## 2. 消息

以 DGame 的房间协议为例。`option (NetworkProtocol)` 指定该文件的 Scene 归属；消息接口写在声明行的注释中，消息名和两侧大括号各占一行。

```protobuf
option (NetworkProtocol) = "Gate";

message C2G_CreateRoomRequest // IRequest,G2C_CreateRoomResponse
{
    int PlayerCount = 1;
}

message G2C_CreateRoomResponse // IResponse
{
    CSRoomInfo RoomInfo = 1;
    int PlayerCount = 2;
    repeated CSRoomPlayerInfo PlayerInfos = 3;
}
```

`ErrorCode` 由导出器生成。推送遵循“发送方2C_”命名，如 `G2C_RoomPlayerInfoChangedNotify`、`S2C_NotifyBattleLoading`；`X` 不是字面前缀。字段类型参照当前同类协议，已有字段号不要复用。

### 接口

| 目录 | 接口 | 参数 | 用途 |
|------|------|------|------|
| Outer | `IMessage` | 无 | 客户端 ↔ 服务器单向消息 |
| Outer | `IRequest` | 响应名 | 客户端发起的请求 |
| Outer | `IResponse` | 无 | 请求的回复 |
| Outer | `IRoamingMessage` | RoamingType 名 | 经 Gate 转发到漫游目标的单向消息，见 [漫游与传送](roaming.md) |
| Outer | `IRoamingRequest` | 响应名, RoamingType 名 | 经 Gate 转发的请求 |
| Outer | `IRoamingResponse` | 无 | 漫游请求的回复 |
| Inner | `IPeerMessage` | 无 | 服务器之间的单向消息 |
| Inner | `IPeerRequest` | 响应名 | 服务器之间的请求 |
| Inner | `IPeerResponse` | 无 | 服务器之间请求的回复 |
| Inner | `IPeerRoamingMessage` | RoamingType 名 | 服务器内部发给玩家 Terminus 的单向消息，见 [漫游与传送](roaming.md#7-服务器内部发给玩家) |
| Inner | `IPeerRoamingRequest` | 响应名, RoamingType 名 | 服务器内部发给玩家 Terminus 的请求 |
| Inner | `IPeerRoamingResponse` | 无 | 上面请求的回复 |

- 接口要写在对应的目录里。名字写错报 `Invalid interface type`；目录写错（比如在 `Outer/` 里写 `IPeerMessage`）导出时报 `Unsupported interface type`。
- 请求必须写响应名，否则报 `missing ResponseType`。响应名要写具体的消息名，不能写接口名。
- 漫游消息和漫游请求必须写 RoamingType，否则报 `missing RoamingType`。
- `IPeerMessage` 只写一个参数，写成 `// IPeerMessage,Xxx` 会被当成请求。
- **导出工具不检查响应名和 RoamingType 名是否存在**，写错要到编译时才发现。[ProtocolEditor](protocol-export.md#5-protocoleditor) 会提前标出这类错误。

**请求的发送方和处理方都要注册请求和响应。**比如 Gate 和 Map 之间的内网协议，文件归属要写 `"Gate,Map"`；Map 通过漫游推给客户端的消息，要写在 Map 能注册的 Outer 文件里。例外是 `IRoamingResponse`，它对所有 Scene 都注册，因为漫游路由不可用时 Gate 要替目标端回一个错误响应。

## 3. 字段

```protobuf
message C2G_FieldTypes // IMessage
{
	// 格式：[修饰] 类型 名称 = 编号;  编号范围 1 ~ 536870911，同一消息内编号和名字都不能重复。
	// 类型名原样写进 C#，只有 int32 / uint32 / int64 / uint64 会转成 int / uint / long / ulong，
	// 其余直接写 C# 类型名：string、bool、float、double、byte、int、long……
	// sint32、fixed64 这类 Protobuf 专有类型不转换，会原样生成导致编译失败。
	string Tag = 1;
	int32? Channel = 2;                  // 类型后加 ? 是可空类型
	PlayerInfo Info = 3;                 // 消息类型，默认 null，回收时先 Dispose 再置空
	repeated int32 Ids = 4;              // List<int>，自动创建；回收时 Clear，元素是消息时逐个 Dispose。最常用
	repeatedList string Names = 5;       // List<string>，默认 null：想把自己已有的 List 直接挂上去、自己管理时用
	repeatedArray float Scores = 6;      // float[]，默认 null
	bytes Data = 7;                      // byte[]，默认 null
	map<int32, PlayerInfo> Friends = 8;  // Dictionary，自动创建；回收时 Clear，值是消息时逐个 Dispose
	map<PlayerState, int64> States = 9;  // key 只能是整数、string、bool、byte，或首字母大写的类型名（枚举）
}
```

- **Outer 字段编号就是 ProtoBuf 的字段号**，上线后不要改已有字段的编号，加字段用新编号。Inner 按声明顺序序列化，没有编号的兼容性。
- 导出器自动添加 `ErrorCode`。Outer 响应首次导出时取第一个空闲编号，之后沿用 `Outer.Cache` 中的 `errorCode`。新增字段要避开这个编号。Inner 响应的 `ErrorCode` 固定在所有字段之前。
- Outer 协议不能引用 Inner 里定义的类型；Inner 消息可以嵌入 Outer 消息类型（导出工具会自动生成 `[MemoryPackAllowSerialize]` 并注册序列化格式化器），本仓库现有内网协议保持独立 DTO 结构即可。

## 4. 枚举

```protobuf
/// 枚举也可以写 /// 注释
enum PlayerState
{
	Offline = 0,
	Online,        // 省略值时取上一个 + 1，第一个从 0 开始；行尾逗号可有可无
	Busy = 10
}
```

至少要有一个值，值名和数值在同一枚举内都不能重复。枚举和消息一样分目录，Outer 和 Inner 之间不能重名。

## 5. 漫游类型：RoamingType.conf

漫游消息（`IRoamingMessage` / `IRoamingRequest`，以及 Inner 里的 `IPeerRoamingMessage` / `IPeerRoamingRequest`）要指明走哪一条漫游路由，路由类型在协议根目录的 `RoamingType.conf` 里定义。JSON 数组，允许注释和尾随逗号：

```jsonc
[
  // name 非空、不重复，.proto 里按这个名字引用；value 必须大于 10000，10000 及以下框架保留
  { "name": "MapRoamingType", "value": 10001 },
  { "name": "ChatRoamingType", "value": 10002 }
]
```

```protobuf
message C2M_Move // IRoamingMessage,MapRoamingType
{
	float X = 1;
	float Y = 2;
}
```

客户端不关心漫游：导出到客户端时，漫游接口会换成普通的 `IMessage` / `IRequest` / `IResponse`，客户端照常发送，由 Gate 转发。漫游的用法见 [漫游与传送](roaming.md)。

## 下一步

- [协议导出工具](protocol-export.md)：把协议导出成 C# 代码，以及怎么使用生成的代码。
