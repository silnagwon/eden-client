using System;
using System.Collections.Generic;
using System.IO;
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
        void Receive(SynchronizeStateResponse packet);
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
        void Restore(uint playerId, RoomStateNotification room, SyncGameState game);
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
        private const int PendingLimit = 256;
        private readonly Queue<(double ReceivedAt, Action<IGamePacketReceiver> Deliver)> _pending = new();
        private int _budgetFrame = -1;
        private int _delivered;
        private bool _disconnectPending;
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
            Network.SessionReset += ResetPending;
            Network.Disconnected += OnDisconnected;
            Network.Restored += OnRestored;
            Network.PacketReceived += OnPacket;
            DontDestroyOnLoad(gameObject);
        }

        private void OnEnable()
        {
            if (Instance != this) return;
            DeliverPending();
        }

        private void Update()
        {
            if (Instance == this && (_pending.Count > 0 || _disconnectPending)) DeliverPending();
        }

        private void ResetPending()
        {
            _pending.Clear();
            _disconnectPending = false;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Network.PacketReceived -= OnPacket;
            Network.SessionReset -= ResetPending;
            Network.Disconnected -= OnDisconnected;
            Network.Restored -= OnRestored;
            ResetPending();
            _receiver = null;
            Instance = null;
        }

        /// <summary>수신자를 등록하고 이번 프레임의 남은 한도까지 순서대로 전달한다.</summary>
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
                SynchronizeStateResponse p => r => r.Receive(p),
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

            if (_pending.Count >= PendingLimit)
            {
                // 일부 알림만 버리면 게임 상태를 신뢰할 수 없으므로 세션 전체를 초기화한다.
                Network.Abort(new IOException("인게임 알림 큐가 가득 찼습니다."));
                return;
            }
            _pending.Enqueue((Network.PacketReceivedAt, deliver));
            DeliverPending();
        }

        private void OnRestored(NetworkManager.Snapshot snapshot)
        {
            // 새 전체 상태보다 오래된 알림은 적용하지 않는다. 이후 변경분은 이 항목 뒤에 쌓인다.
            ResetPending();
            _pending.Enqueue((snapshot.ReceivedAt,
                receiver => receiver.Restore(snapshot.PlayerId, snapshot.Room, snapshot.Game)));
            DeliverPending();
        }

        private void OnDisconnected(Exception error)
        {
            // 씬 전환 중에도 마지막 결과와 방 알림을 모두 전달한 뒤 연결 종료를 처리한다.
            _disconnectPending = true;
            DeliverPending();
        }

        private void DeliverPending()
        {
            if (_delivering || !isActiveAndEnabled || !IsAlive(_receiver)) return;
            if (_budgetFrame != Time.frameCount)
            {
                _budgetFrame = Time.frameCount;
                _delivered = 0;
            }
            _delivering = true;
            try
            {
                // 처리 중 씬 전환으로 수신자가 해제되면 나머지는 다음 Attach까지 보존한다.
                while (isActiveAndEnabled && IsAlive(_receiver) && _delivered < Network.PacketsPerFrame &&
                       _pending.TryDequeue(out var item))
                {
                    _delivered++;
                    PacketReceivedAt = item.ReceivedAt;
                    try { item.Deliver(_receiver); }
                    catch (Exception error) { Debug.LogException(error, this); }
                }
                if (_disconnectPending && _pending.Count == 0 && isActiveAndEnabled && IsAlive(_receiver))
                {
                    _disconnectPending = false;
                    try { _receiver.OnDisconnected(); }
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
