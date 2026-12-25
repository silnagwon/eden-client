using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Network
{
    public sealed partial class NetworkManager
    {
        // 일반 TCP 사용자는 기존 연결 수명을 유지한다. 방 클라이언트만 티켓을 요청한다.
        private byte[] _ticket;
        private uint _playerId;
        private TaskCompletionSource<bool> _recovery;
        public bool IsReconnecting => _recovery != null;
        internal event Action<Exception> Interrupted;
        internal event Action<Snapshot> Restored;

        internal sealed class Snapshot
        {
            internal uint PlayerId;
            internal RoomStateNotification Room;
            internal SyncGameState Game;
            internal double ReceivedAt;
        }

        internal Task ConnectWithRecoveryAsync(CancellationToken token) =>
            ConnectCoreAsync(Server.Host, Server.Port, token, true);

        // 종료 직후에는 아직 마지막 패킷을 전달하는 중일 수 있다.
        internal async Task<bool> WaitForRecoveryAsync()
        {
            while (_session != null && !_session.IsConnected && _ticket != null)
                await Task.Yield();
            return _recovery != null && await _recovery.Task;
        }

        internal bool InterruptOnTimeout()
        {
            if (_ticket == null || _session == null) return false;
            _session.Dispose();
            return true;
        }

        private async Task<Snapshot> OpenSessionAsync(TcpSession session, CancellationToken token)
        {
            // 후보 소켓은 인증과 동기화가 끝나기 전까지 일반 핸들러나 입력에 노출하지 않는다.
            using var cancel = token.Register(session.Dispose);
            await session.SendAsync(new ResumeSessionRequest { ticket = _ticket });
            var snapshot = new Snapshot();
            uint roomId = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!session.TryDequeue(out var packet, out double queuedSeconds))
                {
                    if (!session.IsConnected) throw new IOException("복귀 중 연결이 종료되었습니다.", session.DisconnectError);
                    await Task.Delay(10, token);
                    continue;
                }
                if (packet is ResumeSessionResponse response)
                {
                    if (response.result != Result.Ok || response.ticket?.Length != 32 || response.playerId == 0 ||
                        (_ticket != null && response.playerId != _playerId))
                        throw new InvalidDataException("서버에서 복귀 티켓을 거절했습니다.");

                    snapshot.PlayerId = response.playerId;
                    roomId = response.roomId;
                    if (_ticket == null)
                    {
                        _ticket = response.ticket;
                        _playerId = response.playerId;
                    }
                    if (roomId == 0) return snapshot;
                    await session.SendAsync(new SynchronizeStateRequest());
                }
                else if (roomId != 0 && packet is RoomStateNotification room && room.roomId == roomId)
                {
                    snapshot.Room = room;
                }
                else if (roomId != 0 && packet is SynchronizeStateResponse sync)
                {
                    if (sync.result == Result.NotInRoom) { snapshot.Room = null; return snapshot; }
                    if (sync.result != Result.Ok || snapshot.Room?.members == null ||
                        Array.Exists(snapshot.Room.members, m => m == null) ||
                        !Array.Exists(snapshot.Room.members, m => m.playerId == snapshot.PlayerId) ||
                        snapshot.Room.isPlaying != (sync.game != null) || !ValidGame(sync.game))
                        throw new InvalidDataException("복귀용 방 정보가 일치하지 않습니다.");
                    snapshot.Game = sync.game;
                    snapshot.ReceivedAt = Time.realtimeSinceStartupAsDouble - queuedSeconds;
                    return snapshot;
                }
            }
        }

        private static bool ValidGame(SyncGameState game)
        {
            if (game == null) return true;
            if (game.hps == null || game.scores == null || game.turnOrder == null ||
                Array.Exists(game.hps, hp => hp == null) || Array.Exists(game.scores, score => score == null))
                return false;
            return game.me == null || (game.me.cards != null && game.me.mafiaPlayerIds != null);
        }

        private async Task RecoverAsync(Exception reason)
        {
            using var lifetime = new CancellationTokenSource();
            _connecting = lifetime;
            var completion = _recovery = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Notify(Interrupted, reason);
            Exception failure = reason;
            try
            {
                foreach (int seconds in new[] { 1, 2, 4 })
                {
                    await Task.Delay(TimeSpan.FromSeconds(seconds), lifetime.Token);
                    // 세 번 모두 지연되더라도 서버의 30초 유예 안에 시도한다.
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                    attempt.CancelAfter(TimeSpan.FromSeconds(6));
                    TcpSession candidate = null;
                    try
                    {
                        candidate = await TcpSession.ConnectAsync(_address.Host, _address.Port, attempt.Token, _enableHeartbeat);
                        var snapshot = await OpenSessionAsync(candidate, attempt.Token);
                        attempt.Token.ThrowIfCancellationRequested();
                        if (!candidate.IsConnected) throw new IOException("동기화 중 연결이 종료되었습니다.");
                        Activate(candidate);
                        candidate = null;
                        _connecting = null;
                        _recovery = null;
                        Notify(Restored, snapshot, _isCurrent);
                        completion.TrySetResult(IsConnected);
                        return;
                    }
                    catch (InvalidDataException error) { failure = error; break; }
                    catch (Exception error) when (!lifetime.IsCancellationRequested) { failure = error; }
                    finally { candidate?.Dispose(); }
                }
            }
            catch (Exception) when (lifetime.IsCancellationRequested) { }
            finally
            {
                if (_connecting == lifetime)
                {
                    _connecting = null;
                    _recovery = null;
                    _ticket = null;
                    Notify(Disconnected, failure);
                }
                completion.TrySetResult(false);
            }
        }
    }
}
