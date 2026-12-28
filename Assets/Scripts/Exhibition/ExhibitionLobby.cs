using System;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Exhibition
{
    // 대기 화면과 수명을 같이한다. 결과 화면에 머무는 동안에는 재경기를 예약하지 않는다.
    internal sealed class ExhibitionLobby
    {
        private double _startAt = -1;
        private bool _startRequested;
        private (string, int, int) _lastMessage;
        internal string Status { get; private set; }
        internal bool ShowRetry { get; private set; }

        internal void OnRoomChanged(RoomStateNotification before, RoomStateNotification after)
        {
            if (before != null && before.roomId == after.roomId && before.members.Length == after.members.Length)
            {
                int i = 0;
                for (; i < before.members.Length; i++)
                    if (before.members[i].playerId != after.members[i].playerId ||
                        before.members[i].isReady != after.members[i].isReady) break;
                if (i == before.members.Length) return;
            }
            _startAt = -1;
            _startRequested = false;
        }

        internal void StartRequested() => _startRequested = true;

        private void Message(string format, int first = 0, int second = 0)
        {
            if (_lastMessage == (format, first, second)) return;
            _lastMessage = (format, first, second);
            Status = string.Format(format, first, second);
        }

        internal bool ShouldStart(ExhibitionBotManager manager, RoomStateNotification room, bool paused)
        {
            int count = room.members.Length;
            int target = manager.Target;
            ShowRetry = count < target && manager.CanRetry;
            if (count < target)
            {
                _startAt = -1;
                int seconds = manager.LaunchInSeconds;
                if (ShowRetry) Message("봇 입장에 실패했습니다. ‘봇 재시도’를 눌러 주세요.");
                else if (manager.RestartPending) Message("봇 연결이 끊겼습니다. {0}초 후 다시 시도합니다.", seconds);
                else if (seconds > 0) Message("{0}초 후 봇이 입장합니다.", seconds);
                else Message("봇이 입장하고 있습니다.  현재 {0}/{1}명", count, target);
                return false;
            }

            var ids = manager.BotIds;
            int bots = 0;
            bool botsReady = true, guestsReady = true;
            foreach (var member in room.members)
            {
                if (member.playerId == room.ownerId) continue;
                if (Array.IndexOf(ids, member.playerId) >= 0)
                {
                    bots++;
                    botsReady &= member.isReady;
                }
                else guestsReady &= member.isReady;
            }
            var roles = room.specialRole;
            bool enough = count >= 6 && (roles == null || roles.mafiaCount + roles.policeCount + roles.doctorCount <= count);
            if (bots != ids.Length || (bots > 0 && count > target) || !botsReady || !guestsReady || !enough)
            {
                _startAt = -1;
                if (bots != ids.Length || (bots > 0 && count > target)) Message("봇 인원을 조정하고 있습니다.");
                else if (!botsReady) Message("봇이 준비하고 있습니다.");
                else if (!guestsReady) Message(bots > 0 ? "봇 준비 완료! 다른 참가자의 준비를 기다립니다." : "참가자의 준비를 기다립니다.");
                else Message("게임을 시작하려면 참가자가 더 필요합니다.");
                return false;
            }

            if (paused || !manager.Config.AutoStart || _startRequested)
            {
                _startAt = -1;
                Message(bots > 0 ? "봇 준비 완료! 게임을 시작할 수 있습니다." : "모두 준비됐습니다. 게임을 시작할 수 있습니다.");
                return false;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (_startAt < 0) _startAt = now + manager.Config.AutoStartDelaySeconds;
            if (now < _startAt)
            {
                Message(bots > 0 ? "봇 준비 완료! {0}초 후 게임이 시작됩니다." : "모두 준비됐습니다. {0}초 후 게임이 시작됩니다.",
                    Mathf.CeilToInt((float)(_startAt - now)));
                return false;
            }
            Message("게임을 시작합니다.");
            return true;
        }
    }
}
