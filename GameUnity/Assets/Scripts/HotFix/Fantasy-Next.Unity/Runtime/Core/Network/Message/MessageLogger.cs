using System;

namespace Fantasy.Network
{
    /// <summary>
    /// 收发消息的监听点（DGame 本地改动，不属于上游 Fantasy-Next）。
    /// 发送、接收到的每一条业务消息都会在这里通知，用来打印消息内容；
    /// 心跳和握手由框架内部处理，不会通知。监听器里抛出的异常只记日志，不影响消息的收发。
    /// </summary>
    public static class MessageLogger
    {
        /// <summary>
        /// 一条消息即将发出。参数是会话和消息对象，此时消息的字段都还可以读取。
        /// </summary>
        public static event Action<Session, IMessage> OnSendMessage;

        /// <summary>
        /// 收到一条消息（服务器推送或请求的响应）。参数是会话和消息对象，通知之后消息可能被回收，不要保存它。
        /// </summary>
        public static event Action<Session, IMessage> OnReceiveMessage;

        internal static void RaiseSend(Session session, IMessage message)
        {
            Raise(OnSendMessage, session, message);
        }

        internal static void RaiseReceive(Session session, IMessage message)
        {
            Raise(OnReceiveMessage, session, message);
        }

        private static void Raise(Action<Session, IMessage> handlers, Session session, IMessage message)
        {
            if (handlers == null)
            {
                return;
            }

            try
            {
                handlers(session, message);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }
    }
}
