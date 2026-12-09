using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using DGame;
using Fantasy;
using Fantasy.Assembly;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 网络客户端状态。
    /// </summary>
    public enum GameClientStatus
    {
        /// <summary>
        /// 初始化
        /// </summary>
        StatusInit,

        /// <summary>
        /// 连接成功服务器
        /// </summary>
        StatusConnected,

        /// <summary>
        /// 重新连接
        /// </summary>
        StatusReconnect,

        /// <summary>
        /// 断开连接
        /// </summary>
        StatusClose,

        /// <summary>
        /// 登录中
        /// </summary>
        StatusLogin,

        /// <summary>
        /// 注册
        /// </summary>
        StatusRegister,

        /// <summary>
        /// AccountLogin成功，进入服务器了
        /// </summary>
        StatusEnter,
    }

    public sealed class GameClient : Singleton<GameClient>, IUpdate
    {
        private const NetworkProtocolType ProtocolType = NetworkProtocolType.KCP;

        /// <summary>
        /// 心跳间隔 3秒（小于服务器检测间隔 5 秒）
        /// </summary>
        private const int HeartBeatInterval = 3000;

        /// <summary>
        /// 心跳超时 3秒，实际超时 = 3000 + 3000 = 6000ms（6 秒），小于服务器的 8 秒
        /// </summary>
        private const int HeartBeatTimeOut = 3000;

        private abstract class PushSlot
        {
            public abstract void Bind(Session session);
            public abstract void Unbind(Session session);
        }

        private sealed class PushSlot<T> : PushSlot where T : IMessage, new()
        {
            private Action<T> m_handlers;
            private readonly Action<Session, T> m_callback;

            public PushSlot()
            {
                m_callback = OnMessage;
            }

            private void OnMessage(Session _, T message) => m_handlers?.Invoke(message);

            public void Add(Action<T> handler)
            {
                m_handlers -= handler;
                m_handlers += handler;
            }

            public bool Remove(Action<T> handler)
            {
                m_handlers -= handler;
                return m_handlers == null;
            }

            public override void Bind(Session session) => session.On(m_callback);

            public override void Unbind(Session session) => session.Off(m_callback);
        }

        private ClientConnectWatcher m_clientConnectWatcher;
        private readonly Dictionary<Type, PushSlot> m_pushSlots = new();
        private string m_lastAddress = string.Empty;
        private int m_lastPort;
        private float m_lastLogDisconnectErrTime;
        private Session m_session;
        private bool m_connecting;

        /// <summary>
        /// 网络连接状态
        /// </summary>
        public GameClientStatus Status { get; set; } = GameClientStatus.StatusInit;

        /// <summary>
        /// 网络连接是否正常
        /// </summary>
        public bool IsStatusEnter => Status == GameClientStatus.StatusEnter;

        /// <summary>
        /// 最后一次返回的网络错误码
        /// </summary>
        public int LastNetErrorCode { get; private set; }

        /// <summary>
        /// 是否打印每条收发消息的内容，只在 Debug 包和编辑器里生效。
        /// </summary>
        public bool EnableLogMessage { get; set; } = true;

        protected override void OnInit()
        {
            m_clientConnectWatcher = new ClientConnectWatcher(this);
            Session.MessageSending += OnSendMessage;
            Session.MessageReceived += OnReceiveMessage;
        }

        private void OnSendMessage(Session session, IMessage message)
        {
            if (message != null && !IgnoreLogMessage())
            {
                DLogger.Log($"[{DateTime.Now:HH:mm:ss}][c-s] Send {message.GetType().Name}\n{SafeToJson(message)}");
            }
        }

        private void OnReceiveMessage(Session session, IMessage message)
        {
            if (message != null && !IgnoreLogMessage())
            {
                DLogger.Log($"[{DateTime.Now:HH:mm:ss}][s-c] Recv {message.GetType().Name}\n{SafeToJson(message)}");
            }
        }

        /// <summary>
        /// 消息内容日志只在 Debug 包和编辑器里、并且打开了开关时才打印。
        /// </summary>
        private bool IgnoreLogMessage()
            => !UnityEngine.Debug.isDebugBuild || !EnableLogMessage;

        private string SafeToJson(object obj)
        {
            try
            {
                return DGame.Utility.JsonUtil.ToJson(obj);
            }
            catch (Exception e)
            {
                return $"<ToJson Failed> {e.Message}";
            }
        }

        /// <summary>
        /// 异步初始化 Fantasy 网络框架
        /// </summary>
        /// <param name="assemblies">已加载的热更程序集。编辑器下为空时按热更配置查找。</param>
        public async FTask InitAsync(List<Assembly> assemblies)
        {
            DLogger.Info($"热更测试");
            DLogger.Info(TbItemConfig.Instance.dataList.Count);
            await RegisterAssemblies(assemblies);

            // 框架日志转给 DLogger，和项目日志共用同一套开关。
            Client.Start(new DGameFantasyLog());
            DLogger.Info($"Fantasy 初始化完成! 已注册程序集数量：{AssemblyManifest.Manifests.Count}");
        }

        /// <summary>
        /// 自动注册热更业务程序集中的 Fantasy 源生成器初始化类。
        /// </summary>
        private static async Task RegisterAssemblies(List<Assembly> assemblies)
        {
#if UNITY_EDITOR
            if (assemblies == null || assemblies.Count == 0)
            {
                var hotUpdateAssemblies = new HashSet<string>(Settings.UpdateSettings.HotUpdateAssemblies);
                assemblies = new List<Assembly>();
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (hotUpdateAssemblies.Remove($"{assembly.GetName().Name}.dll"))
                        assemblies.Add(assembly);
                }
            }
#endif

            foreach (var assembly in assemblies)
            {
                // 框架本身无需作为业务程序集注册。
                if (assembly == typeof(Client).Assembly)
                    continue;

                var assemblyName = assembly.GetName().Name;
                // 与 Fantasy 源生成器的命名规则一致，仅查找一个类型，不扫描程序集中的全部类型。
                var initializerName = "Fantasy.Generated." + assemblyName.Replace('-', '_').Replace('.', '_') + "_AssemblyInitializer";
                var type = assembly.GetType(initializerName);
                if (type == null)
                    continue;

                await ((IAssemblyInitializer)Activator.CreateInstance(type)).Initialize();
                DLogger.Info($"Fantasy 注册程序集：{assemblyName}");
            }
        }

        /// <summary>
        /// 同步连接网络
        /// </summary>
        /// <param name="address">ip地址</param>
        /// <param name="port">端口号</param>
        /// <param name="reconnect">是否重连</param>
        public void Connect(string address, int port, bool reconnect = false)
        {
            ConnectAsync(address, port, reconnect).Coroutine();
        }

        /// <summary>
        /// 异步连接网络
        /// </summary>
        /// <param name="address">ip地址</param>
        /// <param name="port">端口号</param>
        /// <param name="reconnect">是否重连</param>
        /// <returns>连接成功返回 true</returns>
        public async FTask<bool> ConnectAsync(string address, int port, bool reconnect = false)
        {
            // 防止重复多次连接
            if (m_connecting)
            {
                DLogger.Warning("Connecting... Please do not initiate the connection again.");
                return false;
            }

            if (Status == GameClientStatus.StatusConnected || Status == GameClientStatus.StatusLogin ||
                Status == GameClientStatus.StatusEnter)
            {
                return true;
            }

            // 关闭重连监控
            if (!reconnect)
            {
                SetWatchReconnect(false);
            }

            if (reconnect)
            {
                GameEvent.Get<ICommonUI>().ShowWaitingUI(WaitingUISeq.LOGINWORLD_SEQID, G.R("正在重连"));
            }
            else
            {
                GameEvent.Get<ICommonUI>().ShowWaitingUI(WaitingUISeq.LOGINWORLD_SEQID, string.Empty);
            }

            m_lastAddress = address;
            m_lastPort = port;
            Status = reconnect ? GameClientStatus.StatusReconnect : GameClientStatus.StatusInit;
            m_connecting = true;
            try
            {
                // 连接失败或超时会抛出异常
                var session = await Session.Connect($"{address}:{port}", ProtocolType, heartbeatInterval: HeartBeatInterval, heartbeatTimeout: HeartBeatInterval + HeartBeatTimeOut);
                m_session = session;
                BindPushHandlers(session);
                session.Disconnected += OnConnectDisconnect;
                OnConnectComplete();
                return true;
            }
            catch (Exception e)
            {
                DLogger.Info($"[GameClient] Connected to server fail: {e.Message}");
                OnConnectFail();
                return false;
            }
            finally
            {
                m_connecting = false;
            }
        }

        /// <summary>
        /// 断开当前网络连接
        /// </summary>
        public void Disconnect()
        {
            SetWatchReconnect(false);
            if (m_session != null)
            {
                m_session.Disconnected -= OnConnectDisconnect;
                m_session.Dispose();
                m_session = null;
            }
            Status = GameClientStatus.StatusClose;
        }

        /// <summary>
        /// 网络重连
        /// </summary>
        public void Reconnect()
        {
            if (string.IsNullOrEmpty(m_lastAddress) || m_lastPort <= 0)
            {
                GameModule.UIModule.ShowTipsUI("Invalid reconnect param");
                return;
            }

            Disconnect();
            m_clientConnectWatcher.Reconnect();
            ConnectAsync(m_lastAddress, m_lastPort, true).Coroutine();
        }

        /// <summary>
        /// 检查客户端资源版本
        /// </summary>
        public void CheckClientVersion()
        {
            m_clientConnectWatcher.CheckClientVersion().Forget();
        }

        /// <summary>
        /// 设置是否监控网络重连
        /// 登录成功后 开启监控 可以自动重连或者提示玩家重连
        /// </summary>
        /// <param name="needWatch">是否需要监控</param>
        public void SetWatchReconnect(bool needWatch)
        {
            m_clientConnectWatcher.Enabled = needWatch;
        }

        private void OnConnectComplete()
        {
            GameEvent.Get<ICommonUI>().FinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);
            // 如果是重连，直接进入 Enter 状态
            if (Status == GameClientStatus.StatusReconnect)
            {
                Status = GameClientStatus.StatusEnter;
            }
            else
            {
                Status = GameClientStatus.StatusConnected;
            }

            DLogger.Info("[GameClient] Connected to server success");
        }

        private void OnConnectFail()
        {
            GameModule.UIModule.ShowTipsUI(G.R("进入服务器失败，请重试"));
            GameEvent.Get<ICommonUI>().FinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);
            Status = GameClientStatus.StatusClose;
        }

        private void OnConnectDisconnect(Session session, SessionDisconnectReason reason)
        {
            // 自己主动断开时不处理
            if (reason == SessionDisconnectReason.Local)
            {
                return;
            }

            if (ReferenceEquals(m_session, session))
            {
                m_session = null;
            }

            if (Status == GameClientStatus.StatusLogin && UIModule.IsValid)
            {
                GameModule.UIModule.ShowTipsUI(G.R("进入服务器失败，请重试"));
            }
            else if (Status == GameClientStatus.StatusEnter && UIModule.IsValid)
            {
                GameModule.UIModule.ShowTipsUI(G.R("连接已断开"));
            }

            GameEvent.Get<ICommonUI>().FinishWaiting();
            Status = GameClientStatus.StatusClose;
            DLogger.Info($"[GameClient] Disconnected to server, reason: {reason}");
        }

        /// <summary>
        /// 网络状态是否可以发送消息给服务器
        /// </summary>
        /// <param name="protocolCode">网络协议码</param>
        /// <returns>可以发送返回 true</returns>
        public bool IsStatusCanSendMsg(uint protocolCode)
        {
            bool canSend = false;

            if (Status == GameClientStatus.StatusLogin)
            {
                canSend = protocolCode == OuterOpcode.C2A_LoginRequest
                    || protocolCode == OuterOpcode.C2G_LoginRequest;
            }

            if (Status == GameClientStatus.StatusRegister)
            {
                canSend = protocolCode == OuterOpcode.C2A_RegisterRequest;
            }

            if (Status == GameClientStatus.StatusEnter)
            {
                canSend = true;
            }

            if (!canSend)
            {
                float nowTime = GameTime.UnscaledTime;
                if (m_lastLogDisconnectErrTime + 5f < nowTime)
                {
                    DLogger.Error($"[GameClient] GameClient disconnect, send msg failed, protocolCode[{protocolCode}]");
                    m_lastLogDisconnectErrTime = nowTime;
                }
            }

            return canSend;
        }

        /// <summary>
        /// 发送消息到服务器（不需要响应）
        /// </summary>
        /// <typeparam name="T">消息类型，必须实现 IMessage 接口</typeparam>
        /// <param name="message">要发送的消息实例</param>
        public void Send<T>(T message) where T : IMessage
        {
            if (!CheckSessionIsValid())
            {
                DLogger.Error("Send Message Failed Because Session Is Null");
                return;
            }

            if (IsStatusCanSendMsg(message.OpCode()))
            {
                m_session.Send(message);
            }
        }

        /// <summary>
        /// 发送 RPC 请求到服务器并等待响应
        /// </summary>
        /// <typeparam name="T">请求类型，必须实现 IRequest 接口</typeparam>
        /// <param name="request">请求实例</param>
        /// <returns>调用方负责 Dispose 的服务器响应；无法发送时返回 null。</returns>
        public async FTask<IResponse> Call<T>(T request) where T : IRequest
        {
            if (!CheckSessionIsValid())
            {
                return null;
            }

            if (IsStatusCanSendMsg(request.OpCode()))
            {
                return await m_session.Call(request);
            }

            return null;
        }

        private bool CheckSessionIsValid()
        {
            return m_session != null && !m_session.IsDisposed;
        }

        protected override void OnDestroy()
        {
            Disconnect();
            Session.MessageSending -= OnSendMessage;
            Session.MessageReceived -= OnReceiveMessage;
            m_pushSlots.Clear();
        }

        private void BindPushHandlers(Session session)
        {
            foreach (var slot in m_pushSlots.Values)
            {
                slot.Bind(session);
            }
        }

        /// <summary>
        /// 注册服务器推送消息的处理回调（跨 Session 生效，切服或重连后自动重新绑定到新 Session；重复注册同一回调自动去重）。
        /// </summary>
        /// <typeparam name="T">推送消息的类型</typeparam>
        /// <param name="handler">消息处理回调。回调执行完后消息会被框架回收，不要保存传进来的消息对象。</param>
        public void RegisterMsgHandler<T>(Action<T> handler) where T : IMessage, new()
        {
            if (handler == null)
            {
                return;
            }

            var messageType = typeof(T);
            if (!m_pushSlots.TryGetValue(messageType, out var baseSlot))
            {
                var newSlot = new PushSlot<T>();
                newSlot.Add(handler);
                m_pushSlots.Add(messageType, newSlot);

                if (CheckSessionIsValid())
                {
                    newSlot.Bind(m_session);
                }

                return;
            }

            ((PushSlot<T>)baseSlot).Add(handler);
        }

        /// <summary>
        /// 取消通过 <see cref="RegisterMsgHandler{T}"/> 注册的服务器推送回调。
        /// </summary>
        /// <typeparam name="T">推送消息的类型</typeparam>
        /// <param name="handler">注册时传入的同一委托。</param>
        public void UnregisterMsgHandler<T>(Action<T> handler) where T : IMessage, new()
        {
            if (handler == null)
            {
                return;
            }

            var messageType = typeof(T);
            if (!m_pushSlots.TryGetValue(messageType, out var baseSlot))
            {
                return;
            }

            var slot = (PushSlot<T>)baseSlot;
            if (slot.Remove(handler))
            {
                m_pushSlots.Remove(messageType);
                if (CheckSessionIsValid())
                {
                    slot.Unbind(m_session);
                }
            }
        }

        /// <summary>
        /// 每帧更新，用于处理网络重连监控
        /// </summary>
        public void OnUpdate()
        {
            m_clientConnectWatcher.Update();
        }
    }
}
