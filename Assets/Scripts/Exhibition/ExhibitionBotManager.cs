using System;
using Eden.Network;
using Eden.Network.Protocol;
using Eden.Room;
using UnityEngine;

namespace Eden.Exhibition
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RoomClient), typeof(NetworkManager))]
    public sealed class ExhibitionBotManager : MonoBehaviour
    {
        [SerializeField] private ExhibitionConfig _config;
        public ExhibitionConfig Config => _config;

        private RoomClient _client;
        private NetworkManager _network;
        private BotProcessLauncher _launcher;
        private uint _roomId;
        private string _password;
        private double _launchAt, _nextCheck;
        private const int MaxRestarts = 3;
        private int _restarts;
        private bool _stopping;
        private bool _failed;
        private int _lastCount;
        private double _lastProgress;
        internal int? ProcessId => _launcher?.ProcessId;
        internal int Target { get; private set; }
        internal uint[] BotIds => _launcher?.BotIds ?? Array.Empty<uint>();
        internal int LaunchInSeconds => Mathf.Max(0, Mathf.CeilToInt((float)(_launchAt - Time.realtimeSinceStartupAsDouble)));
        internal bool RestartPending => _restarts > 0 && _launcher == null && !_failed;

        internal bool Manages(RoomStateNotification room) =>
            isActiveAndEnabled && _config != null && _config.EnableExhibitionMode &&
            room != null && _roomId != 0 && room.roomId == _roomId && !room.isPlaying &&
            _client.CurrentRoom == room && _client.IsOwner && !_client.IsReconnecting && _network.IsConnected;

        internal bool CanRetry => !_stopping && (_failed ||
            (_launcher != null && Time.realtimeSinceStartupAsDouble - _lastProgress >= 30));

        internal void Retry()
        {
            var room = _client.CurrentRoom;
            if (!Manages(room) || !CanRetry || room.members.Length >= Target) return;
            ReleaseProcess();
            _failed = false;
            _launchAt = Time.realtimeSinceStartupAsDouble;
            // 직접 요청한 실행도 실패하면 방문객의 다음 입력을 기다린다.
            _restarts = MaxRestarts;
        }

        private void OnEnable()
        {
            _client = GetComponent<RoomClient>();
            if (_client != RoomClient.Instance) return; // 씬 복귀 시 중복 생성된 루트
            _network = GetComponent<NetworkManager>();
            _client.RoomCreated += OnRoomCreated;
            _client.RoomLeft += OnRoomLeft;
            _network.SessionReset += StopBots;
            _network.Disconnected += OnDisconnected;
        }

        private void OnDisable()
        {
            if (_client != null)
            {
                _client.RoomCreated -= OnRoomCreated;
                _client.RoomLeft -= OnRoomLeft;
            }
            if (_network != null)
            {
                _network.SessionReset -= StopBots;
                _network.Disconnected -= OnDisconnected;
            }
            StopBots();
        }

        private void OnApplicationQuit() => StopBots();
        private void OnRoomLeft(string reason) => StopBots();
        private void OnDisconnected(Exception reason) => StopBots();

        private void OnRoomCreated(uint roomId, string password)
        {
            if (_config == null || !_config.EnableExhibitionMode || roomId == 0 || roomId == _roomId) return;
            StopBots();
            _roomId = roomId;
            _restarts = 0;
            Target = _config.TargetPlayers;
            _password = password;
            _launchAt = Time.realtimeSinceStartupAsDouble + _config.JoinDelaySeconds;
        }

        private void LateUpdate()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_stopping)
            {
                if (now < _nextCheck) return;
                ReleaseProcess();
                if (_stopping) return;
            }
            if (_roomId == 0) return;
            if (_config == null || !_config.EnableExhibitionMode)
            {
                StopBots();
                return;
            }

            try
            {
                // 일시 단절 중에는 살아 있는 봇을 유지한다. 복귀 결과가 확정되기 전에는 새로 실행하지 않는다.
                if (_client.IsReconnecting || !_network.IsConnected)
                {
                    _lastProgress = now;
                    return;
                }
                var room = _client.CurrentRoom;
                if (room == null) return;
                if (room.roomId != _roomId || !_client.IsOwner)
                {
                    StopBots();
                    return;
                }

                Target = Math.Min(Target, checked((int)room.maxPlayers));
                if (_failed) return;
                if (room.isPlaying || room.members.Length != _lastCount)
                {
                    _lastCount = room.members.Length;
                    _lastProgress = now;
                }
                if (_launcher != null)
                {
                    if (now < _nextCheck) return;
                    _nextCheck = now + 1;
                    if (!_launcher.TryGetExitCode(out int code)) return;
                    ReleaseProcess();
                    if (code == 0) _failed = true; // 자동 재실행 없이 방 상태 갱신이나 직접 재시도를 기다린다.
                    else if (code == 2) Fail("봇 실행 옵션을 확인하세요.");
                    else ScheduleRestart($"종료 코드 {code}");
                    return;
                }

                // 게임 도중 사라진 봇은 같은 방이 대기실로 돌아온 후에만 보충한다.
                if (room.isPlaying || now < _launchAt) return;
                var (host, port) = _network.ConnectedAddress;
                _launcher = new BotProcessLauncher();
                _launcher.Start(_config, host, port, _roomId, Target, room.hasPassword ? _password : null);
                _lastProgress = now;
                _nextCheck = now + 1;
                Debug.Log($"[전시] 방 #{_roomId} 봇 자동 관리 시작 (PID {ProcessId})", this);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                ReleaseProcess();
                ScheduleRestart(e.Message);
            }
            catch (Exception e) { Fail(e.Message); }
        }

        private void ScheduleRestart(string reason)
        {
            // 실행 직후 반복해서 죽는 경우에도 같은 방의 재실행 횟수는 초기화하지 않는다.
            if (_restarts >= MaxRestarts)
            {
                Fail($"재실행 한도 초과. {reason}");
                return;
            }
            int seconds = 1 << _restarts++;
            _launchAt = Time.realtimeSinceStartupAsDouble + seconds;
            Debug.LogWarning($"[전시] 방 #{_roomId} {reason}. 대기실에서 {seconds}초 후 재실행 {_restarts}/{MaxRestarts}", this);
        }

        private void Fail(string reason)
        {
            Debug.LogError($"[전시] 방 #{_roomId} 봇 자동 관리 중단. {reason}", this);
            _failed = true;
            ReleaseProcess();
        }

        private void StopBots()
        {
            _failed = false;
            _roomId = 0;
            _password = null;
            ReleaseProcess();
        }

        private void ReleaseProcess()
        {
            try
            {
                _launcher?.Dispose();
                _launcher = null;
                _stopping = false;
            }
            catch (Exception e)
            {
                // 종료 확인 전에는 핸들을 보존하여 다른 방을 만들어도 새 프로세스가 겹치지 않게 한다.
                if (!_stopping) Debug.LogWarning($"[전시] 봇 종료 대기. {e.Message}", this);
                _stopping = true;
                _nextCheck = Time.realtimeSinceStartupAsDouble + 1;
            }
        }
    }
}
