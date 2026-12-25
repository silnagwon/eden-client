using System;
using System.Collections.Generic;
using Eden.Network.Protocol;

namespace Eden.Network
{
    // 등록, 해제, 전달은 모두 메인 스레드에서 실행합니다.
    internal sealed class MessageDispatcher
    {
        private readonly Dictionary<Type, List<Subscription>> _handlers = new();
        private readonly Action<Exception> _onError;

        private readonly struct Subscription
        {
            internal readonly Delegate Handler;
            internal readonly Action<IServerPacket> Invoke;

            internal Subscription(Delegate handler, Action<IServerPacket> invoke)
            {
                Handler = handler;
                Invoke = invoke;
            }
        }

        internal MessageDispatcher(Action<Exception> onError) =>
            _onError = onError ?? throw new ArgumentNullException(nameof(onError));

        internal bool HasHandlers => _handlers.Count != 0;

        internal void Register<T>(Action<T> handler) where T : IServerPacket
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (!_handlers.TryGetValue(typeof(T), out var handlers))
                handlers = new List<Subscription>();
            if (handlers.Exists(item => item.Handler.Equals(handler))) return;

            // 구독 변경 시에만 복사합니다. 전달 중 변경은 다음 패킷부터 적용합니다.
            _handlers[typeof(T)] = new List<Subscription>(handlers)
            {
                new Subscription(handler, packet => handler((T)packet))
            };
        }

        internal void Unregister<T>(Action<T> handler) where T : IServerPacket
        {
            if (!_handlers.TryGetValue(typeof(T), out var handlers)) return;
            int index = handlers.FindIndex(item => item.Handler.Equals(handler));
            if (index < 0) return;

            if (handlers.Count == 1) _handlers.Remove(typeof(T));
            else
            {
                var remaining = new List<Subscription>(handlers);
                remaining.RemoveAt(index);
                _handlers[typeof(T)] = remaining;
            }
        }

        internal void Dispatch(IServerPacket packet, Func<bool> isCurrent = null)
        {
            if (!_handlers.TryGetValue(packet.GetType(), out var handlers)) return;
            foreach (var handler in handlers)
            {
                if (isCurrent != null && !isCurrent()) break;
                try { handler.Invoke(packet); }
                catch (Exception error) { _onError(error); }
            }
        }
    }
}
