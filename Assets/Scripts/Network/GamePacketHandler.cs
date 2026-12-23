using System;
using System.Collections.Generic;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Network
{
    // 한 수신자가 전체 순서를 유지하면서 진행, 플레이어, 손패 처리기로 위임한다.
    public interface IGamePacketReceiver
    {
        void Receive(SetNicknameResponse packet);
        void Receive(RoomStateNotification packet);
        void Receive(ExitRoomResponse packet);
        void Receive(RemoveRoomResponse packet);
        void Receive(KickedNotification packet);
        void Receive(RoomRemovedNotification packet);
        void Receive(GameStartedNotification packet);
        void Receive(RoundStartedNotification packet);
        void Receive(JobAssignedNotification packet);
        void Receive(QuestAssignedNotification packet);
        void Receive(QuestCompletedNotification packet);
        void Receive(HandUpdatedNotification packet);
        void Receive(DiscardRequiredNotification packet);
        void Receive(MorningStartedNotification packet);
        void Receive(TurnStartedNotification packet);
        void Receive(NightStartedNotification packet);
        void Receive(MorningCardUsedNotification packet);
        void Receive(AttackGuardGuideNotification packet);
        void Receive(MorningAttackResultNotification packet);
        void Receive(NightResultNotification packet);
        void Receive(PoliceResultNotification packet);
        void Receive(PlayerEliminatedNotification packet);
        void Receive(RoundResultNotification packet);
        void Receive(GameEndedNotification packet);
        void OnDisconnected();
    }

    /// <summary>ServerScene의 전용 루트. 씬 수신자가 교체되는 동안에도 연결과 알림 순서를 유지한다.</summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkManager))]
    public sealed class GamePacketHandler : MonoBehaviour
    {
        public static GamePacketHandler Instance { get; private set; }
        public NetworkManager Network { get; private set; }

        // 씬 수신자 연결이 늦어져도 턴·밤 제한 시간을 처음부터 다시 세지 않는다.
        private readonly Queue<(double ReceivedAt, Action<IGamePacketReceiver> Deliver)> _pending = new();
        internal double PacketReceivedAt { get; private set; }
        private IGamePacketReceiver _receiver;
        private int _mainThread;
        private bool _delivering;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // ServerScene 재진입 시 이미 연결된 루트만 남긴다.
                Destroy(gameObject);
                return;
            }

            Instance = this;
            _mainThread = Environment.CurrentManagedThreadId;
            Network = GetComponent<NetworkManager>();
            Network.SessionReset += _pending.Clear;
            Network.Disconnected += OnDisconnected;
            DontDestroyOnLoad(gameObject);
        }

        private void OnEnable()
        {
            if (Instance != this) return;
            Network.PacketReceived += OnPacket;
            DeliverPending();
        }

        private void OnDisable()
        {
            if (Instance == this) Network.PacketReceived -= OnPacket;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Network.SessionReset -= _pending.Clear;
            Network.Disconnected -= OnDisconnected;
            _pending.Clear();
            _receiver = null;
            Instance = null;
        }

        /// <summary>초기화가 끝난 수신자를 메인 스레드에서 등록한다. 대기 알림은 즉시 순서대로 전달한다.</summary>
        public void Attach(IGamePacketReceiver receiver)
        {
            RequireMainThread();
            if (!IsAlive(receiver)) throw new ArgumentNullException(nameof(receiver));
            if (IsAlive(_receiver) && !ReferenceEquals(_receiver, receiver))
                throw new InvalidOperationException("기존 인게임 수신자를 먼저 해제하세요.");

            _receiver = receiver;
            DeliverPending();
        }

        public void Detach(IGamePacketReceiver receiver)
        {
            RequireMainThread();
            if (ReferenceEquals(_receiver, receiver)) _receiver = null;
        }

        internal void RequireMainThread()
        {
            if (Environment.CurrentManagedThreadId != _mainThread)
                throw new InvalidOperationException("인게임 수신과 요청 관리는 Unity 메인 스레드에서 실행하세요.");
        }

        private static bool IsAlive(IGamePacketReceiver receiver) =>
            receiver != null && (!(receiver is UnityEngine.Object obj) || obj != null);

        // NetworkManager.Update에서만 호출된다. 로컬 ID와 방 소속에 필요한 정보만 추가로 전달한다.
        private void OnPacket(IServerPacket packet)
        {
            Action<IGamePacketReceiver> deliver = packet switch
            {
                SetNicknameResponse p when p.result == Result.Ok => r => r.Receive(p),
                RoomStateNotification p => r => r.Receive(p),
                ExitRoomResponse p when p.result == Result.Ok => r => r.Receive(p),
                RemoveRoomResponse p when p.result == Result.Ok => r => r.Receive(p),
                KickedNotification p => r => r.Receive(p),
                RoomRemovedNotification p => r => r.Receive(p),
                GameStartedNotification p => r => r.Receive(p),
                RoundStartedNotification p => r => r.Receive(p),
                JobAssignedNotification p => r => r.Receive(p),
                QuestAssignedNotification p => r => r.Receive(p),
                QuestCompletedNotification p => r => r.Receive(p),
                HandUpdatedNotification p => r => r.Receive(p),
                DiscardRequiredNotification p => r => r.Receive(p),
                MorningStartedNotification p => r => r.Receive(p),
                TurnStartedNotification p => r => r.Receive(p),
                NightStartedNotification p => r => r.Receive(p),
                MorningCardUsedNotification p => r => r.Receive(p),
                AttackGuardGuideNotification p => r => r.Receive(p),
                MorningAttackResultNotification p => r => r.Receive(p),
                NightResultNotification p => r => r.Receive(p),
                PoliceResultNotification p => r => r.Receive(p),
                PlayerEliminatedNotification p => r => r.Receive(p),
                RoundResultNotification p => r => r.Receive(p),
                GameEndedNotification p => r => r.Receive(p),
                _ => null
            };
            if (deliver == null) return;

            _pending.Enqueue((Network.PacketReceivedAt, deliver));
            DeliverPending();
        }

        private void OnDisconnected(Exception error)
        {
            // 씬 전환 중에도 마지막 결과와 방 알림을 모두 전달한 뒤 연결 종료를 처리한다.
            _pending.Enqueue((Network.PacketReceivedAt, receiver => receiver.OnDisconnected()));
            DeliverPending();
        }

        private void DeliverPending()
        {
            if (_delivering) return;
            _delivering = true;
            try
            {
                // 처리 중 씬 전환으로 수신자가 해제되면 나머지는 다음 Attach까지 보존한다.
                while (isActiveAndEnabled && IsAlive(_receiver) && _pending.TryDequeue(out var item))
                {
                    PacketReceivedAt = item.ReceivedAt;
                    try { item.Deliver(_receiver); }
                    catch (Exception error) { Debug.LogException(error, this); }
                }
            }
            finally
            {
                _delivering = false;
            }
        }
    }
}
